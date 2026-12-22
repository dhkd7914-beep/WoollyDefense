# .unitypackage를 유니티로 통째로 들이지 않고 들여다보거나 일부만 꺼낸다(12-09, 받아 둔 이펙트·소리 꾸러미 쓰기).
# .unitypackage = tar.gz, GUID 폴더마다 pathname(원래 경로) · asset(내용) · asset.meta.
# 쓰는 법:
#   python upkg.py list <꾸러미> [--ext png,tga,fbx,wav] [--grep 낱말|낱말]      → 경로·크기 목록
#   python upkg.py extract <꾸러미> <내보낼 Assets 폴더> --grep 낱말|낱말 [--ext ...] [--keep-tree]
#     꺼낸 파일은 <내보낼 폴더>/<파일 이름>(--keep-tree면 원래 경로)에 .meta와 함께 둔다(GUID 유지 → 꾸러미 재질이 찾는다).
# 두 번 훑는다(1번: GUID→경로, 2번: 고른 GUID의 내용). 1GB 꾸러미 한 번 훑기에 20~40초.
import sys, os, re, tarfile, argparse


def scan_paths(pkg):
    paths, sizes = {}, {}
    with tarfile.open(pkg, "r|gz") as t:
        for m in t:
            parts = m.name.strip("./").split("/")
            if len(parts) != 2:
                continue
            guid, leaf = parts
            if leaf == "pathname":
                paths[guid] = t.extractfile(m).read().decode("utf-8", "replace").splitlines()[0].strip()
            elif leaf == "asset":
                sizes[guid] = m.size
    return paths, sizes


def pick(paths, ext, grep):
    exts = tuple("." + e.lower().lstrip(".") for e in ext.split(",")) if ext else None
    rx = re.compile(grep, re.I) if grep else None
    out = {}
    for g, p in paths.items():
        if exts and not p.lower().endswith(exts):
            continue
        if rx and not rx.search(p):
            continue
        out[g] = p
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["list", "extract"])
    ap.add_argument("pkg")
    ap.add_argument("dest", nargs="?")
    ap.add_argument("--ext", default="")
    ap.add_argument("--grep", default="")
    ap.add_argument("--keep-tree", action="store_true")
    a = ap.parse_args()
    paths, sizes = scan_paths(a.pkg)
    chosen = pick(paths, a.ext, a.grep)
    if a.cmd == "list":
        for g, p in sorted(chosen.items(), key=lambda x: x[1]):
            print(f"{sizes.get(g, 0) // 1024:>8} KB  {p}")
        print(f"# {len(chosen)} / {len(paths)}", file=sys.stderr)
        return
    if not a.dest:
        sys.exit("extract에는 내보낼 폴더가 필요하다")
    want = set(chosen)
    n = 0
    with tarfile.open(a.pkg, "r|gz") as t:
        for m in t:
            parts = m.name.strip("./").split("/")
            if len(parts) != 2 or parts[0] not in want or parts[1] not in ("asset", "asset.meta"):
                continue
            src = chosen[parts[0]]
            rel = src[len("Assets/"):] if a.keep_tree and src.startswith("Assets/") else os.path.basename(src)
            out = os.path.join(a.dest, rel) + (".meta" if parts[1] == "asset.meta" else "")
            os.makedirs(os.path.dirname(out), exist_ok=True)
            with open(out, "wb") as f:
                f.write(t.extractfile(m).read())
            n += parts[1] == "asset"
    print(f"꺼냄 {n}개 → {a.dest}")


if __name__ == "__main__":
    main()
