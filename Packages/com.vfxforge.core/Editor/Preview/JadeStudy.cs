using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VfxForge.Editor
{
    // Isolate the three material inputs without writing to the original prefab or material.
    public static class JadeStudy
    {
        public static void Build()
        {
            const string folder="Assets/VfxForge/Art/Studies/";
            TextureCache.EnsureFolder(folder.TrimEnd('/'));
            var src=AssetDatabase.LoadAssetAtPath<GameObject>(ArrayBuild.Folder+"Jade.prefab");
            if(!src) throw new System.InvalidOperationException("Bake Jade first.");
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var copy=Object.Instantiate(src);
                SceneManager.MoveGameObjectToScene(copy,scene);
                var skins=copy.GetComponentsInChildren<MeshRenderer>(true);
                var original=skins[0].sharedMaterial;
                using var batch=new GeneratedAssetBatch("VfxForge-Jade-Study");
                var neutral=new Texture2D(4,4,TextureFormat.RGBA32,false,true);
                for(int y=0;y<4;y++) for(int x=0;x<4;x++) neutral.SetPixel(x,y,Color.gray);
                neutral.Apply();
                var gray=batch.Save(neutral,folder+"JadeNeutral.asset");
                foreach(bool flat in new[]{true,false})
                {
                    copy.name=flat?"JadeNeutral":"JadeLow";
                    var paint=new Material(original);
                    if(flat)
                    {
                        foreach(string k in new[]{"_Foil","_Fibres","_Wave"}) paint.SetTexture(k,gray);
                    }
                    else
                    {
                        foreach(string k in new[]{"_Glint","_Metal"})
                        {
                            Color c=paint.GetColor(k)*.28f;
                            c.a=1;
                            paint.SetColor(k,c);
                        }
                    }
                    var saved=batch.Save(paint,folder+copy.name+".mat");
                    foreach(var skin in skins) skin.sharedMaterial=saved;
                    batch.Prefab(copy,folder);
                }
                batch.Commit();
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
