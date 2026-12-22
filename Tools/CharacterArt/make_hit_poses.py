"""Bake six planted-foot hit cels from each damageable unit's approved idle cel."""
import json
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageOps

ROOT = Path(__file__).resolve().parents[2] / "Assets/WoollyDefense/Resources"
MOTION = ROOT / "Sprites/UnitMotion"
SIZE = 160
# Rotation around the planted rear leg, front limb lift, bend at the leading knee.
# The shoulder recoils first; the knee bends one cel later before the foot lands.
POSES = [(3, 5, 0), (10, 14, 6), (7, 17, 12), (2, 9, 10), (-1, 3, 4), (0, 0, 0)]
UPRIGHT = {"71004", "71005", "80005", "80008", "80010", "80013"}


# Eye centres on the left-facing approved idle cel. Riders have two faces.
EYES = {
    "10001": [(80,88),(92,88)], "10002": [(78,81),(89,81)],
    "10003": [(77,79),(87,79)], "10004": [(76,83),(85,83)],
    "10005": [(70,81),(79,81)], "10006": [(75,85),(85,85)],
    "10007": [(75,88),(84,88)],
    "70001": [(46,111),(64,110)], "70002": [(51,108)],
    "70003": [(44,111),(60,109)], "71001": [(55,104)],
    "71002": [(55,95)], "71003": [(57,98)], "71004": [(92,98)],
    "71005": [(79,88)], "71006": [(55,97)], "80001": [(72,92)],
    "80002": [(68,90)], "80003": [(66,95)],
    "80004": [(61,92),(96,64)], "80005": [(69,78)],
    "80006": [(90,103)], "80007": [(60,103)], "80008": [(96,94)],
    "80009": [(51,104)], "80010": [(92,97)], "80011": [(61,98)],
    "80012": [(64,96)], "80013": [(60,93)], "80014": [(61,96),(95,77)],
}


def crying_cel(base, eyes, phase):
    strength = (.65, .94, .73, .40, .13)[phase]
    ink = ImageOps.colorize(ImageOps.grayscale(base), "#681730", "#ffebba",
                            mid="#ff493f", midpoint=126).convert("RGBA")
    ink.putalpha(base.getchannel("A"))
    cel = Image.blend(base, ink, strength)
    # One small tear on the visible cheek. Leave the eye and brow linework intact.
    # Closely spaced anchors belong to one face; wide pairs are rider and mount.
    cheeks = eyes[-1:] if len(eyes) == 2 and abs(eyes[0][0] - eyes[1][0]) < 25 else eyes
    moisture = Image.new("RGBA", base.size)
    draw = ImageDraw.Draw(moisture)
    length = (1, 2, 3, 2, 1)[phase]
    opacity = (65, 150, 170, 110, 45)[phase]
    for x, y in cheeks:
        x += 2
        y += 4
        draw.line([(x, y), (x, y + length - 1)], fill=(115, 190, 214, opacity), width=1)
        draw.point((x, y + length - 1), fill=(222, 245, 244, opacity))
    wet = Image.alpha_composite(cel, moisture)
    wet.putalpha(base.getchannel("A"))
    return wet


def flinch(base, bounds, pose, weight, upright):
    left, top, right, foot = bounds
    width, height = right - left, foot - top
    hip_x = left + width * (.55 if upright else .64)
    hip_y = foot - height * (.37 if upright else .29)
    fore_x = left + width * (.39 if upright else .32)
    knee_y = foot - height * .14
    lean, lift, bend = (math.radians(angle * weight) for angle in pose)

    def ramp(value):
        t = max(0., min(1., value))
        return t * t * (3 - 2 * t)

    def turn(x, y, pivot_x, pivot_y, angle):
        dx, dy = x - pivot_x, y - pivot_y
        cs, sn = math.cos(angle), math.sin(angle)
        return pivot_x + cs * dx - sn * dy, pivot_y + sn * dx + cs * dy

    def source(x, y):
        # The head, chest, rider and equipment rotate together without changing proportions.
        front = ramp((hip_x - x) / (.18 * width))
        upper = ramp((foot - y) / (foot - hip_y))
        x, y = turn(x, y, hip_x, hip_y, -lean * upper)
        # Fold the lower leading limb back under its knee. The trailing foot bears the weight.
        leg = ramp((y - hip_y) / max(1., knee_y - hip_y))
        lower = ramp((y - knee_y) / max(1., foot - knee_y))
        x, y = turn(x, y, fore_x, knee_y, bend * lower * front)
        return turn(x, y, fore_x, hip_y, lift * leg * front)

    mesh = []
    for y in range(0, SIZE, 4):
        for x in range(0, SIZE, 4):
            corners = (source(x, y), source(x, y+4), source(x+4, y+4), source(x+4, y))
            mesh.append(((x, y, x+4, y+4), tuple(v for point in corners for v in point)))
    return base.transform(base.size, Image.Transform.MESH, mesh, Image.Resampling.BICUBIC)


def main():
    target = MOTION / "Hit"
    target.mkdir(exist_ok=True)
    for unit in json.loads((ROOT / "Data/UnitData.json").read_text(encoding="utf-8-sig"))["rows"]:
        role = unit["UnitType"]
        if role not in {"Hero", "Enemy", "Elite", "Boss"}:
            continue
        key = unit["Key"]
        # Authored humanoid poses supersede the old quadruped eye and foot coordinates.
        authored = Path(__file__).parent / "BossMasters" / "Hit" / (key + ".png")
        if role in {"Boss", "Elite"} and authored.is_file():
            (target / authored.name).write_bytes(authored.read_bytes())
            continue
        with Image.open(MOTION / (key + ".png")) as sheet:
            base = sheet.crop((0, 0, SIZE, SIZE)).convert("RGBA")
            stride = []
            if role == "Enemy" and sheet.height == 4 * SIZE:
                # Use the authored paw placements for the catch and planted recovery.
                for col in (1, 3, 4, 3, 1):
                    stride.append(sheet.crop((col * SIZE, 3 * SIZE, (col+1) * SIZE, 4 * SIZE)).convert("RGBA"))
        bounds = base.getchannel("A").getbbox()
        weight = .72 if role == "Boss" else .86 if role == "Hero" else 1.
        strip = Image.new("RGBA", (SIZE * len(POSES), SIZE))
        for i, pose in enumerate(POSES):
            frame = base
            if any(pose):
                unit_id = key.split("_")[0]
                stance = stride[i] if stride else base
                frame = flinch(crying_cel(stance, EYES[unit_id], i), bounds, pose, weight,
                               role == "Hero" or unit_id in UPRIGHT)
            strip.paste(frame, (i * SIZE, 0))
        strip.save(target / (key + ".png"))


if __name__ == "__main__":
    main()
