using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 경로를 따라 단면을 운반한 육각 튜브 하나. UV.x는 점 번호가 아닌 누적 길이 비율이다.
    [VfxLayerKind("stroke")]
    public sealed class StrokeKind : IVfxLayerKind
    {
        const int Sides = 6;
        static readonly List<ParticleSystemVertexStream> Streams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XY,
            ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.InvStartLifetime
        };

        public IReadOnlyList<ParamDoc> Params { get; } = new[]
        {
            new ParamDoc("points", "vec3[]", null, "겹 로컬 좌표 [[x,y,z],…] 두 점 이상(m). 마지막 점이 처음과 같으면 닫힌 고리"),
            new ParamDoc("rail", "vec3[]", null, "points와 같은 수의 점을 추가하면 두 경로 사이에 양면 리본을 친다. 폭과 끝 모양은 경로로 결정한다"),
            new ParamDoc("width", "number", 0.04f, "선의 지름(m, 겹 size 배)"),
            new ParamDoc("taper", "number", 0.8f, "열린 선 양 끝을 가늘게(0 일정한 지름 ~ 1 뾰족)"),
            new ParamDoc("draw", "number", 0f, "처음부터 끝까지 그리는 수명 비율(0 즉시 ~ 1 수명 전체)"),
            new ParamDoc("intensity", "number", 1f, "더하기 빛의 밝기 배수"),
            new ParamDoc("space", "string", "local", "local은 이펙트를 따르고 world는 처음 자리에 남는다")
        };

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            if (layer.material != null && layer.material != "add" && layer.material != "particle-light")
                throw new RecipeError("material", "stroke는 add 재질을 쓴다");
            var pr = ParamDoc.Effective(Params, layer.@params);
            float width = Number(pr["width"], "params.width"), taper = Unit(pr, "taper");
            float draw = Unit(pr, "draw"), intensity = Number(pr["intensity"], "params.intensity");
            if (width <= 0f) throw new RecipeError("params.width", "지름은 0보다 커야 한다");
            if (intensity < 0f) throw new RecipeError("params.intensity", "밝기는 0 이상이어야 한다");
            bool ribbon = pr["rail"] != null;
            var mesh = ribbon ? Ribbon(pr["points"], pr["rail"]) : Tube(pr["points"], width * 0.5f, taper);
            mesh.name = layer.name + "_stroke";
            ctx.addPart(mesh);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.alignment = ParticleSystemRenderSpace.Local;
            r.mesh = mesh;
            r.SetActiveVertexStreams(Streams);

            var shader = Shader.Find("VfxForge/Stroke") ?? throw new RecipeError("material", "'VfxForge/Stroke' 셰이더가 없다");
            var mat = new Material(shader) { name = layer.name + "_stroke_add" };
            ctx.addPart(mat);
            // 정점 COLOR의 0~1 클램프를 피한다. HDR 배수는 재질에, 색 변화와 시간 알파는 계속 입자에 둔다.
            var keys = ColorResolver.Resolve(layer.color, ctx.profile, "color").colorKeys;
            float peak = Mathf.Max(1f, keys.Max(k => k.color.maxColorComponent));
            if (peak > 1f)
            {
                var col = ps.colorOverLifetime;
                var gradient = col.color.gradient;
                for (int i = 0; i < keys.Length; i++) keys[i].color /= peak;
                gradient.SetKeys(keys, gradient.alphaKeys);
                col.color = new ParticleSystem.MinMaxGradient(gradient);
            }
            mat.SetFloat("_Intensity", intensity * peak);
            mat.SetFloat("_Draw", draw);
            mat.SetFloat("_Ribbon", ribbon ? 1f : 0f);
            mat.SetFloat("_Cull", (float)(ribbon ? UnityEngine.Rendering.CullMode.Off : UnityEngine.Rendering.CullMode.Back));
            r.sharedMaterial = mat;
        }

        static float Number(JToken t, string path)
        {
            float value = RecipeLoader.Num(t, path, float.NaN);
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new RecipeError(path, "유한한 숫자가 필요하다");
            return value;
        }

        static float Unit(JObject pr, string key)
        {
            float v = Number(pr[key], "params." + key);
            if (v < 0f || v > 1f) throw new RecipeError("params." + key, "0~1 범위의 값이 필요하다");
            return v;
        }

        static Vector3 Point(JToken point, string key)
        {
            if (!(point is JArray a) || a.Count != 3) throw new RecipeError(key, "[x, y, z]가 필요하다");
            return new Vector3(Number(a[0], key+"[0]"), Number(a[1], key+"[1]"), Number(a[2], key+"[2]"));
        }

        // 각 단면에 가운데 점을 추가하면 양끝에서 두 경로가 만나도 바깥 선이 계속 밝게 이어진다.
        static Mesh Ribbon(JToken points, JToken rail)
        {
            if (!(points is JArray left) || left.Count < 2) throw new RecipeError("params.points", "두 점 이상이 필요하다");
            if (!(rail is JArray right) || right.Count != left.Count) throw new RecipeError("params.rail", "points와 같은 수의 점이 필요하다");
            var pos = new Vector3[3 * left.Count];
            var uv = new Vector2[pos.Length];
            var tris = new List<int>(12 * (left.Count - 1));
            float length = 0f;
            void Tri(int a, int b, int c)
            {
                if (Vector3.Cross(pos[b]-pos[a], pos[c]-pos[a]).sqrMagnitude <= 1e-20f) return;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            for (int i = 0; i < left.Count; i++)
            {
                int k = i * 3;
                pos[k] = Point(left[i], $"params.points[{i}]");
                pos[k+2] = Point(right[i], $"params.rail[{i}]");
                pos[k+1] = (pos[k] + pos[k+2]) * 0.5f;
                if (i > 0)
                {
                    length += (Vector3.Distance(pos[k-3], pos[k]) + Vector3.Distance(pos[k-1], pos[k+2])) * 0.5f;
                    for (int j = k; j < k+2; j++)
                    {
                        Tri(j-3, j-2, j);
                        Tri(j-2, j+1, j);
                    }
                }
                uv[k] = uv[k+2] = new Vector2(length, 0f);
                uv[k+1] = new Vector2(length, pos[k] == pos[k+2] ? 0f : 1f);
            }
            if (length <= 0f || float.IsInfinity(length) || tris.Count == 0)
                throw new RecipeError("params.rail", "두 경로 사이에 면적이 있어야 한다");
            for (int i = 0; i < uv.Length; i++) uv[i].x /= length;
            var mesh = new Mesh();
            if (pos.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = pos;
            mesh.uv = uv;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh Tube(JToken points, float radius, float taper)
        {
            if (!(points is JArray list) || list.Count < 2) throw new RecipeError("params.points", "두 점 이상이 필요하다");
            var path = new List<Vector3>();
            var dist = new List<float>();
            float total = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                string key = $"params.points[{i}]";
                var p = Point(list[i], key);
                if (i > 0)
                {
                    float d = Vector3.Distance(path[i - 1], p);
                    if (d <= 1e-5f || float.IsInfinity(total + d)) throw new RecipeError(key, "앞 점과 구분되는 유한한 거리가 필요하다");
                    total += d;
                }
                dist.Add(total);
                path.Add(p);
            }

            bool loop = path[0] == path[path.Count - 1];
            if (loop) taper = 0f;
            // 두 점짜리 선도 양 끝만 뾰족해지고 가운데 지름은 유지하도록 보간 단면을 추가한다.
            const float edge = 0.16f;
            if (taper > 0f)
                foreach (float s in new[] { total * edge, total * (1f - edge) })
                {
                    int i = dist.FindIndex(d => d >= s);
                    if (dist[i] - s < 1e-5f || s - dist[i-1] < 1e-5f) continue;
                    path.Insert(i, Vector3.Lerp(path[i-1], path[i], (s - dist[i-1]) / (dist[i] - dist[i-1])));
                    dist.Insert(i, s);
                }

            int last = path.Count - 1;
            var axis = new Vector3[path.Count];
            var side = new Vector3[path.Count];
            for (int i = 0; i <= last; i++)
            {
                var prev = (path[i] - path[i > 0 ? i - 1 : loop ? last - 1 : 0]).normalized;
                var next = (path[i < last ? i + 1 : loop ? 1 : last] - path[i]).normalized;
                axis[i] = (prev + next).normalized;
                if (axis[i] == Vector3.zero) axis[i] = next;
                side[i] = i == 0
                    ? Vector3.Cross(axis[i], Mathf.Abs(axis[i].y) < 0.9f ? Vector3.up : Vector3.right).normalized
                    : Quaternion.FromToRotation(axis[i-1], axis[i]) * side[i-1];
            }
            // 공간에서 한 바퀴 도는 동안 누적된 비틀림을 길이에 비례해 풀어 이음매를 맞춘다.
            float twist = loop ? Vector3.SignedAngle(side[last], side[0], axis[0]) : 0f;
            int count = path.Count * Sides;
            var pos = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            var tris = new List<int>(last * Sides * 6 + 24);
            void Tri(int a, int b, int c) { tris.Add(a); tris.Add(b); tris.Add(c); }
            for (int i = 0; i <= last; i++)
            {
                float u = dist[i] / total;
                float r = radius * Mathf.Lerp(1f - taper, 1f, Mathf.Min(u, 1f-u) / edge);
                for (int j = 0; j < Sides; j++)
                {
                    int k = i * Sides + j, n = i * Sides + (j+1) % Sides;
                    normals[k] = Quaternion.AngleAxis(360f * j / Sides + twist * u, axis[i]) * side[i];
                    pos[k] = path[i] + r * normals[k];
                    uv[k] = new Vector2(u, j / (float)Sides);
                    if (i == last) continue;
                    if (i != 0 || taper < 1f) Tri(k, n, k + Sides);
                    if (i + 1 != last || taper < 1f) Tri(n, n + Sides, k + Sides);
                }
            }
            if (!loop && taper < 1f)
                for (int j = 1; j < Sides - 1; j++)
                {
                    Tri(0, j + 1, j);
                    Tri(count - Sides, count - Sides + j, count - Sides + j + 1);
                }
            var mesh = new Mesh();
            if (count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = pos;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.SetTriangles(tris, 0);
            return mesh;
        }
    }
}
