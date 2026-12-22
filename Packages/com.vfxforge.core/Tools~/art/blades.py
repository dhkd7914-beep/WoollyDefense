# 칼날 실루엣 셋(검·창·단검). 256×64, 검은 바탕 흰 실루엣, 날 가장자리가 가장 밝다.
# 칼끝은 왼쪽(U 0): 유니티의 늘인 조각(Stretch)은 그림 왼쪽을 앞으로 해서 난다(12-09 렌더로 확인). 그리기는 오른쪽이 칼끝으로 하고 마지막에 좌우를 뒤집는다.
# burst의 align "velocity"(나는 방향으로 세워 늘이기)에 붙여 "주위에 칼날이 떠서 적을 찌른다"에 쓴다. 더하기 재질용.
# 쓰는 법: python blades.py <내보낼 폴더>  → T_Blade_Sword.png, T_Blade_Spear.png, T_Blade_Dagger.png
import sys, os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H, S = 256, 64, 4            # 4배로 그려 줄인다(가장자리 매끈)
CY = H * S / 2


def P(x, y):                     # x: 0~1(왼쪽 손잡이 → 오른쪽 칼끝), y: 가운데 기준 위아래 반폭(0~0.5)
    return (x * W * S, CY + y * H * S)


def blade(d, x0, x1, half, tip):  # 곧은 양날: x0~x1, 반폭 half, 마지막 tip 비율이 뾰족
    xt = x1 - (x1 - x0) * tip
    d.polygon([P(x0, -half), P(xt, -half), P(x1, 0), P(xt, half), P(x0, half)], fill=255)


def sword(d):
    d.rectangle([P(0.04, -0.045), P(0.2, 0.045)], fill=255)          # 손잡이
    d.ellipse([P(0.02, -0.07), P(0.06, 0.07)], fill=255)             # 자루 끝
    d.rectangle([P(0.2, -0.3), P(0.235, 0.3)], fill=255)             # 코등이
    blade(d, 0.235, 0.97, 0.13, 0.14)


def spear(d):
    d.rectangle([P(0.02, -0.035), P(0.66, 0.035)], fill=255)         # 자루(가늘게)
    d.rectangle([P(0.62, -0.07), P(0.67, 0.07)], fill=255)           # 물미
    pts = [P(0.66, -0.05)]                                           # 버들잎 모양 창날
    for u in np.linspace(0, 1, 24):
        x = 0.66 + 0.32 * u
        pts.append(P(x, -0.26 * np.sin(np.pi * min(1.0, u * 1.25)) ** 0.8 * (1 - u) ** 0.35))
    pts.append(P(0.98, 0))
    for u in np.linspace(1, 0, 24):
        x = 0.66 + 0.32 * u
        pts.append(P(x, 0.26 * np.sin(np.pi * min(1.0, u * 1.25)) ** 0.8 * (1 - u) ** 0.35))
    pts.append(P(0.66, 0.05))
    d.polygon(pts, fill=255)


def dagger(d):
    d.rectangle([P(0.1, -0.06), P(0.36, 0.06)], fill=255)            # 손잡이(굵고 짧게)
    d.ellipse([P(0.07, -0.09), P(0.13, 0.09)], fill=255)
    d.rectangle([P(0.36, -0.24), P(0.4, 0.24)], fill=255)            # 코등이
    d.polygon([P(0.4, -0.2), P(0.62, -0.17), P(0.95, 0), P(0.62, 0.17), P(0.4, 0.2)], fill=255)  # 넓은 밑동, 길게 좁아짐


def render(draw):
    big = Image.new('L', (W * S, H * S), 0)
    draw(ImageDraw.Draw(big))
    m = np.asarray(big) / 255.0
    inner = np.asarray(big.filter(ImageFilter.MinFilter(9))) / 255.0  # 안쪽으로 2px(줄인 뒤) 깎은 것
    edge = np.clip(m - inner, 0, 1)                                    # 가장자리 띠
    v = m * 0.55 + edge * 0.45
    small = Image.fromarray((v * 255).astype(np.uint8)).resize((W, H), Image.LANCZOS)
    glow = small.filter(ImageFilter.GaussianBlur(2.5))
    out = np.clip(np.asarray(small) / 255.0 + np.asarray(glow) / 255.0 * 0.35, 0, 1)
    img = Image.fromarray((out * 255 + 0.5).astype(np.uint8))
    return Image.merge('RGB', [img] * 3).transpose(Image.FLIP_LEFT_RIGHT)


if __name__ == '__main__':
    out = sys.argv[1] if len(sys.argv) > 1 else '.'
    os.makedirs(out, exist_ok=True)
    saved = []
    for name, fn in (('Sword', sword), ('Spear', spear), ('Dagger', dagger)):
        p = os.path.join(out, f'T_Blade_{name}.png')
        render(fn).save(p)
        saved.append(p)
        print(p)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'assets'))
    from auto_note import note_outputs
    note_outputs(saved)
