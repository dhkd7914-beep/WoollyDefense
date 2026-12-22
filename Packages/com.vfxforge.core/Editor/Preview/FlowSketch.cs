using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    // Reuses the shot camera path, shader and real weapon recording without writing any assets.
    public sealed class FlowSketch : IDisposable
    {
        readonly PreviewStage stage;
        readonly Mesh mesh;
        readonly MeshRenderer renderer;
        readonly FlowSurface surface=new FlowSurface();
        readonly MaterialPropertyBlock props=new MaterialPropertyBlock();
        Material material;
        string last;
        public Vector3 hilt,tip,head;
        public FlowSketch(JObject source)
        {
            var warnings=new List<string>();
            var p=Forge.LoadProfile(warnings);
            if(source["stage"] is JObject settings) p=ProfileLoader.WithStage(p,settings,"stage");
            stage=new PreviewStage(p,(string)source["camera"],640,360,warnings);
            var go=new GameObject("Flow profile preview");
            SceneManager.MoveGameObjectToScene(go,stage.Scene);
            mesh=new Mesh{name="Current preview",hideFlags=HideFlags.HideAndDontSave};
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
        }
        public Texture2D Render(FlowTrace trace,FlowScore score,JObject finish,float t,float yaw,float pitch,float distance)
        {
            string next=finish?.ToString()??"{}";
            if(!material || next!=last)
            {
                var replacement=FlowBuild.MaterialFor("Preview",finish);
                renderer.sharedMaterial=replacement;
                if(material)Object.DestroyImmediate(material);
                material=replacement;last=next;
            }
            var path=new FlowPath(trace,score);
            var q=Quaternion.Euler(pitch,yaw,0);
            var cam=stage.Camera;
            cam.fieldOfView=36;
            cam.transform.SetPositionAndRotation(new Vector3(0,1.32f,.08f)-q*Vector3.forward*distance,q);
            var pose=path.Pose(t);
            hilt=cam.WorldToViewportPoint(pose.hilt);
            tip=cam.WorldToViewportPoint(pose.tip);
            head=cam.WorldToViewportPoint(path.Head(t));
            stage.Clock=t;
            surface.Draw(path,score,t);
            surface.Upload(mesh);
            props.SetFloat("_Age",t);
            props.SetFloat("_Flash",score.Flash(t));
            renderer.SetPropertyBlock(props);
            return stage.Render();
        }
        public void Dispose()
        {
            stage.Dispose();
            if(mesh)Object.DestroyImmediate(mesh);
            if(material)Object.DestroyImmediate(material);
        }
    }
}
