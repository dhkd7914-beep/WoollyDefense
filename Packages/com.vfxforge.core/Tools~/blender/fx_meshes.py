# Blender 5.2 헤드리스: 솟는 가시(바위·얼음)와 입체 파편(돌조각·잎·꽃잎) FBX 6종을 만든다.
# blender -b --factory-startup --python fx_meshes.py -- <out_dir> [--preview <preview.png>]
#
# 출력 FBX (모두 파일당 Mesh 오브젝트 1개 — BurstKind FirstOrDefault 및 MeshIslands.Split 규격 대응):
#   FX_RockSpike.fbx        : 밑 원점(0,0,0), 높이 1m, 깎인 면이 살아 있는 각진 바위 가시 1자루
#   FX_RockSpikeCluster.fbx : 밑 원점(0,0,0), 본체 바위 가시 + 비스듬히 솟는 위성 가시 4자루
#   FX_IceSpikeCluster.fbx  : 밑 원점(0,0,0), 가늘고 날카로운 육각 결정 본체 + 위성 결정 4자루
#   FX_RockShards.fbx       : 한 메시에 떨어진 각진 바위·판돌 섬(island) 6개 → burst mesh가 낱개로 떼어 굴림
#   FX_Leaves.fbx           : 한 메시에 양면 두께가 있는 휘어진 3D 잎 섬 4개(URP Lit 뒷면 컬링 방지)
#   FX_Petals.fbx           : 한 메시에 양면 두께가 있는 오목한 3D 꽃잎 섬 4개(벚꽃 홈 + 곡면)
import bpy
import bmesh
import math
import os
import sys
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
OUT = argv[0]
PREVIEW = argv[argv.index("--preview") + 1] if "--preview" in argv else None
os.makedirs(OUT, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scn = bpy.context.scene


def u2b(p):
    """Unity (x 오른쪽, y 위, z 앞) → Blender (x 오른쪽, y 앞, z 위)."""
    return (float(p[0]), float(p[2]), float(p[1]))


def rot_vec(v, axis, deg):
    a = np.asarray(axis, float)
    a /= max(1e-9, np.linalg.norm(a))
    ang = math.radians(deg)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]], float)
    R = np.eye(3) + math.sin(ang) * K + (1.0 - math.cos(ang)) * (K @ K)
    return R @ np.asarray(v, float)


def finalize_object(name, bm, flat=True):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = not flat
    ob = bpy.data.objects.new(name, me)
    scn.collection.objects.link(ob)
    return ob


def export_one(ob, filename):
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    path = os.path.join(OUT, filename)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
    )
    print("exported", path, "verts=", len(ob.data.vertices), "polys=", len(ob.data.polygons))


