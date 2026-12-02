"""Four original loop arrangements performed with recorded chamber instruments."""
from dataclasses import dataclass

import numpy as np

from woolly_instruments import RATE, cut, save, tone


@dataclass(frozen=True)
class Score:
    bpm: int
    phrases: int
    # Four-note voicings in concert MIDI pitch, with the bass first.
    harmony: tuple
    # A subject and answer. Each entry is one bar of (beat, pitch, held beats).
    subject: tuple
    answer: tuple


SCORES = {
    "Lobby": Score(82, 3,
        ((38,57,62,66), (47,54,62,66), (43,55,59,66), (45,57,62,64),
         (42,54,57,62), (43,55,59,62), (45,52,59,64), (38,57,62,66)),
        (((.58,66,2.5),), ((0,69,2.0),(2.65,66,1.12)), ((.30,67,2.9),), (),
         ((.52,62,2.8),), ((.55,66,2.6),), ((.22,64,3.0),), ((.28,62,2.7),)),
        (((.20,69,2.70),), ((.15,71,2.75),), ((.55,69,1.25),(2.2,67,1.5)), (),
         ((.12,66,3.1),), ((.70,67,2.25),), ((.25,64,2.9),), ())),
    "Battle": Score(106, 4,
        ((40,52,59,67), (43,55,62,67), (45,57,64,67), (38,54,57,64),
         (40,55,59,64), (48,55,60,67), (38,54,57,62), (47,54,59,66)),
        (((.1,59,1.8),(2.62,62,.92)), ((.2,67,2.7),), (), ((.48,66,2.65),),
         ((.1,64,2.2),), ((1.0,67,2.4),), ((.28,66,1.45),(2.50,62,1.05)), ()),
        (((.18,64,2.65),), ((.60,67,2.55),), ((.16,69,2.8),), ((.73,66,2.40),),
         (), ((.30,64,1.85),(2.76,67,.87)), ((.22,66,2.55),), ((.25,59,2.4),))),
    "Boss": Score(116, 3,
        ((36,48,55,63), (36,51,55,62), (44,51,56,63), (43,50,55,62),
         (41,53,56,60), (39,51,55,62), (43,50,55,59), (36,51,55,60)),
        (((.05,48,2.8),), ((.6,55,2.35),), (), ((.18,55,1.4),(2.32,58,1.3)),
         ((.25,60,2.8),), (), ((.24,59,3.05),), ((.14,55,2.1),)),
        (((.15,60,2.65),), ((1.05,63,2.35),), ((.25,63,2.4),), (),
         ((.09,65,2.55),), ((.62,63,2.48),), ((.22,62,1.55),(2.48,59,1.2)), ())),
    "Crisis": Score(88, 2,
        ((45,52,57,60), (45,52,57,59), (41,53,57,60), (40,52,55,59),
         (45,52,57,64), (41,53,57,62), (38,53,57,62), (40,52,56,59)),
        ((), ((.25,59,2.9),), (), ((1.1,55,2.15),), (), ((.55,57,2.6),), (), ((.28,56,2.5),)),
        (((.2,60,2.7),), (), ((.5,62,2.55),), (), ((.18,64,2.7),), (),
         ((.52,62,2.55),), ((.2,59,2.7),)))
}

PAN = {"harp": -.29, "bass": -.05, "flute": .12, "horn": .14, "spic": -.18,
       "violin": .22, "bassoon": -.11, "drum": -.04, "skin": .20}


