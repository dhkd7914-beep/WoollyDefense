using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// spec → PNG 에셋. 이름에 spec 해시가 들어가 같은 spec은 한 번만 만든다.
    /// {"file": "Assets/..png"}이면 만들지 않고 그 에셋(Blender·Substance 등 바깥 도구 결과)을 쓴다.
    public static class TextureCache
    {
        public static Texture2D Get(JObject spec, Profile p)
        {
            // 모습 칸({"look": 칸})이 남았으면 모습 없이 구운 것이다(원형을 그대로 vfx try). else가 있으면 그것을 쓴다.
            if (spec["look"] != null)
            {
                if (spec["else"] is JObject alt) return Get(alt, p);
                throw new RecipeError("texture.look", $"'{spec["look"]}'은 모습(look) 텍스처 칸인데 모습 없이 구웠다 → 세트·--look으로 굽거나 \"else\": {{\"file\" 또는 \"gen\"}}을 단다");
            }
            if (spec["file"] != null)
            {
                var file = spec["file"].Type == JTokenType.String ? (string)spec["file"] : throw new RecipeError("texture.file", "에셋 경로 글자여야 한다");
                return AssetDatabase.LoadAssetAtPath<Texture2D>(file) ?? throw new RecipeError("texture.file", $"'{file}' 텍스처 파일이 없다");
            }
            string gen = spec["gen"]?.Type == JTokenType.String ? (string)spec["gen"] : null;
            string path = $"{p.textures.TrimEnd('/')}/tex_{gen}_{Hash8(spec)}.png";
            if (File.Exists(path))
            {
                var have = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (have != null) return have;
                Import(path, gen);
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            var pixels = TextureGen.Generate(spec, out int w, out int h);
            EnsureFolder(p.textures.TrimEnd('/'));
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false);
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(tex); }
            Import(path, gen);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static string Hash8(JObject spec)
        {
            var norm = Normalize(spec).ToString(Formatting.None);
            using (var sha = SHA1.Create())
            {
                var b = sha.ComputeHash(Encoding.UTF8.GetBytes(norm));
                return string.Concat(b.Take(4).Select(x => x.ToString("x2")));
            }
        }

        /// 키 순서를 정렬해 같은 뜻이면 같은 글자가 되게 한다.
        public static JToken Normalize(JToken t)
        {
            if (t is JObject o) return new JObject(o.Properties().OrderBy(x => x.Name, System.StringComparer.Ordinal).Select(x => new JProperty(x.Name, Normalize(x.Value))));
            if (t is JArray a) return new JArray(a.Select(Normalize));
            return t.DeepClone();
        }

        static void Import(string path, string gen)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureGen.Tiles(gen) ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }

        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parts = folder.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    // 디스크에만 있는 폴더(예: 굽기가 System.IO로 먼저 만든 것)는 들여온다. CreateFolder는 "이름 1"을 새로 만든다
                    if (Directory.Exists(Path.Combine(Forge.ProjectRoot, next))) AssetDatabase.ImportAsset(next, ImportAssetOptions.ForceSynchronousImport);
                    if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }
    }
}
