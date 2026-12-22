"""Verify a local ArtExport and create a clean host, or zip the built host without Library."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import tarfile
import zipfile

HERE = Path(__file__).resolve().parent
CORE = "Packages/com.vfxforge.core"
ASSET = re.compile(r"Assets/VfxForge/Art/(?:[^/]+/)*[^/]+\.(?:asset|prefab|mat|png|tga|exr|jpg|jpeg|fbx|obj)", re.I)
SCRIPT = re.compile(r"(?:Runtime/(?:[\w-]+/)*[\w.-]+\.(?:cs|asmdef)|Shaders/(?:[\w-]+/)*[\w.-]+\.(?:shader|hlsl|cginc))")


def read(file):
    return json.loads(file.read_text(encoding="utf-8-sig"))


def digest(data):
    return hashlib.sha256(data).hexdigest()


def safe(name, pattern):
    if not pattern.fullmatch(name) or "\\" in name or ":" in name or any(
            p in ("", ".", "..") or p.endswith((".", " ")) for p in name.split("/")):
        raise ValueError("Unexpected path: " + name)
    return name


def put(file, data):
    file.parent.mkdir(parents=True, exist_ok=True)
    with file.open("xb") as target:
        target.write(data)


def dump(file, obj):
    put(file, (json.dumps(obj, ensure_ascii=False, indent=2) + "\n").encode())


def verify(row, body, meta):
    if digest(body) != row["sha256"] or digest(meta) != row["metaSha256"]:
        raise ValueError("Asset SHA-256 mismatch: " + row["path"])
    if "guid" in row and not re.search(rb"(?m)^guid: " + row["guid"].encode() + rb"\s*$", meta):
        raise ValueError("GUID mismatch: " + row["path"])


def load_export(folder):
    info = read(folder / "export.json")
    if info.get("schema") != 2 or not info["effects"] or not info["code"] or not info["assets"]:
        raise ValueError("Expected an ArtExport schema 2 bundle")
    names = {safe(a["path"], ASSET) for a in info["assets"]}
    used = set()
    ids = set()
    for effect in info["effects"]:
        key = effect["id"]
        if (not re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]{0,63}", key)
                or key.lower() in ids or effect["prefab"] not in effect["assetPaths"]
                or not 0 < effect["poster"] < effect["life"] <= 120):
            raise ValueError("Invalid effect: " + key)
        ids.add(key.lower())
        used.update(effect["assetPaths"])
    if names != used or len(names) != len(info["assets"]):
        raise ValueError("Dependency list mismatch")
    for row in info["code"]:
        safe(row["path"], SCRIPT)
    return info


def prepare(folder, dest, info):
    if dest.exists():
        raise FileExistsError("Choose a fresh project: " + str(dest))
    source = folder / "Art.unitypackage"
    if digest(source.read_bytes()) != info["packageHash"]:
        raise ValueError("Wrong package")
    entries = {}
    with tarfile.open(source, "r:gz") as tar:
        for member in tar:
            if member.isfile():
                key = member.name.removeprefix("./")
                if key in entries:
                    raise ValueError("Duplicate entry: " + key)
                entries[key] = member
        for row in info["assets"]:
            guid = row["guid"]
            if not re.fullmatch("[0-9a-f]{32}", guid):
                raise ValueError(guid)
            def extract(suffix):
                return tar.extractfile(entries[guid + "/" + suffix]).read()
            name = extract("pathname").decode().rstrip("\x00\r\n")
            if name != row["path"]:
                raise ValueError(name)
            body, meta = extract("asset"), extract("asset.meta")
            verify(row, body, meta)
            put(dest / name, body)
            put(dest / (name + ".meta"), meta)
    for row in info["code"]:
        name = row["path"]
        body = (folder / "core" / name).read_bytes()
        meta = (folder / "core" / (name + ".meta")).read_bytes()
        verify(row, body, meta)
        put(dest / CORE / name, body)
        put(dest / CORE / (name + ".meta"), meta)
    deps = {"com.unity.render-pipelines.universal": info["urp"]}
    for item in "physics particlesystem animation audio imageconversion jsonserialize imgui".split():
        deps["com.unity.modules." + item] = "1.0.0"
    dump(dest / "Packages/manifest.json", {"dependencies": deps})
    dump(dest / CORE / "package.json", {"name": "com.vfxforge.core", "displayName": "VfxForge · Art playback",
        "version": info["coreVersion"], "unity": ".".join(info["unity"].split(".")[:2]), "dependencies": deps})
    flow=any(r.get("flow") for r in info["effects"])
    if flow:
        put(dest / "Assets/Proof/FlowProof.cs", (HERE / "FlowProof.cs").read_bytes())
    for name in ("ArtProbe.cs", "Editor/ArtProof.cs"):
        body=(HERE / name).read_bytes()
        if flow and name=="ArtProbe.cs":body=b"#define VFXFORGE_FLOW_PROOF\n"+body
        put(dest / "Assets/Proof" / name,body)
    put(dest / "ProjectSettings/ProjectVersion.txt", ("m_EditorVersion: " + info["unity"] + "\n").encode())
    put(dest / "export.json", (folder / "export.json").read_bytes())
    print(len(info["effects"]), "effects,", len(info["assets"]), "assets,", len(info["code"]), "sources verified:", dest)


def bundle(dest, info, output):
    if not (dest / "Assets/Proof/Proof.unity").is_file() or read(dest / "export.json") != info:
        raise ValueError("Build the specified host using ArtProof.Build first")
    if output.resolve().is_relative_to(dest.resolve()):
        raise ValueError("Put ZIP outside the host")
    output.parent.mkdir(parents=True, exist_ok=True)
    names = ", ".join(e["id"] for e in info["effects"])
    with zipfile.ZipFile(output, "x", zipfile.ZIP_DEFLATED) as z:
        for folder in ("Assets", "ProjectSettings", "Packages"):
            for f in sorted((dest / folder).rglob("*")):
                if f.is_file():
                    z.write(f, f.relative_to(dest).as_posix())
        z.write(dest / "export.json", "export.json")
        z.writestr("README.txt", f"Unity {info['unity']} · URP {info['urp']}\n{names}\n\n"
            "압축을 풀고 Unity Hub에서 엽니다. 최초 패키지 복원 시 네트워크가 필요할 수 있습니다.\n"
            "Assets/Proof/Proof.unity에서 Play를 누르면 자동 반복합니다. Prev, Replay, Next 버튼으로 바꿉니다.\n"
            "배경, 음향, 촬영용 정지는 제외했습니다. com.vfxforge.core는 재생용 일부입니다. 전체 패키지와 중복 설치하지 마세요.\n")
    with zipfile.ZipFile(output) as z:
        if z.testzip():
            raise ValueError("ZIP integrity check failed")
        for prefix, rows in [("", info["assets"]), (CORE + "/", info["code"])]:
            for row in rows:
                if digest(z.read(prefix + row["path"])) != row["sha256"]:
                    raise ValueError("Changed after import: " + row["path"])
    print("Verified project ZIP:", output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("dest", type=Path)
    parser.add_argument("--zip", type=Path)
    a = parser.parse_args()
    manifest = load_export(a.folder)
    if a.zip:
        bundle(a.dest, manifest, a.zip)
    else:
        prepare(a.folder, a.dest, manifest)
