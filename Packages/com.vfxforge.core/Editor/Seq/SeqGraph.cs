using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace VfxForge.Editor.Seq
{
    public static partial class Seq
    {
        // .vfx도 prefab 경로를 써서 기존 촬영 기록과 소스 해시에서 추적한다.
        static bool IsGraphAsset(string path) => path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase);

        static void CheckFxSource(JObject fx, string path, Dictionary<string, Actor> actors)
        {
            var graph = fx["graph"];
            if (fx["prefab"] == null)
            {
                if (graph != null) throw new RecipeError(path + ".graph", "graph는 .vfx나 VFX Graph가 있는 프리팹에만 쓴다");
                return;
            }
            if (fx["prefab"].Type != JTokenType.String || string.IsNullOrWhiteSpace((string)fx["prefab"]))
                throw new RecipeError(path + ".prefab", "프리팹이나 .vfx 경로가 필요하다");
            string file = (string)fx["prefab"];
            string key = path + ".graph";
            if (graph != null && !(graph is JObject)) throw new RecipeError(key, "target, properties, event, signals를 적은 객체여야 한다");
            var spec = (JObject)graph;
            VisualEffectAsset asset;
            if (IsGraphAsset(file))
            {
                asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(file);
                if (asset == null) throw new RecipeError(path + ".prefab", $"'{file}' VFX Graph를 불러올 수 없다");
                if (spec?["target"] != null) throw new RecipeError(key + ".target", "직접 지정한 .vfx에는 자식 경로를 쓰지 않는다");
            }
            else
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(file);
                if (prefab == null) throw new RecipeError(path + ".prefab", $"'{file}' 프리팹이 없다(catalog.py take로 꺼내고 vfx assets-fix로 손본다)");
                if (spec == null) return;
                if (prefab.GetComponent<VfxForgeInfo>() != null) throw new RecipeError(key, "조립표로 구운 프리팹에는 graph를 쓸 수 없다");
                asset = PickGraph(prefab, spec, key).visualEffectAsset;
            }
            if (spec == null) return;
            foreach (var field in spec.Properties())
                if (field.Name != "target" && field.Name != "properties" && field.Name != "event" && field.Name != "signals")
                    throw new RecipeError(key + "." + field.Name, "graph에는 target, properties, event, signals만 쓴다");
            if (spec["event"] != null || spec["signals"] != null)
            {
                var events = new List<string>();
                asset.GetEvents(events);
                void CheckEvent(JToken value, string where)
                {
                    string name = GraphName(value, where);
                    if (!events.Contains(name)) throw new RecipeError(where, $"'{name}'에 연결된 사건이 없다. 가능한 사건: {string.Join(", ", events)}");
                }
                if (spec["event"] != null) CheckEvent(spec["event"], key + ".event");
                if (spec["signals"] != null)
                {
                    if (!(spec["signals"] is JObject signals)) throw new RecipeError(key + ".signals", "신호 이름과 그래프 사건 이름을 짝지은 객체가 필요하다");
                    foreach (var item in signals.Properties())
                    {
                        if (string.IsNullOrWhiteSpace(item.Name)) throw new RecipeError(key + ".signals", "신호 이름이 비었다");
                        CheckEvent(item.Value, key + ".signals." + item.Name);
                    }
                }
            }
            GraphProperties(asset, spec, key, actors, null);
        }

        static string GraphName(JToken value, string path) =>
            value?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value) ? (string)value : throw new RecipeError(path, "이름이 필요하다");

        static VisualEffect PickGraph(GameObject root, JObject spec, string path)
        {
            string key = path + ".target";
            var found = root.GetComponentsInChildren<VisualEffect>(true);
            if (spec["target"] != null)
            {
                string target = GraphName(spec["target"], key);
                var node = target == "." ? root.transform : root.transform.Find(target);
                found = found.Where(g => g.transform == node).ToArray();
            }
            if (found.Length == 0) throw new RecipeError(key, "이 자리에 VisualEffect가 없다");
            if (found.Length > 1) throw new RecipeError(key, "VisualEffect가 여럿이다. 프리팹 기준 자식 경로를 적는다(루트는 .)");
            var graph = found[0];
            if (graph.visualEffectAsset == null || !graph.enabled)
                throw new RecipeError(key, "그래프가 없거나 꺼져 있다");
            for (var t = graph.transform; t != null; t = t.parent)
                if (!t.gameObject.activeSelf) throw new RecipeError(key, $"'{t.name}'이 꺼져 있다");
            return graph;
        }

        static SkinnedMeshRenderer GraphSkin(JToken value, string key, Dictionary<string, Actor> actors)
        {
            if (!(value is JObject skin)) throw new RecipeError(key, "actor와 선택 항목 renderer로 몸의 메시를 지정한다");
            foreach (var item in skin.Properties())
                if (item.Name != "actor" && item.Name != "renderer") throw new RecipeError(key + "." + item.Name, "actor, renderer만 쓴다");
            string name = GraphName(skin["actor"], key + ".actor");
            string part = skin["renderer"] == null ? null : GraphName(skin["renderer"], key + ".renderer");
            if (actors == null) return null; // CheckFx 단독 호출. 촬영 전에는 배우 목록도 같이 검사한다.
            if (!actors.TryGetValue(name, out var actor)) throw new RecipeError(key + ".actor", $"'{name}' 배우가 없다");
            var root = actor.body.Body.transform;
            var meshes = actor.renderers.OfType<SkinnedMeshRenderer>().Where(x => x.sharedMesh != null);
            if (part != null)
            {
                var node = part == "." ? root : root.Find(part);
                meshes = meshes.Where(x => x.transform == node);
            }
            // 같은 모델에 옷, 눈과 머리가 따로 있을 때는 가장 큰 몸을 기본으로 쓴다.
            return meshes.OrderByDescending(x => x.sharedMesh.bounds.size.sqrMagnitude).FirstOrDefault()
                ?? throw new RecipeError(key + ".renderer", $"'{name}'에 지정한 SkinnedMeshRenderer가 없다(몸 기준 경로)");
        }

        // 촬영 전에는 그래프 자료만 읽는다. 실행할 때는 인스턴스에만 속성을 덮어써 원본 프리팹을 보존한다.
        static void GraphProperties(VisualEffectAsset asset, JObject spec, string path, Dictionary<string, Actor> actors, VisualEffect target)
        {
            if (spec["properties"] == null) return;
            path += ".properties";
            if (!(spec["properties"] is JObject values)) throw new RecipeError(path, "공개 속성 이름과 값의 객체가 필요하다");
            var exposed = new List<VFXExposedProperty>();
            asset.GetExposedProperties(exposed);
            foreach (var item in values.Properties())
            {
                string name = item.Name, key = path + "." + name;
                var type = exposed.FirstOrDefault(x => x.name == name).type;
                var val = item.Value;
                if (type == null) throw new RecipeError(key, $"'{name}' 속성이 없다. 공개 속성: {string.Join(", ", exposed.Select(x => x.name))}");
                float Number(JToken n)
                {
                    if (!IsNum(n) || float.IsNaN((float)n) || float.IsInfinity((float)n)) throw new RecipeError(key, "유한한 숫자가 필요하다");
                    return (float)n;
                }
                if (type == typeof(SkinnedMeshRenderer))
                {
                    var skin = GraphSkin(val, key, actors);
                    target?.SetSkinnedMeshRenderer(name, skin);
                }
                else if (type == typeof(float))
                {
                    float f = Number(val);
                    target?.SetFloat(name, f);
                }
                else if (type == typeof(int) || type == typeof(uint))
                {
                    bool signed = type == typeof(int);
                    if (val.Type != JTokenType.Integer || (double)val < (signed ? int.MinValue : 0) || (double)val > (signed ? int.MaxValue : (double)uint.MaxValue))
                        throw new RecipeError(key, $"{type.Name} 범위의 정수가 필요하다");
                    if (signed) target?.SetInt(name, (int)val); else target?.SetUInt(name, (uint)val);
                }
                else if (type == typeof(bool))
                {
                    if (val.Type != JTokenType.Boolean) throw new RecipeError(key, "참이나 거짓이어야 한다");
                    target?.SetBool(name, (bool)val);
                }
                else if (type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Color))
                {
                    int count = type == typeof(Vector2) ? 2 : type == typeof(Vector3) ? 3 : 4;
                    if (!(val is JArray a) || a.Count != count) throw new RecipeError(key, $"숫자 {count}개 배열이 필요하다");
                    var v = Vector4.zero;
                    for (int i = 0; i < count; i++) v[i] = Number(a[i]);
                    if (count == 2) target?.SetVector2(name, v);
                    else if (count == 3) target?.SetVector3(name, v);
                    else target?.SetVector4(name, v);
                }
                else throw new RecipeError(key, $"'{type.Name}' 형식은 대본에서 지정할 수 없다");
            }
        }
    }
}
