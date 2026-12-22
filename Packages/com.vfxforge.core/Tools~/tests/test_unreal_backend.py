"""Tests for Unreal Engine 5.8/5.9 Dual-Backend (coords, schema, niagara, sequencer, MCP, bridge, runtime)."""
import io
import json
import os
import subprocess
import sys
import tarfile
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer

UNREAL_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Unreal~"))
if UNREAL_DIR not in sys.path:
    sys.path.insert(0, UNREAL_DIR)

from vf_core import coords, mcp_client, niagara_map, schema, sequencer_map, ue_bridge, ue_ikrig, ue_niagara_builder, ue_runtime, ue_scene_runner, ue_seq, ue_shot, ue_vault  # noqa: E402


def _make_unitypackage(pkg_path, entries):
    with tarfile.open(pkg_path, "w:gz") as tf:
        def add(name, data):
            ti = tarfile.TarInfo(name)
            ti.size = len(data)
            tf.addfile(ti, io.BytesIO(data))
        for guid, pathname, data, meta in entries:
            add(f"{guid}/pathname", pathname.encode("utf-8"))
            if data is not None:
                add(f"{guid}/asset", data)
            add(f"{guid}/asset.meta", meta.encode("utf-8"))


class CoordsTests(unittest.TestCase):
    def test_unity_to_ue_position_and_roundtrip(self):
        u_pos = [1.5, 2.0, -3.25]
        ue_pos = coords.unity_pos_to_ue(u_pos)
        self.assertEqual(ue_pos, [-325.0, 150.0, 200.0])
        self.assertEqual(coords.ue_pos_to_unity(ue_pos), u_pos)

    def test_rotator_and_fov_roundtrip(self):
        rot = coords.unity_euler_to_ue_rotator([15.0, 90.0, -10.0])
        self.assertEqual(rot, {"pitch": -15.0, "yaw": 90.0, "roll": -10.0})
        self.assertEqual(coords.ue_rotator_to_unity_euler(rot), [15.0, 90.0, -10.0])

        hfov = coords.unity_vfov_to_ue_hfov(40.0, aspect=16.0 / 9.0)
        self.assertAlmostEqual(hfov, 65.8104, places=2)
        self.assertAlmostEqual(coords.ue_hfov_to_unity_vfov(hfov, aspect=16.0 / 9.0), 40.0, places=3)

    def test_camera_conversion_and_look_at(self):
        cam = {"pitch": 10, "yaw": 180, "distance": 5.0, "fov": 38, "target": [0, 1.2, 1.0], "cut": True}
        ue_cam = coords.unity_cam_to_ue(cam, aspect=16.0 / 9.0)
        self.assertTrue(ue_cam["cut"])
        self.assertGreater(ue_cam["hfovDeg"], 38.0)
        self.assertEqual(ue_cam["targetCm"], [100.0, 0.0, 120.0])
        self.assertLess(ue_cam["rotatorDeg"]["pitch"], 0.0)


class SchemaAndCompilersTests(unittest.TestCase):
    def test_all_14_real_archetypes_validate_and_compile_to_niagara(self):
        files = sorted(f for f in os.listdir(schema.ARCHETYPES_DIR) if f.endswith(".json"))
        self.assertGreaterEqual(len(files), 14)
        for fn in files:
            doc = schema.load_recipe(fn)
            chk = schema.check_recipe(doc)
            self.assertEqual(chk["errors"], [], f"Schema error in {fn}: {chk['errors']}")
            plan = niagara_map.compile_recipe(doc)
            self.assertEqual(plan["schemaVersion"], "vfxforge.ue.niagara.v1")
            self.assertEqual(len(plan["layers"]), len(doc["layers"]))
            for layer in plan["layers"]:
                self.assertTrue(layer["niagaraTemplate"].startswith("/Game/VfxForge/Templates/NS_VF_"))
                self.assertIn("User.Scale", layer["userParameters"])

    def test_all_8_real_scenes_compile_to_sequencer(self):
        files = sorted(f for f in os.listdir(schema.SCENES_DIR) if f.endswith(".json"))
        self.assertGreaterEqual(len(files), 8)
        for fn in files:
            scn = sequencer_map.load_scene(fn)
            plan = sequencer_map.compile_scene(scn, fps=60)
            self.assertEqual(plan["schemaVersion"], "vfxforge.ue.sequencer.v1")
            self.assertEqual(plan["fps"], 60)
            self.assertGreater(plan["durationSec"], 0.0)
            if scn.get("cams"):
                self.assertEqual(len(plan["cameraTrack"]), len(scn["cams"]))
            for cue in plan["audioCues"]:
                self.assertIn("t", cue)

    def test_prorules_parity_checks(self):
        bad_swing = {
            "name": "bad_swing",
            "layers": [
                {"name": "only_one", "kind": "arc", "color": [2.0, 2.0, 2.0, 1.0], "size": 3.0,
                 "time": {"start": 0, "appear": 0.2, "fade": 0.2}, "params": {"sweep": False, "intensity": 3.0}},
                {"name": "dim_small", "kind": "ring", "color": [0.4, 0.4, 0.4, 1.0], "size": 0.5,
                 "time": {"start": 0, "appear": 0.02, "fade": 0.2}, "params": {"radiusTo": 0.5, "width": 0.1, "intensity": 0.8}},
            ],
        }
        chk = schema.check_recipe(bad_swing, event_kind="swing")
        self.assertEqual(chk["errors"], [])
        joined = "\n".join(chk["pro_warnings"])
        self.assertIn("only 1 arc", joined)
        self.assertIn("sweep is disabled", joined)
        self.assertIn("exceeds 0.1s", joined)
        self.assertIn("< 3x appear", joined)
        self.assertIn("bright", joined)

    def test_extends_merge_and_look_override(self):
        with tempfile.TemporaryDirectory() as tmp:
            child_path = os.path.join(tmp, "child_slash.json")
            look_path = os.path.join(tmp, "jade.json")
            with open(look_path, "w", encoding="utf-8") as f:
                json.dump({"style": "ink", "palette": {"body": "#11AA66"}, "intensity": {"body": 0.9}}, f)
            with open(child_path, "w", encoding="utf-8") as f:
                json.dump({
                    "name": "child_slash",
                    "extends": "a_slash_arc",
                    "layers": [
                        {"name": "sparks", "remove": True},
                        {"name": "body", "params": {"thickness": 0.35}},
                    ],
                }, f)
            doc = schema.load_recipe(child_path)
            look = schema.load_look(look_path)
            names = [l["name"] for l in doc["layers"]]
            self.assertNotIn("sparks", names)
            plan = niagara_map.compile_recipe(doc, look=look)
            self.assertEqual(plan["style"], "ink")
            body = next(l for l in plan["layers"] if l["name"] == "body")
            self.assertEqual(body["materialPreset"], "arc-ink")
            self.assertEqual(body["userParameters"]["User.ThicknessCm"], 35.0)


