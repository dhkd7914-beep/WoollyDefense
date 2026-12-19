"""Verify, export, or rebuild the original-ink character revision from its approved drawings."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import tempfile
import zipfile


TOOLS = Path(__file__).resolve().parent
SPRITES = TOOLS.parents[1] / "Assets/WoollyDefense/Resources/Sprites"


def digest(content):
    return hashlib.sha256(content).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("bake", "verify", "export"))
    parser.add_argument("--out", type=Path)
    parser.add_argument("--unit", action="append")
    parser.add_argument("--template")
    parser.add_argument("--master", type=Path)
    parser.add_argument("--new-key")
    parser.add_argument("--masters", action="store_true")
    args = parser.parse_args()
    if (args.master or args.new_key) and (args.action != "bake" or not args.template):
        parser.error("An edited drawing needs bake --template KEY.")
    if args.new_key and not re.fullmatch(r"[0-9]+_[A-Za-z0-9_]+", args.new_key):
        parser.error("Expected a character data key.")
    if args.action != "verify" and args.out is None:
        parser.error("Export and bake require an explicit --out folder.")
    pins = {line.split()[0]: line.split()[1:] for line in
            (TOOLS / "original-pose-pins.txt").read_text().splitlines() if line.strip() and not line.startswith("#")}
    hashes_path = TOOLS / "original-motion-sha256.json"
    hashes = json.loads(hashes_path.read_text()) if hashes_path.exists() else {}
    wolf_directory = TOOLS / "WolfMasters"
    wolves = json.loads((wolf_directory / "masters.json").read_text())
    boss_folder = TOOLS / "BossMasters"
    bosses = json.loads((boss_folder / "masters.json").read_text())
    out = (args.out or SPRITES).resolve()
    with zipfile.ZipFile(TOOLS / "character-art-v1.zip") as archive:
        manifest = json.loads(archive.read("manifest.json"))
        hero_folder = TOOLS / "HeroMasters"
        heroes = json.loads((hero_folder / "masters.json").read_text())
        roster = dict(manifest["templates"], **{key: "Hero" for key in heroes})
        master_hashes = dict(manifest["masters"])
        master_hashes.update({key: record["sha256"] for key, record in wolves.items()})
        master_hashes.update({key: record["sha256"] for key, record in heroes.items()})
        master_hashes.update({key: record["sha256"] for key, record in bosses.items()})
        requested = [args.template] if args.template else args.unit or list(roster)
        units = []
        for name in requested:
            hits = [key for key in roster if name in (key, key.split("_")[0])]
            if len(hits) != 1:
                parser.error("Unknown character: " + name)
            units.append(hits[0])
        files = [rel for rel in manifest["files"] if Path(rel).stem in units]
        files.extend(path for path in hashes if Path(path).stem in heroes and Path(path).stem in units)
        # The approved six-cel boss hit strips are already aligned to the new idle drawing.
        if not (args.master or args.new_key):
            for key in units:
                if key not in bosses:
                    continue
                rel = "UnitMotion/Hit/" + key + ".png"
                files.append(rel)
                if args.action == "bake":
                    (out / rel).parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(boss_folder / "Hit" / (key + ".png"), out / rel)
        if args.action == "bake" or args.masters:
            with tempfile.TemporaryDirectory() as directory:
                work = Path(directory)
                for key in units:
                    for part in ("KeyArt/" + key + ".png", *("Template/" + key + "/" + f
                               for f in ("UnitMotion.txt", "Units.txt", "poses.txt"))):
                        if key in bosses and part.startswith("KeyArt/"):
                            data = (boss_folder / (key + ".png")).read_bytes()
                        elif key in heroes and part.startswith("KeyArt/"):
                            data = (hero_folder / (key + ".png")).read_bytes()
                        elif key in heroes:
                            data = archive.read(part.replace(key, heroes[key]["template"]))
                        elif key in wolves and part.startswith("KeyArt/"):
                            data = (wolf_directory / (key + ".png")).read_bytes()
                        elif key in wolves and part.endswith("/poses.txt"):
                            data = "".join(f"{w},{h}\n" for w, h in wolves[key]["poses"]).encode("ascii")
                        else:
                            data = archive.read(part)
                        path = work / part
                        path.parent.mkdir(parents=True, exist_ok=True)
                        path.write_bytes(data)
                        if part.startswith("KeyArt/"):
                            if digest(data) != master_hashes[key]:
                                raise ValueError("Drawing checksum mismatch: " + key)
                            if args.masters:
                                (out / "KeyArt").mkdir(parents=True, exist_ok=True)
                                (out / part).write_bytes(data)
                if args.action == "bake":
                    compiler = Path(os.environ.get("WINDIR", "C:/Windows")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
                    exe = work / "OriginalMotionBake.exe"
                    subprocess.run([compiler, "/nologo", "/optimize", "/r:System.Drawing.dll",
                                    "/out:" + str(exe), TOOLS / "OriginalMotionBake.cs", TOOLS / "WolfStride.cs",
                                    TOOLS / "MonsterGaits.cs", TOOLS / "PawWalk.cs",
                                    TOOLS / "CommonWolfHindquarters.cs"], check=True)
                    def render(key):
                        target = args.new_key or key
                        family, *coords = pins.get(target.split("_")[0], pins[key.split("_")[0]])
                        if target != key:
                            shutil.copytree(work / "Template" / key, work / "Template" / target)
                        source = work / "KeyArt" / (key + ".png")
                        drawing = args.master.read_bytes() if args.master else source.read_bytes()
                        (work / "KeyArt" / (target + ".png")).write_bytes(drawing)
                        edited = key in heroes or key in bosses or digest(drawing) != master_hashes[key]
                        subprocess.run([exe, target, family, work, out, roster[key], *coords,
                                        "template=" + key, *(["edited"] if edited else []),
                                        *(["humanoid"] if key in bosses else [])], check=True)
                    with ThreadPoolExecutor(max_workers=min(4, os.cpu_count() or 1)) as pool:
                        list(pool.map(render, units))
        for rel in files:
            target = Path(rel)
            if args.action == "export":
                source = SPRITES / rel
                if digest(source.read_bytes()) != hashes[rel]:
                    raise ValueError("Changed project asset: " + rel)
                (out / rel).parent.mkdir(parents=True, exist_ok=True)
                if source.resolve() != (out / rel):
                    shutil.copyfile(source, out / rel)
            if args.action == "bake" and (args.new_key or args.master):
                target = Path(rel).with_name((args.new_key or Path(rel).stem) + ".png")
                if not (out / target).is_file():
                    raise ValueError("Missing baked drawing: " + str(target))
            elif hashes or args.action != "bake":
                if digest((out / rel).read_bytes()) != hashes[rel]:
                    raise ValueError("Revision mismatch: " + rel)
            if target.parent == Path("UnitMotion") and roster[Path(rel).stem] == "Monster":
                with (out / target).open("rb") as png:
                    header = png.read(24)
                width, height = struct.unpack(">II", header[16:24])
                if width % 12 or height != 4 * (width // 12):
                    raise ValueError(f"Expected 12 cels each for idle, attack, defeat and walk: {target}")
        print(f"{args.action}: {len(units)} characters, {len(files)} PNG files.")


if __name__ == "__main__":
    main()
