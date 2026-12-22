using UnityEngine;

namespace VfxForge
{
    /// 동작 하나의 사건 기록. `vfx motion`이 Assets/VfxForge/Motions/&lt;rig&gt;/&lt;동작&gt;.asset로 굽는다.
    public class VfxMotionTrack : ScriptableObject
    {
        /// clip: 기록 이름(FBX 파일 이름, 여러 동작이면 동작 이름). clipName: AnimationClip 이름(Animator가 알려 주는 이름).
        public string rig, clip, clipName;
        public float length;
        public bool loop;
        public VfxMotionEvent[] events = new VfxMotionEvent[0];
        /// 구운 클립(이름이 같은 클립이 여럿이어도 이것으로 찾는다). 비면 clipName으로.
        public AnimationClip source;
        /// 구울 때의 캐릭터 설정·클립 해시. 다르면 기록이 낡은 것.
        public string rigHash, clipHash;
        /// 손으로 적은 사건(Motions/<rig>/_events.json)의 이 클립 몫. 바뀌면 다시 굽는다.
        public string manualHash = "";
    }
}
