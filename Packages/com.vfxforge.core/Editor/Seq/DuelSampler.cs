using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor.Seq
{
    /// Capture both weapons and torsos at the same scene time without rendering or baking effects.
    public static class DuelSampler
    {
        public static void Sample()
        {
            string Arg(string option)
            {
                var args=Environment.GetCommandLineArgs();
                var index=Array.IndexOf(args,option);
                if (index<0 || index==args.Length-1) throw new ArgumentException(option);
                return args[index+1];
            }
            string input=Path.GetFullPath(Arg("-duelPlan")), output=Path.GetFullPath(Arg("-duelResult"));
            if (File.Exists(output)) throw new IOException("Choose a new pose report path.");
            var scene=JObject.Parse(File.ReadAllText(input));
            if (scene["beats"]!=null)
            {
                var brief=scene;
                var path=Path.Combine(Path.GetDirectoryName(input),(string)brief["scene"]);
                scene=CombatCompose.Build(JObject.Parse(File.ReadAllText(path)),brief,null,plan:true);
            }
            foreach(var name in new[]{"fx","body","shake","cams","review","slow","hitstop","ghost","stage"})
                scene.Remove(name);
            foreach (var actor in scene["actors"])
            {
                foreach(var field in new[]{"mat","bladeMat","bladeLight"}) actor[field]?.Parent.Remove();
                actor["trailMin"]=1e8;
            }
            scene["size"]=new JArray(96,54);
            var rows=new Dictionary<string,List<float[]>>();
            Seq.Render(scene,"duelProbe",new SeqOptions
            {
                onBladePose=(t,id,p,c,h,q,d,lf,rf)=>
                {
                    if(!rows.TryGetValue(id,out var list)) rows[id]=list=new List<float[]>();
                    list.Add(new[]{t,p.x,p.y,p.z,c.x,c.y,c.z,h.x,h.y,h.z,q.x,q.y,q.z,d.x,d.y,d.z,
                        lf.x,lf.y,lf.z,rf.x,rf.y,rf.z});
                }
            });
            File.WriteAllText(output,Newtonsoft.Json.JsonConvert.SerializeObject(rows));
        }
    }
}
