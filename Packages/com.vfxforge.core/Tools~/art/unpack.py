# 받아 둔 이펙트 꾸러미의 채널 묶음 그림(R·B·A에 다른 정보)을 우리 셰이더가 쓰는 꼴(흰 RGB + 알파)로 푼다(12-09).
# Vefects FB_*_RBC_*: R = 밝은 심, B = 빛 테·그늘, A = 전체 모양. 회색 한 장(L)은 밝기를 알파로.
#   python unpack.py <입력> <출력.png> --mode light|smoke|gray
#   light: 밝기 = R + 0.6·B(심은 희고 테는 흐리게), 알파 = A        → add 재질(번개·전기)
#   smoke: 밝기 = 0.45 + 0.55·R(빛 받은 쪽), 알파 = A                → alpha 재질(먼지·연기)
#   gray : 밝기 1, 알파 = 회색값(또는 A가 있으면 A×회색)              → 방사 집중선·번개 한 줄기
import sys, os, argparse
import numpy as np
from PIL import Image


def unpack(src, mode):
    im = Image.open(src)
    has_a = im.mode in ("RGBA", "LA")
    a = np.asarray(im.convert("RGBA"), float) / 255
    R, G, B, A = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    if mode == "light":
        lum, alpha = np.clip(R + 0.6 * B, 0, 1), A
    elif mode == "smoke":
        lum, alpha = 0.45 + 0.55 * R, A
    elif mode == "gray":
        g = np.max(a[..., :3], axis=-1)
        lum, alpha = np.ones_like(g), g * (A if has_a else 1.0)
    else:
        raise SystemExit(f"모르는 mode: {mode}")
    out = np.stack([lum, lum, lum, alpha], -1)
    return Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8), "RGBA")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("src"); ap.add_argument("dst"); ap.add_argument("--mode", required=True)
    o = ap.parse_args()
    unpack(o.src, o.mode).save(o.dst)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(o.dst)
    print("wrote", o.dst)
