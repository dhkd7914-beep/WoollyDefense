using System;
using System.Drawing;
using System.Linq;

internal static partial class OriginalMotionBake
{
    // Coordinates are percentages of the visible idle drawing. Each guide follows
    // the gap (or the ink boundary at an overlap) at the hip, hock and sole.
    sealed class PawWalk
    {
        readonly int _hip, _hock, _cuff;
        readonly double _reach, _lift, _stance;
        readonly string[] _guides;
        readonly int _hiddenToe;
        bool _commonWolfHindquarters;

        PawWalk(int hip, int hock, int cuff, double reach, double lift, double stance,
                int hiddenToe, params string[] guides)
        {
            _hip=hip; _hock=hock; _cuff=cuff; _reach=reach; _lift=lift;
            _stance=stance; _hiddenToe=hiddenToe; _guides=guides;
        }

        public static PawWalk For(string id)
        {
            // In screen order: far fore, near fore, far hind, near hind, then stationary tail.
            // Eclipse has only the two forelegs visible beneath its robe.
            switch (id)
            {
                case "70001": return new PawWalk(74,83,89,6.1,5.2,.62,-1,"37,37,34","60,55,52","66,67,65","83,84,88") { _commonWolfHindquarters=true };
                case "70002": return new PawWalk(69,81,89,7.3,6.1,.58,2,"35,34,27","49,46,44","64,62,59","78,81,84");
                case "70003": return new PawWalk(76,84,89,5.0,4.4,.66,2,"36,36,34","63,56,52","69,68,65","87,86,89");
                case "71001": return new PawWalk(69,80,86,6.2,5.8,.62,-1,"34,33,29","52,54,54","70,70,69","87,87,90");
                case "71002": return new PawWalk(66,81,88,6.6,6.0,.61,-1,"34,32,28","50,50,47","70,67,65","83,83,84");
                case "71003": return new PawWalk(65,81,87,6.5,6.5,.60,-1,"37,34,29","51,51,47","68,69,66","83,83,85");
                case "71006": return new PawWalk(66,81,87,6.8,6.2,.60,-1,"35,33,26","50,49,45","68,68,65","83,85,89");
                case "80001": return new PawWalk(74,84,89,6.0,5.0,.64,2,"34,32,27","60,58,52","68,68,67","84,86,88");
                case "80002": return new PawWalk(78,85,90,5.5,4.6,.65,2,"33,32,28","60,56,51","69,66,65","87,86,88");
                case "80003": return new PawWalk(72,83,89,6.2,5.4,.61,2,"32,32,27","59,55,50","69,68,66","85,86,88");
                case "80004": return new PawWalk(72,84,90,6.6,5.4,.62,-1,"37,35,32","54,54,52","67,69,68","85,85,89");
                case "80007": return new PawWalk(69,81,86,5.6,5.0,.65,2,"34,32,29","54,53,51","68,68,68","83,84,88");
                case "80009": return new PawWalk(72,83,89,5.5,5.1,.65,-1,"38,35,29","54,52,48","70,69,66","83,85,88");
                case "80011": return new PawWalk(66,81,87,6.7,6.0,.60,-1,"37,33,27","51,48,43","68,68,65","84,84,87");
                case "80013": return new PawWalk(74,86,91,3.9,3.6,.65,0,"29,28,24","35,35,36");
                case "80014": return new PawWalk(68,81,88,6.1,5.5,.63,0,"39,34,27","52,49,43","67,72,72","85,87,92");
                default: return null;
            }
        }

        static int Alpha(int p) { return (int)((uint)p >> 24); }

        static double JoinCost(int left, int right)
        {
            // Splitting in transparency costs nothing. If paws touch, follow their
            // painted colour boundary rather than cutting across toes or an armour plate.
            double opacity=Math.Min(Alpha(left),Alpha(right))/255.0;
            double difference=0;
            for (int shift=0;shift<24;shift+=8)
                difference+=Math.Abs(((left>>shift)&255)-((right>>shift)&255));
            return opacity*(18-15*Math.Min(1,difference/100.0));
        }

        int[] Trace(Pixels cel, Rectangle box, string guide)
        {
            int[] xs=Array.ConvertAll(guide.Split(','),int.Parse);
            int width=cel.W, height=cel.H;
            var parent=new int[width*height];
            var prev=new double[width];
            var next=new double[width];
            int radius=Math.Max(3,(int)Math.Round(box.Width*.055));
            for (int y=0;y<height;y++)
            {
                double v=(y-box.Top)*100.0/box.Height;
                double xPercent=v<_hock ? xs[0]+(xs[1]-xs[0])*Clamp((v-_hip)/(_hock-_hip),0,1)
                    : xs[1]+(xs[2]-xs[1])*Clamp((v-_hock)/(96-_hock),0,1);
                double centre=box.Left+box.Width*xPercent*.01;
                for (int x=0;x<width;x++)
                {
                    double distance=Math.Abs(x-centre);
                    next[x]=double.PositiveInfinity;
                    if (x<1 || distance>radius) continue;
                    int from=x;
                    double best=prev[x];
                    for (int k=Math.Max(1,x-2);k<Math.Min(width,x+3);k++)
                    {
                        double cost=prev[k]+.8*Math.Abs(x-k);
                        if (cost<best) { best=cost; from=k; }
                    }
                    parent[y*width+x]=from;
                    next[x]=best+.17*distance*distance+JoinCost(cel.Data[y*width+x-1],cel.Data[y*width+x]);
                }
                var swap=prev; prev=next; next=swap;
            }
            int end=Array.IndexOf(prev,prev.Min());
            var seam=new int[height];
            for (int y=height-1;y>=0;y--) { seam[y]=end; end=parent[y*width+end]; }
            return seam;
        }

