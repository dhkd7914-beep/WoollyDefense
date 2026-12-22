using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.VFX;

namespace VfxForge
{
    /// 조립표 프리팹을 튼다. 게임(자동, Update)과 미리보기(수동, Step)가 같은 움직임 코드를 쓴다.
    /// 판정 끝 + 사라짐 허용에서 모두 거둔다(KillAtJudgeEnd).
    [DisallowMultipleComponent]
    public class VfxForgePlayer : MonoBehaviour
    {
        public bool Manual;
        public bool KillAtJudgeEnd = true;
        public bool DestroyOnFinish = true;
        /// 시간 배율(게임의 주인공 시계 등). 없으면 1.
        public Func<float> Speed;

        public float Elapsed { get; private set; }
        public bool Done { get; private set; }
        public float JudgeEnd { get; private set; }
        /// 조립표로 굽지 않은 프리팹(산 꾸러미 이펙트 등, VfxForgeInfo 없음): 뿌리 입자계를 자식째 돌리고 Animator도 손으로 돌린다.
        public bool Foreign { get; private set; }
        /// 남의 프리팹이 내기를 멈출 때(초, 날기 뒤부터). 음수면 입자계 길이(되풀이는 1초). 멈춘 뒤 입자가 다 죽으면 끝난다.
        public float Life = -1f;
        /// 남의 프리팹 재생 빠르기(대본 fx rate). 2면 두 배 빨리 돌고 일찍 끝난다. life는 그대로 벽시계 초.
        public float Rate = 1f;
        /// 입자계·애니메이터 클립이 없는 남의 프리팹을 life 없이 띄웠을 때 두는 초.
        public const float NoParticleHold = 1f;
        /// VFX Graph(VisualEffect)는 산 입자 수를 그때그때 못 읽는다: 내기를 멈춘 뒤 이만큼 더 두고 거둔다(초).
        public const float GraphTail = 1f;
        public event Action<VfxForgePlayer> Finished;

        VfxForgeInfo info;
        VfxFlight flight;
        VfxPlayback playback;
        public float PlaybackRate => playback.Rate ?? Rate;
        float ArrivalSeconds => playback.AfterArrival ?? AfterArrival;
        float size = 1f;
        bool launched, landed, flies;
        Transform follow;
        Vector3 followPos;
        Quaternion followRot;
        float followUntil;
        readonly List<ParticleSystem> early = new List<ParticleSystem>(), proj = new List<ParticleSystem>(), land = new List<ParticleSystem>();
        /// 신호를 기다리는 입자계(아직 시작 안 함)와 신호에 지울 입자계, 금이 자라며 지워지는 중인 것.
        readonly List<(ParticleSystem ps, Anchor anchor, string on)> waiting = new List<(ParticleSystem, Anchor, string)>();
        readonly List<(ParticleSystem ps, string until, float delay, string crackOn)> untils = new List<(ParticleSystem, string, float, string)>();
        readonly List<(ParticleSystem ps, float from, float delay, bool hold)> dying = new List<(ParticleSystem, float, float, bool)>();
        /// light 겹: 언제부터(Elapsed, 음수면 아직) 켜는지와 신호.
        class Lamp { public VfxForgeLight light; public LayerTiming timing; public Anchor anchor; public string on, until; public float from; public bool dead; }
        readonly List<Lamp> lamps = new List<Lamp>();
        MaterialPropertyBlock block;
        readonly List<ParticleSystem> roots = new List<ParticleSystem>(), all = new List<ParticleSystem>();
        readonly List<Animator> animators = new List<Animator>();
        readonly List<VfxArticulated> articulated = new List<VfxArticulated>();
        /// 남의 프리팹 안 VFX Graph. 손으로 돌릴 때는 멈춰 두고 Step마다 Simulate로 걸음을 쌓는다(계산은 편집기 쪽 VfxGraphTick이 그리기 직전에).
        readonly List<VisualEffect> graphs = new List<VisualEffect>();
        Dictionary<string, (VisualEffect graph, string eventName)> graphSignals;
        /// 입자계 없는 정적 메시 프리팹(GreatSword.prefab 등)은 Finish()에서 렌더러를 꺼야 화면에 남지 않는다.
        readonly List<Renderer> staticRenderers = new List<Renderer>();
        Vector3 origin, aim;
        bool stoppedForeign;
        /// 남의 프리팹: 판정 끝(내기 멈춤) 뒤 남은 입자를 이 초 동안 투명하게 바래고 거둔다(12-12, 전에는 5초까지 그대로 남았다).
        public const float ForeignTail = 1f;
        /// 대본 fx.tail: 이 프리팹만의 꼬리 초(음수면 ForeignTail).
        public float Tail = -1f;
        /// Seconds to animate at the destination of a foreign projectile. Zero keeps instant despawn.
        [Min(0)] public float AfterArrival;
        float TailSeconds => playback.Tail ?? (Tail >= 0f ? Tail : ForeignTail);
        /// 남의 프리팹 렌더러가 처음에 켜져 있었는지(꺼 둔 미리보기 메시·더미는 켜지 않는다).
        readonly Dictionary<Renderer, bool> rendererWasOn = new Dictionary<Renderer, bool>();
        readonly Dictionary<VisualEffect, bool> graphWasOn = new Dictionary<VisualEffect, bool>();
        /// 꼬리를 시작할 때 입자마다의 알파(입자계·씨앗별). 바이트 알파를 장마다 곱하면 반올림에 걸려 안 줄어든다(검토 12-12 3단계).
        readonly Dictionary<(EntityId, uint), byte> tailAlpha = new Dictionary<(EntityId, uint), byte>();
        float tailFade = 1f;