class Ensemble:
    def __init__(self, score, seed):
        self.beat = 60/score.bpm
        self.frames = round(RATE * 32 * score.phrases * self.beat)
        self.audio = np.zeros((self.frames, 2), dtype=np.float32)
        self.rng = np.random.default_rng(seed)

    def play(self, part, note, when, beats, gain):
        duration = beats*self.beat
        if part == "skin":
            x = cut("impactSoft_heavy_000", duration, .83, fade=.035)
        else:
            tail = .09 if part in ("spic", "drum") else .17
            x = tone(part, note, duration, min(tail, duration*.27))
        # Timing deviations are milliseconds; all releases wrap over the exact bar boundary.
        offset = round((when*self.beat + self.rng.uniform(-.006,.006))*RATE) % self.frames
        left = min(len(x), self.frames-offset)
        pan = PAN[part]
        v = gain*self.rng.uniform(.945,1.045)
        for ch, width in enumerate((1-pan,1+pan)):
            scale = v*np.sqrt(width*.5)
            self.audio[offset:offset+left,ch] += x[:left]*scale
            if left < len(x):
                self.audio[:len(x)-left,ch] += x[left:]*scale

    def finish(self, scene):
        wet = self.audio.copy()
        for delay, gain in ((.031,.072),(.063,.052),(.106,.031),(.157,.019)):
            for ch in (0,1):
                wet[:,ch] += gain*np.roll(self.audio[:,1-ch],round((delay+.008*ch)*RATE))
        rms = np.sqrt(np.mean(wet**2))
        # Preserve the harp's brief attack without pushing the whole camp below the battle bed.
        ceiling = .82 if scene == "Lobby" else .65
        gain = min(.110 / max(.001, rms), ceiling / np.max(abs(wet)))
        save("Bgm_"+scene, wet*gain)


def camp(e, chord, bar, phrase):
    at=bar*4
    root, low, mid, high=chord
    e.play("bass",root,at,2.4,.50)
    # A chord breathes for a full bar. The last phrase strips back to harp and low wind.
    for pitch, weight in ((low,.43),(mid,.45),(high,.34)):
        e.play("harp",pitch,at+.055,3.55,weight)
    if bar%2==0:
        e.play("bassoon",low,at+.15,2.95,.11)
    if phrase==1 and bar%2:
        e.play("violin",mid,at+.16,3.22,.095)
    if bar%4==3:
        e.play("harp",mid,at+2.63,1.60,.27)


def patrol(e, chord, bar, phrase):
    at=bar*4
    root,low,mid,high=chord
    e.play("bass",root,at,1.85,.55)
    e.play("spic",low,at+.04,.83,.50)
    if phrase!=2:
        e.play("spic",mid,at+(2.50 if bar%2==0 else 2.03),.86,.43)
        e.play("skin",0,at+1.53,.35,.16)
    e.play("drum",root,at+(2 if bar%2 else 0),1.05,.36)
    if phrase in (1,3):
        e.play("violin",high,at+.16,2.95,.135)
    if bar%4==3 and phrase!=2:
        e.play("drum",root+7,at+3.12,.64,.23)


def siege(e, chord, bar, phrase):
    at=bar*4
    root, low, mid, high=chord
    e.play("drum",root+5,at,1.60,.55)
    e.play("bass",root,at+.04,2.35,.54)
    e.play("spic",mid,at+.58,.72,.53)
    if phrase!=1 or bar%2==0:
        e.play("spic",low,at+2.06,.83,.50)
        e.play("drum",root+9,at+2.54,1.02,.34)
    e.play("violin",high,at+.16,3.36,.148)
    if phrase==2 and bar%2:
        e.play("horn",mid,at+1.10,1.8,.21)


def watch(e, chord, bar, phrase):
    at=bar*4
    root,low,mid,high=chord
    e.play("bass",root,at,3.20,.58)
    e.play("violin",mid,at+.06,3.65,.20)
    e.play("bassoon",low,at+.20,3.50,.21)
    if bar%2==0:
        e.play("drum",root-2,at+.05,1.55,.23)
    if phrase==1 and bar%2:
        e.play("spic",low,at+2.25,.75,.30)


def make_score(scene):
    score=SCORES[scene]
    e=Ensemble(score,511+list(SCORES).index(scene))
    backing={"Lobby":camp,"Battle":patrol,"Boss":siege,"Crisis":watch}[scene]
    leads={"Lobby":("flute",.25),"Battle":("horn",.35),"Boss":("horn",.47),"Crisis":("bassoon",.32)}
    for phrase in range(score.phrases):
        for i,chord in enumerate(score.harmony):
            bar=phrase*8+i
            backing(e,chord,bar,phrase)
            voice,vol=leads[scene]
            if scene=="Battle" and phrase==2:
                voice,vol="bassoon",.26
            if scene=="Lobby" and phrase==2:
                voice,vol="harp",.39
            notes=(score.answer if phrase%2 else score.subject)[i]
            for offset,midi,length in notes:
                e.play(voice,midi,bar*4+offset,length,vol)
    e.finish(scene)