def add_faceted_spike(target_bm, _target_uv, rng, sides=7, radius=0.22, height=1.0, tip_ratio=0.34,
                      squash=0.78, lean_dir=(1.0, 0.0), lean_deg=0.0, offset=(0.0, 0.0, 0.0),
                      rings=3, twist_deg=14.0, bevel_cuts=2):
    """밑 원점(0,0,0)에서 +Y(Unity 위)로 솟는 각진 가시 하나를 독립 bmesh에서 깎은 뒤 target_bm에 합친다."""
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    ld = np.array([lean_dir[0], 0.0, lean_dir[1]], float)
    ln = np.linalg.norm(ld)
    rot_axis = np.cross([0.0, 1.0, 0.0], ld / ln) if ln > 1e-6 and abs(lean_deg) > 1e-3 else None
    off = np.asarray(offset, float)

    def xform(pt):
        v = np.asarray(pt, float)
        if rot_axis is not None:
            v = rot_vec(v, rot_axis, lean_deg)
        return u2b(v + off)

    a0 = float(rng.uniform(0, 2 * math.pi))
    ang_j = rng.uniform(-0.22, 0.22, sides) * (2 * math.pi / sides)
    rad_j = rng.uniform(0.76, 1.24, sides)

    body_h = height * (1.0 - tip_ratio)
    ring_Verts = []
    ring_uvs = []
    for r_idx in range(rings + 1):
        t = r_idx / rings
        y = body_h * t
        taper = 1.0 - 0.34 * (t ** 1.15)
        tw = math.radians(twist_deg * t)
        step_wob = rng.uniform(0.90, 1.10, sides) if 0 < r_idx < rings else np.ones(sides)
        row_v, row_u = [], []
        for s in range(sides):
            a = a0 + 2 * math.pi * s / sides + ang_j[s] + tw
            rr = radius * rad_j[s] * taper * step_wob[s]
            px = math.cos(a) * rr * squash
            pz = math.sin(a) * rr
            bend = 0.04 * radius * (t ** 1.6)
            row_v.append(bm.verts.new(xform((px + bend, y, pz))))
            row_u.append((s / sides, y / height))
        ring_Verts.append(row_v)
        ring_uvs.append(row_u)

    apex_pos = (float(rng.uniform(-0.18, 0.18)) * radius, height, float(rng.uniform(-0.18, 0.18)) * radius)
    apex = bm.verts.new(xform(apex_pos))
    bot_center = bm.verts.new(xform((0.0, 0.0, 0.0)))

    for r_idx in range(rings):
        for s in range(sides):
            ns = (s + 1) % sides
            f = bm.faces.new((ring_Verts[r_idx][s], ring_Verts[r_idx][ns],
                              ring_Verts[r_idx + 1][ns], ring_Verts[r_idx + 1][s]))
            u0, v0 = s / sides, ring_uvs[r_idx][s][1]
            u1, v1 = (s + 1) / sides, ring_uvs[r_idx + 1][s][1]
            for loop, uv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                loop[uv_layer].uv = uv

    top_row = ring_Verts[-1]
    bot_row = ring_Verts[0]
    v_top = ring_uvs[-1][0][1]
    for s in range(sides):
        ns = (s + 1) % sides
        ft = bm.faces.new((top_row[s], top_row[ns], apex))
        for loop, uv in zip(ft.loops, ((s / sides, v_top), ((s + 1) / sides, v_top), ((s + 0.5) / sides, 1.0))):
            loop[uv_layer].uv = uv
        fb = bm.faces.new((bot_center, bot_row[ns], bot_row[s]))
        for loop in fb.loops:
            loop[uv_layer].uv = (0.5, 0.0)

    if bevel_cuts > 0:
        tip_len = max(1e-4, height - body_h)
        max_slope = min(0.55, (radius * 0.65) / tip_len)
        for c in range(bevel_cuts):
            all_geom = list(bm.faces) + list(bm.edges) + list(bm.verts)
            ca = a0 + (c + 0.5) * (2 * math.pi / bevel_cuts) + float(rng.uniform(-0.25, 0.25))
            slope = max_slope * float(rng.uniform(0.40, 0.72))
            n_local = np.array([math.cos(ca), slope, math.sin(ca)], float)
            n_local /= np.linalg.norm(n_local)
            n_world = rot_vec(n_local, rot_axis, lean_deg) if rot_axis is not None else n_local
            n_cut = np.asarray(u2b(n_world), float)
            n_cut /= np.linalg.norm(n_cut)
            if not apex.is_valid:
                break
            d_ap = float(n_cut @ np.asarray(apex.co, float))
            other_ds = [float(n_cut @ np.asarray(v.co, float)) for v in top_row if v.is_valid]
            d_max = max(other_ds) if other_ds else d_ap
            if d_max <= d_ap + 1e-4:
                continue
            d_cut = d_ap + (d_max - d_ap) * float(rng.uniform(0.55, 0.75))
            p_cut = tuple(n_cut * d_cut)
            res = bmesh.ops.bisect_plane(
                bm,
                geom=all_geom,
                dist=1e-5,
                plane_co=p_cut,
                plane_no=tuple(n_cut),
                clear_outer=True,
                clear_inner=False,
            )
            cut_edges = [g for g in res["geom_cut"] if isinstance(g, bmesh.types.BMEdge)]
            if len(cut_edges) >= 3:
                filled = bmesh.ops.contextual_create(bm, geom=cut_edges)
                for f in filled.get("faces", []):
                    for loop in f.loops:
                        loop[uv_layer].uv = (0.5, max(0.0, min(1.0, loop.vert.co.z / max(1e-4, height))))

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    tmp_me = bpy.data.meshes.new("_tmp_spike")
    bm.to_mesh(tmp_me)
    bm.free()
    target_bm.from_mesh(tmp_me)
    bpy.data.meshes.remove(tmp_me)


