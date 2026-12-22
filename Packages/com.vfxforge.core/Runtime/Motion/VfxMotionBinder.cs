using System;
using System.Collections.Generic;
using UnityEngine;

namespace VfxForge
{
    /// 게임 캐릭터에 붙이는 부품. Animator가 틀고 있는 동작의 사건을 지나가는 순간 묶음 규칙대로 띄운다.
    /// 넘어가는 중이면 무게가 큰 쪽 상태만(VfxStateFollow), 되풀이 동작은 바퀴마다. 상태 속도도 따른다. 게임이 몸을 빠르게 옮기면 돌진. 타격(hit)은 OnHit으로 알리고 spawnHits일 때만 띄운다.
    public class VfxMotionBinder : MonoBehaviour
    {
        public Animator animator;
        public VfxMotionSet set;
        public VfxMotionTrack[] tracks = new VfxMotionTrack[0];
        /// 사건 기록의 기준(몸 뿌리). 비면 animator의 Transform.
        public Transform bodyRoot;
        public bool spawnHits;
        /// 모든 이펙트 크기 배수(캐릭터 크기).
        public float size = 1f;

        /// 타격: 사건과 칼끝 세계 자리. 게임이 피해·멈춤·흔들림을 정한다.
        public event Action<VfxMotionEvent, Vector3> OnHit;
        /// 띄운 뒤: 사건, 규칙(stop·shake·sound), 띄운 이펙트.
        public event Action<VfxMotionEvent, VfxMotionRule, VfxForgePlayer> OnSpawn;

        readonly Dictionary<string, VfxMotionTrack> byClip = new Dictionary<string, VfxMotionTrack>();
        readonly Dictionary<AnimationClip, VfxMotionTrack> bySource = new Dictionary<AnimationClip, VfxMotionTrack>();
        readonly Dictionary<GameObject, Queue<VfxForgePlayer>> pools = new Dictionary<GameObject, Queue<VfxForgePlayer>>();
        readonly List<VfxMotionEvent> crossed = new List<VfxMotionEvent>();
        readonly List<float> lateness = new List<float>();
        readonly List<AnimatorClipInfo> clipInfos = new List<AnimatorClipInfo>();
        readonly VfxStateFollow follow = new VfxStateFollow();
        readonly VfxDashWatch dash = new VfxDashWatch();
        /// 게임이 몸 뿌리를 이 수평 속력(m/s)보다 0.1초 넘게 빨리 옮기면 돌진(dash) 규칙을 띄운다. 0이면 끔. 시퀀서와 같은 4.
        public float dashSpeed = 4f;
        float clock;

        Transform Root => bodyRoot != null ? bodyRoot : animator != null ? animator.transform : transform;

        void OnEnable()
        {
            Index();
            follow.Reset();
            dash.Reset();
        }

        /// tracks가 바뀌면 부른다. 같은 클립 이름의 기록이 여럿인데 구운 클립(source)이 없으면 알린다.
        public void Index()
        {
            byClip.Clear();
            bySource.Clear();
            if (tracks == null) return;
            foreach (var t in tracks)
            {
                if (t == null) continue;
                if (t.source != null) bySource[t.source] = t;
                if (!string.IsNullOrEmpty(t.clipName))
                {
                    if (byClip.TryGetValue(t.clipName, out var o) && o != t && (o.source == null || t.source == null))
                        Debug.LogWarning($"VfxMotionBinder: '{t.clipName}' 이름의 동작 기록이 여럿이다({o.name}, {t.name}). vfx motion으로 다시 구우면 클립으로 구별한다", this);
                    byClip[t.clipName] = t;
                }
                if (!string.IsNullOrEmpty(t.clip) && !byClip.ContainsKey(t.clip)) byClip[t.clip] = t;
            }
        }

        /// 클립의 동작 기록: 구운 클립이 같은 것, 없으면 이름이 같은 것.
        public VfxMotionTrack TrackFor(AnimationClip clip)
        {
            if (clip == null) return null;
            if (bySource.TryGetValue(clip, out var t)) return t;
            return byClip.TryGetValue(clip.name, out t) && t.source == null ? t : null;
        }

