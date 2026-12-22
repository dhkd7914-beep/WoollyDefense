using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor
{
    // Export actual runtime assets for a single array, never the shot stage or an entire Assets folder.
    public static class ArrayExport
    {
        public static void Run()
        {
            string[] args=Environment.GetCommandLineArgs();
            string Need(string key)
            {
                int i=Array.IndexOf(args,key);
                if(i<0 || i+1>=args.Length) throw new ArgumentException(key);
                return args[i+1];
            }
            string id=Need("-arrayName"), folder=Path.GetFullPath(Need("-arrayOut"));
            if (!Regex.IsMatch(id,@"\A[A-Za-z][A-Za-z0-9_]{0,38}\z")) throw new ArgumentException("arrayName");
            if(Directory.Exists(folder)) throw new IOException("Choose a fresh export directory.");
            ArrayBuild.Build();
            AssetDatabase.SaveAssets();
            string path=ArrayBuild.Folder+id+".prefab";
            var source=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var motion=source ? source.GetComponent<VfxArrayMotion>() : null;
            if(!motion) throw new InvalidDataException(path);
            var files=AssetDatabase.GetDependencies(path,true).Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal))
                .Distinct().OrderBy(p=>p,StringComparer.Ordinal).ToArray();
            foreach (string f in files)
            {
                bool owned=f.StartsWith(ArrayBuild.Folder+id,StringComparison.Ordinal) &&
                    new[]{".prefab",".mat",".asset"}.Contains(Path.GetExtension(f));
                bool texture=f.StartsWith("Assets/VfxForge/Art/IlluGen/",StringComparison.Ordinal) && f.EndsWith(".png");
                if(!owned && !texture) throw new InvalidDataException("Unexpected external asset: "+f);
            }
            if(!files.Contains(path)) throw new InvalidDataException("Root missing");
            var renderer=source.GetComponentsInChildren<MeshRenderer>(true);
            var meshes=renderer.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).ToArray();
            if(renderer.Length==0 || renderer.Any(r=>!r.sharedMaterial || !r.sharedMaterial.shader.isSupported)
                || meshes.Any(m=>!m)) throw new InvalidDataException(path);
            Directory.CreateDirectory(folder);
            string pack=Path.Combine(folder,id+".unitypackage");
            AssetDatabase.ExportPackage(files,pack,ExportPackageOptions.Default);
            int maxVisible=0;
            long maxTriangles=0;
            var clone=UnityEngine.Object.Instantiate(source);
            try
            {
                var pose=clone.GetComponent<VfxArrayMotion>();
                var items=clone.GetComponentsInChildren<MeshRenderer>(true);
                for(int i=0;i<Mathf.CeilToInt(motion.life*60);++i)
                {
                    pose.Sample(i/60f);
                    var enabled=items.Where(r=>r.enabled && r.gameObject.activeInHierarchy).ToArray();
                    maxVisible=Math.Max(maxVisible,enabled.Length);
                    maxTriangles=Math.Max(maxTriangles,enabled.Sum(r=>(long)r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0))/3);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(clone); }
            var result=new {
                schema=1, id, prefab=path, motion.life, unity=Application.unityVersion, pipeline="Universal 17.3.0",
                packageHash=ShotDependencies.FileHash(pack), requiredRuntime="com.vfxforge.core",
                assets=files.Select(f=>new {path=f,guid=AssetDatabase.AssetPathToGUID(f),sha256=ShotDependencies.FileHash(f)}),
                totalRenderers=renderer.Length, uniqueMeshes=meshes.Distinct().Count(), uniqueMaterials=renderer.Select(x=>x.sharedMaterial).Distinct().Count(),
                vertices=meshes.Sum(m=>m.vertexCount), triangles=meshes.Sum(m=>(long)m.GetIndexCount(0))/3,
                sampleRate=60, peakEnabledRenderers=maxVisible, peakEnabledTriangles=maxTriangles
            };
            File.WriteAllText(Path.Combine(folder,"export.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
        }
    }
}
