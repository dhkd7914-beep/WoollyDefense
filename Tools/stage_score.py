"""Render the meadow songbook. NumPy + soundfile (Vorbis) are offline tools only."""
from functools import lru_cache
from pathlib import Path
import argparse
import json
import wave

import numpy as np

ROOT = Path(__file__).resolve().parents[1] / "Assets/WoollyDefense/Resources"
RATE = 32000
SCALE = (0, 2, 4, 5, 7, 9, 11)
# Each map has its own call, timbre and pulse. Degrees are relative to the tonic.
THEMES = {
    "Meadow":       (124, 60, "wood",   (2, 4, 5, 4, 2, 1, 0, 2)),
    "FrostHill":    (118, 62, "bell",   (4, 7, 8, 7, 5, 4, 2, 4)),
    "ShadowForest": (126, 57, "pipe",   (0, 2, 4, 1, 3, 2, 1, -1)),
    "Harvest":      (132, 60, "string", (4, 2, 0, 2, 4, 5, 7, 5)),
    "TideCove":     (116, 62, "island", (2, 1, 0, 4, 5, 7, 4, 2)),
    "CopperCanyon": (130, 55, "reed",   (4, 5, 4, 2, 0, 2, 1, 4)),
    "Amethyst":     (122, 60, "bell",   (7, 5, 4, 2, 1, 4, 5, 7)),
    "VineRuins":    (128, 58, "wood",   (0, 4, 2, 5, 4, 2, 1, 2)),
    "EmberForge":   (136, 57, "reed",   (0, 2, 4, 5, 7, 6, 5, 4)),
    "IronKeep":     (134, 62, "pipe",   (4, 4, 2, 0, 1, 2, 4, 7)),
    "Lobby":        (114, 60, "string", (2, 4, 5, 7, 4, 2, 1, 0)),
    "Boss":         (146, 57, "reed",   (0, 0, 4, 5, 4, 7, 6, 4)),
    "Crisis":       (154, 59, "wood",   (4, 5, 6, 7, 8, 5, 7, 4)),
}
# The ten visits to a region have distinct answers, opening rhythms and chord changes.
ANSWERS = [
    (7, 5, 4, 2, 1, 2, 4, 0), (2, 4, 7, 8, 7, 4, 5, 4),
    (4, 2, 1, 0, 2, 5, 4, 2), (5, 4, 2, 4, 7, 5, 8, 7),
    (1, 2, 4, 1, 2, 4, 5, 2), (7, 8, 9, 7, 5, 2, 4, 5),
    (0, 2, 5, 4, 2, 0, 1, 4), (4, 7, 9, 8, 7, 5, 2, 4),
    (2, 0, 2, 4, 5, 8, 7, 5), (5, 7, 4, 2, 4, 5, 7, 9)
]
PROGRESSIONS = ("0340", "0544", "0324", "0534", "0254", "0354", "0524", "0124", "0314", "0234")
# Eighth notes. Leave little gaps at the ends of calls for the answering instrument.
RHYTHMS = ((0, 1, 2, 4, 5, 6), (0, 2, 3, 5, 6), (0, 1, 3, 4, 6, 7),
           (0, 2, 4, 5, 7), (0, 1, 2, 3, 5, 7), (0, 2, 3, 4, 6),
           (0, 1, 3, 5, 6), (0, 1, 2, 4, 6, 7), (0, 2, 3, 5, 7), (0, 1, 3, 4, 5, 7))
VOICES = {
    # Fundamental, upper partials, decay per second, attack in seconds.
    "wood":   ((1, .16, .04, .17, .02), 6.5, .003),
    "bell":   ((1, .11, .035, .025, .04), 4, .005),
    "pipe":   ((1, .14, .09, .02), 1.5, .021),
    "string": ((1, .47, .24, .09, .05, .03), 7, .003),
    "island": ((1, .36, .08, .14), 4.8, .006),
    "reed":   ((1, .16, .32, .085, .06), 2.3, .015),
    "bass":   ((1, .42, .15, .04), 4, .006),
}


def midi(root, degree):
    octave, step = divmod(degree, 7)
    return root + 12 * octave + SCALE[step]


