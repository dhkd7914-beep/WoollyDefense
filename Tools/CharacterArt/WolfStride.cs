using System;
using System.Drawing;
using System.Linq;

internal static partial class OriginalMotionBake
{
    // Upright monsters use joint centres measured on the trimmed original drawing.
    sealed class LegDrawing
    {
        public readonly P Root, Knee, Paw;
        readonly P[] _outline;

        public LegDrawing(string joints, double hipWidth, double kneeWidth, double pawWidth)
        {
            var points = joints.Split(' ').Select(Pair).ToArray();
            Root = points[0]; Knee = points[1]; Paw = points[2];
            _outline = new[] {
                new P(Root.X-hipWidth, Root.Y-2), new P(Root.X+hipWidth, Root.Y-2),
                new P(Knee.X+kneeWidth, Knee.Y), new P(Paw.X+pawWidth, Paw.Y-3),
                new P(Paw.X+pawWidth, Math.Min(101,Paw.Y+8)), new P(Paw.X-pawWidth,Math.Min(101,Paw.Y+8)),
                new P(Paw.X-pawWidth, Paw.Y-3), new P(Knee.X-kneeWidth,Knee.Y)
            };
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
        public readonly double Crouch;
        readonly double _jawX, _jawY, _biteDepth, _strikeEntry;
        WolfProfile(double crouch, double strikeEntry, double jawX, double jawY, double depth)
        {
            Crouch=crouch; _strikeEntry=strikeEntry; _jawX=jawX; _jawY=jawY; _biteDepth=depth;
        }

        public static WolfProfile For(string family)
        {
            switch (family)
            {
                case "wolf": return new WolfProfile(1.05,.65,.178,.619,.101);
                case "swiftWolf": return new WolfProfile(.88,.80,.165,.538,.11);
                case "armoredWolf": return new WolfProfile(1.20,.54,.19,.584,.10);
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
        public StrideLeg(Pixels ink, LegDrawing points, Rectangle bounds)
        {
            _ink=ink;
            Func<P,P> pixel = p => new P(bounds.X+p.X*bounds.Width/100,bounds.Y+p.Y*bounds.Height/100);
            _root=pixel(points.Root); _knee=pixel(points.Knee); _paw=pixel(points.Paw);
        }

        // At final cel resolution an ankle can be only three texels across.
        // Map the hip, bending knee and rigid paw monotonically to avoid folding those texels over.
        public void Paint(Pixels target,P offset)
        {
            double legHeight=Math.Max(1,_paw.Y-_root.Y);
            double kneeFraction=Clamp((_knee.Y-_root.Y)/legHeight,.15,.85);
            double bendSide=_knee.X-Lerp(_root,_paw,kneeFraction).X>=0 ? 1 : -1;
            double ankleY=_paw.Y-legHeight*.13;
            double movingHeight=Math.Max(1,ankleY+offset.Y-_root.Y);
            for(int y=0;y<target.H;y++)
            {
                double t=Clamp((y-_root.Y)/movingHeight,0,1);
                double w=Smooth01(t);
                double kneeArc=1-Math.Abs(t-kneeFraction)/(t<kneeFraction?kneeFraction:1-kneeFraction);
                double dx=offset.X*w-bendSide*offset.Y*.50*Smooth01(kneeArc);
                double sourceY=y-offset.Y*w;
                for(int x=0;x<target.W;x++)
                {
                    int p=y*target.W+x;
                    target.Data[p]=Over(_ink.Sample(x-dx,sourceY),target.Data[p]);
                }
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
        readonly double _reach, _lift, _stance;
        readonly double[] _phases;
        readonly Pixels _detachedInk;
        readonly Pixels _body;
        readonly StrideLeg[] _legs;
        public WolfStride(Pixels drawing, Rectangle bounds, LegDrawing[] legs,
                          double reach, double lift, double stance, double[] phases)
        {
            _reach=reach*bounds.Width; _lift=lift*bounds.Height; _stance=stance;
            _phases=phases;
            _body=drawing.Cut(0,0,drawing.W,drawing.H);
            // Preserve intentionally detached ornaments if a later design has them.
            var originalBody=drawing.Cut(0,0,drawing.W,drawing.H);
            KeepConnectedInk(originalBody);
            _detachedInk=new Pixels(drawing.W,drawing.H);
            for (int i=0;i<drawing.Data.Length;i++)
                if(originalBody.Data[i]==0) _detachedInk.Data[i]=drawing.Data[i];
            var layers=legs.Select(p=>new Pixels(drawing.W,drawing.H)).ToArray();
            for(int y=0;y<drawing.H;y++)for(int x=0;x<drawing.W;x++)
            {
                int at=y*drawing.W+x;
                if(drawing.Data[at]==0)continue;
                for(int i=layers.Length-1;i>=0;i--){
                    if(!legs[i].Contains((x+.5-bounds.X)*100/bounds.Width,(y+.5-bounds.Y)*100/bounds.Height))continue;
                    layers[i].Data[at]=drawing.Data[at];_body.Data[at]=0;break;
                }
            }
            AssignPawEdges(drawing,layers,bounds);
            _legs=layers.Select((layer,i)=>new StrideLeg(layer,legs[i],bounds)).ToArray();
        }

        // Complete each toe and its antialiased outline at ankle level. A staff or
        // a tail separated by transparency stays in its original layer.
        void AssignPawEdges(Pixels original, Pixels[] layers, Rectangle bounds)
        {
            var coverage = new int[layers.Length];
            for(int y=bounds.Y+(int)(bounds.Height*.81); y<bounds.Bottom; y++)
            {
                int row=y*original.W, x=bounds.Left;
                while(x<bounds.Right)
                {
                    while(x<bounds.Right && original.Data[row+x]==0) x++;
                    int start=x;
                    Array.Clear(coverage,0,coverage.Length);
                    while(x<bounds.Right && original.Data[row+x]!=0)
                    {
                        for(int i=0;i<layers.Length;i++)
                            if(layers[i].Data[row+x]!=0) coverage[i]++;
                        x++;
                    }
                    if(start==x) continue;
                    int winner=Array.IndexOf(coverage,coverage.Max());
                    if(coverage[winner]*2<x-start || coverage.Sum()-coverage[winner]>1) continue;
                    for(int j=start;j<x;j++)
                    {
                        int p=row+j;
                        if(_body.Data[p]==0)continue;
                        layers[winner].Data[p]=_body.Data[p]; _body.Data[p]=0;
                    }
                }
            }
        }

        public Pixels Step(double phase)
        {
            var image=new Pixels(_body.W,_body.H);
            for(int i=0;i<_legs.Length;i++){
                double t=(phase+_phases[i])%1;
                bool planted=t<_stance;
                double u=planted?t/_stance:(t-_stance)/(1-_stance);
                double travel=planted?2*u-1:1-2*Smooth01(u);
                double height=planted?0:Math.Sin(Math.PI*u)*Math.Sin(Math.PI*u);
                _legs[i].Paint(image,new P(travel*_reach,-height*_lift));
            }
            for(int i=0;i<image.Data.Length;i++)image.Data[i]=Over(_body.Data[i],image.Data[i]);
            KeepConnectedInk(image);
            for(int i=0;i<image.Data.Length;i++)
                if(_detachedInk.Data[i]!=0 && image.Data[i]==0) image.Data[i]=_detachedInk.Data[i];
            return image;
        }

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
