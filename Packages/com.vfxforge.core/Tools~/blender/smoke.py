# Blender 5.2 헤드리스: Mantaflow 연기 한 뭉치를 시뮬레이션하고 Cycles로 프레임을 찍는다(EmberGen 대신).
# blender -b --factory-startup --python smoke.py -- <out_dir> <frames> <tile_px> [sim|render|both]
import bpy, math, os, sys

args = sys.argv[sys.argv.index("--") + 1:]
OUT = args[0]
FRAMES = int(args[1])
PX = int(args[2])
MODE = args[3] if len(args) > 3 else "both"
CAM = [float(x) for x in args[4:7]] if len(args) > 6 else [0.0, 0.9, 5.0]  # 카메라 가운데 x, z, 화면 폭(m)
CACHE = os.path.join(OUT, "cache")
FR = os.path.join(OUT, "frames")
os.makedirs(FR, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scn = bpy.context.scene
scn.frame_start, scn.frame_end = 1, FRAMES
scn.render.fps = 24

# 영역
bpy.ops.mesh.primitive_cube_add(size=6.0, location=(0, 0, 1.0))
dom = bpy.context.active_object
dom.name = "Domain"
mod = dom.modifiers.new("Fluid", "FLUID")
mod.fluid_type = "DOMAIN"
ds = mod.domain_settings
ds.domain_type = "GAS"
ds.resolution_max = 96
ds.use_adaptive_domain = False
ds.alpha = 0.0           # 밀도 부력 없음
ds.beta = 0.6            # 열 부력: 살짝 피어오른다
ds.vorticity = 0.5
for side in ("front", "back", "left", "right", "top", "bottom"):
    setattr(ds, "use_collision_border_" + side, False)
ds.use_dissolve_smoke = True
ds.dissolve_speed = max(8, int(FRAMES * 0.92))
ds.use_dissolve_smoke_log = False
ds.use_noise = True
ds.noise_scale = 2
ds.noise_strength = 1.4
ds.cache_type = "ALL"
ds.cache_directory = CACHE
ds.cache_frame_start = 1
ds.cache_frame_end = FRAMES

# 뿜는 공: 첫 프레임에만 연기를 넣고(GEOMETRY) 바깥으로 밀어낸다.
bpy.ops.mesh.primitive_ico_sphere_add(radius=0.55, subdivisions=3, location=(0, 0, 0.2))
em = bpy.context.active_object
em.name = "Emitter"
fm = em.modifiers.new("Fluid", "FLUID")
fm.fluid_type = "FLOW"
fs = fm.flow_settings
fs.flow_type = "SMOKE"
fs.flow_behavior = "GEOMETRY"
fs.flow_source = "MESH"
fs.surface_distance = 0.2
fs.volume_density = 1.0
fs.density = 1.0
fs.temperature = 1.0
fs.use_initial_velocity = True
fs.velocity_normal = 4.0
fs.velocity_coord = (0, 0, 0.6)
em.hide_render = True

# 소용돌이를 흩는 난류
bpy.ops.object.effector_add(type="TURBULENCE", location=(0, 0, 0.3))
tb = bpy.context.active_object
tb.field.strength = 3.0
tb.field.size = 0.6
tb.field.noise = 0.6

if MODE in ("sim", "both"):
    bpy.context.view_layer.objects.active = dom
    dom.select_set(True)
    with bpy.context.temp_override(object=dom, active_object=dom, scene=scn):
        bpy.ops.fluid.bake_all()
    print("SIM DONE")

if MODE in ("render", "both"):
    mat = bpy.data.materials.new("Smoke")
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    pv = nt.nodes.new("ShaderNodeVolumePrincipled")
    pv.inputs["Color"].default_value = (0.92, 0.92, 0.92, 1)
    pv.inputs["Density"].default_value = 7.0
    pv.inputs["Density Attribute"].default_value = "density"
    pv.inputs["Anisotropy"].default_value = 0.2
    nt.links.new(pv.outputs["Volume"], out.inputs["Volume"])
    dom.data.materials.append(mat)

    # 빛: 위·앞에서 해, 옅은 하늘빛으로 그늘을 채운다(유니티에서 색은 정점색으로 입힌다).
    bpy.ops.object.light_add(type="SUN", rotation=(math.radians(35), math.radians(-20), math.radians(10)))
    bpy.context.active_object.data.energy = 4.0
    world = bpy.data.worlds.new("W")
    scn.world = world
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.35, 0.35, 0.38, 1)
    bg.inputs["Strength"].default_value = 1.0

    bpy.ops.object.camera_add(location=(CAM[0], -10, CAM[1]), rotation=(math.radians(90), 0, 0))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = CAM[2]
    scn.camera = cam

    r = scn.render
    r.engine = "CYCLES"
    scn.cycles.device = "CPU"
    scn.cycles.samples = 24
    scn.cycles.use_denoising = True
    scn.cycles.volume_bounces = 1
    r.film_transparent = True
    r.resolution_x = r.resolution_y = PX
    r.resolution_percentage = 100
    r.image_settings.file_format = "PNG"
    r.image_settings.color_mode = "RGBA"
    scn.view_settings.view_transform = "Standard"
    r.filepath = os.path.join(FR, "f")
    bpy.ops.render.render(animation=True)
    # 낱장 시퀀스(f####.png)는 catalog.note에 적지 않는다; atlas.py가 최종 플립북을 적는다.
    print("RENDER DONE")
