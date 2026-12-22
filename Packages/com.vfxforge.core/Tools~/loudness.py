# 소리 크기 재기(듣지 않고): ITU-R BS.1770 K가중·게이트 LUFS, 4배 오버샘플 트루피크, 키마다 숫자, 스펙트로그램 그림.
# python loudness.py <wav> [--keys keys.json]   → <wav>.json, <wav>.png
# keys: [{"t": 벽 초, "role": "light|heavy|finisher"}]
import json, math
import numpy as np
from scipy.signal import lfilter, resample_poly, butter, sosfilt

NEG = float("-inf")


def _biquads(sr):
    """K가중 두 단(고역 선반 +4 dB, RLB 고역통과). 표본율마다 계수를 다시 낸다(pyloudnorm과 같은 식)."""
    G, Q1, fc1 = 3.999843853973347, 0.7071752369554196, 1681.974450955533
    Q2, fc2 = 0.5003270373238773, 38.13547087602444
    A = 10 ** (G / 40)
    w = 2 * math.pi * fc1 / sr
    al = math.sin(w) / (2 * Q1)
    c = math.cos(w)
    b1 = [A * ((A + 1) + (A - 1) * c + 2 * math.sqrt(A) * al), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - 2 * math.sqrt(A) * al)]
    a1 = [(A + 1) - (A - 1) * c + 2 * math.sqrt(A) * al, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - 2 * math.sqrt(A) * al]
    w = 2 * math.pi * fc2 / sr
    al = math.sin(w) / (2 * Q2)
    c = math.cos(w)
    b2 = [(1 + c) / 2, -(1 + c), (1 + c) / 2]
    a2 = [1 + al, -2 * c, 1 - al]
    return (np.array(b1) / a1[0], np.array(a1) / a1[0]), (np.array(b2) / a2[0], np.array(a2) / a2[0])


def _chans(y):
    y = np.asarray(y, float)
    return y[:, None] if y.ndim == 1 else y


def k_weight(y, sr):
    (b1, a1), (b2, a2) = _biquads(sr)
    return lfilter(b2, a2, lfilter(b1, a1, _chans(y), axis=0), axis=0)


def _block_power(z, sr, win=0.4, step=0.1):
    """창(400 ms)마다 채널 평균 제곱의 합. 돌려주는 것: (창 시작 초 목록, 힘 목록)."""
    n, w, h = len(z), int(round(win * sr)), int(round(step * sr))
    if n < w:
        z = np.pad(z, ((0, w - n), (0, 0)))
        n = w
    c = np.concatenate([np.zeros((1, z.shape[1])), np.cumsum(z ** 2, 0)])
    starts = np.arange(0, n - w + 1, h)
    p = ((c[starts + w] - c[starts]) / w).sum(1)
    return starts / sr, p


def _lufs(p):
    return -0.691 + 10 * np.log10(np.maximum(p, 1e-20))


def integrated(y, sr):
    """통합 크기(LUFS). 절대 게이트 −70, 상대 게이트 −10 LU. 소리가 없으면 −inf."""
    _, p = _block_power(k_weight(y, sr), sr)
    l = _lufs(p)
    p = p[l > -70]
    if len(p) == 0:
        return NEG
    g = _lufs(p.mean()) - 10
    p = p[_lufs(p) > g]
    return float(_lufs(p.mean())) if len(p) else NEG


def momentary(y, sr, step=0.01):
    """순간 크기(400 ms 창) 곡선: (창 가운데 초, LUFS)."""
    t, p = _block_power(k_weight(y, sr), sr, 0.4, step)
    return t + 0.2, _lufs(p)


def true_peak_db(y, sr):
    """4배 오버샘플 뒤 절댓값 최대(dBTP)."""
    z = resample_poly(_chans(y), 4, 1, axis=0)
    m = float(np.abs(z).max()) if z.size else 0.0
    return 20 * math.log10(m) if m > 0 else NEG


def tp_envelope(y):
    """표본마다 그 표본 둘레 4배 오버샘플 최댓값(채널 최대). 리미터가 쓴다."""
    y = _chans(y)
    z = np.abs(resample_poly(y, 4, 1, axis=0)).max(1)
    n = len(y)
    z = np.pad(z, (0, max(0, 4 * n - len(z))))[: 4 * n]
    return np.maximum(z.reshape(n, 4).max(1), np.abs(y).max(1))


def _db(v):
    return 20 * math.log10(v) if v > 0 else NEG


def _r(v, d=2):
    return None if v is None or not np.isfinite(v) else round(float(v), d)


