# Blender 5.2 헤드리스: Mantaflow 불·폭발·연기를 시뮬레이션하고 툰(CONSTANT) 또는 리얼 매끈한(LINEAR) 색 램프로 찍어 PNG를 낸다.
# blender -b --factory-startup --python fireflip.py -- <out_dir> <preset> <frames> <tile_px> [sim|render|both] [CONSTANT|LINEAR] [cache_dir]
#   preset flame: 아래에서 계속 타오르는 불꽃(앞 24장은 데우기로 버리고 그 뒤 frames장)
#          burst: 7장 동안 부풀며 뿜어 불덩이가 피어오르다 검은 연기로 식는다(1장부터 frames장)
#          smoke: 6장 동안 부풀며 뿜어 피어오르는 흰 연기(유니티에서 색을 곱한다)
# 불은 flame 속성 → 계단 색 램프(흰-노랑-주황-빨강)로 발광. 투명 배경 렌더는 발광의 알파가 0이라,
# EXR(미리 곱한 RGBA)로 받아 알파 = max(흡수 알파, 밝기)로 다시 만들고 곧은 알파 PNG(선형 값)로 쓴다.
# 유니티 Art 폴더는 선형으로 가져오므로 값을 sRGB로 바꾸지 않는다.
import bpy, math, os, sys
import numpy as np

args = sys.argv[sys.argv.index("--") + 1:]
OUT = args[0]
PRESET = args[1]
FRAMES = int(args[2])
PX = int(args[3])
MODE = args[4] if len(args) > 4 else "both"
RAMP = args[5].upper() if len(args) > 5 else "CONSTANT"
WARM = 24 if PRESET == "flame" else 0
LAST = WARM + FRAMES
CACHE = args[6] if len(args) > 6 else os.path.join(OUT, "cache")
EXR = os.path.join(OUT, "exr")
FR = os.path.join(OUT, "frames")
for d in (EXR, FR):
    os.makedirs(d, exist_ok=True)

# 프리셋: 영역 크기(m)·가운데 높이, 뿜는 공, 흐름
P = {
    "flame": dict(dom=1.6, domz=0.78, res=96, em_r=0.32, em_z=0.22, flow="FIRE", behave="INFLOW", fuel=1.2, temp=1.0,
                  vel_n=0.0, vel_z=1.0, flame_smoke=0.0, burn=0.9, vort=0.35, beta=1.8, noise=False, dissolve=0),
    "burst": dict(dom=5.0, domz=2.0, res=112, em_r=0.35, em_z=1.5, flow="BOTH", behave="INFLOW", fuel=2.0, temp=3.0,
                  vel_n=3.0, vel_z=1.0, flame_smoke=1.0, burn=0.4, vort=0.5, beta=0.9, noise=True, dissolve=0, pulse=7, grow=3.0),
    "smoke": dict(dom=5.0, domz=2.0, res=112, em_r=0.35, em_z=1.3, flow="SMOKE", behave="INFLOW", fuel=0.0, temp=1.0,
                  vel_n=3.0, vel_z=0.6, flame_smoke=0.0, burn=0.0, vort=0.5, beta=0.6, noise=True, dissolve=max(8, int(FRAMES * 0.9)), pulse=6, grow=3.0),
}[PRESET]

bpy.ops.wm.read_factory_settings(use_empty=True)
scn = bpy.context.scene
scn.frame_start, scn.frame_end = 1, LAST
scn.render.fps = 24

bpy.ops.mesh.primitive_cube_add(size=P["dom"], location=(0, 0, P["domz"]))
dom = bpy.context.active_object
dom.name = "Domain"
ds = dom.modifiers.new("Fluid", "FLUID")
ds.fluid_type = "DOMAIN"
ds = ds.domain_settings
ds.domain_type = "GAS"
ds.resolution_max = P["res"]
ds.use_adaptive_domain = False
ds.alpha = 0.0
ds.beta = P["beta"]
ds.vorticity = P["vort"]
for side in ("front", "back", "left", "right", "top", "bottom"):
    setattr(ds, "use_collision_border_" + side, False)
