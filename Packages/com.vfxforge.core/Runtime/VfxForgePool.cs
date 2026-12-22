using System.Collections.Generic;
using UnityEngine;

namespace VfxForge
{
    /// 구운 프리팹을 다시 쓰는 풀. 프리팹마다 끝난 사본을 모아 두었다가 다시 띄운다.
    /// 게임은 Play만 부르면 된다: VfxForgePool.Play(prefab, 자리, 방향). 장면이 바뀌어 사본이 지워져도 다음 Play가 새로 만든다.
    public static class VfxForgePool
    {
        static readonly Dictionary<GameObject, Stack<VfxForgePlayer>> idle = new Dictionary<GameObject, Stack<VfxForgePlayer>>();
        static readonly Dictionary<VfxForgePlayer, GameObject> source = new Dictionary<VfxForgePlayer, GameObject>();

        // 도메인 다시 읽기를 끈 편집기에서 앞 재생의 사본을 들고 있지 않게
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { idle.Clear(); source.Clear(); }

        /// 쉬고 있는 사본 수(지워진 것은 뺀다).
        public static int Idle(GameObject prefab)
        {
            int n = 0;
            if (prefab != null && idle.TryGetValue(prefab, out var s)) foreach (var p in s) if (p != null) n++;
            return n;
        }

        /// 미리 만들어 둔다(첫 타격 때 만드느라 끊기지 않게). 쉬는 사본이 count개가 될 때까지.
        public static void Warm(GameObject prefab, int count, Transform parent = null)
        {
            if (prefab == null) return;
            for (int i = Idle(prefab); i < count; i++) Rest(Make(prefab, parent), prefab);
        }

        /// 자리에 방향을 보고 띄운다. 끝나면 저절로 풀로 돌아간다.
        public static VfxForgePlayer Play(GameObject prefab, Vector3 pos, Vector3 dir, float size = 1f, VfxFlight? flight = null, bool align3D = false, Transform parent = null)
            => Play(prefab, pos, dir, default, size, flight, align3D, parent);

        public static VfxForgePlayer Play(GameObject prefab, Vector3 pos, Vector3 dir, VfxPlayback playback, float size = 1f, VfxFlight? flight = null, bool align3D = false, Transform parent = null)
        {
            var path = flight ?? VfxFlight.None;
            playback.Validate(path); // Do not consume a pooled instance for an invalid binding.
            var p = Take(prefab, parent);
            if (p != null) p.Launch(pos, dir, size, path, playback, align3D);
            return p;
        }

        /// 자리와 회전을 그대로 받아 띄운다(기울어진 면).
        public static VfxForgePlayer PlayAt(GameObject prefab, Vector3 pos, Quaternion rot, float size = 1f, VfxFlight? flight = null, Transform parent = null)
            => PlayAt(prefab, pos, rot, default, size, flight, parent);

        public static VfxForgePlayer PlayAt(GameObject prefab, Vector3 pos, Quaternion rot, VfxPlayback playback, float size = 1f, VfxFlight? flight = null, Transform parent = null)
        {
            var path = flight ?? VfxFlight.None;
            playback.Validate(path);
            var p = Take(prefab, parent);
            if (p != null) p.LaunchAt(pos, rot, size, path, playback);
            return p;
        }

        /// 도는 중인 사본을 바로 거둬 풀로 돌려보낸다(시전 취소 등).
        public static void Stop(VfxForgePlayer p)
        {
            if (p != null) p.Cancel();
        }

        /// 쉬는 사본을 모두 지운다. 도는 중인 것은 끝날 때 스스로 지워진다.
        public static void Clear()
        {
            foreach (var s in idle.Values)
                foreach (var p in s) if (p != null) Kill(p.gameObject);
            foreach (var p in source.Keys)
                if (p != null) { p.Finished -= Back; p.DestroyOnFinish = true; }
            idle.Clear(); source.Clear();
        }

        static VfxForgePlayer Take(GameObject prefab, Transform parent)
        {
            if (prefab == null) { Debug.LogWarning("VfxForgePool: 프리팹이 비어 있다"); return null; }
            VfxForgePlayer p = null;
            if (idle.TryGetValue(prefab, out var s))
                while (s.Count > 0 && p == null) p = s.Pop(); // 풀 밖에서 지워진 사본은 버린다
            if (p == null) p = Make(prefab, parent);
            else if (p.transform.parent != parent) p.transform.SetParent(parent, false);
            // Legacy callers can mutate the public fields. Restore their original serialized
            // values before activation and apply per-launch overrides independently.
            var original = prefab.GetComponent<VfxForgePlayer>();
            p.Manual = original && original.Manual;
            p.KillAtJudgeEnd = !original || original.KillAtJudgeEnd;
            p.DestroyOnFinish = false;
            p.Life = original ? original.Life : -1f;
            p.Rate = original ? original.Rate : 1f;
            p.AfterArrival = original ? original.AfterArrival : 0f;
            p.Tail = original ? original.Tail : -1f;
            p.Speed = null;
            p.ResetFinished(Back); // 앞 사용자가 건 Finished가 또 불리지 않게
            p.gameObject.SetActive(true);
            return p;
        }

        static VfxForgePlayer Make(GameObject prefab, Transform parent)
        {
            Sweep();
            var go = Object.Instantiate(prefab, parent);
            go.name = prefab.name;
            var p = go.GetComponent<VfxForgePlayer>();
            if (p == null) p = go.AddComponent<VfxForgePlayer>();
            p.DestroyOnFinish = false;
            p.Finished += Back;
            source[p] = prefab;
            return p;
        }

        static readonly List<VfxForgePlayer> dead = new List<VfxForgePlayer>();

        /// 풀 밖에서 지워진 사본의 기록을 치운다.
        static void Sweep()
        {
            dead.Clear();
            foreach (var p in source.Keys) if (p == null) dead.Add(p);
            foreach (var p in dead) source.Remove(p);
        }

        static void Back(VfxForgePlayer p)
        {
            if (p != null && source.TryGetValue(p, out var prefab)) Rest(p, prefab);
        }

        static void Rest(VfxForgePlayer p, GameObject prefab)
        {
            p.Speed = null;
            p.ResetFinished(Back);
            p.gameObject.SetActive(false);
            if (!idle.TryGetValue(prefab, out var s)) idle[prefab] = s = new Stack<VfxForgePlayer>();
            s.Push(p);
        }

        static void Kill(GameObject go)
        {
            if (Application.isPlaying) Object.Destroy(go); else Object.DestroyImmediate(go);
        }
    }
}
