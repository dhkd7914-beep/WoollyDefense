# Asset catalog and profiler (no Unity). Scans .unitypackage files (tar.gz) and loose files under the roots, records per
# asset: package, path, kind, GUID, refs, preview, and measured values (measure.py: motion length/rig, wav length/attack/
# tail/tone, effect prefab length/radius/colour, image size/alpha). Finds by words and measured filters, and takes the
# chosen asset with its GUID references into <project>/Assets/Bought/<package>/.
#   python catalog.py scan [--root <dir>...] [--out <catalog dir>]
#   python catalog.py find [words...] [--kind k] [--pkg p] [--tag t] [--min-dur s] [--max-dur s] [--tone t] [--color c] [--dedup]
#   python catalog.py take <package key> <asset path...> --project <unity project> [--scripts]
#   python catalog.py note <made file...>   (pipeline outputs → package "made"; atlas.py calls it)
# Roots/out: --root/--out, else env VFXFORGE_CATALOG_ROOTS (os.pathsep list) / VFXFORGE_CATALOG_OUT, else the JSON file
# VFXFORGE_CATALOG_CONFIG or ~/.vfxforge/catalog.json {"roots": [...], "out": "..."}, else the Unity Asset Store
# cache and ~/.vfxforge/catalog. Only changed packages/loose folders are rescanned. All text I/O is UTF-8.
# .unitypackage 안: <guid>/pathname(에셋 경로 글자), <guid>/asset(내용), <guid>/asset.meta, <guid>/preview.png(있으면).
import argparse
import contextlib
import gzip
import hashlib
import itertools
import json
import math
import os
import re
import shutil
import sys
import tarfile
import tempfile
import time

import measure



def settings(env=None):
    """(roots, out) from env vars, then the config file, then defaults."""
    env = os.environ if env is None else env
    home = env.get("USERPROFILE") or env.get("HOME") or os.path.expanduser("~")
    cfg_path = env.get("VFXFORGE_CATALOG_CONFIG") or os.path.join(home, ".vfxforge", "catalog.json")
    cfg = {}
    if os.path.exists(cfg_path):
        with open(cfg_path, encoding="utf-8") as f:
            cfg = json.load(f)
    roots = env.get("VFXFORGE_CATALOG_ROOTS")
    roots = roots.split(os.pathsep) if roots else cfg.get("roots") or [os.path.join(env.get("APPDATA", ""), "Unity", "Asset Store-5.x")]
    out = env.get("VFXFORGE_CATALOG_OUT") or cfg.get("out") or os.path.join(home, ".vfxforge", "catalog")
    return roots, out


def _out(out):
    return out or settings()[1]


# 목록 형식. 바뀌면 다음 scan이 모든 꾸러미를 다시 훑는다(2: 셰이더 그래프 JSON 참조).
VERSION = 6  # 6: UI clips by transform paths, empty previews have no colour, 3: fx info, 4: VFX Graph-only prefabs are fxprefab, 5: measured profile, loose files, false motions, dups
# YAML "guid: X", JSON "guid": "X", 셰이더 그래프 안 거른 글자 \"guid\":\"X\", 사용자 함수 파일 "m_FunctionSource": "X"
GUID = re.compile(rb'(?:guid|m_FunctionSource)\\?"?\s*:\s*\\?"?([0-9a-f]{32})')
SCRIPT_REF = re.compile(rb"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})")
TEXT_EXT = {".prefab", ".mat", ".controller", ".overrideController", ".asset", ".anim", ".unity", ".mask", ".playable",
            ".shadergraph", ".shadersubgraph", ".vfx", ".physicMaterial", ".lighting", ".mixer", ".spriteatlas"}
KIND_EXT = {
    "texture": {".png", ".tga", ".psd", ".jpg", ".jpeg", ".exr", ".tif", ".tiff", ".bmp", ".hdr", ".gif"},
    "audio": {".wav", ".ogg", ".mp3", ".aif", ".aiff", ".flac"},
    "material": {".mat"},
    "scene": {".unity"},
    "script": {".cs", ".js", ".dll", ".asmdef"},
    "shader": {".shader", ".shadergraph", ".shadersubgraph", ".hlsl", ".cginc", ".compute"},
}
MODEL_EXT = {".fbx", ".obj", ".blend", ".dae", ".3ds", ".max", ".ma", ".mb"}
MOTION_CURVES = 20
# 꾸러미 안 꾸러미(SineVFX 등: 공통 + 렌더 파이프라인별 하나 고르기)에서 URP가 아닌 갈래는 건너뛴다
OTHER_PIPELINE = re.compile(r"hdrp|built[-_ ]?in|birp", re.I)
# 유니티 내장 참조(기본 리소스·내장 셰이더 등)는 꾸러미에 없어도 정상이다
IMAGE_HEAD = 512 * 1024
BUILTIN = {"0000000000000000f000000000000000", "0000000000000000e000000000000000", "0000000000000000d000000000000000"}


def _short(name):
    s = re.sub(r"[^A-Za-z0-9]+", "", name)
    return (s or "pkg")[:40]


def _kind(path, meta, data, curves=0, motion=None):
    """motion: measured (measure.fbx/anim). A clip that moves no body (prop Take 001, UI/door .anim) is not "motion":
    FBX → "mesh", .anim → "anim" (12-11: 445 such rows were listed as motions)."""
    ext = os.path.splitext(path)[1].lower()
    if ext == ".anim":
        return "motion" if motion is None or measure.is_actor_motion(motion) else "anim"
    if ext in MODEL_EXT:
        # 옛 meta는 internalIDToNameTable에 AnimationClip(74)을 적는다. 새 meta(fileIdsGeneration 2)는 비어 있으니
        # FBX 안의 AnimationCurveNode 개수로 본다(뼈 하나에 3개 남짓, 20개 넘으면 동작이 든 것)
        animated = bool(re.search(r"^\s+74: ", meta, re.M)) or curves >= MOTION_CURVES
        if motion is not None and "bones" in motion:
            return "motion" if animated and measure.is_actor_motion(motion) else "mesh"
        return "motion" if animated else "mesh"
    if ext == ".prefab":
        # 입자계(198)나 VFX Graph(2083052967)가 들면 이펙트 프리팹. 12-11 제미나이 프로파일링: VFX Graph만 든 114개를 놓쳤었다
        return "fxprefab" if data is not None and (b"--- !u!198 " in data or b"--- !u!2083052967 " in data) else "prefab"
    for k, exts in KIND_EXT.items():
        if ext in exts:
            return k
    return "other"