if P["dissolve"]:
    ds.use_dissolve_smoke = True
    ds.dissolve_speed = P["dissolve"]
    ds.use_dissolve_smoke_log = False
if PRESET != "smoke":
    ds.burning_rate = P["burn"]
    ds.flame_smoke = P["flame_smoke"]
    ds.flame_vorticity = 0.6
ds.use_noise = P["noise"]
if P["noise"]:
    ds.noise_scale = 2
    ds.noise_strength = 1.2
ds.cache_type = "ALL"
ds.cache_directory = os.path.join(CACHE, PRESET)
ds.cache_frame_start = 1
ds.cache_frame_end = LAST

bpy.ops.mesh.primitive_ico_sphere_add(radius=P["em_r"], subdivisions=3, location=(0, 0, P["em_z"]))
em = bpy.context.active_object
em.name = "Emitter"
fm = em.modifiers.new("Fluid", "FLUID")
fm.fluid_type = "FLOW"
fs = fm.flow_settings
fs.flow_type = P["flow"]
fs.flow_behavior = P["behave"]
fs.flow_source = "MESH"
fs.surface_distance = 0.15
fs.temperature = P["temp"]
if P["flow"] in ("FIRE", "BOTH"):
    fs.fuel_amount = P["fuel"]
if P["flow"] in ("SMOKE", "BOTH"):
    fs.density = 1.0
if P["vel_n"] or P["vel_z"]:
    fs.use_initial_velocity = True
    fs.velocity_normal = P["vel_n"]
    fs.velocity_coord = (0, 0, P["vel_z"])
em.hide_render = True
fs.subframes = 2
# 한 번 터지기: pulse장 동안만 뿜고, 그동안 공이 grow배로 커진다(빠르게 부푸는 불덩이)
if P.get("pulse"):
    em.scale = (1, 1, 1)
    em.keyframe_insert("scale", frame=1)
    em.scale = (P["grow"],) * 3
    em.keyframe_insert("scale", frame=P["pulse"])
    fs.use_inflow = True
    fs.keyframe_insert("use_inflow", frame=1)
    fs.keyframe_insert("use_inflow", frame=P["pulse"])
    fs.use_inflow = False
    fs.keyframe_insert("use_inflow", frame=P["pulse"] + 1)

bpy.ops.object.effector_add(type="TURBULENCE", location=(0, 0, P["em_z"] + 0.3))
tb = bpy.context.active_object
tb.field.strength = 2.0 if PRESET == "flame" else 3.0
tb.field.size = 0.35 if PRESET == "flame" else 0.6
tb.field.noise = 0.6

if MODE in ("sim", "both"):
    bpy.context.view_layer.objects.active = dom
    dom.select_set(True)
    with bpy.context.temp_override(object=dom, active_object=dom, scene=scn):
        bpy.ops.fluid.bake_all()
    print("SIM DONE")


def ramp(nt, stops, interp="CONSTANT"):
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


