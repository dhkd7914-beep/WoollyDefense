# 굴러가며 도는 돌조각 그림판(번개 내려찍기 주문, 12-09).
# T_RockTumble_4x4.png 512×512: 각진 돌 하나(무작위 점의 볼록 껍질)를 한 축으로 한 바퀴 돌린 16장.
#   면마다 평평하게 칠하고(왼쪽 위 빛) 모서리를 어둡게 그려 스타일라이즈드 낮은 폴리 돌처럼 보이게 한다. 색은 그림에 구워 둔다.
#   burst + flipbook [4,4] + alpha 재질 + 흰 색이면 날아가는 동안 돌이 한 바퀴 구른다(파티클이 메시를 못 써도 도는 돌).
# 쓰는 법: python rocks.py <내보낼 폴더> [씨앗]
import sys, os
import numpy as np
from scipy.spatial import ConvexHull
from PIL import Image, ImageDraw

rng = np.random.default_rng(int(sys.argv[2]) if len(sys.argv) > 2 else 3)
BASE = np.array([0.6, 0.54, 0.47])          # 흙빛 도는 돌
LIGHT = np.array([-0.45, 0.75, 0.5]) / np.linalg.norm([-0.45, 0.75, 0.5])


def rock(n=20):
    v = rng.normal(size=(n, 3))
    v /= np.linalg.norm(v, axis=1)[:, None]
    v *= rng.uniform(0.7, 1.0, (n, 1)) * np.array([1.0, 0.68, 0.85])
    return v, ConvexHull(v)


def rot(axis, ang):
    a = axis / np.linalg.norm(axis)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + np.sin(ang) * K + (1 - np.cos(ang)) * K @ K


def frame(V, hull, R, size=128, S=4):
    W = size * S
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    P, N = V @ R.T, hull.equations[:, :3] @ R.T
    faces = sorted(((P[f, 2].mean(), f, n) for f, n in zip(hull.simplices, N) if n[2] > 0), key=lambda x: x[0])
    for _, f, n in faces:
        c = np.clip(BASE * (0.25 + 0.95 * max(0.0, float(n @ LIGHT))), 0, 1)
        fill = tuple(int(x * 255) for x in c) + (255,)
        pts = [(W / 2 + p[0] * W * 0.42, W / 2 - p[1] * W * 0.42) for p in P[f]]
        d.polygon(pts, fill=fill, outline=fill)
    # 바깥 테두리만 어둡게(면 사이 선은 그리지 않는다)
    xy = np.array([(W / 2 + p[0] * W * 0.42, W / 2 - p[1] * W * 0.42) for p in P])
    sil = ConvexHull(xy)
    d.line([tuple(xy[i]) for i in list(sil.vertices) + [sil.vertices[0]]], fill=(40, 34, 30, 255), width=3 * S, joint="curve")
    return img.resize((size, size), Image.LANCZOS)


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    V, hull = rock()
    axis = rng.normal(size=3)
    sheet = Image.new("RGBA", (512, 512))
    for i in range(16):
        sheet.paste(frame(V, hull, rot(axis, 2 * np.pi * i / 16)), (128 * (i % 4), 128 * (i // 4)))
    p_out = os.path.join(out, "T_RockTumble_4x4.png")
    sheet.save(p_out)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(p_out)
    print("ok", out)


if __name__ == "__main__":
    main()
