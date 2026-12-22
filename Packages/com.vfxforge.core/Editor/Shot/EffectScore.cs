using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Idea = VfxForge.Editor.Shot.EffectIdeas.Idea;

namespace VfxForge.Editor.Shot
{
    /// 하나의 도형을 비행체·예고 표식·착탄 후 선으로 변주한다. 후속 선은 앞에서 계산한 표식의 좌표를 직접 쓴다.
    public static class EffectScore
    {
        public const string Trigger = "resolve";
        const float Tau = 2 * Mathf.PI;
        static readonly Vector3 Up = Vector3.up;
        static Vector3 Ray(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
        static JArray XYZ(Vector3 p) => new JArray(Math.Round(p.x, 5), Math.Round(p.y, 5), Math.Round(p.z, 5));
        static Vector3[] Curve(Func<float, Vector3> fn, int count = 18) =>
            Enumerable.Range(0,count + 1).Select(i => fn((float)i/count)).ToArray();
        static Vector3[] Stamp(Idea m, Vector3 start, Vector3 x, Vector3 y) =>
            m.path.Select(p => start + x*p[0] + y*p[1]).ToArray();

        static JObject Stroke(string name, IEnumerable<Vector3> points, float[] color, float width, float intensity,
            float start, float draw, float hold, float fade, string role, string phase)
        {
            var line = new JObject
            {
                ["name"] = name, ["kind"] = "stroke", ["role"] = role, ["material"] = "add",
                ["anchor"] = phase == "flight" ? "projectile" : "origin", ["color"] = JArray.FromObject(color),
                ["time"] = new JObject { ["start"] = start, ["appear"] = .018f, ["peak"] = .035f, ["sustain"] = hold, ["fade"] = fade },
                ["params"] = new JObject
                {
                    ["points"] = new JArray(points.Select(XYZ)), ["width"] = width, ["intensity"] = intensity,
                    ["taper"] = .68f, ["draw"] = draw
                }
            };
            if (phase == "before") line["until"] = Trigger;
            if (phase == "after") line["on"] = Trigger;
            return line;
        }

        static JObject Glint(string name, Vector3 position, float[] color, float size, float start, bool flight=false)
        {
            var f = JObject.FromObject(new
            {
                name, kind="flash", role=flight?"core":"residue", anchor=flight?"projectile":"origin",
                color, pos=XYZ(position), size, material="particle-light",
                time=new { start, appear=.012f, peak=.025f, sustain=flight ? .15f : .035f, fade=flight ? .04f : .24f },
                @params=new { sizeFrom=1.2f, sizeTo=.2f, intensity=2.1f }
            });
            if (!flight) f["on"] = Trigger;
            return f;
        }

        static JObject Recipe(Idea m, JArray layers, bool flies, string phase=null)
        {
            var recipe = JObject.FromObject(new
            {
                seed=m.seed+7, judge=new { shape="none", start=0, end=0, flies }, layers,
                about=new { summary=m.name, source="compose", m.rule, m.shape }
            });
            // 이름에 내용을 포함해 예전 대본에서 굽는 조립표를 보존한다.
            recipe["name"] = "fx_comp_" + (phase ?? (flies?"air":"land")) + "_" + ShotStore.SourceHash(recipe);
            return recipe;
        }

        static JObject Sparks(string name, Vector3 from, float[] color, float start, float scale)
        {
            return JObject.FromObject(new
            {
                name, kind="burst", role="residue", on=Trigger, pos=XYZ(from), rot=new[]{-90,0,0},
                color, size=.024f*scale, material="particle-light",
                time=new { start, appear=.012f, peak=.03f, sustain=.075f, fade=.34f },
                @params=new { count=11, speed=1.9f*scale, speedJitter=.65f, spread=49f, gravity=.48f,
                    life=.44f, drag=1.6f, stretch=.037f, intensity=2.8f, sizeJitter=.55f }
            });
        }

        // 손에는 접힌 문양을 모은다. 이탈 때에는 작은 섬광만 두고, 접촉점에서 같은 문양을 방사형으로 연다.
        public static JObject Cue(Idea m, string phase, float life)
        {
            bool charge=phase=="charge", impact=phase=="impact";
            var layers=new JArray();
            var light=Glint("heart",Vector3.zero,m.light,charge ? .27f : impact ? 2.48f : .37f,0);
            light.Remove("on");
            light["role"]="core";
            light["time"]["sustain"]=charge ? life-.055f : .015f;
            light["time"]["fade"]=impact ? .09f : .055f;
            light["params"]["sizeFrom"]=charge ? .26f : 1.25f;
            light["params"]["sizeTo"]=charge ? 1.1f : .13f;
            if (impact)
            {
                light["params"]["intensity"]=3.2f;
                light["time"]["peak"]=.016f;
            }
            layers.Add(light);
            if (impact)
            {
                var burst=Sparks("shatter",Vector3.zero,m.light,0,1.4f);
                burst.Remove("on");
                burst["params"]["spread"]=155f;
                layers.Add(burst);
            }
            if(charge || impact)
                for(int i=0;i<m.marks;i++)
                {
                    float a=m.turn+Tau*i/m.marks;
                    var radial=new Vector3(Mathf.Cos(a),Mathf.Sin(a),i%2==0 ? .24f : -.24f);
                    var across=Vector3.Cross(Vector3.forward,radial);
                    var stroke=Stamp(m,radial*.033f,across*(charge ? .096f : .41f),radial*(charge ? .14f : 1.08f));
                    float delay=charge ? life*.35f*i/m.marks : .012f*(i%2);
                    var path=Stroke("ray"+i,stroke,i%2==0?m.light:m.edge,charge ? .015f : .03f,2.2f,
                        delay,charge ? .68f : .21f,charge ? life-delay-.05f : .035f,charge ? .065f : .13f,"secondary",phase);
                    layers.Add(path);
                }
            return Recipe(m,layers,false,phase);
        }

        public static JObject Flight(Idea m, float seconds)
        {
            var layers = new JArray();
            var core = Glint("heart", Vector3.zero, m.light, .32f, 0, true);
            core["time"]["sustain"] = Mathf.Max(0,seconds-.062f);
            layers.Add(core);
            int count = Mathf.Clamp(m.marks, 3, 6);
            for (int i=0; i<count; ++i)
            {
                float a = m.turn + Tau*i/count;
                var radial = new Vector3(Mathf.Cos(a),Mathf.Sin(a),0);
                var across = Vector3.Cross(Vector3.forward,radial);
                var tip = .075f*Vector3.forward;
                var fin = Stamp(m, tip, across*.28f, .21f*radial - .68f*Vector3.forward);
                layers.Add(Stroke("fin"+i,fin,i%2==0?m.light:m.edge,.033f,1.7f,0,.12f,Mathf.Max(0,seconds-.08f),.035f,"body","flight"));
            }
            return Recipe(m,layers,true);
        }

        public static JObject Ground(Idea m, float lead)
        {
            var layers = new JArray();
            var nodes = new List<Vector3>();
            var tips = new List<Vector3>();
            float radius = m.radius;
            float width = Mathf.Clamp(radius*.021f,.017f,.065f);
            int n=m.marks;
            Vector3 center=Up*.056f;
            var spin = Quaternion.Euler(0,m.turn*Mathf.Rad2Deg,0);
            var staff=spin*new Vector3(.86f,0,-.58f);
            void Emit(string label, Vector3[] points, float start, float draw, float hold, float fade, float w, bool pale=false)
            {
                layers.Add(Stroke(label,points,pale?m.light:m.edge,w*width,pale?2.6f:1.7f,start,draw,hold,fade,
                    pale?"core":"secondary","after"));
            }
            void Ribbon(string name, Vector3[] a, Vector3[] b, float start, float draw, float hold, float strength)
            {
                var surface=Stroke(name,a,m.edge,width,strength,start,draw,hold,.32f,"body","after");
                surface["params"]["rail"]=new JArray(b.Select(XYZ));
                layers.Add(surface);
            }
            for (int i=0;i<n;i++)
            {
                float t=(float)i/(n-1);
                float a = m.turn + Tau*i/n;
                Vector3 radial=Ray(a), across=Vector3.Cross(Up,radial);
                Vector3 spot;
                if (m.rule=="sew")
                {
                    spot=spin*new Vector3((i%2==0?-1:1)*.42f,0,.98f-1.96f*t);
                    radial=spin*Vector3.right*(i%2==0?-1:1);
                    across=spin*Vector3.forward;
                }
                else if(m.rule=="echo")
                {
                    // 시전축을 비스듬히 가로지르는 오선. 정면에서 두 음이 겹치지 않도록 간격을 고정한다.
                    var inward=Vector3.Cross(staff,Up);
                    spot=staff*(1.14f-2.28f*t)+inward*(.44f*Mathf.Sin(Mathf.PI*t));
                    radial=spot.normalized; across=staff;
                }
                else spot=radial*(m.gesture!=null ? m.gesture[0][0] : m.rule=="unfold" ? .18f:.83f);
                var node=center+radius*spot;
                nodes.Add(node);
                var length=m.rule=="unfold" ? .8f:.32f;
                var mark=Stamp(m,node,across*(radius*length*.87f),radial*(radius*length));
                float delay=lead*.58f*t;
                layers.Add(Stroke("sign"+i,mark,m.edge,width,1.56f,delay,.19f,lead-delay,.3f,"ground","trace"));
                // 표시의 끝이 다음 표시를 가리킨다. 마지막 한 점은 착탄 때까지 살아 있다.
                layers.Add(Stroke("glow"+i,new[]{node,node+Up*.12f+radial*radius*.15f},m.light,
                    width*1.45f,1.6f,delay,.1f,.035f,.17f,"secondary","before"));
            }
            for (int i=0;i<n;i++)
            {
                float u=(float)i/(n-1);
                Vector3 node=nodes[i], radial=(node-center).normalized, across=Vector3.Cross(Up,radial);
                float time=.005f+.22f*u;
                Vector3 tip;
                switch (m.rule)
                {
                    case "sew":
                        // 마지막 바늘부터 되돌아간다. 교차하는 실의 양 끝은 앞서 새긴 두 자국이다.
                        time=.025f+.23f*(1-u);
                        Vector3 end=i>0?nodes[i-1]:center;
                        var cross=Curve(t=>Vector3.Lerp(node,end,t)+Up*(radius*.38f*Mathf.Sin(t*Mathf.PI)));
                        cross[0]=node; cross[cross.Length-1]=end;
                        Emit("thread"+i,cross,time,.29f,.18f,.26f,1.35f,true);
                        Ribbon("seam"+i,cross,Curve(t=>Vector3.Lerp(node,end,t)+Up*(radius*.12f*Mathf.Sin(t*Mathf.PI))),time,.26f,.17f,1.35f);
                        tip=center+Up*(radius*.4f);
                        Emit("tie"+i,Curve(t=>Vector3.Lerp(node,tip,t)+across*(Mathf.Sin(t*Mathf.PI)*radius*.13f)),
                            time+.115f,.43f,.18f,.24f,.74f);
                        break;
                    case "unfold":
                        // 시전자 쪽 잎은 낮게 접어 피격자의 상반신을 남긴다.
                        var axis=radius*(radial*.92f+Up*(.82f+.28f*(i%2)-.37f*Mathf.Max(0,radial.z)));
                        tip=node+axis;
                        var leaf=Stamp(m,node,across*radius*.94f,axis);
                        Emit("leaf"+i,leaf,time*.59f,.36f,.25f,.33f,.81f,true);
                        // 두 가장자리가 같은 끝점에서 만나는 곡면. 정면의 빈 공간을 살리고 옆에서도 두께를 읽게 한다.
                        Vector3[] Edge(float side) => Curve(t => Vector3.Lerp(node,tip,t) +
                            (side*across*.31f - Up*.21f + radial*.077f)*radius*Mathf.Sin(Mathf.PI*t),24);
                        var left=Edge(-1); var right=Edge(1);
                        Ribbon("silk"+i,left,right,time*.54f,.37f,.225f,1.45f);
                        Emit("rim"+i,left,time*.53f,.4f,.18f,.3f,.71f,true);
                        Emit("vein"+i,Curve(t=>Vector3.Lerp(node,tip,t)-Up*(radius*.18f*Mathf.Sin(t*Mathf.PI))),time*.59f,.28f,.21f,.22f,.84f);
                        Emit("fall"+i,Curve(t=>Vector3.Lerp(tip,node,t)+across*(radius*.13f*Mathf.Sin(Tau*t))),.32f+u*.17f,.51f,.08f,.24f,.65f);
                        break;
                    case "echo":
                        float h=radius*(.53f+.87f*Mathf.Abs(Mathf.Sin(2.4f*i+m.turn)));
                        tip=node+Up*h;
                        var bar=staff;
                        Emit("tone"+i,Stamp(m,node,bar*radius*.47f,Up*h),time,.3f,.21f,.27f,1.12f,true);
                        Ribbon("pulse"+i,Curve(t=>node+Up*(t*h)+bar*(Mathf.Sin(Mathf.PI*t)*.094f*radius)),
                            Curve(t=>node+Up*(t*h)-bar*(Mathf.Sin(Mathf.PI*t)*.094f*radius)),time,.29f,.16f,1.3f);
                        if(i>0)
                        {
                            var prev=tips[i-1];
                            Emit("sound"+i,Curve(t=>Vector3.Lerp(prev,tip,t)+radial*(Mathf.Sin(t*Tau)*radius*.16f)),time+.13f,.38f,.13f,.21f,.89f);
                        }
                        break;
                    case "gesture":
                    {
                        time=.005f+.16f*(m.reverse?1-u:u);
                        var line=new List<Vector3>();
                        var side=new List<Vector3>();
                        // 회전각을 먼저 보간하면 360도 이상 도는 곡선도 두 끝점 사이를 가로지르지 않는다.
                        for(int j=1;j<m.gesture.Length;j++)
                        {
                            var from=m.gesture[j-1]; var to=m.gesture[j];
                            int steps=Mathf.Max(1,Mathf.CeilToInt(Mathf.Abs(to[2]-from[2])/9f));
                            for(int k=j==1?0:1;k<=steps;k++)
                            {
                                float Sample(int c) => Mathf.Lerp(from[c],to[c],(float)k/steps);
                                var ray=Ray(m.turn+Tau*i/n+Mathf.Deg2Rad*Sample(2));
                                line.Add(k==0 ? node : center+radius*(ray*Sample(0)+Up*Sample(1)));
                                side.Add(radius*Sample(3)*Vector3.Cross(Up,ray));
                            }
                        }
                        tip=line.Last();
                        Emit("path"+i,line.ToArray(),time,.55f,.21f,.32f,.94f,i%2==0);
                        if (m.gesture.Any(p=>p[3]>0))
                            Ribbon("fold"+i,line.Select((p,j)=>p+side[j]).ToArray(),line.Select((p,j)=>p-side[j]).ToArray(),
                                time,.55f,.21f,1.44f);
                        break;
                    }
                    case "eclipse":
                        // 원래의 눈금 바로 위에서 반대쪽으로 넘어가는 반원.
                        var arc=Curve(t=>center+(node-center)*Mathf.Cos(t*Mathf.PI)+Up*(Mathf.Sin(t*Mathf.PI)*radius*1.36f),32);
                        tip=arc[16];
                        Emit("meridian"+i,arc,time*.68f,.48f,.24f,.24f,.93f,i%2==0);
                        float a=m.turn+Tau*i/n;
                        Emit("orbit"+i,Curve(t=>center+Up*(.43f*radius)+Ray(a+.79f*t*Tau/n)*radius*.91f),.25f+.09f*u,.33f,.16f,.34f,1.45f,true);
                        break;
                    default: throw new RecipeError("rule","모르는 전개 방식이다");
                }
                tips.Add(tip);
                layers.Add(Sparks("drift"+i,node,m.light,time,radius));
                var spark=Glint("ember"+i,m.rule=="sew"?node:tip,m.light,.16f*radius,time+.16f);
                if(m.gesture!=null)
                {
                    spark["time"]["start"]=time+.30f;
                    spark["time"]["sustain"]=.18f;
                }
                if(m.rule=="unfold")
                {
                    spark["time"]["start"]=.26f+.07f*u;
                    spark["time"]["sustain"]=.27f;
                    spark["time"]["fade"]=.11f;
                    spark["params"]["travel"]=XYZ(center-tip);
                }
                layers.Add(spark);
                var pool=Glint("pool"+i,node,m.edge,.78f*radius,time);
                pool["params"]["face"]="ground"; pool["params"]["intensity"]=.92f;
                pool["time"]["fade"]=.42f;
                layers.Add(pool);
            }
            if(m.rule=="unfold") layers.Add(Glint("seed",center+Up*.055f,m.light,.48f*radius,.65f));
            if(m.rule=="sew")
                Emit("knot",Curve(t=>center+radius*(Up*(.44f+.25f*Mathf.Sin(2*Tau*t))+Vector3.right*(.42f*Mathf.Sin(Tau*t))+
                    Vector3.forward*(.19f*Mathf.Cos(Tau*t))),44),.28f,.37f,.21f,.34f,1.13f,true);
            return Recipe(m,layers,false);
        }
    }
}
