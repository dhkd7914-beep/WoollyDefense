using UnityEditor;
namespace VfxForge.Editor
{
    public static class MeridianBuild
    {
        [MenuItem("Tools/VfxForge/Build Meridian Seal")]
        public static void Build()=>TideBuild.Bake<MeridianMotion>("Meridian",1.84f);
    }
}