@lru_cache(maxsize=400)
def sample(kind, note, ticks):
    t = np.arange(round(RATE * ticks / 100), dtype=np.float32) / RATE
    tau = 2 * np.pi
    if kind in VOICES:
        weights, decay, attack = VOICES[kind]
        hz = 440 * 2 ** ((note - 69) / 12)
        # Pick transient, slight reed vibrato, and faster damping on upper harmonics.
        phase = hz * t + .028 * (1 - np.exp(-80*t))
        if kind in ("reed", "pipe"):
            phase += .045 * np.sin(tau*5.4*t) * np.minimum(1, t * 4)
        x = sum(w * np.sin(tau * (n+1) * phase) * np.exp(-(decay + n*3)*t)
                for n, w in enumerate(weights))
        if kind in ("wood", "island", "bell"):
            ratio = {"wood": 3.94, "island": 2.02, "bell": 2.73}[kind]
            x += .22 * np.sin(tau * ratio * phase) * np.exp(-13*t)
    elif kind == "kick":
        attack = .002
        x = np.sin(tau * (56*t + 1.98 * (1 - np.exp(-45*t)))) * np.exp(-13*t)
    else:
        attack = .001
        noise = np.random.default_rng(123 + note).normal(size=t.size).astype(np.float32)
        if kind == "snap":
            body = np.convolve(noise, [.22, .34, .26, .12, .06], 'same')
            x = (.43*body + .24*np.sin(tau*204*t)) * np.exp(-26*t)
            x += .13 * np.roll(body, 370) * np.exp(-23*t)
        else:
            x = .24 * np.diff(noise, prepend=0.) * np.exp(-48*t)
    return (x * np.minimum(1,t/attack) * np.minimum(1,(t[-1]-t)/.045)**1.6).astype(np.float32)


def arrangement(theme, visit):
    tempo, root, lead, call = THEMES[theme]
    bpm = tempo + (0, 4, -3, 6, -5, 2, 8, -2, 5, 1)[visit]
    root += (0, 2, -2, 3, 0, -1, 2, 0, -2, 1)[visit]
    reply = ANSWERS[visit]
    harmony = list(map(int, PROGRESSIONS[visit])) + [0, 3, 1, 4, 5, 2, 3, 4, 0, 3, 4, 0]
    if theme == "Lobby":
        harmony[8:8] = [3, 4, 2, 5, 3, 4, 1, 4]
    voice = ("pipe", "wood", "island", "string", "bell")[visit % 5]
    if voice == lead:
        voice = "string" if lead != "string" else "wood"
    # A, A', bridge, home. Chord tones on strong beats, with passing notes between.
    melody = []
    for bar, chord in enumerate(harmony):
        phrase, pos = divmod(bar, 4)
        hook = call if pos in (0, 2) else reply
        if phrase == 2 or (phrase == 1 and pos == 2):
            hook = reply if pos % 2 == 0 else call
        rhythm = RHYTHMS[(visit + pos*3 + 2*(phrase == 2)) % len(RHYTHMS)]
        if pos == 3:
            rhythm = (0, 2, 3, 4, 6) if bar < len(harmony)-1 else (0, 1, 2, 4)
        for i, step in enumerate(rhythm):
            d = hook[(i + (2 if pos==2 else 0) + (1 if phrase==1 else 0)) % 8]
            if step in (0, 4):
                d = min((chord + j for j in (-7,-5,-3,0,2,4,7)), key=lambda v: abs(v-d))
            if bar == len(harmony)-1:
                d = (2, 1, 0, 7)[i]
            gap = (rhythm[i+1] if i+1 < len(rhythm) else 8) - step
            melody.append((bar*8+step, voice if phrase == 2 or pos==3 else lead,
                           midi(root+12, d), gap))
    return bpm, root, harmony, melody


