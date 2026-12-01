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
                    return new WolfProfile(.085,.082,.60,.73,1.15,.62,.188,.49,.106,
                        new LegDrawing("28,70 27,81 20,94","14,65 27,68 35,69 35,92 30,100 12,100"),
                        new LegDrawing("59,68 63,80 59,92","51,68 60,62 67,72 67,99 50,99"),
                        new LegDrawing("43,62 45,79 42,96","34,62 43,58 52,65 53,80 50,100 32,100"),
                        new LegDrawing("66,59 75,78 75,96","60,57 70,56 76,69 79,77 84,86 86,100 66,100 68,79"));
                case "swiftWolf":
                    return new WolfProfile(.110,.103,.52,.53,.90,.81,.17,.52,.115,
                        new LegDrawing("29,59 28,71 20,94","15,58 26,58 34,61 35,75 27,99 11,99"),
                        new LegDrawing("60,54 64,73 58,93","54,50 63,48 68,68 69,80 63,99 50,99"),
                        new LegDrawing("42,55 42,70 36,96","35,53 43,50 49,58 48,75 43,100 29,100 31,79"),
                        new LegDrawing("66,49 75,65 81,95","60,49 67,45 74,57 80,69 83,75 91,90 89,100 74,100 72,76"));
                case "armoredWolf":
                    return new WolfProfile(.061,.062,.67,.77,1.32,.51,.196,.54,.100,
                        new LegDrawing("27,69 26,81 18,94","10,66 23,66 34,69 33,89 28,100 7,100"),
                        new LegDrawing("59,65 62,79 58,92","51,66 60,62 68,66 68,98 50,98"),
                        new LegDrawing("42,64 45,81 41,96","34,62 42,59 53,64 53,85 51,100 30,100"),
                        new LegDrawing("72,64 79,80 78,95","63,61 73,59 80,69 84,79 87,92 87,100 67,100 68,78"));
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