class McpAndBridgeTests(unittest.TestCase):
    def test_detect_ue_installations_prefers_59_over_58(self):
        with tempfile.TemporaryDirectory() as tmp:
            man = os.path.join(tmp, "LauncherInstalled.dat")
            with open(man, "w", encoding="utf-8") as f:
                json.dump({"InstallationList": [
                    {"ArtifactId": "UE_5.8", "AppVersion": "5.8.4-Windows", "InstallLocation": r"F:\epic\UE_5.8"},
                    {"ArtifactId": "FabPlugin_5.8", "AppVersion": "5.8.0", "InstallLocation": r"F:\epic\UE_5.8"},
                    {"ArtifactId": "UE_5.9", "AppVersion": "5.9.0-Preview", "InstallLocation": r"F:\epic\UE_5.9"},
                ]}, f)
            installs = mcp_client.detect_ue_installations(man)
            self.assertEqual([x["version"] for x in installs], ["5.9", "5.8"])

    def test_detect_ue_installations_finds_sibling_build_version(self):
        with tempfile.TemporaryDirectory() as tmp:
            man = os.path.join(tmp, "LauncherInstalled.dat")
            ue58 = os.path.join(tmp, "UE_5.8")
            ue59 = os.path.join(tmp, "UE_5.9")
            os.makedirs(os.path.join(ue59, "Engine", "Build"))
            with open(os.path.join(ue59, "Engine", "Build", "Build.version"), "w", encoding="utf-8") as f:
                json.dump({"MajorVersion": 5, "MinorVersion": 9, "PatchVersion": 0, "Changelist": 61469031, "BranchName": "++UE5+Release-5.9"}, f)
            with open(man, "w", encoding="utf-8") as f:
                json.dump({"InstallationList": [
                    {"ArtifactId": "UE_5.8", "AppVersion": "5.8.4-Windows", "InstallLocation": ue58},
                ]}, f)
            installs = mcp_client.detect_ue_installations(man, extra_search_dirs=[tmp])
            self.assertEqual([x["version"] for x in installs], ["5.9", "5.8"])

    def test_setup_ue_project_mcp_updates_uproject_ini_and_mcp_json(self):
        with tempfile.TemporaryDirectory() as tmp:
            uproj = os.path.join(tmp, "MyActionGame.uproject")
            with open(uproj, "w", encoding="utf-8") as f:
                json.dump({"FileVersion": 3, "Plugins": [{"Name": "CustomPlugin", "Enabled": True}]}, f)
            with open(os.path.join(tmp, ".mcp.json"), "w", encoding="utf-8") as f:
                json.dump({"mcpServers": {"unity": {"command": "unity"}}}, f)

            res = mcp_client.setup_ue_project_mcp(tmp, port=8123)
            self.assertIn("ModelContextProtocol", res["enabledPlugins"])
            self.assertIn("NiagaraToolsets", res["enabledPlugins"])

            with open(uproj, encoding="utf-8") as f:
                up = json.load(f)
            names = {p["Name"]: p["Enabled"] for p in up["Plugins"]}
            self.assertTrue(names["ModelContextProtocol"])
            self.assertTrue(names["PythonScriptPlugin"])
            self.assertTrue(names["CustomPlugin"])

            with open(res["defaultEngineIni"], encoding="utf-8") as f:
                ini = f.read()
            self.assertIn("+AdditionalPaths=", ini)

            with open(res["defaultEditorPerProjectIni"], encoding="utf-8") as f:
                uini = f.read()
            self.assertIn("bAutoStartServer=True", uini)
            self.assertIn("ServerPortNumber=8123", uini)
            self.assertIn("ServerUrlPath=/mcp", uini)

            with open(res["mcpConfig"], encoding="utf-8") as f:
                mcp_cfg = json.load(f)
            self.assertEqual(mcp_cfg["mcpServers"]["unreal"]["url"], "http://127.0.0.1:8123/mcp")
            self.assertEqual(mcp_cfg["mcpServers"]["unity"]["command"], "unity")

            # Idempotent re-run adds 0 new plugins
            res2 = mcp_client.setup_ue_project_mcp(tmp, port=8123)
            self.assertEqual(res2["addedPlugins"], [])

    def test_mcp_client_live_http_and_sse(self):
        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_POST(self):
                ln = int(self.headers.get("Content-Length", "0"))
                req = json.loads(self.rfile.read(ln).decode("utf-8"))
                method = req.get("method")
                rid = req.get("id")
                if method == "notifications/initialized":
                    self.send_response(202)
                    self.end_headers()
                    return
                if method == "initialize":
                    body = {"jsonrpc": "2.0", "id": rid, "result": {"serverInfo": {"name": "UnrealMCP", "version": "5.9"}}}
                    self.send_response(200)
                    self.send_header("Content-Type", "application/json")
                    self.send_header("Mcp-Session-Id", "ue59-sess-1")
                    self.end_headers()
                    self.wfile.write(json.dumps(body).encode("utf-8"))
                    return
                if method == "ping":
                    resp = {"jsonrpc": "2.0", "id": rid, "result": {}}
                elif method == "tools/list":
                    resp = {"jsonrpc": "2.0", "id": rid, "result": {"tools": [
                        {"name": "niagara_set_parameter", "description": "Set Niagara user param"},
                        {"name": "editor_get_level", "description": "Current level"},
                    ]}}
                elif method == "tools/call":
                    resp = {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": "applied"}], "echo": req.get("params")}}
                else:
                    resp = {"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": "unknown"}}

                # Reply using SSE framing to verify SSE parser too
                self.send_response(200)
                self.send_header("Content-Type", "text/event-stream")
                self.end_headers()
                self.wfile.write(f"event: message\ndata: {json.dumps(resp)}\n\n".encode("utf-8"))

        srv = HTTPServer(("127.0.0.1", 0), Handler)
        th = threading.Thread(target=srv.serve_forever, daemon=True)
        th.start()
        try:
            url = f"http://127.0.0.1:{srv.server_port}/mcp"
            client = mcp_client.UnrealMcpClient(url=url)
            pong = client.ping()
            self.assertTrue(pong["ok"])
            self.assertEqual(pong["sessionId"], "ue59-sess-1")
            vfx = client.discover_vfx_tools()
            self.assertEqual(vfx["totalTools"], 2)
            self.assertEqual(vfx["vfxRelevantCount"], 1)
            called = client.call_tool("niagara_set_parameter", {"param": "User.Scale", "value": 2.0})
            self.assertEqual(called["content"][0]["text"], "applied")
        finally:
            srv.shutdown()
            srv.server_close()

    def test_take_for_unreal_filters_unity_only_and_writes_manifest(self):
        tools_assets = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "assets"))
        if tools_assets not in sys.path:
            sys.path.insert(0, tools_assets)
        import catalog

        g_tex, g_wav, g_prefab = "1" * 32, "2" * 32, "3" * 32
        with tempfile.TemporaryDirectory() as tmp:
            roots = os.path.join(tmp, "pkgs")
            cat_out = os.path.join(tmp, "cat")
            ue_proj = os.path.join(tmp, "UEProj")
            os.makedirs(roots)
            os.makedirs(ue_proj)
            upkg = os.path.join(roots, "DemoFX.unitypackage")
            prefab_yaml = f"%YAML 1.1\n--- !u!198 &1\nParticleSystem:\n  tex: {{guid: {g_tex}}}\n  sfx: {{guid: {g_wav}}}\n".encode("utf-8")
            _make_unitypackage(upkg, [
                (g_tex, "Assets/Demo/Tex/T_Slash.png", b"\x89PNG\r\n\x1a\n", f"fileFormatVersion: 2\nguid: {g_tex}\n"),
                (g_wav, "Assets/Demo/Sfx/hit.wav", b"RIFF", f"fileFormatVersion: 2\nguid: {g_wav}\n"),
                (g_prefab, "Assets/Demo/FX_Slash.prefab", prefab_yaml, f"fileFormatVersion: 2\nguid: {g_prefab}\n"),
            ])
            catalog.scan([roots], cat_out)
            res = ue_bridge.take_for_unreal("DemoFX", ["Assets/Demo/FX_Slash.prefab"], ue_proj, catalog_out=cat_out)
            rels = [x["rel"] for x in res["files"]]
            self.assertIn("Demo/Tex/T_Slash.png", rels)
            self.assertIn("Demo/Sfx/hit.wav", rels)
            self.assertIn("Assets/Demo/FX_Slash.prefab", res["skipped"])
            self.assertFalse(os.path.exists(os.path.join(ue_proj, "Content", "Bought", "DemoFX", "Demo", "Tex", "T_Slash.png.meta")))
            self.assertTrue(os.path.isfile(res["manifestPath"]))

    def test_ue_runtime_with_mock_unreal_module(self):
        # Build lightweight mock `unreal` module matching UE Python API calls used in ue_runtime.py
        class _FakeUnreal:
            def __init__(self):
                self.dirs = set()
                self.assets = {}
                self.imported = []

            class LinearColor:
                def __init__(self, r, g, b, a):
                    self.r, self.g, self.b, self.a = r, g, b, a

            class FrameRate:
                def __init__(self, numerator, denominator):
                    self.numerator, self.denominator = numerator, denominator

            class MaterialParameterCollection:
                pass

            class MaterialInstanceConstant:
                pass

            class LevelSequence:
                def set_display_rate(self, fr):
                    self.fr = fr

                def set_playback_start(self, v):
                    self.start = v

                def set_playback_end(self, v):
                    self.end = v

            class MaterialParameterCollectionFactoryNew:
                pass

            class MaterialInstanceConstantFactoryNew:
                pass

            class LevelSequenceFactoryNew:
                pass

            class AssetImportTask:
                pass

        fake = _FakeUnreal()

        class _EAL:
            @staticmethod
            def does_directory_exist(d):
                return d in fake.dirs

            @staticmethod
            def make_directory(d):
                fake.dirs.add(d)
                return True

            @staticmethod
            def does_asset_exist(p):
                return p in fake.assets

            @staticmethod
            def load_asset(p):
                return fake.assets.get(p)

            @staticmethod
            def save_asset(p):
                return True

            @staticmethod
            def duplicate_asset(src, dst):
                fake.assets[dst] = object()
                return fake.assets[dst]

        class _AT:
            @staticmethod
            def create_asset(name, pkg_path, cls, factory):
                obj = cls() if callable(cls) else object()
                fake.assets[f"{pkg_path}/{name}"] = obj
                return obj

            @staticmethod
            def import_asset_tasks(tasks):
                fake.imported.extend(tasks)

        class _ATH:
            @staticmethod
            def get_asset_tools():
                return _AT

        class _MEL:
            @staticmethod
            def set_material_instance_vector_parameter_value(mi, name, val):
                pass

            @staticmethod
            def set_material_instance_scalar_parameter_value(mi, name, val):
                pass

        class _FakeAssetData:
            def __init__(self, pkg, cls_name, obj):
                self.package_name = pkg
                self.asset_class_path = type("P", (), {"asset_name": cls_name})()
                self._obj = obj

            def get_asset(self):
                return self._obj

        class _Reg:
            @staticmethod
            def get_assets_by_path(folder, recursive=True):
                anim = type("Anim", (), {"get_play_length": lambda s: 1.25, "enable_looping": False, "get_editor_property": lambda s, k: True})()
                wav = type("Wav", (), {"duration": 0.42, "sample_rate": 48000, "num_channels": 2})()
                tex = type("Tex", (), {"blueprint_get_size_x": lambda s: 512, "blueprint_get_size_y": lambda s: 512, "srgb": True})()
                return [
                    _FakeAssetData("/Game/Bought/A_Attack", "AnimSequence", anim),
                    _FakeAssetData("/Game/Bought/S_Hit", "SoundWave", wav),
                    _FakeAssetData("/Game/Bought/T_Arc", "Texture2D", tex),
                ]

        class _ARH:
            @staticmethod
            def get_asset_registry():
                return _Reg

        fake.EditorAssetLibrary = _EAL
        fake.AssetToolsHelpers = _ATH
        fake.MaterialEditingLibrary = _MEL
        fake.AssetRegistryHelpers = _ARH

        prev = sys.modules.get("unreal")
        sys.modules["unreal"] = fake
        try:
            boot = ue_runtime.bootstrap_templates()
            self.assertIn("/Game/VfxForge/Materials/MPC_VfxForge_Body", boot["createdAssets"])

            doc = schema.load_recipe("a_slash_arc")
            plan = niagara_map.compile_recipe(doc)
            with tempfile.TemporaryDirectory() as tmp:
                baked = ue_runtime.bake_plan(plan, out_dir=tmp)
                self.assertTrue(os.path.isfile(baked["receiptPath"]))
                self.assertEqual(len(baked["layers"]), len(doc["layers"]))

                scn = sequencer_map.load_scene("t_combo")
                seq_plan = sequencer_map.compile_scene(scn)
                seq_res = ue_runtime.build_sequence(seq_plan, seq_name="SQ_ComboTest")
                self.assertEqual(seq_res["sequenceAsset"], "/Game/VfxForge/Sequences/SQ_ComboTest")

                prof = ue_runtime.profile_folder("/Game/Bought", out_dir=tmp)
                self.assertEqual(prof["engine"], "unreal")
                self.assertEqual(len(prof["clips"]), 1)
                self.assertEqual(len(prof["sounds"]), 1)
                self.assertEqual(len(prof["textures"]), 1)
                self.assertTrue(os.path.isfile(prof["file"]))
        finally:
            if prev is None:
                sys.modules.pop("unreal", None)
            else:
                sys.modules["unreal"] = prev

    def test_vfx_ue_cli_subcommands(self):
        cli = os.path.join(UNREAL_DIR, "vfx_ue.py")
        r1 = subprocess.run([sys.executable, cli, "archetypes"], capture_output=True, text=True, encoding="utf-8", check=True)
        d1 = json.loads(r1.stdout)
        self.assertIn("a_slash_arc", d1["archetypes"])
        self.assertIn("t_combo", d1["scenes"])

        r2 = subprocess.run([sys.executable, cli, "check", "--file", "a_slash_arc", "--event", "swing"], capture_output=True, text=True, encoding="utf-8", check=True)
        self.assertEqual(json.loads(r2.stdout)["errors"], [])

        r3 = subprocess.run([sys.executable, cli, "compile", "--file", "a_explosion"], capture_output=True, text=True, encoding="utf-8", check=True)
        self.assertEqual(json.loads(r3.stdout)["schemaVersion"], "vfxforge.ue.niagara.v1")

    def test_v02_portal_alignment_seq_timemap_niagara_builder_and_shot_mux(self):
        # 1. Portal trajectory alignment
        rot_down = coords.align_portal_to_trajectory((0, 0, 1000), (0, 0, 0), plane_normal="z")
        self.assertEqual(rot_down["pitch"], -180.0)
        rot_diag = coords.align_portal_to_trajectory((-300, 0, 800), (300, 0, 0), plane_normal="z")
        self.assertAlmostEqual(rot_diag["yaw"], 0.0, places=2)
        self.assertLess(rot_diag["pitch"], -90.0)

        # 2. Baked time map + segment-boundary key expansion
        segs = [(0.0, 2.0, 1.0), (2.0, 2.5, 0.25), (2.5, 5.0, 1.0)]
        self.assertAlmostEqual(ue_seq.map_time(2.5, segs), 4.0, places=4)
        self.assertAlmostEqual(ue_seq.map_time(3.5, segs), 5.0, places=4)
        expanded = ue_seq.expand_time_keys([(1.0, [0.0], "linear"), (3.0, [100.0], "linear")], 1, segs=segs)
        times = [round(k[0], 3) for k in expanded]
        self.assertIn(2.0, times)
        self.assertIn(2.5, times)

        # 3. Niagara enum aliases & value encoding
        ev = ue_niagara_builder.resolve_enum("loop", "Once")
        enc = ue_niagara_builder.encode_val(ev)
        self.assertEqual(enc["value"]["enumName"], "NewEnumerator1")
        self.assertEqual(ue_niagara_builder.encode_val(True)["value"]["value"], -1)

        # 4. Advisory-only ProRules hints (zero hard errors)
        doc_adv = {
            "name": "adv_test",
            "layers": [
                {"name": "sparks", "kind": "burst", "color": "core", "time": {"start": 0, "appear": 0.02, "fade": 0.2},
                 "params": {"count": 20, "sizeJitter": 0.0}},
                {"name": "lines", "kind": "screen", "color": "white", "time": {"start": 0, "appear": 0.02, "fade": 0.25}},
            ],
        }
        chk = schema.check_recipe(doc_adv)
        self.assertEqual(chk["errors"], [])
        wtxt = "\n".join(chk["pro_warnings"])
        self.assertIn("sizeJitter", wtxt)
        self.assertIn("screen overlay duration", wtxt)

        # 5. ue_shot.mix_and_encode offline frames -> MP4 + 4x4 contact sheet + metrics.json
        from PIL import Image
        with tempfile.TemporaryDirectory() as tmp:
            frames = os.path.join(tmp, "frames")
            os.makedirs(frames)
            for i in range(6):
                Image.new("RGB", (128, 72), (40 + i * 20, 60, 100)).save(os.path.join(frames, f"f{i+1:04d}.png"))
            mp4 = os.path.join(tmp, "out", "shot.mp4")
            sheet = os.path.join(tmp, "out", "sheet.png")
            metrics_p = os.path.join(tmp, "out", "metrics.json")
            res = ue_shot.mix_and_encode(frames, mp4, sound_cues=None, fps=12, out_sheet=sheet, out_metrics=metrics_p)
            self.assertTrue(os.path.isfile(mp4))
            self.assertGreater(os.path.getsize(mp4), 1000)
            self.assertTrue(os.path.isfile(sheet))
            with Image.open(sheet) as sim:
                self.assertEqual(sim.size, (320 * 4, 180 * 4))
            self.assertTrue(os.path.isfile(metrics_p))
            self.assertEqual(res["frameCount"], 6)

    def test_mcp_slow_task_retry(self):
        calls = {"n": 0}

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_POST(self):
                req = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))).decode("utf-8"))
                m, rid = req.get("method"), req.get("id")
                if m == "notifications/initialized":
                    self.send_response(202); self.end_headers(); return
                if m == "initialize":
                    body = {"jsonrpc": "2.0", "id": rid, "result": {"serverInfo": {"name": "UnrealMCP"}}}
                elif m == "tools/call":
                    calls["n"] += 1
                    if calls["n"] == 1:
                        body = {"jsonrpc": "2.0", "id": rid, "result": {"isError": True, "content": [{"type": "text", "text": "Editor busy with slow task"}]}}
                    else:
                        body = {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": "{\"returnValue\":\"42\"}"}]}}
                else:
                    body = {"jsonrpc": "2.0", "id": rid, "result": {}}
                raw = json.dumps(body).encode("utf-8")
                self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers(); self.wfile.write(raw)

        srv = HTTPServer(("127.0.0.1", 0), Handler)
        th = threading.Thread(target=srv.serve_forever, daemon=True)
        th.start()
        try:
            c = mcp_client.UnrealMcpClient(url=f"http://127.0.0.1:{srv.server_port}/mcp")
            res = c.call_toolset("TS", "DoWork", {}, retry_slow_task=True, max_retries=4, retry_delay=0.05)
            self.assertEqual(calls["n"], 2)
            self.assertIn("42", res["content"][0]["text"])
        finally:
            srv.shutdown(); srv.server_close()

    def test_v03_scene_runner_slowmo_segments_and_bone_aliases(self):
        # 1. Merge hitstop + slow into ordered piecewise dilation segments
        keys = [
            {"kind": "hitstop", "atSec": 1.0, "durSec": 0.1, "dilation": 0.001},
            {"kind": "slow", "atSec": 2.0, "durSec": 0.5, "dilation": 0.25},
        ]
        segs = ue_scene_runner.build_slowmo_segments(keys, 4.0)
        self.assertEqual(segs[0], (0.0, 1.0, 1.0))
        self.assertEqual(segs[1], (1.0, 1.1, 0.02))
        self.assertEqual(segs[2], (1.1, 2.0, 1.0))
        self.assertEqual(segs[3], (2.0, 2.5, 0.25))
        self.assertEqual(segs[4], (2.5, 4.0, 1.0))

        # 2. Actor bone alias parsing + StarterArt presence
        self.assertEqual(ue_scene_runner.parse_actor_bone_spec("hero.rhand"), ("hero", "hand_r"))
        self.assertEqual(ue_scene_runner.parse_actor_bone_spec("foe.head"), ("foe", "head"))
        self.assertEqual(ue_scene_runner.parse_actor_bone_spec("hero.root"), ("hero", None))

        starter_meshes = os.path.join(UNREAL_DIR, "StarterArt", "Meshes")
        self.assertTrue(os.path.isfile(os.path.join(starter_meshes, "FX_Arrow.fbx")))
        self.assertTrue(os.path.isfile(os.path.join(starter_meshes, "FX_MeteorRock.fbx")))
        self.assertTrue(os.path.isfile(os.path.join(UNREAL_DIR, "StarterArt", "Textures", "T_GroundFire_4x4.png")))

        # 3. Symbolic follow extraction from scene JSON
        scn_doc = {
            "length": 3.0,
            "actors": [{"name": "hero", "pos": [0, 0]}, {"name": "foe", "pos": [0, 3]}],
            "fx": [
                {"at": 0.5, "recipe": "a_charge", "where": "hero.rhand", "follow": True},
                {"at": 1.2, "recipe": "a_shot", "where": "hero.rhand", "to": "foe.head", "dur": 0.3},
            ],
        }
        resolved = ue_scene_runner._resolve_scene_fx_plan(scn_doc, fps=30)
        self.assertEqual(resolved["fx"][0]["followActor"], "hero")
        self.assertEqual(resolved["fx"][0]["followBone"], "hand_r")
        self.assertEqual(resolved["fx"][1]["toActor"], "foe")
        self.assertEqual(resolved["fx"][1]["toBone"], "head")

    def test_ue_vault_parsers_find_and_transitive_take(self):
        self.assertEqual(ue_vault.parse_dimensions_tag("4096x4096x1"), (4096, 4096))
        sz, ax = ue_vault.parse_approx_size_tag("120x80x240")
        self.assertEqual((sz, ax), ([120.0, 80.0, 240.0], "z"))
        self.assertEqual(ue_vault.infer_flipbook_grid("T_Fire_6x6", 1024, 1024), [6, 6])
        self.assertEqual(ue_vault.classify_asset("MaterialInstanceConstant", "/Game/Decal_Crack/MI_Crack_01", domain="MD_DeferredDecal"), "decal")
        self.assertEqual(ue_vault.classify_asset("Texture2D", "/Game/Fire_Effect_Vol_2/T_Flame", flipbook=[8, 8]), "flipbook")

        with tempfile.TemporaryDirectory() as tmp:
            vproj = os.path.join(tmp, "VaultProj")
            tproj = os.path.join(tmp, "TargetProj")
            for p in (vproj, tproj):
                os.makedirs(os.path.join(p, "Content", "PackA", "FX"), exist_ok=True)
                with open(os.path.join(p, os.path.basename(p) + ".uproject"), "w", encoding="utf-8") as f:
                    json.dump({"FileVersion": 3}, f)

            # Vault files: NS_Boom -> MI_Glow -> T_Noise
            files = {
                os.path.join(vproj, "Content", "PackA", "FX", "NS_Boom.uasset"): b"nsdata",
                os.path.join(vproj, "Content", "PackA", "FX", "NS_Boom.uexp"): b"nsexp",
                os.path.join(vproj, "Content", "PackA", "MI_Glow.uasset"): b"midata",
                os.path.join(vproj, "Content", "PackA", "T_Noise.uasset"): b"texdata",
            }
            for fp, data in files.items():
                os.makedirs(os.path.dirname(fp), exist_ok=True)
                with open(fp, "wb") as f:
                    f.write(data)

            cat_path = os.path.join(tmp, "vault_catalog.json")
            cat = {
                "schemaVersion": "vfxforge.ue.vault.v1",
                "projectRoot": vproj,
                "assets": [
                    {"path": "/Game/PackA/FX/NS_Boom", "name": "NS_Boom", "pack": "PackA", "class": "NiagaraSystem", "kind": "niagara", "emitters": 4},
                    {"path": "/Game/PackA/MI_Glow", "name": "MI_Glow", "pack": "PackA", "class": "MaterialInstanceConstant", "kind": "material", "scalars": ["Intensity"], "vectors": ["Color"]},
                    {"path": "/Game/PackA/T_Noise", "name": "T_Noise", "pack": "PackA", "class": "Texture2D", "kind": "texture", "w": 2048, "h": 2048},
                ],
                "deps": {
                    "/Game/PackA/FX/NS_Boom": ["/Game/PackA/MI_Glow"],
                    "/Game/PackA/MI_Glow": ["/Game/PackA/T_Noise"],
                },
            }
            with open(cat_path, "w", encoding="utf-8") as f:
                json.dump(cat, f)

            hits = ue_vault.find_vault_assets(cat_path, queries=["boom"], kind="niagara")
            self.assertEqual([h["path"] for h in hits], ["/Game/PackA/FX/NS_Boom"])
            param_hits = ue_vault.find_vault_assets(cat_path, param="Intensity")
            self.assertEqual([h["path"] for h in param_hits], ["/Game/PackA/MI_Glow"])

            dry = ue_vault.take_from_vault(["/Game/PackA/FX/NS_Boom.NS_Boom"], tproj, catalog_path=cat_path, dry_run=True)
            self.assertEqual(dry["resolvedPackages"], 3)
            self.assertEqual(dry["copiedFiles"], 4)
            self.assertFalse(os.path.isfile(os.path.join(tproj, "Content", "PackA", "T_Noise.uasset")))

            real = ue_vault.take_from_vault(["/Game/PackA/FX/NS_Boom"], tproj, catalog_path=cat_path, dry_run=False)
            self.assertEqual(real["copiedFiles"], 4)
            self.assertTrue(os.path.isfile(os.path.join(tproj, "Content", "PackA", "FX", "NS_Boom.uasset")))
            self.assertTrue(os.path.isfile(os.path.join(tproj, "Content", "PackA", "MI_Glow.uasset")))
            self.assertTrue(os.path.isfile(os.path.join(tproj, "Content", "PackA", "T_Noise.uasset")))

    def test_v04_ebur128_prune_selectors_and_visible_polarity(self):
        # 1. ffmpeg ebur128 parser
        sample_log = (
            "[Parsed_ebur128_0] Summary:\n"
            "  Integrated loudness:\n"
            "    I:         -16.2 LUFS\n"
            "    Threshold: -26.5 LUFS\n"
            "  True peak:\n"
            "    Peak:      -1.8 dBFS\n"
        )
        parsed = ue_shot.parse_ebur128(sample_log)
        self.assertEqual(parsed, {"lufs": -16.2, "truePeakDb": -1.8})

        # 2. Niagara emitter keep/remove selectors
        ems = ["Flash", "FrostForm", "Shards", "Smoke"]
        rem1, keep1 = ue_niagara_builder._select_prune_emitters(ems, remove_emitters=["FrostForm", "Missing"])
        self.assertEqual(rem1, ["FrostForm"])
        self.assertEqual(keep1, ["Flash", "Shards", "Smoke"])
        rem2, keep2 = ue_niagara_builder._select_prune_emitters(ems, keep_emitters=["Flash", "Shards"])
        self.assertEqual(rem2, ["FrostForm", "Smoke"])
        self.assertEqual(keep2, ["Flash", "Shards"])

        # 3. ue_seq.Seq.visible passes True=Visible directly (not inverted!)
        keys_added = []

        class _FakeCh:
            def add_key(self, fn, val):
                keys_added.append((fn.v, val))

        class _FakeSec:
            def set_range(self, a, b):
                pass

            def get_all_channels(self):
                return [_FakeCh()]

        class _FakeTr:
            def set_property_name_and_path(self, a, b):
                pass

            def add_section(self):
                return _FakeSec()

        class _FakeBind:
            def add_track(self, _):
                return _FakeTr()

        fake_seq = type("S", (), {
            "U": type("U", (), {
                "MovieSceneVisibilityTrack": object,
                "FrameNumber": lambda self, v: type("FN", (), {"v": v})(),
            })(),
            "fps": 30,
            "len": 2.0,
            "segs": None,
            "T": lambda self, t: float(t),
            "frame_of": lambda self, t: int(t * 30),
            "bind": lambda self, a: _FakeBind(),
            "full_range": lambda self, s: None,
        })()
        fake_actor = type("A", (), {
            "hidden": False,
            "set_actor_hidden_in_game": lambda self, b: setattr(self, "hidden", b),
        })()
        ue_seq.Seq.visible(fake_seq, fake_actor, [(0.0, False), (0.5, True)], hide_initially=True)
        self.assertTrue(fake_actor.hidden)
        self.assertEqual(keys_added, [(0, False), (15, True)])


