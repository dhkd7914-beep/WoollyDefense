using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor
{
    /// Export baked, self-contained mesh effects. No recipe generation, map or combat scene.
    public static class ArtExport
    {
        const string Core = "Packages/com.vfxforge.core/";
        const string Art = "Assets/VfxForge/Art/";
        static readonly Regex Identifier = new Regex(@"\A[A-Za-z][A-Za-z0-9_-]{0,63}\z");
        static readonly Regex SourcePath = new Regex(@"\A(?:Runtime/(?:[A-Za-z0-9_-]+/)*[\w.-]+\.(?:cs|asmdef)|Shaders/(?:[A-Za-z0-9_-]+/)*[\w.-]+\.(?:shader|hlsl|cginc))\z");
        static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {".prefab",".mat",".asset",".png",".tga",".exr",".jpg",".jpeg",".fbx",".obj"};

        static void RequireArt(string p)
        {
            if (string.IsNullOrEmpty(p) || !p.StartsWith(Art,StringComparison.Ordinal) ||
                p.IndexOfAny(new[]{'\\',':'})>=0 || p.Split('/').Any(x=>x==".." || x=="." || x.Length==0) ||
                !Allowed.Contains(Path.GetExtension(p)))
                throw new InvalidDataException("Unexpected art dependency: "+p);
        }

        // Serialized Unity dependencies omit utility structs and static types used from C#.
        // Follow local type names, with an explicit runtime array for indirect bindings.
        static void ResolveCode(string root,SortedSet<string> files)
        {
            var byName=new Dictionary<string,List<string>>(StringComparer.Ordinal);
            var text=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string f in Directory.GetFiles(Path.Combine(root,"Runtime"),"*.cs",SearchOption.AllDirectories))
            {
                var path=f.Substring(root.Length).Replace('\\','/').TrimStart('/');
                var src=Regex.Replace(File.ReadAllText(f),@"//[^\n]*|/\*[\s\S]*?\*/"," ");
                text[path]=src;
                foreach(Match m in Regex.Matches(src,@"(?m)^[ \t]{0,4}(?:(?:public|internal|abstract|readonly|static|sealed|partial|unsafe)\s+)*(?:class|struct|enum|interface)\s+(\w+)"))
                {
                    var key=m.Groups[1].Value;
                    if(!byName.TryGetValue(key,out var items)) byName[key]=items=new List<string>();
                    items.Add(path);
                }
            }
            var todo=new Queue<string>(files.Where(x=>x.EndsWith(".cs",StringComparison.Ordinal)));
            while(todo.Count>0)
            {
                var path=todo.Dequeue();
                if(!text.TryGetValue(path,out var source)) throw new FileNotFoundException("Runtime",path);
                foreach(Match token in Regex.Matches(source,@"\b[A-Za-z_]\w*\b"))
                    if(byName.TryGetValue(token.Value,out var matches))
                        foreach(string needed in matches) if(files.Add(needed)) todo.Enqueue(needed);
            }
        }

        static long Triangles(Mesh m)
        {
            long result=0;
            for(int i=0;i<m.subMeshCount;i++) if(m.GetTopology(i)==MeshTopology.Triangles) result+=m.GetIndexCount(i)/3;
            return result;
        }

        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();
            string Need(string key)
            {
                int i=Array.IndexOf(args,key);
                if(i<0 || i+1>=args.Length) throw new ArgumentException(key);
                return Path.GetFullPath(args[i+1]);
            }
            var folder=Need("-artOut");
            var input=JArray.Parse(File.ReadAllText(Need("-artList")));
            if(input.Count==0 || Directory.Exists(folder) || File.Exists(folder)) throw new IOException("Supply a nonempty list and a fresh -artOut folder.");
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ArtExport).Assembly);
            if(package==null || package.name!="com.vfxforge.core") throw new InvalidOperationException("Install the VfxForge package.");
            var packageRoot=package.resolvedPath.TrimEnd('/','\\');
            var selection=new SortedSet<string>(StringComparer.Ordinal);
            var sources=new SortedSet<string>(StringComparer.Ordinal)
            {
                "Runtime/VfxForge.Runtime.asmdef","Runtime/VfxForgePool.cs","Runtime/VfxForgePlayer.cs",
                "Runtime/VfxArticulated.cs","Runtime/VfxPlayback.cs","Runtime/VfxForgeInfo.cs"
            };
            var rows=new List<object>();
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(JToken item in input)
            {
                string id=(string)item["id"], path=(string)item["prefab"];
                if(!Identifier.IsMatch(id??"") || !ids.Add(id)) throw new InvalidDataException("Invalid or repeated id: "+id);
                RequireArt(path);
                if(!path.EndsWith(".prefab",StringComparison.Ordinal)) throw new InvalidDataException(path);
                var go=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if(!go) throw new InvalidDataException("Bake the prefab before packing: "+path);
                var poses=go.GetComponentsInChildren<VfxArticulated>(true);
                if(poses.Length==0) throw new InvalidDataException("No VfxArticulated: "+path);
                float life=(float?)item["life"]??poses.Max(x=>x.DefaultLife);
                float poster=(float?)item["poster"]??life*.4f;
                if(!(life>0 && life<=120 && poster>0 && poster<life)) throw new InvalidDataException(id+": supply 0 < poster < life (seconds)");
                var files=AssetDatabase.GetDependencies(path,true);
                if(item["revision"]!=null)
                {
                    if(path!=FlowBuild.Folder+FlowBuild.ValidId(id)+"/"+id+".prefab" ||
                       !(item["assets"] is JObject expected) || !(item["pixels"] is JObject pixels) ||
                       !(item["shader"] is JObject shader) || pixels.Count==0 || shader.Count==0)
                        throw new InvalidDataException("Incomplete revision receipt for "+id);
                    var current=FlowInputs.Assets(id);
                    if(current.Any(kv=>(string)expected[kv.Key]!=kv.Value || kv.Value=="missing-or-unsaved"))
                        throw new InvalidDataException("Prefab, material or mesh differs from take "+id+" "+item["revision"]);
                    foreach(var tex in pixels.Properties())
                    {
                        RequireArt(tex.Name);
                        if(!files.Contains(tex.Name) || ShotDependencies.FileHash(tex.Name)!=(string)tex.Value)
                            throw new InvalidDataException("Texture differs from take "+id+" · "+tex.Name);
                    }
                    foreach(var prop in shader.Properties())
                    {
                        if(!SourcePath.IsMatch(prop.Name) || !prop.Name.StartsWith("Shaders/Flow",StringComparison.Ordinal)
                            || ShotDependencies.FileHash(Path.Combine(packageRoot,prop.Name))!=(string)prop.Value)
                            throw new InvalidDataException("Shader differs from take "+id+" · "+prop.Name);
                        sources.Add(prop.Name);
                    }
                }
                foreach(string f in files)
                {
                    if(f.StartsWith(Core,StringComparison.Ordinal))
                    {
                        var relative=f.Substring(Core.Length);
                        if(!SourcePath.IsMatch(relative))throw new InvalidDataException("Unsupported package dependency: "+f);
                        sources.Add(relative);
                    }
                    else if(f.StartsWith("Assets/",StringComparison.Ordinal))
                    {
                        RequireArt(f);
                        selection.Add(f);
                    }
                    else if(f.StartsWith("Packages/",StringComparison.Ordinal) && !f.StartsWith("Packages/com.unity.",StringComparison.Ordinal))
                        throw new InvalidDataException("External package: "+f);
                }
                if(!selection.Contains(path)) throw new InvalidDataException("Missing root "+path);
                if(item["runtime"]!=null)
                {
                    if(!(item["runtime"] is JArray extra)) throw new InvalidDataException("runtime must be an array");
                    foreach(string add in extra.Values<string>())
                    {
                        if(!SourcePath.IsMatch(add??""))throw new InvalidDataException("Bad runtime path "+add);
                        sources.Add(add);
                    }
                }
                var renderers=go.GetComponentsInChildren<MeshRenderer>(true);
                if(renderers.Length==0 || renderers.Any(x=>!x.sharedMaterial || !x.sharedMaterial.shader ||
                    ShaderUtil.ShaderHasError(x.sharedMaterial.shader) || !x.GetComponent<MeshFilter>() || !x.GetComponent<MeshFilter>().sharedMesh))
                    throw new InvalidDataException("Check the material, mesh and shader of "+path);
                var meshes=renderers.Select(x=>x.GetComponent<MeshFilter>().sharedMesh).ToArray();
                rows.Add(new {id,prefab=path,poster,life,revision=(string)item["revision"],
                    flow=go.GetComponentInChildren<FlowMotion>(true)!=null,motions=poses.Select(p=>p.GetType().Name).Distinct().ToArray(),
                    assetPaths=files.Where(f=>f.StartsWith(Art,StringComparison.Ordinal)).OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
                    totalRenderers=renderers.Length,uniqueMeshes=meshes.Distinct().Count(),
                    uniqueMaterials=renderers.SelectMany(x=>x.sharedMaterials).Distinct().Count(),
                    vertices=meshes.Sum(x=>(long)x.vertexCount),triangles=meshes.Sum(Triangles)});
            }
            ResolveCode(packageRoot,sources);
            Directory.CreateDirectory(folder);
            var code=new List<object>();
            foreach(string path in sources)
            {
                if(!SourcePath.IsMatch(path)) throw new InvalidDataException(path);
                string from=Path.Combine(packageRoot,path),to=Path.Combine(folder,"core",path);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from,to); File.Copy(from+".meta",to+".meta");
                code.Add(new {path,sha256=ShotDependencies.FileHash(to),metaSha256=ShotDependencies.FileHash(to+".meta")});
            }
            var assets=selection.Select(f=>new {path=f,guid=AssetDatabase.AssetPathToGUID(f),
                sha256=ShotDependencies.FileHash(f),metaSha256=ShotDependencies.FileHash(f+".meta")}).ToArray();
            string pack=Path.Combine(folder,"Art.unitypackage");
            AssetDatabase.ExportPackage(selection.ToArray(),pack,ExportPackageOptions.Default);
            var result=new {schema=2,unity=Application.unityVersion,coreVersion=package.version,
                urp=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset).Assembly).version,
                packageHash=ShotDependencies.FileHash(pack),effects=rows,assets,code};
            File.WriteAllText(Path.Combine(folder,"export.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
            Debug.Log($"ArtExport: {rows.Count} effects, {assets.Length} assets, {code.Count} code files");
        }
    }
}
