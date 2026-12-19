using System;
using System.Drawing;
using System.IO;

internal static partial class OriginalMotionBake
{
    // Joint centres are measured on the trimmed idle drawing. Paws hidden behind a coat
    // have no layer. The rider, saddle, weapons and tail remain part of the original ink.
    sealed class MonsterGait
    {
        readonly LegDrawing[] _legs;
        readonly double[] _phases;
        readonly double _reach, _lift, _stance;

        MonsterGait(double reach, double lift, double stance, double[] phases, params LegDrawing[] legs)
        {
            _reach=reach; _lift=lift; _stance=stance; _phases=phases; _legs=legs;
        }
        static LegDrawing Leg(string joints, int hip, int knee, int paw)
        {
            return new LegDrawing(joints, hip, knee, paw);
        }
        static MonsterGait Two(double reach, double lift, params LegDrawing[] legs)
        {
            return new MonsterGait(reach,lift,.58,new[]{.5,0},legs);
        }
        static MonsterGait For(string id)
        {
            switch(id)
            {
                case "71004": return Two(.094,.07, // Copper Wolf, spear and shield
                    Leg("38,71 34,85 27,96",6,5,10),Leg("56,70 62,84 66,96",7,5,10));
                case "71005": return Two(.099,.083, // Dusk Wolf, paired blades
                    Leg("36,71 31,85 21,95",6,5,9),Leg("53,70 58,85 64,96",7,5,8));
                case "80005": return Two(.108,.082, // Fang Fist
                    Leg("23,72 18,84 11,96",8,6,11),Leg("46,72 51,85 60,96",8,6,9));
                case "80006": return Two(.067,.048, // Oak Crown under the floor-length mantle
                    Leg("29,83 28,91 26,96",6,5,7),Leg("55,83 58,91 61,96",6,5,8));
                case "80008": return Two(.097,.076, // Storm Mask
                    Leg("44,72 40,85 34,96",6,5,9),Leg("63,72 69,86 73,96",6,5,8));
                case "80010": return new MonsterGait(0,0,0,new double[0]); // Moon Oracle, feet covered
                case "80012": return Two(.083,.075, // Plague Wolf, satchel and vial stay attached
                    Leg("32,72 27,87 21,96",6,5,9),Leg("54,72 58,86 60,96",6,5,8));
                default: return null;
            }
        }
        static Rectangle Bounds(Pixels cel, int minAlpha)
        {
            int x0=cel.W, y0=cel.H, x1=-1, y1=-1;
            for (int y=0; y<cel.H; y++)
            for (int x=0; x<cel.W; x++)
            {
                if (((uint)cel.Data[y*cel.W+x] >> 24) < minAlpha) continue;
                x0=Math.Min(x0,x); x1=Math.Max(x1,x); y0=Math.Min(y0,y); y1=Math.Max(y1,y);
            }
            if (x1<x0) throw new InvalidDataException("Empty monster idle cel.");
            return Rectangle.FromLTRB(x0,y0,x1+1,y1+1);
        }
        static Pixels RobeStep(Pixels cel, Rectangle box, double phase)
        {
            var step = cel.Cut(0,0,cel.W,cel.H);
            double angle = 2*Math.PI*phase;
            for (int y=box.Y; y<Math.Min(cel.H,box.Bottom+3); y++)
            for (int x=box.X; x<box.Right; x++)
            {
                double u=(x-box.X)/(double)box.Width, v=(y-box.Y)/(double)box.Height;
                double hem=Smooth01((v-.56)/.42);
                double weight=hem*Smooth01((u-.19)/.08)*Smooth01((.83-u)/.18);
                double side=Math.Sin(angle+(u-.24)*Math.PI*2);
                // Alternate leading folds while the planted staff and the shoulders stay anchored.
                double dx=weight*box.Width*.07*side;
                double lift=weight*box.Height*.052*Math.Max(0,Math.Cos(angle+(u-.24)*Math.PI*2));
                step.Data[y*cel.W+x]=cel.Sample(x-dx,y+lift);
            }
            return step;
        }
        // Humanoid boss walk cycle from the approved battle reel. The leading hand
        // and planted foot pins give the two ankle positions on the idle drawing.
        static LegDrawing BossLeg(int foot, int hip, double width)
        {
            int knee = (int)(foot * .69 + hip * .31);
            return new LegDrawing(hip+",72 "+knee+",84 "+foot+",96", width*.72, width*.64, width);
        }

        public static Pixels Append(Pixels sheet, string template, P[] bossPins = null)
        {
            string id=template.Split('_')[0];
            var pawWalk=bossPins==null ? PawWalk.For(id) : null;
            var profile=bossPins==null && pawWalk==null ? For(id) : null;
            if (bossPins==null && pawWalk==null && profile==null) return sheet;
            int cell=sheet.W/12;
            if(sheet.H!=cell*3) throw new InvalidDataException("Expected idle, attack and defeat rows: "+template);
            var result=new Pixels(sheet.W,cell*4);
            Array.Copy(sheet.Data,result.Data,sheet.Data.Length);
            var cel=sheet.Cut(0,0,cell,cell);
            var box=Bounds(cel, bossPins==null ? 12 : 9);
            if (bossPins != null)
            {
                int front = (int)bossPins[1].X, back = (int)bossPins[3].X;
                double width = Math.Min(13, box.Height * 10.9 / box.Width);
                profile = Two(.095, .072, BossLeg(front, front+(back-front)/4, width),
                    BossLeg(back, back-(back-front)/5, width));
            }
            if (pawWalk!=null)
            {
                pawWalk.DrawRow(result,cel,box);
                return result;
            }
            var gait=profile._legs.Length==0 ? null : new WolfStride(cel,box,profile._legs,
                profile._reach,profile._lift,profile._stance,profile._phases);
            for (int f=0; f<12; f++)
            {
                double phase=f/12.0;
                var frame=gait!=null ? gait.Step(phase) : RobeStep(cel,box,phase);
                for (int y=0;y<cell;y++)
                    Array.Copy(frame.Data,y*cell,result.Data,(3*cell+y)*result.W+f*cell,cell);
            }
            return result;
        }
    }
}
