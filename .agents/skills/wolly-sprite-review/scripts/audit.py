"""양털 수비대 모션 시트를 읽기 전용으로 검사한다. Python 3.10+, Pillow."""
import argparse
import json
from pathlib import Path
from PIL import Image


def expected(rows):
    for unit in rows:
        key, role = unit["Key"], unit["UnitType"]
        if role == "Construct":
            continue
        enemy = role in ("Enemy", "Elite", "Boss")
        if not enemy and role not in ("Hero", "Minion"):
            raise ValueError(f"새 분류의 시트 규격 확인 필요 {role}")
        yield key, 160, 12, 4 if enemy else 6
        if role == "Hero":
            yield "Camp/" + key, 192, 8, 1
        if enemy or role == "Hero":
            yield "Hit/" + key, 160, 6, 1


def audit(root, rows):
    result = {}
    for key, size, cols, count in expected(rows):
        path = root / (key + ".png")
        errors = []
        item = result[key] = dict(cell=size, columns=cols, rows=count,
                                  checked=0, errors=errors)
        try:
            with Image.open(path) as src:
                if src.size != (size * cols, size * count):
                    errors.append(f"규격 불일치 {src.size}")
                    continue
                sheet = src.convert("RGBA")
        except OSError as exc:
            errors.append(str(exc))
            continue
        for row in range(count):
            for col in range(cols):
                x, y = col * size, row * size
                frame = sheet.crop((x, y, x + size, y + size))
                item["checked"] += 1
                box = frame.getchannel("A").getbbox()
                pos = f"{row+1}행 {col+1}열"
                if not box:
                    errors.append(pos + " 비어 있음")
                elif min(box[:2]) == 0 or max(box[2:]) == size:
                    errors.append(pos + " 외곽 접촉")
                if not row and not col:
                    idle = frame.tobytes()
                if row == 1 and col in (0, cols-1) and frame.tobytes() != idle:
                    errors.append(pos + " 대기 첫 셀과 RGBA 차이")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", type=Path)
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    resources = args.project / "Assets/WoollyDefense/Resources"
    data = json.loads((resources / "Data/UnitData.json").read_text(encoding="utf-8-sig"))
    report = audit(resources / "Sprites/UnitMotion", data["rows"])
    flagged = {k: v["errors"] for k, v in report.items() if v["errors"]}
    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print(f"예상 {len(report)}장, 검사 {sum(v['checked'] for v in report.values())}셀, 확인 필요 {len(flagged)}장")
        for name, issues in flagged.items():
            print(name, len(issues), *issues[:3])
    raise SystemExit(int(bool(flagged)))
