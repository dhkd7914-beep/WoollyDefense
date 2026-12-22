# 소리 조립표: JSON 하나 = 소리 하나 → 파형(모노). 이펙트 조립표처럼 이어받는다.
# python sound_recipe.py <이름> --sounds <폴더> --out x.wav      (하나 들어 보기·재기)
#
# 맨 위: {"extends"?: 이름, "seed": 정수, "pitch": 반음, "gain": dB, "layers": [...], "set": {겹 이름|번호: {바꿀 칸}}, "add": [겹...], "note"}
#   extends는 바탕을 불러 맨 위 칸을 덮어쓴다. layers를 주면 겹을 통째로 바꾸고, set은 겹 칸을 고치고, add는 겹을 더한다.
# 겹: {"name", "src": noise|sine|saw|fm|click|wav:<경로>, "at": 초, "dur": 초,
#      "env": [어택, 유지, 감쇠 τ, 어택 곡선 지수] 또는 {"bell": 지수}(sin(πt/길이)^지수),
#      "freq": f | [f0, f1, ...](로그로 고르게 잇는다), "tau": 초(있으면 f1 + (f0−f1)e^(−t/τ)),
#      "partials": [배수...], "pamp": [크기...], "pdecay": [낮은 부분음 τ, 높은 부분음 τ], "detune": 센트(±로 두 벌),
#      "ratio": FM 변조 배수, "index": [시작, 끝] FM 지수, "wave": pulse|n(click 모양), "color": white|pink(noise),
#      "filter": {"type": lp|hp|bp|comb, "f": f | [f0, f1, ...], "q", "order", "delay", "fb"} 또는 그 목록,
#      "drive": dB(tanh), "post": 찌그러짐 뒤 필터, "trem": [빠르기0, 빠르기1, 깊이0, 깊이1],
#      "count": 알갱이 수, "spread": [t0, t1], "density": uniform|exp, "rand": {"freq"|"filter"|"gain"|"dec"|"dur": [lo, hi]},
#      "reverse": true, "pitch": 반음, "gain": dB, "send": 울림 보냄 0~1(없으면 0.2)}
# 겹마다 소리 크기를 먼저 맞춘다(잡음 RMS 0.35, 음 정점 1). 그래서 gain은 "가장 큰 겹 0 dB" 상대값이다.
import json, math, os, copy
import numpy as np
from scipy.signal import butter, sosfilt, lfilter

TOP = {"extends", "seed", "pitch", "gain", "layers", "add", "set", "note"}
LAYER = {"name", "src", "color", "at", "dur", "env", "freq", "tau", "partials", "pamp", "pdecay", "detune", "ratio", "index", "wave",
         "filter", "post", "pitch", "gain", "drive", "send", "count", "spread", "density", "rand", "reverse", "trem", "note"}
FILTER = {"type", "f", "q", "order", "delay", "fb"}
SRCS = ("noise", "sine", "saw", "fm", "click")
SEND = 0.2


class SoundRecipeError(ValueError):
    def __init__(self, path, msg):
        super().__init__(f"{path}: {msg}")
        self.path = path


# ---------- 파일 ----------

def find(name, dirs):
    for d in dirs or []:
        p = os.path.join(d, name + ".json")
        if os.path.isfile(p):
            return p
    return None


def load(name, dirs, _seen=()):
    """이름 → 이어받기·set·add를 푼 조립표(dict)."""
    path = f"sounds/{name}"
    if name in _seen:
        raise SoundRecipeError(path, "이어받기가 돈다: " + " → ".join(_seen + (name,)))
    p = find(name, dirs)
    if p is None:
        raise SoundRecipeError(path, "소리 조립표가 없다 (찾은 곳: " + ", ".join(dirs or []) + ")")
    try:
        with open(p, encoding="utf-8") as f:
            spec = json.load(f)
    except ValueError as e:
        raise SoundRecipeError(path, f"JSON을 못 읽는다: {e}")
    if not isinstance(spec, dict):
        raise SoundRecipeError(path, "맨 위는 객체여야 한다")
    _check_top(spec, path)
    here = os.path.dirname(os.path.abspath(p))
    for L in spec.get("layers", []) + spec.get("add", []):
        _abs_wav(L, here)
    for patch in (spec.get("set") or {}).values():
        _abs_wav(patch, here)
    base = load(spec["extends"], dirs, _seen + (name,)) if spec.get("extends") else {}
    return merge(base, spec, path)


