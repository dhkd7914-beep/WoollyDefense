"""Offline sample editing shared by the score and Foley bakes (NumPy only)."""
from functools import lru_cache
from pathlib import Path
import wave

import numpy as np

RATE = 44100
TOOLS = Path(__file__).resolve().parent
DST = TOOLS.parent / "Assets/WoollyDefense/Resources/Audio"
ROOTS = {"harp": (45, 62, 69), "flute": (60, 69), "violin": (60, 69), "bassoon": (55,),
         "horn": (50, 57), "spic": (47, 57), "bass": (38, 45), "mallet": (72,), "drum": (42,)}


@lru_cache(maxsize=1)
def bank():
    with np.load(TOOLS / "AudioSources/woolly_samples.npz", allow_pickle=False) as kit:
        return {key: kit[key].astype(np.float32) / 32768 for key in kit.files}


def cut(key, seconds, speed=1., start=0., fade=.018, reverse=False):
    """Fixed-speed playback. Attack, body and natural surface detail stay together."""
    source = bank()[key]
    start = round(start * RATE)
    count = min(round(seconds * RATE), int((len(source) - start) / speed))
    if count < 2:
        raise ValueError(f"Empty slice of {key}")
    if speed == 1:
        x = source[start:start+count].copy()
    else:
        pos = start + np.arange(count) * speed
        x = np.interp(pos, np.arange(len(source)), source).astype(np.float32)
    if reverse:
        x = x[::-1].copy()
    head = min(28, count//2)
    tail = min(round(fade * RATE), count//2)
    if head:
        x[:head] *= np.linspace(0, 1, head)
    if tail:
        x[-tail:] *= np.linspace(1, 0, tail) ** 1.5
    return x


def tone(part, midi, seconds, fade=.13):
    root = min(ROOTS[part], key=lambda n: abs(n-midi))
    return cut(part + str(root), seconds, 2**((midi-root)/12), fade=fade)


def mix(*events):
    frames = [(round(when*RATE), x) for when, x in events]
    out = np.zeros(max(i+len(x) for i, x in frames), np.float32)
    for i, x in frames:
        out[i:i+len(x)] += x
    return out


def save(name, signal):
    if not np.isfinite(signal).all() or np.max(np.abs(signal)) >= 1:
        raise ValueError(f"Out-of-range audio in {name}")
    data = np.rint(signal * 32767).astype("<i2")
    target = DST / (name + ".wav")
    temporary = target.with_suffix(".wav~")
    with wave.open(str(temporary), "wb") as w:
        w.setnchannels(1 if data.ndim == 1 else data.shape[1])
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(data.tobytes())
    temporary.replace(target)
