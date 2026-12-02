"""Render the Woolly Defense recording-based sound bank. Run python Tools/make_audio.py."""
import argparse
import numpy as np

from woolly_instruments import RATE, cut, mix, save, tone
from woolly_score import SCORES, make_score


def chord(instrument, notes, length):
    # A single simultaneous articulation for the result. No rolled notes or pitch sweep.
    parts = [tone(instrument, note, length, min(.22, length*.4)) for note in notes]
    return mix(*[(0, part / len(parts)**.5) for part in parts])


def cues():
    for index, suffix in enumerate(("", "_2", "_3")):
        speed = (1., .94, 1.055)[index]
        body = ("impactPunch_medium_000", "impactPunch_medium_002", "impactPunch_medium_004")[index]
        swing = ("swish_2", "swish_3", "swish_4")[index]
        yield "Hit"+suffix, .50, mix((0, cut(body, .135, speed, fade=.040)),
                                     (.005, .30*cut("dropLeather", .13, speed, fade=.033)))
        yield "BowRelease"+suffix, .47, mix((0, cut("Bow", .205, speed, fade=.050)),
                                            (.006, .24*cut("cloth2", .105, 1.13)),
                                            (.025, .15*cut(swing, .105, speed, fade=.046)))
        yield "Slash"+suffix, .50, mix((0, cut(swing, .235, speed, fade=.049)),
                                       (.048, .17*cut("drawKnife2", .095, speed)))
        yield "WolfDie"+suffix, .35, mix((0, cut("dropLeather", .155, speed)),
                                         (.029, .48*cut("footstep_grass_001", .13, speed)))

    yield "Click", .27, cut("impactWood_light_001", .048, 1.26, fade=.012)
    yield "Tick", .24, cut("impactWood_light_001", .055, 1.14, fade=.018)
    yield "Open", .40, cut("bookFlip1", .225, 1.18, fade=.05)
    yield "Close", .36, cut("bookClose", .151, .94, fade=.030)
    yield "Reveal", .43, mix((0, cut("cloth3", .18, 1.25, fade=.035)),
                             (.068, .56*cut("bookFlip1", .22, 1.07, fade=.045)))
    yield "WoodLock", .49, mix((0, cut("metalLatch", .123)), (.015, .49*cut("impactWood_medium_002", .135)))
    yield "Creak", .43, cut("creak2", .46, .92, fade=.074)
    yield "Coin", .42, cut("coin", .195, 1.06, fade=.073)
    yield "Buy", .39, mix((0, cut("dropLeather", .16)), (.045, .60*cut("handleCoins", .19, fade=.06)))

    # The flock has a soft landing; a merge has a single wider, sustained blossom.
    yield "Summon", .54, mix((0, .67*cut("cloth2", .181, 1.09)),
                             (.049, cut("impactSoft_heavy_000", .17, 1.13)),
                             (.052, .31*cut("footstep_carpet_002", .085)))
    yield "Merge", .60, mix((0, .43*cut("cloth3", .17, reverse=True, fade=.026)),
                            (.115, cut("impactSoft_heavy_000", .22, .94)),
                            (.121, .72*chord("harp", (62,69), .59)))
    yield "Heal", .42, mix((0, .38*cut("cloth2", .14, reverse=True)),
                           (.062, chord("harp", (66,73), .46)))
    yield "Spotlight", .43, tone("mallet", 69, .31)
    yield "Bell", .46, cut("impactBell_heavy_001", .47, 1.08, fade=.16)

    yield "GunPop", .52, mix((0, cut("chop", .097, 1.68)),
                             (.004, .77*cut("impactPunch_heavy_002", .164, .87)))
    yield "Crit", .63, mix((0, cut("impactPunch_heavy_002", .21)),
                           (.008, .41*cut("chop", .12, 1.18)))
    yield "Arcane", .46, mix((0, .64*cut("swish_4", .14, 1.14, reverse=True)),
                             (.078, cut("bottle", .235, .87, fade=.085)))
    yield "Ice", .45, mix((0, cut("impactGlass_heavy_001", .143, 1.13)),
                          (.025, .30*cut("impactGlass_light_002", .107, 1.24)))
    yield "Zap", .47, mix((0, cut("chop", .062, 1.95)), (.014, .78*cut("metal-ringing", .09, 1.51)),
                          (.032, .45*cut("impactPlank_medium_000", .095, 1.18)))
    yield "Boom", .64, mix((0, cut("impactPunch_heavy_002", .27, .69)), (.011, .84*tone("drum", 38, .55)),
                           (.042, .33*cut("impactPlank_medium_000", .21, .75)))
    yield "FenceHit", .52, cut("impactWood_medium_002", .155, .90)
    yield "FenceBreak", .67, mix((0, cut("chop", .14, .86)), (.012, cut("impactPlank_medium_000", .22, .79)),
                                 (.095, .57*cut("impactWood_medium_002", .15, 1.2)),
                                 (.181, .28*cut("footstep_grass_001", .15, .81)))
    yield "Hurt", .51, mix((0, cut("impactSoft_heavy_000", .20, .81)), (.017, .57*cut("cloth3", .155)))
    yield "WolfCall", .50, mix((0, cut("wolfman", .29, .93, fade=.071)),
                               (.013, .25*cut("footstep_grass_001", .107)))
    yield "BossRoar", .72, mix((0, .57*tone("drum", 38, .72)), (.054, cut("wolfman", .51, .70, fade=.12)),
                               (.085, .49*tone("horn", 45, .60, .21)))
    yield "HeroAbility", .67, mix((0, .56*cut("swish_3", .22, reverse=True)), (.12, cut("impactPunch_heavy_002", .24)),
                                  (.127, .67*chord("horn", (50,57), .50)))
    yield "FinalKill", .61, mix((0, cut("impactPunch_heavy_002", .22, .90)),
                                (.012, .65*tone("drum", 45, .50)))

    # Ordinary feedback is a material sound. A reward or resolution can carry one chord.
    yield "Normal", .44, mix((0, cut("bookClose", .13, 1.06)),
                              (.008, .35*cut("impactWood_light_001", .090)))
    yield "Fail", .43, mix((0, cut("dropLeather", .18, .85, fade=.052)),
                            (.017, .40*cut("cloth3", .15, .92, fade=.058)))
    yield "Great", .57, mix((0, cut("impactWood_medium_002", .135, 1.06)),
                             (.021, .65*chord("harp", (62,66,69), .55)),
                             (.038, .24*cut("impactBell_heavy_001", .50, fade=.18)))
    yield "LevelUp", .54, mix((0, .42*cut("cloth2", .14)), (.066, chord("harp", (62,66,73), .70)))
    yield "Legendary", .63, mix((0, .52*cut("cloth3", .23, reverse=True)),
                                (.15, chord("harp", (57,64,69,73), 1.05)), (.153, .38*tone("horn", 57, .78)))
    yield "Victory", .64, mix((0, .51*tone("drum", 42, .57)),
                              (.022, chord("horn", (50,57,66), 1.11)), (.022, .65*tone("harp", 69, 1.26)))
    yield "Defeat", .46, mix((0, cut("bookClose", .20, .85)), (.014, .53*tone("bassoon", 50, .79, .30)))