def _fx_meta(data):
    """Effect prefab YAML → measure.fx (systems, looping, duration, vfxGraph, light, trail, audio, meshParticles, radius, color)."""
    return measure.fx(data)


MOTION_TAGS = [("inplace", re.compile(r"in[-_ ]?place|[_@ -]ip(?=[_. ]|$)", re.I)),
               ("rootmotion", re.compile(r"root[-_ ]?motion|[_ -]rm(?=[_. ]|$)", re.I)),
               ("combo", re.compile(r"combo", re.I))]
# recovery by file-name words (whole words: "blend" is not "end"). Event-level recovery is Unity's motion-list.
RECOVERY_WORDS = {"recover", "recovery", "end", "outro", "return", "sheath", "holster", "exit", "unequip"}
TAGS = ["inplace", "rootmotion", "combo", "recovery", "humanoid", "uenative", "looping", "vfxgraph", "light", "trail", "dup"]


def _tags(a):
    """Filter tags, English keys only (TAGS). Motion: name words + measured rig/loop. Effect: fx info. Audio: loop
    candidate. Any row: dup."""
    tags = []
    kind = a.get("kind")
    if kind == "motion":
        name = os.path.basename(a["path"])
        tags = [t for t, rx in MOTION_TAGS if rx.search(name) or (t != "combo" and rx.search(a["path"]))]
        if ENGINE_VARIANT.search(os.path.dirname(a["path"])):
            tags.append("uenative")
        words = [t.lower() for t in TOKEN.findall(os.path.splitext(name)[0])]
        if RECOVERY_WORDS & set(words) or any(w == "to" and n == "idle" for w, n in zip(words, words[1:])) or "toidle" in words:
            tags.append("recovery")
        m = a.get("motion") or {}
        if m.get("rig") == "humanoid":
            tags.append("humanoid")
        if m.get("loop"):
            tags.append("looping")
    fx = a.get("fx") or {}
    tags += [t for t, k in (("looping", "looping"), ("vfxgraph", "vfxGraph"), ("light", "light"), ("trail", "trail")) if fx.get(k)]
    if (a.get("audio") or {}).get("loop"):
        tags.append("looping")
    if a.get("dup"):
        tags.append("dup")
    return tags


def _dur(a):
    for k, f in (("fx", "duration"), ("motion", "dur"), ("audio", "dur")):
        v = (a.get(k) or {}).get(f)
        if v is not None:
            return v
    return None


def _info(a):
    """Measured values for one output line."""
    bits = []
    d = _dur(a)
    if d is not None:
        bits.append(f"{d}s")
    fx, m, au, im = a.get("fx") or {}, a.get("motion") or {}, a.get("audio") or {}, a.get("image") or {}
    if fx.get("radius"):
        bits.append(f"r{fx['radius']}m")
    if fx.get("color") or a.get("previewColor"):
        bits.append(fx.get("color") or a["previewColor"]["hex"] or "")
    if m.get("rig"):
        bits.append(m["rig"])
    if au:
        bits.append(f"attack {au.get('attackMs')}ms tail {au.get('tailSec')}s {au.get('tone')}")
    if im:
        bits.append(f"{im['w']}x{im['h']}")
    if a.get("frames"):
        bits.append(f"{a['frames']} frames")
    if a.get("dup"):
        bits.append(f"dup({a['dup']})")
    return " ".join(b for b in bits if b)


def _load(out):
    p = os.path.join(out, "assets.json")
    if os.path.exists(p):
        with open(p, encoding="utf-8") as f:
            return json.load(f)
    return {"version": VERSION, "packages": {}, "assets": []}


LOCK_STALE_SEC = 30.0   # a writer that died leaves its lock behind; others take over after this
LOCK_WAIT_SEC = 45.0