class V05ParityAndRetargetTests(unittest.TestCase):
    def test_decal_strip_validates_and_compiles(self):
        recipe = {
            "name": "v05_strip_test",
            "judge": {"shape": "circle", "range": 6.0},
            "layers": [{
                "name": "crack_strip",
                "kind": "decal-strip",
                "anchor": "origin",
                "material": "alpha",
                "params": {"length": 6.0, "width": 1.4, "lift": 0.03, "taper": 0.25, "segments": 12, "scroll": 1.0, "erode": True},
                "time": {"start": 0.0, "appear": 0.05, "peak": 0.05, "sustain": 0.8, "fade": 0.3},
            }],
        }
        v = schema.check_recipe(recipe)
        self.assertEqual(v["errors"], [], v)
        plan = niagara_map.compile_recipe(recipe)
        self.assertEqual(plan["layers"][0]["niagaraTemplate"], "/Game/VfxForge/Templates/NS_VF_DecalStrip")

    def test_swirl_fatigue_and_stacked_shape_advisories(self):
        recipe = {
            "name": "v05_fatigue_warn",
            "judge": {"shape": "circle", "range": 3.0},
            "layers": [
                {"name": "s1", "kind": "shape", "anchor": "origin", "params": {"shape": "quad", "twist": 2.0, "tiling": [6, 6], "flow": [2, 0]}, "time": {"start": 0, "appear": 0.05, "peak": 0.05, "sustain": 0.5, "fade": 0.2}},
                {"name": "s2", "kind": "shape", "anchor": "origin", "params": {"shape": "disc"}, "time": {"start": 0, "appear": 0.05, "peak": 0.05, "sustain": 0.5, "fade": 0.2}},
                {"name": "s3", "kind": "shape", "anchor": "origin", "params": {"shape": "sphere"}, "time": {"start": 0, "appear": 0.05, "peak": 0.05, "sustain": 0.5, "fade": 0.2}},
            ],
        }
        res = schema.check_recipe(recipe)
        self.assertEqual(res["errors"], [], res)
        warns = "\n".join(res.get("pro_warnings", [])).lower()
        self.assertGreaterEqual(len(res.get("pro_warnings", [])), 2, res)
        self.assertIn("high-frequency swirl", warns)
        self.assertIn("stacked shape", warns)

    def test_clamp_ground_z_and_parse_loudnorm_json(self):
        self.assertEqual(ue_seq.clamp_ground_z(-15.0, min_z=0.0), 0.0)
        self.assertEqual(ue_seq.clamp_ground_z(42.0, min_z=0.0), 42.0)
        sample = 'noise\n{\n\t"input_i" : "-21.30",\n\t"input_tp" : "-2.50",\n\t"output_i" : "-16.00"\n}\n'
        parsed = ue_shot.parse_loudnorm_json(sample)
        self.assertEqual(parsed["input_i"], "-21.30")
        self.assertEqual(parsed["output_i"], "-16.00")

    def test_evaluate_retarget_report_detects_frozen_and_broken_rig(self):
        frozen = {
            "rtgPath": "/Game/Test/IKR",
            "sourceRigValid": True,
            "targetRigValid": True,
            "anims": [{"anim": "C1", "numFrames": 30, "pelvisDropCm": 2.0, "boneRotDeltaDeg": {"upperarm_l": 0.2, "thigh_l": 0.1}}],
        }
        rep_f = ue_ikrig.evaluate_retarget_report(frozen)
        self.assertFalse(rep_f["ok"])
        self.assertTrue(rep_f["anims"][0]["frozenApose"])

        bad_rig = {
            "rtgPath": "/Game/Test/IKR",
            "sourceRigValid": True,
            "targetRigValid": False,
            "tgtRig": None,
            "anims": [],
        }
        rep_r = ue_ikrig.evaluate_retarget_report(bad_rig)
        self.assertFalse(rep_r["ok"])

        good = {
            "rtgPath": "/Game/Test/IKR",
            "sourceRigValid": True,
            "targetRigValid": True,
            "anims": [{"anim": "C2", "numFrames": 30, "pelvisDropCm": 12.0, "boneRotDeltaDeg": {"upperarm_l": 45.0, "thigh_l": 30.0}}],
        }
        rep_g = ue_ikrig.evaluate_retarget_report(good)
        self.assertTrue(rep_g["ok"], rep_g)