def build_rock_spike():
    rng = np.random.default_rng(11)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_faceted_spike(bm, uv, rng, sides=7, radius=0.23, height=1.0, tip_ratio=0.36,
                      squash=0.80, rings=3, twist_deg=12.0, bevel_cuts=2)
    return finalize_object("FX_RockSpike", bm, flat=True)


def build_rock_spike_cluster():
    rng = np.random.default_rng(17)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # 가운데 주 가시
    add_faceted_spike(bm, uv, rng, sides=7, radius=0.22, height=1.0, tip_ratio=0.35,
                      squash=0.82, lean_dir=(1.0, 0.2), lean_deg=5.0, rings=3, bevel_cuts=2)
    # 둘레 위성 바위 가시 4자루
    for k in range(4):
        ang = k * (math.pi * 0.5) + float(rng.uniform(-0.25, 0.25))
        dx, dz = math.cos(ang), math.sin(ang)
        dist = float(rng.uniform(0.18, 0.25))
        h = float(rng.uniform(0.42, 0.68))
        r = float(rng.uniform(0.12, 0.16))
        tilt = float(rng.uniform(22.0, 34.0))
        add_faceted_spike(bm, uv, rng, sides=6, radius=r, height=h, tip_ratio=0.38,
                          squash=0.76, lean_dir=(dx, dz), lean_deg=tilt,
                          offset=(dx * dist, -0.02, dz * dist), rings=2, bevel_cuts=1)
    return finalize_object("FX_RockSpikeCluster", bm, flat=True)


def build_ice_spike_cluster():
    rng = np.random.default_rng(23)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # 얼음 가시: 길이/지름 ≈ 4.5, 칼날처럼 납작하게 눌린 육각 결정
    add_faceted_spike(bm, uv, rng, sides=6, radius=0.115, height=1.0, tip_ratio=0.32,
                      squash=0.64, lean_dir=(0.4, 1.0), lean_deg=6.0, rings=2, twist_deg=5.0, bevel_cuts=2)
    for k in range(4):
        ang = 0.4 + k * (math.pi * 0.5) + float(rng.uniform(-0.22, 0.22))
        dx, dz = math.cos(ang), math.sin(ang)
        dist = float(rng.uniform(0.11, 0.16))
        h = float(rng.uniform(0.40, 0.66))
        r = h * float(rng.uniform(0.11, 0.14))
        tilt = float(rng.uniform(24.0, 38.0))
        add_faceted_spike(bm, uv, rng, sides=6, radius=r, height=h, tip_ratio=0.34,
                          squash=0.62, lean_dir=(dx, dz), lean_deg=tilt,
                          offset=(dx * dist, -0.015, dz * dist), rings=2, twist_deg=4.0, bevel_cuts=2)
    return finalize_object("FX_IceSpikeCluster", bm, flat=True)


def build_rock_shards():
    """한 메시에 서로 떨어진 바위 파편 섬 6개(납작한 판돌 2 + 각진 바위 2 + 뾰족한 파편 2).
    MeshIslands.Split이 섬마다 중심을 원점으로 옮겨 무작위 파편으로 쓴다."""
    rng = np.random.default_rng(29)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    specs = [
        ((1.25, 0.34, 0.95), (-0.75, 0.0, -0.35)),   # 판돌 1
        ((1.10, 0.40, 1.05), (0.0, 0.0, -0.35)),     # 판돌 2
        ((0.88, 0.76, 0.84), (0.75, 0.0, -0.35)),    # 각진 돌 1
        ((0.92, 0.70, 0.78), (-0.75, 0.0, 0.35)),    # 각진 돌 2
        ((0.52, 1.30, 0.48), (0.0, 0.0, 0.35)),      # 뾰족 파편 1
        ((0.46, 1.18, 0.56), (0.75, 0.0, 0.35)),     # 뾰족 파편 2
    ]
    base_scale = 0.11  # 지름 약 18~24cm
    for scale_xyz, center in specs:
        pts = rng.normal(size=(22, 3))
        pts /= np.linalg.norm(pts, axis=1, keepdims=True)
        pts *= rng.uniform(0.74, 1.05, (22, 1)) * np.asarray(scale_xyz) * base_scale
        hull_verts = [bm.verts.new(u2b(p + np.asarray(center))) for p in pts]
        res = bmesh.ops.convex_hull(bm, input=hull_verts)
        # 볼록 껍질 안쪽 남는 정점 제거
        unused = [g for g in res.get("geom_unused", []) if isinstance(g, bmesh.types.BMVert)]
        if unused:
            bmesh.ops.delete(bm, geom=unused, context="VERTS")
    for f in bm.faces:
        for loop in f.loops:
            c = loop.vert.co
            loop[uv].uv = ((c.x * 2.0) % 1.0, (c.y * 2.0) % 1.0)
    return finalize_object("FX_RockShards", bm, flat=True)


