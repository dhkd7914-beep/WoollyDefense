"""Prepare a clean Unity 6.3 host entirely from the exported, allowlisted assets and a runtime slice."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import shutil
import tarfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
FILES = ("Anchor Envelope LayerTiming VfxArticulated VfxArrayLayout VfxArrayMotion VfxForgeFloor "
         "VfxForgeInfo VfxForgeLight VfxForgeParts VfxForgePlayer VfxForgePool VfxForgeSignal VfxPlayback").split()


def put(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("xb") as writer:
        writer.write(data)


def dump(path, obj):
    put(path, (json.dumps(obj, ensure_ascii=False, indent=2) + "\n").encode())


def prepare(folder, dest):
    info = json.loads((folder/"export.json").read_text(encoding="utf-8-sig"))
    if not re.fullmatch("[a-zA-Z][a-zA-Z0-9_]*", info["id"]):
        raise ValueError("Invalid asset ID")
    source = folder/(info["id"]+".unitypackage")
    if hashlib.sha256(source.read_bytes()).hexdigest() != info["packageHash"]:
        raise ValueError("Wrong package")
    if dest.exists():
        raise FileExistsError(dest)
    dest.mkdir(parents=True)
    with tarfile.open(source, "r:gz") as package:
        entries = {m.name.strip("./"):m for m in package if m.isfile()}
        for row in info["assets"]:
            guid = row["guid"]
            if not re.fullmatch("[0-9a-f]{32}",guid):
                raise ValueError(guid)
            def read(file):
                return package.extractfile(entries[guid+"/"+file]).read()
            name = read("pathname").decode().rstrip("\x00\r\n")
            if (name != row["path"] or not name.startswith("Assets/VfxForge/Art/") or
                    ".." in PurePosixPath(name).parts or "\\" in name or ":" in name or
                    not name.endswith((".asset",".mat",".prefab",".png"))):
                raise ValueError(name)
            body = read("asset")
            meta = read("asset.meta")
            if hashlib.sha256(body).hexdigest()!=row["sha256"] or ("guid: "+guid).encode() not in meta:
                raise ValueError("Hash or GUID mismatch: "+name)
            put(dest/name,body)
            put(dest/(name+".meta"),meta)

    deps = {"com.unity.render-pipelines.universal":"17.3.0"}
    for name in ["physics","particlesystem","animation","audio","imageconversion","jsonserialize","screencapture"]:
        deps["com.unity.modules."+name]="1.0.0"
    dump(dest/"Packages/manifest.json",{"dependencies":deps})
    core = dest/"Packages/com.vfxforge.core"
    dump(core/"package.json",{"name":"com.vfxforge.core","displayName":"VfxForge · Array Runtime",
                             "version":json.loads((ROOT/"package.json").read_text())["version"],"unity":"6000.3",
                             "dependencies":deps})
    for path in ["Runtime/VfxForge.Runtime.asmdef","Shaders/Pinion.shader"]+["Runtime/"+s+".cs" for s in FILES]:
        for ext in ("",".meta"):
            put(core/(path+ext),(ROOT/(path+ext)).read_bytes())
    for f in ("Editor/ArrayProof.cs","ArrayProbe.cs"):
        put(dest/"Assets/Proof"/f,(HERE/f).read_bytes())
    put(dest/"ProjectSettings/ProjectVersion.txt",("m_EditorVersion: "+info["unity"]+"\n").encode())
    shutil.copy2(folder/"export.json",dest/"export.json")
    print(info["prefab"],len(info["assets"]),"verified, isolated project",dest)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder",type=Path)
    parser.add_argument("dest",type=Path)
    args=parser.parse_args()
    prepare(args.folder,args.dest)
