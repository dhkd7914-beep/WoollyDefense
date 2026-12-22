"""Lightweight helper for generator scripts to auto-record outputs via catalog.try_note()."""
import os
import sys


def note_outputs(*paths, out=None):
    """Record one or more generated files (paths or nested iterables) in catalog package 'made'."""
    flat = []
    for item in paths:
        if item is None:
            continue
        if isinstance(item, (str, os.PathLike)):
            flat.append(os.fspath(item))
        else:
            for sub in item:
                if sub is not None:
                    flat.append(os.fspath(sub))
    if not flat or os.environ.get("VFXFORGE_NO_NOTE") == "1":
        return None
    assets_dir = os.path.dirname(os.path.abspath(__file__))
    if assets_dir not in sys.path:
        sys.path.insert(0, assets_dir)
    try:
        import catalog
        return catalog.try_note(flat, out=out)
    except Exception as e:
        if os.environ.get("VFXFORGE_DEBUG_NOTE") == "1":
            print("catalog note skipped:", e, file=sys.stderr)
        return None
