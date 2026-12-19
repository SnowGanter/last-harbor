using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Linq;
using System.Text.RegularExpressions;

[assembly: AssemblyTitle("Последняя пристань")]
[assembly: AssemblyDescription("Last Harbor Windows Launcher")]
[assembly: AssemblyProduct("Последняя пристань")]
[assembly: AssemblyVersion("0.4.0.0")]
[assembly: AssemblyFileVersion("0.4.0.0")]

namespace LastHarbor {
static class Program {
    [STAThread]
    static int Main(string[] args) {
        try {
            if(args.Length==1&&args[0]=="--check"){
                using(var art=Art.Paint(960,570))
                    Console.WriteLine("EXE OK; embedded art "+art.Width+"x"+art.Height+
                       "; no network/installation/client start; distribution="+((CleanPin.Ready&&GitHubTrust.Ready)?"pinned":"not configured"));
                return 0;
            }
#if FIXTURE
            if(args.Length==1&&args[0]=="--self-test"){Checks.Run();return 0;}
            if(args.Length==1&&args[0]=="--render-fixture"){
                Application.EnableVisualStyles();
                using(var f=new Harbor(true)){
                    f.Size=new Size(976,609);f.ShowInTaskbar=false;
                    f.StartPosition=FormStartPosition.Manual;
                    f.Location=new Point(-30000,-30000);f.Opacity=0;
                    f.Show();f.PerformLayout();Application.DoEvents();f.Update();
                    var folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"r04-frames");
                    Directory.CreateDirectory(folder);
                    for(int i=0;i<24;i++){
                        f.SetFixtureTime(.70+i*.235);
                        using(var image=new Bitmap(f.Width,f.Height)){
                            f.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                            image.Save(Path.Combine(folder,("frame-"+i.ToString("D2")+".png")),ImageFormat.Png);
                        }
                    }

                }
                return 0;
            }
#endif
            if(args.Length!=0)return 2;
            bool first;
            using(var lockApp=new Mutex(true,@"Local\LastHarbor.R03.Launcher",out first)){
                if(!first)return 0;
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Harbor(false));
            }
            return 0;
        }catch(Exception){
            if(args.Length==0)MessageBox.Show("Лаунчер не открылся. Проверь, что Windows обновлена.","Последняя пристань",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}

sealed class Harbor:Form {
    readonly FrostScene surface=new FrostScene();
    readonly Label title=new Label(), intro=new Label(), text=new Label(), footer=new Label();
    readonly ProgressBar progress=new ProgressBar();
    readonly Button primary=new Button(), secondary=new Button();
    readonly bool fixture;
    readonly string home=Install.DefaultHome;
    string installed;
    bool local, busy, closing, friends;
    CancellationTokenSource active;
    Image backdrop;
    static readonly string Root=LocalProject.Root;
    static readonly Color Paper=Color.FromArgb(236,234,224), Mist=Color.FromArgb(188,205,216);
    static readonly Color Amber=Color.FromArgb(224,177,105), Slate=Color.FromArgb(33,55,70);
    public Harbor(bool fixture) {
        this.fixture=fixture;
        Text="Последняя пристань";ClientSize=new Size(960,570);
        MinimumSize=new Size(850,550);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(15,26,37);AutoScaleMode=AutoScaleMode.Dpi;
        DoubleBuffered=true; Icon=SystemIcons.Application;
        surface.Dock=DockStyle.Fill;surface.BackgroundImageLayout=ImageLayout.Stretch;
        backdrop=Art.Paint(1220,730);surface.BackgroundImage=backdrop; Controls.Add(surface);
        DesignerLabel(title,"Georgia",42,Paper);DesignerLabel(intro,"Segoe UI",11,Mist);
        DesignerLabel(text,"Segoe UI",10,Mist);DesignerLabel(footer,"Segoe UI",9,Mist);
        StyleButton(primary,true);StyleButton(secondary,false);
        primary.Click+=Primary;secondary.Click+=Secondary;
        progress.Style=ProgressBarStyle.Continuous;progress.AccessibleName="Ход установки";
        foreach(var c in new Control[]{title,intro,text,footer,primary,secondary,progress})surface.Controls.Add(c);
        surface.Resize+=(s,e)=>LayoutStage();
        FormClosing+=(s,e)=>{if(busy){closing=true;if(active!=null)active.Cancel();e.Cancel=true;}};
        if(!fixture){
            local=LocalProject.Usable;
            if(CleanPin.Ready){
                try{string next=SetupFlow.SelectedRoot();if(next!=null)installed=SetupFlow.ReadyInstall(next);}
                catch{installed=null;}
            }
        }
        RefreshPage();LayoutStage();
    }
    internal void SetFixtureTime(double value){ surface.FixtureTime=value; surface.Invalidate(); }
    void DesignerLabel(Label l,string font,float pt,Color c){
        l.ForeColor=c;l.Font=new Font(font,pt,FontStyle.Regular,GraphicsUnit.Point);
        l.BackColor=Color.Transparent;l.UseCompatibleTextRendering=true;
    }
    void StyleButton(Button b,bool fill) {
        b.Font=new Font("Segoe UI",11,FontStyle.Bold); b.FlatStyle=FlatStyle.Flat;
        b.FlatAppearance.BorderSize=fill?0:1;
        b.FlatAppearance.BorderColor=Color.FromArgb(93,121,136);
        b.FlatAppearance.MouseOverBackColor=fill?Color.FromArgb(246,202,129):Color.FromArgb(50,77,92);
        b.BackColor=fill?Amber:Slate;b.ForeColor=fill?Color.FromArgb(25,31,38):Paper;
        b.Cursor=Cursors.Hand;b.UseVisualStyleBackColor=false;
    }
    void LayoutStage(){
        var w=surface.ClientSize.Width;var h=surface.ClientSize.Height;
        if(w<10||h<10)return;
        int x=Math.Max(38,w*7/100), top=Math.Max(30,h*14/100), width=Math.Max(350,w*48/100);
        title.SetBounds(x-4,top,Math.Min(510,w-x),154);
        intro.SetBounds(x,top+156,width,61);
        primary.SetBounds(x,top+232,240,48);
        secondary.SetBounds(x,top+290,240,44);
        progress.SetBounds(x,top+351,Math.Min(width,365),12);
        text.SetBounds(x,top+371,width,70);
        footer.SetBounds(x,h-37,width,30);
    }
    void RefreshPage(){
        var ready=local||installed!=null;
        title.Text=friends?"Играть\nс друзьями":"Последняя\nпристань";
        intro.Text=friends?"Только в частной сети: Radmin VPN,\nTailscale или локальная сеть.":
            "Там, где ещё горит свет.\nКлиент WoW 3.3.5a";
        primary.Text=friends?"Назад":ready?"Играть":"Установить";
        secondary.Text="Играть с друзьями";
        secondary.Visible=ready&&!friends || busy;
        progress.Visible=busy;
        if(!busy){
            text.Text=friends?"Список друзей пока недоступен.\nЧастный сервер не подключён.":
                ready?(local?"Локальная сборка найдена.":"Игровой клиент установлен."):
                (CleanPin.Ready&&GitHubTrust.Ready)?"Клиент из .torrent, патчи и сервер из GitHub.":
                                          "Клиент из .torrent, патчи и сервер из GitHub.\nПодтверждённый выпуск ещё не подключён.";
        }
        footer.Text="Версия лаунчера 0.4  /  Windows 10–11";
        primary.AccessibleName=primary.Text;secondary.AccessibleName=secondary.Text;
    }
    async void Primary(object o,EventArgs e){
        if(busy)return;
        if(friends){friends=false;RefreshPage();return;}
        if(local){await LocalPlay();return;}
        if(installed!=null){
            text.Text="Клиент и файлы сервера готовы. Первый запуск нового\nсерверного профиля ещё не подтверждён.";
            return;
        }
        if(!CleanPin.Ready||!GitHubTrust.Ready){
            text.Text="Установка ждёт утверждённый эталон клиента 12340 и GitHub Release патчей.";
            return;
        }
        try{
            string root=SetupFlow.SelectedRoot();
            if(root==null){
                using(var folder=new FolderBrowserDialog{Description="Куда установить Последнюю пристань"}){
                    if(folder.ShowDialog(this)!=DialogResult.OK)return;
                    root=SetupFlow.ValidateRoot(folder.SelectedPath);
                }
            }
            string torrent=SetupFlow.SelectedTorrent(root);
            TorrentInfo meta;
            if(File.Exists(torrent)){meta=TorrentReader.ReadFile(torrent);}
            else using(var f=new OpenFileDialog{Filter="BitTorrent (*.torrent)|*.torrent",Title="Выбери .torrent чистого клиента 12340"}){
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                meta=TorrentReader.ReadFile(f.FileName);
            }
            Guard.Is(Guard.Hash(meta.Raw)==CleanPin.TorrentSha,"Этот .torrent не совпадает с утверждённым выпуском.");
            if(!File.Exists(torrent)){
                if(MessageBox.Show(this,"Скачать разрешённый клиент через qBittorrent? Торрент-клиент может также раздавать части.",
                   "Установить игру",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
                SetupFlow.SaveRoot(root); Guard.Inspect(torrent); File.WriteAllBytes(torrent,meta.Raw);
            }
            // A resumed job sticks to the chosen install folder and saved .torrent, not a new default.
            string qb=SetupFlow.ExistingQb();
            busy=true;active=new CancellationTokenSource();var ct=active.Token;
            RefreshPage();primary.Enabled=false;secondary.Text="Пауза";progress.Style=ProgressBarStyle.Marquee;
            string outcome=null;
            try{
                string last=null;int old=-2;
                installed=await Task.Run(()=>SetupFlow.Auto(root,meta,qb,(phase,value)=>{
                    if(last==phase&&old==value)return;last=phase;old=value;
                    if(!IsDisposed)BeginInvoke((Action)(()=>{
                        text.Text=phase;
                        progress.Style=value<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
                        if(value>=0)progress.Value=Math.Min(100,value);
                    }));
                },ct),ct);
                outcome="Клиент 12340, патчи и файлы сервера установлены.";
            }catch(Exception ex){
                outcome=ct.IsCancellationRequested?"Пауза проверки. qBittorrent остаётся под твоим управлением. Нажми «Установить» для продолжения.":
                  ex is InstallError?ex.Message:"Установка прервалась. Проверь подключение и нажми «Установить» снова.";
            }finally{
                busy=false;primary.Enabled=true;active.Dispose();active=null;RefreshPage();text.Text=outcome;
                if(closing)Close();
            }
        }catch(Exception ex){text.Text=ex is InstallError?ex.Message:"Не удалось прочитать папку или файл .torrent.";}
    }

    void Secondary(object o,EventArgs e) {
        if(busy){if(active!=null)active.Cancel();return;}
        friends=true;RefreshPage();
    }
    static string Gate(string verb,int seconds){
        Guard.Is(verb=="status"||verb=="start","Недопустимая команда WoW.");
        var si=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                      "/d /c \".\\WoW-Preview.cmd "+verb+"\""){
                      WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var proc=Process.Start(si)){
            var lines=proc.StandardOutput.ReadToEndAsync();
            Guard.Is(proc.WaitForExit(seconds*1000),"Сервер ещё не подтвердил готовность. Клиент не открыт.");
            var matches=Regex.Matches(lines.GetAwaiter().GetResult(),"^(ONLINE|OFFLINE|STARTING|STOPPING):",RegexOptions.Multiline);
            Guard.Is(matches.Count==1&&(proc.ExitCode==0||(proc.ExitCode==2&&matches[0].Groups[1].Value=="STARTING")),
                     "Сервер не прошёл штатную проверку. Клиент не открыт.");
            return matches[0].Groups[1].Value;
        }
    }
    async Task LocalPlay(){
        busy=true;primary.Enabled=false;secondary.Enabled=false;text.Text="Проверяю готовность локального мира…";
        try {
            string report=await Task.Run(()=>{
                string exe=Path.Combine(Root,@"client\CircleL\Wow.exe");
                Guard.Inspect(exe);Guard.Inspect(Path.Combine(Root,"WoW-Preview.cmd"));
                string state=Gate("status",100);
                if(state=="OFFLINE")state=Gate("start",620);
                Guard.Is(state=="ONLINE"||state=="STARTING","Локальный мир не готов. Клиент не открыт.");
                for(int i=0;i<15;i++){
                    if(state=="STARTING")Thread.Sleep(3000);
                    state=Gate("status",100);
                    if(state=="ONLINE")break;
                    Guard.Is(state=="STARTING","Сервер не подтвердил ONLINE. Клиент не открыт.");
                }
                Guard.Is(state=="ONLINE","Сервер загружается. Клиент не открыт.");
                var existing=Process.GetProcessesByName("Wow");
                try{
                    foreach(var p in existing)
                        try{if(String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))
                            return "Локальный мир готов. Этот клиент уже открыт."; }
                        catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
                }finally{foreach(var p in existing)p.Dispose();}
                using(var started=Process.Start(new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false})){}
                return "Локальный мир готов. Клиент открыт.";
            });
            text.Text=report;
        }catch(Exception ex){text.Text=ex is InstallError?ex.Message:"Не удалось открыть локальный клиент.";}
        finally{busy=false;primary.Enabled=true;secondary.Enabled=true;if(closing)Close();}
    }
    protected override void Dispose(bool disposing){
        if(disposing&&backdrop!=null){surface.BackgroundImage=null;backdrop.Dispose();backdrop=null;}
        base.Dispose(disposing);
    }
}

static class Art {
    static PointF Pt(float x,float y){return new PointF(x,y);}
    static void Poly(Graphics g,Color c,params PointF[] p){using(var b=new SolidBrush(c))g.FillPolygon(b,p);}
    static void Line(Graphics g,Color c,float weight,float xa,float ya,float xb,float yb) {
        using(var p=new Pen(c,weight))g.DrawLine(p,xa,ya,xb,yb);
    }
    static void Disk(Graphics g,Color c,float x,float y,float rx,float ry){
        using(var b=new SolidBrush(c))g.FillEllipse(b,x-rx,y-ry,rx*2,ry*2);
    }
    static void Glow(Graphics g,Color col,float x,float y,float rx,float ry) {
        using(var path=new GraphicsPath()) {
            path.AddEllipse(x-rx,y-ry,rx*2,ry*2);
            using(var b=new PathGradientBrush(path)){
                b.CenterColor=col;b.SurroundColors=new[]{Color.FromArgb(0,col)};g.FillPath(b,path);
            }
        }
    }
    public static Bitmap Paint(int w,int h){
        var b=new Bitmap(w,h,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(b)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(w/1000f,h/600f);
            var field=new RectangleF(0,0,1000,600);
            using(var wash=new LinearGradientBrush(field,Color.FromArgb(17,34,54),Color.FromArgb(125,167,180),90f))
                g.FillRectangle(wash,field);
            Glow(g,Color.FromArgb(168,187,218,223),790,193,260,255);
            Disk(g,Color.FromArgb(213,217,231,223),783,155,83,83);
            Glow(g,Color.FromArgb(110,152,221,218),794,130,130,93);
            var r=new Random(5518);
            for(int i=0;i<360;i++){
                float x=(float)r.NextDouble()*1000,y=(float)r.NextDouble()*423;
                float q=(float)r.NextDouble()*1.4f;
                Disk(g,Color.FromArgb(r.Next(18,98),204,230,231),x,y,q,q*.55f);
            }
            Poly(g,Color.FromArgb(92,132,151),Pt(0,365),Pt(65,254),Pt(137,285),Pt(224,217),Pt(324,315),
              Pt(405,260),Pt(478,326),Pt(584,190),Pt(629,266),Pt(659,254),Pt(707,312),
              Pt(804,237),Pt(878,308),Pt(945,204),Pt(1000,242),Pt(1000,600),Pt(0,600));
            Poly(g,Color.FromArgb(168,191,194),Pt(508,287),Pt(584,190),Pt(629,266),Pt(595,242),
              Pt(570,260),Pt(571,231),Pt(547,278));
            Poly(g,Color.FromArgb(181,197,199),Pt(890,272),Pt(945,204),Pt(1000,242),Pt(1000,278),
              Pt(944,242),Pt(955,282),Pt(922,263));
            Poly(g,Color.FromArgb(59,93,113),Pt(0,417),Pt(135,341),Pt(220,402),Pt(343,327),Pt(429,361),
              Pt(500,312),Pt(594,396),Pt(681,358),Pt(727,387),Pt(817,344),Pt(868,360),
              Pt(951,290),Pt(1000,325),Pt(1000,600),Pt(0,600));
            Poly(g,Color.FromArgb(37,62,78),Pt(0,424),Pt(90,401),Pt(199,429),Pt(243,411),Pt(334,468),
              Pt(511,409),Pt(605,436),Pt(649,402),Pt(715,403),Pt(783,373),Pt(837,403),
              Pt(953,384),Pt(1000,356),Pt(1000,600),Pt(0,600));
            for(int i=0;i<18;i++)
                Glow(g,Color.FromArgb(13+i%8,184,210,211),320+42*i,355+i%4*27,145f,30f);
            // Icebound refuge on a rocky headland. A single warm light is the visual focal point.
            Poly(g,Color.FromArgb(28,44,56),Pt(644,484),Pt(733,440),Pt(771,413),Pt(832,409),Pt(867,440),
              Pt(931,459),Pt(1000,442),Pt(1000,600),Pt(578,600));
            Poly(g,Color.FromArgb(140,165,174),Pt(651,484),Pt(737,441),Pt(771,415),Pt(834,410),Pt(865,444),
              Pt(823,428),Pt(775,434),Pt(726,456),Pt(703,459));
            for(int i=0;i<38;i++){
                int x=630+r.Next(362),y=443+r.Next(132);
                Line(g,Color.FromArgb(r.Next(13,52),151,187,197),1,x,y,x+r.Next(12,50),y-r.Next(1,8));
            }
            Color wall=Color.FromArgb(29,45,54),roof=Color.FromArgb(23,37,48),edge=Color.FromArgb(140,162,166);
            Poly(g,wall,Pt(757,413),Pt(757,367),Pt(765,367),Pt(765,357),Pt(772,357),Pt(772,367),
                 Pt(782,367),Pt(782,353),Pt(791,353),Pt(791,367),Pt(812,367),Pt(812,413));
            Poly(g,wall,Pt(795,414),Pt(795,345),Pt(802,345),Pt(802,323),Pt(826,323),Pt(826,348),
                 Pt(837,348),Pt(837,420));
            Poly(g,roof,Pt(797,325),Pt(814,295),Pt(833,325));
            Line(g,edge,2,799,323,814,298);Line(g,edge,1,814,299,826,321);
            Line(g,Color.FromArgb(179,201,201),1,815,299,815,270);
            Poly(g,Color.FromArgb(135,187,181),Pt(816,271),Pt(839,279),Pt(815,285));
            Poly(g,wall,Pt(838,423),Pt(838,382),Pt(857,361),Pt(880,391),Pt(880,430));
            Poly(g,roof,Pt(828,385),Pt(856,359),Pt(888,392),Pt(865,387));
            Line(g,edge,1,838,378,856,361);
            Glow(g,Color.FromArgb(219,242,172,87),813,384,71,47);
            Poly(g,Color.FromArgb(253,203,127),Pt(805,410),Pt(805,378),Pt(814,368),Pt(822,378),Pt(822,410));
            Poly(g,Color.FromArgb(252,228,172),Pt(810,410),Pt(810,380),Pt(814,373),Pt(818,381),Pt(818,410));
            Disk(g,Color.FromArgb(248,200,118),770,388,3,5);
            Disk(g,Color.FromArgb(248,200,118),858,403,2,4);
            Poly(g,Color.FromArgb(133,161,168),Pt(798,600),Pt(816,452),Pt(813,420),Pt(821,422),Pt(830,460),
                 Pt(850,600));
            Glow(g,Color.FromArgb(170,236,158,66),816,421,66,32);
            for(int i=0;i<310;i++){
                var x=(float)r.NextDouble()*1000;var y=(float)r.NextDouble()*600;
                var radius=0.3f+(float)r.NextDouble()*2.1f;
                Disk(g,Color.FromArgb(r.Next(12,72),188,223,228),x,y,radius,radius*.59f);
            }
            // Hold the left plate quiet and readable without a boxed-in UI.
            using(var veil=new LinearGradientBrush(new RectangleF(0,0,760,601),
                         Color.FromArgb(247,12,25,37),Color.FromArgb(0,12,25,37),0f)){
                veil.InterpolationColors=new ColorBlend{Colors=new[]{
                   Color.FromArgb(247,12,25,37),Color.FromArgb(231,13,28,40),Color.FromArgb(80,13,28,40),
                   Color.FromArgb(0,12,25,37)},Positions=new[]{0f,.48f,.79f,1f}};
                g.FillRectangle(veil,0,0,760,600);
            }
            using(var bottom=new LinearGradientBrush(field,Color.FromArgb(0,11,21,30),Color.FromArgb(156,11,21,30),90f))
                g.FillRectangle(bottom,0,0,1000,600);
            Line(g,Color.FromArgb(70,150,177,175),1,55,550,937,550);
        }
        return b;
    }
}
}

