using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 맞는 몸 덧칠·녹아 사라지기·칼 꼬리 메시.
    public static partial class Seq
    {
        static readonly HumanBodyBones[] LowBones = { HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };

        /// 몸 표본 한 장: 가장 낮은 뼈 높이(배우 바닥 = 자리 − up 높이 기준), 발, 자리, 지금 동작 구간.
        static SeqBodySample BodySample(Actor A, float st, float wall)
        {
            float ground = A.rig.position.y - A.lift, low = float.MaxValue;
            foreach (var b in LowBones) { var t = A.anim.GetBoneTransform(b); if (t != null) low = Mathf.Min(low, t.position.y); }
            var lf = A.anim.GetBoneTransform(HumanBodyBones.LeftFoot); var rf = A.anim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (low == float.MaxValue || lf == null || rf == null) return null;
            var cur = A.seg >= 0 ? A.segs[A.seg] : null;
            // 몸 방향: 두 넓적다리 선. 옆으로 누워 그 선이 서 있으면 방향을 못 잰다(NaN)
            var ll = A.anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg); var rl = A.anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            float yaw = float.NaN;
            if (ll != null && rl != null)
            {
                var hl = rl.position - ll.position;
                if (new Vector2(hl.x, hl.z).magnitude > 0.6f * hl.magnitude) yaw = SeqEvents.FacingYaw(ll.position, rl.position);
            }
            return new SeqBodySample { actor = A.name, clip = cur?.clip, scene = st, wall = wall, low = low - ground, speed = cur?.speed ?? 1f, loop = cur?.loop ?? false,
                                       aired = A.lift > 0f, root = A.rig.position, lfoot = lf.position, rfoot = rf.position, yaw = yaw, rigYaw = A.rig.eulerAngles.y,
                                       struck = st >= A.struckAt && st - A.struckAt <= 0.8f, forced = A.forcedMove };
        }

        /// 녹는 재질로 바꾸고 _Dissolve를 0→1로 올린다. 다 녹으면 숨긴다.
        static void Dissolve(Actor A, float st, List<string> warnings)
        {
            if (A.dissolveAt < 0f || st < A.dissolveAt - 1e-4f || !A.visible) return;
            Overlay(A, warnings);
            float d = Mathf.Clamp01((st - A.dissolveAt) / A.dissolveDur);
            d = d * d * (3f - 2f * d);
            foreach (var m in A.dissolveMats) m.SetFloat("_Dissolve", d);
            if (d >= 1f) SetVisible(A, false);
        }

        static BodyFx BodyLook(JObject d, string path, Profile p)
        {
            var look = (string)d["look"] ?? "flash";
            int li = Array.IndexOf(BodyLooks, look);
            if (li < 0) throw new RecipeError(path + ".look", $"'{look}'은 모르는 모습({string.Join(", ", BodyLooks)})");
            if (d["at"] == null || d["at"].Type != JTokenType.Float && d["at"].Type != JTokenType.Integer) throw new RecipeError(path + ".at", "때(초)가 필요하다");
            var b = new BodyFx { look = look, at = (float)d["at"], dur = Mathf.Max(0.05f, (float?)d["dur"] ?? 0.4f), pattern = li, rimPow = 2.5f, tint = Color.white };
            switch (look)
            {
                case "flash": b.flashColor = Color.white * 1.5f; b.rim = Color.white * 0.6f; break;
                case "frost":
                    b.flashColor = new Color(0.85f, 0.95f, 1f) * 1.5f; b.rim = new Color(0.45f, 0.8f, 1f) * 2.5f;
                    b.tint = new Color(0.7f, 0.88f, 1.05f); b.tintAmt = 0.6f; b.patternAmt = 0.55f; b.patternColor = new Color(0.82f, 0.93f, 1f) * 1.25f; break;
                case "scorch":
                    b.flashColor = new Color(1f, 0.85f, 0.6f) * 1.6f; b.rim = new Color(1f, 0.35f, 0.08f) * 2.5f;
                    b.tint = new Color(0.4f, 0.3f, 0.25f); b.tintAmt = 0.55f; b.patternAmt = 0.5f; b.patternColor = new Color(0.03f, 0.02f, 0.015f); break;
                case "shock":
                    b.flashColor = new Color(0.9f, 0.95f, 1f) * 1.8f; b.rim = new Color(0.55f, 0.75f, 1f) * 3.5f; b.rimPow = 1.8f;
                    b.tint = new Color(0.85f, 0.9f, 1f); b.tintAmt = 0.25f; b.patternAmt = 0.8f; b.patternColor = new Color(0.6f, 0.8f, 1f) * 5f; break;
            }
            b.flash = Mathf.Max(0f, (float?)d["flash"] ?? 0.06f);
            Color Col(string key, int min)
            {
                var c = d[key]?.ToObject<float[]>();
                if (c == null || c.Length < min) throw new RecipeError(path + "." + key, $"[r,g,b{(min == 3 ? ",세기" : "")}]가 필요하다");
                return new Color(c[0], c[1], c[2]) * (c.Length > 3 ? c[3] : 1f);
            }
            if (d["rim"] != null) b.rim = Col("rim", 3);
            if (d["tint"] != null) { b.tint = Col("tint", 3); if (b.tintAmt <= 0f) b.tintAmt = 0.6f; }
            if (d["tintAmt"] != null) b.tintAmt = Mathf.Clamp01((float)d["tintAmt"]);
            if (d["mapAmt"] != null) b.patternAmt = Mathf.Clamp01((float)d["mapAmt"]);
            var mapPath = (string)d["map"];
            if (!string.IsNullOrEmpty(mapPath))
            {
                b.map = AssetDatabase.LoadAssetAtPath<Texture2D>(mapPath);
                if (b.map == null) throw new RecipeError(path + ".map", $"'{mapPath}' 텍스처가 없다");
            }
            else if (b.pattern > 0) b.map = TextureCache.Get(new JObject { ["gen"] = "fbm", ["scale"] = 5, ["octaves"] = 4, ["seed"] = 23 }, p);
            return b;
        }

        /// 맞는 몸 덧칠: 맞는 순간 flash초 번쩍, 0.05초 만에 물들고 dur 끝 30% 동안 빠진다. 끝나면(녹는 중이 아니면) 원래 재질로.
        static void Body(Actor A, float st, List<string> warnings)
        {
            if (A.bodies.Count == 0 || !A.visible) return;
            BodyFx cur = null;
            foreach (var b in A.bodies) if (st >= b.at - 1e-4f && st < b.at + b.dur) cur = b;
            if (cur == null)
            {
                if (!A.overlayOn) return;
                if (A.dissolveAt >= 0f && st >= A.dissolveAt - 1e-4f)
                    foreach (var m in A.dissolveMats) { m.SetFloat("_FlashAmt", 0f); m.SetColor("_RimColor", Color.black); m.SetFloat("_TintAmt", 0f); m.SetFloat("_PatternAmt", 0f); }
                else Unoverlay(A);
                return;
            }
            if (!Overlay(A, warnings)) return;
            float age = Mathf.Max(0f, st - cur.at);
            float flash = cur.flash > 0f ? Mathf.Clamp01(1f - age / cur.flash) : 0f;
            float k = Mathf.Min(Mathf.Clamp01(age / 0.05f), Mathf.Clamp01((cur.at + cur.dur - st) / Mathf.Max(0.05f, cur.dur * 0.3f)));
            float flick = cur.look == "shock" ? 0.55f + 0.45f * Mathf.PerlinNoise(st * 23f, 0.3f) : 1f;
            foreach (var m in A.dissolveMats)
            {
                m.SetFloat("_FlashAmt", flash); m.SetColor("_FlashColor", cur.flashColor);
                m.SetColor("_RimColor", cur.rim * (k * flick)); m.SetFloat("_RimPow", cur.rimPow);
                m.SetColor("_Tint", cur.tint); m.SetFloat("_TintAmt", cur.tintAmt * k);
                m.SetFloat("_Pattern", cur.pattern);
                if (cur.map) m.SetTexture("_PatternMap", cur.map);
                m.SetFloat("_PatternAmt", cur.patternAmt * k); m.SetColor("_PatternColor", cur.patternColor);
                m.SetFloat("_PatternPhase", st * 3f);
            }
        }

        static void TrailMesh(Actor A, float st)
        {
            if (A.strokes != null)
            {
                var next = A.strokes[0];
                foreach (var stroke in A.strokes)
                {
                    if (stroke.Start > st) break;
                    next = stroke;
                }
                if (A.bladeLight != next)
                {
                    A.pts.Clear();
                    A.bladeLight = next;
                    next.Apply(A.trailMat);
                }
            }
            for (int si = 0; si < A.samples.Count; si++)
            {
                var s = A.samples[si];
                if (A.hasLast && s.Item1 > A.lastT + 1e-5f)
                {
                    float sp = (s.Item3 - A.lastTip).magnitude / (s.Item1 - A.lastT);
                    if (A.visible && !A.sampleBlend[si] && sp > A.trailMin && sp < SeqEvents.MaxBladeSpeed
                        && (A.bladeLight == null || A.bladeLight.Sweeping(s.Item1)))
                    {
                        // 끊겼던 곳에서 다시 그리기 시작하면 바로 앞 칼끝부터 잇는다
                        bool joined = A.pts.Count > 0 && s.Item1 - A.pts[A.pts.Count - 1].t < Dt * 0.6f;
                        if (!joined) A.pts.Add((A.lastT, A.lastHilt, A.lastTip));
                        A.pts.Add(s);
                    }
                }
                A.lastT = s.Item1; A.lastHilt = s.Item2; A.lastTip = s.Item3; A.hasLast = true;
            }
            A.pts.RemoveAll(q => st - q.t > A.trailLife);
            if (A.bladeLight != null)
            {
                if (!A.visible) { A.pts.Clear(); A.trail.Clear(); return; }
                A.trailMat.SetVector("_Clock", A.bladeLight.Timing(st));
                A.bladeLight.Populate(A.trail,A.pts,A.HiltWorld,A.TipWorld,st,A.trailLife);
                return;
            }
            A.trail.Clear();
            if (A.pts.Count < 2) return;
            var P = SmoothTrail(A.pts, 4);
            var vs = new List<Vector3>(); var uv = new List<Vector4>(); var cols = new List<Color>(); var tris = new List<int>();
            for (int k = 0; k < P.Count; k++)
            {
                var q = P[k]; float age = Mathf.Clamp01((st - q.t) / A.trailLife);
                var along = (q.p - q.h).normalized;
                vs.Add(Vector3.Lerp(q.h, q.p, 0.45f)); vs.Add(q.p + along * 0.04f);
                // uv.z = 침식 양(오래될수록 갉아먹힘). 나이에 따른 옅어짐은 꼬리 텍스처 알파가 맡는다.
                float erode = Mathf.Pow(age, 1.3f) * 0.85f;
                uv.Add(new Vector4(age, 0f, erode, 0f)); uv.Add(new Vector4(age, 1f, erode, 0f));
                var col = new Color(1f, 1f, 1f, 1f); cols.Add(col); cols.Add(col);
                // 시간이 끊긴 곳(앞 휘두름과 다음 휘두름 사이)은 잇지 않는다
                if (k > 0 && q.t - P[k - 1].t < Dt * 0.6f) { int b = k * 2; tris.AddRange(new[] { b - 2, b - 1, b, b, b - 1, b + 1, b - 2, b, b - 1, b, b + 1, b - 1 }); }
            }
            A.trail.SetVertices(vs); A.trail.SetUVs(0, uv); A.trail.SetColors(cols); A.trail.SetTriangles(tris, 0); A.trail.RecalculateBounds();
        }

        /// 꼬리 점 사이를 Catmull-Rom 곡선으로 sub-1개씩 더 채운다(급히 꺾이는 곳이 다각형으로 보이지 않게). 끊긴 곳은 넘지 않는다.
        static List<(float t, Vector3 h, Vector3 p)> SmoothTrail(List<(float t, Vector3 h, Vector3 p)> pts, int sub)
        {
            var o = new List<(float t, Vector3 h, Vector3 p)>();
            bool Linked(int a, int b) => a >= 0 && b < pts.Count && pts[b].t - pts[a].t < Dt * 0.6f;
            for (int i = 0; i < pts.Count; i++)
            {
                o.Add(pts[i]);
                if (!Linked(i, i + 1)) continue;
                var p0 = Linked(i - 1, i) ? pts[i - 1] : pts[i];
                var p3 = Linked(i + 1, i + 2) ? pts[i + 2] : pts[i + 1];
                for (int s = 1; s < sub; s++)
                {
                    float u = s / (float)sub;
                    o.Add((Mathf.Lerp(pts[i].t, pts[i + 1].t, u), CatmullRom(p0.h, pts[i].h, pts[i + 1].h, p3.h, u), CatmullRom(p0.p, pts[i].p, pts[i + 1].p, p3.p, u)));
                }
            }
            return o;
        }

        static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return 0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * u2 + (3f * b - a - 3f * c + d) * u3);
        }

        /// 꼬리 재질: 결 텍스처(trailTex)가 있으면 그것으로, 침식 텍스처(trailErode)가 있으면 갉아먹기까지. 없으면 단색 꼬리.
        static Material TrailMaterial(Color c, Texture2D streak, Texture2D erode)
        {
            var mm = new Material(Shader.Find("VfxForge/Particle")) { hideFlags = HideFlags.HideAndDontSave };
            mm.EnableKeyword("_BLEND_ADD"); mm.SetFloat("_SrcBlend", 5f); mm.SetFloat("_DstBlend", 1f);
            mm.SetColor("_BaseColor", c);
            if (streak != null)
            {
                mm.SetTexture("_BaseMap", streak);
                if (erode != null)
                {
                    mm.EnableKeyword("_ERODE"); mm.SetTexture("_ErodeMap", erode); mm.SetTextureScale("_ErodeMap", new Vector2(3f, 0.6f)); mm.SetFloat("_ErodeSoft", 0.3f);
                }
                return mm;
            }
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float u = x / 63f, v = y / 63f;
                float body = Mathf.Pow(Mathf.SmoothStep(0f, 1f, v), 2.2f) * Mathf.Pow(1f - u, 1.4f);
                float line = Mathf.Exp(-Mathf.Pow((v - 0.9f) / 0.05f, 2f)) * Mathf.Pow(1f - u, 0.7f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(body * 0.8f + line)));
            }
            tex.Apply();
            mm.SetTexture("_BaseMap", tex);
            return mm;
        }
    }
}
