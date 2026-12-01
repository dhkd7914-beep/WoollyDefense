using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static partial class OriginalMotionBake
{
    // All points are percentages of the trimmed original drawing, in front/far,
    // rear/far, front/near, rear/near order. The outline isolates each leg from the coat.
    sealed class LegDrawing
    {
        public readonly P Root, Knee, Paw;
        readonly P[] _outline;

        public LegDrawing(string joints, string outline)
        {
            var points = joints.Split(' ').Select(Pair).ToArray();
            Root = points[0]; Knee = points[1]; Paw = points[2];
            _outline = outline.Split(' ').Select(Pair).ToArray();
        }

        public bool Contains(double x, double y)
        {
            bool inside = false;
            for (int i = 0, prev = _outline.Length - 1; i < _outline.Length; prev = i++)
            {
                P a = _outline[i], b = _outline[prev];
                if ((a.Y > y) != (b.Y > y) && x < (b.X-a.X)*(y-a.Y)/(b.Y-a.Y)+a.X)
                    inside = !inside;
            }
            return inside;
        }
    }

    sealed class WolfProfile
    {
        public readonly LegDrawing[] Legs;
        public readonly P[] Belly;
        public readonly double Reach, Lift, Stance, Crouch, HindPhase;
        readonly double _jawX, _jawY, _biteDepth, _strikeEntry;

        WolfProfile(double reach, double lift, double stance, double hindPhase, double crouch,
                    double strikeEntry, double jawX, double jawY, double depth, string belly, params LegDrawing[] legs)
        {
            Reach=reach; Lift=lift; Stance=stance; HindPhase=hindPhase; Crouch=crouch;
            _strikeEntry=strikeEntry; _jawX=jawX; _jawY=jawY; _biteDepth=depth; Legs=legs;
            Belly=belly.Split(' ').Select(Pair).ToArray();
        }

        public static WolfProfile For(string family)
        {
            switch (family)
            {
                case "wolf":
                    return new WolfProfile(.134,.084,.50,.54,1.05,.65,.178,.619,.101,
                        "0,82 17,82 22,76 26,76 31,82 39,85 44,77 53,74 59,75 65,79 71,77 78,74 82,73 86,78 100,78",
                        new LegDrawing("28,78 26,85 22,94","12,78 25,76 34,78 36,87 31,100 11,100"),
                        new LegDrawing("56,78 58,86 56,93","51,76 62,76 65,87 64,98 50,98"),
                        new LegDrawing("49,73 48,85 44,96","38,78 47,71 56,74 57,83 53,94 51,100 35,100"),
                        new LegDrawing("71,70 77,84 77,95","62,70 76,67 80,74 83,86 90,100 65,100 68,83"));
                case "swiftWolf":
                    return new WolfProfile(.150,.105,.41,.46,.88,.80,.165,.538,.11,
                        "0,72 18,71 22,77 25,72 28,78 31,73 37,80 40,72 43,74 47,71 52,67 57,66 62,71 69,74 73,70 78,74 84,77 100,77",
                        new LegDrawing("28,73 26,82 17,94","12,75 24,69 33,70 34,81 27,100 6,100"),
                        new LegDrawing("54,70 57,83 51,93","48,69 58,68 64,79 61,87 57,98 45,99"),
                        new LegDrawing("43,69 42,82 37,95","33,70 42,65 49,69 49,83 44,100 28,100"),
                        new LegDrawing("64,66 70,79 70,94","56,64 69,64 72,72 75,81 81,99 59,100 63,81"));
                case "armoredWolf":
                    return new WolfProfile(.118,.065,.64,.76,1.20,.54,.19,.584,.10,
                        "0,85 18,81 24,78 29,85 32,88 35,83 38,86 42,80 46,77 50,78 54,83 57,86 62,84 68,77 74,79 78,77 81,81 86,88 93,88 100,84",
                        new LegDrawing("28,80 26,86 22,93","12,78 27,77 33,79 36,86 30,100 10,100"),
                        new LegDrawing("58,80 60,86 58,91","52,78 65,78 67,88 62,98 51,98"),
                        new LegDrawing("49,78 48,85 44,95","36,81 47,76 56,77 57,84 54,93 51,100 34,100"),
                        new LegDrawing("72,74 78,85 77,93","64,75 77,69 80,73 84,85 91,99 65,99 68,84"));
                default: return null;
            }
        }

        public double AttackTravel(int frame)
        {
            switch (frame) {
                case 1: return .015;
                case 2: return .055;
                case 3: return _strikeEntry;
                case 4: case 5: return 1;
                case 6: return .87;
                case 7: return .62;
                case 8: return .39;
                case 9: return .18;
                case 10: return .045;
                default: return 0;
            }
        }

        public Pixels Bite(Pixels drawing, int frame)
        {
            // Upper teeth stay in place. The dark mouth cavity contracts as the lower jaw closes.
            double close = frame == 4 ? .88 : frame == 5 ? 1 : frame == 6 ? .75 : frame == 7 ? .46 : frame == 8 ? .19 : 0;
            if (close == 0) return drawing;
            var ink = drawing.Cut(0,0,drawing.W,drawing.H);
            double top = drawing.H*_jawY, chin = top+drawing.H*.142, neck = chin+drawing.H*.109;
            for (int x=0; x<drawing.W; x++)
            {
                double weight = Smooth01(1-Math.Abs(x/(double)drawing.W-_jawX)/.084);
                if (weight == 0) continue;
                double closed = chin-close*weight*drawing.H*_biteDepth;
                for (int y=(int)Math.Ceiling(top); y<Math.Min(drawing.H,neck); y++)
                {
                    double sourceY = y < closed ? top+(y-top)*(chin-top)/(closed-top)
                                                : chin+(y-closed)*(neck-chin)/(neck-closed);
                    ink.Data[y*drawing.W+x] = drawing.Sample(x,sourceY);
                }
            }
            return ink;
        }
    }

    static double Smooth01(double t)
    {
        t=Clamp(t,0,1);
        return t*t*(3-2*t);
    }

    sealed class StrideLeg
    {
        readonly LegDrawing _joints;
        readonly bool _hind;
        readonly Color _ink, _fur, _paw;

        public StrideLeg(Pixels art, LegDrawing joints, bool hind)
        {
            _joints=joints;
            _hind=hind;
            var colors=art.Data.Where(c=>(uint)c>>24>230)
                .Select(c=>Color.FromArgb(c)).OrderBy(c=>3*c.R+6*c.G+c.B).ToArray();
            _ink=Tone(colors,.08); _fur=Tone(colors,.56); _paw=Tone(colors,.85);
        }

        static Color Tone(Color[] colors,double q)
        {
            var c=colors[(int)((colors.Length-1)*q)];
            return Color.FromArgb(c.R,c.G,c.B);
        }

        static PointF At(P p,double x,double y) { return new PointF((float)(p.X+x),(float)(p.Y+y)); }

        public void Paint(Graphics g,double sweep,double lift)
        {
            P hip=_joints.Root+new P(0,-10);
            P toe=_joints.Paw+new P(sweep,3-lift);
            // The foreleg folds at the elbow. The hind stifle points toward the
            // muzzle while the hock projects back; they bend in opposite directions.
            P knee=Lerp(hip,toe,.42)+new P(_hind ? -5.5 : 3.0,0);
            knee.X+=.25*(_joints.Knee.X-Lerp(_joints.Root,_joints.Paw,.5).X);
            P ankle=Lerp(hip,toe,.72)+new P(_hind ? 4.2+lift*.25 : .8,0);
            double toeWidth=_hind?6.8:7.4;
            using(var outline=new GraphicsPath())
            using(var coat=new SolidBrush(_fur))
            using(var pad=new SolidBrush(_paw))
            using(var ink=new Pen(_ink,1.65f))
            using(var crease=new Pen(_ink,.72f))
            {
                outline.AddClosedCurve(new[]{
                    At(hip,-6,-2),At(knee,-4.8,-.5),At(ankle,-3.2,-.4),
                    At(toe,-3,-5.8),At(toe,-toeWidth,-3.7),At(toe,-toeWidth-.6,-1.0),
                    At(toe,-toeWidth+.8,0),At(toe,3.8,0),At(toe,5.1,-1.5),
                    At(ankle,3.8,1.0),At(knee,4.8,.6),At(hip,6.5,0)
                },.36f);
                g.FillPath(coat,outline);
                var clip=g.Save();
                g.SetClip(outline,CombineMode.Intersect);
                g.FillEllipse(pad,(float)(toe.X-toeWidth-1),(float)(toe.Y-5.7),(float)(toeWidth+5),7.2f);
                g.Restore(clip);
                ink.LineJoin=LineJoin.Round;
                g.DrawPath(ink,outline);
                crease.StartCap=crease.EndCap=LineCap.Round;
                g.DrawBezier(crease,At(toe,-3.0,-.65),At(toe,-3.5,-2.0),At(toe,-2.8,-2.8),At(toe,-2.1,-3.0));
            }
        }
    }

    static int Over(int front, int back)
    {
        uint f=(uint)front,b=(uint)back;
        int alpha=(int)(f>>24);
        if(alpha==0)return back;
        if(alpha==255 || b==0)return front;
        int outColor=0;
        for(int shift=0;shift<=24;shift+=8){
            int channel=(int)((f>>shift)&255)+((int)((b>>shift)&255)*(255-alpha)+127)/255;
            outColor|=Math.Min(255,channel)<<shift;
        }
        return outColor;
    }

    sealed class WolfStride
    {
        readonly WolfProfile _profile;
        readonly Pixels _body;
        readonly StrideLeg[] _legs;
        public WolfStride(Pixels drawing, WolfProfile profile)
        {
            _profile=profile; _body=drawing.Cut(0,0,drawing.W,drawing.H);
            var layers=profile.Legs.Select(p=>new Pixels(drawing.W,drawing.H)).ToArray();
            for(int y=0;y<drawing.H;y++)for(int x=0;x<drawing.W;x++)
            {
                int at=y*drawing.W+x;
                if(drawing.Data[at]==0)continue;
                for(int i=layers.Length-1;i>=0;i--){
                    if(!profile.Legs[i].Contains((x+.5)*100/drawing.W,(y+.5)*100/drawing.H))continue;
                    layers[i].Data[at]=drawing.Data[at];break;
                }
            }
            _legs=layers.Select((layer,i)=>new StrideLeg(layer,profile.Legs[i],(i%2)==1)).ToArray();
            // Preserve the ruff, belly and tail as one ink contour above all four
            // moving legs. Cutting each old leg out of the fur leaves four notches.
            int segment=1;
            for(int x=0;x<_body.W;x++)
            {
                double u=(x+.5)*100/_body.W;
                while(u>profile.Belly[segment].X)segment++;
                P a=profile.Belly[segment-1],b=profile.Belly[segment];
                double edge=(a.Y+(b.Y-a.Y)*(u-a.X)/(b.X-a.X))*_body.H*.01;
                for(int y=Math.Max(0,(int)edge-(int)(_body.H*.016)-1);y<_body.H;y++)
                {
                    int index=y*_body.W+x;
                    if(y+.5>edge) _body.Data[index]=0;
                    else if(y+.5>edge-_body.H*.014 && ((uint)_body.Data[index]>>24)>200)
                        _body.Data[index]=unchecked((int)0xff3b2532);
                }
            }
        }

        public Pixels Step(double phase)
        {
            var image=new Pixels(_body.W,_body.H);
            double[] offsets={.5,(_profile.HindPhase+.5)%1,0,_profile.HindPhase};
            using(var limbs=new Bitmap(image.W,image.H,PixelFormat.Format32bppPArgb))
            {
                using(var g=Graphics.FromImage(limbs))
                {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.ScaleTransform(image.W/100f,image.H/100f);
                    for(int i=0;i<_legs.Length;i++)
                    {
                        double t=(phase+offsets[i])%1;
                        bool planted=t<_profile.Stance;
                        double u=planted?t/_profile.Stance:(t-_profile.Stance)/(1-_profile.Stance);
                        double travel=planted?2*u-1:1-2*Smooth01(u);
                        double lift=planted?0:Math.Pow(Math.Sin(Math.PI*u),2);
                        _legs[i].Paint(g,travel*_profile.Reach*100,lift*_profile.Lift*100);
                    }
                }
                var data=limbs.LockBits(new Rectangle(0,0,image.W,image.H),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                Marshal.Copy(data.Scan0,image.Data,0,image.Data.Length);
                limbs.UnlockBits(data);
            }
            for(int i=0;i<image.Data.Length;i++)image.Data[i]=Over(_body.Data[i],image.Data[i]);
            KeepConnectedInk(image);
            var loaded=new Pixels(image.W,image.H);
            // Load each shoulder and hip just after touchdown. Both ends of the
            // torso move together on a trot, in sequence on the armored walk.
            double shoulder=Load(phase), hip=Load(phase+_profile.HindPhase);
            for (int x=0;x<image.W;x++)
            {
                double rear=Smooth01((x/(double)image.W-.36)/.40);
                double drop=image.H*_profile.Lift*.58*(shoulder+(hip-shoulder)*rear);
                for (int y=0;y<image.H;y++)
                {
                    double weight=Smooth01((.90-y/(double)image.H)/.20);
                    loaded.Data[y*image.W+x]=image.Sample(x,y-drop*weight);
                }
            }
            return loaded;
        }

        static double Load(double phase) { return .5+.5*Math.Cos((phase-.10)*4*Math.PI); }

        // Preserve the antialiased outer contour when a tuft meets a moving limb.
        static void KeepConnectedInk(Pixels image)
        {
            int count=image.Data.Length, width=image.W;
            var label=new int[count];
            var queue=new int[count];
            int component=0, largest=0, largestSize=0;
            for(int at=0;at<count;at++) {
                if(label[at]!=0 || ((uint)image.Data[at]>>24)<64) continue;
                int read=0,write=1; queue[0]=at; label[at]=++component;
                while(read<write) {
                    int p=queue[read++], x=p%width, y=p/width;
                    for(int j=Math.Max(0,y-1); j<=Math.Min(image.H-1,y+1); j++)
                    for(int i=Math.Max(0,x-1); i<=Math.Min(width-1,x+1); i++) {
                        int n=j*width+i;
                        if(label[n]!=0 || ((uint)image.Data[n]>>24)<64) continue;
                        label[n]=component; queue[write++]=n;
                    }
                }
                if(write>largestSize){largest=component;largestSize=write;}
            }
            for(int p=0;p<count;p++) {
                if(image.Data[p]==0 || label[p]==largest) continue;
                bool fringe=false;
                if(label[p]==0) {
                    int x=p%width,y=p/width;
                    for(int j=Math.Max(0,y-2); j<=Math.Min(image.H-1,y+2) && !fringe; j++)
                    for(int i=Math.Max(0,x-2); i<=Math.Min(width-1,x+2); i++)
                        if(label[j*width+i]==largest){fringe=true;break;}
                }
                if(!fringe) image.Data[p]=0;
            }
        }
    }
}
