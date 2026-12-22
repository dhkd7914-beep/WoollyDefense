using System;
using System.Runtime.InteropServices;
using UnityEngine.LowLevel;

namespace VfxForge.Editor.Seq
{
    /// VFX Graph(VisualEffect)는 Simulate로 쌓은 걸음을 플레이어 루프의 PostLateUpdate.VFXUpdate에서야 계산한다.
    /// 찍기는 에디터 박자 없이 한 번에 돌아서 그 단계를 손으로 부른다(12-10 시험: 박자를 기다리는 길과 같은 그림, 빈 장 없음).
    /// 부를 때마다 그 뒤에 꼭 한 번 그려야 한다. 그리지 않고 또 부르면 이펙트가 '어느 카메라도 안 봤다'로 컬링돼 그 장에 안 그려진다.
    public static class VfxGraphTick
    {
        delegate void Native();
        static Native update;
        static bool looked;

        /// 쌓인 걸음을 지금 계산한다. 이 유니티의 플레이어 루프에서 VFXUpdate 단계를 못 찾으면 false.
        public static bool Run()
        {
            if (!looked) { looked = true; update = Find(PlayerLoop.GetCurrentPlayerLoop()); }
            if (update == null) return false;
            update();
            return true;
        }

        static Native Find(PlayerLoopSystem s)
        {
            if (s.type == typeof(UnityEngine.PlayerLoop.PostLateUpdate.VFXUpdate))
            {
                // updateFunction은 엔진 함수 주소를 담은 칸의 주소다
                var fn = s.updateFunction == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s.updateFunction);
                return fn == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<Native>(fn);
            }
            if (s.subSystemList != null)
                foreach (var c in s.subSystemList) { var f = Find(c); if (f != null) return f; }
            return null;
        }
    }
}
