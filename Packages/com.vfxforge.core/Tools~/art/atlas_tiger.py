import numpy as np, os, sys
from PIL import Image
src = sorted(os.listdir('roarvid'))
pick = [8, 12, 16, 20] + [22, 24, 26, 28, 30, 32, 34, 36, 38, 40, 42, 44]
cell = 512
H = W = cell
yy, xx = np.mgrid[0:H, 0:W] / (H - 1)
# 머리 가운데를 중심으로 둥글게, 아래(몸통)는 더 빨리 지운다
r = np.sqrt(((xx - 0.5) / 0.46) ** 2 + ((yy - 0.46) / np.where(yy > 0.46, 0.40, 0.52)) ** 2)
def smooth(e0, e1, x): t = np.clip((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t)
mask = 1 - smooth(0.62, 1.0, r)
stops = np.array([[0.0, 0, 0, 0], [0.22, 0.30, 0.09, 0.0], [0.5, 0.95, 0.52, 0.08], [0.78, 1.0, 0.84, 0.42], [1.0, 1.0, 0.98, 0.86]])
def gmap(t):
    out = np.zeros(t.shape + (3,))
    for c in range(3): out[..., c] = np.interp(t, stops[:, 0], stops[:, c + 1])
    return out
atlas = np.zeros((cell * 4, cell * 4, 3))
for i, k in enumerate(pick):
    im = np.asarray(Image.open('roarvid/' + src[k]).convert('RGB').resize((cell, cell), Image.LANCZOS)) / 255.0
    L = im @ np.array([0.2126, 0.7152, 0.0722])
    L = np.clip((L - 0.30) / (0.95 - 0.30), 0, 1)
    t = L * mask
    rgb = gmap(t)
    y0, x0 = (i // 4) * cell, (i % 4) * cell
    atlas[y0:y0 + cell, x0:x0 + cell] = rgb
out = sys.argv[1]
Image.fromarray((atlas * 255 + 0.5).astype(np.uint8)).save(out)
Image.fromarray((atlas * 255 + 0.5).astype(np.uint8)).resize((1024, 1024)).save('atlas_preview.png')
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'assets'))
from auto_note import note_outputs
note_outputs(out)
print('saved', out)
