# 이빨 자국(위턱·아래턱이 맞물리는 4장 그림판, 2x2). 흰 선 + 번짐, 검은 바탕(더하기 재질용).
import numpy as np, os, sys
from PIL import Image, ImageDraw, ImageFilter
cell = 512; S = 4  # 4배로 그린 뒤 줄인다
def jaw(d, cx, cy, w, sag, gap, up):
    # 턱 선: 포물선. up=False면 위턱(이빨이 아래로)
    n = 7
    xs = np.linspace(-w / 2, w / 2, n)
    sgn = -1 if not up else 1
    for i, x in enumerate(xs):
        t = abs(x) / (w / 2)
        base_y = cy + sgn * (gap / 2 + sag * (1 - t ** 2))
        L = (0.75 if i in (1, n - 2) else 0.42) * (1 - 0.35 * t) * w / 3.2  # 송곳니가 길다
        hw = w / n * 0.42
        tip_y = base_y - sgn * L
        d.polygon([(cx + x - hw, base_y), (cx + x + hw, base_y), (cx + x * 0.97, tip_y)], fill=255)
    # 잇몸 선
    pts = [(cx + x, cy + sgn * (gap / 2 + sag * (1 - min(1, abs(x) / (w / 2)) ** 2))) for x in np.linspace(-w / 2 * 1.05, w / 2 * 1.05, 40)]
    d.line(pts, fill=255, width=int(w * 0.028))
frames = []
for k, (gap, bright) in enumerate([(0.42, 0.6), (0.26, 0.8), (0.12, 1.0), (0.02, 0.85)]):
    big = Image.new('L', (cell * S, cell * S), 0); d = ImageDraw.Draw(big)
    c = cell * S / 2; w = cell * S * 0.78
    jaw(d, c, c, w, w * 0.2, gap * cell * S * 0.9, up=False)
    jaw(d, c, c, w, w * 0.2, gap * cell * S * 0.9, up=True)
    core = np.asarray(big.resize((cell, cell), Image.LANCZOS)) / 255.0
    glow = np.asarray(big.resize((cell, cell), Image.LANCZOS).filter(ImageFilter.GaussianBlur(7))) / 255.0
    v = np.clip(core * 1.0 + glow * 0.55, 0, 1) * bright
    # 가장자리 둥글게 지움(칸 사이 번짐 방지)
    yy, xx = np.mgrid[0:cell, 0:cell] / (cell - 1) - 0.5
    v *= np.clip((0.5 - np.maximum(abs(xx), abs(yy))) / 0.04, 0, 1)
    frames.append(v)
atlas = np.zeros((cell * 2, cell * 2))
for i, f in enumerate(frames): atlas[(i // 2) * cell:(i // 2 + 1) * cell, (i % 2) * cell:(i % 2 + 1) * cell] = f
img = (atlas * 255 + 0.5).astype(np.uint8)
Image.merge('RGB', [Image.fromarray(img)] * 3).save(sys.argv[1])
Image.fromarray(img).resize((512, 512)).save('fang_preview.png')
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'assets'))
from auto_note import note_outputs
note_outputs(sys.argv[1])
