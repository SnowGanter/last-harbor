using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;

namespace LastHarbor {
sealed class FrostScene : Panel {
    readonly Timer timer=new Timer();
    readonly Stopwatch clock=Stopwatch.StartNew();
    public double? FixtureTime;
    public FrostScene(){
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
        timer.Interval=42;
        timer.Tick+=(s,e)=>{
            var f=FindForm();
            if(FixtureTime==null&&Visible&&f!=null&&f.WindowState!=FormWindowState.Minimized)
                Invalidate(new Rectangle(ClientSize.Width*45/100,0,ClientSize.Width*55/100,ClientSize.Height*83/100));
        };
        timer.Start();
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(Width>0&&Height>0)FrostFlight.Draw(e.Graphics,Width,Height,
               FixtureTime??(SystemInformation.IsMenuAnimationEnabled?clock.Elapsed.TotalSeconds:2.8));
    }
    protected override void Dispose(bool d){if(d)timer.Dispose();base.Dispose(d);}
}
static class FrostFlight {
    static Color Ice=Color.FromArgb(215,209,239,247), Blue=Color.FromArgb(107,166,192);
    static PointF P(float x,float y){return new PointF(x,y);}
    static PointF L(PointF a,PointF b,float t){return P(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);}
    static void Poly(Graphics g,Color c,params PointF[] r){using(var b=new SolidBrush(c))g.FillPolygon(b,r);}
    static void Line(Graphics g,Color c,float size,PointF a,PointF b){
        using(var p=new Pen(c,size)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawLine(p,a,b);}
    }
    static void D(Graphics g,Color c,float x,float y,float w,float h){using(var b=new SolidBrush(c))g.FillEllipse(b,x-w,y-h,w*2,h*2);}
    static void Lit(Graphics g,Color c,float x,float y,float w,float h){
        using(var p=new GraphicsPath()){p.AddEllipse(x-w,y-h,w*2,h*2);
            using(var b=new PathGradientBrush(p)){b.CenterColor=c;b.SurroundColors=new[]{Color.FromArgb(0,c)};g.FillPath(b,p);}
        }
    }
    static void Bone(Graphics g,PointF a,PointF b,float width,bool far){
        var shadow=far?Color.FromArgb(174,21,55,83):Color.FromArgb(226,20,51,72);
        var rim=far?Color.FromArgb(180,150,202,218):Ice;
        Line(g,shadow,width+3,P(a.X,a.Y+1),P(b.X,b.Y+1));
        Line(g,rim,width,a,b);D(g,rim,b.X,b.Y,width*.73f,width*.6f);
        var m=L(a,b,.28f);Line(g,Blue,Math.Max(1,width*.28f),m,L(a,b,.81f));
    }
    static void Wing(Graphics g,double fw,bool far){
        float span=(float)Math.Sin(fw);
        float rise=span*30f;
        PointF root=P(2,-9), elbow=P(22,-38-rise*.36f), wrist=P(55,-58-rise*.78f);
        PointF[] tips={P(26,-104-rise),P(83,-117-rise),P(122,-100-rise),P(144,-58-rise*.8f),
                       P(131,-19-rise*.46f),P(91,9-rise*.2f),P(53,17)};
        Color skin=far?Color.FromArgb(100,51,112,139):Color.FromArgb(175,27,88,125);
        Color veins=far?Color.FromArgb(92,124,185,198):Color.FromArgb(151,95,176,206);
        for(int i=0;i<tips.Length-1;i++){
            var left=tips[i];var right=tips[i+1];var mid=L(left,right,.5f);
            var notch=L(wrist,mid,((i%3==0)?.69f:.83f));
            using(var path=new GraphicsPath()){
                path.StartFigure();path.AddLine(wrist,left);
                path.AddBezier(left,L(left,wrist,.24f),L(notch,left,.25f),notch);
                path.AddBezier(notch,L(notch,right,.32f),L(right,wrist,.19f),right);
                path.AddLine(right,wrist);path.CloseFigure();
                using(var brush=new SolidBrush(skin))g.FillPath(brush,path);
            }
            var v=L(wrist,notch,.68f);
            Line(g,veins,.72f,L(wrist,left,.28f),v);
            Line(g,veins,.67f,L(wrist,left,.48f),L(v,left,.16f));
            Poly(g,Color.FromArgb(far?28:58,8,31,57),L(wrist,left,.12f),L(left,notch,.38f),L(wrist,notch,.74f));
        }
        for(int i=0;i<tips.Length;i++){
            var next=tips[i];var m=L(wrist,next,.61f);
            Bone(g,wrist,m,far?2.5f:3.4f,far);
            Bone(g,m,next,far?1.35f:1.8f,far);
            if(i<6)Poly(g,Ice,next,L(next,wrist,.09f),P(next.X+5,next.Y-4));
        }
        Bone(g,root,elbow,far?5:7,far);Bone(g,elbow,wrist,far?4:6,far);
        D(g,far?Blue:Ice,wrist.X,wrist.Y,5,4);
        Poly(g,far?Blue:Ice,wrist,P(wrist.X-4,wrist.Y-11),P(wrist.X+4,wrist.Y-6));
    }
    static void Cliffs(Graphics g){
        Color shade=Color.FromArgb(221,16,37,54), edge=Color.FromArgb(200,118,153,181);
        Poly(g,shade,P(954,0),P(1006,0),P(1006,600),P(915,600),P(927,482),
             P(964,429),P(975,330),P(961,284),P(979,249),P(979,156),P(955,97));
        Poly(g,Color.FromArgb(190,55,93,123),P(957,0),P(982,0),P(969,100),P(988,166),
             P(979,233),P(999,206),P(1000,0));
        Poly(g,Color.FromArgb(189,86,129,154),P(996,281),P(976,339),P(970,432),
             P(945,491),P(938,556),P(965,477),P(996,411));
        Line(g,edge,2,P(976,336),P(966,424));Line(g,edge,2,P(965,429),P(932,486));
        Line(g,Color.FromArgb(95,181,210,224),1,P(956,18),P(961,85));
        Poly(g,Color.FromArgb(178,31,64,86),P(504,0),P(677,0),P(666,37),P(648,12),P(631,59),
             P(622,25),P(607,44),P(605,11),P(572,25),P(563,55),P(548,17));
        Line(g,edge,1.4f,P(629,54),P(642,22));
    }
    static void Dragon(Graphics g,double t) {
        double period=t*2*Math.PI/10.1;
        float cx=765+(float)Math.Cos(period)*97,cy=237+(float)Math.Sin(period+.2f)*39;
        float flow=(float)Math.Sin(period);
        float facing=flow>=0?1f:-1f,profile=.42f+.58f*Math.Abs(flow);
        float scale=1.08f+.12f*(float)Math.Cos(period);
        var save=g.Save();
        g.TranslateTransform(cx,cy);g.RotateTransform((float)Math.Cos(period)*10f);g.ScaleTransform(scale*profile*facing,scale);
        double flap=t*2*Math.PI/1.8;
        Wing(g,-flap-.85f,true);
        var points=new PointF[16];
        for(int i=0;i<points.Length;i++){
            float x=-59+i*12.6f;
            float y=i<4?3-9*(float)Math.Sin(i*.82f):6+(i-4)*2.5f+
                          11*(float)Math.Sin(t*2.1-i*.48)*((i-3)/12f);
            points[i]=P(x,y);
        }
        for(int i=0;i<points.Length-1;i++){
            var a=points[i];var b=points[i+1];
            float r=i<7?5.5f:Math.Max(1.7f,6f-(i-7)*.63f);
            Bone(g,a,b,r,false);D(g,Ice,b.X,b.Y,r*.9f,r*.61f);
            Poly(g,Ice,P(a.X-3,a.Y-2),P(a.X+1,a.Y-(12-i*.57f)),P(a.X+4,a.Y));
            if(i>=3&&i<9){
                float q=18-Math.Abs(6-i)*2;var tip=P(a.X+q*.48f,a.Y+q);
                Bone(g,P(a.X,a.Y+2),P(a.X-3,a.Y+q*.62f),2.7f,false);
                Bone(g,P(a.X-3,a.Y+q*.62f),tip,1.9f,false);
                Bone(g,tip,P(tip.X+4,tip.Y-5),1.15f,false);
            }
        }
        Poly(g,Ice,points[15],P(149,points[15].Y-3),P(141,points[15].Y+6));
        for(int i=0;i<2;i++){
            var hip=points[6+i*2];var knee=P(hip.X+13,hip.Y+21-i*8);
            var shank=P(knee.X+22,knee.Y-1);
            Bone(g,hip,knee,3.6f,i==0);Bone(g,knee,shank,2.8f,i==0);
            for(int j=0;j<3;j++)Bone(g,shank,P(shank.X+10,shank.Y+j*4-2),1.2f,i==0);
        }
        Wing(g,flap,false);
        // Crest, eye socket, ice rim, open jaw and teeth.
        PointF[] skull={P(-53,-6),P(-64,-20),P(-80,-19),P(-93,-10),P(-108,-4),
                       P(-113,4),P(-99,11),P(-83,7),P(-69,11)};
        Poly(g,Color.FromArgb(213,17,48,71),skull);
        Poly(g,Ice,P(-54,-6),P(-63,-19),P(-80,-18),P(-91,-8),P(-109,-3),
             P(-112,4),P(-97,4),P(-82,1),P(-68,6));
        Poly(g,Color.FromArgb(140,88,160,195),P(-85,-15),P(-73,-14),P(-69,-1),P(-84,2));
        Poly(g,Ice,P(-67,-15),P(-56,-36),P(-46,-44),P(-47,-37),P(-55,-16),P(-52,-7));
        Poly(g,Blue,P(-81,-15),P(-82,-29),P(-77,-42),P(-72,-21));
        Poly(g,Ice,P(-62,-3),P(-48,2),P(-56,8));
        Bone(g,P(-75,6),P(-91,19),3.8f,false);Bone(g,P(-91,19),P(-109,13),2.1f,false);
        for(int j=0;j<6;j++){
            float x=-106+j*4.5f;
            Poly(g,Ice,P(x,4),P(x+2,4),P(x,9+j%2));
        }
        D(g,Color.FromArgb(233,18,43,63),-84,-6,7,4.5f);
        Lit(g,Color.FromArgb(182,51,210,253),-84,-6,15,11);
        D(g,Color.FromArgb(247,186,250,255),-84,-6,2.65f,1.8f);
        if(Math.Sin(t*1.6)>.60){
            for(int j=0;j<12;j++){
                float x=-115-j*4.4f,y=9+j*1.6f+(float)Math.Sin(t*7+j*.8f)*3;
                D(g,Color.FromArgb(Math.Max(12,132-j*9),121,223,246),x,y,3+j*.54f,1.6f+j*.4f);
            }
        }
        g.Restore(save);
    }
    public static void Draw(Graphics g,int w,int h,double t){
        var save=g.Save();
        g.ScaleTransform(w/1000f,h/600f);g.SmoothingMode=SmoothingMode.AntiAlias;
        g.SetClip(new RectangleF(443,0,557,516));
        Cliffs(g);Dragon(g,t);
        var r=new Random(5085);
        for(int j=0;j<92;j++){
            float x=450+(float)((r.NextDouble()*560-t*(18+j%19)+560*4000)%560);
            float y=(float)((r.NextDouble()*514+t*(15+j%12))%514);
            float q=(float)r.NextDouble()*.91f+.5f;
            Line(g,Color.FromArgb(42+(j%7)*9,190,225,238),q,P(x,y),P(x-2.4f-q,y+1.2f));
        }
        g.Restore(save);
    }
}
}

