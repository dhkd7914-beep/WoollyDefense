# Blender 5.2 헤드리스: 외부 OpenVDB 시퀀스(JangaFX EmberGen CC0 등)를 읽어
# 툰(CONSTANT) 또는 리얼(LINEAR) 볼륨 셰이더로 필요한 칸 수만 골라 곧은 알파 PNG들로 렌더한다.
# 그 뒤 Tools~/atlas.py로 묶으면 즉시 VfxForge 플립북 그림판이 된다.
#
# 쓰는 법:
#   blender -b --factory-startup --python vdbflip.py -- <vdb_폴더> <출력_폴더> \
#       [--frames 36] [--px 256] [--style toon|linear] [--first 0] [--last -1] \
#       [--density 1.0] [--emit 1.0] [--smoke-color 0.14,0.12,0.11] [--margin 1.08]
import argparse
import glob
import math
import os
import re
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument("vdb_dir")
ap.add_argument("out_dir")
ap.add_argument("--frames", type=int, default=36)
ap.add_argument("--px", type=int, default=256)
ap.add_argument("--style", choices=("toon", "linear"), default="toon")
ap.add_argument("--first", type=int, default=0)
ap.add_argument("--last", type=int, default=-1)
ap.add_argument("--density", type=float, default=1.0, help="흡수 밀도 배수")
ap.add_argument("--emit", type=float, default=1.0, help="불꽃 발광 세기 배수")
ap.add_argument("--smoke-color", default="", help="연기 색 r,g,b(비면 불 유무에 따라 자동)")
ap.add_argument("--margin", type=float, default=1.08, help="카메라 여백 배수")
ap.add_argument("--fade-top", type=float, default=0.0, help="도메인 천장에 잘린 연기(토네이도 등) 위쪽 가장자리 부드럽게 지울 비율(0~0.3)")
ap.add_argument("--samples", type=int, default=16)
o = ap.parse_args(argv)


def nat_key(path):
    nums = [int(x) for x in re.findall(r"\d+", os.path.basename(path))]
    return (nums, os.path.basename(path).lower())


all_vdbs = sorted(glob.glob(os.path.join(o.vdb_dir, "**", "*.vdb"), recursive=True), key=nat_key)
if not all_vdbs:
    raise SystemExit(f"VDB 파일이 없다: {o.vdb_dir}")

i0 = max(0, min(o.first, len(all_vdbs) - 1))
i1 = len(all_vdbs) - 1 if o.last < 0 else max(i0, min(o.last, len(all_vdbs) - 1))
N = max(1, o.frames)
if N == 1 or i1 == i0:
    pick_indices = [i0] * N
else:
    pick_indices = [round(i0 + (i1 - i0) * k / (N - 1)) for k in range(N)]
picked = [all_vdbs[i] for i in pick_indices]