def add_double_sided_blade(bm, uv_layer, nu, nv, eval_fn, offset=(0.0, 0.0, 0.0), thickness=0.006):
    """URP Lit 뒷면 컬링에서도 앞·뒷면 모두 빛을 받아 보이도록 얇은 양면 두께를 가진 곡면 잎/꽃잎 섬 1개를 만든다."""
    off = np.asarray(offset, float)
    top_grid = []
    bot_grid = []
    uv_grid = []
    for i in range(nu + 1):
        u = i / nu
        t_row, b_row, u_row = [], [], []
        for j in range(nv + 1):
            v = -1.0 + 2.0 * j / nv
            pos, thick_scale = eval_fn(u, v)
            p = np.asarray(pos, float) + off
            # 가장자리(u=0, u=1, |v|=1)에서는 두께가 0으로 모여 얇은 칼날 테두리로 닫힘
            edge = math.sin(math.pi * u) * max(0.0, 1.0 - v * v)
            dy = 0.5 * thickness * thick_scale * (0.15 + 0.85 * edge)
            t_row.append(bm.verts.new(u2b((p[0], p[1] + dy, p[2]))))
            b_row.append(bm.verts.new(u2b((p[0], p[1] - dy, p[2]))))
            u_row.append((u, (v + 1.0) * 0.5))
        top_grid.append(t_row)
        bot_grid.append(b_row)
        uv_grid.append(u_row)

    for i in range(nu):
        for j in range(nv):
            # 윗면
            ft = bm.faces.new((top_grid[i][j], top_grid[i + 1][j], top_grid[i + 1][j + 1], top_grid[i][j + 1]))
            for loop, (ii, jj) in zip(ft.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                loop[uv_layer].uv = uv_grid[ii][jj]
            # 아랫면 (반대 감기)
            fb = bm.faces.new((bot_grid[i][j], bot_grid[i][j + 1], bot_grid[i + 1][j + 1], bot_grid[i + 1][j]))
            for loop, (ii, jj) in zip(fb.loops, ((i, j), (i, j + 1), (i + 1, j + 1), (i + 1, j))):
                loop[uv_layer].uv = uv_grid[ii][jj]

    # 둘레 옆면 꿰매기(닫힌 부피 → recalc_face_normals 완벽 동작)
    perimeter = (
        [(i, 0, i + 1, 0) for i in range(nu)]
        + [(nu, j, nu, j + 1) for j in range(nv)]
        + [(i + 1, nv, i, nv) for i in range(nu - 1, -1, -1)]
        + [(0, j + 1, 0, j) for j in range(nv - 1, -1, -1)]
    )
    for i0, j0, i1, j1 in perimeter:
        fe = bm.faces.new((top_grid[i0][j0], bot_grid[i0][j0], bot_grid[i1][j1], top_grid[i1][j1]))
        for loop in fe.loops:
            loop[uv_layer].uv = uv_grid[i0][j0]


def build_leaves():
    """서로 모양·휘어짐이 다른 양면 3D 잎 섬 4개."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    styles = [
        (0.24, 0.085, 0.040, 0.020, (-0.35, 0.0, -0.20)),  # 표준 잎
        (0.28, 0.055, 0.055, -0.025, (0.35, 0.0, -0.20)),  # 버들잎(길고 잘록)
        (0.21, 0.105, 0.032, 0.035, (-0.35, 0.0, 0.20)),   # 넓은 나뭇잎
        (0.25, 0.075, -0.045, 0.015, (0.35, 0.0, 0.20)),   # 반대 아치 잎
    ]
    for L, W, arch, sway, off in styles:
        def fn(u, v, L=L, W=W, arch=arch, sway=sway):
            prof = ((u + 0.02) ** 0.72) * ((1.02 - u) ** 0.52) * 2.05
            hw = W * prof
            x = (u - 0.5) * L
            z = v * hw + sway * math.sin(math.pi * u)
            y = arch * math.sin(math.pi * u) + 0.018 * abs(v) * math.sin(math.pi * u)
            return (x, y, z), 1.0
        add_double_sided_blade(bm, uv, 12, 6, fn, offset=off, thickness=0.005)
    return finalize_object("FX_Leaves", bm, flat=False)


def build_petals():
    """앞끝에 홈이 파이고 오목하게 말린 양면 3D 꽃잎 섬 4개."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    styles = [
        (0.17, 0.072, 0.026, 0.022, (-0.30, 0.0, -0.18)),
        (0.15, 0.080, 0.032, -0.018, (0.30, 0.0, -0.18)),
        (0.18, 0.064, 0.020, 0.028, (-0.30, 0.0, 0.18)),
        (0.16, 0.075, -0.024, 0.015, (0.30, 0.0, 0.18)),
    ]
    for L, W, cup, notch_d, off in styles:
        def fn(u, v, L=L, W=W, cup=cup, notch_d=notch_d):
            prof = max(0.02, math.sin(math.pi * ((0.04 + 0.92 * u) ** 0.60)) ** 0.78) * (1.0 - 0.22 * u)
            indent = abs(notch_d) * ((1.0 - u) ** 4) * math.exp(-((v / 0.30) ** 2))
            x = (u - 0.5) * L + indent
            z = v * W * prof + 0.008 * math.copysign(1.0, notch_d) * math.sin(math.pi * u)
            y = cup * math.sin(math.pi * u) - 0.020 * (v * v) * (0.4 + 0.6 * (1.0 - u))
            return (x, y, z), 1.0
        add_double_sided_blade(bm, uv, 12, 8, fn, offset=off, thickness=0.004)
    return finalize_object("FX_Petals", bm, flat=False)