@contextlib.contextmanager
def _locked(out):
    """One writer at a time across processes: several rooms note into the same catalog at once.
    Hold it only around read-merge-write, never around measuring or unpacking."""
    os.makedirs(out, exist_ok=True)
    lock = os.path.join(out, "assets.json.lock")
    deadline = time.monotonic() + LOCK_WAIT_SEC
    denied = 0
    while True:
        try:
            fd = os.open(lock, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
            break
        except (FileExistsError, PermissionError) as e:
            # Windows answers "permission denied" while a lock is being deleted; a folder we may not write to
            # answers the same way for good, so give that up after a couple of seconds.
            denied = denied + 1 if isinstance(e, PermissionError) and not os.path.exists(lock) else 0
            if denied > 40:
                raise
            try:
                stale = time.time() - os.stat(lock).st_mtime > LOCK_STALE_SEC
            except OSError:
                stale = False   # gone again (or not readable yet): just try once more
            if stale:
                with contextlib.suppress(OSError):
                    os.remove(lock)
                continue
            if time.monotonic() > deadline:
                raise TimeoutError(f"catalog is busy: {lock}")
            time.sleep(0.05)
    try:
        os.write(fd, str(os.getpid()).encode("ascii"))
        os.close(fd)
        yield
    finally:
        with contextlib.suppress(OSError):
            os.remove(lock)


def _save(out, cat):
    os.makedirs(out, exist_ok=True)
    dst = os.path.join(out, "assets.json")
    tmp = os.path.join(out, f"assets.json.{os.getpid()}.tmp")   # per process: two writers never share a half-written file
    try:
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(cat, f, ensure_ascii=False)
        for attempt in range(40):
            try:
                os.replace(tmp, dst)
                break
            except PermissionError:   # Windows: a reader has assets.json open right now
                if attempt == 39:
                    raise
                time.sleep(0.05)
    finally:
        if os.path.exists(tmp):
            with contextlib.suppress(OSError):
                os.remove(tmp)


def _save_keeping_made(out, cat):
    """Save a catalog that was loaded a while ago (scan). Rows other processes noted meanwhile exist
    only on disk, so take the "made" rows from there instead of writing our older copy over them."""
    with _locked(out):
        disk = _load(out)
        made = (disk.get("packages") or {}).get(MADE)
        if made is not None:
            cat["packages"][MADE] = made
            cat["assets"] = [a for a in cat["assets"] if a["pkg"] != MADE] + [a for a in disk.get("assets", []) if a["pkg"] == MADE]
        _save(out, cat)


def _packages(roots):
    for root in roots:
        if not os.path.isdir(root):
            continue
        for d, _, files in os.walk(root):
            if "_catalog" in d:
                continue
            for fn in files:
                if fn.lower().endswith(".unitypackage"):
                    full = os.path.join(d, fn)
                    key = os.path.relpath(full, root).replace("\\", "/")[: -len(".unitypackage")]
                    yield key, full


class _Cat:
    """이미 읽은 머리 + 나머지 흐름을 하나의 읽기 흐름으로."""
    def __init__(self, head, rest):
        self.head, self.rest = head, rest

    def read(self, n=-1):
        if not self.head:
            return self.rest.read(n)
        r = self.head if n < 0 else self.head[:n]
        self.head = self.head[len(r):]
        if n < 0:
            return r + self.rest.read()
        return r if len(r) == n else r + self.rest.read(n - len(r))


def _members(tf):
    """(guid, 칸 이름, 멤버). <guid>/pathname·asset·asset.meta·preview.png만."""
    for m in tf:
        if not m.isfile():
            continue
        parts = m.name.replace("\\", "/").lstrip("./").split("/")
        if len(parts) == 2:
            yield parts[0], parts[1], m


def _read_members(tf):
    """{guid: {pathname, meta, data(YAML 에셋만), curves(FBX), nested(안쪽 꾸러미 items), size, preview_bytes}}.
    큰 꾸러미도 한 번 순서대로(흘려) 읽는다. pathname이 asset보다 늦게 나올 수 있어 내용의 머리로 가린다."""
    items = {}
    for guid, leaf, m in _members(tf):
        it = items.setdefault(guid, {"size": 0})
        if leaf == "pathname":
            it["pathname"] = tf.extractfile(m).read().decode("utf-8", "replace").splitlines()[0].strip()
        elif leaf == "asset.meta":
            it["meta"] = tf.extractfile(m).read().decode("utf-8", "replace")
        elif leaf == "asset":
            it["size"] = m.size
            f = tf.extractfile(m)
            head = f.read(32)
            if head.startswith(b"\x1f\x8b"):
                # 안쪽 꾸러미: 다시 흘려 읽는다(풀어 두지 않는다)
                try:
                    with tarfile.open(fileobj=_Cat(head, f), mode="r|gz") as inner:
                        it["nested"] = _read_members(inner)
                except (tarfile.TarError, OSError, EOFError, gzip.BadGzipFile) as e:
                    print(f"안쪽 꾸러미 못 읽음 {guid}: {e}", file=sys.stderr)
            elif m.size < 64 * 1024 * 1024:
                if head.startswith(b"%YAML") or head.lstrip().startswith(b"{"):
                    it["data"] = head + f.read()   # YAML 에셋, JSON(셰이더 그래프)
                elif head.startswith(b"Kaydara FBX Binary") or head.startswith(b"; FBX"):
                    it["fbx"] = measure.fbx_data(head + f.read())
                    it["curves"] = it["fbx"]["curves"]
                elif head.startswith(b"RIFF") and head[8:12] == b"WAVE":
                    it["audio"] = measure.wav(head + f.read())
                else:
                    # image header only (size); kept only when the path turns out to be a texture
                    it["image"] = measure.image_size(head + f.read(IMAGE_HEAD))
        elif leaf == "preview.png":
            it["preview_bytes"] = tf.extractfile(m).read()
    return items


def _short_for(cat, key):
    base = _short(key.split("::")[-1].split("/")[-1])
    taken = {p["short"] for k, p in cat["packages"].items() if k != key}
    short, n = base, 2
    while short in taken:
        short = f"{base[:37]}{n}"
        n += 1
    return short


def _add(cat, key, items, out, info):
    """한 꾸러미(또는 안쪽 꾸러미)의 items를 목록에 넣는다. 안쪽 꾸러미는 key::이름으로 따로 넣는다. 넣은 키 목록."""
    added, own = [], 0
    nested = {g: it for g, it in items.items() if it.get("nested") is not None and it.get("pathname")}
    for g, it in nested.items():
        name = os.path.splitext(os.path.basename(it["pathname"]))[0]
        if OTHER_PIPELINE.search(name):
            continue
        added += _add(cat, f"{key}::{name}", it["nested"], out, dict(info, inner=info.get("inner", []) + [f"{g}/asset"]))
    short = _short_for(cat, key)
    prev_dir = os.path.join(out, "previews", short)
    for guid, it in items.items():
        path = it.get("pathname")
        meta = it.get("meta", "")
        if not path or "folderAsset: yes" in meta or guid in nested or path.lower().endswith(".unitypackage"):
            continue
        data = it.get("data")
        refs = sorted({g.decode() for g in GUID.findall(data)} - {guid}) if data else []
        preview = ""
        if it.get("preview_bytes"):
            os.makedirs(prev_dir, exist_ok=True)
            preview = f"previews/{short}/{guid}.png"
            with open(os.path.join(out, preview), "wb") as f:
                f.write(it["preview_bytes"])
        motion = _motion(path, meta, data, it.get("fbx"))
        kind = _kind(path, meta, data, it.get("curves", 0), motion)
        row = {"pkg": key, "path": path, "guid": guid, "kind": kind, "bytes": it["size"], "preview": preview, "refs": refs}
        _measured(row, kind, data, motion, it.get("audio"), it.get("image"), it.get("preview_bytes"))
        cat["assets"].append(row)
        own += 1
    if own or not nested:
        cat["packages"][key] = dict(info, short=short, count=own)
        added.append(key)
    return added


def _motion(path, meta, data, fbxm):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".anim" and data:
        return measure.anim(data)
    if ext in MODEL_EXT and fbxm:
        return {**fbxm, **measure.fbx_meta(meta)}
    return None


MOTION_KEYS = ("dur", "fps", "rig", "loop", "keepXZ", "bones", "curves", "paths")


def _measured(row, kind, data, motion, audio, image, preview_bytes):
    """Put measured values on a row (English keys)."""
    if motion is not None and kind in ("motion", "anim"):
        row["motion"] = {k: motion[k] for k in MOTION_KEYS if k in motion}
    if kind == "fxprefab":
        row["fx"] = measure.fx(data)
    if audio:
        row["audio"] = audio
    if kind == "texture" and image:
        row["image"] = image
    if preview_bytes and kind in ("fxprefab", "prefab", "material"):
        pc = measure.image(preview_bytes, preview=True)
        if pc and pc["family"]:
            row["previewColor"] = {"hex": pc["hex"], "family": pc["family"]}


def scan(roots=None, out=None):
    """바뀐 꾸러미·낱 파일 폴더만 다시 훑어 assets.json을 고친다. 돌려주는 값: {scanned: [키], removed: [키]}."""
    roots = roots or settings()[0]
    out = _out(out)
    cat = _load(out)
    redo = cat.get("version") != VERSION
    cat["version"] = VERSION
    seen, scanned = set(), []
    for key, full in _packages(roots):
        st = os.stat(full)
        mine = [k for k in cat["packages"] if k == key or k.startswith(key + "::")]
        if mine and not redo and all(cat["packages"][k]["mtime"] == int(st.st_mtime) and cat["packages"][k]["size"] == st.st_size for k in mine):
            seen.update(mine)
            continue
        try:
            with tarfile.open(full, "r|gz") as tf:
                items = _read_members(tf)
        except (tarfile.TarError, OSError, EOFError) as e:
            print(f"못 읽음 {key}: {e}", file=sys.stderr)
            continue
        for k in mine:
            del cat["packages"][k]
        cat["assets"] = [a for a in cat["assets"] if not (a["pkg"] == key or a["pkg"].startswith(key + "::"))]
        added = _add(cat, key, items, out, {"path": full, "mtime": int(st.st_mtime), "size": st.st_size})
        seen.update(added)
        scanned += added
        _save_keeping_made(out, cat)
    for key, folder, files in _loose_folders(roots, out):
        sig = {"files": len(files), "size": sum(st.st_size for _, st in files), "mtime": int(max(st.st_mtime for _, st in files))}
        old = cat["packages"].get(key)
        seen.add(key)
        if old and not redo and all(old.get(k) == v for k, v in sig.items()):
            continue
        cat["assets"] = [a for a in cat["assets"] if a["pkg"] != key]
        cat["packages"].pop(key, None)
        _add_loose(cat, key, folder, files, out, sig)
        scanned.append(key)
        _save_keeping_made(out, cat)
    seen.add(MADE)
    with _locked(out):
        disk = _load(out)   # notes written while this scan ran
        if MADE in (disk.get("packages") or {}):
            cat["packages"][MADE] = disk["packages"][MADE]
            cat["assets"] = [a for a in cat["assets"] if a["pkg"] != MADE] + [a for a in disk.get("assets", []) if a["pkg"] == MADE]
        cat["assets"] = [a for a in cat["assets"] if a["pkg"] != MADE or os.path.isfile(a["path"])]   # made files since deleted
        removed = [k for k in cat["packages"] if k not in seen]
        if removed:
            for k in removed:
                del cat["packages"][k]
            cat["assets"] = [a for a in cat["assets"] if a["pkg"] in cat["packages"]]
        _mark_dups(cat)
        _save(out, cat)
    return {"scanned": scanned, "removed": removed}


ARCHIVE_EXT = {".zip", ".7z", ".rar", ".tar", ".gz"}
LOOSE_SKIP = (".unitypackage", ".meta")


def _loose_folders(roots, out):
    """Loose (non-package) files: one group per top-level folder of each root. Files directly in a root (licence notes)
    and the catalog folder are skipped. Yields (key "loose/<folder>", folder, [(file, stat)])."""
    skip = os.path.normcase(os.path.abspath(out))
    for root in roots:
        if not os.path.isdir(root):
            continue
        for top in sorted(os.listdir(root)):
            folder = os.path.join(root, top)
            if not os.path.isdir(folder) or os.path.normcase(os.path.abspath(folder)) == skip or top.startswith("_catalog"):
                continue
            files = []
            for d, dirs, names in os.walk(folder):
                dirs[:] = sorted(x for x in dirs if os.path.normcase(os.path.abspath(os.path.join(d, x))) != skip)
                for n in sorted(names):
                    if not n.lower().endswith(LOOSE_SKIP):
                        fp = os.path.join(d, n)
                        files.append((fp, os.stat(fp)))
            if files:
                yield "loose/" + top, folder, files


def _add_loose(cat, key, folder, files, out, sig):
    """Rows for loose files. Same kinds and measurements as package assets; .vdb sequences become one row per folder
    (kind vdb, frames); archives are kind archive (not opened). Images get a 128 px preview."""
    short = _short_for(cat, key)
    vdb = {}
    own = 0
    for fp, st in files:
        rel = os.path.relpath(fp, folder).replace("\\", "/")
        ext = os.path.splitext(fp)[1].lower()
        if ext == ".vdb":
            g = vdb.setdefault(os.path.dirname(rel), [0, 0])
            g[0] += 1
            g[1] += st.st_size
            continue
        cat["assets"].append(_file_row(key, fp, st, rel, short, out))
        own += 1
    for d, (frames, size) in sorted(vdb.items()):
        cat["assets"].append({"pkg": key, "path": d or ".", "guid": "", "kind": "vdb", "bytes": size, "preview": "", "refs": [], "frames": frames})
        own += 1
    cat["packages"][key] = dict(sig, path=folder, loose=True, short=short, count=own)


def _file_row(key, fp, st, rel, short, out):
    """One row for a file on disk (loose or made): kind and measurements as for package assets."""
    ext = os.path.splitext(fp)[1].lower()
    meta = ""
    if os.path.exists(fp + ".meta"):
        with open(fp + ".meta", encoding="utf-8", errors="replace") as f:
            meta = f.read()
    gm = re.search(r"^guid: ([0-9a-f]{32})", meta, re.M)
    guid = gm.group(1) if gm else ""
    data = fbxm = audio = image = None
    preview = ""
    if st.st_size < 64 * 1024 * 1024 and ext not in ARCHIVE_EXT:
        with open(fp, "rb") as f:
            raw = f.read()
        if ext in TEXT_EXT:
            data = raw
        elif ext in MODEL_EXT and (raw.startswith(b"Kaydara FBX Binary") or raw.startswith(b"; FBX")):
            fbxm = measure.fbx_data(raw)
        elif raw.startswith(b"RIFF") and raw[8:12] == b"WAVE":
            audio = measure.wav(raw)
        elif ext in KIND_EXT["texture"]:
            image = measure.image(raw)
            if image:
                tid = guid or hashlib.sha1(rel.encode("utf-8")).hexdigest()[:32]
                preview = f"previews/{short}/{tid}.png"
                os.makedirs(os.path.join(out, "previews", short), exist_ok=True)
                measure.thumbnail(raw, os.path.join(out, preview))
    refs = sorted({g.decode() for g in GUID.findall(data)} - {guid}) if data else []
    motion = _motion(rel, meta, data, fbxm)
    kind = "archive" if ext in ARCHIVE_EXT else _kind(rel, meta, data, (fbxm or {}).get("curves", 0), motion)
    row = {"pkg": key, "path": rel, "guid": guid, "kind": kind, "bytes": st.st_size, "preview": preview, "refs": refs}
    _measured(row, kind, data, motion, audio, image, None)
    return row


MADE = "made"


def note(paths, out=None):
    """Record files the pipeline made (flipbooks, textures, sounds, meshes) as package "made" (path = absolute file
    path), measured like loose files, so find lists them. Re-noting a file replaces its row. Kept across scans."""
    out = _out(out)
    cat = _load(out)
    short = (cat["packages"].get(MADE) or {}).get("short") or _short_for(cat, MADE)
    rows = []
    for p in paths:   # measuring is the slow part: do it before taking the lock
        fp = os.path.abspath(p)
        if not os.path.isfile(fp):
            continue
        rel = fp.replace("\\", "/")
        rows.append(_file_row(MADE, fp, os.stat(fp), rel, short, out))
    with _locked(out):
        cat = _load(out)   # again, under the lock: another room may have noted since
        info = cat["packages"].setdefault(MADE, {"path": "", "loose": True, "made": True, "count": 0})
        info["short"] = info.get("short") or short
        fresh = {r["path"]: r for r in rows}   # the same path given twice: the last row wins
        cat["assets"] = [a for a in cat["assets"] if not (a["pkg"] == MADE and a["path"] in fresh)]
        cat["assets"] += fresh.values()
        info["count"] = sum(1 for a in cat["assets"] if a["pkg"] == MADE)
        _save(out, cat)
    return {"noted": [r["path"] for r in rows]}


def _is_temp_path(fp, tmp_root):
    try:
        return os.path.commonpath([os.path.normcase(os.path.abspath(fp)), tmp_root]) == tmp_root
    except ValueError:
        return False


def try_note(paths, out=None):
    """Best-effort wrapper around note() for generator scripts.

    - Skips when VFXFORGE_NO_NOTE == "1".
    - Skips when out is None, VFXFORGE_CATALOG_OUT is unset, and every path lives under
      the system temp directory (prevents unit tests from polluting the real catalog).
    - Never raises into the caller; prints failure only if VFXFORGE_DEBUG_NOTE == "1".
    """
    if os.environ.get("VFXFORGE_NO_NOTE") == "1":
        return None
    if isinstance(paths, (str, os.PathLike)):
        items = [paths]
    else:
        items = list(paths or [])
    valid = []
    for p in items:
        if not p:
            continue
        fp = os.path.abspath(os.fspath(p))
        if os.path.isfile(fp):
            valid.append(fp)
    if not valid:
        return None
    if out is None and not os.environ.get("VFXFORGE_CATALOG_OUT"):
        tmp_root = os.path.normcase(os.path.abspath(tempfile.gettempdir()))
        if all(_is_temp_path(p, tmp_root) for p in valid):
            return None
    try:
        return note(valid, out=out)
    except Exception as e:
        if os.environ.get("VFXFORGE_DEBUG_NOTE") == "1":
            print("catalog note skipped:", e, file=sys.stderr)
        return None


ENGINE_VARIANT = re.compile(r"(^|[/_ -])(unreal|ue4|ue5)([/_ -]|$)", re.I)


def _mark_dups(cat):
    """row["dup"]: why this row is a copy (find --dedup hides them). Same GUID in two packages is the same asset: the
    copy in a render-pipeline (URP) variant is kept, else the newer package, else the bigger one. Motions in an Unreal
    folder are copies when the same package also has Unity motions (DoubleL FBX_Unreal_Animations)."""
    for a in cat["assets"]:
        a.pop("dup", None)
    pk = cat["packages"]
    count = {}
    for a in cat["assets"]:
        count[a["pkg"]] = count.get(a["pkg"], 0) + 1

    def rank(k):
        p = pk.get(k, {})
        return ("urp" in k.lower(), p.get("mtime", 0), count.get(k, 0), k)

    by_guid = {}
    for a in cat["assets"]:
        if a["guid"] and not pk.get(a["pkg"], {}).get("loose"):
            by_guid.setdefault(a["guid"], []).append(a)
    for rows in by_guid.values():
        pkgs = {a["pkg"] for a in rows}
        if len(pkgs) < 2:
            continue
        keep = max(pkgs, key=rank)
        for a in rows:
            if a["pkg"] != keep:
                a["dup"] = f"same asset in {keep}"
    unreal, unity = {}, {}
    for a in cat["assets"]:
        if a["kind"] == "motion":
            (unreal if ENGINE_VARIANT.search(os.path.dirname(a["path"])) else unity).setdefault(a["pkg"], []).append(a)
    for k, rows in unreal.items():
        if len(unity.get(k, [])) >= 0.5 * len(rows):
            for a in rows:
                a.setdefault("dup", "Unreal copy of the Unity motions")


# 이름을 낱말로 자른다: SWORD_Whoosh_Hit → sword, whoosh, hit / FX_DMagicCircle → fx, d, magic, circle / RR5 → rr, 5
TOKEN = re.compile(r"[A-Z]+(?=[A-Z][a-z])|[A-Z]?[a-z]+|[A-Z]+|\d+")
SHEETS_KEPT = 60


def _tokens(s):
    return {t.lower() for t in TOKEN.findall(s)}


def _same_word(w, t):
    """낱말이 같다: 같거나, 앞이 같고 끝만 조금 다르다(spark·sparks, explode·explosion은 아님)."""
    return t == w or (len(w) >= 3 and t.startswith(w)) or (len(t) >= 4 and w.startswith(t) and len(w) - len(t) <= 2)


def _level(w, name, name_tok, rest, rest_tok):
    """한 낱말이 이 에셋에 어떻게 드나: 이름의 낱말 3, 이름 속 글자 2, 폴더·꾸러미의 낱말 1, 그 속 글자 0.5, 없음 0."""
    if any(_same_word(w, t) for t in name_tok):
        return 3.0
    if w in name:
        return 2.0
    if any(_same_word(w, t) for t in rest_tok):
        return 1.0
    return 0.5 if w in rest else 0.0


def _keep(a, kind, pkg, tags, dedup, min_dur, max_dur, tone, color, rig):
    if kind and a["kind"] != kind:
        return False
    if pkg and pkg.lower() not in a["pkg"].lower():
        return False
    if dedup and a.get("dup"):
        return False
    if tags:
        have = _tags(a)
        if any((t[3:] in have) if t.startswith("no-") else (t not in have) for t in tags):
            return False
    if min_dur is not None or max_dur is not None:
        d = _dur(a)
        if d is None or (min_dur is not None and d < min_dur) or (max_dur is not None and d > max_dur):
            return False
    if tone and (a.get("audio") or {}).get("tone") != tone:
        return False
    if color:
        fams = {(a.get("previewColor") or {}).get("family"), (a.get("image") or {}).get("family")}
        c = (a.get("fx") or {}).get("color")
        if c:
            fams.add(measure.family(*(int(c[i:i + 2], 16) for i in (1, 3, 5))))
        if color not in fams:
            return False
    if rig and (a.get("motion") or {}).get("rig") != rig:
        return False
    return True


def find(words, kind=None, pkg=None, n=40, out=None, tags=None, dedup=False, min_dur=None, max_dur=None, tone=None, color=None, rig=None):
    """낱말이 모두 든 것이 먼저. 드문 낱말일수록, 이름에 낱말째 들수록 점수가 높다(white 속 hit은 낮게).
    모두 든 것이 모자라면 든 낱말 수가 같은 것끼리 낱말 묶음마다 번갈아 보인다(lightning·strike 따로 든 것이 함께 위로).
    결과 미리보기는 번호 붙여 검색마다 따로 한 장(sheet_path)에 모은다."""
    out = _out(out)
    cat = _load(out)
    words = [w.lower() for w in words]
    pool = [a for a in cat["assets"] if _keep(a, kind, pkg, tags, dedup, min_dur, max_dur, tone, color, rig)]
    if not words:
        res = sorted(pool, key=lambda a: (a["pkg"], a["path"]))[:n]
        _sheet(res, sheet_path(words, kind, pkg, out))
        return res
    cand = []
    for a in pool:
        base = os.path.basename(a["path"])
        stem = os.path.splitext(base)[0]
        rest = a["pkg"] + "/" + os.path.dirname(a["path"])
        lv = [_level(w, base.lower(), _tokens(stem), rest.lower(), _tokens(rest)) for w in words]
        if any(lv):
            cand.append((lv, a))
    # 드문 낱말 무게: 후보 가운데 그 낱말이 든 수가 적을수록 크다
    total = len(cand)
    idf = [math.log((total + 1) / (sum(1 for lv, _ in cand if lv[i] > 0) + 1)) + 1 for i in range(len(words))]
    groups = {}
    for lv, a in cand:
        hit = tuple(i for i, v in enumerate(lv) if v > 0)
        score = sum(idf[i] * lv[i] for i in hit)
        groups.setdefault(hit, []).append((score, -len(a["path"]), a))
    for g in groups.values():
        g.sort(key=lambda h: (h[0], h[1]), reverse=True)
    res = []
    # 든 낱말이 많은 묶음 먼저. 같은 수끼리는 묶음의 가장 좋은 점수 순으로 하나씩 번갈아
    for size in sorted({len(k) for k in groups}, reverse=True):
        tier = sorted((g for k, g in groups.items() if len(k) == size), key=lambda g: (g[0][0], g[0][1]), reverse=True)
        for row in itertools.zip_longest(*tier):
            res += [h[2] for h in row if h is not None]
    res = res[:n]
    _sheet(res, sheet_path(words, kind, pkg, out))
    return res


def sheet_path(words, kind=None, pkg=None, out=None):
    """검색마다 따로 두는 미리보기 모음 자리(_catalog/find/<낱말_종류_꾸러미>.png). 같은 검색만 덮어쓴다."""
    out = _out(out)
    key = "-".join(w.lower() for w in words) + (f"_{kind}" if kind else "") + (f"_{pkg}" if pkg else "")
    key = re.sub(r"[^0-9A-Za-z가-힣._-]+", "_", key).strip("_")[:80] or "find"
    return os.path.join(out, "find", key + ".png")


def _sheet(res, path, cell=128, cols=8):
    from PIL import Image, ImageDraw
    out = os.path.dirname(os.path.dirname(path))   # 목록 폴더(미리보기 경로의 기준)
    if not res:
        if os.path.exists(path):
            os.remove(path)
        return
    os.makedirs(os.path.dirname(path), exist_ok=True)
    rows = (len(res) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * cell, rows * (cell + 14)), (24, 26, 32))
    d = ImageDraw.Draw(sheet)
    for i, a in enumerate(res):
        x, y = (i % cols) * cell, (i // cols) * (cell + 14)
        if a["preview"] and os.path.exists(os.path.join(out, a["preview"])):
            try:
                im = Image.open(os.path.join(out, a["preview"])).convert("RGBA")
                im.thumbnail((cell, cell))
                bg = Image.new("RGBA", im.size, (40, 42, 50, 255))
                bg.alpha_composite(im)
                sheet.paste(bg.convert("RGB"), (x + (cell - im.width) // 2, y + (cell - im.height) // 2))
            except OSError:
                pass
        else:
            d.text((x + 6, y + cell // 2 - 6), a["kind"], fill=(140, 140, 150))
        d.text((x + 3, y + cell + 1), f"{i}. {os.path.basename(a['path'])[:18]}", fill=(230, 230, 230))
    sheet.save(path)
    # 미리보기 모음은 최근 SHEETS_KEPT장만 둔다(같은 검색은 같은 파일을 덮어쓴다)
    folder = os.path.dirname(path)
    old = sorted((os.path.join(folder, f) for f in os.listdir(folder) if f.endswith(".png")), key=os.path.getmtime, reverse=True)
    for f in old[SHEETS_KEPT:]:
        try:
            os.remove(f)
        except OSError:
            pass


def _inside(base, rel):
    """Where rel lands under base, or None when it would land outside. The path comes from inside a bought
    package, so '..' or a drive/root in it must not let the package write anywhere else on the disk."""
    root = os.path.normcase(os.path.abspath(base))
    dst = os.path.abspath(os.path.join(base, rel))
    try:
        inside = os.path.commonpath([os.path.normcase(dst), root]) == root
    except ValueError:   # another drive
        inside = False
    return dst if inside and os.path.normcase(dst) != root else None


def take(pkg, paths, project, out=None, scripts=False):
    """고른 에셋과 그것이 GUID로 참조하는 것(같은 꾸러미 안)을 <project>/Assets/Bought/<short>/…에 .meta째 쓴다.
    낱 파일(loose/…)은 파일(.meta가 있으면 함께, vdb는 그 폴더의 프레임 전부)을 복사한다."""
    out = _out(out)
    cat = _load(out)
    if pkg not in cat["packages"]:
        cands = [k for k in cat["packages"] if pkg.lower() in k.lower()]
        if len(cands) != 1:
            raise SystemExit(f"꾸러미 '{pkg}'를 모른다: {cands[:10] or '목록에 없음(scan 먼저)'}")
        pkg = cands[0]
    info = cat["packages"][pkg]
    if info.get("loose"):
        return _take_loose(cat, pkg, info, paths, project)
    mine = {a["guid"]: a for a in cat["assets"] if a["pkg"] == pkg}
    by_path = {a["path"]: a for a in mine.values()}
    # 같은 판매물의 꾸러미(바깥 꾸러미와 그 안쪽 바깥::Step_1_Core·바깥::Step_2_URP): 나눠 둔 것이라 참조를 따라 함께 꺼낸다(검토 12-12).
    # 같은 GUID가 여럿이면 고른 꾸러미, 그다음 바깥, 그다음 이름 순(늘 같은 것을 고른다)
    outer = pkg.split("::")[0]
    family = {k for k, v in cat["packages"].items() if not v.get("loose") and (k == outer or k.startswith(outer + "::"))}
    by_guid, fam = {}, {}
    for a in sorted(cat["assets"], key=lambda a: (a["pkg"] != outer, a["pkg"])):
        by_guid.setdefault(a["guid"], a)
        if a["pkg"] in family:
            fam.setdefault(a["guid"], a)
    fam.update(mine)
    warnings, want = [], []
    for p in paths:
        a = by_path.get(p) or next((x for x in mine.values() if x["path"].endswith(p)), None)
        if a is None:
            warnings.append(f"꾸러미에 없는 경로: {p}")
        else:
            want.append(a["guid"])
    # 참조를 따라간다
    todo, keep, unknown = list(want), [], set()
    while todo:
        g = todo.pop()
        if g in keep:
            continue
        a = fam.get(g)
        if a is None:
            continue
        if a["kind"] == "script" and not scripts:
            continue
        keep.append(g)
        for r in a["refs"]:
            if r in BUILTIN or r in keep:
                continue
            if r not in fam:
                other = by_guid.get(r)
                if other:
                    warnings.append(f"{a['path']} → 다른 꾸러미 {other['pkg']}의 {other['path']}(꺼내지 않음)")
                else:
                    unknown.add(r)  # 어느 꾸러미에도 없다: 유니티 패키지(UI·TMP 등)나 빠진 것(검토 I5)
                continue
            ra = fam[r]
            if ra["kind"] == "script" and not scripts:
                warnings.append(f"{a['path']} → 스크립트 {ra['path']}를 꺼내지 않았다(--scripts). 그 컴포넌트는 빠진 스크립트가 된다")
                continue
            todo.append(r)
    written, lone_scripts, outside = [], {}, set()
    groups = {}
    for g in keep:
        groups.setdefault(fam[g]["pkg"], {})[g] = fam[g]["path"]
    for gpkg in sorted(groups, key=lambda k: (k != pkg, k)):  # 고른 꾸러미 먼저
        need, ginfo = groups[gpkg], cat["packages"][gpkg]
        base = os.path.join(project, "Assets", "Bought", ginfo["short"])
        def write(tf):
            for guid, leaf, m in _members(tf):
                if guid not in need or leaf not in ("asset", "asset.meta"):
                    continue
                rel = need[guid]
                rel = rel[len("Assets/"):] if rel.startswith("Assets/") else rel
                dst = _inside(base, rel)
                if dst is None:
                    if guid not in outside:
                        outside.add(guid)
                        warnings.append(f"꺼낼 폴더 밖을 가리키는 경로라 꺼내지 않음: {need[guid]}")
                    continue
                dst += ".meta" if leaf == "asset.meta" else ""
                data = tf.extractfile(m).read()
                if leaf == "asset" and os.path.splitext(rel)[1] in TEXT_EXT:
                    for sg in SCRIPT_REF.findall(data):
                        sg = sg.decode()
                        if sg in unknown:
                            lone_scripts.setdefault(sg, need[guid])
                if os.path.exists(dst):
                    continue
                os.makedirs(os.path.dirname(dst), exist_ok=True)
                with open(dst, "wb") as f:
                    f.write(data)
                if leaf == "asset":
                    written.append(os.path.relpath(dst, project).replace("\\", "/"))

        def descend(tf, inner):
            if not inner:
                return write(tf)
            for m in tf:
                if m.name.replace("\\", "/").lstrip("./") == inner[0]:
                    with tarfile.open(fileobj=tf.extractfile(m), mode="r|gz") as sub:
                        return descend(sub, inner[1:])

        with tarfile.open(ginfo["path"], "r|gz") as tf:
            descend(tf, ginfo.get("inner", []))
    for sg, who in sorted(lone_scripts.items()):
        warnings.append(f"{who} → 스크립트 guid {sg}는 목록 어느 꾸러미에도 없다(프로젝트에 그 스크립트가 없으면 빠진 스크립트가 된다)")
    rest = len(unknown - set(lone_scripts))
    if rest:
        warnings.append(f"목록 어디에도 없는 참조 {rest}개(유니티 기본 패키지면 괜찮고, 아니면 분홍·빈 칸이 된다)")
    return {"pkg": pkg, "written": sorted(written), "warnings": warnings}


def _take_loose(cat, pkg, info, paths, project):
    rows = [a for a in cat["assets"] if a["pkg"] == pkg]
    base = os.path.join(project, "Assets", "Bought", info["short"])
    written, warnings = [], []
    for p in paths:
        a = next((x for x in rows if x["path"] == p), None) or next((x for x in rows if x["path"].endswith(p)), None)
        if a is None:
            warnings.append(f"꾸러미에 없는 경로: {p}")
            continue
        src = a["path"] if info.get("made") else os.path.join(info["path"], *a["path"].split("/"))
        if a["kind"] == "vdb":
            files = [os.path.join(src, f) for f in sorted(os.listdir(src)) if f.lower().endswith(".vdb")]
        else:
            files = [src]
        for f in files:
            rel = os.path.basename(f) if info.get("made") else os.path.relpath(f, info["path"])
            for s, extra in ((f, ""), (f + ".meta", ".meta")):
                if not os.path.exists(s):
                    continue
                dst = os.path.join(base, rel)
                dst = dst + extra if extra else dst
                if os.path.exists(dst):
                    continue
                os.makedirs(os.path.dirname(dst), exist_ok=True)
                shutil.copyfile(s, dst)
                if not extra:
                    written.append(os.path.relpath(dst, project).replace("\\", "/"))
    return {"pkg": pkg, "written": sorted(written), "warnings": warnings}


def main():
    try:
        sys.stdout.reconfigure(errors="replace")
    except AttributeError:
        pass
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("scan"); s.add_argument("--root", action="append"); s.add_argument("--out")
    f = sub.add_parser("find"); f.add_argument("words", nargs="*"); f.add_argument("--kind"); f.add_argument("--pkg")
    f.add_argument("--n", type=int, default=40); f.add_argument("--out")
    f.add_argument("--tag", action="append", help="filter by tag (repeatable), no- prefix excludes: " + ", ".join(TAGS))
    f.add_argument("--min-dur", type=float); f.add_argument("--max-dur", type=float)
    f.add_argument("--tone", choices=["sub_bass", "mid_body", "bright_crisp"]); f.add_argument("--color"); f.add_argument("--rig")
    f.add_argument("--dedup", action="store_true", help="hide copies (same asset in another package, Unreal copies)")
    f.add_argument("--ue-native", action="store_true", help="filter to Unreal-native motion clips (e.g. DoubleL FBX_Unreal_Animations)")
    t = sub.add_parser("take"); t.add_argument("pkg"); t.add_argument("paths", nargs="+"); t.add_argument("--project", required=True)
    t.add_argument("--scripts", action="store_true"); t.add_argument("--out")
    nt = sub.add_parser("note", help="record files the pipeline made"); nt.add_argument("paths", nargs="+"); nt.add_argument("--out")
    o = ap.parse_args()
    out = _out(o.out)
    if o.cmd == "scan":
        r = scan(o.root, out)
        cat = _load(out)
        print(json.dumps({"scanned": len(r["scanned"]), "removed": r["removed"], "packages": len(cat["packages"]), "assets": len(cat["assets"]),
                          "out": out}, ensure_ascii=False))
    elif o.cmd == "find":
        tags = list(o.tag or [])
        dedup = bool(o.dedup)
        if getattr(o, "ue_native", False):
            if "uenative" not in tags:
                tags.append("uenative")
            dedup = False
        res = find(o.words, o.kind, o.pkg, o.n, out, tags or None, dedup, o.min_dur, o.max_dur, o.tone, o.color, o.rig)
        for i, a in enumerate(res):
            info = _info(a)
            tg = _tags(a)
            print(f"{i}. [{a['kind']}] {a['pkg']} :: {a['path']} ({a['bytes'] // 1024} KB{' ' + info if info else ''}){' ' + ','.join(tg) if tg else ''}")
        print("preview sheet:", sheet_path(o.words, o.kind, o.pkg, out) if res else "none")
    elif o.cmd == "note":
        print(json.dumps(note(o.paths, out), ensure_ascii=False))
    else:
        r = take(o.pkg, o.paths, o.project, out, o.scripts)
        print(json.dumps(r, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()