if MODE in ("render", "both"):
    mat = bpy.data.materials.new("Gas")
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    pv = nt.nodes.new("ShaderNodeVolumePrincipled")
    nt.links.new(pv.outputs["Volume"], out.inputs["Volume"])
    pv.inputs["Density Attribute"].default_value = "density"
    if PRESET == "smoke":
        pv.inputs["Color"].default_value = (0.92, 0.92, 0.92, 1)
        pv.inputs["Density"].default_value = 7.0
    else:
        pv.inputs["Color"].default_value = (0.06, 0.05, 0.05, 1)    # 식은 연기는 검게
        pv.inputs["Density"].default_value = 6.0 if PRESET == "burst" else 0.0
        fl = nt.nodes.new("ShaderNodeAttribute")
        fl.attribute_name = "flame"
        # CONSTANT = 툰 계단 불 / LINEAR = 리얼 매끈한 흑체 발광 그라데이션
        cr = ramp(nt, [(0.0, (0, 0, 0, 1)), (0.06, (0.55, 0.06, 0.01, 1)), (0.2, (1.0, 0.28, 0.03, 1)),
                       (0.42, (1.0, 0.62, 0.12, 1)), (0.7, (1.0, 0.9, 0.55, 1)), (0.88, (1.0, 1.0, 0.92, 1))],
                  interp=RAMP)
        nt.links.new(fl.outputs["Fac"], cr.inputs["Fac"])
        st = nt.nodes.new("ShaderNodeMath")
        st.operation = "MULTIPLY"
        st.inputs[1].default_value = 9.0 if PRESET == "flame" else 7.0
        if RAMP == "LINEAR":
            # 리얼 램프는 딱딱한 문턱 대신 부드러운 거듭제곱으로 불꽃 가장자리가 자연스럽게 사그라들게 함
            pw = nt.nodes.new("ShaderNodeMath")
            pw.operation = "POWER"
            pw.inputs[1].default_value = 1.15
            nt.links.new(fl.outputs["Fac"], pw.inputs[0])
            nt.links.new(pw.outputs[0], st.inputs[0])
        else:
            gate = nt.nodes.new("ShaderNodeMath")    # 단계 경계를 또렷하게: flame 0.06 아래는 빛 0
            gate.operation = "GREATER_THAN"
            gate.inputs[1].default_value = 0.06
            nt.links.new(fl.outputs["Fac"], gate.inputs[0])
            nt.links.new(gate.outputs[0], st.inputs[0])
        nt.links.new(cr.outputs["Color"], pv.inputs["Emission Color"])
        nt.links.new(st.outputs[0], pv.inputs["Emission Strength"])
    dom.data.materials.append(mat)

    bpy.ops.object.light_add(type="SUN", rotation=(math.radians(35), math.radians(-20), math.radians(10)))
    bpy.context.active_object.data.energy = 4.0 if PRESET == "smoke" else 2.0
    world = bpy.data.worlds.new("W")
    scn.world = world
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.35, 0.35, 0.38, 1) if PRESET == "smoke" else (0.1, 0.1, 0.11, 1)
    bg.inputs["Strength"].default_value = 1.0

    bpy.ops.object.camera_add(location=(0, -12, P["domz"]), rotation=(math.radians(90), 0, 0))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = P["dom"]
    scn.camera = cam

    r = scn.render
    r.engine = "CYCLES"
    scn.cycles.device = "CPU"
    scn.cycles.samples = 16
    scn.cycles.use_denoising = True
    scn.cycles.volume_bounces = 0 if PRESET != "smoke" else 1
    r.film_transparent = True
    r.resolution_x = r.resolution_y = PX
    r.resolution_percentage = 100
    r.image_settings.file_format = "OPEN_EXR"
    r.image_settings.color_depth = "16"
    r.image_settings.color_mode = "RGBA"
    scn.view_settings.view_transform = "Standard"
    scn.frame_start = WARM + 1
    r.filepath = os.path.join(EXR, "e")
    bpy.ops.render.render(animation=True)

    # EXR(미리 곱한 RGBA) → 곧은 알파 PNG. 불은 밝기로 알파를 세운다.
    for k, f in enumerate(range(WARM + 1, LAST + 1)):
        src = os.path.join(EXR, "e%04d.exr" % f)
        im = bpy.data.images.load(src)
        px = np.array(im.pixels[:], dtype=np.float32).reshape(PX, PX, 4)
        bpy.data.images.remove(im)
        rgb, a = px[..., :3], px[..., 3]
        if PRESET != "smoke":
            a = np.maximum(a, np.clip(rgb.max(-1) * 1.2, 0, 1))
        straight = np.clip(rgb / np.maximum(a, 1e-4)[..., None], 0, 1)
        o = np.concatenate([straight, a[..., None]], -1)
        dst = bpy.data.images.new("f", PX, PX, alpha=True)
        dst.pixels[:] = o.ravel()
        dst.filepath_raw = os.path.join(FR, "f%04d.png" % (k + 1))
        dst.file_format = "PNG"
        dst.save()
        bpy.data.images.remove(dst)
    # 낱장 시퀀스(f####.png)는 catalog.note에 적지 않는다; atlas.py가 최종 플립북을 적는다.
    print("RENDER DONE")