class V06CleanRoomAndParityTests(unittest.TestCase):
    def test_ue_vault_detect_niagara_risks(self):
        risky = {
            "kind": "niagara",
            "name": "NS_Poison_Muzzle",
            "path": "/Game/Ultimate_VFX/Poison/NS_Poison_Muzzle",
            "emitterNames": ["Head", "NE_MeshBurst01", "Flare", "CausticsBurst001"],
        }
        risks = ue_vault.detect_niagara_risks(risky)
        self.assertIn("mesh-quad", risks)
        self.assertIn("screen-flare", risks)
        self.assertIn("caustics-flood", risks)
        self.assertIn("ignores-scale", risks)
        self.assertEqual(ue_vault.detect_niagara_risks({"kind": "mesh", "name": "SM_Rock", "emitterNames": ["Flare"]}), [])

    def test_fly_arc_keys_tangent_pitch_up_then_down(self):
        pts = ue_seq.fly_arc_keys([0, 0, 120], [800, 0, 90], t0=0.0, t1=1.0, arc_height=200.0, steps=10)
        self.assertEqual(len(pts), 11)
        p_start = pts[0][2][0]
        p_mid = pts[5][2][0]
        p_end = pts[-1][2][0]
        self.assertGreater(p_start, 20.0)
        self.assertLess(abs(p_mid), 5.0)
        self.assertLess(p_end, -20.0)

    def test_find_anim_gaps_and_visible_auto_prefix(self):
        gaps = ue_seq.find_anim_gaps([(0.0, 1.47), (1.91, 3.0)], total_dur=3.5)
        self.assertEqual(len(gaps), 2)
        self.assertEqual(gaps[0], (1.47, 1.91))
        self.assertEqual(gaps[1], (3.0, 3.5))

        class _FakeU:
            class FrameNumber:
                def __init__(self, v): self.v = v
            class MovieSceneVisibilityTrack:
                pass
        keys_added = []
        class _FakeChan:
            def add_key(self, fn, val): keys_added.append((fn.v, bool(val)))
        class _FakeSec:
            def get_all_channels(self): return [_FakeChan()]
        class _FakeTr:
            def set_property_name_and_path(self, a, b): pass
            def add_section(self): return _FakeSec()
        class _FakeBind:
            def add_track(self, t): return _FakeTr()
        class _FakeActor:
            def __init__(self): self.hidden = False
            def set_actor_hidden_in_game(self, b): self.hidden = b
        fake_seq = type("S", (), {
            "U": _FakeU, "segs": None, "T": lambda self, x: x, "frame_of": lambda self, x: int(round(x * 30)),
            "bind": lambda self, a: _FakeBind(), "full_range": lambda self, s: None,
        })()
        fa = _FakeActor()
        ue_seq.Seq.visible(fake_seq, fa, [(0.5, True), (1.0, False)], hide_initially=True)
        self.assertTrue(fa.hidden)
        self.assertEqual(keys_added, [(0, False), (15, True), (30, False)])

    def test_normalize_ue_path_and_mood_presets(self):
        import vfx_ue
        self.assertEqual(vfx_ue.normalize_ue_path("C:/Program Files/Git/Game/VfxForge/Maps/L_VfxTrial"), "/Game/VfxForge/Maps/L_VfxTrial")
        self.assertEqual(vfx_ue.normalize_ue_path("/Game/VfxForge/Maps/L_VfxTrial"), "/Game/VfxForge/Maps/L_VfxTrial")
        self.assertIn("sunIntensity", ue_seq.get_mood_preset("morning"))
        self.assertIn("floorRoughness", ue_seq.get_mood_preset("moonlit_wet"))

    def test_strip_tex_generator_and_sticker_smoke_advisory(self):
        tools_dir = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
        art_dir = os.path.join(tools_dir, "art")
        assets_dir = os.path.join(tools_dir, "assets")
        for p in (tools_dir, art_dir, assets_dir):
            if p not in sys.path:
                sys.path.insert(0, p)
        import strip_tex, critic, catalog
        from PIL import Image
        import numpy as np

        with tempfile.TemporaryDirectory() as td:
            out_png = os.path.join(td, "strip.png")
            info = strip_tex.make_strip(out_png, w=256, h=64, mean=0.30, style="wave")
            self.assertTrue(os.path.isfile(out_png))
            self.assertAlmostEqual(info["mean"], 0.30, delta=0.05)
            arr = np.asarray(Image.open(out_png), dtype=float) / 255.0
            self.assertLess(arr[0].mean(), 0.05)  # soft V edges

        ev = critic.evaluate_critic_card({
            "axes": {"placement_dir": 1.8, "motion_retarget": 0.2, "gamefeel_impact": 1.5, "fx_organic": 1.5, "style_identity": 1.8},
            "defects": ["retarget_broken", "floor_skidmark"],
            "topFixes": ["Fix retarget", "Remove skidmark"],
        })
        self.assertLessEqual(ev["score"], 2.0)
        self.assertEqual(ev["verdict"], "판정불가")

        row_ue = {"kind": "motion", "path": "Assets/DoubleL/FBX_Unreal_Animations/Bow/AS_Bow_Attack.fbx"}
        self.assertIn("uenative", catalog._tags(row_ue))

        rec = {
            "name": "v06_sticker_smoke",
            "judge": {"shape": "circle", "range": 3.0},
            "layers": [{"name": "steam_cloud", "kind": "shape", "anchor": "origin", "params": {"shape": "quad"}, "time": {"start": 0, "appear": 0.05, "peak": 0.05, "sustain": 0.5, "fade": 0.2}}],
        }
        chk = schema.check_recipe(rec)
        self.assertEqual(chk["errors"], [])
        self.assertTrue(any("sticker" in w.lower() for w in chk["pro_warnings"]), chk)


