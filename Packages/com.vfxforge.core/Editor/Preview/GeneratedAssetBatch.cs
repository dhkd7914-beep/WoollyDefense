using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    // Asset labels are written to the .meta, so signing the body cannot recursively invalidate it.
    // Call only for generated mesh, material and prefab assets under the workbench's own Art path.
    internal sealed class GeneratedAssetBatch : IDisposable
    {
        const string Stamp = "VfxForge-SHA256-";
        readonly string owner;
        readonly Dictionary<string, byte[]> original = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string[]> tags = new Dictionary<string, string[]>();
        bool committed;

        public GeneratedAssetBatch(string label)
        {
            owner = label;
        }

        static string Signature(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return Stamp + BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }

        void Begin<T>(string path) where T : Object
        {
            if (committed || original.ContainsKey(path) ||
                !path.StartsWith("Assets/VfxForge/Art/",StringComparison.Ordinal) || path.Contains("..") || path.Contains("\\"))
                throw new InvalidOperationException("Invalid generated asset path: "+path);
            var item = AssetDatabase.LoadMainAssetAtPath(path);
            if (!item && !File.Exists(path) && !File.Exists(path+".meta") &&
                string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
            {
                original.Add(path, null);
                tags.Add(path, Array.Empty<string>());
                return;
            }
            if (!(item is T) || EditorUtility.IsDirty(item) || !File.Exists(path))
                throw new InvalidOperationException("Unrelated or unsaved asset: "+path);
            var labels = AssetDatabase.GetLabels(item);
            var bytes = File.ReadAllBytes(path);
            if (!labels.Contains(owner) || !labels.Contains(Signature(bytes)))
                throw new InvalidOperationException("Modified or unowned asset: "+path);
            original.Add(path, bytes);
            tags.Add(path, labels);
        }

        public T Save<T>(T asset, string path) where T:Object
        {
            Begin<T>(path);
            return DuelStage.Save(asset,path,owner);
        }

        public void Prefab(GameObject root, string folder)
        {
            Begin<GameObject>(folder+root.name+".prefab");
            DuelStage.Prefab(root,folder,owner);
        }

        public void Commit()
        {
            foreach (var path in original.Keys)
            {
                var o = AssetDatabase.LoadMainAssetAtPath(path);
                if (!o) throw new InvalidOperationException("No asset at "+path);
                AssetDatabase.SaveAssetIfDirty(o);
                var labels = tags[path].Where(l => !l.StartsWith(Stamp,StringComparison.Ordinal)).ToList();
                if (!labels.Contains(owner)) labels.Add(owner);
                labels.Add(Signature(File.ReadAllBytes(path)));
                AssetDatabase.SetLabels(o,labels.ToArray());
            }
            committed = true;
        }

        public void Dispose()
        {
            if (committed) return;
            foreach (var pair in original.Reverse())
            {
                if (pair.Value==null)
                {
                    // Only files absent before this call qualify as new.
                    var created=AssetDatabase.LoadMainAssetAtPath(pair.Key);
                    if (created && AssetDatabase.GetLabels(created).Contains(owner)) AssetDatabase.DeleteAsset(pair.Key);
                    continue;
                }
                File.WriteAllBytes(pair.Key,pair.Value);
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.SetLabels(AssetDatabase.LoadMainAssetAtPath(pair.Key),tags[pair.Key]);
            }
        }
    }
}
