"""Export the configured Woolly Defense launcher and Google Play icons."""
import shutil
import sys
from pathlib import Path

from PIL import Image, ImageDraw

assets = Path(__file__).resolve().parents[1] / "Assets/WoollyDefense/Art/AppIcon"
output = Path(sys.argv[1])
output.mkdir(parents=True, exist_ok=True)

for source, target in (
    ("AppIcon.png", "icon_1024.png"),
    ("AppIcon_Background.png", "adaptive_background.png"),
    ("AppIcon_Foreground.png", "adaptive_foreground.png"),
):
    shutil.copyfile(assets / source, output / target)

with Image.open(assets / "AppIcon.png") as icon:
    icon.convert("RGBA").resize((512, 512), Image.Resampling.NEAREST).save(output / "icon_512.png")

with Image.open(assets / "AppIcon_Background.png") as background, Image.open(assets / "AppIcon_Foreground.png") as foreground:
    preview = Image.alpha_composite(background.convert("RGBA"), foreground.convert("RGBA")).crop((72, 72, 360, 360))
mask = Image.new("L", preview.size)
ImageDraw.Draw(mask).ellipse((0, 0, preview.width - 1, preview.height - 1), fill=255)
preview.putalpha(mask)
preview.save(output / "adaptive_preview_circle.png")