def onset(mono, sr, t, before=0.08, after=0.08):
    """t 둘레에서 소리가 가장 가파르게 솟는 곳(초). 없으면 None."""
    x = sosfilt(butter(2, 200, "high", fs=sr, output="sos"), mono)
    hop, win = int(sr * 0.001), int(sr * 0.002)
    lo, hi = max(0, int((t - before) * sr)), min(len(x), int((t + after) * sr))
    if hi - lo < win * 4:
        return None
    seg = x[max(0, lo - 4 * hop):hi] ** 2
    c = np.concatenate([[0], np.cumsum(seg)])
    idx = np.arange(win, len(seg), hop)
    env = np.sqrt((c[idx] - c[idx - win]) / win)
    if len(env) < 4 or env.max() < 1e-4:
        return None
    rise = env[3:] - env[:-3]
    i = int(np.argmax(rise))
    if rise[i] <= env.max() * 0.05:
        return None
    return (max(0, lo - 4 * hop) + idx[i + 3] - win) / sr


def key_window(keys):
    """키 크기를 재는 창(초): 400 ms, 키 간격이 더 짧으면 가장 짧은 간격(0.1초 아래로는 안 줄인다). 모든 키를 같은 창으로 재야 견줄 수 있다."""
    ts = sorted(float(k["t"]) for k in keys)
    gaps = [b - a for a, b in zip(ts, ts[1:]) if b - a > 1e-3]
    return max(0.1, min([0.4] + gaps))


def window_lufs(kw, sr, a, w):
    """K가중한 신호의 [a, a+w) 크기(LUFS)."""
    seg = kw[max(0, int(a * sr)):int((a + w) * sr)]
    return float(_lufs((seg ** 2).mean(0).sum())) if len(seg) else None


def key_metrics(y, sr, keys):
    """키마다: 소리 시작 어긋남(ms), 키 크기(키 −10 ms부터 key_window 창), 처음 325 ms 스펙트럼 무게중심, 크레스트, 30~120 Hz 크기, 40~250 Hz 음높이."""
    st = _chans(y)
    mono = st.mean(1)
    kw = k_weight(st, sr)
    W = key_window(keys)
    low = sosfilt(butter(4, [30, 120], "band", fs=sr, output="sos"), mono)
    out = []
    for k in keys:
        t = float(k["t"])
        on = onset(mono, sr, t)
        a = on if on is not None else t
        i0, i1 = int(a * sr), int((a + 0.325) * sr)
        seg = mono[i0:i1]
        cen = crest = pitch = None
        if len(seg) > 256 and np.abs(seg).max() > 1e-5:
            X = np.abs(np.fft.rfft(seg * np.hanning(len(seg))))
            f = np.fft.rfftfreq(len(seg), 1 / sr)
            cen = float((f * X).sum() / (X.sum() + 1e-12))
            s3 = mono[i0:int((a + 0.3) * sr)]
            crest = _db(np.abs(s3).max()) - _db(np.sqrt(np.mean(s3 ** 2)))
            s1 = mono[i0:int((a + 0.1) * sr)]
            N = 1 << 17
            P = np.abs(np.fft.rfft(s1 * np.hanning(len(s1)), N))
            fq = np.fft.rfftfreq(N, 1 / sr)
            band = (fq >= 40) & (fq <= 250)
            pitch = float(fq[band][np.argmax(P[band])])
        lw = low[int(t * sr):int((t + 0.3) * sr)]
        out.append({"t": _r(t, 3), "role": k.get("role"), "offsetMs": _r((on - t) * 1000, 1) if on is not None else None,
                    "momentaryLufs": _r(window_lufs(kw, sr, t - 0.01, W)), "windowMs": round(W * 1000), "centroid": _r(cen, 0), "crest": _r(crest),
                    "low": _r(_db(np.sqrt(np.mean(lw ** 2))) if len(lw) else None), "pitchHz": _r(pitch, 1)})
    return out


def finisher_index(keys):
    for i, k in enumerate(keys):
        if k.get("role") == "finisher":
            return i
    return len(keys) - 1 if keys else -1


def measure(y, sr, keys, clipped=0):
    """<wav>.json 내용. 마무리 = 첫 finisher 키, 없으면 마지막 키."""
    keys = sorted(keys or [], key=lambda k: float(k["t"]))
    st = _chans(y)
    ks = key_metrics(st, sr, keys)
    fi = finisher_index(keys)
    margin = gap = None
    if fi > 0:
        prev = [k["momentaryLufs"] for k in ks[:fi] if k["momentaryLufs"] is not None]
        if prev and ks[fi]["momentaryLufs"] is not None:
            margin = ks[fi]["momentaryLufs"] - max(prev)
    if fi >= 0:
        K = float(keys[fi]["t"])
        mono = st.mean(1)
        quiet = mono[max(0, int((K - 0.105) * sr)):max(0, int((K - 0.005) * sr))]
        peak = np.abs(mono[int(K * sr):int((K + 0.3) * sr)])
        if len(quiet) and len(peak) and peak.max() > 0:
            gap = _db(max(np.sqrt(np.mean(quiet ** 2)), 1e-9)) - _db(peak.max())
    quiet_heavies = []
    if fi > 0 and ks[fi]["momentaryLufs"] is not None:
        fin_l = ks[fi]["momentaryLufs"]
        for k in ks[:fi]:
            if k.get("role") == "heavy" and k["momentaryLufs"] is not None:
                delta = round(fin_l - k["momentaryLufs"], 2)
                if delta > 12.0:
                    quiet_heavies.append({"t": k["t"], "lufs": k["momentaryLufs"], "deltaToFinisher": delta})
    return {"keys": ks, "lufs": _r(integrated(st, sr)), "truePeak": _r(true_peak_db(st, sr)), "finisherMarginLU": _r(margin),
            "preFinisherGapDb": _r(gap), "quietHeavyKeys": quiet_heavies, "clipped": int(clipped)}


