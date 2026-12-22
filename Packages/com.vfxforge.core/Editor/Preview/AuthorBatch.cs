using System;
using UnityEditor;

namespace VfxForge.Editor
{
    // Freshly bake only the requested asset before running the normal Batch command.
    public static class AuthorBatch
    {
        public static void Run()
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-authorBake");
            if(i<0 || i+1>=args.Length)throw new ArgumentException("-authorBake <id>");
            switch(args[i+1])
            {
                case "eclipse": EclipseBuild.Build();break;
                case "wing": WingBuild.Build();break;
                case "water": WaterImpactBuild.Build();break;
                case "quench": QuenchBuild.Build();break;
                case "combustion": ElementBuild.Build();break;
                case "resonance": ResonanceBuild.Build();break;
                case "meridian": MeridianBuild.Build();break;
                case "river": RiverBuild.Build();break;
                case "chime": ChimeBuild.Build();break;
                case "frost": FrostBuild.Build();break;
                case "tide": TideBuild.Build();break;
                case "orrery": OrreryBuild.Build();break;
                default: throw new ArgumentException("Unknown authoring sample: "+args[i+1]);
            }
            AssetDatabase.SaveAssets();
            Batch.Run();
        }
    }
}