        void LateUpdate() => Tick(Time.deltaTime);

        /// 한 번 갱신(LateUpdate가 부른다. 시험·수동 갱신도). Animator가 이번에 지난 사건을 띄우고, 몸 뿌리가 빠르게 옮겨지면 돌진을 띄운다.
        public void Tick(float dt)
        {
            if (animator == null || set == null || !animator.isActiveAndEnabled) return;
            clock += dt;
            if (dashSpeed > 0f)
            {
                dash.speed = dashSpeed;
                if (dash.Step(clock, Root.position, out var ds, out var dfrom, out var dv)) FireDash(dfrom, dv, clock - ds);
            }

            var cs = animator.GetCurrentAnimatorStateInfo(0);
            var cc = Heaviest(false);
            if (cc == null) { follow.Reset(); return; }
            AnimatorStateInfo ns = default;
            AnimationClip nc = null;
            VfxStateFollow.View? nv = null;
            float w = 0f;
            if (animator.IsInTransition(0))
            {
                ns = animator.GetNextAnimatorStateInfo(0);
                nc = Heaviest(true);
                if (nc != null) { nv = View(ns, nc, dt); w = animator.GetAnimatorTransitionInfo(0).normalizedTime; }
            }
            if (!follow.Step(View(cs, cc, dt), nv, w, out float from, out float to, out bool useNext)) return;
            var st = useNext ? ns : cs;
            var clip = useNext ? nc : cc;
            var track = TrackFor(clip);
            if (track == null) return;
            float stateSpeed = st.speed * st.speedMultiplier;
            crossed.Clear(); lateness.Clear();
            Crossed(track, from, to, clip.isLooping || st.loop, crossed, lateness);
            for (int i = 0; i < crossed.Count; i++) Fire(track, crossed[i], lateness[i], stateSpeed);
        }

        AnimationClip Heaviest(bool next)
        {
            clipInfos.Clear();
            if (next) animator.GetNextAnimatorClipInfo(0, clipInfos);
            else animator.GetCurrentAnimatorClipInfo(0, clipInfos);
            if (clipInfos.Count == 0) return null;
            int best = 0;
            for (int i = 1; i < clipInfos.Count; i++) if (clipInfos[i].weight > clipInfos[best].weight) best = i;
            return clipInfos[best].clip;
        }

        VfxStateFollow.View View(AnimatorStateInfo st, AnimationClip clip, float dt) => new VfxStateFollow.View
        {
            state = st.fullPathHash, clip = clip.GetHashCode(),   // 같은 클립이면 같은 값(6.7에서 GetInstanceID가 오류가 됨)
            time = st.normalizedTime * clip.length,
            delta = dt * animator.speed * st.speed * st.speedMultiplier,
        };

        /// (prev, cur] 안의 사건을 시간 순으로. loop면 바퀴를 넘는 구간을 나눠 바퀴마다 넣는다(cur가 prev보다 작으면 한 바퀴 돈 것으로 본다).
        /// loop가 아니면 길이에서 자르고, cur가 prev보다 작으면 없다. lateList를 주면 사건마다 cur가 그 사건을 얼마나 지났는지(동작 초)를 같은 순서로 넣는다.
        public static void Crossed(VfxMotionTrack t, float prev, float cur, bool loop, List<VfxMotionEvent> outList, List<float> lateList = null)
        {
            if (t == null || t.events == null || t.events.Length == 0) return;
            float len = Mathf.Max(1e-4f, t.length);
            if (!loop)
            {
                prev = Mathf.Min(prev, len);
                cur = Mathf.Min(cur, len);
                if (cur <= prev) return;
                foreach (var e in t.events) if (e.time > prev && e.time <= cur) { outList.Add(e); lateList?.Add(cur - e.time); }
                return;
            }
            if (cur < prev) cur += len * Mathf.Ceil((prev - cur) / len);
            int k0 = Mathf.FloorToInt(prev / len), k1 = Mathf.FloorToInt(cur / len);
            for (int k = k0; k <= k1; k++)
                foreach (var e in t.events)
                {
                    float at = e.time + k * len;
                    if (at > prev && at <= cur) { outList.Add(e); lateList?.Add(cur - at); }
                }
        }

