using System;
using System.Linq;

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
        public readonly double Reach, Lift, Stance, Crouch, HindPhase;
        readonly double _jawX, _jawY, _biteDepth, _strikeEntry;

        WolfProfile(double reach, double lift, double stance, double hindPhase, double crouch,
                    double strikeEntry, double jawX, double jawY, double depth, params LegDrawing[] legs)
        {
            Reach=reach; Lift=lift; Stance=stance; HindPhase=hindPhase; Crouch=crouch;
            _strikeEntry=strikeEntry; _jawX=jawX; _jawY=jawY; _biteDepth=depth; Legs=legs;
        }

        public static WolfProfile For(string family)
        {
            switch (family)
            {
                case "wolf":
                    return new WolfProfile(.058,.058,.60,.73,1.05,.65,.178,.619,.101,
                        new LegDrawing("28,78 26,85 22,94","12,78 25,76 34,78 36,87 31,100 11,100"),
                        new LegDrawing("56,78 58,86 56,93","51,76 62,76 65,87 64,98 50,98"),
                        new LegDrawing("49,73 48,85 44,96","38,78 47,71 56,74 57,83 53,94 51,100 35,100"),
                        new LegDrawing("71,70 77,84 77,95","62,70 76,67 80,74 83,86 90,100 65,100 68,83"));
                case "swiftWolf":
                    return new WolfProfile(.074,.078,.52,.53,.88,.80,.165,.538,.11,
                        new LegDrawing("28,73 26,82 17,94","12,75 24,69 33,70 34,81 27,100 6,100"),
                        new LegDrawing("54,70 57,83 51,93","48,69 58,68 64,79 61,87 57,98 45,99"),
                        new LegDrawing("43,69 42,82 37,95","33,70 42,65 49,69 49,83 44,100 28,100"),
                        new LegDrawing("64,66 70,79 70,94","56,64 69,64 72,72 75,81 81,99 59,100 63,81"));
                case "armoredWolf":
                    return new WolfProfile(.047,.05,.67,.77,1.20,.54,.19,.584,.10,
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
        readonly Pixels _ink;
        readonly P _root, _knee, _paw;
        readonly double _upperLength, _lowerLength;
        public StrideLeg(Pixels ink, LegDrawing points)
        {
            _ink=ink;
            Func<P,P> pixel = p => new P(p.X*ink.W/100,p.Y*ink.H/100);
            _root=pixel(points.Root); _knee=pixel(points.Knee); _paw=pixel(points.Paw);
            _upperLength=(_knee-_root).Length; _lowerLength=(_paw-_knee).Length;
        }

        public void Paint(Pixels target, P offset)
        {
            P paw = _paw+offset, delta=paw-_root;
            double dist=delta.Length, along=(dist*dist+_upperLength*_upperLength-_lowerLength*_lowerLength)/(2*dist);
            P axis=delta*(1/dist);
            double bend=Math.Sqrt(Math.Max(0,_upperLength*_upperLength-along*along));
            P restAxis=_paw-_root, restKnee=_knee-_root;
            double side=restAxis.X*restKnee.Y-restAxis.Y*restKnee.X>=0?1:-1;
            P knee=_root+axis*along+new P(-axis.Y,axis.X)*(bend*side);
            var upper = new Bone(_root,_root,Direction(knee-_root)-Direction(_knee-_root),0);
            var lower = new Bone(_knee,knee,Direction(paw-knee)-Direction(_paw-_knee),0);
            int left=Math.Max(0,(int)Math.Min(_root.X, Math.Min(paw.X,knee.X))-_ink.W/6);
            int right=Math.Min(_ink.W,(int)Math.Max(_root.X,Math.Max(paw.X,knee.X))+_ink.W/6);
            for (int y=0; y<_ink.H; y++)
            {
                double bendMix=Smooth01((y-knee.Y)/(_ink.H*.095)+.5);
                double rootMix=Smooth01((y-_root.Y)/(_ink.H*.14));
                double footMix=Smooth01((y-paw.Y)/(_ink.H*.070)+.77);
                for (int x=left; x<right; x++)
                {
                    var at=new P(x,y);
                    var src=Lerp(Unrotate(at,upper),Unrotate(at,lower),bendMix);
                    src=Lerp(at,Lerp(src,at-offset,footMix),rootMix);
                    int index=y*target.W+x;
                    target.Data[index]=Over(_ink.Sample(src.X,src.Y),target.Data[index]);
                }
            }
        }

        static double Direction(P v) { return Math.Atan2(v.Y,v.X); }
        static P Unrotate(P p, Bone b)
        {
            P v=p-b.To;
            return b.From+new P(b.Cos*v.X-b.Sin*v.Y,b.Sin*v.X+b.Cos*v.Y);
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
                    layers[i].Data[at]=drawing.Data[at];_body.Data[at]=0;break;
                }
            }
            _legs=layers.Select((layer,i)=>new StrideLeg(layer,profile.Legs[i])).ToArray();
        }

        public Pixels Step(double phase)
        {
            var image=new Pixels(_body.W,_body.H);
            double[] offsets={.5,(_profile.HindPhase+.5)%1,0,_profile.HindPhase};
            for(int i=0;i<_legs.Length;i++){
                double t=(phase+offsets[i])%1;
                bool planted=t<_profile.Stance;
                double u=planted?t/_profile.Stance:(t-_profile.Stance)/(1-_profile.Stance);
                double travel=planted?2*u-1:1-2*Smooth01(u);
                double height=planted?0:Math.Sin(Math.PI*u)*Math.Sin(Math.PI*u);
                _legs[i].Paint(image,new P(travel*_profile.Reach*_body.W,
                    -height*_profile.Lift*_body.H));
            }
            for(int i=0;i<image.Data.Length;i++)image.Data[i]=Over(_body.Data[i],image.Data[i]);
            KeepConnectedInk(image);
            return image;
        }

        // A drawn wolf is a single silhouette. Keep its anti-aliased edge and trim loose
        // slivers of a neighbouring leg revealed by overlapping masks during a step.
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
