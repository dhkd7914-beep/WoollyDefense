# 사건 목록(또는 옛 fight.json)에 맞춘 효과음 합성. 소리 이름 자리에 wav 경로를 주면 그 파일을 튼다('a.wav+b.wav'는 겹침).
# python sfx.py --cues cues.json --out out.wav [--map map.json] [--sounds <조립표 폴더>]... [--keys keys.json] [--scale 1]
# python sfx.py --fight fight.json --out out.wav [--scale 2.5]   (옛 시험 전투 대본)
# cues: [{"t": 초, "kind": 사건 종류, "recipe": 이름, "sound": 소리 이름, "strength": 0~1, "dur": 초,
#         "pitch": 반음, "gain": dB, "step": 연속기 몇째 타(타마다 +step-semis 반음), "role": light|heavy|finisher, "rate": 장면 빠르기}]
# keys: [{"t": 벽 초, "role": ...}] — 덕킹·마무리 쉼·재기에 쓴다.
# 소리 고르기: cue.sound → map[recipe] → map[kind] → 종류 기본 → 레시피 기본.
# 이름 풀기: --sounds 폴더의 <이름>.json(소리 조립표) > 패키지 Samples~/Sounds/<이름>.json > 아래 SOUNDS 합성음 > wav 경로.
# 믹스: 휘두름 덕킹(맞는 순간 −4 dB), 앞 소리 꼬리 덕킹(다음 키 −4 dB), 마무리 키 앞 전체 −8 dB와 쉼, 소리마다 울림 보냄,
#       마스터 25 Hz 고역통과·120 Hz 아래 모노·소프트 클립 1.5 dB → −16 LUFS → 트루피크 −1 dBTP. 결과 옆에 <wav>.json·<wav>.png(재기).
import json, os, sys
import numpy as np
from scipy.signal import butter, sosfilt, sosfiltfilt, fftconvolve

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sound_recipe as recipes  # noqa: E402
import loudness  # noqa: E402

SR = 48000
rng = np.random.default_rng(7)


def t_(dur): return np.arange(int(dur * SR)) / SR
def bp(x, lo, hi, order=2): return sosfilt(butter(order, [lo, hi], "band", fs=SR, output="sos"), x)
def lp(x, f, order=2): return sosfilt(butter(order, f, "low", fs=SR, output="sos"), x)
def hp(x, f, order=2): return sosfilt(butter(order, f, "high", fs=SR, output="sos"), x)
def env(n, att, dec, shape=1.0):
    t = np.arange(n) / SR
    a = np.clip(t / max(att, 1e-4), 0, 1)
    d = np.exp(-np.maximum(t - att, 0) / max(dec, 1e-4) * shape)
    return a * d


