using UnityEngine;

namespace VfxForge
{
    /// 구운 재질·메시를 담는 그릇(<이름>_parts.asset). 프리팹이 이 안의 부품을 가리킨다.
    public class VfxForgeParts : ScriptableObject
    {
        public string recipe, variant;
    }
}