def _abs_wav(L, here):
    s = L.get("src") if isinstance(L, dict) else None
    if isinstance(s, str) and s.startswith("wav:"):
        w = s[4:]
        if not os.path.isabs(w) and os.path.isfile(os.path.join(here, w)):
            L["src"] = "wav:" + os.path.join(here, w)


def merge(base, kid, path="sound"):
    out = copy.deepcopy({k: v for k, v in base.items() if k not in ("extends", "set", "add")})
    for k in ("seed", "pitch", "gain", "note"):
        if k in kid:
            out[k] = kid[k]
    if "layers" in kid:
        out["layers"] = copy.deepcopy(kid["layers"])
    layers = out.setdefault("layers", [])
    for key, patch in (kid.get("set") or {}).items():
        idx = [i for i, L in enumerate(layers) if L.get("name") == key]
        if not idx and str(key).isdigit() and int(key) < len(layers):
            idx = [int(key)]
        if not idx:
            raise SoundRecipeError(f"{path}.set.{key}", "그런 겹이 없다(이름이나 번호)")
        for i in idx:
            layers[i].update(copy.deepcopy(patch))
    layers.extend(copy.deepcopy(kid.get("add") or []))
    return out


def _check_top(spec, path):
    for k in spec:
        if k not in TOP:
            raise SoundRecipeError(f"{path}.{k}", "모르는 키다(" + ", ".join(sorted(TOP)) + ")")


_WAVS = {}


