using System;
using UnityEngine;

namespace VfxForge
{
    [Serializable]
    public struct JudgeInfo
    {
        public string shape;
        public float start, end, angle, length;
        public bool flies;
    }

    [Serializable]
    public class LayerInfo
    {
        public string name, kind;
        public Anchor anchor;
        public LayerTiming timing;
        /// trail 겹의 꼬리 길이(초). 0이면 꼬리 없음. 수명이 바뀌어도(날기) 꼬리 길이를 지키려고 둔다.
        public float trailSeconds;
        /// 겹 color의 alpha 점들(수명 0~1, 알파). 한 값이면 비어 있다(시작 색에 곱함). 때를 다시 맞출 때(날기·베기) 같이 곱한다.
        public Vector2[] alpha = new Vector2[0];
        /// 호 겹이면 true. 동작 베기로 띄울 때 휩쓸기 시간을 베기 길이로 바꾼다.
        public bool arc;
        /// mesh "swing" 호 겹: 띄울 때 렌더러 메시를 이 베기의 띠 메시(SwingBand)로 바꾼다.
        public bool swingMesh;
        /// burst from "swing" 겹: 띄울 때 모양(shape) 메시를 이 베기의 띠 메시로 바꾼다(띠에서 가루가 떨어진다). 띠 구간은 band.
        public bool swingShape;
        /// 호 재질의 휩쓸기를 쓰는지(params.sweep).
        public bool sweepOn = true;
        /// 띠 구간(0 칼자루 ~ 1 칼끝), 끝 좁히기, 바깥 휨.
        public Vector2 band = new Vector2(0f, 1f);
        public float taper, cup;
        /// 구운 시간표(베기마다 Retime이 timing을 바꾸기 전 값). 풀에서 다시 쓸 때 앞 베기 값이 쌓이지 않게 여기서 다시 잰다.
        [NonSerialized] public bool retimed;
        [NonSerialized] public LayerTiming baked;
    }

    /// 조립표로 구운 프리팹 뿌리에 붙는 정보. 겹 GameObject는 묶음(Origin/Projectile/Landing) 아래 겹 이름으로 있다.
    public class VfxForgeInfo : MonoBehaviour
    {
        public string recipe, variant, hash;
        public JudgeInfo judge;
        public float vanishTolerance = 0.3f;
        public LayerInfo[] layers = new LayerInfo[0];
    }

    public struct VfxFlight
    {
        public float speed, seconds, endScale, arcHeight;
        public string ease;
        public static VfxFlight None => new VfxFlight { endScale = 1f };
    }
}
