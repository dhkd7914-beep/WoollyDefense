# -*- coding: utf-8 -*-
"""
Woolly Defense 임시 사운드 (합성) → Assets/WoollyDefense/Resources/Audio/*.wav
  - 효과음: UI · 전투 · 판정 · 결과 (짧은 칩튠풍)
  - 배경음: Bgm_Lobby · Bgm_Battle · Bgm_Boss (반복 재생용 루프)
진짜 사운드가 나오면 같은 이름의 파일로 바꿔 넣기만 하면 된다 (코드는 이름으로 찾는다).
사용법: python Tools/make_audio.py
"""
import os, wave
import numpy as np

PROJ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DST = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Resources', 'Audio')
SR = 22050
rng = np.random.default_rng(7)


def t_(dur):
    return np.arange(int(SR * dur)) / SR


def osc(freq, dur, kind='sine', duty=0.5):
    """freq: 숫자 또는 (시작, 끝) 슬라이드"""
    t = t_(dur)
    if isinstance(freq, tuple):
        f = np.geomspace(max(freq[0], 1), max(freq[1], 1), len(t))
    else:
        f = np.full(len(t), float(freq))
    ph = np.cumsum(f) / SR
    if kind == 'reed':
        angle = 2 * np.pi * ph
        return 0.74 * np.sin(angle) + 0.19 * np.sin(2 * angle) + 0.07 * np.sin(3 * angle)
    if kind == 'sine':
        return np.sin(2 * np.pi * ph)
    if kind == 'square':
        return np.where((ph % 1.0) < duty, 1.0, -1.0) * 0.6
    if kind == 'tri':
        return (2 * np.abs(2 * (ph % 1.0) - 1) - 1)
    if kind == 'saw':
        return (2 * (ph % 1.0) - 1) * 0.6
    raise ValueError(kind)


def noise(dur, color=0.0):
    n = rng.uniform(-1, 1, int(SR * dur))
    if color > 0:  # 간단한 저역 통과 (값이 클수록 둔함)
        a = color
        y = np.zeros_like(n)
        for i in range(1, len(n)):
            y[i] = a * y[i - 1] + (1 - a) * n[i]
        n = y / (np.max(np.abs(y)) + 1e-9)
    return n


def env(x, a=0.005, d=0.1, s=0.0, r=0.05, hold=0.0):
    n = len(x)
    e = np.zeros(n)
    ia, idd, ih = int(a * SR), int(d * SR), int(hold * SR)
    i = 0
    seg = min(ia, n); e[:seg] = np.linspace(0, 1, seg, endpoint=False) if seg else e[:seg]; i = seg
    seg = min(ih, n - i); e[i:i + seg] = 1.0; i += seg
    seg = min(idd, n - i); e[i:i + seg] = np.linspace(1, s, seg); i += seg
    e[i:] = s
    ir = min(int(r * SR), n)
    if ir:
        e[n - ir:] *= np.linspace(1, 0, ir)
    return x * e


def mix(*parts):
    n = max(int(off * SR) + len(p) for p, off in parts)
    out = np.zeros(n)
    for p, off in parts:
        o = int(off * SR)
        out[o:o + len(p)] += p[:max(0, n - o)]
    return out


def pad(x, dur):
    n = int(SR * dur)
    return np.concatenate([x, np.zeros(max(0, n - len(x)))])


def note(name):
    names = {'C': -9, 'C#': -8, 'D': -7, 'D#': -6, 'E': -5, 'F': -4, 'F#': -3, 'G': -2, 'G#': -1, 'A': 0, 'A#': 1, 'B': 2}
    n, o = name[:-1], int(name[-1])
    return 440.0 * 2 ** ((names[n] + (o - 4) * 12) / 12)


