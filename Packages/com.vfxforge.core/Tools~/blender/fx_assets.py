# Blender 5.2 헤드리스: 베기 메시(FBX)와 잡음 텍스처(PNG)를 만든다.
# blender -b --factory-startup --python fx_assets.py -- <out_dir>
import bpy, bmesh, math, os, sys
import numpy as np

OUT = sys.argv[sys.argv.index("--") + 1]
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scn = bpy.context.scene


# ---------------------------------------------------------------- 베기 메시
# 유니티 좌표(x 오른쪽, y 위, z 앞)로 만든 뒤 Blender 좌표로 옮긴다(FBX가 Y-up으로 되돌린다).
# 호 규칙(VfxForge ArcMesh와 같음): XZ 평면, +Z로 볼록, u는 -X 끝 0 → +X 끝 1, v는 안 0 → 바깥 1.
def u2b(p):
    x, y, z = p
    return (x, z, y)


def slash_mesh(name, angle, radius, width, cup, twist, lean, nu=56, nv=7):
    """초승달 베기. width는 가장 두꺼운 곳 폭(m), cup은 바깥 가장자리가 들리는 높이(폭 대비),
    twist는 u를 따라 단면이 비틀리는 정도, lean은 앞머리(u=1) 쪽이 위로 올라가는 높이(m)."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    a = math.radians(angle)
    p_exp = math.log(0.5) / math.log(0.62)  # 가장 두꺼운 곳이 u=0.62(앞머리 쪽)
    grid = []
    for i in range(nu + 1):
        u = i / nu
        th = -a / 2 + a * u
        w = width * max(math.sin(math.pi * (u ** p_exp)), 0.0) ** 0.75
        row = []
        for j in range(nv + 1):
            v = j / nv
            r = radius - 0.25 * w + w * v
            x, z = r * math.sin(th), r * math.cos(th)
            y = cup * w * (v ** 2) + twist * (u - 0.5) * (v - 0.5) * w + lean * (u - 0.5)
            row.append(bm.verts.new(u2b((x, y, z))))
        grid.append(row)
    for i in range(nu):
        for j in range(nv):
            vs = (grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1])
            f = bm.faces.new(vs)
            for loop, (ii, jj) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                loop[uv_layer].uv = (ii / nu, jj / nv)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new(name, me)
    scn.collection.objects.link(ob)
    return ob


slashes = [
    slash_mesh("slash_cup", 150, 1.0, 0.42, 0.28, 0.35, 0.10),
    slash_mesh("slash_wide", 210, 1.0, 0.34, 0.22, 0.30, 0.18),
    slash_mesh("slash_spin", 330, 1.0, 0.26, 0.16, 0.20, 0.30, nu=96),
    slash_mesh("slash_thin", 120, 1.0, 0.16, 0.18, 0.25, 0.05),
]
bpy.ops.object.select_all(action="DESELECT")
for o in slashes:
    o.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, "FX_Slashes.fbx"), use_selection=True, object_types={"MESH"},
    axis_forward="-Z", axis_up="Y", bake_space_transform=True, apply_unit_scale=True,
    mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False)
for o in slashes:
    bpy.data.objects.remove(o)


# ---------------------------------------------------------------- 잡음 굽기
# Cycles 셰이더 노드의 4D 잡음을 원환(torus)에 감아 이음매 없는 잡음을 굽는다(Substance 대신).
scn.render.engine = "CYCLES"
scn.cycles.device = "CPU"
scn.cycles.samples = 1
scn.view_settings.view_transform = "Standard"
bpy.ops.mesh.primitive_plane_add(size=2)
plane = bpy.context.active_object
mat = bpy.data.materials.new("Bake")
plane.data.materials.append(mat)


def bake_noise(w, h, ru, rv, kind="noise", detail=6.0, rough=0.55, distortion=0.0, seed=0.0, scale=1.0):
    nt = mat.node_tree
    nt.nodes.clear()
    N = nt.nodes.new
    L = nt.links.new
    out = N("ShaderNodeOutputMaterial")
    emit = N("ShaderNodeEmission")
    L(emit.outputs[0], out.inputs["Surface"])
    tc = N("ShaderNodeTexCoord")
    sep = N("ShaderNodeSeparateXYZ")
    L(tc.outputs["UV"], sep.inputs[0])

    def math_node(op, a, b=None):
        m = N("ShaderNodeMath")
        m.operation = op
        for k, val in enumerate((a, b)):
            if val is None:
                continue
            if isinstance(val, (int, float)):
                m.inputs[k].default_value = val
            else:
                L(val, m.inputs[k])
        return m.outputs[0]

    tau = 2 * math.pi
    ang_u = math_node("MULTIPLY", sep.outputs["X"], tau)
    ang_v = math_node("MULTIPLY", sep.outputs["Y"], tau)
    cx = math_node("ADD", math_node("MULTIPLY", math_node("COSINE", ang_u), ru), seed * 3.17)
    cy = math_node("ADD", math_node("MULTIPLY", math_node("SINE", ang_u), ru), seed * 1.91)
    cz = math_node("ADD", math_node("MULTIPLY", math_node("COSINE", ang_v), rv), seed * 2.43)
    cw = math_node("ADD", math_node("MULTIPLY", math_node("SINE", ang_v), rv), seed * 0.77)
    comb = N("ShaderNodeCombineXYZ")
    L(cx, comb.inputs[0]); L(cy, comb.inputs[1]); L(cz, comb.inputs[2])
    if kind == "noise":
        tex = N("ShaderNodeTexNoise")
        tex.noise_dimensions = "4D"
        tex.inputs["Scale"].default_value = scale
        tex.inputs["Detail"].default_value = detail
        tex.inputs["Roughness"].default_value = rough
        tex.inputs["Distortion"].default_value = distortion
        res = tex.outputs["Fac"]
    else:
        tex = N("ShaderNodeTexVoronoi")
        tex.voronoi_dimensions = "4D"
        tex.feature = "F1" if kind == "voronoi" else "DISTANCE_TO_EDGE"
        tex.inputs["Scale"].default_value = scale
        res = tex.outputs["Distance"]
    L(comb.outputs[0], tex.inputs["Vector"])
    L(cw, tex.inputs["W"])
    L(res, emit.inputs["Color"])
    img = bpy.data.images.new("bake", w, h, alpha=False, float_buffer=True)
    img.colorspace_settings.name = "Non-Color"
    it = N("ShaderNodeTexImage")
    it.image = img
    nt.nodes.active = it
    plane.select_set(True)
    bpy.context.view_layer.objects.active = plane
    bpy.ops.object.bake(type="EMIT")
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)[:, :, 0]
    bpy.data.images.remove(img)
    return px


def norm(a, lo=None, hi=None):
    lo = np.percentile(a, 2) if lo is None else lo
    hi = np.percentile(a, 98) if hi is None else hi
    return np.clip((a - lo) / max(hi - lo, 1e-6), 0, 1)


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


_NOTED = []

def save(name, rgba):
    h, w = rgba.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    img.pixels[:] = np.clip(rgba, 0, 1).astype(np.float32).ravel()
    p = os.path.join(OUT, name + ".png")
    img.filepath_raw = p
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    _NOTED.append(p)
    print("saved", name, w, h)


# 베기 결: u(호 길이)를 따라 길게 늘어난 줄무늬. v는 안 0 → 바깥 1, 바깥 날 쪽이 밝다.
W, H = 512, 128
streak = norm(bake_noise(W, H, 0.9, 7.0, detail=8, rough=0.6, distortion=0.4, seed=1))
fine = norm(bake_noise(W, H, 2.5, 18.0, detail=4, rough=0.5, seed=2))
v = np.linspace(0, 1, H)[:, None] * np.ones((1, W))
band = smooth(0.0, 0.3, v) * smooth(1.0, 0.86, v)
edge = np.exp(-((v - 0.8) / 0.07) ** 2)
s = smooth(0.25, 0.85, 0.7 * streak + 0.3 * fine)
lum = np.clip(0.45 + 0.4 * s + 0.6 * edge, 0, 1)
alpha = band * np.clip(0.3 + 0.7 * s + 0.8 * edge, 0, 1)
save("T_SlashStreak", np.dstack([lum, lum, lum, alpha]))

# 침식 잡음: fbm에 세포 금을 섞어 갉아먹는 가장자리가 조각나 보이게.
E = 256
fbm = norm(bake_noise(E, E, 1.6, 1.6, detail=6, rough=0.55, distortion=0.25, seed=3))
cell = norm(bake_noise(E, E, 1.6, 1.6, kind="voronoi", seed=4, scale=2.0))
er = np.clip(0.72 * fbm + 0.28 * cell, 0, 1)
save("T_Erode", np.dstack([er, er, er, np.ones_like(er)]))

# 칼 꼬리 결: u는 나이(0 새것 → 1 오래됨), v는 안 0 → 바깥 1. 줄무늬가 나이 방향으로 흐른다.
TW, TH = 256, 64
ts = norm(bake_noise(TW, TH, 0.7, 5.0, detail=6, rough=0.6, distortion=0.3, seed=5))
u = np.ones((TH, 1)) * np.linspace(0, 1, TW)[None, :]
vv = np.linspace(0, 1, TH)[:, None] * np.ones((1, TW))
# 알파는 칼끝 쪽(v→1)에 몰고, 칼끝 바로 안쪽에 가는 밝은 선을 둔다(칼날 전체를 채우면 부채꼴 판처럼 보인다).
body = smooth(0.0, 1.0, vv) ** 2.4 * smooth(1.0, 0.94, vv)
line = np.exp(-((vv - 0.88) / 0.035) ** 2)
age = (1 - u) ** 1.4
tl = np.clip(0.55 + 0.45 * ts + 0.6 * line, 0, 1)
ta = age * np.clip(body * (0.25 + 0.75 * smooth(0.2, 0.8, ts)) * 0.85 + line * (1 - u) ** 0.6, 0, 1)
save("T_TrailStreak", np.dstack([tl, tl, tl, ta]))

# 충격파 고리: 알파 = 고리, r = 흔들림 잡음(왜곡 세기용).
R = 256
rn = norm(bake_noise(R, R, 1.2, 1.2, detail=5, rough=0.5, seed=6))
yy, xx = np.mgrid[0:R, 0:R]
d = np.hypot((xx + 0.5) / R - 0.5, (yy + 0.5) / R - 0.5)
ring = smooth(0.22, 0.4, d) * smooth(0.5, 0.42, d)
save("T_ShockRing", np.dstack([rn, rn, rn, ring * (0.6 + 0.4 * rn)]))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
from auto_note import note_outputs
note_outputs(os.path.join(OUT, "FX_Slashes.fbx"), _NOTED)
print("DONE")