def sweep_noise(dur, f0, f1, width=0.6, steps=24):
    """시간 따라 가운데 주파수가 움직이는 띠 잡음(칼바람)."""
    n = int(dur * SR)
    out = np.zeros(n)
    noise = rng.standard_normal(n + SR // 10)
    seg = n // steps + 1
    win = np.hanning(seg * 2)
    for k in range(steps):
        fc = f0 * (f1 / f0) ** (k / max(steps - 1, 1))
        y = bp(noise, fc * (1 - width / 2), min(fc * (1 + width / 2), SR / 2 - 100))[:n]
        s = max(0, k * seg - seg // 2)
        e = min(n, s + seg * 2)
        out[s:e] += y[s:e] * win[: e - s]
    return out


def whoosh(dur=0.22, f0=500, f1=2600, peak=0.45):
    n = int(dur * SR)
    x = sweep_noise(dur, f0, f1)
    t = np.arange(n) / n
    e = np.sin(np.pi * np.clip(t / peak, 0, 1) * 0.5) * np.where(t < peak, 1, np.exp(-(t - peak) / (1 - peak) * 4))
    return x * e


def clang(f=1450, dur=0.9, bright=1.0):
    t = t_(dur)
    x = np.zeros_like(t)
    for i, (r, a, d) in enumerate([(1, 1, 0.5), (2.76, 0.6, 0.32), (5.40, 0.45, 0.2), (8.93, 0.3, 0.12), (13.3, 0.2 * bright, 0.07)]):
        ff = f * r * (1 + rng.uniform(-0.004, 0.004))
        if ff > SR / 2 - 500: continue
        x += a * np.sin(2 * np.pi * ff * t + rng.uniform(0, 6.28)) * np.exp(-t / d)
    click = hp(rng.standard_normal(len(t)), 2500) * np.exp(-t / 0.006)
    return x * 0.6 + click * 0.8


def impact(dur=0.5, f0=95, f1=45, punch=1.0):
    t = t_(dur)
    f = f1 + (f0 - f1) * np.exp(-t / 0.05)
    body = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / 0.12)
    crack = lp(rng.standard_normal(len(t)), 3500) * np.exp(-t / 0.025)
    return body * 1.0 + crack * 0.5 * punch


def boom(dur=1.6):
    t = t_(dur)
    low = np.sin(2 * np.pi * np.cumsum(38 + 50 * np.exp(-t / 0.08)) / SR) * np.exp(-t / 0.45)
    rumble = lp(rng.standard_normal(len(t)), 220, 4) * np.exp(-t / 0.6) * 2.5
    crack = bp(rng.standard_normal(len(t)), 600, 6000) * np.exp(-t / 0.04)
    return low + rumble + crack * 0.7


def poof(dur=0.7):
    n = int(dur * SR)
    x = lp(rng.standard_normal(n), 900, 2) + 0.4 * sweep_noise(dur, 1400, 400, 0.8)
    return x * env(n, 0.03, 0.18)


def thud(dur=0.25):
    n = int(dur * SR)
    return lp(rng.standard_normal(n), 400, 2) * env(n, 0.005, 0.05) * 1.5


def charge(dur=0.45):
    t = t_(dur)
    f = 300 * (6 ** (t / dur))
    tone = np.sin(2 * np.pi * np.cumsum(f) / SR) * (0.5 + 0.5 * np.sin(2 * np.pi * 28 * t))
    air = hp(rng.standard_normal(len(t)), 3000) * 0.3
    e = (t / dur) ** 1.5 * np.exp(-np.maximum(t - dur * 0.85, 0) / 0.04)
    return (tone * 0.5 + air) * e


def zap(dur=0.35):
    """번개가 칼에 꽂히는 지직: 톱니 웅웅 + 끊겼다 이어지는 높은 잡음."""
    t = t_(dur); n = len(t)
    saw = ((t * 110) % 1.0) * 2 - 1 + 0.5 * (((t * 233) % 1.0) * 2 - 1)
    buzz = bp(saw, 300, 4000)
    gate = lp((rng.random(n // 220 + 1) < 0.55).repeat(220)[:n].astype(float), 400)
    crack = hp(rng.standard_normal(n), 2500) * gate
    return (buzz * 0.5 + crack * 0.9) * np.exp(-t / (dur * 0.35))


def thunder(dur=2.4):
    """천둥: 첫 0.15초 갈라지는 터짐 여러 번 + 길게 굴러가는 낮은 울림 + 쿵."""
    t = t_(dur); n = len(t)
    crack = np.zeros(n)
    for _ in range(6):
        i = int(rng.uniform(0, 0.15) * SR); m = int(0.05 * SR)
        seg = hp(rng.standard_normal(m), 800) * np.exp(-np.arange(m) / SR / 0.012)
        crack[i:i + m] += seg[: n - i] * rng.uniform(0.5, 1.0)
    slow = lp(rng.standard_normal(n), 3, 2); slow = 0.6 + 0.4 * slow / (np.max(np.abs(slow)) + 1e-9)
    rum = lp(rng.standard_normal(n), 180, 4) * 3.0 * slow * np.exp(-t / 0.8) * np.clip(t / 0.05, 0, 1)
    thump = np.sin(2 * np.pi * np.cumsum(30 + 40 * np.exp(-t / 0.06)) / SR) * np.exp(-t / 0.3)
    return crack * 1.2 + rum + thump * 0.8


def hum(dur=1.0):
    """번개 충전: 차오르는 전기 웅웅 + 점점 잦아지는 지직."""
    t = t_(dur); n = len(t)
    ph = np.cumsum(70 * (2.5 ** (t / dur))) / SR
    tone = bp((ph % 1.0) * 2 - 1, 80, 3000)
    gate = lp((rng.random(n // 300 + 1) < 0.4).repeat(300)[:n].astype(float), 300)
    crk = hp(rng.standard_normal(n), 3000) * gate * (t / dur)
    e = (t / dur) ** 1.2 * np.exp(-np.maximum(t - dur * 0.9, 0) / 0.05)
    return (tone * 0.6 + crk * 0.5) * e


def tinkle(dur=0.9, count=5):
    t = t_(dur)
    x = np.zeros_like(t)
    for _ in range(count):
        st = rng.uniform(0, dur * 0.5)
        f = rng.uniform(2800, 6500)
        tt = np.maximum(t - st, 0)
        x += np.sin(2 * np.pi * f * tt) * np.exp(-tt / rng.uniform(0.08, 0.2)) * (t >= st) * rng.uniform(0.3, 1)
    return x * 0.5


def shimmer(dur=1.4):
    t = t_(dur)
    air = hp(rng.standard_normal(len(t)), 4000) * (t / dur) * np.exp(-np.maximum(t - dur * 0.6, 0) / 0.25)
    rise = np.sin(2 * np.pi * np.cumsum(600 * 3 ** (t / dur)) / SR) * 0.25 * np.exp(-t / 0.9)
    return air * 0.6 + rise + tinkle(dur, 9) * 0.6


def roar(dur=1.5):
    """맹수 포효: 낮은 으르렁(0.15초) → 터지는 울부짖음 → 길게 끌며 거칠게 잦아듦. 성대 떨림(톱니+거친 흔들림) + 목 울림(포먼트) + 숨소리 + 밑울림."""
    n = int(dur * SR); t = np.arange(n) / SR
    # 음높이: 으르렁 70Hz → 울부짖음 150Hz로 솟았다 110Hz로 처진다. 떨림(지터)으로 거칠게
    f0 = np.interp(t, [0, 0.14, 0.3, 0.9, dur], [70, 95, 150, 120, 85])
    f0 = f0 * (1 + 0.035 * lp(rng.standard_normal(n), 25) * 6)
    ph = 2 * np.pi * np.cumsum(f0) / SR
    saw = 2 * ((ph / (2 * np.pi)) % 1.0) - 1
    grit = 1 + 0.55 * np.sin(2 * np.pi * 33 * t + 2.0 * np.sin(2 * np.pi * 7 * t))  # 목 떨림(으르렁 결)
    voice = saw * grit
    vox = bp(voice, 280, 700) * 1.0 + bp(voice, 750, 1300) * 0.8 + bp(voice, 1900, 3200) * 0.35
    breath = bp(rng.standard_normal(n), 350, 4200) * 0.55
    sub = np.sin(2 * np.pi * np.cumsum(f0 * 0.5) / SR) * 0.5
    e = np.interp(t, [0, 0.03, 0.14, 0.2, 0.32, 0.85, dur], [0, 0.35, 0.45, 1.0, 0.95, 0.55, 0])
    x = (vox + breath * (0.4 + 0.6 * e)) * e + sub * e
    return np.tanh(x * 2.2) * 0.8


def bite_storm(dur=0.75, count=60, bites=7):
    """섬광이 몸을 물어뜯는 소리: 아주 짧은 쇳소리 칼바람(쉭) 수십 개 + 이빨이 맞물리는 '콱' 몇 번."""
    n = int(dur * SR); out = np.zeros(n + SR // 5)
    for k in range(count):
        i = int(rng.uniform(0, dur * 0.85) * SR)
        L = int(rng.uniform(0.012, 0.03) * SR)
        f = rng.uniform(3000, 7000)
        z = bp(rng.standard_normal(L), f * 0.7, min(f * 1.4, SR / 2 - 200)) * np.hanning(L) * rng.uniform(0.3, 0.8)
        out[i:i + L] += z
    for k in range(bites):
        i = int((0.02 + k * dur * 0.82 / bites + rng.uniform(-0.02, 0.02)) * SR)
        c = layer((impact(0.18, 160, 70, 1.2), 0.9), (clang(rng.uniform(900, 1300), 0.25, 0.6), 0.35))
        out[i:i + len(c)] += c[: max(0, len(out) - i)]
    return out


def wall_at(stops, t):
    return t + sum(d for a, d in stops if a < t - 1e-4)


def layer(*parts):
    """(소리, 크기) 여럿을 길이를 맞춰 더한다. 모노 [표본]이나 스테레오 [표본, 2](섞이면 스테레오로)."""
    n = max(len(x) for x, _ in parts)
    st = any(x.ndim == 2 for x, _ in parts)
    def fit(x):
        if st and x.ndim == 1:
            x = np.stack([x, x], 1)
        return np.pad(x, [(0, n - len(x))] + [(0, 0)] * (x.ndim - 1))
    return sum(fit(x) * g for x, g in parts)


# 소리 이름 → (만들기, 기본 크기). 만들기는 cue(c: 세기 s, 음높이 p, 길이 dur)를 받는다.
SOUNDS = {
    "whoosh": (lambda c: whoosh(0.2, 450 * c["p"], 2600 * c["p"]), 0.55),
    "heavy_whoosh": (lambda c: whoosh(0.42, 300, 2200, 0.55), 0.8),
    "thin_whoosh": (lambda c: whoosh(0.12, 2000, 7000, 0.3), 0.6),
    "wind": (lambda c: whoosh(0.3, 250, 4000, 0.6), 0.9),
    "clang": (lambda c: clang(rng.uniform(1300, 1800), 0.7), 0.45),
    "clash": (lambda c: layer((clang(1250, 1.3, 1.3), 1.0), (impact(0.5, 110, 50), 0.75)), 0.8),
    "hit": (lambda c: impact(0.4, 120, 60, 1.4), 0.55),
    "boom": (lambda c: boom(), 0.9),
    "charge": (lambda c: charge(c.get("dur", 0.35) + 0.1), 0.35),
    "thud": (lambda c: thud(), 0.35),
    "land": (lambda c: layer((thud(0.35), 1.0), (impact(0.25, 90, 50, 0.8), 0.6)), 0.6),
    "poof": (lambda c: poof(), 0.55),
    "tinkle": (lambda c: tinkle(0.8, 4), 0.22),
    "shimmer": (lambda c: shimmer(c.get("dur", 0.8) + 0.6), 0.4),
    "flare": (lambda c: layer((whoosh(0.18, 300, 1200), 0.35), (impact(0.25, 140, 80, 0.5), 0.2)), 1.0),
    "roar": (lambda c: roar(1.5), 1.1),
    "bite_storm": (lambda c: bite_storm(0.75), 0.5),
    "zap": (lambda c: zap(0.35), 0.5),
    "thunder": (lambda c: thunder(2.4), 1.0),
    "hum": (lambda c: hum(1.0), 0.45),
}
KIND = {"swing": "whoosh", "thrust": "thin_whoosh", "hit": "hit", "clash": "clash", "plant": "thud",
        "dash": "wind", "spin": "heavy_whoosh", "land": "land", "charge": "charge", "dissolve": "shimmer"}
RECIPE = {"fx_slashW": "whoosh", "fx_slashO": "whoosh", "fx_ring": "heavy_whoosh", "fx_spark": "clang",
          "fx_clash": "clash", "fx_hit": "hit", "fx_shock": "boom", "fx_streak": "thin_whoosh", "refwave": "wind",
          "fx_charge": "charge", "fx_dust": "thud", "fx_smoke": "poof", "fx_redflare": "flare",
          "fx_sparkle": "tinkle", "fx_dissolve": "shimmer"}
# 소리를 사건보다 조금 앞에 둔다(바람 소리는 칼이 지나가기 전부터 들린다).
LEAD = {"whoosh": 0.03, "heavy_whoosh": 0.05, "thin_whoosh": 0.02, "wind": 0.04}


SAMPLES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Samples~", "Sounds")
SWING_KINDS = {"swing", "thrust", "spin", "dash"}
SWING_NAMES = {"whoosh", "heavy_whoosh", "thin_whoosh", "wind"}
TARGET_LUFS, CEILING_DB, SOFT_CLIP_DB = -16.0, -1.0, 1.5
SEND = 0.3  # 합성음의 울림 보냄(조립표는 겹마다 send). 녹음 wav는 0: 이미 제 공간이 있다(12-12)
MAP_FILE = "_map.json"  # 프로젝트 소리 폴더의 이름표: {"s_hit": "Bought/hit_03.wav" | "조립표 이름"}


def is_file_sound(key):
    return key.lower().endswith(".wav") or ".wav+" in key.lower()


def load_wav(path):
    """wav(PCM·float·EXTENSIBLE, 채널 몇이든, 아무 표본율) → SR 스테레오 float [표본, 2](녹음의 좌우를 살린다, 12-12)."""
    return recipes.load_wav(path, SR, stereo=True)


def project_map(dirs):
    """소리 폴더들의 _map.json을 합친다(앞 폴더가 먼저). wav 상대 경로는 그 _map.json 자리 기준으로 푼다.
    장면 틀이 적은 합성 소리 이름(s_hit, s_finisher …)을 프로젝트의 산 녹음으로 바꾸는 자리다."""
    out = {}
    for d in dirs:
        p = os.path.join(d, MAP_FILE)
        if os.path.abspath(d) == os.path.abspath(SAMPLES) or not os.path.isfile(p):
            continue
        try:
            with open(p, encoding="utf-8") as f:
                m = json.load(f)
        except (OSError, ValueError) as e:
            raise SystemExit(f"소리 이름표를 못 읽음: {p} — {e}")
        if not isinstance(m, dict):
            raise SystemExit(f"소리 이름표는 {{이름: 소리}} 객체여야 한다: {p}")
        for k, v in m.items():
            if not isinstance(v, str) or not v.strip():
                raise SystemExit(f"소리 이름표 {p}의 '{k}' 값이 글자가 아니다")
            k, v = k.strip(), v.strip()
            if k in out:
                continue
            if is_file_sound(v):
                v = "+".join(x if os.path.isabs(x) else os.path.normpath(os.path.join(d, x)) for x in (s.strip() for s in v.split("+")) if x)
            out[k] = v
    return out


def file_sound(key):
    parts = [k.strip() for k in key.split("+") if k.strip()]
    return layer(*[(load_wav(k), 1.0) for k in parts])


def pick(c, user_map, dirs=(), missing_out=None, pmap=None, origin_out=None):
    """큐의 소리 이름. origin_out(목록)을 주면 _map.json으로 바꿔 끼운 원래 이름을 넣는다(없으면 None)."""
    for key in (c.get("sound"), user_map.get(c.get("recipe") or ""), user_map.get(c.get("kind") or ""),
                KIND.get(c.get("kind") or ""), RECIPE.get(c.get("recipe") or "")):
        orig = None
        if key and pmap and key in pmap:
            orig, key = key, pmap[key]
        if key == MAP_FILE[:-5]:
            raise SystemExit(f"'{key}'는 소리 이름표 파일이다. 소리 이름이 아니다")
        if key and origin_out is not None:
            origin_out[:] = [orig]
        if key:
            if recipes.find(key, dirs):
                return key
            if is_file_sound(key):
                parts = [k.strip() for k in key.split("+") if k.strip()]
                ok_parts = []
                for k in parts:
                    if os.path.isfile(k):
                        ok_parts.append(k)
                    elif missing_out is not None:
                        missing_out.append(k)
                        print(f"경고: 소리 파일이 없어 건너뛴다: {k}", file=sys.stderr)
                    else:
                        raise SystemExit(f"소리 파일이 없다: {k} (지금 폴더 {os.getcwd()} 기준)")
                if not ok_parts:
                    return None
                return "+".join(ok_parts)
            if key not in SOUNDS:
                found = sorted({f[:-5] for d in dirs if os.path.isdir(d) for f in os.listdir(d) if f.endswith(".json") and f != MAP_FILE})
                raise SystemExit(f"모르는 소리 이름: {key} (조립표: {', '.join(found) or '없음'} / 합성음: {', '.join(SOUNDS)})")
            return key
    return None


def cue_semis(c, step_semis=1.0):
    """큐 음높이(반음) = pitch + step·step_semis + 12·log2(빠르기^0.2). 멈춤(빠르기 0)은 그대로."""
    s = float(c.get("pitch", 0) or 0) + float(c.get("step", 0) or 0) * step_semis
    r = c.get("rate")
    if r is not None and float(r) > 0:
        s += 12 * np.log2(min(max(float(r), 0.1), 2.0) ** 0.2)
    return s


def source(name, dirs):
    """소리 이름의 출처: 'recorded'(wav 파일, wav 겹이 있는 조립표) 또는 'synth'(합성음, 합성 겹만 있는 조립표)."""
    if recipes.find(name, dirs):
        try:
            spec = recipes.load(name, dirs)
        except recipes.SoundRecipeError:
            return "synth"
        srcs = [str(L.get("src", "")) for L in spec.get("layers", []) if isinstance(L, dict)]
        return "recorded" if any(x.startswith("wav:") for x in srcs) else "synth"
    return "recorded" if is_file_sound(name) else "synth"


def make_sound(c, name, dirs):
    """큐 하나 → (마른 소리, 울림 보낼 소리)."""
    s = float(c.get("strength", 0.7))
    k = (0.6 + 0.6 * min(max(s, 0.0), 1.5))
    if recipes.find(name, dirs):
        try:
            dry, wet = recipes.render_recipe(recipes.load(name, dirs), SR, "sounds/" + name, with_send=True)
        except recipes.SoundRecipeError as e:
            raise SystemExit(f"소리 조립표 오류 — {e}")
        return dry * k, wet * k
    if is_file_sound(name):
        try:
            x = file_sound(name) * k
        except recipes.SoundRecipeError as e:
            raise SystemExit(f"소리 파일 오류 — {e}")
        return x, np.zeros(len(x))  # 녹음: 스테레오 그대로, 울림 보냄 0
    else:
        make, gain = SOUNDS[name]
        x = make(dict(c, p=rng.uniform(0.85, 1.2), s=s)) * gain * k
    return x, x * SEND


def dip(n, i0, keys, db, att, hold, rel):
    """키마다 db만큼 내렸다 돌아오는 이득 곡선(소리 시작 i0 기준, 길이 n)."""
    g = np.zeros(n)
    t = (i0 + np.arange(n)) / SR
    for K in keys:
        pts = [K - att, K, K + hold, K + hold + rel]
        g = np.minimum(g, np.interp(t, pts, [0, db, db, 0], left=0, right=0))
    return 10 ** (g / 20)


def finisher_curve(n, K, gap, min_ramp_t=None):
    """마무리 키 K 앞 소리에 거는 이득: K−gap−0.1초부터 −8 dB, K−gap부터 K까지 쉼(−60 dB), K 뒤 −8 dB에서 0.4초 동안 돌아온다.
    min_ramp_t가 주어지면 그 시각(예: 직전 heavy 타격 + 0.18s)보다 앞에서는 감쇠를 시작하지 않는다."""
    t = np.arange(n) / SR
    silence_start = K - gap
    ramp_end = K - gap - 0.1
    ramp_start = K - gap - 0.115
    if min_ramp_t is not None and ramp_start < min_ramp_t:
        ramp_start = min(min_ramp_t, silence_start - 0.015)
        ramp_end = min(max(ramp_start + 0.005, ramp_end), silence_start - 0.005)
    pts = [ramp_start, ramp_end, silence_start - 0.01, silence_start, K, K + 1e-4, K + 0.4]
    db = np.interp(t, pts, [0, -8, -8, -60, -60, -8, 0], left=0, right=0)
    return 10 ** (db / 20)


_WAV_LEAD_CACHE = {}


def _wav_onset_lead(key):
    """Cached onset lead (loudStartSec clamped 0..0.25s) across '+'-joined WAV paths."""
    if not key:
        return 0.0
    if key in _WAV_LEAD_CACHE:
        return _WAV_LEAD_CACHE[key]
    leads = []
    try:
        from assets import measure as _measure
        for part in key.split("+"):
            p = part.strip()
            if os.path.isfile(p):
                with open(p, "rb") as f:
                    w = _measure.wav(f.read())
                if w and w.get("loudStartSec") is not None:
                    leads.append(float(w["loudStartSec"]))
    except Exception:
        pass
    lead = max(0.0, min(0.25, min(leads))) if leads else 0.0
    _WAV_LEAD_CACHE[key] = lead
    return lead


def room():
    """울림(두 채널을 서로 다른 잡음으로, RT60 약 1.1초)."""
    r = np.random.default_rng(11)
    ir_t = t_(0.9)
    irs = []
    for _ in range(2):
        ir = r.standard_normal(len(ir_t)) * np.exp(-ir_t / 0.16)
        ir = lp(ir, 5000)
        irs.append(ir / np.sqrt(np.sum(ir ** 2)))
    return irs


def limit(st, ceiling_db, look=0.0015, release=0.08):
    """트루피크 리미터: 앞보기 1.5 ms, 놓기 80 ms."""
    from scipy.ndimage import minimum_filter1d, uniform_filter1d
    c = 10 ** (ceiling_db / 20)
    need = np.minimum(1.0, c / np.maximum(loudness.tp_envelope(st), 1e-12))
    if need.min() >= 1.0:
        return st
    L = max(1, int(look * SR))
    g = uniform_filter1d(minimum_filter1d(need, 2 * L + 1), L + 1)
    a = np.exp(-1 / (release * SR))
    out = np.empty_like(g)
    prev = 1.0
    for i, v in enumerate(g):
        prev = v if v < prev else v + (prev - v) * a
        out[i] = prev
    return st * out[:, None]


def master(st):
    """25 Hz 고역통과 → 120 Hz 아래 모노 → 소프트 클립 1.5 dB → −16 LUFS → 트루피크 −1 dBTP."""
    st = sosfilt(butter(2, 25, "high", fs=SR, output="sos"), st, axis=0)
    M, S = (st[:, 0] + st[:, 1]) / 2, (st[:, 0] - st[:, 1]) / 2
    # 위상이 돌지 않게(앞뒤 거르기): 한쪽만 있는 녹음이 반대쪽으로 새지 않는다(12-12)
    hp = butter(2, 120, "high", fs=SR, output="sos")
    S = sosfiltfilt(hp, S) if len(S) > 15 else sosfilt(hp, S)  # 앞뒤 거르기는 15표본보다 길어야 한다
    st = np.stack([M + S, M - S], 1)
    pk = np.abs(st).max()
    if pk <= 0:
        return st
    r = 0.76  # T·tanh(x/T)에서 정점이 SOFT_CLIP_DB만큼 눌리는 비
    T = pk / r
    st = T * np.tanh(st / T)
    for _ in range(4):
        L = loudness.integrated(st, SR)
        if not np.isfinite(L):
            break
        st = limit(st * 10 ** ((TARGET_LUFS - L) / 20), CEILING_DB - 0.2)
        if abs(loudness.integrated(st, SR) - TARGET_LUFS) < 0.3:
            break
    return st


def render(cues, out, user_map, k=1.0, tail=1.5, length=0.0, sounds=None, keys=None, step_semis=1.0, gap=0.15,
           auto_onset_lead=True, tail_fade=True):
    # length: 영상 길이(초). 마지막 큐 + 꼬리보다 짧으면 큐 쪽, 길면 영상 끝까지 조용히 채운다
    dirs = [d for d in (sounds or [])] + [SAMPLES]
    keys = sorted(({"t": float(x["t"]) * k, "role": x.get("role")} for x in (keys or [])), key=lambda x: x["t"])
    kt = [x["t"] for x in keys]
    fin = next((x["t"] for x in keys if x["role"] == "finisher"), None)
    end = max((max([c["t"] for c in cues], default=0.0) + tail) * k, length)
    total = int(end * SR) + SR * 3
    bus = {g: (np.zeros((total, 2)), np.zeros(total)) for g in ("main", "pre")}
    srcs = {"recorded": 0, "synth": 0, "synthNames": []}
    pmap = project_map([d for d in dirs if d != SAMPLES])
    mapped = {}
    missing_wavs = []
    placed = 0
    for c in cues:
        origin = [None]
        name = pick(c, user_map, dirs, missing_out=missing_wavs, pmap=pmap, origin_out=origin)
        if not name:
            continue
        orig = origin[0]  # _map.json으로 바꿔 끼운 원래 이름(바람 소리 판정은 원래 이름으로)
        if orig:
            mapped[orig] = name
        placed += 1
        kind = source(name, dirs)
        srcs[kind] += 1
        if kind == "synth" and name not in srcs["synthNames"]:
            srcs["synthNames"].append(name)
        dry, wet = make_sound(c, name, dirs)
        semis = cue_semis(c, step_semis)
        try:
            dry, wet = recipes.repitch(dry, semis), recipes.repitch(wet, semis)
        except recipes.SoundRecipeError as e:
            raise SystemExit(f"큐 {c.get('sound') or c.get('recipe') or c.get('kind')} @ {c['t']}s: {e}")
        g = 10 ** (float(c.get("gain", 0) or 0) / 20)
        lead = LEAD.get(name, 0.0)
        swing_name = any(x and (x in SWING_NAMES or x.startswith("s_slash")) for x in (name, orig))
        if auto_onset_lead and is_file_sound(name) and not c.get("noLead") and c.get("kind") not in SWING_KINDS and not swing_name:
            lead = max(lead, _wav_onset_lead(name))
        i = max(0, int((c["t"] * k - lead) * SR))
        n = min(len(dry), total - i)
        if n <= 0:
            continue
        t0 = i / SR
        swing = c.get("kind") in SWING_KINDS or swing_name
        if swing:
            duck = dip(n, i, [K for K in kt if K > t0], -4, 0.005, 0.03, 0.1)
        else:
            duck = dip(n, i, [K for K in kt if K > t0 + 0.05], -4, 0.005, 0.05, 0.15)
        # 마무리 타격 소리는 멈춤 반올림으로 키보다 몇 장 일찍 와도 마무리 앞 쉼(−60 dB)에 넣지 않는다(검토 C1)
        at_fin = fin is not None and (c.get("role") == "finisher" or abs(c["t"] * k - fin) <= 0.03)
        grp = "pre" if fin is not None and t0 < fin - 0.005 and not at_fin else "main"
        d2 = dry[:n] if dry.ndim == 2 else np.stack([dry[:n], dry[:n]], 1)
        bus[grp][0][i:i + n] += d2 * (g * duck)[:, None]
        bus[grp][1][i:i + n] += wet[:n] * g * duck
    if placed == 0 and missing_wavs:
        raise SystemExit(f"소리 파일이 없다: {missing_wavs[0]} (지금 폴더 {os.getcwd()} 기준)")
    irs = room()
    mixes = {}
    for grp, (d, w) in bus.items():
        wet = np.stack([fftconvolve(w, ir)[:total] for ir in irs], 1)
        mixes[grp] = d * 0.85 + wet * 0.5
    if fin is not None:
        prev_t = max((x["t"] for x in keys if x["t"] < fin - 0.03), default=None)
        eff_gap = max(0.04, min(gap, fin - prev_t - 0.22)) if prev_t is not None else gap
        min_ramp = (prev_t + 0.18) if prev_t is not None else None
        mixes["pre"] *= finisher_curve(total, fin, eff_gap, min_ramp_t=min_ramp)[:, None]
    st = (mixes["main"] + mixes["pre"])[: int(end * SR)]
    if tail_fade and length > 0 and len(st) > SR // 4:
        fade_len = min(int(min(0.45, length * 0.12) * SR), len(st) // 2)
        if fade_len > 16:
            fade = 0.5 * (1.0 + np.cos(np.pi * np.arange(fade_len) / fade_len))
            st[-fade_len:] *= fade[:, None]
    st = master(st)
    clipped = int((np.abs(st) >= 1.0).sum())
    import wave
    with wave.open(out, "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((np.clip(st, -1, 1) * 32767).astype("<i2").tobytes())
    q = np.clip(st, -1, 1)
    base = out[:-4] if out.lower().endswith(".wav") else out
    m = loudness.measure(q, SR, keys, clipped)
    if mapped:
        srcs["mapped"] = mapped
    m["sources"] = srcs
    if missing_wavs:
        m["missingWavs"] = missing_wavs
    with open(base + ".json", "w", encoding="utf-8") as f:
        json.dump(m, f, ensure_ascii=False, indent=1)
    try:
        loudness.draw(q, SR, keys, base + ".png")
    except Exception as e:  # 그림은 덤: 못 그려도 소리는 낸다
        print("그림 못 그림:", e)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets"))
    from auto_note import note_outputs
    note_outputs(out)
    print("wrote", out, f"{len(st) / SR:.2f}s", f"{m['lufs']} LUFS", f"TP {m['truePeak']}")


def fight_cues(J):
    stops = [(s["at"], s["dur"]) for s in J.get("hitstop", [])]
    cues = [{"t": wall_at(stops, e["at"]), "recipe": e["recipe"], "strength": min(e.get("size", 1.0), 1.6) * 0.7,
             "dur": 0.35 * e.get("size", 1.0)} for e in J["fx"]]
    cues += [{"t": wall_at(stops, d["at"]), "kind": "dissolve", "dur": d.get("dur", 0.8)} for d in J.get("dissolve", [])]
    return cues


def main():
    import argparse
    a = argparse.ArgumentParser()
    a.add_argument("--cues"); a.add_argument("--fight"); a.add_argument("--out", required=True)
    a.add_argument("--map"); a.add_argument("--scale", type=float, default=1.0)
    a.add_argument("--length", type=float, default=0.0)
    a.add_argument("--sounds", action="append", default=[], help="소리 조립표 폴더(여럿 가능, 앞이 먼저)")
    a.add_argument("--keys", help="키 JSON 파일 [{t, role}]")
    a.add_argument("--step-semis", type=float, default=1.0)
    a.add_argument("--gap", type=float, default=0.15, help="마무리 키 앞 쉼(초)")
    o = a.parse_args()
    user_map = json.load(open(o.map, encoding="utf-8")) if o.map else {}
    if o.cues:
        cues = json.load(open(o.cues, encoding="utf-8"))
    elif o.fight:
        cues = fight_cues(json.load(open(o.fight, encoding="utf-8")))
    else:
        raise SystemExit("--cues나 --fight가 필요하다")
    keys = json.load(open(o.keys, encoding="utf-8")) if o.keys else None
    render(cues, o.out, user_map, o.scale, length=o.length, sounds=o.sounds, keys=keys, step_semis=o.step_semis, gap=o.gap)


if __name__ == "__main__":
    main()
