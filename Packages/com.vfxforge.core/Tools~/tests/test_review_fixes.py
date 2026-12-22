"""Regression tests for the 2026-12 code review: each case failed before its fix."""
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
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "Unreal~"))
sys.path.insert(0, os.path.join(ROOT, "Tools~", "assets"))

import catalog  # noqa: E402
import vfx_ue  # noqa: E402
from vf_core import mcp_client, schema, ue_bridge, ue_niagara_builder, ue_seq, ue_vault  # noqa: E402

CATALOG_PY = os.path.join(ROOT, "Tools~", "assets", "catalog.py")


def _png(shade=255):
    from PIL import Image
    b = io.BytesIO()
    Image.new("RGBA", (8, 8), (shade, shade, shade, 255)).save(b, "PNG")
    return b.getvalue()


def _package(path, entries):
    """entries: [(guid, pathname, data)] -> .unitypackage (tar.gz)."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with tarfile.open(path, "w:gz") as tf:
        def add(name, data):
            info = tarfile.TarInfo(name)
            info.size = len(data)
            tf.addfile(info, io.BytesIO(data))
        for guid, pathname, data in entries:
            add(f"{guid}/pathname", pathname.encode())
            add(f"{guid}/asset", data)
            add(f"{guid}/asset.meta", f"fileFormatVersion: 2\nguid: {guid}\n".encode())


class _FakeUe:
    """Stands in for the MCP client: records toolset calls, never fails."""

    def __init__(self):
        self.calls = []
        self.python = []

    def call_toolset(self, toolset, tool, args=None, retry_slow_task=True):
        self.calls.append((tool, args))
        return {"content": [{"type": "text", "text": "ok"}]}

    def execute_python(self, code, retry_slow_task=True):
        self.python.append(code)
        return "saved"


class NiagaraBatch(unittest.TestCase):
    def test_spec_values_from_json(self):
        sv = ue_niagara_builder.spec_value
        self.assertEqual(sv(0.5), 0.5)
        self.assertEqual(sv(["col", [1, 0.5, 0, 1]]), ("col", (1, 0.5, 0, 1)))
        self.assertEqual(sv(["hlsl", "1.0 - Particles.NormalizedAge"]), ("hlsl", "1.0 - Particles.NormalizedAge"))
        self.assertEqual(sv([0, 0, -980]), ("v3", (0.0, 0.0, -980.0)))
        self.assertEqual(sv([1, 1, 1, 1]), ("col", (1.0, 1.0, 1.0, 1.0)))
        with self.assertRaises(ValueError):
            sv([1, 2, 3, 4, 5])

    def test_inputs_and_user_params_are_applied(self):
        ue = _FakeUe()
        spec = json.loads(json.dumps({   # as it arrives from a spec file
            "emitters": [{"name": "Sparks", "inputs": [
                {"module": "InitializeParticle", "input": "Lifetime", "value": 0.6, "version": "1.0"},
                {"script": "ps", "module": "InitializeParticle", "input": "Color", "value": [1, 0.4, 0.1, 1]},
            ]}],
            "user": {"Strength": 2.0, "Tint": ["col", [1, 1, 1, 1]]},
        }))
        res = ue_niagara_builder.batch_apply_niagara(ue, "/Game/VfxForge/FX/NS_Test.NS_Test", spec)
        self.assertEqual(res["errors"], [])
        self.assertEqual(res["applied"], ["Sparks:Lifetime", "Sparks:Color"])
        self.assertEqual(res["userKeys"], ["Strength", "Tint"])
        tools = [t for t, _ in ue.calls]
        self.assertEqual(tools.count("SetStackInputData"), 2)
        added = next(a for t, a in ue.calls if t == "AddUserVariables")
        self.assertEqual([v["name"] for v in added["variablesToAdd"]], ["Strength", "Tint"])
        self.assertTrue(ue.python, "the system has to be saved")

    def test_failed_call_is_not_reported_as_applied(self):
        ue = _FakeUe()
        ue.call_toolset = lambda *a, **k: {"isError": True, "content": [{"type": "text", "text": "no such module"}]}
        res = ue_niagara_builder.batch_apply_niagara(ue, "/Game/NS_X", {
            "emitters": [{"name": "E", "inputs": [{"module": "M", "input": "I", "value": 1.0}]}], "user": {"A": 1.0}})
        self.assertEqual(res["applied"], [])
        self.assertEqual(res["userKeys"], [])
        self.assertEqual(len(res["errors"]), 2)


class PackagePathsStayInside(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.root = os.path.join(self.tmp, "store")
        self.out = os.path.join(self.tmp, "catalog")
        self.project = os.path.join(self.tmp, "deep", "er", "project")
        os.makedirs(self.project)
        self.bad = "Assets/../../../../../evil.png"
        self.good = "Assets/Pack/Textures/T_Ok.png"
        _package(os.path.join(self.root, "Pub", "Cat", "Evil Pack.unitypackage"),
                 [("a" * 32, self.bad, _png()), ("b" * 32, self.good, _png())])
        catalog.scan([self.root], self.out)

    def _files(self):
        return sorted(os.path.relpath(os.path.join(d, f), self.tmp).replace("\\", "/")
                      for d, _, fs in os.walk(self.tmp) for f in fs
                      if not d.startswith((self.root, self.out)))

    def test_inside_helper(self):
        base = os.path.join(self.tmp, "base")
        self.assertIsNone(catalog._inside(base, "../x.png"))
        self.assertIsNone(catalog._inside(base, "a/../../x.png"))
        self.assertIsNone(catalog._inside(base, os.path.join(self.tmp, "x.png")))
        self.assertIsNone(catalog._inside(base, "."))
        self.assertEqual(catalog._inside(base, "a/b.png"), os.path.join(os.path.abspath(base), "a", "b.png"))
        self.assertEqual(catalog._inside(base, "a/../b.png"), os.path.join(os.path.abspath(base), "b.png"))

    def test_unity_take_skips_escaping_path(self):
        r = catalog.take("Evil Pack", [self.bad, self.good], self.project, out=self.out)
        self.assertEqual(len(r["written"]), 1)
        self.assertTrue(r["written"][0].endswith("Pack/Textures/T_Ok.png"), r)
        self.assertEqual(sum("밖을 가리키는" in w for w in r["warnings"]), 1, r["warnings"])
        self.assertTrue(all(f.startswith("deep/er/project/Assets/Bought/") for f in self._files()), self._files())

    def test_unreal_take_skips_escaping_path(self):
        r = ue_bridge.take_for_unreal("Evil Pack", [self.bad, self.good], self.project, catalog_out=self.out)
        self.assertEqual([f["rel"] for f in r["files"]], ["Pack/Textures/T_Ok.png"])
        self.assertTrue(any("outside the destination" in w for w in r["warnings"]), r["warnings"])
        allowed = ("deep/er/project/Content/Bought/", "deep/er/project/Saved/VfxForge/")
        self.assertTrue(all(f.startswith(allowed) for f in self._files()), self._files())


class CatalogWritersDoNotLoseRows(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.out = os.path.join(self.tmp, "catalog")
        self.work = os.path.join(self.tmp, "work")
        os.makedirs(self.work)

    def _file(self, name, shade=200):
        p = os.path.join(self.work, name)
        with open(p, "wb") as f:
            f.write(_png(shade))
        return p

    def _made(self):
        with open(os.path.join(self.out, "assets.json"), encoding="utf-8") as f:
            cat = json.load(f)
        return sorted(os.path.basename(a["path"]) for a in cat["assets"] if a["pkg"] == catalog.MADE), cat

    def test_notes_from_many_processes_all_land(self):
        files = [self._file(f"T_Made_{i:02d}.png", 100 + i) for i in range(8)]
        env = dict(os.environ, VFXFORGE_NO_NOTE="", PYTHONDONTWRITEBYTECODE="1")
        procs = [subprocess.Popen([sys.executable, CATALOG_PY, "note", fp, "--out", self.out],
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env) for fp in files]
        for p in procs:
            _, err = p.communicate(timeout=120)
            self.assertEqual(p.returncode, 0, err.decode("utf-8", "replace"))
        names, cat = self._made()
        self.assertEqual(names, [os.path.basename(f) for f in files])
        self.assertEqual(cat["packages"][catalog.MADE]["count"], len(files))
        self.assertEqual([f for f in os.listdir(self.out) if f.endswith((".tmp", ".lock"))], [])

    def test_scan_save_keeps_rows_noted_meanwhile(self):
        catalog.note([self._file("T_First.png")], out=self.out)
        stale = catalog._load(self.out)                       # what a running scan holds in memory
        catalog.note([self._file("T_Second.png")], out=self.out)
        catalog._save_keeping_made(self.out, stale)
        names, cat = self._made()
        self.assertEqual(names, ["T_First.png", "T_Second.png"])
        self.assertEqual(cat["packages"][catalog.MADE]["count"], 2)

    def test_full_scan_keeps_made_rows_and_drops_deleted_ones(self):
        gone = self._file("T_Gone.png")
        catalog.note([self._file("T_Kept.png"), gone], out=self.out)
        os.remove(gone)
        store = os.path.join(self.tmp, "store")
        _package(os.path.join(store, "Pub", "Cat", "Pack.unitypackage"), [("c" * 32, "Assets/Pack/T.png", _png())])
        catalog.scan([store], self.out)
        names, cat = self._made()
        self.assertEqual(names, ["T_Kept.png"])
        self.assertEqual(sum(1 for a in cat["assets"] if a["pkg"] != catalog.MADE), 1)

    def test_dead_writers_lock_is_taken_over(self):
        os.makedirs(self.out)
        lock = os.path.join(self.out, "assets.json.lock")
        with open(lock, "w") as f:
            f.write("0")
        old = os.path.getmtime(lock) - catalog.LOCK_STALE_SEC - 5
        os.utime(lock, (old, old))
        catalog.note([self._file("T_After_Crash.png")], out=self.out)
        self.assertEqual(self._made()[0], ["T_After_Crash.png"])
        self.assertFalse(os.path.exists(lock))

    def test_live_lock_makes_the_next_writer_wait_then_give_up(self):
        os.makedirs(self.out)
        with open(os.path.join(self.out, "assets.json.lock"), "w") as f:
            f.write("0")
        with mock.patch.object(catalog, "LOCK_WAIT_SEC", 0.2):
            with self.assertRaises(TimeoutError):
                catalog.note([self._file("T_Blocked.png")], out=self.out)


class SlowMoTimeMap(unittest.TestCase):
    def test_contiguous_segments_map_as_before(self):
        segs = [(0.0, 2.0, 1.0), (2.0, 2.5, 0.25), (2.5, 5.0, 1.0)]
        self.assertEqual(ue_seq.normalize_segs(segs, 5.0), segs)
        for s, want in [(-0.5, 0.0), (0.0, 0.0), (1.0, 1.0), (2.0, 2.0), (2.25, 3.0), (2.5, 4.0), (3.5, 5.0), (5.0, 6.5), (6.0, 7.5)]:
            self.assertAlmostEqual(ue_seq.map_time(s, segs), want, places=6, msg=str(s))

    def test_lone_segment_is_completed_from_zero_to_length(self):
        self.assertEqual(ue_seq.normalize_segs([(1.0, 1.5, 0.25)], 3.0), [(0.0, 1.0, 1.0), (1.0, 1.5, 0.25), (1.5, 3.0, 1.0)])
        self.assertEqual(ue_seq.normalize_segs([[2.0, 2.5, 0.5], [0.5, 1.0, 0.25]]),
                         [(0.0, 0.5, 1.0), (0.5, 1.0, 0.25), (1.0, 2.0, 1.0), (2.0, 2.5, 0.5)])
        self.assertIsNone(ue_seq.normalize_segs(None))
        self.assertIsNone(ue_seq.normalize_segs([]))

    def test_gap_before_and_between_segments_runs_at_normal_speed(self):
        raw = [(1.0, 1.5, 0.25), (2.0, 2.5, 0.5)]
        full = ue_seq.normalize_segs(raw, 4.0)
        for s, want in [(0.5, 0.5), (1.0, 1.0), (1.25, 2.0), (1.5, 3.0), (1.75, 3.25), (2.0, 3.5), (2.5, 4.5), (3.0, 5.0)]:
            self.assertAlmostEqual(ue_seq.map_time(s, raw), want, places=6, msg=f"raw {s}")
            self.assertAlmostEqual(ue_seq.map_time(s, full), want, places=6, msg=f"normalized {s}")

    def test_bad_segments_are_refused(self):
        with self.assertRaises(ValueError):
            ue_seq.normalize_segs([(0.0, 2.0, 0.5), (1.0, 3.0, 0.25)])
        with self.assertRaises(ValueError):
            ue_seq.normalize_segs([(1.0, 2.0, 0.0)])
        with self.assertRaises(ValueError):
            ue_seq.normalize_segs([(-1.0, 2.0, 0.5)])

    def test_boundary_keys_cover_the_end_of_a_lone_segment(self):
        segs = ue_seq.normalize_segs([(1.0, 1.5, 0.25)], 3.0)
        times = [round(k[0], 3) for k in ue_seq.expand_time_keys([(0.0, [0.0], "linear"), (3.0, [90.0], "linear")], 1, segs=segs)]
        self.assertEqual(times, [0.0, 1.0, 1.5, 3.0])


class _Rec:
    def __init__(self):
        self.vis_keys = []
        self.section = None


def _fake_seq(rec, segs=None, fps=30):
    class Ch:
        def add_key(self, fn, val):
            rec.vis_keys.append((fn.v, bool(val)))

    class Sec:
        def set_range(self, a, b):
            pass

        def set_range_seconds(self, a, b):
            rec.section = (a, b)

        def get_all_channels(self):
            return [Ch()]

    class Tr:
        def set_property_name_and_path(self, a, b):
            pass

        def add_section(self):
            return Sec()

    class Bind:
        def add_track(self, _):
            return Tr()

    class FakeU:
        MovieSceneVisibilityTrack = object
        MovieSceneNiagaraSystemTrack = object

        @staticmethod
        def FrameNumber(v):
            return type("FN", (), {"v": v})()

    sq = ue_seq.Seq.__new__(ue_seq.Seq)
    sq.U, sq.fps, sq.len, sq.binds = FakeU, fps, 10.0, {}
    sq.segs = ue_seq.normalize_segs(segs, 10.0)
    sq.bind = lambda *a, **k: Bind()
    return sq


class _Actor:
    def __init__(self):
        self.hidden = False
        self.niagara_component = type("NC", (), {"set_auto_activate": lambda self, b: None})()

    def get_name(self):
        return "FX"

    def set_actor_hidden_in_game(self, b):
        self.hidden = b


class NiagaraCleanupKey(unittest.TestCase):
    def test_without_delay_nothing_changes(self):
        rec = _Rec()
        _fake_seq(rec).niagara(_Actor(), at=1.0, dur=0.8)
        self.assertEqual(rec.section, (1.0, 1.8))
        self.assertEqual(rec.vis_keys, [(0, False), (30, True), (54, False)])

    def test_delayed_effect_is_hidden_when_its_section_ends(self):
        rec = _Rec()
        _fake_seq(rec).niagara(_Actor(), at=1.0, dur=0.8, off=0.5)
        self.assertAlmostEqual(rec.section[0], 1.5)
        self.assertAlmostEqual(rec.section[1], 2.3)
        self.assertEqual(rec.vis_keys, [(0, False), (30, True), (69, False)])   # was hidden at frame 54, 0.5 s early

    def test_slow_motion_still_holds_the_effect_through_the_stretched_span(self):
        rec = _Rec()
        _fake_seq(rec, segs=[(1.0, 1.5, 0.25)]).niagara(_Actor(), at=1.0, dur=0.5)
        self.assertEqual(rec.vis_keys, [(0, False), (30, True), (90, False)])   # scene 1.0..1.5 plays for 2 s

    def test_scene_time_keys_are_still_mapped(self):
        rec = _Rec()
        sq = _fake_seq(rec, segs=[(1.0, 1.5, 0.25)])
        sq.visible(_Actor(), [(0.0, False), (1.5, True)])
        self.assertEqual(rec.vis_keys, [(0, False), (90, True)])


class RecipeSchema(unittest.TestCase):
    def test_unnamed_child_layers_stay_separate(self):
        parent = {"name": "p", "layers": [{"name": "core", "kind": "flash", "params": {"size": 1.0}}]}
        child = {"name": "c", "extends": "p", "layers": [
            {"kind": "burst", "params": {"count": 12}},
            {"kind": "flash", "params": {"size": 2.0}},
            {"name": "core", "params": {"size": 3.0}},
        ]}
        merged = schema._merge_recipes(parent, child)
        self.assertEqual([(l.get("name"), l["kind"]) for l in merged["layers"]], [("core", "flash"), (None, "burst"), (None, "flash")])
        self.assertEqual(merged["layers"][0]["params"]["size"], 3.0)
        self.assertEqual(merged["layers"][1]["params"], {"count": 12})

    def _strip(self, intensity, sustain=0.8):
        return {"name": "strip", "judge": {"shape": "circle", "range": 6.0}, "layers": [{
            "name": "crack", "kind": "decal-strip", "anchor": "origin", "material": "alpha",
            "params": {"length": 6.0, "width": 1.4, "lift": 0.03, "taper": 0.25, "segments": 12, "scroll": 1.0, "erode": True, "intensity": intensity},
            "time": {"start": 0.0, "appear": 0.05, "peak": 0.05, "sustain": sustain, "fade": 0.3}}]}

    def test_decal_strip_with_named_intensity_checks_without_crashing(self):
        hot = schema.check_recipe(self._strip("core"))      # Look slot "core" = 2.5
        self.assertEqual(hot["errors"], [], hot)
        self.assertTrue(any("decal-strip intensity (2.50)" in w for w in hot["pro_warnings"]), hot)
        mild = schema.check_recipe(self._strip("rim"))       # 0.9
        self.assertFalse(any("decal-strip intensity" in w for w in mild["pro_warnings"]), mild)
        num = schema.check_recipe(self._strip(2.0))
        self.assertTrue(any("decal-strip intensity (2.00)" in w for w in num["pro_warnings"]), num)

    def test_screen_layer_with_flight_sustain_checks_without_crashing(self):
        doc = {"name": "scr", "judge": {"shape": "circle", "range": 3.0}, "layers": [{
            "name": "lines", "kind": "screen", "anchor": "projectile", "params": {},
            "time": {"start": 0.0, "appear": 0.02, "peak": 0.02, "sustain": "flight", "fade": 0.05}}]}
        res = schema.check_recipe(doc)     # the answer may hold errors; it must not raise
        self.assertIn("pro_warnings", res)


class VaultProfile(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        open(os.path.join(self.tmp, "Vault.uproject"), "w").close()
        self.out = os.path.join(self.tmp, "vault_catalog.json")

    def _run(self, fake_run):
        with mock.patch.object(ue_vault.mcp_client, "setup_ue_project_mcp", return_value={}), \
             mock.patch.object(ue_vault.ue_bridge, "run_ue_python", side_effect=fake_run):
            return ue_vault.profile_vault_cli(self.tmp, out_json=self.out)

    def test_old_catalog_does_not_hide_a_failed_run(self):
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump({"totalAssets": 7}, f)
        with self.assertRaises(RuntimeError):
            self._run(lambda *a, **k: {"returncode": 1, "stdout": "crashed"})

    def test_fresh_catalog_is_returned(self):
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump({"totalAssets": 7}, f)
        old = os.path.getmtime(self.out) - 100
        os.utime(self.out, (old, old))

        def fake_run(*a, **k):
            with open(self.out, "w", encoding="utf-8") as f:
                json.dump({"totalAssets": 9}, f)
            return {"returncode": 0, "stdout": "VF_VAULT_DONE"}
        self.assertEqual(self._run(fake_run)["totalAssets"], 9)

    def test_missing_catalog_still_fails(self):
        with self.assertRaises(RuntimeError):
            self._run(lambda *a, **k: {"returncode": 1, "stdout": ""})


MSYS = "C:/Program Files/Git"


class CliPaths(unittest.TestCase):
    def _main(self, argv):
        out = io.StringIO()
        with mock.patch.object(sys, "argv", ["vfx_ue.py", *argv]), mock.patch.object(sys, "stdout", out):
            vfx_ue.main()
        return out.getvalue()

    def test_shot_undoes_git_bash_path_translation(self):
        with mock.patch.object(vfx_ue.ue_shot, "run_shot", return_value={"ok": True}) as run:
            self._main(["shot", "--seq", MSYS + "/Game/VfxForge/Seq/S1", "--map", MSYS + "/Game/VfxForge/Maps/L_A",
                        "--out-dir", "out", "--url", "http://127.0.0.1:1/mcp"])
        self.assertEqual(run.call_args.args[:2], ("/Game/VfxForge/Seq/S1", "/Game/VfxForge/Maps/L_A"))

    def test_verify_retarget_undoes_git_bash_path_translation(self):
        with mock.patch.object(vfx_ue.mcp_client, "UnrealMcpClient"), \
             mock.patch.object(vfx_ue.ue_ikrig, "verify_retarget_asset", return_value={"ok": True}) as ver:
            self._main(["verify-retarget", "--anims", f"{MSYS}/Game/A/Run, /Game/A/Hit", "--rtg", MSYS + "/Game/A/RTG",
                        "--url", "http://127.0.0.1:1/mcp"])
        self.assertEqual(ver.call_args.args[1], ["/Game/A/Run", "/Game/A/Hit"])
        self.assertEqual(ver.call_args.kwargs["rtg_path"], "/Game/A/RTG")

    def test_run_scene_undoes_git_bash_path_translation(self):
        with mock.patch.object(vfx_ue.ue_scene_runner, "run_scene", return_value={}) as run:
            self._main(["run-scene", "--file", "scene.json", "--out-dir", "out", "--map-template", MSYS + "/Game/VfxForge/Maps/L_B",
                        "--url", "http://127.0.0.1:1/mcp"])
        self.assertEqual(run.call_args.kwargs["map_template"], "/Game/VfxForge/Maps/L_B")

    def _retarget(self, result):
        with mock.patch.object(vfx_ue.mcp_client, "UnrealMcpClient"), \
             mock.patch.object(vfx_ue.ue_ikrig, "retarget_fbx_to_hero", return_value=result):
            return self._main(["retarget-fbx", "--fbx", "clip.fbx", "--url", "http://127.0.0.1:1/mcp"])

    def test_retarget_fbx_failure_exits_nonzero(self):
        for bad in ({"error": "FBX did not yield SkeletalMesh + AnimSequence"}, {"ok": False, "retargeted": []}):
            with self.assertRaises(SystemExit) as cm:
                self._retarget(bad)
            self.assertEqual(cm.exception.code, 1)

    def test_retarget_fbx_success_exits_zero(self):
        self.assertIn('"ok": true', self._retarget({"ok": True, "retargeted": ["/Game/A/Run_RT"]}))


class McpBusy(unittest.TestCase):
    def _server(self, busy_until):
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
                    if calls["n"] <= busy_until:
                        body = {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": "Editor busy with slow task"}]}}
                    else:
                        body = {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": "done"}]}}
                else:
                    body = {"jsonrpc": "2.0", "id": rid, "result": {}}
                raw = json.dumps(body).encode("utf-8")
                self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers(); self.wfile.write(raw)

        srv = HTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        return mcp_client.UnrealMcpClient(url=f"http://127.0.0.1:{srv.server_port}/mcp"), calls

    def test_still_busy_after_every_retry_raises(self):
        c, calls = self._server(busy_until=99)
        with self.assertRaises(RuntimeError) as cm:
            c.call_toolset("TS", "DoWork", {}, retry_slow_task=True, max_retries=3, retry_delay=0.01)
        self.assertIn("slow task", str(cm.exception))
        self.assertEqual(calls["n"], 3)

    def test_busy_then_free_returns_the_result(self):
        c, calls = self._server(busy_until=2)
        res = c.call_toolset("TS", "DoWork", {}, retry_slow_task=True, max_retries=3, retry_delay=0.01)
        self.assertEqual(res["content"][0]["text"], "done")
        self.assertEqual(calls["n"], 3)

    def test_caller_who_opted_out_of_retries_gets_the_raw_answer(self):
        c, _ = self._server(busy_until=99)
        res = c.call_toolset("TS", "DoWork", {}, retry_slow_task=False)
        self.assertIn("slow task", res["content"][0]["text"])


if __name__ == "__main__":
    unittest.main()
