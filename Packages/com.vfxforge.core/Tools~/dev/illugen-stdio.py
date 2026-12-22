"""VfxForge entry point for dokaNc illugen-mcp v0.1.1 and IlluGen 1.2.1.
Install next to server.py. Keep any shortcut adjustments inside each private job.
"""
from illugen_mcp import runner, server

make_runtime = runner._make_runtime


def runtime(install):
    path = make_runtime(install)
    config = path / "config.ini"
    if path == install or not config.is_file() or config.is_symlink():
        return path
    content = config.read_text(encoding="utf-8")
    # Stock 1.2.1 has no key assigned to Export All or Force Quit.
    # The upstream runner expects both bindings to exist even on a clean install.
    start = "[Shortcuts]\n"
    if start in content:
        extra = ""
        for key, command in (("F9", "export-all"), ("F8", "force-quit")):
            if f" = {command}\n" not in content and f"\n{key} = " not in content:
                extra += f"{key} = {command}\n"
        if extra:
            config.write_text(content.replace(start, start + extra, 1), encoding="utf-8")
    return path


if __name__ == "__main__":
    runner._make_runtime = runtime
    server.main()
