"""Replay a frozen WoollyDefense roster, or bake edited and new character drawings."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

ARCHIVE_SHA256 = "f18a8b9be36fe1f011df23aebbf03afe60aa5c6893f34fe183ec922110cb353c"
SPRITES = Path("Assets/WoollyDefense/Resources/Sprites")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def project_root(given):
    if given:
        return given.resolve()
    for start in (Path.cwd(), Path(__file__).resolve().parent):
        for base in (start, *start.parents):
            if (base / SPRITES).is_dir():
                return base
            if (base / "WollyDefence" / SPRITES).is_dir():
                return base / "WollyDefence"
    raise ValueError("Pass --project pointing to the Unity project.")


def resolve_unit(requested, units):
    matches = [key for key in units if key == requested or key.split("_")[0] == requested]
    if len(matches) != 1:
        raise ValueError(f"Unknown or ambiguous unit: {requested}")
    return matches[0]


def put(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.is_file() and path.read_bytes() == data:
        return
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as temp:
        tmp = Path(temp.name)
        try:
            temp.write(data)
        except BaseException:
            temp.close()
            tmp.unlink(missing_ok=True)
            raise
    try:
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)


def checked(archive, name, expected):
    data = archive.read(name)
    if digest(data) != expected:
        raise ValueError(f"Content mismatch: {name}")
    return data


def export_or_verify(args, archive, manifest, root):
    units = manifest["templates"]
    selected = {resolve_unit(key, units) for key in args.unit} if args.unit else set(units)
    folder = args.out.resolve() if args.out else root / SPRITES
    files = {rel: sha for rel, sha in manifest["files"].items() if Path(rel).stem in selected}
    mismatches = []
    for rel, sha in files.items():
        target = folder / rel
        if args.action == "export":
            put(target, checked(archive, "Runtime/" + rel, sha))
        if not target.is_file() or digest(target.read_bytes()) != sha:
            mismatches.append(rel)
    if mismatches:
        raise ValueError("Missing or changed runtime files:\n" + "\n".join(mismatches))
    if getattr(args, "masters", False):
        for key in sorted(selected):
            name = "KeyArt/" + key + ".png"
            put(folder / name, checked(archive, name, manifest["masters"][key]))
    print(f"{args.action}: {len(selected)} characters, {len(files)} PNGs verified")


def bake(args, archive, manifest):
    units = manifest["templates"]
    selection = [resolve_unit(args.template, units)] if args.template else list(units)
    if (args.master or args.new_key) and not args.template:
        raise ValueError("Use --template for an edited or new character.")
    if args.new_key and not re.fullmatch(r"[0-9]+_[A-Za-z0-9_]+", args.new_key):
        raise ValueError("Use a data key such as 10105_NewLam.")
    compiler = shutil.which("csc") or str(Path(os.environ.get("WINDIR", "C:/Windows")) /
                                          "Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    if not Path(compiler).is_file():
        raise ValueError("Baking needs the Windows .NET Framework C# compiler. Exact export needs only Python.")
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp)
        binary = work / "WoollySpriteBake.exe"
        subprocess.run([compiler, "/nologo", "/optimize", "/r:System.Drawing.dll", "/out:" + str(binary),
                        str(Path(__file__).with_name("WoollySpriteBake.cs"))], check=True)
        for key in selection:
            new_key = args.new_key or key
            prefix = "Template/" + key + "/"
            for name in archive.namelist():
                if name.startswith(prefix):
                    put(work / name, archive.read(name))
            source = work / "KeyArt" / (key + ".png")
            if args.master:
                source = args.master.resolve()
            else:
                put(source, checked(archive, "KeyArt/" + key + ".png", manifest["masters"][key]))
            frozen = digest(source.read_bytes()) == manifest["masters"][key]
            stage = work / "render"
            subprocess.run([str(binary), str(work), str(stage), key, new_key, units[key],
                            str(source), "frozen" if frozen else "edited"], check=True)
            expected_files = [rel for rel in manifest["files"] if Path(rel).stem == key]
            for rel in expected_files:
                new_rel = Path(rel).with_name(new_key + ".png")
                data = (stage / new_rel).read_bytes()
                if frozen and digest(data) != manifest["files"][rel]:
                    raise ValueError(f"Bake diverged from reference: {rel}")
            for rel in expected_files:
                new_rel = Path(rel).with_name(new_key + ".png")
                put(args.out / new_rel, (stage / new_rel).read_bytes())
    print(f"bake: {len(selection)} characters in {args.out}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, help="Unity project containing Assets and Tools")
    parser.add_argument("--revision", choices=("original", "pixel"), help="current original-ink style or legacy pixel revision")
    parser.add_argument("--pack", type=Path, help="explicit character-art-v1.zip location")
    actions = parser.add_subparsers(dest="action", required=True)
    for name in ("export", "verify"):
        p = actions.add_parser(name)
        p.add_argument("--out", type=Path, required=(name == "export"), help="Sprites output or verification root")
        p.add_argument("--unit", action="append", help="full unit key or numeric ID; repeat for subsets")
        if name == "export":
            p.add_argument("--masters", action="store_true", help="also write the transparent original drawings")
    p = actions.add_parser("bake")
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--template", help="existing character key or numeric ID")
    p.add_argument("--master", type=Path, help="transparent equal-width pose sheet")
    p.add_argument("--new-key", help="output unit key for a new character")
    args = parser.parse_args()
    if args.revision == "original" and args.pack:
        parser.error("--pack selects a legacy pixel archive.")
    if args.revision != "pixel" and not args.pack:
        tool = project_root(args.project) / "Tools/CharacterArt/original_motion.py"
        command = [sys.executable, str(tool), args.action]
        for option in ("out", "template", "master", "new_key"):
            value = getattr(args, option, None)
            if value is not None:
                command.extend(("--" + option.replace("_", "-"), str(value)))
        for unit in getattr(args, "unit", None) or []:
            command.extend(("--unit", unit))
        if getattr(args, "masters", False):
            command.append("--masters")
        subprocess.run(command, check=True)
        return
    root = (args.project or Path.cwd()).resolve() if args.pack else project_root(args.project)
    if args.pack and args.action=="verify" and not args.out:
        root=project_root(args.project)
    path = args.pack or root / "Tools/CharacterArt/character-art-v1.zip"
    if digest(path.read_bytes()) != ARCHIVE_SHA256:
        raise ValueError("The source archive differs from the frozen v1 revision.")
    with zipfile.ZipFile(path) as archive:
        manifest = json.loads(archive.read("manifest.json"))
        if args.action == "bake":
            bake(args, archive, manifest)
        else:
            export_or_verify(args, archive, manifest, root)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError, zipfile.BadZipFile) as error:
        sys.exit(str(error))
