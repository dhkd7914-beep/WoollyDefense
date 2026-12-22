using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 겹 종류 표시. 게임 쪽 Editor 어셈블리에서 같은 id로 붙이면 기본 종류를 덮는다.
    [AttributeUsage(AttributeTargets.Class)]
    public class VfxLayerKindAttribute : Attribute
    {
        public string Id { get; }
        public VfxLayerKindAttribute(string id) { Id = id; }
    }

    /// 겹 하나를 ParticleSystem으로 만든다. 공통 설정(때·색·씨앗·위치)은 굽기가 먼저 해 둔다.
    public interface IVfxLayerKind
    {
        IReadOnlyList<ParamDoc> Params { get; }
        void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps);
    }

    /// 호 종류가 적는 베기용 정보. 굽기가 LayerInfo로 옮긴다.
    public class SwingLayer
    {
        public bool swingMesh, sweepOn = true;
        public Vector2 band = new Vector2(0f, 1f);
        public float taper, cup;
    }

    public class BuildContext
    {
        /// 호 겹이면 종류가 채운다(없으면 호가 아니다).
        public SwingLayer swing;
        public Profile profile;
        public int seed, index;
        public LayerTiming timing;
        /// 겹 color의 alpha 점들(수명 0~1, 알파). 한 값이면 비어 있다. 종류가 Envelope.Apply를 다시 부르면 넘긴다.
        public Vector2[] alpha = new Vector2[0];
        public Func<JObject, Texture2D> texture;
        public Action<UnityEngine.Object> addPart;
        /// trail 종류가 꼬리 길이(초)를 적는다. 굽기가 LayerInfo로 옮긴다.
        public float trailSeconds;
        /// burst from "swing"이면 종류가 띠 구간을 적는다(띄울 때 모양 메시를 이 베기의 띠로 바꾼다). 굽기가 LayerInfo로 옮긴다.
        public Vector2? shedBand;

        /// 재질 만들기: 겹의 material(없으면 기본 프리셋) + 텍스처(겹의 texture, 없으면 기본 spec) + 공통 params.
        public Material Material(LayerSpec layer, JObject pr, string defaultPreset, JObject defaultTexture)
        {
            var preset = layer.material ?? defaultPreset;
            var m = MaterialFactory.Create(preset, profile);
            m.name = layer.name + "_" + preset;
            addPart(m); // 만든 즉시 맡긴다: 아래 텍스처 읽기가 실패해도 굽기가 치운다
            var spec = layer.texture ?? defaultTexture;
            var baseTex = spec != null ? texture(spec) : null;
            Texture2D erodeTex = null;
            if (ParamDoc.B(pr, "erode"))
                erodeTex = texture(pr["erodeTexture"] as JObject ?? new JObject { ["gen"] = "fbm", ["scale"] = 4, ["octaves"] = 4, ["seed"] = seed + index });
            MaterialFactory.ApplyLayer(m, new LayerSpec { name = layer.name, @params = pr }, baseTex, erodeTex);
            return m;
        }
    }
}
