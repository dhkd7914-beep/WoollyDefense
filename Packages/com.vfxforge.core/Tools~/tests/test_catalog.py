# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 산 꾸러미 목록(12-10 4단계): .unitypackage(tar.gz)를 유니티 없이 훑어 찾고, 고른 것을 참조째 꺼낸다.
import io, json, os, sys, tarfile, tempfile, unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "assets"))
import catalog

G_TEX, G_MAT, G_FX, G_SCRIPT, G_ANIM, G_MESH = (c * 32 for c in "abcdef")


def _png():
    from PIL import Image
    b = io.BytesIO()
    Image.new("RGBA", (8, 8), (255, 255, 255, 255)).save(b, "PNG")
    return b.getvalue()


def make_package(path, entries):
    """entries: [(guid, pathname, data bytes, meta text, preview bytes 또는 None)] → .unitypackage(tar.gz)."""
    with tarfile.open(path, "w:gz") as tf:
        def add(name, data):
            info = tarfile.TarInfo(name)
            info.size = len(data)
            tf.addfile(info, io.BytesIO(data))
        for guid, pathname, data, meta, preview in entries:
            add(f"{guid}/pathname", pathname.encode())
            if data is not None:
                add(f"{guid}/asset", data)
            add(f"{guid}/asset.meta", meta.encode())
            if preview:
                add(f"{guid}/preview.png", preview)


def meta(guid, extra=""):
    return f"fileFormatVersion: 2\nguid: {guid}\n{extra}"


MAT = f"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_SavedProperties:\n    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {{fileID: 2800000, guid: {G_TEX}, type: 3}}\n"
FX = (f"%YAML 1.1\n--- !u!1 &1\nGameObject:\n  m_Name: Hit_Ice\n--- !u!198 &2\nParticleSystem:\n  serializedVersion: 8\n"
      f"--- !u!199 &3\nParticleSystemRenderer:\n  m_Materials:\n  - {{fileID: 2100000, guid: {G_MAT}, type: 2}}\n")
FX_SCRIPT = FX + f"--- !u!114 &4\nMonoBehaviour:\n  m_Script: {{fileID: 11500000, guid: {G_SCRIPT}, type: 3}}\n"
FBX_META = meta(G_ANIM, "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      74: -203655887218126122\n    second: Hit_Left\n")
MESH_META = meta(G_MESH, "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: 4300000\n    second: Rock\n")


def sample(tmp, script=True, name="Ice Pack.unitypackage"):
    p = os.path.join(tmp, "Pub", "Cat", name)
    os.makedirs(os.path.dirname(p), exist_ok=True)
    entries = [
        (G_TEX, "Assets/IcePack/Textures/T_IceFlash.png", _png(), meta(G_TEX, "TextureImporter:\n"), _png()),
        (G_MAT, "Assets/IcePack/Materials/M_IceFlash.mat", MAT.encode(), meta(G_MAT), _png()),
        (G_FX, "Assets/IcePack/Prefabs/Hit_Ice.prefab", (FX_SCRIPT if script else FX).encode(), meta(G_FX), _png()),
        (G_ANIM, "Assets/IcePack/Anims/Hit_Left.fbx", b"FBX", FBX_META, None),
        (G_MESH, "Assets/IcePack/Meshes/Rock.fbx", b"FBX", MESH_META, None),
        ("9" * 32, "Assets/IcePack/Textures", None, meta("9" * 32, "folderAsset: yes\n"), None),
    ]
    if script:
        entries.append((G_SCRIPT, "Assets/IcePack/Scripts/Spin.cs", b"class Spin {}", meta(G_SCRIPT), None))
    make_package(p, entries)
    return p


class CatalogTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.root = os.path.join(self.tmp, "store")
        self.out = os.path.join(self.tmp, "catalog")

    def scan(self):
        catalog.scan([self.root], self.out)
        return json.load(open(os.path.join(self.out, "assets.json"), encoding="utf-8"))

    def test_scan_reads_tar_layout(self):
        sample(self.root)
        c = self.scan()
        self.assertEqual(1, len(c["packages"]))
        key, pk = next(iter(c["packages"].items()))
        self.assertIn("Ice Pack", key)
        for k in ("path", "mtime", "size", "short"):
            self.assertIn(k, pk)
        by = {a["guid"]: a for a in c["assets"]}
        self.assertNotIn("9" * 32, by, "폴더는 목록에 넣지 않는다")
        self.assertEqual("texture", by[G_TEX]["kind"])
        self.assertEqual("material", by[G_MAT]["kind"])
        self.assertEqual("fxprefab", by[G_FX]["kind"], "!u!198이 든 프리팹은 이펙트 프리팹")
        self.assertEqual("script", by[G_SCRIPT]["kind"])
        self.assertEqual([G_TEX], by[G_MAT]["refs"])
        self.assertEqual(sorted([G_MAT, G_SCRIPT]), sorted(by[G_FX]["refs"]))
        self.assertEqual(key, by[G_FX]["pkg"])
        self.assertEqual("Assets/IcePack/Prefabs/Hit_Ice.prefab", by[G_FX]["path"])
        self.assertTrue(by[G_FX]["preview"], "미리보기 그림을 꺼내 둔다")
        self.assertTrue(os.path.exists(os.path.join(self.out, by[G_FX]["preview"])))
        self.assertFalse(by[G_ANIM]["preview"])
        self.assertGreater(by[G_MAT]["bytes"], 10)

    def test_scan_skips_unchanged_packages(self):
        p = sample(self.root)
        self.scan()
        self.assertEqual([], catalog.scan([self.root], self.out)["scanned"], "바뀌지 않은 꾸러미는 다시 훑지 않는다")
        os.utime(p, (1, 1))
        self.assertEqual(1, len(catalog.scan([self.root], self.out)["scanned"]))

    def test_kind_motion_from_meta(self):
        sample(self.root)
        by = {a["guid"]: a for a in self.scan()["assets"]}
        self.assertEqual("motion", by[G_ANIM]["kind"], "meta에 AnimationClip(74)이 있으면 동작")
        self.assertEqual("mesh", by[G_MESH]["kind"])

    def test_find_ranks_by_words(self):
        sample(self.root)
        self.scan()
        r = catalog.find(["ice", "hit"], out=self.out, n=10)
        self.assertEqual(G_FX, r[0]["guid"], "두 낱말이 다 든 것이 먼저")
        only = catalog.find(["ice"], kind="texture", out=self.out, n=10)
        self.assertEqual([G_TEX], [x["guid"] for x in only])
        self.assertTrue(os.path.exists(catalog.sheet_path(["ice"], "texture", None, self.out)), "미리보기 모음")
        self.assertEqual([], catalog.find(["zzz"], out=self.out, n=10))

    def names(self, paths):
        """이름만 다른 텍스처 꾸러미 하나를 만들어 훑는다."""
        p = os.path.join(self.root, "Pub", "Cat", "Names.unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(f"{i:032x}", path, b"x", meta(f"{i:032x}", "TextureImporter:\n"), None) for i, path in enumerate(paths, 1)])
        self.scan()

    def test_find_whole_word_beats_letters_inside_word(self):
        self.names(["Assets/P/White.png", "Assets/P/Hit_Spark.png"])
        r = catalog.find(["hit"], out=self.out, n=10)
        self.assertEqual("Assets/P/Hit_Spark.png", r[0]["path"], "white 속 글자 hit보다 낱말 Hit이 먼저")

    def test_find_rare_word_counts_more(self):
        self.names([f"Assets/P/Hit_{i}.png" for i in range(5)] + ["Assets/P/Long/Folder/Name/Ice_Shard.png"])
        r = catalog.find(["hit", "ice"], out=self.out, n=10)
        self.assertEqual("Assets/P/Long/Folder/Name/Ice_Shard.png", r[0]["path"], "둘 다 든 것이 없으면 드문 낱말이 든 것이 먼저")

    def test_find_partial_matches_take_turns(self):
        self.names([f"Assets/P/{w}Strike.png" for w in ("Ion", "Meteor", "Hammer", "Rock")]
                   + [f"Assets/P/Effects/Elements/Lightning/VFX_Lightning_{i:02}.png" for i in range(4)])
        r = catalog.find(["lightning", "strike"], out=self.out, n=4)
        got = {("lightning" in x["path"].lower(), "strike" in x["path"].lower()) for x in r}
        self.assertIn((True, False), got, "번개만 든 것도 위에 보인다")
        self.assertIn((False, True), got, "strike만 든 것도 위에 보인다")

    def test_find_sheet_per_query(self):
        self.names(["Assets/P/Ice_A.png", "Assets/P/Rock_B.png"])
        catalog.find(["ice"], out=self.out, n=10)
        catalog.find(["rock"], out=self.out, n=10)
        a, b = catalog.sheet_path(["ice"], None, None, self.out), catalog.sheet_path(["rock"], None, None, self.out)
        self.assertNotEqual(a, b)
        self.assertTrue(os.path.exists(a), "앞 검색의 미리보기가 다음 검색에 덮이지 않는다")
        self.assertTrue(os.path.exists(b))

    def test_take_follows_refs(self):
        sample(self.root, script=False)
        c = self.scan()
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        key = next(iter(c["packages"]))
        r = catalog.take(key, ["Assets/IcePack/Prefabs/Hit_Ice.prefab"], proj, out=self.out)
        short = c["packages"][key]["short"]
        base = os.path.join(proj, "Assets", "Bought", short, "IcePack")
        for rel in ("Prefabs/Hit_Ice.prefab", "Materials/M_IceFlash.mat", "Textures/T_IceFlash.png"):
            self.assertTrue(os.path.exists(os.path.join(base, rel)), rel)
            self.assertTrue(os.path.exists(os.path.join(base, rel + ".meta")), rel + ".meta")
        self.assertIn(f"guid: {G_TEX}", open(os.path.join(base, "Textures/T_IceFlash.png.meta"), encoding="utf-8").read(), "GUID 그대로")
        self.assertFalse(os.path.exists(os.path.join(base, "Anims")), "참조 안 된 것은 꺼내지 않는다")
        self.assertEqual(3, len(r["written"]))
        self.assertEqual([], r["warnings"])
        again = catalog.take(key, ["Assets/IcePack/Prefabs/Hit_Ice.prefab"], proj, out=self.out)
        self.assertEqual([], again["written"], "이미 꺼낸 것은 다시 쓰지 않는다")

    def test_take_follows_shadergraph_refs(self):
        # 셰이더 그래프는 JSON: 하위 그래프·기본 텍스처는 따옴표를 거른(\") 글자 안에, 사용자 함수 파일은 m_FunctionSource에 GUID가 든다
        sg, sub, tex, hlsl, mat = "7" * 32, "8" * 32, "6" * 32, "5" * 32, "4" * 32
        graph = ('{\n    "m_SGVersion": 3,\n    "m_Type": "UnityEditor.ShaderGraph.GraphData"\n}\n\n'
                 '{\n    "m_SerializedSubGraph": "{\\n    \\"subGraph\\": {\\n        \\"fileID\\": -5475051401550479605,\\n        \\"guid\\": \\"' + sub + '\\",\\n        \\"type\\": 3\\n    }\\n}"\n}\n\n'
                 '{\n    "m_SerializedTexture": "{\\"texture\\":{\\"fileID\\":2800000,\\"guid\\":\\"' + tex + '\\",\\"type\\":3}}"\n}\n\n'
                 '{\n    "m_FunctionSource": "' + hlsl + '"\n}\n')
        m = f"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Shader: {{fileID: -6465566751694194690, guid: {sg}, type: 3}}\n"
        p = os.path.join(self.root, "Graph Pack.unitypackage")
        os.makedirs(self.root, exist_ok=True)
        make_package(p, [(sg, "Assets/G/Shader/Dissolve.shadergraph", graph.encode(), meta(sg), None),
                         (sub, "Assets/G/Shader/Sub.shadersubgraph", b'{\n    "m_SGVersion": 3\n}\n', meta(sub), None),
                         (tex, "Assets/G/Tex/Noise.png", _png(), meta(tex, "TextureImporter:\n"), None),
                         (hlsl, "Assets/G/Shader/Fn.hlsl", b"void Fn_float(out float o) { o = 1; }", meta(hlsl), None),
                         (mat, "Assets/G/Mat/M.mat", m.encode(), meta(mat), None)])
        c = self.scan()
        by = {a["guid"]: a for a in c["assets"]}
        self.assertEqual(sorted([sub, tex, hlsl]), sorted(by[sg]["refs"]))
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take(next(iter(c["packages"])), ["Assets/G/Mat/M.mat"], proj, out=self.out)
        self.assertEqual(5, len(r["written"]), r["written"])

    def test_scan_redoes_all_after_format_change(self):
        sample(self.root)
        self.scan()
        path = os.path.join(self.out, "assets.json")
        c = json.load(open(path, encoding="utf-8"))
        c["version"] = 1
        json.dump(c, open(path, "w", encoding="utf-8"))
        self.assertEqual(1, len(catalog.scan([self.root], self.out)["scanned"]), "목록 형식이 바뀌면 꾸러미를 다시 훑는다")
        self.assertEqual(catalog.VERSION, json.load(open(path, encoding="utf-8"))["version"])

    def test_take_warns_missing_script(self):
        sample(self.root, script=True)
        c = self.scan()
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        key = next(iter(c["packages"]))
        r = catalog.take(key, ["Assets/IcePack/Prefabs/Hit_Ice.prefab"], proj, out=self.out)
        self.assertTrue(any("Spin.cs" in w and "스크립트" in w for w in r["warnings"]), r["warnings"])
        self.assertFalse(any(p.endswith("Spin.cs") for p in r["written"]), "스크립트는 기본으로 꺼내지 않는다")
        r2 = catalog.take(key, ["Assets/IcePack/Prefabs/Hit_Ice.prefab"], proj, out=self.out, scripts=True)
        self.assertTrue(any(p.endswith("Spin.cs") for p in r2["written"]))

    def test_take_warns_script_outside_catalog(self):
        """꾸러미 어디에도 없는 스크립트 참조도 말한다(검토 I5): 프로젝트에 없으면 빠진 스크립트가 된다."""
        p = os.path.join(self.root, "Pub", "Lone.unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(G_FX, "Assets/Lone/Hit_Ice.prefab", (FX_SCRIPT + f"  m_Other: {{fileID: 2, guid: {'7' * 32}, type: 2}}\n").encode(), meta(G_FX), None)])
        c = self.scan()
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take(next(iter(c["packages"])), ["Assets/Lone/Hit_Ice.prefab"], proj, out=self.out)
        self.assertTrue(any(G_SCRIPT in w and "스크립트" in w for w in r["warnings"]), r["warnings"])
        self.assertTrue(any("목록 어디에도 없는 참조 2개" in w for w in r["warnings"]), r["warnings"])  # 재질 G_MAT·7…7

    def test_kind_motion_from_fbx_curves(self):
        p = os.path.join(self.root, "Anim.unitypackage")
        os.makedirs(self.root, exist_ok=True)
        anim = b"Kaydara FBX Binary" + b"LimbNode\x00" * 20 + b"AnimationCurveNode\x00" * 40   # 12-11: a body needs a skeleton
        still = b"Kaydara FBX Binary" + b"Geometry\x00Vertices" + b"AnimationCurveNode\x00" * 2
        empty = "ModelImporter:\n  internalIDToNameTable: []\n"
        make_package(p, [("1" * 32, "Assets/A/AS_Walk.fbx", anim, meta("1" * 32, empty), None),
                         ("2" * 32, "Assets/A/SM_Body.fbx", still, meta("2" * 32, empty), None)])
        by = {a["guid"]: a for a in self.scan()["assets"]}
        self.assertEqual("motion", by["1" * 32]["kind"], "meta에 표시가 없어도 FBX에 곡선이 많으면 동작")
        self.assertEqual("mesh", by["2" * 32]["kind"])

    def _nested(self):
        inner = {}
        for name, g in (("Step_1_Core", "c"), ("Step_2_URP", "d"), ("Step_2_HDRP", "e")):
            q = os.path.join(self.tmp, name + ".unitypackage")
            make_package(q, [(g * 32, f"Assets/Top/{name}/T_{name}.png", _png(), meta(g * 32, "TextureImporter:\n"), _png())])
            with open(q, "rb") as f:
                inner[name] = f.read()
        p = os.path.join(self.root, "Pub", "Top Down.unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(str(i) * 32, f"Assets/Top/_Packages/{n}.unitypackage", b, meta(str(i) * 32), None)
                         for i, (n, b) in enumerate(inner.items(), 1)])

    def test_scan_reads_nested_packages(self):
        self._nested()
        c = self.scan()
        keys = sorted(c["packages"])
        self.assertEqual(2, len(keys), keys)
        self.assertTrue(all("::" in k for k in keys), "안쪽 꾸러미는 바깥::안쪽 키")
        self.assertFalse(any("HDRP" in k for k in keys), "URP가 아닌 갈래는 건너뛴다")
        self.assertEqual({"c" * 32, "d" * 32}, {a["guid"] for a in c["assets"]})
        self.assertFalse(any(a["path"].endswith(".unitypackage") for a in c["assets"]))
        self.assertEqual([], catalog.scan([self.root], self.out)["scanned"], "바깥이 그대로면 안쪽도 다시 훑지 않는다")

    def test_take_from_nested_package(self):
        self._nested()
        c = self.scan()
        key = next(k for k in c["packages"] if "URP" in k)
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take(key, ["Assets/Top/Step_2_URP/T_Step_2_URP.png"], proj, out=self.out)
        self.assertEqual(1, len(r["written"]), r)
        self.assertTrue(os.path.exists(os.path.join(proj, r["written"][0])))

    def test_take_follows_refs_into_sibling_subpackage(self):
        # SineVFX처럼 Step_2_URP의 재질이 Step_1_Core의 텍스처를 쓴다: 같은 바깥 꾸러미의 형제 안쪽 꾸러미까지 따라가 꺼낸다(검토 12-12)
        core_tex, urp_mat = "c" * 32, "f" * 32
        mat = f"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_SavedProperties:\n    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {{fileID: 2800000, guid: {core_tex}, type: 3}}\n"
        inner = {}
        q = os.path.join(self.tmp, "Step_1_Core.unitypackage")
        make_package(q, [(core_tex, "Assets/Top/Core/T_Core.png", _png(), meta(core_tex, "TextureImporter:\n"), None)])
        inner["Step_1_Core"] = open(q, "rb").read()
        q = os.path.join(self.tmp, "Step_2_URP.unitypackage")
        make_package(q, [(urp_mat, "Assets/Top/URP/M_Fire.mat", mat.encode(), meta(urp_mat), None)])
        inner["Step_2_URP"] = open(q, "rb").read()
        p = os.path.join(self.root, "Pub", "Sine.unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(str(i) * 32, f"Assets/Top/_Packages/{n}.unitypackage", b, meta(str(i) * 32), None) for i, (n, b) in enumerate(inner.items(), 1)])
        c = self.scan()
        key = next(k for k in c["packages"] if "URP" in k)
        proj = os.path.join(self.tmp, "proj")
        os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take(key, ["Assets/Top/URP/M_Fire.mat"], proj, out=self.out)
        self.assertEqual(2, len(r["written"]), r)
        self.assertTrue(any(w.endswith("Core/T_Core.png") for w in r["written"]), r)
        self.assertTrue(os.path.exists(os.path.join(proj, next(w for w in r["written"] if w.endswith("T_Core.png")) + ".meta")))
        self.assertFalse(any("다른 꾸러미" in w for w in r["warnings"]), r["warnings"])


    def test_take_follows_refs_from_inner_patch_into_outer_package(self):
        # 바깥 꾸러미가 공통 텍스처를 갖고, 안쪽 URP 패치 꾸러미의 재질이 그것을 쓴다(제미나이 3단계 검토)
        tex, urp_mat = "d" * 32, "e" * 32
        mat = f"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_SavedProperties:\n    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {{fileID: 2800000, guid: {tex}, type: 3}}\n"
        q = os.path.join(self.tmp, "URP_Patch.unitypackage")
        make_package(q, [(urp_mat, "Assets/Pack/URP/M_Glow.mat", mat.encode(), meta(urp_mat), None)])
        patch = open(q, "rb").read()
        p = os.path.join(self.root, "Pub", "Pack.unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(tex, "Assets/Pack/Textures/T_Glow.png", _png(), meta(tex, "TextureImporter:\n"), None),
                         ("9" * 32, "Assets/Pack/_Packages/URP_Patch.unitypackage", patch, meta("9" * 32), None)])
        c = self.scan()
        key = next(k for k in c["packages"] if k.endswith("URP_Patch"))
        proj = os.path.join(self.tmp, "proj2")
        os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take(key, ["Assets/Pack/URP/M_Glow.mat"], proj, out=self.out)
        self.assertTrue(any(w.endswith("Textures/T_Glow.png") for w in r["written"]), r)
        self.assertFalse(any("다른 꾸러미" in w for w in r["warnings"]), r["warnings"])

if __name__ == "__main__":
    unittest.main()


def _ps(length, loop, delay, life, life_min=None, state=0):
    lm = life if life_min is None else life_min
    return (f"--- !u!198 &9\nParticleSystem:\n  lengthInSec: {length}\n  looping: {loop}\n  startDelay:\n    serializedVersion: 2\n"
            f"    minMaxState: 0\n    scalar: {delay}\n    minScalar: 0\n  InitialModule:\n    startLifetime:\n      serializedVersion: 2\n"
            f"      minMaxState: {state}\n      scalar: {life}\n      minScalar: {lm}\n")


class MetaTests(unittest.TestCase):
    """v3(12-11): 이펙트 프리팹 길이·돌기·VFX Graph, 동작 경로 꼬리표로 거르기."""

    def test_fx_meta_from_yaml(self):
        data = ("%YAML 1.1\n" + _ps(1, 0, 0.5, 2) + _ps(3, 0, 0, 1, 4, state=3)).encode()
        m = catalog._fx_meta(data)
        self.assertEqual(2, m["systems"])
        self.assertFalse(m["looping"])
        self.assertEqual(7.0, m["duration"], "두 상수 수명은 큰 쪽: 0 + 3 + 4")
        self.assertFalse(m["vfxGraph"])
        loop = catalog._fx_meta(("%YAML 1.1\n" + _ps(1, 1, 0, 1) + "--- !u!2083052967 &5\nVisualEffect:\n").encode())
        self.assertTrue(loop["looping"])
        self.assertTrue(loop["vfxGraph"])

    def test_motion_tags_from_path(self):
        t = catalog._tags
        self.assertIn("inplace", t({"kind": "motion", "path": "A/Frank_Damage@Damage_High_F_iP.FBX"}))
        self.assertIn("inplace", t({"kind": "motion", "path": "A/1Hand_Base_Skill_7_InPlace.fbx"}))
        self.assertIn("rootmotion", t({"kind": "motion", "path": "A/Root Motion/Attack_RM.fbx"}))
        self.assertIn("combo", t({"kind": "motion", "path": "A/Frank_RPG@GreatSword_Combo01_All.FBX"}))
        self.assertEqual([], t({"kind": "motion", "path": "A/Frank_RPG@GreatSword_Skill03.FBX"}))
        self.assertEqual(["looping", "vfxgraph"], t({"kind": "fxprefab", "path": "x", "fx": {"looping": True, "vfxGraph": True}}))

    def test_scan_stores_fx_meta_and_find_filters_tags(self):
        tmp = tempfile.mkdtemp()
        root, out = os.path.join(tmp, "store"), os.path.join(tmp, "cat")
        p = os.path.join(root, "P", "C", "Fx.unitypackage"); os.makedirs(os.path.dirname(p))
        g1, g2 = "1" * 32, "2" * 32
        make_package(p, [(g1, "Assets/Fx/Hit_Once.prefab", ("%YAML 1.1\n" + _ps(1, 0, 0, 1)).encode(), meta(g1), None),
                         (g2, "Assets/Fx/Hit_Loop.prefab", ("%YAML 1.1\n" + _ps(1, 1, 0, 1)).encode(), meta(g2), None)])
        catalog.scan([root], out)
        c = json.load(open(os.path.join(out, "assets.json"), encoding="utf-8"))
        by = {a["guid"]: a for a in c["assets"]}
        self.assertEqual(2.0, by[g1]["fx"]["duration"])
        self.assertEqual(["Assets/Fx/Hit_Loop.prefab"], [a["path"] for a in catalog.find(["hit"], tags=["looping"], out=out)])
        self.assertEqual(["Assets/Fx/Hit_Once.prefab"], [a["path"] for a in catalog.find(["hit"], tags=["no-looping"], out=out)])


class VfxGraphKindTests(unittest.TestCase):
    def test_vfx_graph_only_prefab_is_fxprefab(self):
        data = b"%YAML 1.1\n--- !u!1 &1\nGameObject:\n--- !u!2083052967 &2\nVisualEffect:\n"
        self.assertEqual("fxprefab", catalog._kind("Assets/X/PS_Fire_Hit.prefab", "", data))
        self.assertEqual("prefab", catalog._kind("Assets/X/Rock.prefab", "", b"--- !u!1 &1\nGameObject:\n"))


# ---------- v5 (12-11): measured profiling, loose files, false motions, duplicates, config ----------
import struct, wave

import measure


def fbx_body(seconds=2.0, keys=31, bones=40, curves=60):
    tick = measure.FBX_TICK_PER_SEC
    arr = struct.pack(f"<{keys}q", *[int(i * seconds / (keys - 1) * tick) for i in range(keys)])
    return (b"Kaydara FBX Binary  \x00" + b"LimbNode" * bones + b"AnimationCurveNode" * curves
            + b"KeyTime" + b"l" + struct.pack("<III", keys, 0, len(arr)) + arr)


def wav_body(secs=0.5, freq=3000.0, sr=22050):
    import numpy as np
    t = np.arange(int(secs * sr)) / sr
    y = (np.sin(2 * np.pi * freq * t) * np.exp(-t / 0.1) * 0.5 * 32767).astype("<i2")
    b = io.BytesIO()
    with wave.open(b, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(sr); w.writeframes(y.tobytes())
    return b.getvalue()


def png_body(w=64, h=32, rgba=(255, 0, 0, 255)):
    from PIL import Image
    b = io.BytesIO()
    Image.new("RGBA", (w, h), rgba).save(b, "PNG")
    return b.getvalue()


UI_ANIM = ("%YAML 1.1\n--- !u!74 &7400000\nAnimationClip:\n  m_FloatCurves:\n  - curve:\n      attribute: m_Color.a\n      path: Panel\n"
           "  m_AnimationClipSettings:\n    m_StartTime: 0\n    m_StopTime: 0.5\n    m_LoopTime: 0\n").encode()
BODY_ANIM = ("%YAML 1.1\n--- !u!74 &7400000\nAnimationClip:\n  m_FloatCurves:\n" + "  - curve:\n      attribute: RootT.x\n      path: \n" * 30
             + "  m_AnimationClipSettings:\n    m_StartTime: 0\n    m_StopTime: 1.5\n    m_LoopTime: 1\n").encode()
CLIP_META = "ModelImporter:\n  animationType: {rig}\n  internalIDToNameTable:\n  - first:\n      74: -1\n    second: Take 001\n"


class ProfileTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.root = os.path.join(self.tmp, "store")
        self.out = os.path.join(self.tmp, "catalog")

    def pkg(self, name, entries):
        p = os.path.join(self.root, "Pub", name + ".unitypackage")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        make_package(p, [(g, path, data, meta(g, extra), None) for g, path, data, extra in entries])
        return p

    def rows(self):
        catalog.scan([self.root], self.out)
        c = json.load(open(os.path.join(self.out, "assets.json"), encoding="utf-8"))
        return c, {a["path"]: a for a in c["assets"]}

    def test_false_motions_are_not_motion(self):
        self.pkg("Mix", [
            ("1" * 32, "Assets/M/Hero@Slash.fbx", fbx_body(2.0), CLIP_META.format(rig=3)),
            ("2" * 32, "Assets/M/SM_Pipe.fbx", b"Kaydara FBX Binary  \x00" + b"AnimationCurveNode" * 2, CLIP_META.format(rig=2)),
            ("3" * 32, "Assets/M/Door_Open.anim", UI_ANIM, ""),
            ("4" * 32, "Assets/M/Hero_Run.anim", BODY_ANIM, ""),
        ])
        _, by = self.rows()
        hero = by["Assets/M/Hero@Slash.fbx"]
        self.assertEqual("motion", hero["kind"])
        self.assertEqual(2.0, hero["motion"]["dur"])
        self.assertEqual("humanoid", hero["motion"]["rig"])
        self.assertEqual("mesh", by["Assets/M/SM_Pipe.fbx"]["kind"], "a prop with a Take clip but no skeleton")
        self.assertEqual("anim", by["Assets/M/Door_Open.anim"]["kind"], "UI/door clip is not a body motion")
        self.assertEqual("motion", by["Assets/M/Hero_Run.anim"]["kind"])
        self.assertTrue(by["Assets/M/Hero_Run.anim"]["motion"]["loop"])

    def test_audio_and_texture_measured_and_filters(self):
        self.pkg("Snd", [("5" * 32, "Assets/S/Hit_Bright.wav", wav_body(0.5, 3000), "AudioImporter:\n"),
                         ("6" * 32, "Assets/S/Hit_Low.wav", wav_body(2.0, 100), "AudioImporter:\n"),
                         ("7" * 32, "Assets/S/T_Hit.png", png_body(64, 32), "TextureImporter:\n")])
        _, by = self.rows()
        a = by["Assets/S/Hit_Bright.wav"]["audio"]
        self.assertAlmostEqual(0.5, a["dur"], places=2)
        self.assertEqual("bright_crisp", a["tone"])
        self.assertEqual({"w": 64, "h": 32}, {k: by["Assets/S/T_Hit.png"]["image"][k] for k in ("w", "h")})
        names = lambda **kw: [os.path.basename(x["path"]) for x in catalog.find(["hit"], out=self.out, **kw)]
        self.assertEqual(["Hit_Bright.wav"], names(kind="audio", max_dur=1.0))
        self.assertEqual(["Hit_Low.wav"], names(kind="audio", tone="sub_bass"))
        self.assertEqual(["Hit_Low.wav"], names(kind="audio", min_dur=1.0))

    def test_same_guid_in_two_packages_marks_dup_and_dedup_hides_it(self):
        g = "8" * 32
        old = self.pkg("Fx Bundle", [(g, "Assets/V/Hit_Fire.png", png_body(), "TextureImporter:\n"),
                                     ("a" * 32, "Assets/V/Only_Old.png", png_body(), "TextureImporter:\n")])
        self.pkg("Fx Bundle URP", [(g, "Assets/V/Hit_Fire.png", png_body(), "TextureImporter:\n")])
        os.utime(old, (1, 1))
        _, _ = self.rows()
        res = catalog.find(["hit", "fire"], out=self.out)
        self.assertEqual(2, len(res))
        dup = [r for r in res if r.get("dup")]
        self.assertEqual(1, len(dup))
        self.assertNotIn("URP", dup[0]["pkg"], "the URP copy is kept")
        self.assertIn("dup", catalog._tags(dup[0]))
        self.assertEqual(1, len(catalog.find(["hit", "fire"], out=self.out, dedup=True)))
        self.assertEqual(1, len(catalog.find(["only"], out=self.out, dedup=True)), "unique rows of the older package stay")

    def test_unreal_copy_of_motions_marked_dup(self):
        self.pkg("Anims", [("b" * 32, "Assets/D/FBX_Animations/Attack_A.fbx", fbx_body(), CLIP_META.format(rig=3)),
                           ("c" * 32, "Assets/D/FBX_Unreal_Animations/AS_Attack_A.fbx", fbx_body(), CLIP_META.format(rig=3))])
        _, by = self.rows()
        self.assertFalse(by["Assets/D/FBX_Animations/Attack_A.fbx"].get("dup"))
        self.assertTrue(by["Assets/D/FBX_Unreal_Animations/AS_Attack_A.fbx"].get("dup"))

    def test_motion_tags_recovery_and_humanoid(self):
        t = catalog._tags
        self.assertIn("recovery", t({"kind": "motion", "path": "A/Sword_Attack_Return_To_Idle.fbx"}))
        self.assertIn("recovery", t({"kind": "motion", "path": "A/Sheath_Sword.fbx"}))
        self.assertNotIn("recovery", t({"kind": "motion", "path": "A/Blend_Attack.fbx"}), "blend is not end")
        self.assertIn("humanoid", t({"kind": "motion", "path": "A/X.fbx", "motion": {"rig": "humanoid"}}))

    def test_loose_files_scanned_and_taken(self):
        lr = os.path.join(self.tmp, "mats")
        for rel, data in (("jangafx/Boom/vdb/boom_0001.vdb", b"v" * 10), ("jangafx/Boom/vdb/boom_0002.vdb", b"v" * 10),
                          ("sonniss/Impact_Heavy.wav", wav_body(0.5, 100)), ("sixway/T_Smoke_RLT.png", png_body(32, 32, (0, 0, 255, 128))),
                          ("quaternius/Knight.fbx", fbx_body(1.0))):
            p = os.path.join(lr, *rel.split("/")); os.makedirs(os.path.dirname(p), exist_ok=True)
            open(p, "wb").write(data)
        open(os.path.join(lr, "LICENSES.md"), "w", encoding="utf-8").write("# 라이선스\n")
        catalog.scan([lr], self.out)
        c = json.load(open(os.path.join(self.out, "assets.json"), encoding="utf-8"))
        by = {(a["pkg"], a["path"]): a for a in c["assets"]}
        vdb = by[("loose/jangafx", "Boom/vdb")]
        self.assertEqual(("vdb", 2), (vdb["kind"], vdb["frames"]))
        self.assertEqual("bright_crisp" if False else "sub_bass", by[("loose/sonniss", "Impact_Heavy.wav")]["audio"]["tone"])
        tex = by[("loose/sixway", "T_Smoke_RLT.png")]
        self.assertTrue(tex["image"]["alpha"])
        self.assertTrue(tex["preview"] and os.path.exists(os.path.join(self.out, tex["preview"])))
        self.assertEqual("motion", by[("loose/quaternius", "Knight.fbx")]["kind"])
        self.assertFalse(any(a["path"] == "LICENSES.md" for a in c["assets"]), "files at the root are not assets")
        self.assertEqual([], catalog.scan([lr], self.out)["scanned"], "unchanged loose folders are not rescanned")
        proj = os.path.join(self.tmp, "proj"); os.makedirs(os.path.join(proj, "Assets"))
        r = catalog.take("loose/sonniss", ["Impact_Heavy.wav"], proj, out=self.out)
        self.assertEqual(1, len(r["written"]))
        self.assertTrue(os.path.exists(os.path.join(proj, r["written"][0])))

    def test_find_without_words_lists_filtered(self):
        self.pkg("Snd", [("5" * 32, "Assets/S/A.wav", wav_body(0.3, 3000), "AudioImporter:\n"),
                         ("6" * 32, "Assets/S/B.wav", wav_body(2.0, 3000), "AudioImporter:\n")])
        self.rows()
        self.assertEqual(["Assets/S/A.wav"], [a["path"] for a in catalog.find([], kind="audio", max_dur=1.0, out=self.out)])


class ConfigTests(unittest.TestCase):
    def test_out_and_roots_from_env_then_file(self):
        tmp = tempfile.mkdtemp()
        cfg = os.path.join(tmp, "catalog.json")
        json.dump({"roots": ["R1", "R2"], "out": "O1"}, open(cfg, "w", encoding="utf-8"))
        env = {"VFXFORGE_CATALOG_CONFIG": cfg}
        self.assertEqual((["R1", "R2"], "O1"), catalog.settings(env))
        env.update(VFXFORGE_CATALOG_OUT="O2", VFXFORGE_CATALOG_ROOTS=os.pathsep.join(["X", "Y"]))
        self.assertEqual((["X", "Y"], "O2"), catalog.settings(env))
        roots, out = catalog.settings({"VFXFORGE_CATALOG_CONFIG": os.path.join(tmp, "none.json"), "APPDATA": "A", "USERPROFILE": "H"})
        self.assertEqual([os.path.join("A", "Unity", "Asset Store-5.x")], roots, "default: only the Asset Store cache")
        self.assertEqual(os.path.join("H", ".vfxforge", "catalog"), out)


class MadeTests(unittest.TestCase):
    def test_note_records_made_files_and_survives_scan(self):
        tmp = tempfile.mkdtemp()
        out, root = os.path.join(tmp, "cat"), os.path.join(tmp, "store")
        os.makedirs(root)
        flip = os.path.join(tmp, "work", "T_Smoke_Flip.png"); os.makedirs(os.path.dirname(flip))
        open(flip, "wb").write(png_body(64, 64, (200, 200, 200, 100)))
        r = catalog.note([flip], out=out)
        self.assertEqual(1, len(r["noted"]))
        catalog.note([flip], out=out)
        catalog.scan([root], out)
        res = catalog.find(["smoke"], out=out)
        self.assertEqual(1, len(res), "one row per made file, kept across scans")
        self.assertEqual(("made", "texture", 64), (res[0]["pkg"], res[0]["kind"], res[0]["image"]["w"]))
        proj = os.path.join(tmp, "proj"); os.makedirs(os.path.join(proj, "Assets"))
        w = catalog.take("made", [res[0]["path"]], proj, out=out)["written"]
        self.assertEqual(1, len(w))
        self.assertTrue(os.path.exists(os.path.join(proj, w[0])))