class V07PatchTests(unittest.TestCase):
    def test_sanitize_ue_name_and_auto_safe_prune(self):
        self.assertEqual(ue_ikrig._sanitize_ue_name("Frank_Damage@KnockDown-01"), "Frank_Damage_KnockDown_01")
        rem, kept = ue_niagara_builder._select_prune_emitters(
            ["SandCore", "leaf_STV", "Empty001", "Gravel01", "Flare_A"],
            auto_safe=True,
        )
        self.assertEqual(kept, ["SandCore"])
        self.assertEqual(set(rem), {"leaf_STV", "Empty001", "Gravel01", "Flare_A"})

    def test_detect_niagara_risks_pebble_and_foliage(self):
        risks = ue_vault.detect_niagara_risks({
            "kind": "niagara",
            "name": "NS_Hit_Rock",
            "path": "/Game/Sand/NS_Hit_Rock",
            "emitterNames": ["leaf_STV", "Gravel", "PebbleBurst"],
        })
        self.assertIn("pebble-debris", risks)
        self.assertIn("foliage-leak", risks)

    def test_evaluate_hit_contacts_and_hit_strip(self):
        good = ue_seq.evaluate_hit_contacts([
            {"label": "hit1", "at": 1.2, "atkPos": [100, 0, 100], "foePos": [140, 10, 100], "foeHitAt": 1.22},
        ])
        self.assertTrue(good["ok"], good)
        bad = ue_seq.evaluate_hit_contacts([
            {"label": "finisher", "at": 3.5, "atkPos": [0, 0, 100], "foePos": [250, 0, 100], "foeHitAt": 3.3},
        ])
        self.assertFalse(bad["ok"])
        self.assertTrue(any("UE_WHIFF" in x for x in bad["whiffs"]))
        self.assertTrue(any("CAUSALITY_MISMATCH" in x for x in bad["causalityErrors"]))

        from PIL import Image
        with tempfile.TemporaryDirectory() as td:
            fps = []
            for i in range(10):
                p = os.path.join(td, f"f{i:04d}.png")
                Image.new("RGB", (64, 36), (20 * i, 30, 40)).save(p)
                fps.append(p)
            strip = ue_shot._make_hit_strip(fps, [{"at": 0.2}, 0.5], fps=10, out_strip=os.path.join(td, "hit_strip.png"))
            self.assertIsNotNone(strip)
            with Image.open(strip) as im:
                self.assertEqual(im.size, (320 * 3, 180 * 2))


