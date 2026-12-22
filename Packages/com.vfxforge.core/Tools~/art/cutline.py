# 가는 칼빛 한 줄(양끝이 뾰족, 살짝 휨, 번짐 적게). 검은 바탕 흰 선, 더하기 재질용.
import numpy as np, os, sys
from PIL import Image, ImageDraw, ImageFilter
N = 512; S = 4
big = Image.new('L', (N * S, N * S), 0); d = ImageDraw.Draw(big)
xs = np.linspace(0.04, 0.96, 200)
top, bot = [], []
for x in xs:
    u = (x - 0.04) / 0.92
    th = (np.sin(np.pi * u) ** 0.7) * 0.012 * (0.6 + 0.4 * u)  # 머리 쪽이 조금 두껍다
    y = 0.5 + 0.035 * np.sin(np.pi * u)  # 살짝 휜 칼빛
    top.append((x * N * S, (y - th) * N * S)); bot.append((x * N * S, (y + th) * N * S))
d.polygon(top + bot[::-1], fill=255)
core = np.asarray(big.resize((N, N), Image.LANCZOS)) / 255.0
glow = np.asarray(big.resize((N, N), Image.LANCZOS).filter(ImageFilter.GaussianBlur(5))) / 255.0
v = np.clip(core + glow * 0.45, 0, 1)
img = (v * 255 + 0.5).astype(np.uint8)
Image.merge('RGB', [Image.fromarray(img)] * 3).save(sys.argv[1])
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'assets'))
from auto_note import note_outputs
note_outputs(sys.argv[1])
