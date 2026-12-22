"""Clean-room strict blind critic scorecard for VfxForge renders.

Scores 5 axes aligned with real-game combat VFX quality and AGENT.md criteria
(0..2 per axis, total 0..10), applying explicit penalty caps for structural defects
so inflated scores never mask retarget breakage, skidmarks, or sticker sprites.
"""

import math

AXES = (
    ("placement_dir", "자리·방향 정합"),
    ("motion_retarget", "동작·리타겟 자연스러움"),
    ("gamefeel_impact", "타격감·박자·사운드 싱크"),
    ("fx_organic", "이펙트 유기성·마감(트레일/연기/바닥)"),
    ("style_identity", "특색·화풍·환경 대비 통일"),
)

DEFECT_PENALTIES = {
    "floor_skidmark": 2.0,
    "hard_cut_trail": 1.5,
    "sticker_smoke": 1.5,
    "unrotated_arc_projectile": 1.5,
    "missing_hit_anim": 2.5,
    "no_gamefeel": 1.0,
    "directional_mismatch": 2.0,
    "detached_cast_origin": 2.5,
    "combo_clip_repeat": 2.0,
    "blade_no_ground_contact": 1.5,
    "improper_spike_particles": 2.0,
}

CRITICAL_DEFECTS = {
    "detached_cast_origin",
    "combo_clip_repeat",
    "missing_hit_anim",
    "directional_mismatch",
    "improper_spike_particles",
}


def _axis_value(v):
    """An axis score as a finite float, or None when it cannot be read (text, NaN, inf, true/false)."""
    if isinstance(v, bool):
        return None
    try:
        f = float(v)
    except (TypeError, ValueError):
        return None
    return f if math.isfinite(f) else None


def evaluate_critic_card(card):
    """Score a blind observation card dict -> normalized scores, defects, verdict, top 3 fixes."""
    raw_axes = card.get("axes") or {}
    axes = {}
    invalid = []
    base = 0.0
    for key, _ in AXES:
        val = _axis_value(raw_axes.get(key, 0.0))
        if val is None:
            # An unreadable axis scores nothing (NaN used to pass min/max as full marks) and blocks adoption.
            invalid.append(key)
            val = 0.0
        val = max(0.0, min(2.0, val))
        axes[key] = round(val, 2)
        base += val

    raw_defects = card.get("defects") or []
    if isinstance(raw_defects, str):
        raw_defects = [raw_defects]
    # The same defect written twice is one defect: it is penalized and counted as critical once.
    defects = list(dict.fromkeys(str(d) for d in raw_defects))
    penalty = 0.0
    applied = []
    unknown = []
    for d in defects:
        if d == "retarget_broken":
            continue
        if d not in DEFECT_PENALTIES:
            unknown.append(d)
        p = DEFECT_PENALTIES.get(d, 0.0)
        if p > 0:
            penalty += p
            applied.append((d, p))

    score = max(0.0, round(base - penalty, 2))
    crit_hits = [d for d in defects if d in CRITICAL_DEFECTS]
    if len(crit_hits) >= 2:
        score = min(score, 4.5)
    elif len(crit_hits) == 1:
        score = min(score, 6.5)

    retarget_broken = "retarget_broken" in defects or bool(card.get("retargetBroken"))
    unratable = False
    if retarget_broken:
        score = min(score, 2.0)
        if axes.get("motion_retarget", 0.0) <= 0.25:
            unratable = True

    verdict = "판정불가" if unratable else ("채택" if score >= 7.0 else ("개선후재검" if score >= 5.0 else "반려"))
    observations = [o for o in (card.get("observations") or []) if str(o).strip()]
    # A card with no observation, or with a defect code this table does not know, has not been scored:
    # the number stands, but it cannot be adopted on it.
    provisional = not observations
    if verdict == "채택" and (provisional or unknown or invalid):
        verdict = "개선후재검"
    fixes = list(card.get("topFixes") or [])[:3]
    return {
        "axes": axes,
        "baseScore": round(base, 2),
        "penalty": round(penalty, 2),
        "score": score,
        "retargetBroken": retarget_broken,
        "criticalDefects": crit_hits,
        "unknownDefects": unknown,
        "invalidAxes": invalid,
        "provisional": provisional,
        "verdict": verdict,
        "topFixes": fixes,
        "observations": list(card.get("observations") or []),
        "appliedPenalties": applied,
    }


def format_critic_markdown(card):
    """Render standardized blind critic report (Observations -> 5-axis Scorecard -> Top 3 Fixes)."""
    ev = evaluate_critic_card(card)
    lines = ["### 1) 관찰 사실"]
    for obs in ev["observations"]:
        lines.append(f"- {obs}")
    if not ev["observations"]:
        lines.append("- (관찰 기록 없음)")
    lines.append("")
    lines.append(f"### 2) 5축 엄격 채점표 — **{ev['score']:.1f} / 10.0** ({ev['verdict']})")
    lines.append("| 평가 항목 | 점수(2점 만점) |")
    lines.append("|---|---:|")
    for key, label in AXES:
        lines.append(f"| {label} (`{key}`) | {ev['axes'][key]:.2f} |")
    if ev["appliedPenalties"] or ev["retargetBroken"] or ev["criticalDefects"]:
        pen_parts = []
        if ev["retargetBroken"]:
            pen_parts.append("retarget_broken(상한 2.0)")
        if len(ev["criticalDefects"]) >= 2:
            pen_parts.append(f"critical×{len(ev['criticalDefects'])}(상한 4.5)")
        elif len(ev["criticalDefects"]) == 1:
            pen_parts.append("critical×1(상한 6.5)")
        pen_parts.extend(f"{k}(-{v:g})" for k, v in ev["appliedPenalties"])
        lines.append(f"- 감점/상한: {', '.join(pen_parts)}")
    lines.append("")
    lines.append("### 3) 최우선 수정점 3개")
    for idx, fx in enumerate(ev["topFixes"], start=1):
        lines.append(f"{idx}. {fx}")
    return "\n".join(lines)
