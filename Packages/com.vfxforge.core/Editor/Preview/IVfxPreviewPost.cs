using UnityEngine;

namespace VfxForge.Editor
{
    /// 게임이 미리보기 카메라에 자기 후처리(예: 수묵 패스)를 붙일 때 쓴다. 설정 previewPost에 형식 이름을 적는다.
    public interface IVfxPreviewPost
    {
        void Begin(Camera cam);
        void End();
    }
}
