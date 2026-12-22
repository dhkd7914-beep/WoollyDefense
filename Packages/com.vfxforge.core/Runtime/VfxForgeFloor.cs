using UnityEngine;

namespace VfxForge
{
    /// 파편이 튀는 바닥 판 표시(burst·crystal 겹의 floor). VfxForgePlayer가 띄울 때와 매 장 이 판을
    /// 이펙트 아래 세계 바닥 높이에 수평으로 둔다: 아래로 쏜 광선이 맞는 곳, 없으면 y=0(이펙트가 0보다 낮으면 이펙트 높이).
    [DisallowMultipleComponent]
    public class VfxForgeFloor : MonoBehaviour
    {
    }
}
