using UnityEditor;
namespace VfxForge.Editor
{
    public static class RiverBuild
    {
        [MenuItem("Tools/VfxForge/Build River Dragon")]
        public static void Build()=>TideBuild.Bake<RiverMotion>("River",1.8667f);
    }
}
