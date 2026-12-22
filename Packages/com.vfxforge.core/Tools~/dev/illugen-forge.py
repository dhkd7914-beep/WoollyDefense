"""Build an editable IlluGen graph through the same local stdio server registered in Codex.
Run with the illugen-mcp virtual environment. Only --render starts IlluGen and exports.
"""
import argparse
import asyncio
import base64
import hashlib
import json
import os
import subprocess
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT = Path(__file__).resolve().parents[2]
LOCAL = Path(os.environ["LOCALAPPDATA"])
DEFAULT_SERVER = LOCAL / "VfxForge/illugen-mcp-0.1.1/illugen-stdio.py"
DEFAULT_EXE = LOCAL / "Programs/JangaFX/IlluGen-1.2.1/IlluGen.exe"


def stage(args):
    """Import one explicit render and build an isolated alternate take. Keep the original unmodified."""
    out = args.out.resolve()
    receipt = json.loads((out / "project_render.json").read_text(encoding="utf-8"))
    outputs = [Path(f).resolve(strict=True) for f in receipt["files"] if f.lower().endswith(".png")]
    if not receipt.get("ok") or len(outputs) != 1 or not outputs[0].is_relative_to(out / "export"):
        raise ValueError("This comparison requires one successful PNG export inside the output directory")
    host = args.unity.resolve(strict=True)
    target = out / "variant"
    if target.exists():
        raise FileExistsError(target)
    stage_cmd = ["pwsh", "-NoProfile", "-File", str(Path(__file__).with_name("import-vfx-exports.ps1")),
                 "-Project", str(host), "-Set", "IlluGenTrial", "-InputFile", str(outputs[0])]
    result = subprocess.run(stage_cmd, check=True, stdout=subprocess.PIPE, encoding="utf-8-sig")
    manifest = json.loads(result.stdout)
    asset = manifest[0]["asset"]
    target.mkdir()
    (target / "import.json").write_text(result.stdout, encoding="utf-8")
    brief_dir = ROOT / "Samples~/Briefs"
    brief = json.loads((brief_dir / "eclipse.json").read_text(encoding="utf-8-sig"))
    additions = json.loads((ROOT / "Samples~/IlluGen/eclipse-layers.json").read_text(encoding="utf-8"))
    brief["scene"] = (brief_dir / brief["scene"]).resolve().as_posix()
    brief["timeline"] = "Assets/VfxForge/Sequences/TrilogyEclipseTrial.playable"
    for i, original in enumerate(brief["recipes"]):
        source = (brief_dir / original).resolve()
        if source.stem not in additions:
            brief["recipes"][i] = source.as_posix()
            continue
        spec = json.loads(source.read_text(encoding="utf-8-sig"))
        for layer in additions.pop(source.stem):
            spec["layers"].append({**layer, "texture": {"file": asset}})
        (target / source.name).write_text(json.dumps(spec, ensure_ascii=False, indent=2), encoding="utf-8")
        brief["recipes"][i] = source.name
    if additions:
        raise ValueError(f"Recipes missing in original: {list(additions)}")
    variant = target / "eclipse.json"
    variant.write_text(json.dumps(brief, ensure_ascii=False, indent=2), encoding="utf-8")
    print(variant)