        public Transform Group(Anchor a) => transform.Find(a.ToString());

        /// 아직 도는 VFX Graph가 있다: 손으로 돌리는 찍기는 이 장을 그리기 직전에 VFX 계산을 한 번 불러야 한다.
        public bool HasGraphs => launched && !Done && graphs.Count > 0;

        public void Launch(Vector3 origin, Vector3 dir, float size, VfxFlight flight, bool align3D = false)
            => Launch(origin, dir, size, flight, default, align3D);

        public void Launch(Vector3 origin, Vector3 dir, float size, VfxFlight flight, VfxPlayback settings, bool align3D = false)
        {
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.forward;
            Quaternion rot;
            if (align3D)
            {
                var nd = dir.normalized;
                var up = Mathf.Abs(Vector3.Dot(nd, Vector3.up)) > 0.999f ? Vector3.forward : Vector3.up;
                rot = Quaternion.LookRotation(nd, up);
            }
            else
            {
                var flat = new Vector3(dir.x, 0f, dir.z);
                rot = Quaternion.LookRotation(flat.sqrMagnitude > 1e-8f ? flat : Vector3.forward, Vector3.up);
            }
            Go(origin, rot, size, flight, dir.normalized, settings);
        }

        /// 자리·회전을 그대로 받아 띄운다(동작 사건처럼 기울어진 면).
        public void LaunchAt(Vector3 pos, Quaternion rot, float size, VfxFlight flight) => LaunchAt(pos, rot, size, flight, default);

        public void LaunchAt(Vector3 pos, Quaternion rot, float size, VfxFlight flight, VfxPlayback settings)
            => Go(pos, rot, size, flight, rot * Vector3.forward, settings);