class V071PolishTests(unittest.TestCase):
    def test_ue_shot_alimiter_level_false_and_lufs_target(self):
        shot_py = open(os.path.join(UNREAL_DIR, "vf_core", "ue_shot.py"), encoding="utf-8").read()
        self.assertIn("alimiter=limit=0.87096:attack=2:release=50:level=false", shot_py)
        self.assertNotIn("alimiter=limit=0.87096:attack=2:release=50\"", shot_py)

    def test_detect_preview_materials_and_mat_scalar_param(self):
        hits = ue_seq.detect_preview_materials([
            "/Engine/EngineMaterials/WorldGridMaterial",
            "/Game/VfxForge/Materials/M_VF_DecalStrip",
            "/Engine/EditorMaterials/PreviewMaterial",
        ])
        self.assertEqual(len(hits), 2)

        added = []
        class _KI:
            AUTO = "AUTO"; LINEAR = "LINEAR"; CONSTANT = "CONSTANT"; SMART_AUTO = "SMART"
        class _Ext:
            @staticmethod
            def set_material_index(tr, idx): tr.idx = idx
            @staticmethod
            def get_material_index(tr): return getattr(tr, "idx", 0)
        class _Sec:
            def add_scalar_parameter_key(self, mpi, fn, val, layer, asset, it): added.append((mpi.name, fn.v, round(val, 2), it))
        class _Tr:
            def get_sections(self): return []
            def add_section(self): return _Sec()
        class _Bind:
            def find_tracks_by_exact_type(self, cls): return []
            def add_track(self, cls): return _Tr()
        class _MPI:
            def __init__(self, name=""): self.name = name
        class _U:
            MovieSceneComponentMaterialTrack = object
            MovieSceneMaterialTrackExtensions = _Ext
            MovieSceneKeyInterpolation = _KI
            MaterialParameterInfo = _MPI
            class FrameNumber:
                def __init__(self, v): self.v = v
        fake_seq = type("S", (), {
            "U": _U, "segs": None, "tick": 24000.0,
            "T": lambda self, x: x,
            "bind": lambda self, a: _Bind(),
            "full_range": lambda self, s: None,
        })()
        actor = type("A", (), {"static_mesh_component": object()})()
        ue_seq.Seq.mat_scalar_param(fake_seq, actor, "Fade", [(0.0, 1.0), (1.5, 0.0)], mat_index=0)
        self.assertEqual(added, [("Fade", 0, 1.0, "LINEAR"), ("Fade", 36000, 0.0, "LINEAR")])


