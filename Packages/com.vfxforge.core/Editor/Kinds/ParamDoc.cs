using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor
{
    /// 겹 params 한 항목의 설명. `vfx kinds`가 이걸 그대로 보여 주고, 검사가 모르는 이름을 잡는다.
    public class ParamDoc
    {
        public string name, type, meaning;
        public object def;

        public ParamDoc(string name, string type, object def, string meaning)
        {
            this.name = name; this.type = type; this.def = def; this.meaning = meaning;
        }

        /// 종류 고유 항목 + 모든 종류 공통 항목(좌표계·침식·흐름·부드러운 닿기·당기기·밝기·플립북·왜곡).
        public static List<ParamDoc> With(IEnumerable<ParamDoc> own, string space = "local", bool erode = false)
        {
            var list = own.ToList();
            list.AddRange(new[]
            {
                new ParamDoc("space", "string", space, "파티클 좌표계. local: 이펙트를 따라 움직임, world: 뿌려진 자리에 남음"),
                new ParamDoc("erode", "bool", erode, "사라질 때(fade) 잡음 모양으로 갉아먹듯 지운다"),
                new ParamDoc("erodeSoft", "number", 0.15f, "침식 가장자리 부드러움(0.001~1)"),
                new ParamDoc("erodeTiling", "number", 1f, "침식 잡음 반복 수"),
                new ParamDoc("erodeTexture", "texture", null, "침식 잡음 텍스처 spec(없으면 fbm)"),
                new ParamDoc("scroll", "vec2", null, "텍스처 흐름 속도 [x, y](초당 UV)"),
                new ParamDoc("soft", "number", 0f, "땅·물체와 닿는 곳을 이 거리(m)만큼 부드럽게. 0이면 끔"),
                new ParamDoc("camPush", "number", 0f, "카메라 쪽으로 당기는 거리(m). 땅에 잘릴 때 쓴다"),
                new ParamDoc("intensity", "number", 1f, "밝기 배수(1보다 크면 HDR)"),
                new ParamDoc("flipbook", "vec2", null, "텍스처가 [가로 칸, 세로 칸] 그림판이면 수명 동안 한 번 넘긴다(연기·불 시퀀스)"),
                new ParamDoc("flipbookEnd", "number", 1f, "flipbook을 수명의 이 비율에서 끝내고 마지막 장에 멈춘다(처음 빠르고 점점 느리게). 구르다 바닥에 멎는 돌조각(floor와 함께)"),
                new ParamDoc("flipbookRandom", "string", "none", "start: 조각마다 다른 장에서 시작해 한 바퀴(불꽃·번개가 한 박자로 깜빡이지 않게) | still: 조각마다 한 장을 골라 멈춰 둔다(모양이 여럿인 파편 그림판). none이면 모두 첫 장부터"),
                new ParamDoc("distort", "number", 0.03f, "distort 재질의 화면 밀기 세기(화면 UV). 음수면 안쪽으로 당긴다"),
            });
            return list;
        }

        /// 기본값 위에 조립표 값을 덮은 params.
        public static JObject Effective(IReadOnlyList<ParamDoc> docs, JObject given)
        {
            var o = new JObject();
            foreach (var d in docs) if (d.def != null) o[d.name] = JToken.FromObject(d.def);
            if (given != null) foreach (var p in given.Properties()) o[p.Name] = p.Value.DeepClone();
            return o;
        }

        public static float F(JObject pr, string key) => RecipeLoader.Num(pr[key], "params." + key, 0f);
        public static bool B(JObject pr, string key) => MaterialFactory.Bool(pr, key, false);
        public static string S(JObject pr, string key, string def) =>
            pr[key] == null ? def : pr[key].Type == JTokenType.String ? (string)pr[key] : throw new RecipeError("params." + key, "글자여야 한다");
    }
}