def save(name, x, gain=0.8):
    x = np.asarray(x, dtype=np.float64)
    # A warm, bandwidth-limited chip mix; small UI transients leave room for the hero cue.
    x = np.convolve(x, np.array([1, 2, 3, 2, 1]) / 9.0, mode='same')
    fade = min(len(x) // 2, int(SR * 0.004))
    if fade:
        x[:fade] *= np.linspace(0, 1, fade)
        x[-fade:] *= np.linspace(1, 0, fade)
    peak = np.max(np.abs(x)) + 1e-9
    x = x / peak * gain
    os.makedirs(DST, exist_ok=True)
    with wave.open(os.path.join(DST, name + '.wav'), 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype('<i2').tobytes())


def arp(notes, step, kind='square', decay=0.18, duty=0.25):
    return mix(*[(env(osc(note(n), step + decay, kind, duty), a=0.002, d=decay, s=0.0, r=0.02), i * step) for i, n in enumerate(notes)])


# ---------------------------------------------------------------- 효과음

def sfx():
    save('Click', env(osc((510, 355), 0.035, 'tri'), a=0.002, d=0.031), 0.28)
    save('Open', arp(['D5', 'A5'], 0.038, 'tri', 0.065), 0.34)
    save('Close', arp(['A4', 'D4'], 0.03, 'tri', 0.05), 0.30)
    save('HeroAbility', mix((arp(['D5', 'A5', 'D6'], 0.065, 'reed', 0.19), 0),
                            (env(osc(note('D4'), 0.24, 'tri'), d=0.19) * 0.55, 0.12)), 0.76)
    save('Coin', mix((env(osc(note('B5'), 0.08, 'square', 0.25), d=0.07), 0), (env(osc(note('E6'), 0.3, 'square', 0.25), d=0.28), 0.06)), 0.55)
    save('Merge', mix((arp(['C5', 'E5', 'G5', 'C6', 'E6'], 0.05, 'square'), 0), (env(osc(note('C7'), 0.4, 'sine'), d=0.38) * 0.5, 0.25)), 0.6)
    save('Summon', mix((env(noise(0.25, 0.6), a=0.05, d=0.2) * 0.4, 0), (arp(['G5', 'C6', 'G6'], 0.06, 'tri'), 0.08)), 0.6)
    save('Hit', mix((env(noise(0.07, 0.3), d=0.06), 0), (env(osc((220, 90), 0.08, 'sine'), d=0.07), 0)), 0.32)
    save('Crit', mix((env(noise(0.09, 0.2), d=0.08), 0), (env(osc((300, 100), 0.1, 'sine'), d=0.09), 0), (env(osc(note('A6'), 0.18, 'square', 0.2), d=0.16) * 0.5, 0.02)), 0.6)
    save('Slash', env(noise(0.16, 0.1) * np.linspace(1, 0.2, int(SR * 0.16)), a=0.01, d=0.15), 0.5)
    save('Boom', mix((env(noise(0.45, 0.85), a=0.003, d=0.42), 0), (env(osc((120, 40), 0.4, 'sine'), d=0.38), 0)), 0.7)
    save('Zap', env(osc((1600, 400), 0.14, 'square', 0.3) * noise(0.14), d=0.13), 0.45)
    save('Ice', mix((env(osc(note('E7'), 0.25, 'sine'), d=0.24), 0), (env(osc(note('B6'), 0.25, 'sine'), d=0.24), 0.04), (env(noise(0.1, 0.0), d=0.09) * 0.2, 0)), 0.45)
    save('Heal', arp(['C6', 'E6', 'G6'], 0.05, 'sine', 0.2), 0.45)
    save('FenceHit', mix((env(osc((180, 120), 0.09, 'tri'), d=0.08), 0), (env(noise(0.05, 0.5), d=0.04) * 0.6, 0)), 0.5)
    save('FenceBreak', mix((env(noise(0.6, 0.7), a=0.002, d=0.55), 0), (env(osc((160, 50), 0.5, 'tri'), d=0.48), 0)), 0.75)
    save('WolfDie', env(osc((900, 380), 0.16, 'square', 0.3), a=0.003, d=0.15), 0.4)
    growl = osc((70, 55), 1.1, 'saw') * (0.6 + 0.4 * np.sin(2 * np.pi * 9 * t_(1.1)))
    save('BossRoar', mix((env(growl, a=0.08, d=1.0), 0), (env(noise(1.0, 0.9), a=0.1, d=0.9) * 0.5, 0)), 0.8)
    save('Hurt', mix((env(osc((160, 70), 0.14, 'sine'), d=0.13), 0), (env(noise(0.08, 0.6), d=0.07) * 0.5, 0)), 0.6)
    save('Tick', env(osc(note('A5'), 0.03, 'square', 0.5), d=0.028), 0.35)
    save('Great', mix((arp(['C5', 'E5', 'G5'], 0.07, 'square'), 0), (env(osc(note('C6'), 0.5, 'square', 0.25), d=0.48), 0.21)), 0.6)
    save('Normal', env(osc(note('E5'), 0.3, 'tri'), d=0.28), 0.5)
    save('Fail', mix((env(osc((400, 250), 0.25, 'square', 0.5), d=0.24), 0), (env(osc((300, 150), 0.4, 'square', 0.5), d=0.38), 0.22)), 0.5)
    save('Bell', mix((env(osc(note('G5'), 0.7, 'sine'), d=0.68), 0), (env(osc(note('G6'), 0.7, 'sine'), d=0.5) * 0.4, 0)), 0.5)
    save('Victory', mix((arp(['C5', 'E5', 'G5', 'C6'], 0.12, 'square', 0.12), 0), (env(osc(note('E6'), 0.9, 'square', 0.25), d=0.85), 0.48), (env(osc(note('C4'), 1.3, 'tri'), d=1.2) * 0.6, 0)), 0.65)
    save('Defeat', mix((arp(['G4', 'E4', 'C4'], 0.22, 'tri', 0.25), 0), (env(osc(note('A3'), 1.0, 'tri'), d=0.95), 0.66)), 0.6)
    save('Reveal', mix((env(noise(0.5, 0.3) * np.linspace(0.2, 1, int(SR * 0.5)), d=0.5) * 0.4, 0), (env(osc(note('E6'), 0.3, 'sine'), d=0.28), 0.48)), 0.55)
    save('Legendary', mix((arp(['C5', 'G5', 'C6', 'E6', 'G6', 'C7'], 0.06, 'square'), 0), (env(osc(note('C7'), 1.0, 'sine'), d=0.95) * 0.6, 0.3), (env(noise(0.8, 0.0), a=0.2, d=0.6) * 0.08, 0.2)), 0.65)
    save('LevelUp', arp(['C5', 'D5', 'E5', 'G5', 'C6'], 0.06, 'square', 0.15), 0.55)
    save('Buy', mix((env(osc(note('G5'), 0.08, 'square', 0.25), d=0.07), 0), (env(osc(note('D6'), 0.2, 'square', 0.25), d=0.18), 0.07)), 0.5)


# ---------------------------------------------------------------- 배경음 (루프)

def drum_loop(bars, bpm, pattern):
    beat = 60.0 / bpm
    step = beat / 4
    total = bars * 16 * step
    out = np.zeros(int(SR * total))
    kick = env(osc((140, 45), 0.18, 'sine'), d=0.17)
    snare = env(noise(0.14, 0.2), d=0.13) * 0.5
    hat = env(noise(0.03, 0.0), d=0.028) * 0.18
    for b in range(bars):
        for i, ch in enumerate(pattern):
            o = int(SR * (b * 16 + i) * step)
            s = {'k': kick, 's': snare, 'h': hat}.get(ch)
            if s is None:
                continue
            out[o:o + len(s)] += s[:len(out) - o]
    return out


def melody(seq, bpm, kind, duty=0.25, octave_gain=1.0, legato=0.85):
    """seq: [(음 or None, 16분음표 길이)]"""
    step = 60.0 / bpm / 4
    parts, t = [], 0.0
    for n, l in seq:
        dur = l * step
        if n:
            parts.append((env(osc(note(n), dur * legato, kind, duty), a=0.004, d=dur * 0.5, s=0.5, r=0.02) * octave_gain, t))
        t += dur
    total = t
    return pad(mix(*parts), total) if parts else np.zeros(int(SR * total))


def bgm_lobby():
    bpm = 96
    chords = [['C3', 'G3'], ['A2', 'E3'], ['F2', 'C3'], ['G2', 'D3']]
    bass = []
    for c in chords * 2:
        bass += [(c[0], 4), (c[1], 4), (c[0], 4), (c[1], 4)]
    lead = [('E5', 2), ('G5', 2), ('C6', 4), ('B5', 2), ('G5', 2), ('E5', 4),
            ('A4', 2), ('C5', 2), ('E5', 4), ('D5', 4), ('C5', 4),
            ('F5', 2), ('A5', 2), ('C6', 4), ('A5', 2), ('F5', 2), ('A5', 4),
            ('G5', 4), ('B5', 4), ('D6', 4), ('B5', 4)]
    lead = lead * 2
    b = melody(bass, bpm, 'tri', legato=0.9) * 0.55
    l = melody(lead, bpm, 'reed', legato=0.75) * 0.29
    d = drum_loop(8, bpm, 'k.h.s.h.k.h.s.hh')
    n = min(len(b), len(l), len(d))
    save('Bgm_Lobby', b[:n] + l[:n] + d[:n] * 0.40, 0.47)


def bgm_battle():
    bpm = 124
    prog = [['A2', 'E3'], ['F2', 'C3'], ['C3', 'G3'], ['G2', 'D3']]
    bass = []
    for c in prog * 2:
        bass += [(c[0], 2), (c[0], 2), (c[1], 2), (c[0], 2)] * 2
    riff = [('A4', 2), ('C5', 2), ('E5', 2), ('A5', 2), ('G5', 2), ('E5', 2), ('C5', 2), ('E5', 2)]
    lead = []
    for i, c in enumerate(prog * 2):
        shift = {'A2': 0, 'F2': -4, 'C3': 3, 'G2': -2}[c[0]]
        names = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B']
        for nm, l in riff:
            idx = names.index(nm[:-1]) + int(nm[-1]) * 12 + shift
            lead.append((names[idx % 12] + str(idx // 12), l))
    b = melody(bass, bpm, 'tri', legato=0.7) * 0.4
    l = melody(lead, bpm, 'tri', legato=0.67) * 0.24
    d = drum_loop(8, bpm, 'k.hsk.hsk.hsk.hs')
    n = min(len(b), len(l), len(d))
    save('Bgm_Battle', b[:n] + l[:n] + d[:n] * 0.58, 0.50)


def bgm_boss():
    bpm = 136
    bass = []
    for root in ['D2', 'D2', 'A#1', 'C2'] * 2:
        bass += [(root, 1), (None, 1)] * 8
    lead = [('D5', 4), ('F5', 2), ('A5', 2), ('G#5', 4), ('F5', 4),
            ('A#4', 4), ('D5', 2), ('F5', 2), ('E5', 8),
            ('D5', 2), ('D5', 2), ('F5', 2), ('A5', 2), ('C6', 4), ('A5', 4),
            ('A#5', 4), ('A5', 4), ('F5', 4), ('E5', 4)] * 2
    b = melody(bass, bpm, 'saw', legato=0.9) * 0.5
    l = melody(lead, bpm, 'reed', legato=0.82) * 0.28
    d = drum_loop(8, bpm, 'kkhskkhskkhskhss')
    n = min(len(b), len(l), len(d))
    save('Bgm_Boss', b[:n] + l[:n] + d[:n] * 0.68, 0.52)


def sfx_tempo():
    """초반 전투 연출 (2026-11-28) — 기존 효과음 난수를 건드리지 않도록 따로 만든다."""
    r2 = np.random.default_rng(28)
    def nz(dur, color=0.0):
        n = r2.uniform(-1, 1, int(SR * dur))
        if color > 0:
            y = np.zeros_like(n)
            for i in range(1, len(n)):
                y[i] = color * y[i - 1] + (1 - color) * n[i]
            n = y / (np.max(np.abs(y)) + 1e-9)
        return n
    # 울타리가 기울 때 — 낮게 끌리는 나무 삐걱임 (음높이가 흔들리는 톱니파 + 마찰 잡음)
    dur = 0.5
    t = t_(dur)
    wob = 150 + 35 * np.sin(2 * np.pi * 7 * t) + np.linspace(0, -40, len(t))
    creak = np.sin(2 * np.pi * np.cumsum(wob) / SR)
    creak = np.sign(creak) * np.abs(creak) ** 0.4 * (0.5 + 0.5 * np.abs(np.sin(2 * np.pi * 23 * t)))
    save('Creak', mix((env(creak, a=0.03, d=0.45), 0), (env(nz(dur, 0.85), a=0.05, d=0.4) * 0.35, 0)), 0.55)
    # 울타리가 다시 설 때 — 나무가 맞물리는 '딱 · 딱' + 짧게 오르는 음
    knock = lambda f: mix((env(osc((f, f * 0.7), 0.06, 'tri'), a=0.001, d=0.055), 0), (env(nz(0.03, 0.4), d=0.025) * 0.5, 0))
    save('WoodLock', mix((knock(420), 0), (knock(520), 0.09), (env(osc((note('E5'), note('A5')), 0.16, 'tri'), d=0.15) * 0.5, 0.14)), 0.6)
    # 웨이브를 끝내는 마지막 처치 — 묵직한 타격 + 밝게 올라가는 종소리
    save('FinalKill', mix((env(nz(0.12, 0.3), d=0.11), 0), (env(osc((260, 70), 0.16, 'sine'), d=0.15), 0),
                          (arp(['G5', 'C6', 'E6'], 0.05, 'square', 0.16), 0.05), (env(osc(note('G6'), 0.5, 'sine'), d=0.48) * 0.45, 0.17)), 0.7)
    # 승급한 양 · 새 기술의 첫 발동 — 맑은 '팅'
    save('Spotlight', mix((env(osc(note('B6'), 0.22, 'sine'), a=0.002, d=0.2), 0), (env(osc(note('E7'), 0.3, 'sine'), d=0.28) * 0.6, 0.05)), 0.45)


if __name__ == '__main__':
    import sys
    if '--tempo' in sys.argv:   # 새 연출 효과음만 (기존 파일은 그대로)
        sfx_tempo()
        raise SystemExit
    sfx()
    bgm_lobby()
    bgm_battle()
    bgm_boss()
    sfx_tempo()
    files = sorted(os.listdir(DST))
    print('audio ok', len([f for f in files if f.endswith('.wav')]), 'files')