def render(theme, visit):
    bpm, root, harmony, notes = arrangement(theme, visit)
    beat = 60/bpm
    frames = round(len(harmony)*4*beat*RATE)
    bus = np.zeros((frames+2*RATE,2), dtype=np.float32)
    swing = (0.055, .024, .096, .048, .015)[visit % 5]
    def play(at, kind, pitch, length, volume, pan=0.):
        i = round(at*beat*RATE)
        pcm = sample(kind, pitch, max(6, round(length * 100)))
        bus[i:i+len(pcm),0] += pcm * volume * (1-pan)
        bus[i:i+len(pcm),1] += pcm * volume * (1+pan)
    for step, timbre, note, gap in notes:
        at = step/2 + (swing if step%2 else 0)
        length = beat * gap * .42 + (.16 if timbre not in ("reed","pipe") else .04)
        v = .138 if timbre in ("pipe", "reed") else .182
        play(at, timbre, note, length, v * (1 if step%4==0 else .83), -.075)
        if step%16 in (0, 8) and note < 81:
            play(at+.018, "bell", note+12, .50, .032, .38)
    for bar, degree in enumerate(harmony):
        start = bar*4
        urgent = theme in ("Boss", "Crisis")
        bass = midi(root-12,degree)
        if bass > 53: bass -= 12
        for offset, pitch in ((0,bass),(2,bass+7 if bass<51 else bass-5)):
            play(start+offset, "bass", pitch, beat*.93, .174)
            play(start+offset, "kick", 0, .28, .172)
        if bar%4==3 or urgent:
            play(start+3.5+swing,"bass",midi(root-12,harmony[(bar+1)%len(harmony)]-1),.185,.105)
        for off in (1,3):
            play(start+off, "snap", bar%3, .18, .19, .1)
        for off in range(8):
            at=start+off/2+(swing if off%2 else 0)
            play(at, "shaker", off%3, .11, .072 if off%2 else .032, -.32)
            if urgent and off in (3,7):
                play(at, "snap", 1, .14, .085)
        # Ukulele upstrokes and a softly panned broken chord.
        for off in ((.5,1.5,2.5,3.5) if bar%4!=3 else (.5,1.5,3)):
            for j in range(3):
                p = midi(root,degree+2*j)
                if p>72: p-=12
                play(start+off+swing+j*.017,"string",p,.21,.041 if j!=1 else .035,.29)
        for j in range(4):
            pitch=midi(root,degree+(0,4,2,4)[j])
            play(start+j+.025,"wood",pitch,beat*.8,.046,-.38)
    # Wrap release tails and early reflections so the repeat has no muted seam.
    bus[:2*RATE] += bus[frames:]
    dry = bus[:frames]
    mix = dry.copy()
    for t, gain in ((.052,.092),(.097,.062),(.153,.042),(beat*.75,.078),(beat*1.5,.029)):
        mix += gain * np.roll(dry[:,::-1],round(t*RATE),axis=0)
    mix -= mix.mean(axis=0)
    mix = np.tanh(mix * (.124 / np.sqrt(np.mean(mix*mix))))
    assert np.isfinite(mix).all() and np.max(abs(mix)) < .99
    return mix


def tracks():
    rows=json.loads((ROOT/"Data/Stage.json").read_text(encoding="utf-8-sig"))["rows"]
    for stage in rows:
        n=stage["StageIndex"]
        yield ("Bgm_Battle.wav" if n==1 else f"Bgm_S{n:03}.ogg",
               stage["BattleMapKey"].removeprefix("Map_"), ((n-1)//10)%10)
    for theme, visit in (("Lobby",0), ("Boss",3), ("Crisis",8)):
        yield "Bgm_"+theme+".wav",theme,visit


def bake(out=ROOT/"Audio"):
    # Vorbis encoding needs more than the default Windows Python thread stack.
    from concurrent.futures import ThreadPoolExecutor
    import threading
    old = threading.stack_size(16*1024*1024)
    try:
        with ThreadPoolExecutor(1) as worker:
            worker.submit(_render_all, out).result()
    finally:
        threading.stack_size(old)


def _render_all(out):
    import soundfile as sf
    out.mkdir(parents=True,exist_ok=True)
    signatures=set()
    for name,theme,visit in tracks():
        bpm,_,_,notes=arrangement(theme,visit)
        signature=tuple((step,note) for step,_,note,_ in notes)
        if signature in signatures:
            raise ValueError("Repeated melody: "+name)
        signatures.add(signature)
        pcm=render(theme,visit)
        path=out/name
        if path.suffix==".ogg":
            sf.write(path,pcm,RATE,subtype="VORBIS",compression_level=.48)
        else:
            with wave.open(str(path),"wb") as f:
                f.setparams((2,2,RATE,0,"NONE",""))
                f.writeframes(np.rint(pcm*32767).astype("<i2").tobytes())
        decoded, rate = sf.read(path, dtype="float32")
        assert decoded.shape == pcm.shape and rate == RATE and np.isfinite(decoded).all()
        peak = np.max(abs(decoded))
        rms = np.sqrt(np.mean(decoded*decoded))
        assert peak < .995 and .09 < rms < .16 and np.max(abs(decoded[0]-decoded[-1])) < .12
        print(name,theme,bpm,round(len(pcm)/RATE,2),round(float(peak),3),round(float(rms),4),flush=True)


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out",type=Path,default=ROOT/"Audio")
    bake(parser.parse_args().out)