        // The far foot may have been drawn partly behind the near leg. Continue its
        // shadow a few texels under the overlap so the exposed toe has a rounded end.
        void CompleteToe(Pixels foot, Pixels source, int[] seam, Rectangle box, bool growsLeft)
        {
            int floor=-1;
            int top=box.Y+box.Height*_cuff/100;
            for(int y=top;y<box.Bottom;y++)
            for(int x=0;x<foot.W;x++)
                if(Alpha(foot.Data[y*foot.W+x])>=96) floor=y;
            for(int y=top;y<=floor;y++)
            {
                int edge=seam[y], dir=growsLeft ? -1 : 1;
                int inner=growsLeft ? edge : edge-1, outer=inner+dir, row=y*foot.W;
                if (Alpha(foot.Data[row+inner])<100 || Alpha(source.Data[row+outer])<100) continue;
                double t=(y-top+.5)/Math.Max(1,floor-top+1);
                double extension=box.Width*.043*Math.Sin(Math.PI*Math.Pow(t,1.55));
                for(int j=1;j<=Math.Ceiling(extension);j++)
                {
                    int ink=foot.Data[row+inner-dir*Math.Min(2,j)];
                    if (Alpha(ink)<100) ink=foot.Data[row+inner];
                    foot.Data[row+inner+dir*j]=Pixels.MixForInk(0,ink,(int)(256*Clamp(extension-j+1,0,1)));
                }
            }
        }

        public static void Paint(Pixels target, Pixels ink, double root, double ankle, int dx, int dy, bool hind)
        {
            for(int y=(int)root;y<target.H;y++)
            {
                // Invert the shortened shin exactly; below the ankle all texels translate
                // together. No rotation or interpolation can flatten the sole or smear its ink.
                double t=Clamp((y-root)/(ankle+dy-root),0,1);
                double sx=dx*Smooth01(t) + (hind ? -.48 : .24)*dy*Math.Sin(Math.PI*t);
                double sy=y>=ankle+dy ? y-dy : root+t*(ankle-root);
                for(int x=0;x<target.W;x++)
                {
                    int at=y*target.W+x;
                    int pixel=t>=1 ? (x-dx>=0 && x-dx<ink.W && y-dy<ink.H ? ink.Data[(y-dy)*ink.W+x-dx] : 0)
                                   : ink.Sample(x-sx,sy);
                    target.Data[at]=Over(pixel,target.Data[at]);
                }
            }
        }

        public void DrawRow(Pixels result, Pixels cel, Rectangle box)
        {
            int count=_guides.Length;
            var seams=Array.ConvertAll(_guides,guide=>Trace(cel,box,guide));
            var body=cel.Cut(0,0,cel.W,cel.H);
            var feet=new Pixels[count];
            for(int i=0;i<count;i++) feet[i]=new Pixels(cel.W,cel.H);
            int root=box.Y+box.Height*_hip/100;
            double cuff=box.Y+box.Height*_cuff/100.0;
            for(int i=1;i<count;i++)
                for(int y=root;y<box.Bottom;y++)
                    if(seams[i-1][y]>=seams[i][y])
                        throw new InvalidOperationException("Crossed leg guides. Check the landmarks on the idle drawing.");
            for(int y=root;y<cel.H;y++)
            for(int x=0;x<cel.W;x++)
            {
                int index=0;
                while(index<count && x>=seams[index][y]) index++;
                if(index==count) continue;
                int p=y*cel.W+x;
                feet[index].Data[p]=body.Data[p]; body.Data[p]=0;
            }
            if(_hiddenToe>=0)
                CompleteToe(feet[_hiddenToe],cel,seams[_hiddenToe==0 ? 0 : _hiddenToe-1],box,_hiddenToe!=0);
            var hind=_commonWolfHindquarters ? new CommonWolfHindquarters(cel,body,box) : null;
            int[] drawOrder=count==2 ? new[]{0,1} : new[]{0,2,3,1};
            double[] phases={.5,0,.68,.18};
            for(int f=0;f<12;f++)
            {
                var frame=new Pixels(cel.W,cel.H);
                foreach(int i in drawOrder)
                {
                    double t=(f/12.0+phases[i])%1;
                    bool planted=t<_stance;
                    double u=planted ? t/_stance : (t-_stance)/(1-_stance);
                    double x=planted ? 2*u-1 : 1-2*Smooth01(u);
                    double y=planted ? 0 : -Math.Pow(Math.Sin(Math.PI*u),2);
                    int dx=(int)Math.Round(x*_reach*box.Width*.01);
                    int dy=(int)Math.Round(y*_lift*box.Height*.01);
                    if(hind!=null && i==2) hind.PaintFar(frame,dx,dy);
                    else if(hind!=null && i==3) hind.PaintNear(frame,dx,dy);
                    else Paint(frame,feet[i],root,cuff,dx,dy,i>=2);
                }
                for(int p=0;p<frame.Data.Length;p++) frame.Data[p]=Over(body.Data[p],frame.Data[p]);
                KeepConnectedInk(frame);
                Array.Copy(cel.Data,frame.Data,(hind==null ? root : hind.Top)*cel.W);
                for(int y=0;y<cel.H;y++)
                    Array.Copy(frame.Data,y*cel.W,result.Data,(3*cel.H+y)*result.W+f*cel.W,cel.W);
            }
        }
    }
}
