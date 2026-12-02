using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using WoollyDefense.Data;
using WoollyDefense.Meta;

namespace WoollyDefense.Run
{
    internal static class RunTelemetry
    {
        [Serializable] sealed class Row
        {
            public string eventId, run, stage, hero, deck, action, detail;
            public int day, kills, attempt, power, bossHealth;
            public float speed, heroHealth, wallHealth, battleSeconds;
            public long utc;
        }

        static string Folder => Path.Combine(Application.persistentDataPath, "run_events");
        static string _loadedRun, _seenFile;
        static readonly HashSet<string> Seen = new HashSet<string>();
        static bool _sending;
        static float _nextSend;

        public static void Track(RunController rc, string action, string detail, string occurrence, float speed)
        {
            if (!Outgame.SaveEnabled) return;
            var s = rc.S;
            try
            {
                Directory.CreateDirectory(Folder);
                if (_loadedRun != s.RunId)
                {
                    _loadedRun = s.RunId;
                    _seenFile = Path.Combine(Folder, "seen.jsonl");
                    Seen.Clear();
                    if (File.Exists(_seenFile))
                        foreach (var line in File.ReadLines(_seenFile))
                            if (line.StartsWith(s.RunId + "/", StringComparison.Ordinal)) Seen.Add(line);
                    if (Seen.Count == 0) File.WriteAllText(_seenFile, "");
                    // A closed game may have persisted the event immediately before its deduplication marker.
                    foreach (string f in new[] { "events.jsonl", "sending.jsonl" })
                    {
                        string path = Path.Combine(Folder, f);
                        if (!File.Exists(path)) continue;
                        foreach (string line in File.ReadLines(path))
                        {
                            if (!line.Contains(s.RunId)) continue;
                            try { var row = JsonUtility.FromJson<Row>(line); if (row?.run == s.RunId) Seen.Add(row.eventId); } catch (ArgumentException) { }
                        }
                    }
                }
                string id = $"{s.RunId}/{s.Day}/{(s.ReviveUsed ? 1 : 0)}/{action}/{occurrence}";
                if (Seen.Contains(id)) return;
                var battle = rc.Battle;
                var entry = new Row { eventId = id, run = s.RunId, stage = s.Stage.Key, hero = s.HeroDef.Key,
                    deck = string.Join(",", s.Loadout.UnlockedMinions), day = s.Day, action = action, detail = detail,
                    attempt = s.ReviveUsed ? 2 : 1, power = Outgame.Power(s.Loadout), speed = speed, kills = s.Kills,
                    heroHealth = s.HeroHp, wallHealth = s.BarricadeHp, battleSeconds = battle?.Time ?? 0f,
                    bossHealth = battle?.Boss != null ? Mathf.CeilToInt(100 * battle.Boss.HpRatio) : -1,
                    utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                var queue = Path.Combine(Folder, "events.jsonl");
                if (File.Exists(queue) && new FileInfo(queue).Length >= 4 * 1024 * 1024 && !File.Exists(Path.Combine(Folder, "sending.jsonl")))
                    File.Move(queue, Path.Combine(Folder, "sending.jsonl"));
                if (File.Exists(queue) && new FileInfo(queue).Length >= 4 * 1024 * 1024) return;
                File.AppendAllText(queue, JsonUtility.ToJson(entry) + "\n");
                Seen.Add(id);
                File.AppendAllText(_seenFile, id + "\n");
            }
            catch (IOException e) { Debug.LogWarning("[런 이벤트] " + e.Message); }
            catch (UnauthorizedAccessException e) { Debug.LogWarning("[런 이벤트] " + e.Message); }
        }

        public static void Flush(MonoBehaviour host)
        {
            if (_sending || !Outgame.SaveEnabled || Time.unscaledTime < _nextSend) return;
            _nextSend = Time.unscaledTime + 60f;
            var endpoint = DB.RuleStr("RunTelemetryEndpoint");
            if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                host.StartCoroutine(Deliver(endpoint));
        }

        static IEnumerator Deliver(string endpoint)
        {
            _sending = true;
            try
            {
                string current = Path.Combine(Folder, "events.jsonl"), batch = Path.Combine(Folder, "sending.jsonl");
                byte[] data;
                try
                {
                    if (!File.Exists(batch) && File.Exists(current)) File.Move(current, batch);
                    data = File.Exists(batch) ? File.ReadAllBytes(batch) : null;
                }
                catch (IOException) { yield break; }
                catch (UnauthorizedAccessException) { yield break; }
                if (data == null || data.Length == 0) yield break;
                using (var request = new UnityWebRequest(endpoint, "POST"))
                {
                    request.uploadHandler = new UploadHandlerRaw(data);
                    request.downloadHandler = new DownloadHandlerBuffer();
                    request.SetRequestHeader("Content-Type", "application/x-ndjson");
                    request.timeout = 12;
                    yield return request.SendWebRequest();
                    if (request.result == UnityWebRequest.Result.Success)
                        try { File.Delete(batch); } catch (IOException) { }
                }
            }
            finally { _sending = false; }
        }
    }
}