        /// late: 이번 갱신이 사건을 지난 만큼(동작 초). 이펙트를 그만큼 앞당겨 띄워 칼보다 늦지 않게 한다.
        /// stateSpeed: 상태 속도 × 배수. 이펙트 시간 = 동작 시간이 되게 Animator.speed와 곱해 흐른다(멈춤도 따라감).
        void Fire(VfxMotionTrack track, VfxMotionEvent e, float late, float stateSpeed)
        {
            var root = Root;
            if (e.kind == "hit")
            {
                OnHit?.Invoke(e, root.TransformPoint(e.position));
                if (!spawnHits) return;
            }
            var rule = set.Pick(track.clip, track.clipName, e);
            if (rule == null || rule.prefab == null) return;
            var player = Get(rule.prefab);
            player.Speed = () => animator != null ? animator.speed * stateSpeed : stateSpeed;
            VfxMotionLaunch.Launch(player, e, root, rule.size * size, late);
            OnSpawn?.Invoke(e, rule, player);
        }

        /// 게임이 옮긴 돌진: 출발 자리에서 진행 방향으로. 동작 기록이 아닌 사건이라 묶음의 일반 dash 규칙만 쓴다.
        void FireDash(Vector3 fromWorld, Vector3 velocity, float late)
        {
            var root = Root;
            var dir = root.InverseTransformDirection(velocity.normalized);
            float sp = velocity.magnitude;
            var e = new VfxMotionEvent
            {
                kind = "dash", time = 0f, start = 0f, end = late, speed = sp, strength = Mathf.Clamp01(sp / 12f),
                position = root.InverseTransformPoint(fromWorld), direction = dir,
                rotation = Quaternion.LookRotation(dir.sqrMagnitude > 1e-8f ? dir : Vector3.forward, Vector3.up),
            };
            var rule = set.Pick("", e);
            if (rule == null || rule.prefab == null) return;
            var player = Get(rule.prefab);
            player.Speed = () => animator != null ? animator.speed : 1f;
            VfxMotionLaunch.Launch(player, e, root, rule.size * size, late);
            OnSpawn?.Invoke(e, rule, player);
        }

        VfxForgePlayer Get(GameObject prefab)
        {
            if (!pools.TryGetValue(prefab, out var q)) pools[prefab] = q = new Queue<VfxForgePlayer>();
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                if (p == null) continue;
                p.gameObject.SetActive(true);
                return p;
            }
            var go = Instantiate(prefab);
            var pl = go.GetComponent<VfxForgePlayer>();
            if (pl == null) pl = go.AddComponent<VfxForgePlayer>();
            PreparePooled(pl);
            pl.Finished += done =>
            {
                if (done == null) return;
                if (gone)
                {
                    // 풀 주인이 사라진 뒤 끝난 이펙트: 돌아갈 풀이 없으니 지운다(꺼 두기만 하면 장면에 쌓인다)
                    if (Application.isPlaying) Destroy(done.gameObject);
                    else DestroyImmediate(done.gameObject);
                    return;
                }
                done.gameObject.SetActive(false);
                q.Enqueue(done);
            };
            return pl;
        }

        /// 풀에서 다시 쓰는 이펙트: 끝나도 지우지 않고, 미리보기(bind·seq)처럼 파티클이 다 사라질 때 끝낸다(판정 끝 + 허용에서 자르지 않음).
        public static void PreparePooled(VfxForgePlayer pl)
        {
            pl.DestroyOnFinish = false;
            pl.Manual = false;
            pl.KillAtJudgeEnd = false;
        }

        /// 파괴된 뒤 참: 그때 재생 중이던 이펙트는 풀로 돌아오지 않고 끝나면 스스로 지워진다.
        bool gone;

        void OnDestroy()
        {
            gone = true;
            foreach (var q in pools.Values)
                foreach (var p in q)
                    if (p != null) Destroy(p.gameObject);
            pools.Clear();
        }
    }
}