EXR = os.path.join(o.out_dir, "exr")
FR = os.path.join(o.out_dir, "frames")
os.makedirs(EXR, exist_ok=True)
os.makedirs(FR, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scn = bpy.context.scene

# 1단계: 뽑힌 장들의 합집합 바운딩 박스와 그리드 종류(density, flames/flame, temperature) 조사
bmin = np.array([1e18, 1e18, 1e18], float)
bmax = np.array([-1e18, -1e18, -1e18], float)
grid_names = set()

probe_step = max(1, len(picked) // 12)
probe_list = picked[::probe_step] + ([picked[-1]] if picked[-1] != picked[::probe_step][-1] else [])
for pf in probe_list:
    bpy.ops.object.volume_import(filepath=pf)
    vob = bpy.context.active_object
    vob.data.grids.load()
    for g in vob.data.grids:
        grid_names.add(g.name)
    pts = np.array([list(v) for v in vob.bound_box], float)
    span = pts.max(axis=0) - pts.min(axis=0)
    if span.max() > 1e-4:
        bmin = np.minimum(bmin, pts.min(axis=0))
        bmax = np.maximum(bmax, pts.max(axis=0))
    bpy.data.objects.remove(vob)

center = 0.5 * (bmin + bmax)
extent = np.maximum(bmax - bmin, 1e-3)
# 정면 카메라(location=(0, -D, 0), +Y 방향 바라봄)에서 화면 가로=X, 세로=Z
view_span = max(float(extent[0]), float(extent[2]))
# 월드 크기를 표준 3.0m 상자로 정규화해 VDB 원점·센티미터 단위 차이를 없앤다
TARGET_M = 3.0
unit_scale = TARGET_M / view_span

has_density = "density" in grid_names
flame_attr = "flames" if "flames" in grid_names else ("flame" if "flame" in grid_names else ("temperature" if "temperature" in grid_names else None))
print(f"VDB grids={sorted(grid_names)} flame_attr={flame_attr} raw_extent={extent.round(2).tolist()} scale={unit_scale:.5f}")


def make_ramp(nt, stops, interp):
    cr = nt.nodes.new("ShaderNodeValToRGB")
    cr.color_ramp.interpolation = interp
    els = cr.color_ramp.elements
    while len(els) > 1:
        els.remove(els[-1])
    els[0].position, els[0].color = stops[0]
    for pos, col in stops[1:]:
        e = els.new(pos)
        e.color = col
    return cr


# 2단계: 볼륨 재질(EmberGen 정규화 크기에 맞춘 밀도·발광)
mat = bpy.data.materials.new("VdbVolume")
nt = mat.node_tree
nt.nodes.clear()
out_node = nt.nodes.new("ShaderNodeOutputMaterial")
pv = nt.nodes.new("ShaderNodeVolumePrincipled")
nt.links.new(pv.outputs["Volume"], out_node.inputs["Volume"])

if o.smoke_color:
    sc = [float(x) for x in o.smoke_color.split(",")]
else:
    # 연기·구름 전용 VDB는 밝은 회백색(유니티에서 색 곱함), 불·폭발 VDB는 입체감이 읽히는 차콜 회색(검은 하늘에 묻히지 않게)
    sc = [0.92, 0.92, 0.94] if not flame_attr else [0.30, 0.28, 0.27]
pv.inputs["Color"].default_value = (sc[0], sc[1], sc[2], 1.0)
pv.inputs["Anisotropy"].default_value = 0.25 if not flame_attr else 0.12

if has_density:
    pv.inputs["Density Attribute"].default_value = "density"
    base_dens = (7.5 if not flame_attr else 4.2) * o.density
    pv.inputs["Density"].default_value = base_dens
else:
    pv.inputs["Density"].default_value = 0.0

if flame_attr:
    interp = "CONSTANT" if o.style == "toon" else "LINEAR"
    fl = nt.nodes.new("ShaderNodeAttribute")
    fl.attribute_name = flame_attr
    # temperature 그리드만 있을 때를 대비한 정규화 곱
    norm_fl = nt.nodes.new("ShaderNodeMath")
    norm_fl.operation = "MULTIPLY"
    norm_fl.inputs[1].default_value = 0.0005 if flame_attr == "temperature" else 1.0
    nt.links.new(fl.outputs["Fac"], norm_fl.inputs[0])

    cr = make_ramp(
        nt,
        [
            (0.00, (0.0, 0.0, 0.0, 1.0)),
            (0.05, (0.55, 0.06, 0.01, 1.0)),
            (0.18, (1.00, 0.28, 0.03, 1.0)),
            (0.42, (1.00, 0.62, 0.12, 1.0)),
            (0.70, (1.00, 0.90, 0.55, 1.0)),
            (0.88, (1.00, 1.00, 0.92, 1.0)),
        ],
        interp=interp,
    )
    nt.links.new(norm_fl.outputs[0], cr.inputs["Fac"])

    st = nt.nodes.new("ShaderNodeMath")
    st.operation = "MULTIPLY"
    st.inputs[1].default_value = (11.0 if not has_density else 9.0) * o.emit

    if o.style == "toon":
        gate = nt.nodes.new("ShaderNodeMath")
        gate.operation = "GREATER_THAN"
        gate.inputs[1].default_value = 0.05
        nt.links.new(norm_fl.outputs[0], gate.inputs[0])
        nt.links.new(gate.outputs[0], st.inputs[0])
    else:
        pw = nt.nodes.new("ShaderNodeMath")
        pw.operation = "POWER"
        pw.inputs[1].default_value = 1.15
        nt.links.new(norm_fl.outputs[0], pw.inputs[0])
        nt.links.new(pw.outputs[0], st.inputs[0])

    nt.links.new(cr.outputs["Color"], pv.inputs["Emission Color"])
    nt.links.new(st.outputs[0], pv.inputs["Emission Strength"])

# 3단계: 조명과 직교 카메라(연기 주름의 양감이 검은 바탕에서도 읽히도록 키광 + 보조광)
bpy.ops.object.light_add(type="SUN", rotation=(math.radians(38), math.radians(-26), math.radians(20)))
bpy.context.active_object.data.energy = 5.2 if not flame_attr else 4.2
bpy.ops.object.light_add(type="SUN", rotation=(math.radians(70), math.radians(32), math.radians(-145)))
bpy.context.active_object.data.energy = 1.6 if not flame_attr else 1.2

world = bpy.data.worlds.new("W")
scn.world = world
bg = world.node_tree.nodes["Background"]
bg.inputs["Color"].default_value = (0.42, 0.43, 0.46, 1.0) if not flame_attr else (0.26, 0.26, 0.29, 1.0)
bg.inputs["Strength"].default_value = 1.0

bpy.ops.object.camera_add(location=(0.0, -10.0, 0.0), rotation=(math.radians(90), 0.0, 0.0))
cam = bpy.context.active_object
cam.data.type = "ORTHO"
cam.data.ortho_scale = TARGET_M * o.margin
scn.camera = cam

r = scn.render
r.engine = "CYCLES"
scn.cycles.device = "CPU"
scn.cycles.samples = o.samples
scn.cycles.use_denoising = True
scn.cycles.volume_bounces = 1 if has_density else 0
r.film_transparent = True
r.resolution_x = r.resolution_y = o.px
r.resolution_percentage = 100
r.image_settings.file_format = "OPEN_EXR"
r.image_settings.color_depth = "16"
r.image_settings.color_mode = "RGBA"
scn.view_settings.view_transform = "Standard"

# 4단계: 뽑힌 N장만 차례로 VDB 교체 → EXR 렌더 → 곧은 알파 선형 PNG 변환
bpy.ops.object.volume_import(filepath=picked[0])
vol_ob = bpy.context.active_object
vol_ob.data.materials.append(mat)
vol_ob.scale = (unit_scale, unit_scale, unit_scale)
vol_ob.location = tuple((-center * unit_scale).tolist())

PX = o.px
for idx, vdb_path in enumerate(picked, start=1):
    vol_ob.data.filepath = vdb_path
    vol_ob.data.grids.unload()
    exr_path = os.path.join(EXR, "e%04d.exr" % idx)
    r.filepath = exr_path
    bpy.ops.render.render(write_still=True)

    im = bpy.data.images.load(exr_path)
    px = np.array(im.pixels[:], dtype=np.float32).reshape(PX, PX, 4)
    bpy.data.images.remove(im)
    rgb, a = px[..., :3], px[..., 3]
    if flame_attr:
        a = np.maximum(a, np.clip(rgb.max(-1) * 1.18, 0.0, 1.0))
    elif o.style == "toon":
        # 연기·먼지 툰 모드: 알파와 밝기를 부드러운 3단 램프 느낌으로 정돈
        a = np.clip(np.round(a * 4.0) / 4.0 * 0.65 + a * 0.35, 0.0, 1.0)
    if o.fade_top > 0.0:
        # Blender 이미지 픽셀 배열은 row 0이 아래, row PX-1이 위쪽
        vy = np.linspace(0.0, 1.0, PX, dtype=np.float32)[:, None]
        top_mask = np.clip((0.97 - vy) / max(1e-3, o.fade_top), 0.0, 1.0)
        top_mask = top_mask * top_mask * (3.0 - 2.0 * top_mask)
        a = a * top_mask
    straight = np.clip(rgb / np.maximum(a, 1e-4)[..., None], 0.0, 1.0)
    out_arr = np.concatenate([straight, a[..., None]], -1)

    dst = bpy.data.images.new("f", PX, PX, alpha=True)
    dst.pixels[:] = out_arr.ravel()
    dst.filepath_raw = os.path.join(FR, "f%04d.png" % idx)
    dst.file_format = "PNG"
    dst.save()
    bpy.data.images.remove(dst)
    if idx == 1 or idx == N or idx % 9 == 0:
        print(f"[{idx}/{N}] {os.path.basename(vdb_path)} alpha_max={float(a.max()):.3f}")

# 낱장 시퀀스(f####.png)는 catalog.note에 적지 않는다; atlas.py가 최종 플립북을 적는다.
print("VDB RENDER DONE:", FR)
