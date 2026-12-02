"""Export the approved Korean Google Play feature graphic."""
import shutil
import sys
from pathlib import Path

master = Path(__file__).resolve().parent / "StoreArt/FeatureGraphic_1024x500.png"
target = Path(sys.argv[1])
target.parent.mkdir(parents=True, exist_ok=True)
if master != target.resolve():
    shutil.copyfile(master, target)