def bake_effects(only=None):
    for name, peak, x in cues():
        if only is not None and name not in only:
            continue
        x = x - np.mean(x)
        x[:32] *= np.linspace(0, 1, 32)
        x[-96:] *= np.linspace(1, 0, 96)
        # Bound both peak and short-term energy; tiny clicks keep their sharp attack.
        frame = min(len(x), round(RATE*.040))
        squared = np.r_[0., np.cumsum(x*x, dtype=np.float64)]
        rms = np.sqrt(np.max(squared[frame:]-squared[:-frame])/frame)
        save(name, x * min(peak/max(abs(x)), (peak*.48) / max(rms, 1e-6)))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--tempo", action="store_true")
    group.add_argument("--sfx", action="store_true")
    group.add_argument("--music", action="store_true")
    group.add_argument("--polish", action="store_true", help="Bake the judge and first-strike sounds")
    args = parser.parse_args()
    if not args.music:
        only = None
        if args.tempo:
            only = {"Creak", "WoodLock", "FinalKill", "Spotlight"}
        if args.polish:
            only = {"Fail", "Normal", "Great", "Tick",
                    "Hit", "Hit_2", "Hit_3", "BowRelease", "BowRelease_2", "BowRelease_3"}
        bake_effects(only)
    if not (args.tempo or args.sfx or args.polish):
        for scene in SCORES:
            make_score(scene)