class V08CombatFidelityTests(unittest.TestCase):
    def test_critic_v08_penalties_and_critical_caps(self):
        tools_dir = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
        if tools_dir not in sys.path:
            sys.path.insert(0, tools_dir)
        import critic

        ev1 = critic.evaluate_critic_card({
            "axes": {"placement_dir": 1.9, "motion_retarget": 1.9, "gamefeel_impact": 1.9, "fx_organic": 1.9, "style_identity": 1.9},
            "defects": ["detached_cast_origin"],
            "topFixes": ["Emit projectile from hand socket"],
        })
        self.assertLessEqual(ev1["score"], 6.5)
        self.assertEqual(ev1["criticalDefects"], ["detached_cast_origin"])
        self.assertEqual(ev1["verdict"], "개선후재검")

        ev2 = critic.evaluate_critic_card({
            "axes": {"placement_dir": 2.0, "motion_retarget": 2.0, "gamefeel_impact": 2.0, "fx_organic": 2.0, "style_identity": 2.0},
            "defects": ["combo_clip_repeat", "improper_spike_particles", "blade_no_ground_contact"],
            "topFixes": ["Use distinct clips", "Remove spike burst", "Snap blade to ground"],
        })
        self.assertLessEqual(ev2["score"], 4.5)
        self.assertEqual(ev2["verdict"], "반려")
        md = critic.format_critic_markdown({
            "axes": {"placement_dir": 2.0, "motion_retarget": 2.0, "gamefeel_impact": 2.0, "fx_organic": 2.0, "style_identity": 2.0},
            "defects": ["combo_clip_repeat", "missing_hit_anim"],
            "topFixes": ["Fix combo", "Restore hit 1"],
        })
        self.assertIn("critical", md)

    def test_evaluate_combo_sequence_catches_r7_failures(self):
        bad = ue_seq.evaluate_combo_sequence(
            clips=[
                {"clip": "Attack_C_1", "at": 0.0, "dur": 1.0, "rate": 1.0, "role": "hit1"},
                {"clip": "Attack_C_1", "at": 1.0, "dur": 1.0, "rate": 1.0, "role": "hit2"},
                {"clip": "Jump_Attack_1_End", "at": 2.8, "dur": 0.6, "rate": 2.2, "role": "uppercut"},
            ],
            hits=[
                {"label": "slam1", "at": 0.5, "clipContact": 0.88, "slam": True, "bladeZ": 72.0},
            ],
        )
        self.assertFalse(bad["ok"])
        joined = "\n".join(bad["issues"])
        self.assertIn("COMBO_DUPLICATE_CLIP", joined)
        self.assertIn("EARLY_FX_BEFORE_SWING", joined)
        self.assertIn("BLADE_NO_GROUND_CONTACT", joined)
        self.assertTrue(any("PROXY_UPPERCUT_WARNING" in w for w in bad["warnings"]))

        good = ue_seq.evaluate_combo_sequence(
            clips=[
                {"clip": "Attack04", "at": 0.0, "dur": 0.9, "rate": 1.0, "role": "slam1"},
                {"clip": "Attack02", "at": 0.9, "dur": 1.0, "rate": 1.0, "role": "slam2"},
                {"clip": "Skill03", "at": 1.9, "dur": 1.4, "rate": 1.0, "role": "slam3"},
                {"clip": "Skill01", "at": 3.3, "dur": 1.2, "rate": 1.0, "role": "uppercut"},
            ],
            hits=[
                {"label": "slam1", "at": 0.45, "clipContact": 0.44, "slam": True, "bladeZ": 18.0},
                {"label": "slam2", "at": 1.40, "clipContact": 1.39, "slam": True, "bladeZ": 12.0},
            ],
        )
        self.assertTrue(good["ok"], good)
        self.assertEqual(good["warnings"], [])

    def test_seq_blade_ribbon_rel_transform_and_hand_cast_fx(self):
        events = []

        class _Vec:
            def __init__(self, x=0.0, y=0.0, z=0.0):
                self.x, self.y, self.z = x, y, z

        class _Rot:
            def __init__(self, pitch=0.0, yaw=0.0, roll=0.0):
                self.pitch, self.yaw, self.roll = pitch, yaw, roll

        class _AttachRule:
            SNAP_TO_TARGET = "SNAP"
            KEEP_WORLD = "KEEP"

        class _Actor:
            def __init__(self, name="Act"):
                self._name = name
                self.niagara_component = object()
                self.skeletal_mesh_component = type("SK", (), {
                    "get_socket_location": lambda s, sock: _Vec(10.0, 20.0, 120.0),
                })()

            def get_name(self): return self._name
            def attach_to_component(self, comp, sock, *a): events.append(("attach", self._name, sock))
            def set_actor_relative_location(self, v, *a): events.append(("rel_loc", self._name, (v.x, v.y, v.z)))
            def set_actor_relative_rotation(self, r, *a): events.append(("rel_rot", self._name, (r.pitch, r.yaw, r.roll)))
            def set_actor_location(self, v, *a): events.append(("loc", self._name, (v.x, v.y, v.z)))

        class _U:
            Vector = _Vec
            Rotator = _Rot
            AttachmentRule = _AttachRule

        fake_u = _U()
        prev_u = sys.modules.get("unreal")
        prev_spawn = ue_seq.niagara_actor
        sys.modules["unreal"] = fake_u
        ribbon_actor = _Actor("Ribbon")
        ue_seq.niagara_actor = lambda label, system, loc=None, rot=None, scale=None, clamp_ground=False: ribbon_actor
        try:
            fake_seq = type("S", (), {
                "U": fake_u,
                "niagara": lambda self, act, at, dur, cleanup=True: events.append(("niagara", act.get_name(), at, dur, cleanup)),
                "visible": lambda self, act, keys, hide_initially=False: events.append(("visible", act.get_name(), len(keys))),
                "fly_arc": lambda self, act, p0, p1, t0, t1, **kw: events.append(("fly_arc", act.get_name(), tuple(p0), tuple(p1), t0, t1)),
            })()
            ue_seq.Seq.blade_ribbon(
                fake_seq, _Actor("Hero"), "hand_r", "/Game/NS_Trail", "Ribbon", 0.5, 1.0,
                rel_loc=(0.0, 45.0, -10.0), rel_rot=(15.0, 90.0, 0.0),
            )
            self.assertIn(("attach", "Ribbon", "hand_r"), events)
            self.assertIn(("rel_loc", "Ribbon", (0.0, 45.0, -10.0)), events)
            self.assertIn(("rel_rot", "Ribbon", (15.0, 90.0, 0.0)), events)

            res = ue_seq.Seq.hand_cast_fx(
                fake_seq, _Actor("Hero"), "hand_r", [300.0, 20.0, 110.0],
                charge_at=0.2, launch_at=0.6, hit_at=1.1,
                charge_actor=_Actor("Charge"), proj_actor=_Actor("Proj"), impact_actor=_Actor("Impact"),
            )
            self.assertEqual(res["origin"], [10.0, 20.0, 120.0])
            self.assertIn(("attach", "Charge", "hand_r"), events)
            self.assertIn(("fly_arc", "Proj", (10.0, 20.0, 120.0), (300.0, 20.0, 110.0), 0.6, 1.1), events)
            self.assertIn(("loc", "Impact", (300.0, 20.0, 110.0)), events)
        finally:
            ue_seq.niagara_actor = prev_spawn
            if prev_u is None:
                sys.modules.pop("unreal", None)
            else:
                sys.modules["unreal"] = prev_u

    def test_ue_shot_mix_and_encode_makeup_recovers_stacked_peak_lufs(self):
        import math
        import struct
        import wave
        from PIL import Image

        with tempfile.TemporaryDirectory() as td:
            fdir = os.path.join(td, "frames")
            os.makedirs(fdir, exist_ok=True)
            for i in range(30):
                Image.new("RGB", (64, 36), (12, 18, 24)).save(os.path.join(fdir, f"f{i:04d}.png"))

            wav_p = os.path.join(td, "spiky.wav")
            sr = 48000
            dur_s = 1.0
            n_samp = int(sr * dur_s)
            with wave.open(wav_p, "wb") as w:
                w.setnchannels(1)
                w.setsampwidth(2)
                w.setframerate(sr)
                frames = bytearray()
                for i in range(n_samp):
                    t = i / float(sr)
                    amp = 0.92 if 0.50 <= t <= 0.53 else 0.08
                    val = int(max(-32767, min(32767, amp * 32767.0 * math.sin(2.0 * math.pi * 220.0 * t))))
                    frames += struct.pack("<h", val)
                w.writeframes(bytes(frames))

            out_mp4 = os.path.join(td, "out.mp4")
            metrics = ue_shot.mix_and_encode(
                fdir, out_mp4,
                sound_cues=[
                    {"t": 0.1, "path": wav_p, "gain": 0.9, "noLead": True},
                    {"t": 0.5, "path": wav_p, "gain": 0.95, "noLead": True},
                    {"t": 0.5, "path": wav_p, "gain": 0.95, "noLead": True},
                    {"t": 0.5, "path": wav_p, "gain": 0.95, "noLead": True},
                ],
                duration=2.0, fps=15,
            )
            self.assertGreaterEqual(metrics["lufs"], -16.9, metrics)
            self.assertLessEqual(metrics["lufs"], -15.1, metrics)
            self.assertLessEqual(metrics["truePeakDb"], -1.1, metrics)


if __name__ == "__main__":
    unittest.main()
