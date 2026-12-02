using UnityEditor;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    /// <summary>Stream stereo music and preload short mono Foley at its authored gain.</summary>
    public class WoollyAudioPostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 2;

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/WoollyDefense/Resources/Audio/")) return;
            var ai = (AudioImporter)assetImporter;
            bool bgm = System.IO.Path.GetFileName(assetPath).StartsWith("Bgm_");
            ai.forceToMono = false;
            ai.loadInBackground = bgm;
            var s = ai.defaultSampleSettings;
            if (bgm)
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.62f;
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.PCM;
            }
            s.preloadAudioData = !bgm;
            ai.defaultSampleSettings = s;
        }
    }
}
