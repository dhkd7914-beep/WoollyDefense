using System;
using System.Drawing;

internal static partial class OriginalMotionBake
{
    // The far hind paw of the common wolf is mostly occluded in the idle artwork.
    // Use the complete hind paw from the same drawing as the donor. Coordinates are
    // landmarks on the 160 px reference cel, remapped to the current drawing bounds.
    sealed class CommonWolfHindquarters
    {
        readonly Rectangle _box;
        readonly Pixels _near, _far;
        public readonly int Top;

        double X(double x) { return _box.X+(x-34)*_box.Width/92; }
        double Y(double y) { return _box.Y+(y-70)*_box.Height/77; }
        double RefX(double x) { return 34+(x-_box.X)*92/_box.Width; }
        double RefY(double y) { return 70+(y-_box.Y)*77/_box.Height; }

        public CommonWolfHindquarters(Pixels cel, Pixels body, Rectangle box)
        {
            _box=box;
            _near=new Pixels(cel.W,cel.H);
            _far=new Pixels(cel.W,cel.H);
            Top=(int)Math.Floor(Y(115));
            for(int y=Top;y<cel.H;y++)
            {
                // Below the belly this line runs through the gap between the legs.
                int left=(int)Math.Ceiling(X(89+2*Smooth01((RefY(y)-123)/9)));
                for(int x=left;x<cel.W;x++)
                {
                    int p=y*cel.W+x;
                    _near.Data[p]=cel.Data[p];
                    body.Data[p]=0;
                }
            }

            int ink=cel.Sample(X(103),Y(143));
            int shadow=cel.Sample(X(86),Y(139));
            int light=cel.Sample(X(105),Y(140));
            int floorLight=Luminance(light), floorInk=Luminance(ink);
            for(int y=(int)Math.Floor(Y(119));y<Math.Ceiling(Y(144));y++)
            {
                double v=RefY(y);
                double srcY=121.5+(v-119)*23.8/24.2;
                double t=Smooth01((v-125)/13);
                // The near hock leans back. The far hock bends out and its foot
                // returns under the pelvis, so the two soles have separate silhouettes.
                double nearCentre=97+7.4*Smooth01((srcY-126)/12);
                double farCentre=92.0+2.0*Math.Sin(Math.PI*t)-2.4*t;
                for(int x=(int)Math.Floor(X(82));x<Math.Ceiling(X(101));x++)
                {
                    double srcX=nearCentre+(RefX(x)-farCentre)/.84;
                    // At the hip the source tail touches the donor. Its outline is
                    // behind the pelvis here and must not become part of the far leg.
                    if(srcY<129 && srcX>105.8) continue;
                    int p=_near.Sample(X(srcX),Y(srcY));
                    int alpha=(int)((uint)p>>24);
                    if(alpha==0) continue;
                    double value=Luminance(p)*255.0/alpha;
                    int tone=(int)(256*Clamp((value-floorInk)/Math.Max(1,floorLight-floorInk),0,1));
                    int colour=Pixels.MixForInk(ink,shadow,tone);
                    _far.Data[y*cel.W+x]=Pixels.MixForInk(0,colour,(int)Math.Round(256*alpha/255.0));
                }
            }
        }

        static int Luminance(int p)
        {
            return (54*((p>>16)&255)+183*((p>>8)&255)+19*(p&255))/256;
        }

        public void PaintFar(Pixels target,int dx,int dy)
        {
            PawWalk.Paint(target,_far,Y(119),Y(137),(int)Math.Round(dx*.52),(int)Math.Round(dy*.76),true);
        }

        public void PaintNear(Pixels target,int dx,int dy)
        {
            // The haunch, shin, paw and adjacent tail are a single continuous source.
            // Keep the tail stationary and distribute the bend over the whole haunch.
            // At the cuff and below, translate the original sole as a rigid shape.
            double root=Y(115), cuff=Y(137);
            dy=(int)Math.Round(dy*.75);
            for(int y=Top;y<target.H;y++)
            for(int x=(int)Math.Floor(X(81));x<target.W;x++)
            {
                double sx=x, sy=y;
                for(int pass=0;pass<6;pass++)
                {
                    double rx=RefX(sx), ry=RefY(sy);
                    double t=Clamp((sy-root)/(cuff-root),0,1);
                    double inside=Smooth01((rx-89)/7);
                    inside+=(1-inside)*Smooth01((ry-126)/9);
                    double tail=Smooth01((rx-101)/11)*(1-Smooth01((ry-127)/6));
                    double bend=inside*(1-tail);
                    sx=x-bend*(dx*Smooth01(t)+dy*.2*Math.Sin(Math.PI*t));
                    sy=y-bend*dy*Smooth01(t);
                }
                int p=y*target.W+x;
                target.Data[p]=Over(_near.Sample(sx,sy),target.Data[p]);
            }
        }
    }
}
