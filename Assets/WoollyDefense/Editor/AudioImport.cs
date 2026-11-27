using UnityEditor;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    /// <summary>Resources/Audio 임포트 설정 — 배경음(Bgm_*)은 스트리밍 · Vorbis, 효과음은 메모리에 풀어 둠 (ADPCM).</summary>
    public class WoollyAudioPostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 1;

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/WoollyDefense/Resources/Audio/")) return;
            var ai = (AudioImporter)assetImporter;
            bool bgm = System.IO.Path.GetFileName(assetPath).StartsWith("Bgm_");
            ai.forceToMono = true;
            ai.loadInBackground = bgm;
            var s = ai.defaultSampleSettings;
            if (bgm)
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.5f;
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.ADPCM;
            }
            s.preloadAudioData = !bgm;
            ai.defaultSampleSettings = s;
        }
    }
}