        /// aim: 날아가는 방향(기울기까지). 남의 프리팹만 통째로 그 방향으로 난다.
        void Go(Vector3 pos, Quaternion rot, float size, VfxFlight flight, Vector3 aim, VfxPlayback settings)
        {
            settings.Validate(flight);
            if (launched && !Done) ReleasePlayback();
            playback = settings;
            this.aim = aim;
            info = GetComponent<VfxForgeInfo>();
            Foreign = info == null;
            if (Foreign) GetComponentsInChildren(true, articulated);
            origin = pos;
            follow = null;
            this.flight = flight;
            this.size = Mathf.Max(0.0001f, size);
            flies = (Foreign || info.judge.flies) && flight.seconds > 0f;
            JudgeEnd = Foreign && flies
                ? flight.seconds + Mathf.Max(0f, ArrivalSeconds)
                : (flies ? flight.seconds : 0f) + (Foreign ? ForeignLength() : info.judge.end);
            Elapsed = 0f; Done = false; landed = false; launched = true;
            graphSignals?.Clear();

            transform.SetPositionAndRotation(pos, rot);
            transform.localScale = Vector3.one * this.size;
            var attachment = settings.FollowTarget;
            if (attachment)
                Follow(attachment, attachment.InverseTransformPoint(pos),
                    Quaternion.Inverse(attachment.rotation) * rot, settings.FollowSeconds ?? float.PositiveInfinity);

            early.Clear(); proj.Clear(); land.Clear();
            foreach (var (ps, _, _, _) in untils) Crack(ps, -1f);
            waiting.Clear(); untils.Clear(); dying.Clear(); lamps.Clear();
            if (info != null)
                foreach (var l in info.layers)
                {
                    var g = Group(l.anchor);
                    var t = g != null ? g.Find(l.name) : null;
                    var top = t != null ? t.GetComponent<ParticleSystem>() : null;
                    if (top == null) continue;
                    var lamp = t.GetComponent<VfxForgeLight>();
                    if (lamp != null)
                    {
                        SignalsOf(t, t, out var lon, out var loff, out _, out _);
                        lamps.Add(new Lamp { light = lamp, timing = l.timing, anchor = l.anchor, on = lon, until = loff, from = lon != null || l.anchor == Anchor.Landing ? -1f : 0f });
                        lamp.Off();
                        continue;
                    }
                    if (l.timing.sustainFlight)
                    {
                        float fs = flies ? flight.seconds : 0f;
                        Envelope.Apply(top, l.timing, fs, l.alpha, keepCustomData: l.kind == "mesh-fx");
                        if (l.trailSeconds > 0f) { var tr = top.trails; tr.lifetime = l.trailSeconds / Mathf.Max(0.001f, l.timing.Life(fs)); }
                    }
                    // 겹 자신과 자식 입자계(결정 겹의 결정·조각)를 하나씩 돌린다
                    foreach (var ps in t.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        SignalsOf(ps.transform, t, out var on, out var until, out var delay, out var crackOn);
                        if (until != null) untils.Add((ps, until, delay, crackOn));
                        if (on != null) { waiting.Add((ps, l.anchor, on)); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); continue; }
                        ListOf(l.anchor).Add(ps);
                    }
                }
            if (Foreign) StartForeign();
            foreach (var ps in land) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            floors.Clear();
            floors.AddRange(GetComponentsInChildren<VfxForgeFloor>(true).Select(f => f.transform));
            Place(0f);
            Begin(early); Begin(proj);
            if (!flies && (land.Count > 0 || lamps.Exists(x => x.anchor == Anchor.Landing))) Land();
            Lamps();
        }

        /// Launch 후 한 번의 재생에만 적용한다. 기존 프리팹에 대본의 모든 신호를 무조건 전달하지 않는다.
        public void BindGraphSignal(string name, VisualEffect graph, string eventName)
        {
            if (!HasGraphs || !graphs.Contains(graph)) throw new ArgumentException("재생 중인 VFX Graph가 아니다", nameof(graph));
            graphSignals ??= new Dictionary<string, (VisualEffect, string)>();
            graphSignals[name] = (graph, eventName);
        }