def load_wav(path, sr, stereo=False):
    """wav(PCM 8·16·24·32비트, float 32·64비트, EXTENSIBLE, 채널 몇이든, 아무 표본율) → sr float.
    stereo면 [표본, 2](모노는 양쪽 같게), 아니면 모노(채널 평균). 읽기는 wavio 하나로(12-12)."""
    key = (path, sr, stereo)
    if key in _WAVS:
        return _WAVS[key]
    from scipy.signal import resample_poly
    import wavio
    try:
        y, fr = wavio.read(path)
    except wavio.WavError as e:
        raise SoundRecipeError("wav", str(e))
    y = wavio.to_stereo(y) if stereo else y.mean(1)
    if fr != sr:
        g = math.gcd(sr, fr)
        y = resample_poly(y, sr // g, fr // g, axis=0)
    _WAVS[key] = y
    return y


def repitch(x, semis):
    """테이프처럼 음높이를 옮긴다(길이도 바뀐다). resample_poly(거르개 있음)로: 올릴 때 접힘이 없다(12-12, 전에는 선형 보간).
    x는 모노 [표본] 또는 [표본, 채널]."""
    if abs(semis) < 1e-6 or len(x) < 2:
        return x
    if not math.isfinite(semis) or abs(semis) > 96:  # 조립표 pitch(±48)와 겹 pitch(±48)가 더해질 수 있다
        raise SoundRecipeError("pitch", f"{semis} 반음 — −96~96 안이어야 한다")
    from fractions import Fraction
    from scipy.signal import resample_poly
    # 표본을 r배 빨리 읽는다 = 길이 1/r. 분모를 작게 묶어 거르개 길이를 줄인다(오차 0.2센트 안쪽, 12-12 검토)
    r = Fraction(2 ** (semis / 12)).limit_denominator(100)
    return resample_poly(x, r.denominator, r.numerator, axis=0)


# ---------- 곡선·필터 ----------

def _num(v, path, lo=None, hi=None):
    if isinstance(v, bool) or not isinstance(v, (int, float)):
        raise SoundRecipeError(path, f"숫자여야 한다: {v!r}")
    if (lo is not None and v < lo) or (hi is not None and v > hi):
        raise SoundRecipeError(path, f"{v}은 {lo}~{hi} 밖이다")
    return float(v)


def _pts(v, path):
    if isinstance(v, list):
        if not v:
            raise SoundRecipeError(path, "빈 목록")
        return [_num(x, f"{path}[{i}]", 0) for i, x in enumerate(v)]
    return [_num(v, path, 0)]


def curve(v, n, sr, tau=None, path="freq"):
    """f | [f0, f1, ...] → 표본마다 값. tau가 있으면 f0에서 f1로 지수 접근, 없으면 고른 간격 점을 로그로 잇는다."""
    p = _pts(v, path)
    if len(p) == 1:
        return np.full(n, p[0])
    t = np.arange(n) / sr
    if tau is not None and len(p) == 2:
        return p[1] + (p[0] - p[1]) * np.exp(-t / max(tau, 1e-5))
    xs = np.linspace(0, max(n - 1, 1), len(p))
    return np.exp(np.interp(np.arange(n), xs, np.log(np.maximum(p, 1e-3))))


def _rbj(kind, f, q, sr):
    w = 2 * math.pi * f / sr
    c, s = math.cos(w), math.sin(w)
    al = s / (2 * q)
    if kind == "lp":
        b = [(1 - c) / 2, 1 - c, (1 - c) / 2]
    elif kind == "hp":
        b = [(1 + c) / 2, -(1 + c), (1 + c) / 2]
    else:
        b = [al, 0, -al]
    a = [1 + al, -2 * c, 1 - al]
    return np.array(b) / a[0], np.array(a) / a[0]


def filt(x, F, sr, ps, path):
    """필터 하나. f가 움직이면 128표본 토막마다 계수를 바꾼다(상태는 이어간다)."""
    if not isinstance(F, dict):
        raise SoundRecipeError(path, "필터는 객체다")
    for k in F:
        if k not in FILTER:
            raise SoundRecipeError(f"{path}.{k}", "모르는 키다(" + ", ".join(sorted(FILTER)) + ")")
    kind = F.get("type", "lp")
    if kind not in ("lp", "hp", "bp", "comb"):
        raise SoundRecipeError(f"{path}.type", f"'{kind}' — lp | hp | bp | comb")
    if kind == "comb":
        D = max(1, int(_num(F.get("delay", 0.001), f"{path}.delay", 1e-5, 1) * sr / ps))
        fb = _num(F.get("fb", 0.7), f"{path}.fb", -0.99, 0.99)
        a = np.zeros(D + 1)
        a[0], a[D] = 1, -fb
        return lfilter([1 - abs(fb)], a, x)
    nyq = sr * 0.45
    fs = np.clip(curve(F.get("f", 1000), len(x), sr, None, f"{path}.f") * ps, 10, nyq)
    q = _num(F.get("q", 0.707), f"{path}.q", 0.05, 500)
    if np.ptp(fs) < 1e-6:
        f0 = float(fs[0])
        if kind != "bp" and "q" not in F:
            return sosfilt(butter(int(F.get("order", 2)), f0, "low" if kind == "lp" else "high", fs=sr, output="sos"), x)
        b, a = _rbj(kind, f0, q, sr)
        return lfilter(b, a, x)
    y = np.empty_like(x)
    zi = np.zeros(2)
    B = 128
    for i in range(0, len(x), B):
        b, a = _rbj(kind, float(fs[min(i + B // 2, len(x) - 1)]), q, sr)
        y[i:i + B], zi = lfilter(b, a, x[i:i + B], zi=zi)
    return y


def filters(x, F, sr, ps, path):
    if F is None:
        return x
    for i, f in enumerate(F if isinstance(F, list) else [F]):
        x = filt(x, f, sr, ps, f"{path}[{i}]" if isinstance(F, list) else path)
    return x


_PINK_B = [0.049922035, -0.095993537, 0.050612699, -0.004408786]
_PINK_A = [1, -2.494956002, 2.017265875, -0.522189400]


def envelope(E, n, sr, dur, path):
    t = np.arange(n) / sr
    if isinstance(E, dict):
        p = _num(E.get("bell", 2), f"{path}.bell", 0.1, 20)
        e = np.sin(np.pi * np.clip(t / max(dur, 1e-4), 0, 1)) ** p
    else:
        E = E if E is not None else [0.002, 0, dur * 0.25, 1]
        if not isinstance(E, list) or len(E) not in (3, 4):
            raise SoundRecipeError(path, "[어택, 유지, 감쇠 τ, 어택 곡선] 또는 {\"bell\": 지수}")
        att, hold, dec = (_num(E[i], f"{path}[{i}]", 0) for i in range(3))
        shape = _num(E[3], f"{path}[3]", 0.05, 20) if len(E) > 3 else 1.0
        a = np.clip(t / max(att, 1e-5), 0, 1) ** shape
        d = np.exp(-np.maximum(t - att - hold, 0) / dec) if dec > 0 else 1.0
        e = a * d
    f = min(n, int(0.005 * sr))
    if f > 1:
        e = e.copy()
        e[-f:] *= np.linspace(1, 0, f)
    return e


# ---------- 겹 ----------

def _layer(L, sr, rng, top_pitch, path):
    if not isinstance(L, dict):
        raise SoundRecipeError(path, "겹은 객체다")
    for k in L:
        if k not in LAYER:
            raise SoundRecipeError(f"{path}.{k}", "모르는 키다(" + ", ".join(sorted(LAYER)) + ")")
    count = int(_num(L.get("count", 1), f"{path}.count", 1, 400))
    if count > 1:
        return _grains(L, count, sr, rng, top_pitch, path)
    src = L.get("src", "noise")
    if not isinstance(src, str) or not (src in SRCS or src.startswith("wav:")):
        raise SoundRecipeError(f"{path}.src", f"'{src}' — noise | sine | saw | fm | click | wav:<경로>")
    semis = top_pitch + _num(L.get("pitch", 0), f"{path}.pitch", -48, 48)
    ps = 2 ** (semis / 12)
    if src.startswith("wav:"):
        w = src[4:]
        if not os.path.isfile(w):
            raise SoundRecipeError(f"{path}.src", f"소리 파일이 없다: {w} (지금 폴더 {os.getcwd()} 기준)")
        x = repitch(load_wav(w, sr), semis)
        if "dur" in L:
            x = x[: int(_num(L["dur"], f"{path}.dur", 0.001, 30) * sr)]
        dur = len(x) / sr
        n = len(x)
        pk = np.abs(x).max()
        x = filters(x / pk if pk > 0 else x, L.get("filter"), sr, ps, f"{path}.filter")
    else:
        dur = _num(L.get("dur", 0.3), f"{path}.dur", 0.0005, 30)
        n = max(2, int(dur * sr))
        t = np.arange(n) / sr
        if src == "noise":
            x = rng.standard_normal(n + 4096)
            if L.get("color", "white") == "pink":
                x = lfilter(_PINK_B, _PINK_A, x)
            elif L.get("color", "white") != "white":
                raise SoundRecipeError(f"{path}.color", "white | pink")
            x = x[4096:]
        elif src == "click":
            wave = L.get("wave", "pulse")
            if wave == "pulse":
                x = 0.5 * (1 - np.cos(2 * np.pi * t / dur))
            elif wave == "n":
                x = np.sin(2 * np.pi * t / dur)
            else:
                raise SoundRecipeError(f"{path}.wave", "pulse | n")
        else:
            f = curve(L.get("freq", 440), n, sr, L.get("tau"), f"{path}.freq") * ps
            x = _tone(src, f, t, L, sr, rng, path)
        x = filters(x, L.get("filter"), sr, ps, f"{path}.filter")
        if src == "noise":
            r = np.sqrt(np.mean(x ** 2))
            x = x * (0.35 / r) if r > 0 else x
        else:
            pk = np.abs(x).max()
            x = x / pk if pk > 0 else x
    if "drive" in L:
        g = 10 ** (_num(L["drive"], f"{path}.drive", 0, 48) / 20)
        x = np.tanh(x * g) / np.tanh(g)
    x = filters(x, L.get("post"), sr, ps, f"{path}.post")
    x = x * envelope(L.get("env"), n, sr, dur, f"{path}.env")
    if "trem" in L:
        tr = L["trem"]
        if not isinstance(tr, list) or len(tr) != 4:
            raise SoundRecipeError(f"{path}.trem", "[빠르기0, 빠르기1, 깊이0, 깊이1]")
        u = np.linspace(0, 1, n)
        rate = tr[0] + (tr[1] - tr[0]) * u
        depth = np.clip(tr[2] + (tr[3] - tr[2]) * u, 0, 1)
        x = x * (1 - depth * (0.5 + 0.5 * np.sin(2 * np.pi * np.cumsum(rate) / sr)))
    if L.get("reverse"):
        x = x[::-1].copy()
    return x * 10 ** (_num(L.get("gain", 0), f"{path}.gain", -96, 24) / 20)


def _tone(src, f, t, L, sr, rng, path):
    n = len(f)
    if src == "fm":
        ratio = _num(L.get("ratio", 1.4), f"{path}.ratio", 0.01, 32)
        idx = L.get("index", [2, 0])
        idx = idx if isinstance(idx, list) else [idx, idx]
        I = curve([max(float(idx[0]), 1e-3), max(float(idx[-1]), 1e-3)], n, sr, None, f"{path}.index")
        ph = 2 * np.pi * np.cumsum(f) / sr
        return np.sin(ph + I * np.sin(ph * ratio))
    parts = L.get("partials", [1])
    if not isinstance(parts, list) or not parts:
        raise SoundRecipeError(f"{path}.partials", "배수 목록")
    amps = L.get("pamp") or [1 / math.sqrt(i + 1) for i in range(len(parts))]
    pdec = L.get("pdecay")
    det = _num(L.get("detune", 0), f"{path}.detune", 0, 1200)
    cents = [0.0] if det == 0 else [-det, det]
    out = np.zeros(n)
    for i, r in enumerate(parts):
        a = float(amps[i]) if i < len(amps) else 0.0
        if a == 0 or f.max() * float(r) * 2 ** (det / 1200) > sr * 0.45:
            continue  # 나이퀴스트를 넘는 부분음은 접혀 들리므로 뺀다
        dec = 1.0
        if pdec:
            u = i / max(len(parts) - 1, 1)
            dec = np.exp(-t / max(pdec[0] + (pdec[1] - pdec[0]) * u, 1e-4))
        for c in cents:
            ph = 2 * np.pi * np.cumsum(f * float(r) * 2 ** (c / 1200)) / sr + rng.uniform(0, 2 * np.pi)
            w = np.sin(ph) if src == "sine" else 2 * ((ph / (2 * np.pi)) % 1.0) - 1
            out += a * dec * w
    return out


def _grains(L, count, sr, rng, top_pitch, path):
    sp = L.get("spread", [0, 0.3])
    if not isinstance(sp, list) or len(sp) != 2:
        raise SoundRecipeError(f"{path}.spread", "[t0, t1]")
    t0, t1 = _num(sp[0], f"{path}.spread[0]", 0), _num(sp[1], f"{path}.spread[1]", 0)
    rnd = L.get("rand") or {}
    for k in rnd:
        if k not in ("freq", "filter", "gain", "dec", "dur"):
            raise SoundRecipeError(f"{path}.rand.{k}", "freq | filter | gain | dec | dur")
    dense = L.get("density", "uniform")
    if dense == "exp":
        times = t0 + np.minimum(rng.exponential((t1 - t0) / 3 + 1e-6, count), t1 - t0)
    elif dense == "uniform":
        times = rng.uniform(t0, t1, count)
    else:
        raise SoundRecipeError(f"{path}.density", "uniform | exp")
    one = {k: v for k, v in L.items() if k not in ("count", "spread", "density", "rand", "at")}
    pieces = []
    for g in range(count):
        G = copy.deepcopy(one)
        for k, (lo, hi) in rnd.items():
            v = float(np.exp(rng.uniform(np.log(max(lo, 1e-6)), np.log(max(hi, 1e-6))))) if k in ("freq", "filter") else float(rng.uniform(lo, hi))
            if k == "freq":
                G["freq"] = v
                G.pop("tau", None)
            elif k == "filter":
                F = G.get("filter")
                F = F[0] if isinstance(F, list) else F
                if isinstance(F, dict):
                    F["f"] = v
            elif k == "gain":
                G["gain"] = float(G.get("gain", 0)) + v
            elif k == "dur":
                G["dur"] = v
            elif k == "dec":
                e = list(G.get("env") or [0.001, 0, v, 1])
                e[2] = v
                G["env"] = e
        x = _layer(G, sr, np.random.default_rng(rng.integers(1 << 31)), top_pitch, f"{path}(알갱이)")
        pieces.append((int(times[g] * sr), x))
    n = max(i + len(x) for i, x in pieces)
    out = np.zeros(n)
    for i, x in pieces:
        out[i:i + len(x)] += x
    return out / math.sqrt(count) * 1.5


# ---------- 조립표 ----------

def render_recipe(spec, sr, path="sound", with_send=False):
    """조립표(dict) → 모노 파형. with_send면 (마른 소리, 울림 보낼 소리)."""
    if not isinstance(spec, dict):
        raise SoundRecipeError(path, "맨 위는 객체여야 한다")
    _check_top(spec, path)
    if spec.get("extends"):
        raise SoundRecipeError(f"{path}.extends", "이어받기는 load(이름, 폴더)로 푼다")
    if "set" in spec or "add" in spec:
        spec = merge({}, spec, path)
    seed = int(_num(spec.get("seed", 1), f"{path}.seed"))
    top = _num(spec.get("pitch", 0), f"{path}.pitch", -48, 48)
    layers = spec.get("layers") or []
    if not isinstance(layers, list) or not layers:
        raise SoundRecipeError(f"{path}.layers", "겹이 하나는 있어야 한다")
    parts = []
    for i, L in enumerate(layers):
        p = f"{path}.layers[{i}]"
        x = _layer(L, sr, np.random.default_rng([seed, i]), top, p)
        at = int(_num(L.get("at", 0), f"{p}.at", 0, 60) * sr)
        # 녹음(wav:) 겹은 이미 제 공간이 있어 기본 울림 보냄 0(12-12). 적으면 그대로
        send = _num(L.get("send", 0.0 if str(L.get("src", "")).startswith("wav:") else SEND), f"{p}.send", 0, 1)
        parts.append((at, x, send))
    n = max(a + len(x) for a, x, _ in parts)
    dry, wet = np.zeros(n), np.zeros(n)
    for a, x, s in parts:
        dry[a:a + len(x)] += x
        wet[a:a + len(x)] += x * s
    g = 10 ** (_num(spec.get("gain", 0), f"{path}.gain", -96, 24) / 20)
    return (dry * g, wet * g) if with_send else dry * g


def main():
    import argparse, wave
    a = argparse.ArgumentParser()
    a.add_argument("name")
    a.add_argument("--sounds", action="append", default=[])
    a.add_argument("--out", required=True)
    o = a.parse_args()
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Samples~", "Sounds")
    y = render_recipe(load(o.name, o.sounds + [here]), 48000, "sounds/" + o.name)
    pk = np.abs(y).max()
    y = y / pk * 0.89 if pk > 0 else y
    with wave.open(o.out, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(48000)
        w.writeframes((y * 32767).astype("<i2").tobytes())
    print("wrote", o.out, f"{len(y) / 48000:.2f}s")


if __name__ == "__main__":
    main()
