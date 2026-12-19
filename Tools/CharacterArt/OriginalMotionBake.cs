using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// Offline cel compositor. All colours and silhouettes come from the approved transparent drawings.
internal static partial class OriginalMotionBake
{
    struct P
    {
        public double X, Y;
        public P(double x, double y) { X = x; Y = y; }
        public static P operator +(P a, P b) { return new P(a.X + b.X, a.Y + b.Y); }
        public static P operator -(P a, P b) { return new P(a.X - b.X, a.Y - b.Y); }
        public static P operator *(P a, double n) { return new P(a.X * n, a.Y * n); }
        public P Turn(double a) { return new P(X * Math.Cos(a) - Y * Math.Sin(a), X * Math.Sin(a) + Y * Math.Cos(a)); }
        public double Length { get { return Math.Sqrt(X * X + Y * Y); } }
    }
    static double Clamp(double x, double lo, double hi) { return Math.Max(lo, Math.Min(hi,x)); }
    static P Lerp(P a, P b, double k) { return a + (b-a)*k; }
    static P Pair(string s) { var a=s.Split(',').Select(int.Parse).ToArray();return new P(a[0],a[1]); }
    static double Angle(double a) { return Math.Atan2(Math.Sin(a), Math.Cos(a)); }

    sealed class Pixels
    {
        public int W,H;
        public int[] Data;
        public Pixels(int w,int h) { W=w;H=h;Data=new int[w*h]; }
        public Pixels(string file)
        {
            using(var bm=new Bitmap(file)){
                W=bm.Width; H=bm.Height;Data=new int[W*H];
                var locked=bm.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                Marshal.Copy(locked.Scan0,Data,0,Data.Length);bm.UnlockBits(locked);
            }
        }
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var bm=new Bitmap(W,H,PixelFormat.Format32bppPArgb)){
                var locked=bm.LockBits(new Rectangle(0,0,W,H),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                Marshal.Copy(Data,0,locked.Scan0,Data.Length);bm.UnlockBits(locked);
                bm.Save(path,ImageFormat.Png);
            }
        }
        public Pixels Cut(int x,int y,int w,int h)
        {
            var cut=new Pixels(w,h);
            for(int j=0;j<h;j++)Array.Copy(Data,(y+j)*W+x,cut.Data,j*w,w);
            return cut;
        }
        int At(int x,int y){return x>=0&&x<W&&y>=0&&y<H?Data[y*W+x]:0;}
        public static int MixForInk(int a,int b,int t)
        {
            int s=256-t;
            uint u=(uint)a,v=(uint)b;
            uint rb=(((u&0xff00ff)*((uint)s)+(v&0xff00ff)*((uint)t)+0x800080)>>8)&0xff00ff;
            uint ag=(((((u>>8)&0xff00ff)*(uint)s+((v>>8)&0xff00ff)*(uint)t+0x800080)>>8)&0xff00ff)<<8;
            return (int)(rb|ag);
        }
        public int Sample(double x,double y)
        {
            if(x<=-1||y<=-1||x>=W||y>=H)return 0;
            int l=(int)Math.Floor(x),t=(int)Math.Floor(y);
            int fx=(int)((x-l)*256),fy=(int)((y-t)*256);
            return MixForInk(MixForInk(At(l,t),At(l+1,t),fx),MixForInk(At(l,t+1),At(l+1,t+1),fx),fy);
        }
    }

    sealed class Pose
    {
        public Pixels Ink;
        public P Origin,Head,Hand,Tip,Foot,Hip;
        public double Scale;
        public P Pin(P percent) { return Origin+new P(Ink.W*percent.X*.01,Ink.H*percent.Y*.01)*Scale; }
    }

    // A rigid local frame for each piece. Grip and tip share a rotation around the hand.
    struct Bone
    {
        public P From,To;
        public double Cos,Sin,Radius;
        public Bone(P from,P to,double radians,double radius)
        {From=from;To=to;Cos=Math.Cos(-radians);Sin=Math.Sin(-radians);Radius=radius;}
    }
    static Bone[] AttackRig(Pose a,Pose b,bool fromStrike,double t,double load,double settle,string family,int size)
    {
        var src=fromStrike?b:a;
        bool ranged=family=="bow"||family=="gun"||family=="staff"||family=="toss";
        bool beast=family=="bite"||family=="rider";
        double push=(beast?.053:ranged?.018:.039)*size;
        var loadHead=new P(push*(load+.60*settle),size*((beast?.040:.020)*load+.014*settle));
        var loadHand=new P(push*(1.55*load+1.22*settle),
            size*((family=="hammer"?-.083:family=="blade"?-.042:.018)*load-.026*settle));
        var head=Lerp(a.Head,b.Head,t)+loadHead;
        var hand=Lerp(a.Hand,b.Hand,t)+loadHand;
        var hip=Lerp(a.Hip,b.Hip,t)+loadHead*.38;
        var va=a.Tip-a.Hand;var vb=b.Tip-b.Hand;
        double swing=family=="toss" ? 0 : Angle(Math.Atan2(vb.Y,vb.X)-Math.Atan2(va.Y,va.X));
        double cock=family=="hammer"?.51:family=="blade"?.37:family=="spear"?.16:ranged?.07:.12;
        double rot=swing*(t-(fromStrike?1:0))+cock*load+(ranged?.065:.18)*settle;
        var tip=hand+(src.Tip-src.Hand).Turn(rot);
        var faceSide=new P(size*.092,0);
        var headDown=new P(0,size*.072);
        double faceAngle=(beast?.05:.032)*load;
        return new[]{
            new Bone(src.Head,head,faceAngle,.18),new Bone(src.Head+faceSide,head+faceSide.Turn(faceAngle),faceAngle,.145),
            new Bone(src.Head-faceSide,head-faceSide.Turn(faceAngle),faceAngle,.145),
            new Bone(src.Head-headDown,head-headDown.Turn(faceAngle),faceAngle,.14),
            new Bone(src.Hip,hip,0,.135),
            new Bone(src.Foot,Lerp(a.Foot,b.Foot,t),0,.145),
            new Bone(src.Hand,hand,rot,.128),new Bone(src.Tip,tip,rot,.13),
            new Bone(Lerp(src.Hand,src.Tip,.55),Lerp(hand,tip,.55),rot,.12)
        };
    }
    static P Inverse(P p,Bone[] bones,int cell)
    {
        double dx=0,dy=0,sum=0;
        foreach(var bone in bones){
            double x=p.X-bone.To.X,y=p.Y-bone.To.Y;
            double d=(x*x+y*y)/(bone.Radius*bone.Radius*cell*cell)+.024;
            double w=1/(d*d*d);
            dx+=(bone.From.X+bone.Cos*x-bone.Sin*y-p.X)*w;
            dy+=(bone.From.Y+bone.Sin*x+bone.Cos*y-p.Y)*w;
            sum+=w;
        }
        return new P(p.X+dx/sum,p.Y+dy/sum);
    }
    static void Draw(Pixels sheet,int col,int row,int cell,Pose src,Bone[] rig,double breath=0,double dy=0,int margin=0)
    {
        // The idle breath displaces the shoulders at subpixel scale. The bottom third is planted.
        int stride=cell+2*margin;
        for(int y=-margin;y<cell+margin;y++){
            double rise=breath*Clamp((src.Origin.Y+src.Ink.H*src.Scale*.68-y)/(src.Ink.H*src.Scale*.22),0,1);
            for(int x=-margin;x<cell+margin;x++){
                var p=new P(x+.5,y+.5-dy+rise);
                if(rig!=null)p=Inverse(p,rig,cell);
                double sx=(p.X-src.Origin.X)/src.Scale-.5,sy=(p.Y-src.Origin.Y)/src.Scale-.5;
                sheet.Data[(row*stride+y+margin)*sheet.W+col*stride+x+margin]=src.Ink.Sample(sx,sy);
            }
        }
    }
    static void CopyFrame(Pixels sheet,int srcX,int srcY,int toX,int toY,int s)
    {
        for(int y=0;y<s;y++)Array.Copy(sheet.Data,(srcY*s+y)*sheet.W+srcX*s,sheet.Data,(toY*s+y)*sheet.W+toX*s,s);
    }
    static Pose[] Place(Pixels[] arts,P[] pins,int cell,double idleHeight,double floor,string family)
    {
        var poses=arts.Select(im=>new Pose{Ink=im}).ToArray();
        var rest=poses[0];double scale=cell*idleHeight/rest.Ink.H;
        // Align the planted foot. Keep the original scale relationship between all drawings.
        P plant=new P((pins[3].X*.01-.5)*rest.Ink.W*scale+cell*.5,cell*floor-(1-pins[3].Y*.01)*rest.Ink.H*scale);
        for(int i=0;i<poses.Length;i++){
            var p=poses[i];p.Scale=scale;
            if(i<=1){
                int offset=i*4;P foot=pins[offset+3];
                p.Origin=plant-new P(foot.X*.01*p.Ink.W,foot.Y*.01*p.Ink.H)*scale;
                p.Head=p.Pin(pins[offset]);p.Hand=p.Pin(pins[offset+1]);p.Tip=p.Pin(pins[offset+2]);p.Foot=p.Pin(foot);
                p.Hip=Lerp(p.Head,p.Foot,family=="rider"?.65:.60);
            }else{
                p.Origin=new P((cell-p.Ink.W*scale)*.5,cell*floor-p.Ink.H*scale);
                p.Head=p.Pin(pins[0]);p.Hand=p.Pin(pins[1]);p.Tip=p.Pin(pins[2]);p.Foot=p.Pin(pins[3]);
                p.Hip=Lerp(p.Head,p.Foot,.60);
            }
        }
        // Allow space for a thrust before the resting body; keep one independent uniform scale.
        double left=poses.Min(p=>p.Origin.X),right=poses.Max(p=>p.Origin.X+p.Ink.W*p.Scale);
        double top=poses.Min(p=>p.Origin.Y),bottom=poses.Max(p=>p.Origin.Y+p.Ink.H*p.Scale);
        double fit=Math.Min(1,Math.Min((cell*.94)/(right-left),(cell*.945)/(bottom-top)));
        double tx=Clamp(0,cell*.032-left*fit,cell*.968-right*fit);
        double ty=Clamp(cell*floor*(1-fit),cell*.025-top*fit,cell*.975-bottom*fit);
        var shift=new P(tx,ty);
        foreach(var p in poses){p.Origin=p.Origin*fit+shift;p.Head=p.Head*fit+shift;p.Hand=p.Hand*fit+shift;p.Tip=p.Tip*fit+shift;p.Foot=p.Foot*fit+shift;p.Hip=p.Hip*fit+shift;p.Scale*=fit;}
        return poses;
    }
    static readonly double[] Breath={0,0,.12,.38,.68,.93,1,.89,.60,.29,.07,0};
    static readonly double[] Action={0,.04,.20,.68,1,1,.93,.75,.47,.26,.09,0};
    static readonly double[] Load={0,.58,1,.25,0,0,0,0,0,0,0,0};
    static readonly double[] Settle={0,0,0,0,0,-.6,-.84,-.50,.1,.22,.09,0};
    static Pixels FitSequence(Pixels padded,int cols,int rows,int cell,int margin)
    {
        int stride=cell+2*margin,left=stride,top=stride,right=0,bottom=0;
        for(int y=0;y<padded.H;y++)for(int x=0;x<padded.W;x++)
        {
            if(((uint)padded.Data[y*padded.W+x]>>24)<3)continue;
            int u=x%stride,v=y%stride;
            left=Math.Min(left,u);top=Math.Min(top,v);right=Math.Max(right,u+1);bottom=Math.Max(bottom,v+1);
        }
        if(left==0||top==0||right==stride||bottom==stride)throw new InvalidDataException("Pose exceeds overscan.");
        double scale=Math.Min(1,Math.Min((cell-5.0)/(right-left),(cell-5.0)/(bottom-top)));
        double tx=Clamp(-margin*scale,2.5-left*scale,cell-2.5-right*scale);
        double ty=Clamp(-margin*scale+cell*(1-scale),2.5-top*scale,cell-2.5-bottom*scale);
        var sheet=new Pixels(cols*cell,rows*cell);
        for(int r=0;r<rows;r++)for(int f=0;f<cols;f++)
        for(int y=0;y<cell;y++)for(int x=0;x<cell;x++)
            sheet.Data[(r*cell+y)*sheet.W+f*cell+x]=padded.Sample(f*stride+(x+.5-tx)/scale-.5,r*stride+(y+.5-ty)/scale-.5);
        return sheet;
    }
    static Pixels Sheet(Pixels[] arts,Pixels released,P[] pins,bool enemy,bool camp,string family,int cell,double idleHeight,double floor)
    {
        var wolf = WolfProfile.For(family);
        if (wolf != null) family = "bite";
        var poses=Place(arts,pins,cell,idleHeight,floor,family);int cols=camp?8:12,rows=camp?1:enemy?3:6;
        int margin=camp?0:cell/4,stride=cell+2*margin;
        var sheet=new Pixels(stride*cols,stride*rows);
        for(int f=0;f<cols;f++)Draw(sheet,f,0,cell,poses[0],null,.004*cell*Breath[(int)Math.Round(f*11.0/(cols-1))],0,margin);
        if(camp)return sheet;
        for(int f=0;f<12;f++){
            if(f==0||f==11){CopyFrame(sheet,0,0,f,1,stride);continue;}
            bool strike=f>=(family=="toss"?4:3)&&f<=(wolf == null ? 8 : 7);
            double travel = wolf == null ? Action[f] : wolf.AttackTravel(f);
            double load = wolf == null ? Load[f] : Load[f] * wolf.Crouch;
            var rig=AttackRig(poses[0],poses[1],strike,travel,load,Settle[f],family,cell);
            var drawing=poses[strike?1:0];
            if(strike&&released!=null&&f>=4)drawing.Ink=released;
            if (strike && wolf != null) drawing.Ink = wolf.Bite(arts[1], f);
            Draw(sheet,f,1,cell,drawing,rig,0,0,margin);
            poses[1].Ink=arts[1];
        }
        for(int r=2;r<rows;r++)for(int f=0;f<12;f++){
            if(f==0 || (!enemy && (r==2||r==3) && f==11)){CopyFrame(sheet,0,0,f,r,stride);continue;}
            bool terminal=enemy||r>=4;
            int key=enemy?2:r<=3?2:r-1;
            bool drawn=f>=3 && (terminal||f<=8);
            var p=poses[drawn?key:0];
            double gesture=drawn ? new[]{0,0,0,.64,1,.84,.52,.28,.10,.035,0,0}[f] : Load[f]*-.48;
            var arc=new P((terminal?.008:-.016)*cell*gesture,
                (r==5||enemy?.016:-.021)*cell*gesture);
            var hand=arc*(r==2?1.75:1.12);
            var rig=new[]{new Bone(p.Head,p.Head+arc,0,.25),new Bone(p.Hip,p.Hip+arc*.38,0,.14),
                new Bone(p.Foot,p.Foot,0,.18),new Bone(p.Hand,p.Hand+hand,0,.14),
                new Bone(p.Tip,p.Tip+hand,0,.13)};
            double lift=!enemy && r==3 ? -cell*.025*Math.Sin(Math.PI*f/11) : 0;
            Draw(sheet,f,r,cell,p,rig,0,lift,margin);
        }
        return FitSequence(sheet,cols,rows,cell,margin);
    }
    // The two approved bow drawings contain the nocked arrow and drawn string on a single cel.
    // Lift just those strokes, then ink the string in its released position at the same bow tips.
    static Pixels Release(Pixels source,string key)
    {
        bool bow=key.StartsWith("10102_")||key.StartsWith("10403_");
        bool bomb=key.StartsWith("10302_"),sling=key.StartsWith("10203_");
        if(!bow&&!bomb&&!sling)return null;
        var cel=source.Cut(0,0,source.W,source.H);
        if(bomb){
            for(int y=0;y<cel.H;y++)for(int x=0;x<cel.W*.245;x++)cel.Data[y*cel.W+x]=0;
            return cel;
        }
        double w=cel.W,h=cel.H;
        bool wind=key.StartsWith("10403_");
        P upper=bow?(wind?new P(.37*w,.164*h):new P(.315*w,.145*h)):new P(.065*w,.410*h);
        P lower=bow?(wind?new P(.31*w,.859*h):new P(.338*w,.833*h)):new P(.117*w,.478*h);
        P nock=bow?(wind?new P(.516*w,.470*h):new P(.582*w,.466*h)):new P(.681*w,.556*h);
        var erase=new bool[cel.W*cel.H];
        Action<P,P,double> mask=(a,b,r)=>{
            P delta=b-a;double len=delta.Length;
            for(int y=(int)Math.Max(0,Math.Min(a.Y,b.Y)-r-1);y<Math.Min(h,Math.Max(a.Y,b.Y)+r+1);y++)
            for(int x=(int)Math.Max(0,Math.Min(a.X,b.X)-r-1);x<Math.Min(w,Math.Max(a.X,b.X)+r+1);x++){
                P v=new P(x+.5,y+.5)-a;double u=Clamp((v.X*delta.X+v.Y*delta.Y)/(len*len),0,1);
                if((v-delta*u).Length<r)erase[y*cel.W+x]=true;
            }
        };
        mask(upper,nock,w*.010);mask(lower,nock,w*.010);
        if(bow){
            double shaftY=wind?.477:.458;
            mask(new P((wind?.21:.18)*w,shaftY*h),nock,w*.016);
            for(int y=(int)((shaftY-.059)*h);y<(shaftY+.062)*h;y++)
                for(int x=0;x<(wind?.167:.145)*w;x++)cel.Data[y*cel.W+x]=0;
        }
        int[] original=(int[])cel.Data.Clone();
        for(int y=0;y<cel.H;y++)for(int x=0;x<cel.W;x++){
            int at=y*cel.W+x;if(!erase[at])continue;
            // Restore from the nearest clean side of the narrow original ink stroke.
            for(int d=1;d<22;d++){
                int[] near={y>=d?at-d*cel.W:-1,y+d<h?at+d*cel.W:-1,x>=d?at-d:-1,x+d<w?at+d:-1};
                int nearest=Array.Find(near,i=>i>=0&&!erase[i]);
                if(nearest>0){cel.Data[at]=original[nearest];break;}
            }
        }
        if(bow){
            P line=lower-upper;double len=line.Length;
            for(int y=0;y<cel.H;y++)for(int x=0;x<cel.W;x++){
                P v=new P(x+.5,y+.5)-upper;double u=(v.X*line.X+v.Y*line.Y)/(len*len);
                if(u<0||u>1)continue;
                double dist=(v-line*u).Length;
                if(dist>.95)continue;
                int at=y*cel.W+x;cel.Data[at]=Pixels.MixForInk(cel.Data[at],unchecked((int)0xff65503f),(int)(256*Clamp(1.45-dist,0,1)));
            }
        }
        return cel;
    }
    static void Main(string[] a)
    {
        string key=a[0],family=a[1],root=a[2],outDir=a[3];bool enemy=a[4]=="Monster",hero=a[4]=="Hero";
        var pins=a.Skip(5).Take(8).Select(Pair).ToArray();
        bool edited=a.Skip(13).Contains("edited");
        string template=(a.Skip(13).FirstOrDefault(p=>p.StartsWith("template=")) ?? "template="+key).Substring(9);
        if(pins.Length!=8)throw new InvalidDataException("Eight pose pins required: "+key);
        var master=new Pixels(Path.Combine(root,"KeyArt",key+".png"));int count=enemy?3:5,pitch=master.W/count;
        var t=Path.Combine(root,"Template",key);
        var wh=File.ReadAllLines(Path.Combine(t,"poses.txt")).Select(Pair).ToArray();
        var drawings=new Pixels[count];
        if(master.W%count!=0)throw new InvalidDataException("Expected equal-width pose cells.");
        for(int i=0;i<count;i++){
            int w=(int)wh[i].X,h=(int)wh[i].Y;
            if(!edited){drawings[i]=master.Cut(i*pitch+(pitch-w)/2,master.H-8-h,w,h);continue;}
            int left=pitch,top=master.H,right=0,bottom=0;
            for(int y=0;y<master.H;y++)for(int x=0;x<pitch;x++)
                if(((uint)master.Data[y*master.W+i*pitch+x]>>24)>8){
                    left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+1);bottom=Math.Max(bottom,y+1);
                }
            if(left>=right||top>=bottom)throw new InvalidDataException("Empty pose cell: "+i);
            drawings[i]=master.Cut(i*pitch+left,top,right-left,bottom-top);
        }
        if (enemy && a.Skip(13).Contains("humanoid"))
        {
            var poses = Sheet(drawings, null, pins, true, false, family, 160, .61, .95);
            MonsterGait.Append(poses, template, pins).Save(Path.Combine(outDir, "UnitMotion", key+".png"));
            master.Cut(0, 0, pitch, master.H).Save(Path.Combine(outDir, "Units", key+".png"));
            return;
        }
        var bounds=File.ReadAllLines(Path.Combine(t,"UnitMotion.txt"));
        int oldCell=int.Parse(bounds[0].Split(',')[1])/(enemy?3:6);
        int[] idle=bounds[1].Split(',').Select(int.Parse).ToArray();
        double height=Clamp((double)idle[3]/oldCell*1.08,.48,.84),floor=Clamp((double)(idle[1]+idle[3])/oldCell,.84,.966);
        var sheet=Sheet(drawings,edited?null:Release(drawings[1],key),pins,enemy,false,family,160,height,floor);
        if(enemy) sheet=MonsterGait.Append(sheet,template);
        sheet.Save(Path.Combine(outDir,"UnitMotion",key+".png"));
        if(hero)Sheet(drawings,null,pins,false,true,family,192,height,floor).Save(Path.Combine(outDir,"UnitMotion/Camp",key+".png"));
        int[] pr=File.ReadAllLines(Path.Combine(t,"Units.txt"))[1].Split(',').Select(int.Parse).ToArray();
        var portrait=new Pixels(520,520);var ink=drawings[0];double ps=Math.Min(Math.Min(pr[3]*1.06/ink.H,492.0/ink.W),490.0/ink.H);
        var pp=new Pose{Ink=ink,Scale=ps,Origin=new P((520-ink.W*ps)/2,Math.Min(510,pr[1]+pr[3])-ink.H*ps)};
        Draw(portrait,0,0,520,pp,null);portrait.Save(Path.Combine(outDir,"Units",key+".png"));
    }
}