        /// 신호: 그 이름을 기다리던 입자계를 지금부터 돌리고(start 지연은 지금부터), 그 이름에 지울 것을 지운다.
        /// 끝난 이펙트·모르는 이름은 지나친다. 신호가 오기 전에 다른 겹이 다 끝나 이펙트가 거둬지면 신호를 받지 못한다.
        public void Signal(string name)
        {
            if (!launched || Done || string.IsNullOrEmpty(name)) return;
            if (graphSignals != null && graphSignals.TryGetValue(name, out var route) && route.graph != null && route.graph.isActiveAndEnabled)
                route.graph.SendEvent(route.eventName);
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var (ps, anchor, on) = waiting[i];
                if (on != name) continue;
                waiting.RemoveAt(i);
                if (ps == null) continue;
                ListOf(anchor).Add(ps);
                if (Manual) ps.Simulate(0f, false, true, false);
                else ps.Play(false);
            }
            foreach (var l in lamps)
            {
                if (l.on == name && l.from < 0f && !l.dead) l.from = Elapsed;
                // 아직 on을 기다리는 겹은 지우지 않는다(입자 겹과 같게)
                else if (l.until == name && (l.on == null || l.from >= 0f)) { l.dead = true; l.from = -1f; if (l.light != null) l.light.Off(); }
            }
            foreach (var (ps, until, delay, crackOn) in untils)
            {
                if (ps == null) continue;
                bool split = !string.IsNullOrEmpty(crackOn);
                if (split && name == until)
                {
                    dying.RemoveAll(d => d.ps == ps);
                    Kill(ps);
                    Crack(ps, -1f);
                    continue;
                }
                if ((split ? crackOn : until) != name || dying.Exists(d => d.ps == ps)) continue;
                if (split && !early.Contains(ps) && !proj.Contains(ps) && !land.Contains(ps)) continue;
                if (delay > 0f || split) { dying.Add((ps, Elapsed, delay, split)); Crack(ps, 0f); }
                else Kill(ps);
            }
        }

        void Lamps()
        {
            foreach (var l in lamps)
                if (l.light != null && l.from >= 0f)
                    l.light.Set(l.timing, l.timing.sustainFlight && flies ? flight.seconds : 0f, Elapsed - l.from - l.timing.start);
        }

        /// 빛이 아직 켜져 있거나 켜질 차례가 남았다.
        bool LampAlive(Lamp l) => l.light != null && l.from >= 0f
            && Elapsed < l.from + l.timing.start + l.timing.Life(l.timing.sustainFlight && flies ? flight.seconds : 0f) - 1e-5f;

        List<ParticleSystem> ListOf(Anchor a) => a == Anchor.Landing ? land : a == Anchor.Projectile ? proj : early;

        /// ps에서 겹(layer)까지 올라가며 처음 만난 on·until(겹에 적은 것을 자식이 물려받는다).
        static void SignalsOf(Transform t, Transform layer, out string on, out string until, out float delay, out string crackOn)
        {
            on = null; until = null; delay = 0f; crackOn = null;
            for (var x = t; x != null; x = x == layer ? null : x.parent)
            {
                var s = x.GetComponent<VfxForgeSignal>();
                if (s == null) continue;
                if (on == null && !string.IsNullOrEmpty(s.on)) on = s.on;
                if (until == null && !string.IsNullOrEmpty(s.until)) { until = s.until; delay = s.untilDelay; crackOn = s.crackOn; }
            }
        }

        void Kill(ParticleSystem ps)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            early.Remove(ps); proj.Remove(ps); land.Remove(ps);
        }

        /// 렌더러 _CrackGrow(음수면 덮은 값을 지운다).
        void Crack(ParticleSystem ps, float grow)
        {
            if (ps == null) return;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            if (r == null) return;
            if (grow < 0f) { r.SetPropertyBlock(null); return; }
            block ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetFloat("_CrackGrow", grow);
            r.SetPropertyBlock(block);
        }

        /// 신호를 받아 금이 자라는 중인 것: delay초 동안 (t/delay)^0.7로 자란 뒤 지운다.
        void Dying()
        {
            for (int i = dying.Count - 1; i >= 0; i--)
            {
                var (ps, from, delay, hold) = dying[i];
                if (ps == null) { dying.RemoveAt(i); continue; }
                if (delay < 0f) continue;
                float k = delay > 0f ? (Elapsed - from) / delay : 1f;
                if (hold)
                {
                    // 이 셰이더의 마지막 25%는 흰 섬광이다. 금만 남겨 다음 베기까지 면을 보존한다.
                    Crack(ps, .75f * Mathf.Pow(Mathf.Clamp01(k), .7f));
                    if (k >= 1f) dying[i] = (ps, from, -1f, true);
                    continue;
                }
                if (k >= 1f - 1e-4f) { Kill(ps); Crack(ps, -1f); dying.RemoveAt(i); }
                else Crack(ps, Mathf.Pow(Mathf.Clamp01(k), 0.7f));
            }
        }

        /// Elapsed가 seconds를 넘기 전까지 매 갱신 root 기준 자리·회전으로 다시 놓는다. 넘으면 놓아서 그 자리에 남는다.
        public void Follow(Transform root, Vector3 localPos, Quaternion localRot, float seconds)
        {
            follow = root;
            followPos = localPos;
            followRot = localRot;
            followUntil = Elapsed + Mathf.Max(0f, seconds);
            Track();
        }

        /// 몸이 이펙트 갱신 뒤에 움직였을 때 따라가기 자리를 다시 잡는다(시간은 흐르지 않는다). 시퀀서는 장마다, 게임은 LateUpdate에서.
        public void Retrack()
        {
            if (!launched || Done) return;
            Track();
            if (playback.Blade.HasValue)
                foreach (var pose in articulated)
                    if (pose && pose.enabled && pose is IVfxBladePose bound)
                        bound.RetrackBlade(Elapsed * PlaybackRate);
        }

        void LateUpdate() => Retrack();

        void Track()
        {
            if (follow == null) return;
            transform.SetPositionAndRotation(follow.TransformPoint(followPos), follow.rotation * followRot);
            if (Elapsed >= followUntil - 1e-5f) follow = null;
        }

        /// 뿌리 입자계(위에 입자계가 없는 것)만 자식째 돌린다. 크기가 먹도록 비례를 계층(Hierarchy)으로 둔다(이 사본만).
        void StartForeign()
        {
            roots.Clear(); all.Clear(); animators.Clear(); graphs.Clear();
            stoppedForeign = false;
            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
            {
                all.Add(ps);
                var m = ps.main; m.scalingMode = ParticleSystemScalingMode.Hierarchy;
                bool root = true;
                if (ps.transform != transform)
                    for (var t = ps.transform.parent; t != null; t = t == transform ? null : t.parent)
                        if (t.GetComponent<ParticleSystem>() != null) { root = false; break; }
                if (root) roots.Add(ps);
            }
            foreach (var ps in roots) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (Manual) SeedForeign();
            foreach (var a in GetComponentsInChildren<Animator>(true))
            {
                animators.Add(a);
                if (Manual) { a.Rebind(); a.Update(0f); }
            }
            foreach (var ps in roots)
            {
                if (Manual) ps.Simulate(0f, true, true, false);
                else ps.Play(true);
            }
            staticRenderers.Clear();
            tailFade = 1f;
            tailAlpha.Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer) continue;
                // 처음 띄울 때의 켜짐을 기억한다: Finish가 끈 것은 다시 켜되, 원래 꺼 둔 것은 그대로 둔다(검토 12-12)
                if (!rendererWasOn.TryGetValue(r, out var was)) rendererWasOn[r] = was = r.enabled;
                r.enabled = was;
                if (was || articulated.Count > 0) staticRenderers.Add(r);
            }
            var resolved = playback;
            resolved.Rate = PlaybackRate;
            foreach (var pose in articulated)
                if (pose.enabled)
                {
                    pose.BindForPlayback(resolved, flight);
                    pose.Sample(0f);
                }
            foreach (var g in GetComponentsInChildren<VisualEffect>(true))
            {
                // 꺼 둔 VFX Graph는 켜지 않는다(렌더러와 같게)
                if (!graphWasOn.TryGetValue(g, out var gon)) graphWasOn[g] = gon = g.enabled;
                if (!gon) continue;
                graphs.Add(g);
                g.enabled = true;
                // 손으로 돌릴 때: 씨앗을 고정해 찍을 때마다 같게 하고, 시간은 Step의 Simulate로만 흐르게 멈춰 둔다
                if (Manual) { g.resetSeedOnPlay = false; g.pause = true; }
                g.Reinit();
            }
        }

        /// SeedForeign이 씨앗을 정한 입자계(다시 띄울 때 자리에 맞춰 또 정한다).
        readonly HashSet<ParticleSystem> seeded = new HashSet<ParticleSystem>();

        /// 손으로 돌릴 때(찍기): 씨앗을 고정해 같은 대본은 찍을 때마다 같게 한다. 띄운 자리를 섞어 같은 프리팹을 여러 곳에 띄워도 판박이가 아니다.
        void SeedForeign()
        {
            unchecked
            {
                uint at = (uint)Mathf.RoundToInt(origin.x * 10f) * 73856093u ^ (uint)Mathf.RoundToInt(origin.y * 10f) * 19349663u ^ (uint)Mathf.RoundToInt(origin.z * 10f) * 83492791u;
                for (int i = 0; i < all.Count; i++)
                {
                    if (!all[i].useAutoRandomSeed && !seeded.Contains(all[i])) continue; // 프리팹이 정해 둔 씨앗은 그대로
                    seeded.Add(all[i]);
                    all[i].useAutoRandomSeed = false;
                    all[i].randomSeed = (at ^ (uint)(i + 1) * 2654435761u) | 1u;
                }
            }
        }

        float ForeignLength()
        {
            if (playback.Life.HasValue) return playback.Life.Value;
            if (Life >= 0f) return Life;
            float len = 0f, rate = Mathf.Max(1e-3f, PlaybackRate);
            var pss = GetComponentsInChildren<ParticleSystem>(true);
            foreach (var ps in pss)
            {
                var m = ps.main;
                len = Mathf.Max(len, m.startDelay.constantMax + (m.loop ? 1f : m.duration));
            }
            // 입자계가 없는 프리팹(메시·애니메이터만)은 길이를 못 재 한 장 만에 끝났다: 애니메이터 클립 길이, 없으면 NoParticleHold초 둔다(검토 I4)
            if (pss.Length == 0)
            {
                foreach (var a in GetComponentsInChildren<Animator>(true))
                    if (a.runtimeAnimatorController != null)
                        foreach (var c in a.runtimeAnimatorController.animationClips) if (c != null) len = Mathf.Max(len, c.length);
                foreach (var pose in articulated)
                    if (pose.enabled) len = Mathf.Max(len, pose.LifeFor(playback));
                if (len <= 0f) len = NoParticleHold;
            }
            return len / rate;
        }

        void Begin(List<ParticleSystem> list)
        {
            foreach (var ps in list)
            {
                if (Manual) ps.Simulate(0f, false, true, false);
                else ps.Play(false);
            }
        }

        void Update()
        {
            if (!launched || Manual || Done) return;
            float s = Speed?.Invoke() ?? 1f;
            float dt = Time.deltaTime * s;
            if (Foreign) s *= PlaybackRate;
            foreach (var ps in early) SetSpeed(ps, s);
            foreach (var ps in proj) SetSpeed(ps, s);
            foreach (var ps in land) SetSpeed(ps, s);
            foreach (var ps in all) SetSpeed(ps, s);
            foreach (var a in animators) if (a != null) a.speed = s;
            foreach (var g in graphs) if (g != null) g.playRate = s;
            Advance(dt, false);
        }

        static void SetSpeed(ParticleSystem ps, float s) { var m = ps.main; m.simulationSpeed = s; }

        /// 미리보기·시험용: dt초 나아가며 파티클도 그만큼 시뮬레이션한다.
        /// 띄운 직후 dt초를 한 번에 따라잡는다(파티클도 그만큼 시뮬레이션). 자동 재생이면 다시 재생 상태로 돌린다.
        public void CatchUp(float dt)
        {
            if (!launched || Done || dt <= 0f) return;
            Advance(dt, true);
            if (Manual || Done) return;
            // Simulate는 입자계를 멈춰 둔다: 따라잡은 겹을 모두 다시 재생으로 돌린다
            foreach (var ps in early) ps.Play(false);
            foreach (var ps in proj)
            {
                ps.Play(false);
                if (landed) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);   // 닿은 뒤: 남은 입자만 마저 흐르고 새로 뿜지 않는다(Land와 같게)
            }
            if (landed) foreach (var ps in land) ps.Play(false);   // 닿는 자리 겹도 Simulate로 멈춰 있다
            foreach (var ps in roots) if (!stoppedForeign) ps.Play(true);
        }

        public void Step(float dt)
        {
            if (!launched || Done) return;
            Advance(dt, true);
        }

        void Advance(float dt, bool simulate)
        {

            Elapsed += dt;
            Track();
            Place(Elapsed);
            if (simulate)
            {
                float fdt = Foreign ? dt * PlaybackRate : dt; // 남의 프리팹만 rate만큼 빨리 돈다(벽시계 Elapsed·날기는 그대로)
                foreach (var ps in early) ps.Simulate(dt, false, false, false);
                foreach (var ps in proj) ps.Simulate(dt, false, false, false);
                foreach (var ps in roots) if (ps != null) ps.Simulate(fdt, true, false, false);
                foreach (var a in animators) if (a != null && a.isActiveAndEnabled) a.Update(fdt);
                foreach (var g in graphs) if (g != null && g.isActiveAndEnabled) g.Simulate(fdt, 1);
            }
            if (Foreign)
            {
                // Fly clamps to the destination. A positive afterArrival lets the surface fold at impact.
                foreach (var pose in articulated)
                    if (pose != null && pose.enabled) pose.Sample(Elapsed * PlaybackRate);
                if (flies && Elapsed >= JudgeEnd - 1e-5f) { Finish(); return; }
                if (!stoppedForeign && Elapsed >= JudgeEnd - 1e-5f)
                {
                    stoppedForeign = true;
                    foreach (var ps in roots) if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    foreach (var g in graphs) if (g != null) g.Stop();
                }
                if (stoppedForeign) FadeForeign();
                if (stoppedForeign && (!AnyAlive() || Elapsed >= JudgeEnd + TailSeconds - 1e-5f)) Finish();
                return;
            }
            if (flies && !landed && Elapsed >= flight.seconds)
            {
                Land();
                if (simulate) foreach (var ps in land) ps.Simulate(Elapsed - flight.seconds, false, false, false);
            }
            else if (simulate && landed) foreach (var ps in land) ps.Simulate(dt, false, false, false);

            if (dying.Count > 0) Dying();
            Lamps();

            if (KillAtJudgeEnd && Elapsed >= JudgeEnd + (info != null ? info.vanishTolerance : 0f) - 1e-5f) Finish();
            else if (!KillAtJudgeEnd && Elapsed > JudgeEnd && !AnyAlive()) Finish();
        }

        readonly List<Transform> floors = new List<Transform>();

        /// 바닥 판을 이펙트 아래 세계 바닥에 수평으로: 아래로 쏜 광선(50m)이 맞는 높이, 없으면 0(이펙트가 그보다 낮으면 이펙트 높이).
        void Ground()
        {
            if (floors.Count == 0) return;
            var at = transform.position;
            float y = Mathf.Min(at.y, 0f);
            if (gameObject.scene.IsValid() && gameObject.scene.GetPhysicsScene().Raycast(at + Vector3.up * 0.05f, Vector3.down, out var hit, 50f)) y = hit.point.y;
            foreach (var f in floors)
                if (f != null) f.SetPositionAndRotation(new Vector3(f.position.x, y, f.position.z), Quaternion.identity);
        }

        /// 날기 자리를 놓고 바닥 판을 세계 바닥에 맞춘다(날며 움직인 뒤).
        void Place(float t)
        {
            Fly(t);
            Ground();
        }

        static float EaseFactor(float k, string ease)
        {
            switch (ease)
            {
                case "in":
                case "quad": return k * k;
                case "cubic": return k * k * k;
                case "out": return 1f - (1f - k) * (1f - k);
                default: return k;
            }
        }

        void Fly(float t)
        {
            if (!flies) return;
            float tc = Mathf.Min(t, flight.seconds), k = tc / flight.seconds;
            float ke = EaseFactor(k, flight.ease);
            float total = flight.speed * flight.seconds;
            float dist = total * ke;
            bool hasArc = Mathf.Abs(flight.arcHeight) > 1e-4f;
            float arcY = hasArc ? 4f * flight.arcHeight * ke * (1f - ke) : 0f;
            if (Foreign)
            {
                // 남의 프리팹은 통째로 날린다(aim은 기울기까지 든 방향). arcHeight가 있으면 포물선 접선으로 탄두를 꺾는다
                transform.position = origin + aim * dist + Vector3.up * arcY;
                if (hasArc)
                {
                    var tan = aim * Mathf.Max(1e-3f, total) + Vector3.up * (4f * flight.arcHeight * (1f - 2f * ke));
                    if (tan.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(tan.normalized, Vector3.up);
                }
                transform.localScale = Vector3.one * (size * Mathf.Lerp(1f, flight.endScale, ke));
                return;
            }
            var p = Group(Anchor.Projectile);
            if (p != null)
            {
                p.localPosition = new Vector3(0f, arcY / size, dist / size);
                if (hasArc)
                {
                    var tan = new Vector3(0f, 4f * flight.arcHeight * (1f - 2f * ke), Mathf.Max(1e-3f, total));
                    if (tan.sqrMagnitude > 1e-6f) p.localRotation = Quaternion.LookRotation(tan.normalized, Vector3.up);
                }
                p.localScale = Vector3.one * Mathf.Lerp(1f, flight.endScale, ke);
            }
        }

        void Land()
        {
            landed = true;
            foreach (var x in lamps) if (x.anchor == Anchor.Landing && x.on == null && !x.dead) x.from = flies ? flight.seconds : 0f;
            var l = Group(Anchor.Landing);
            if (l != null)
            {
                l.localPosition = new Vector3(0f, 0f, flies ? flight.speed * flight.seconds / size : 0f);
                l.localScale = Vector3.one * (flies ? flight.endScale : 1f);
            }
            foreach (var ps in proj) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            foreach (var ps in land)
            {
                if (Manual) ps.Simulate(0f, false, true, false);
                else ps.Play(false);
            }
        }

        /// 판정 끝 뒤 남은 산 입자의 알파를 꼬리 초(Tail, 기본 ForeignTail)에 걸쳐 0으로(바탕 색 startColor를 비율만큼 깎는다).
        void FadeForeign()
        {
            float want = TailSeconds > 1e-5f ? Mathf.Clamp01(1f - (Elapsed - JudgeEnd) / TailSeconds) : 0f;
            if (want >= tailFade - 1e-4f) return;
            tailFade = want;
            foreach (var ps in all)
            {
                if (ps == null || ps.particleCount == 0) continue;
                var id = ps.GetEntityId();
                var buf = new ParticleSystem.Particle[ps.particleCount];
                int n = ps.GetParticles(buf);
                for (int i = 0; i < n; i++)
                {
                    var c = buf[i].startColor;
                    var key = (id, buf[i].randomSeed);
                    if (!tailAlpha.TryGetValue(key, out var a0)) tailAlpha[key] = a0 = c.a;
                    c.a = (byte)Mathf.RoundToInt(a0 * want); // 처음 알파 × 남은 몫(곱이 쌓이지 않게)
                    buf[i].startColor = c;
                }
                ps.SetParticles(buf, n);
            }
        }

        bool AnyAlive()
        {
            foreach (var ps in early) if (Alive(ps)) return true;
            foreach (var ps in proj) if (Alive(ps)) return true;
            foreach (var ps in land) if (Alive(ps)) return true;
            foreach (var l in lamps) if (LampAlive(l)) return true;
            foreach (var ps in all) if (ps != null && (ps.particleCount > 0 || (!stoppedForeign && ps.IsAlive(false)))) return true;
            // 남의 VFX Graph는 대본 꼬리(tail)만큼, 조립표 그래프는 GraphTail만큼
            if (graphs.Count > 0 && Elapsed < JudgeEnd + (Foreign ? TailSeconds : GraphTail) - 1e-5f) return true;
            return !landed && flies && !Foreign;
        }

        /// 파티클이 있거나 아직 낼 것이 있다. 손으로 돌린(멈춰 있는) 시스템은 IsAlive가 길이가 끝나도 참이라 시간으로 본다.
        static bool Alive(ParticleSystem ps)
        {
            if (ps.particleCount > 0) return true;
            if (!ps.IsAlive(false)) return false;
            return ps.isPlaying || ps.main.loop || ps.time < ps.main.duration - 1e-4f;
        }

        /// 풀이 다시 쓸 때: 앞 사용자가 건 Finished를 떼고 풀의 것만 남긴다.
        internal void ResetFinished(Action<VfxForgePlayer> only) => Finished = only;

        /// 지금 바로 끝낸다(시전 취소 등). 남은 입자와 빛을 거두고 Finished를 부른다.
        public void Cancel()
        {
            if (launched && !Done) Finish();
        }

        void ReleasePlayback()
        {
            follow = null;
            graphSignals?.Clear();
            foreach (var pose in articulated) if (pose != null) pose.ReleasePlayback();
            articulated.Clear();
            playback = default;
        }

        void Finish()
        {
            foreach (var l in lamps) if (l.light != null) l.light.Off();
            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true)) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            // 꼬리 그리개(산 프리팹에 흔하다)는 손으로 돌릴 때 저절로 바래지 않는다: 끝나면 지운다
            foreach (var tr in GetComponentsInChildren<TrailRenderer>(true)) { tr.emitting = false; tr.Clear(); }
            // VFX Graph는 남은 입자를 바로 지울 길이 없다: 꺼서 감춘다(다시 띄우면 StartForeign이 켠다)
            foreach (var g in graphs) if (g != null) g.enabled = false;
            foreach (var r in staticRenderers) if (r != null) r.enabled = false;
            ReleasePlayback();
            Done = true;
            Finished?.Invoke(this);
            if (DestroyOnFinish)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
            }
        }
    }
}