def _color(v):
    """0~1 → 검정·보라·주황·노랑(그림용)."""
    stops = np.array([[0, 0, 0], [60, 10, 110], [190, 50, 60], [250, 150, 20], [255, 250, 190]], float)
    v = np.clip(v, 0, 1) * (len(stops) - 1)
    i = np.minimum(v.astype(int), len(stops) - 2)
    f = (v - i)[..., None]
    return (stops[i] * (1 - f) + stops[i + 1] * f).astype(np.uint8)


def draw(y, sr, keys, path, width=1400, spec_h=300, curve_h=120):
    """로그 주파수 스펙트로그램(30 Hz~16 kHz) + 순간 크기 곡선(−40~0 LUFS) + 키 선(흰 light, 노랑 heavy, 빨강 finisher)."""
    from PIL import Image, ImageDraw
    mono = _chans(y).mean(1)
    n = len(mono)
    hop = max(1, n // width)
    N = 2048
    pad = np.pad(mono, (N // 2, N))
    cols = min(width, max(1, n // hop))
    frames = np.stack([pad[i * hop:i * hop + N] for i in range(cols)]) * np.hanning(N)
    S = 20 * np.log10(np.abs(np.fft.rfft(frames, axis=1)) + 1e-9)
    f = np.fft.rfftfreq(N, 1 / sr)
    rows = np.geomspace(30, min(16000, sr / 2 - 1), spec_h)[::-1]
    idx = np.clip(np.searchsorted(f, rows), 1, len(f) - 1)
    img = S[:, idx].T
    top = img.max()
    rgb = _color((img - (top - 80)) / 80)
    im = Image.new("RGB", (cols, spec_h + curve_h), (12, 12, 16))
    im.paste(Image.fromarray(rgb), (0, 0))
    d = ImageDraw.Draw(im)
    mt, ml = momentary(mono, sr)
    pts = [(min(cols - 1, int(t * sr / hop)), spec_h + curve_h - 1 - int(np.clip((v + 40) / 40, 0, 1) * (curve_h - 2))) for t, v in zip(mt, ml)]
    for db in (-30, -20, -10):
        yy = spec_h + curve_h - 1 - int((db + 40) / 40 * (curve_h - 2))
        d.line([(0, yy), (cols, yy)], fill=(45, 45, 55))
    if len(pts) > 1:
        d.line(pts, fill=(120, 220, 255), width=2)
    col = {"heavy": (255, 220, 60), "finisher": (255, 60, 60)}
    for k in keys or []:
        x = int(float(k["t"]) * sr / hop)
        d.line([(x, 0), (x, spec_h + curve_h)], fill=col.get(k.get("role"), (255, 255, 255)), width=1)
    for hz in (100, 1000, 10000):
        yy = int(np.argmin(np.abs(rows - hz)))
        d.text((3, max(0, yy - 10)), f"{hz if hz < 1000 else str(hz // 1000) + 'k'}", fill=(200, 200, 200))
    im.save(path)


def read_wav(path):
    """wav → ([표본, 채널] float, 표본율). PCM·float·EXTENSIBLE 모두(wavio)."""
    import wavio
    try:
        return wavio.read(path)
    except wavio.WavError as e:
        raise SystemExit(str(e))


def clipped_count(y):
    """끝값에 닿은 표본 수. wavio는 /32768로 나눈다: 16비트 끝값 32767(sfx가 쓰는 최대)도 잘림으로 센다."""
    return int((np.abs(y) >= 32767 / 32768 - 1e-9).sum())


def main():
    import argparse
    a = argparse.ArgumentParser()
    a.add_argument("wav")
    a.add_argument("--keys")
    o = a.parse_args()
    y, sr = read_wav(o.wav)
    keys = json.load(open(o.keys, encoding="utf-8")) if o.keys else []
    m = measure(y, sr, keys, clipped_count(y))
    base = o.wav[:-4] if o.wav.lower().endswith(".wav") else o.wav
    json.dump(m, open(base + ".json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    draw(y, sr, keys, base + ".png")
    print(json.dumps({k: v for k, v in m.items() if k != "keys"}, ensure_ascii=False))


if __name__ == "__main__":
    main()
