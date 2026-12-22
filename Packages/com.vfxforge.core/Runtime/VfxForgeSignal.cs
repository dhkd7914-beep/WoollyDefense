using UnityEngine;

namespace VfxForge
{
    /// 입자계가 기다리는 신호(VfxForgePlayer.Signal). 겹 GameObject나 그 자식(결정 겹의 결정·조각)에 붙는다.
    /// on: 그 신호 때 시작한다(겹 start 지연은 신호부터 센다). until: 그 신호 때 지운다.
    /// untilDelay > 0이면 바로 지우지 않고 그 초 동안 렌더러 _CrackGrow를 0→1로 올린 뒤 지운다(얼음 금 자람 → 깨짐).
    [DisallowMultipleComponent]
    public class VfxForgeSignal : MonoBehaviour
    {
        // crackOn이 있으면 untilDelay는 균열이 자라는 시간이다. until을 받을 때까지 깨지지 않는다.
        public string on, until, crackOn;
        public float untilDelay;
    }
}
