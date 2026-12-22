using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Shot
{
    /// 소재(선의 모양)와 행동(선이 쓰이는 순서와 변화)을 따로 고른다.
    /// 글의 낱말은 우선순위에만 쓴다. 생성된 점과 선택 이유를 남겨 제작자가 이어서 고칠 수 있다.
    public static class EffectIdeas
    {
        public class Idea
        {
            public string id, name, shape, rule, premise, setup, payoff, residue, match;
            public int seed, marks;
            public float radius, turn;
            public float[] light, edge;
            public float[][] path;
            public float[][] gesture;
            public bool reverse;
        }

        class Shape
        {
            public string id, name, words;
            public float[][] path;
        }

        class Rule
        {
            public string id, name, words, setup, payoff, residue;
        }

        static readonly Rule[] Rules =
        {
            new Rule { id="sew", name="되감는 봉합", words="꿰매 봉합 바느질 매듭 사슬 역순 묶 실 실타래 전기",
                setup="지면 좌우에 짝지은 자국을 차례로 놓는다.",
                payoff="마지막 자국부터 양쪽을 엇갈려 꿰어 틈을 닫는다.", residue="양 끝이 사라진 뒤 중앙의 매듭만 남는다." },
            new Rule { id="unfold", name="접힌 정원", words="날개 나비 개화 펼 꽃 꽃잎 피어 연꽃 얼음 만개",
                setup="중심을 둘러싼 잎맥이 한 장씩 그려진다.",
                payoff="바닥에 접혀 있던 윤곽이 바깥으로 솟아 꽃받침을 만든다.", residue="가장 높이 솟았던 끝에서 빛이 안쪽으로 떨어진다." },
            new Rule { id="echo", name="메아리 악보", words="악보 반향 종 파동 소리 울림 메아리 음표 연쇄 번개",
                setup="서로 다른 높이의 음을 낮은 호 위에 차례로 밝힌다.",
                payoff="같은 순서로 자국마다 다른 높이의 선이 튀어 오르고 봉우리들이 하나의 파동으로 이어진다.", residue="마지막 음까지 지난 뒤 파동의 마디만 남는다." },
            new Rule { id="eclipse", name="식의 시계", words="일식 달 달빛 초승달 별 별빛 태양 시계 천체 원 원형 궤도 중력 회전",
                setup="원 둘레에 눈금을 차례로 새긴다.",
                payoff="마주 보는 눈금이 반대편으로 넘어가면서 빈 구의 자오선을 그린다.", residue="자오선이 사라진 자리에 끊어진 적도만 남는다." }
        };

        static float[][] P(params float[] xy) => Enumerable.Range(0, xy.Length / 2).Select(i => new[] { xy[i*2], xy[i*2+1] }).ToArray();
        static IEnumerable<Shape> Library()
        {
            yield return new Shape { id="needle", name="바늘귀", words="바늘 꿰매 봉합 직조 실 실타래 매듭",
                path=P(0,0,-.22f,.42f,0,.76f,.22f,.42f,0,0,0,1) };
            yield return new Shape { id="kite", name="종이 날개", words="종이 새 날개 나비 접 꽃 꽃잎 연꽃 부채",
                path=P(0,0,-.5f,.82f,0,.66f,.5f,.82f,0,0,0,1) };
            yield return new Shape { id="spark", name="갈라진 전류", words="전기 번개 전류 균열 전격 파열",
                path=P(0,0,.18f,.36f,-.19f,.3f,.13f,.71f,-.14f,.67f,0,1) };
            yield return new Shape { id="fork", name="소리굽쇠", words="공명 종 울림 악보 진동 음표 소리",
                path=P(-.29f,1,-.29f,.42f,0,.29f,0,0,0,.29f,.29f,.42f,.29f,1) };
            yield return new Shape { id="crescent", name="초승달", words="달 달빛 일식 초승 천체 조수 물결 중력",
                path=Enumerable.Range(0,21).Select(i => { float t=i/20f; return new[] { -.38f*Mathf.Sin(t*Mathf.PI), t }; }).ToArray() };
            yield return new Shape { id="thorn", name="얼음 가시", words="서리 결정 가시 얼음 눈 눈꽃 겨울",
                path=P(0,0,-.24f,.3f,0,1,.24f,.3f,0,0,.06f,.42f,0,1) };
        }

        internal static string Text(JObject j, string key, string fallback = null, string path = null)
        {
            var t = j[key];
            if (t == null && fallback != null) return fallback;
            if (t?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)t)) throw new RecipeError(path ?? key, "문자열이 필요하다");
            return ((string)t).Trim();
        }
        static float Number(JToken t, string path, float min, float max)
        {
            if ((t?.Type == JTokenType.Float || t?.Type == JTokenType.Integer) && (double)t >= min && (double)t <= max) return (float)t;
            throw new RecipeError(path, $"{min}~{max} 사이의 숫자가 필요하다");
        }
        static int Integer(JObject b, string k, int d, int min, int max)
        {
            if (b[k] == null) return d;
            if (b[k].Type != JTokenType.Integer) throw new RecipeError(k,"정수가 필요하다");
            return (int)Number(b[k], k, min, max);
        }
        static float[] Color(JObject b, string k, params float[] standard)
        {
            if (b[k] == null) return standard;
            if (!(b[k] is JArray a) || a.Count != 3) throw new RecipeError(k, "RGB 세 값이 필요하다");
            var c = a.Select(t => Number(t, k, 0, 4)).ToArray();
            if (c.All(x => x == 0)) throw new RecipeError(k, "빛의 색이 모두 0이다");
            return c;
        }
        // 한 글자는 낱말 첫머리에서만 고른다. '실을', '종처럼', '묶고'는 살리고 '확실', '지원', '종료'는 뺀다.
        static readonly Regex Tokens = new Regex(@"[\p{L}\p{N}]+");
        static readonly HashSet<string> Particles = new HashSet<string>(
            "은 는 이 가 을 를 와 과 의 에 에서 로 으로 에게 도 만 처럼 같이 부터 까지 마다 보다 한테 이랑 랑 들 들이 들을".Split(' '));

        static HashSet<char> ShortWords(string text)
        {
            var found = new HashSet<char>();
            foreach (Match m in Tokens.Matches(text))
            {
                string s = m.Value;
                if (s.Length == 1 || Particles.Contains(s.Substring(1)) ||
                    ("묶접".IndexOf(s[0]) >= 0 && "어었으은을는고지혀히힌혔이인였자게다".IndexOf(s[1]) >= 0) ||
                    (s[0] == '펼' && "친쳐치칠쳤".IndexOf(s[1]) >= 0))
                    found.Add(s[0]);
            }
            return found;
        }

        static string Reasons(string[] shape, string[] rule)
        {
            var parts = new List<string>();
            if (shape.Length > 0) parts.Add($"모양({string.Join(", ", shape)})");
            if (rule.Length > 0) parts.Add($"전개({string.Join(", ", rule)})");
            return parts.Count == 0 ? "새 조합 탐색" : string.Join(" · ", parts);
        }

        // 원통 좌표의 경로를 표식마다 회전 복제한다. 반지름과 높이, 면의 반폭은 기획서 radius에 상대적이다.
        static float[][] ReadGesture(JObject g)
        {
            foreach (var prop in g.Properties())
                if (!new[]{"name","setup","payoff","residue","knots","reverse"}.Contains(prop.Name))
                    throw new RecipeError("gesture."+prop.Name,"모르는 전개 항목이다");
            if (g["reverse"]!=null && g["reverse"].Type!=JTokenType.Boolean)
                throw new RecipeError("gesture.reverse","참 또는 거짓이 필요하다");
            if (!(g["knots"] is JArray knots) || knots.Count<2 || knots.Count>48)
                throw new RecipeError("gesture.knots","전개 경로를 2~48개 점으로 적는다");
            var path=new List<float[]>();
            for (int i=0;i<knots.Count;i++)
            {
                string key=$"gesture.knots[{i}]";
                if (!(knots[i] is JArray p) || p.Count!=4)
                    throw new RecipeError(key,"[반지름, 높이, 회전각(도), 반폭]이 필요하다");
                var v=new[]{ Number(p[0],key,.02f,3), Number(p[1],key,0,4),
                    Number(p[2],key,-720,720), Number(p[3],key,0,1) };
                if (i==0 && (v[1]!=0 || v[2]!=0))
                    throw new RecipeError(key,"첫 점은 자국에서 출발하므로 높이와 회전각을 0으로 적는다");
                if (i>0)
                {
                    var prev=path.Last();
                    if (Mathf.Abs(v[0]-prev[0])+Mathf.Abs(v[1]-prev[1])+.001f*Mathf.Abs(v[2]-prev[2])<.005f)
                        throw new RecipeError(key,"앞 점에서 더 떨어진 위치를 쓴다");
                }
                path.Add(v);
            }
            return path.ToArray();
        }

        public static List<Idea> Plan(JObject brief)
        {
            if (brief == null) throw new RecipeError("brief", "연출 요구를 객체로 적는다");
            string[] keys = { "scene", "intent", "seed", "radius", "marks", "light", "edge", "projectile", "replace", "cues", "shape", "rule", "symbol", "gesture", "count" };
            foreach (var p in brief.Properties())
                if (!keys.Contains(p.Name)) throw new RecipeError(p.Name, "모르는 연출 항목이다");
            string intent = Text(brief,"intent");
            int seed = Integer(brief,"seed",1,0,1000000);
            int marks = Integer(brief,"marks",5,3,9);
            float radius = brief["radius"] == null ? 1.45f : Number(brief["radius"],"radius",.35f,5f);
            var light = Color(brief,"light",.3f,.87f,1f);
            var edge = Color(brief,"edge",.36f,.2f,1f);
            var symbols = Library().ToList();
            if (brief["symbol"] != null)
            {
                if (!(brief["symbol"] is JObject sym)) throw new RecipeError("symbol", "선의 이름과 좌표를 객체로 적는다");
                foreach (var prop in sym.Properties())
                    if (prop.Name != "name" && prop.Name != "points") throw new RecipeError("symbol." + prop.Name,"name, points만 쓸 수 있다");
                if (!(sym["points"] is JArray points) || points.Count < 2 || points.Count > 96)
                    throw new RecipeError("symbol.points","직접 그릴 선의 좌표를 2~96개 적는다");
                var line = new List<float[]>();
                foreach (var pair in points)
                {
                    if (!(pair is JArray xy) || xy.Count != 2) throw new RecipeError("symbol.points","점마다 [가로, 세로] 두 값이 필요하다");
                    float x = Number(xy[0],"symbol.points",-2,2), y = Number(xy[1],"symbol.points",-2,2);
                    if (line.Count > 0 && Mathf.Abs(x-line.Last()[0])+Mathf.Abs(y-line.Last()[1]) < .001f)
                        throw new RecipeError("symbol.points","같은 점을 연달아 쓸 수 없다");
                    line.Add(new[] { x, y });
                }
                symbols.Add(new Shape { id="custom", name=Text(sym,"name", path: "symbol.name"), words="", path=line.ToArray() });
            }
            string shape = Text(brief,"shape",brief["symbol"] != null ? "custom" : "*"), rule = Text(brief,"rule","*");
            if (shape != "*") symbols.RemoveAll(s => s.id != shape);
            if (symbols.Count == 0) throw new RecipeError("shape","모르는 모양이다");
            var rules = Rules.Where(r => rule == "*" || rule == r.id).ToList();
            float[][] gesture=null;
            bool reverse=false;
            if (brief["gesture"]!=null)
            {
                if (!(brief["gesture"] is JObject g)) throw new RecipeError("gesture","직접 만든 전개를 객체로 적는다");
                if (rule!="*" && rule!="gesture") throw new RecipeError("rule","직접 만든 전개와 기본 전개를 동시에 지정할 수 없다");
                gesture=ReadGesture(g);
                reverse=(bool?)g["reverse"]??false;
                string Read(string k) => Text(g,k,path:"gesture."+k);
                rules=new List<Rule> { new Rule { id="gesture", words="", name=Read("name"), setup=Read("setup"),
                    payoff=Read("payoff"), residue=Read("residue") } };
            }
            if (rules.Count == 0) throw new RecipeError("rule","모르는 전개 방식이다");
            int max = Math.Max(symbols.Count, rules.Count);
            int n = Integer(brief,"count",Math.Min(3,max),1,Math.Min(4,max));
            var random = new System.Random(seed);
            var shortWords = ShortWords(intent);
            string[] Matches(string words) => words.Split(' ').Where(w => w.Length == 1 ? shortWords.Contains(w[0]) : w.Length > 1 && intent.Contains(w)).Distinct().ToArray();
            var byShape = symbols.ToDictionary(s => s.id, s => Matches(s.words));
            var byRule = rules.ToDictionary(r => r.id, r => Matches(r.words));
            var ranked = (from s in symbols from r in rules
                let weight = byShape[s.id].Sum(w => w.Length) + byRule[r.id].Sum(w => w.Length) + random.NextDouble()
                orderby weight descending select new { s,r }).ToList();
            var result = new List<Idea>();
            while (result.Count < n)
            {
                // 먼저 서로 다른 연출 원리와 윤곽을 확보한다. 한쪽이 고정되면 나머지 축만 바꾼다.
                var pick = ranked.First(x => (result.Count >= symbols.Count || !result.Any(i => i.shape == x.s.id)) &&
                                             (result.Count >= rules.Count || !result.Any(i => i.rule == x.r.id)));
                var s = pick.s; var r = pick.r;
                var idea = new Idea
                {
                    id = s.id + "_" + r.id, name = s.name + " · " + r.name, shape = s.id, rule = r.id, seed = seed,
                    premise = intent, setup = r.setup, payoff = r.payoff, residue = r.residue,
                    match = Reasons(byShape[s.id], byRule[r.id]),
                    marks = marks, radius = radius, turn = (float)(random.NextDouble()-.5)*.44f,
                    gesture = gesture?.Select(p=>p.ToArray()).ToArray(), reverse=reverse,
                    path = s.path.Select(point => point.ToArray()).ToArray(), light = light.ToArray(), edge = edge.ToArray()
                };
                result.Add(idea);
            }
            return result;
        }
    }
}
