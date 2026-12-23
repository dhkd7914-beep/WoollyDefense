using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 프로필 art 폴더(기본 Assets/VfxForge/Art/)에 들어오는 바깥 재료(Blender FBX·PNG)의 가져오기 설정.
    /// 텍스처는 데이터(선형)로, 플립북(T_*_6x6 같은 이름)은 가장자리 반복을 끈다. 메시는 파티클용으로 읽기 가능하게.
    public class FxImport : AssetPostprocessor
    {
        static string cachedRoot;
        static DateTime cachedAt;

        /// 프로필이 바뀌었을 때만 다시 읽는다. 프로필이 깨져 있으면 기본 폴더.
        internal static string Root
        {
            get
            {
                var path = Path.Combine(Forge.ProjectRoot, ProfileLoader.RelPath);
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (cachedRoot == null || stamp != cachedAt)
                {
                    string art = new Profile().art;
                    try { art = ProfileLoader.Load(Forge.ProjectRoot, new List<string>()).art; } catch (Exception) { }
                    cachedRoot = art.TrimEnd('/') + "/";
                    cachedAt = stamp;
                }
                return cachedRoot;
            }
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root)) return;
            var t = (TextureImporter)assetImporter;
            t.textureType = TextureImporterType.Default;
            t.sRGBTexture = false;
            t.alphaSource = TextureImporterAlphaSource.FromInput;
            t.alphaIsTransparency = true;
            // 2의 거듭제곱이 아닌 그림은 밉맵이 있으면 압축되지 않아 설치 용량이 크게 늘어난다.
            t.mipmapEnabled = false;
            t.textureCompression = TextureImporterCompression.CompressedHQ;
            bool sheet = Regex.IsMatch(Path.GetFileNameWithoutExtension(assetPath), @"_\d+x\d+$");
            t.wrapMode = sheet ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            // 줄어든 크기가 4의 배수가 아니면(2304×1920 → 2048×1707) 압축되지 않으므로 원본 크기를 지킨다.
            t.maxTextureSize = 4096;
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Root)) return;
            var m = (ModelImporter)assetImporter;
            m.materialImportMode = ModelImporterMaterialImportMode.None;
            m.isReadable = true;
            m.importAnimation = false;
            m.importCameras = false;
            m.importLights = false;
            m.bakeAxisConversion = true;
            m.meshCompression = ModelImporterMeshCompression.Off;
            m.importNormals = ModelImporterNormals.Import;
            m.importTangents = ModelImporterTangents.None;
            m.globalScale = 1f;
            m.useFileScale = true;
        }

        /// 메시마다 u=0 끝·u=1 끝·볼록한 쪽·컵 높이를 적는다(호 규칙 확인용).
        public static string Probe(string path)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var mesh in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>())
            {
                var v = mesh.vertices; var uv = mesh.uv;
                int u0 = 0, u1 = 0, mid = 0, outer = 0;
                for (int i = 0; i < v.Length; i++)
                {
                    if (uv[i].x < uv[u0].x || (uv[i].x == uv[u0].x && uv[i].y < uv[u0].y)) u0 = i;
                    if (uv[i].x > uv[u1].x || (uv[i].x == uv[u1].x && uv[i].y < uv[u1].y)) u1 = i;
                    if (Mathf.Abs(uv[i].x - 0.5f) + Mathf.Abs(uv[i].y) < Mathf.Abs(uv[mid].x - 0.5f) + Mathf.Abs(uv[mid].y)) mid = i;
                    if (Mathf.Abs(uv[i].x - 0.5f) + Mathf.Abs(uv[i].y - 1f) < Mathf.Abs(uv[outer].x - 0.5f) + Mathf.Abs(uv[outer].y - 1f)) outer = i;
                }
                sb.Append($"{mesh.name}: n={v.Length} readable={mesh.isReadable} u0={v[u0]} u1={v[u1]} midInner={v[mid]} midOuter={v[outer]} bounds={mesh.bounds}\n");
            }
            return sb.ToString();
        }
    }
}