async def create(args):
    out = args.out.resolve()
    path = out / (args.graph.stem + ".illugen")
    data = json.loads(args.graph.read_text(encoding="utf-8-sig"))
    out.mkdir(parents=True, exist_ok=False)
    server = StdioServerParameters(command=sys.executable, args=["-s", str(args.server.resolve())],
                                  env={"ILLUGEN_EXE": str(args.exe.resolve())})
    async with stdio_client(server) as (reader, writer), ClientSession(reader, writer) as client:
        await client.initialize()

        async def call(tool, **kwargs):
            result = await client.call_tool(tool, kwargs)
            texts = [i.text for i in result.content if i.type == "text"]
            for index, item in enumerate(result.content):
                if item.type == "image" and item.mimeType == "image/png":
                    (out / f"{tool}_{index}.png").write_bytes(base64.b64decode(item.data))
            if result.isError or not texts:
                raise RuntimeError(f"{tool} failed: {texts}")
            answer = json.loads(texts[0])
            if answer.get("warnings"):
                print(answer["warnings"], flush=True)
            if tool in ("illugen_status", "project_validate", "project_render", "project_screenshot"):
                (out / (tool + ".json")).write_text(json.dumps(answer, indent=2), encoding="utf-8")
                print(tool, answer, flush=True)
            if answer.get("ok") is False:
                raise RuntimeError(f"{tool} failed: {answer}")
            if tool == "project_validate" and answer.get("offline_issues"):
                raise RuntimeError(f"Invalid graph: {answer}")
            return answer

        status = await call("illugen_status")
        if args.render and not status["installed"]:
            raise RuntimeError("IlluGen not found")
        project = {"path": str(path)}
        await call("project_new", **project)
        size = "_" + str(data.get("resolution", 1024))
        await call("project_set_settings", **project, frames_per_second=60,
                   default_texture_width=size, default_texture_height=size)
        for label, kind, position, params in data["nodes"]:
            if kind.startswith("Export_"):
                name = params.get("filename", "")
                if not name.isidentifier() or "directory" in params:
                    raise ValueError("Use a plain export identifier and no custom directory")
            await call("node_add", **project, node_type=kind, label=label, position=position, params=params)
        for src, output, dest, pin in data["links"]:
            await call("link_add", **project, from_node=src, from_pin=output, to_node=dest, to_pin=pin)
        for label, stops in data.get("gradients", {}).items():
            await call("gradient_set", **project, node_id=label, stops=stops)
        for label, settings in data.get("curves", {}).items():
            for name, keys in settings.items():
                await call("curve_set", **project, node_id=label, curve=name, points=keys)
        for label, settings in data.get("splines", {}).items():
            await call("spline_set", **project, node_id=label, points=settings["points"],
                       closed=settings.get("closed", False))
        await call("project_validate", **project, engine=False)
        if args.render:
            result = await call("project_render", **project, output_dir=str(out / "export"),
                                preview=False, timeout_s=55)
            if not result.get("items_written") or not result.get("files"):
                raise RuntimeError("IlluGen did not write a file")
            # IlluGen 1.2.1 can log a successful Write for an unsuccessful GPU download.
            # Verify actual products for static exports instead of trusting that counter.
            written = {Path(f).name.casefold() for f in result["files"]
                       if Path(f).is_file() and Path(f).stat().st_size > 0}
            expected = [f"{e['filename']}.{e['file_type']}".casefold() for e in result["exports"]
                        if not e.get("sequence") and e.get("file_type") in {"Png", "Obj", "Fbx"}]
            if len(expected) != len(set(expected)) or not set(expected).issubset(written):
                raise RuntimeError(f"Missing or duplicate IlluGen products: {sorted(set(expected)-written)}")


def fingerprint(args):
    """Refuse a stale or edited run. A new graph or changed tool needs a fresh --out."""
    out = args.out.resolve(strict=True)
    def sha(path):
        with path.open("rb") as source:
            return hashlib.file_digest(source, "sha256").hexdigest()
    receipt = out / "project_render.json"
    data = json.loads(receipt.read_text(encoding="utf-8"))
    if not data.get("ok") or not data.get("files"):
        raise ValueError("No completed render to reuse")
    products = [out / (args.graph.stem + ".illugen"), receipt, out / "illugen_status.json"]
    for name in data["files"]:
        f = Path(name).resolve(strict=True)
        if not f.is_relative_to(out / "export") or f.stat().st_size == 0:
            raise ValueError(f"Unexpected IlluGen output: {f}")
        products.append(f)
    return {"graph":sha(args.graph), "illugen":sha(args.exe), "server":sha(args.server),
            "builder":sha(Path(__file__)), "products":{str(p.relative_to(out)):sha(p) for p in products}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--graph", type=Path, default=ROOT / "Samples~/IlluGen/corona.json")
    parser.add_argument("--out", type=Path, required=True, help="New directory for one run")
    parser.add_argument("--server", type=Path, default=DEFAULT_SERVER)
    parser.add_argument("--exe", type=Path, default=Path(os.getenv("ILLUGEN_EXE", DEFAULT_EXE)))
    parser.add_argument("--render", action="store_true", help="Export through the GPU. Can start the 30-day trial.")
    parser.add_argument("--cached", action="store_true", help="With --render reuse only an unchanged, verified run")
    parser.add_argument("--unity", type=Path, help="Stage the eclipse comparison in this closed Unity host")
    parser.add_argument("--reuse-render", action="store_true", help="Stage this run's previous MCP receipt")
    args = parser.parse_args()
    if args.reuse_render and (args.render or not args.unity):
        parser.error("--reuse-render requires --unity and conflicts with --render")
    if args.unity and not (args.render or args.reuse_render):
        parser.error("--unity needs --render or --reuse-render")
    if args.cached and not args.render:
        parser.error("--cached needs --render")
    marker = args.out / "render-fingerprint.json"
    if args.cached and args.out.exists():
        if not marker.is_file() or fingerprint(args) != json.loads(marker.read_text(encoding="utf-8")):
            parser.error("Changed or unverified render. Keep this run and choose a new --out")
        print("Verified render cache hit", args.out)
    elif not args.reuse_render:
        asyncio.run(create(args))
        if args.cached:
            marker.write_text(json.dumps(fingerprint(args), indent=2), encoding="utf-8")
    if args.unity:
        stage(args)