def build_arrow():
    """Unity +Z 정면(촉 +0.50m, 오늬 -0.45m)으로 뻗은 굵은 실루엣 3D 화살 1자루(자루+화살촉+깃 3장)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # 1. 화살대(8각 원통 + 테이퍼, z=-0.45..+0.34)
    sides = 8
    z_rings = [(-0.45, 0.011), (-0.18, 0.013), (0.28, 0.013), (0.34, 0.010)]
    rows = []
    for z, rad in z_rings:
        row = []
        for s in range(sides):
            a = 2.0 * math.pi * s / sides
            row.append(bm.verts.new(u2b((math.cos(a) * rad, math.sin(a) * rad, z))))
        rows.append(row)
    nock_c = bm.verts.new(u2b((0.0, 0.0, -0.45)))
    head_c = bm.verts.new(u2b((0.0, 0.0, 0.34)))
    for r_i in range(len(rows) - 1):
        for s in range(sides):
            ns = (s + 1) % sides
            f = bm.faces.new((rows[r_i][s], rows[r_i][ns], rows[r_i + 1][ns], rows[r_i + 1][s]))
            for lp in f.loops:
                lp[uv].uv = (s / sides, 0.3 + 0.4 * r_i / len(rows))
    for s in range(sides):
        ns = (s + 1) % sides
        fb = bm.faces.new((nock_c, rows[0][ns], rows[0][s]))
        for lp in fb.loops:
            lp[uv].uv = (0.5, 0.0)
        ft = bm.faces.new((rows[-1][s], rows[-1][ns], head_c))
        for lp in ft.loops:
            lp[uv].uv = (0.5, 0.8)

    # 2. 날카로운 양날 각진 화살촉(z=+0.28..+0.52, 가로폭 0.084m, 두께 0.028m)
    tip = bm.verts.new(u2b((0.0, 0.0, 0.52)))
    neck = bm.verts.new(u2b((0.0, 0.0, 0.31)))
    ring_pts = [(0.042, 0.0, 0.28), (0.0, 0.015, 0.32), (-0.042, 0.0, 0.28), (0.0, -0.015, 0.32)]
    hr = [bm.verts.new(u2b(p)) for p in ring_pts]
    for s in range(4):
        ns = (s + 1) % 4
        ft = bm.faces.new((hr[s], hr[ns], tip))
        for lp in ft.loops:
            lp[uv].uv = (0.5, 1.0)
        fb = bm.faces.new((neck, hr[ns], hr[s]))
        for lp in fb.loops:
            lp[uv].uv = (0.5, 0.8)

    # 3. 두께 있는 3방향 화살깃(z=-0.44..-0.22, 반지름 0.062m)
    for k in range(3):
        ang = k * (2.0 * math.pi / 3.0) + math.pi * 0.5
        ca, sa = math.cos(ang), math.sin(ang)
        tx, ty = -sa * 0.0025, ca * 0.0025  # 두께 반쪽
        poly = [
            (0.010 * ca, 0.010 * sa, -0.44),
            (0.062 * ca, 0.062 * sa, -0.41),
            (0.056 * ca, 0.056 * sa, -0.25),
            (0.010 * ca, 0.010 * sa, -0.21),
        ]
        f_verts = [bm.verts.new(u2b((x + tx, y + ty, z))) for x, y, z in poly]
        b_verts = [bm.verts.new(u2b((x - tx, y - ty, z))) for x, y, z in poly]
        f1 = bm.faces.new(f_verts)
        f2 = bm.faces.new(list(reversed(b_verts)))
        for lp in list(f1.loops) + list(f2.loops):
            lp[uv].uv = (0.2, 0.1)
        for s in range(4):
            ns = (s + 1) % 4
            fs = bm.faces.new((f_verts[s], b_verts[s], b_verts[ns], f_verts[ns]))
            for lp in fs.loops:
                lp[uv].uv = (0.2, 0.1)

    return finalize_object("FX_Arrow", bm, flat=True)


def build_meteor_rock():
    """매끈한 캡슐/구체가 아닌 깎인 능선과 암석 패싯이 살아 있는 3D 운석 바위 1개(지름 약 1.2m)."""
    rng = np.random.default_rng(47)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=0.58)

    # 다주파 암석 돌기 + 약간 길쭉한 운석 비례
    dirs = rng.normal(size=(10, 3))
    dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
    phases = rng.uniform(0.0, 2.0 * math.pi, size=10)
    for v in bm.verts:
        p = np.array([v.co.x, v.co.y, v.co.z], float)
        n = p / max(1e-6, np.linalg.norm(p))
        disp = 1.0
        for d_vec, ph in zip(dirs, phases):
            w = float(n @ d_vec)
            disp += 0.12 * math.sin(w * 3.8 + ph) + 0.07 * abs(math.cos(w * 6.5 - ph))
        # 아래(Unity -Y = Blender -Z)는 약간 납작·뭉툭, 위쪽은 뾰족하게
        p2 = n * (0.54 * max(0.68, min(1.36, disp)))
        p2[0] *= 1.08
        p2[1] *= 0.94
        p2[2] *= 1.15
        v.co = tuple(p2.tolist())

    # 7개의 비스듬한 평면으로 암석 면을 깎아 각진 패싯 생성
    cut_dirs = rng.normal(size=(7, 3))
    cut_dirs /= np.linalg.norm(cut_dirs, axis=1, keepdims=True)
    for cd in cut_dirs:
        geom = list(bm.faces) + list(bm.edges) + list(bm.verts)
        ds = [float(cd @ np.array([v.co.x, v.co.y, v.co.z])) for v in bm.verts]
        d_cut = float(max(ds)) * float(rng.uniform(0.76, 0.88))
        res = bmesh.ops.bisect_plane(
            bm, geom=geom, dist=1e-5,
            plane_co=tuple((cd * d_cut).tolist()),
            plane_no=tuple(cd.tolist()),
            clear_outer=True, clear_inner=False,
        )
        cut_edges = [g for g in res["geom_cut"] if isinstance(g, bmesh.types.BMEdge)]
        if len(cut_edges) >= 3:
            bmesh.ops.contextual_create(bm, geom=cut_edges)

    for f in bm.faces:
        for lp in f.loops:
            c = lp.vert.co
            lp[uv].uv = (float((math.atan2(c.y, c.x) / (2.0 * math.pi)) + 0.5), float(c.z * 0.6 + 0.5))

    return finalize_object("FX_MeteorRock", bm, flat=True)


builders = [
    ("FX_RockSpike.fbx", build_rock_spike),
    ("FX_RockSpikeCluster.fbx", build_rock_spike_cluster),
    ("FX_IceSpikeCluster.fbx", build_ice_spike_cluster),
    ("FX_RockShards.fbx", build_rock_shards),
    ("FX_Leaves.fbx", build_leaves),
    ("FX_Petals.fbx", build_petals),
    ("FX_Arrow.fbx", build_arrow),
    ("FX_MeteorRock.fbx", build_meteor_rock),
]

made_objects = []
for fname, fn in builders:
    ob = fn()
    export_one(ob, fname)
    made_objects.append((fname, ob))

if PREVIEW:
    # 6종 메시를 한 줄/두 줄 진열해 Cycles로 미리보기 렌더
    mat_rock = bpy.data.materials.new("Rock")
    bsdf_r = mat_rock.node_tree.nodes["Principled BSDF"]
    bsdf_r.inputs["Base Color"].default_value = (0.38, 0.33, 0.29, 1.0)
    bsdf_r.inputs["Roughness"].default_value = 0.75

    mat_ice = bpy.data.materials.new("Ice")
    bsdf_i = mat_ice.node_tree.nodes["Principled BSDF"]
    bsdf_i.inputs["Base Color"].default_value = (0.45, 0.82, 1.0, 1.0)
    bsdf_i.inputs["Roughness"].default_value = 0.22

    mat_leaf = bpy.data.materials.new("Leaf")
    bsdf_l = mat_leaf.node_tree.nodes["Principled BSDF"]
    bsdf_l.inputs["Base Color"].default_value = (0.24, 0.68, 0.22, 1.0)
    bsdf_l.inputs["Roughness"].default_value = 0.45

    mat_petal = bpy.data.materials.new("Petal")
    bsdf_p = mat_petal.node_tree.nodes["Principled BSDF"]
    bsdf_p.inputs["Base Color"].default_value = (0.98, 0.58, 0.72, 1.0)
    bsdf_p.inputs["Roughness"].default_value = 0.45

    positions = [(-2.0, 0, 0.5), (-0.7, 0, 0.5), (0.6, 0, 0.5), (1.9, 0, 0.9), (-0.9, 0, -0.7), (0.9, 0, -0.7)]
    scales = [1.0, 1.0, 1.0, 0.85, 1.45, 1.65]
    for (fname, ob), pos, sc in zip(made_objects, positions, scales):
        ob.location = pos
        ob.scale = (sc, sc, sc)
        if "Ice" in fname:
            ob.data.materials.append(mat_ice)
        elif "Leaves" in fname:
            ob.rotation_euler = (math.radians(38), math.radians(15), 0)
            ob.data.materials.append(mat_leaf)
        elif "Petals" in fname:
            ob.rotation_euler = (math.radians(38), math.radians(-15), 0)
            ob.data.materials.append(mat_petal)
        else:
            if "Shards" in fname:
                ob.rotation_euler = (math.radians(35), 0, 0)
            ob.data.materials.append(mat_rock)

    bpy.ops.object.light_add(type="SUN", rotation=(math.radians(48), math.radians(-22), math.radians(28)))
    bpy.context.active_object.data.energy = 4.2
    bpy.ops.object.light_add(type="SUN", rotation=(math.radians(65), math.radians(35), math.radians(-140)))
    bpy.context.active_object.data.energy = 1.4

    world = bpy.data.worlds.new("W")
    scn.world = world
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.07, 0.08, 0.11, 1.0)

    bpy.ops.object.camera_add(location=(0.0, -6.5, 0.35), rotation=(math.radians(88), 0, 0))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = 5.4
    scn.camera = cam

    scn.render.engine = "CYCLES"
    scn.cycles.device = "CPU"
    scn.cycles.samples = 24
    scn.render.resolution_x = 1200
    scn.render.resolution_y = 680
    scn.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print("preview", PREVIEW)

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
from auto_note import note_outputs
note_outputs([os.path.join(OUT, f) for f, _ in made_objects], PREVIEW)
