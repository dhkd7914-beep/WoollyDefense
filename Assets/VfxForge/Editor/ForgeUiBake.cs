using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json.Linq;
using WoollyDefense.UI;
using VfxForge;
using VfxForge.Editor;

namespace WoollyDefense.EditorTools
{
    // 월드용 파티클의 순서와 UI의 순서는 별개다. 단일 flash 레시피의 겹과 프레임을 uGUI용으로 옮긴다.
    public static class ForgeUiBake
    {
        [MenuItem("WoollyDefense/VFXForge/UI 효과 굽기")]
        public static void Run()
        {
            const string root = "Assets/WoollyDefense/Resources/";
            if (!AssetDatabase.IsValidFolder(root + "ForgeUi"))
                AssetDatabase.CreateFolder(root.TrimEnd('/'), "ForgeUi");
            int total = 0;
            foreach (UiCue cue in Enum.GetValues(typeof(UiCue)))
            {
                string key = "ui_" + cue.ToString().ToLowerInvariant();
                var recipe = RecipeLoader.Parse(File.ReadAllText("Assets/VfxForge/Recipes/" + key + ".json"));
                var layer = recipe.layers[0];
                if (recipe.name != key || recipe.layers.Count != 1 || layer.kind != "flash" || layer.material != "alpha")
                    throw new InvalidDataException(key);
                string art = (string)layer.texture["file"];
                var t = (TextureImporter)AssetImporter.GetAtPath(art);
                if (!t) throw new FileNotFoundException(art);
                if (t.mipmapEnabled || !t.alphaIsTransparency || t.wrapMode != TextureWrapMode.Clamp ||
                    t.filterMode != FilterMode.Bilinear || t.npotScale != TextureImporterNPOTScale.None ||
                    t.textureCompression != TextureImporterCompression.CompressedHQ)
                {
                    t.mipmapEnabled = false;
                    t.alphaIsTransparency = true;
                    t.filterMode = FilterMode.Bilinear;
                    t.wrapMode = TextureWrapMode.Clamp;
                    t.npotScale = TextureImporterNPOTScale.None;
                    t.textureCompression = TextureImporterCompression.CompressedHQ;
                    t.SaveAndReimport();
                }
                var result = JObject.FromObject(Forge.Build(key));
                if (result["prefab"] == null) throw new InvalidDataException(key + " " + result);
                var info = AssetDatabase.LoadAssetAtPath<GameObject>((string)result["prefab"]).GetComponent<VfxForgeInfo>();
                string path = root + ForgeUiClip.Key(cue) + ".asset";
                var clip = AssetDatabase.LoadAssetAtPath<ForgeUiClip>(path);
                bool fresh = clip == null;
                if (fresh) clip = ScriptableObject.CreateInstance<ForgeUiClip>();
                clip.sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(art);
                clip.columns = (int)layer.@params["flipbook"][0];
                clip.rows = (int)layer.@params["flipbook"][1];
                clip.timing = info.layers[0].timing;
                if (clip.Duration <= 0 || clip.sheet.width % clip.columns != 0 || clip.sheet.height % clip.rows != 0)
                    throw new InvalidDataException(key + " frame dimensions");
                if (fresh) AssetDatabase.CreateAsset(clip, path);
                else EditorUtility.SetDirty(clip);
                total++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("VFXForge UI baked " + total);
        }
    }
}
