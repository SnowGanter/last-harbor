// The window. Nothing is animated and nothing is redrawn unless a value has changed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Waystone {
static class Look {
    public static float K = 1; public static int S(double v) { return (int)Math.Round(v * K); }
    public static readonly Color Ink = Color.FromArgb(232, 240, 242), Dim = Color.FromArgb(178, 198, 207), Glow = Color.FromArgb(92, 214, 200), Panel = Color.FromArgb(214, 9, 17, 26), Edge = Color.FromArgb(46, 72, 86), Bad = Color.FromArgb(240, 150, 128), Deep = Color.FromArgb(12, 22, 32);
    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
    public static Font F(float px, bool bold = false, string face = "Segoe UI") { Font f; string k = face + px + bold; if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(face, px * K, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); return f; }
    public static GraphicsPath Round(RectangleF r, float d) { var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
}
class Flat : Button {
    public int Style; public bool On; bool over, down;     // 0 quiet, 1 the main one, 2 tab, 3 window corner
    public Flat() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; Cursor = Cursors.Hand; }
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; base.OnPaintBackground(e); g.SmoothingMode = SmoothingMode.AntiAlias; var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f); Color text = Look.Ink;
        if (Style == 1) {
            Color a = Color.FromArgb(118, 232, 216), b = Color.FromArgb(48, 158, 150); if (!Enabled) { a = Color.FromArgb(58, 88, 94); b = Color.FromArgb(40, 64, 72); } else if (down) { a = Color.FromArgb(60, 170, 160); b = Color.FromArgb(40, 132, 126); } else if (over) { a = Color.FromArgb(158, 246, 232); b = Color.FromArgb(66, 184, 174); }
            using (var p = Look.Round(r, Look.S(12))) using (var br = new LinearGradientBrush(new Rectangle(0, 0, Width, Height + 1), a, b, 90)) using (var pen = new Pen(Color.FromArgb(Enabled ? 200 : 60, 206, 255, 246))) { g.FillPath(br, p); g.DrawPath(pen, p); }
            text = Enabled ? Color.FromArgb(6, 26, 30) : Color.FromArgb(140, 160, 166);
        } else if (Style == 2) {
            text = On || over ? Look.Ink : Look.Dim; if (On) using (var br = new SolidBrush(Look.Glow)) g.FillRectangle(br, 0, Height - Look.S(3), Width, Look.S(3));
        } else {
            Color c = Style == 3 ? (over ? (Text == "×" ? Color.FromArgb(170, 60, 56) : Color.FromArgb(90, 80, 110, 124)) : Color.Transparent) : !Enabled ? Color.FromArgb(120, 18, 30, 40) : down ? Color.FromArgb(230, 22, 40, 52) : over ? Color.FromArgb(235, 40, 68, 82) : Color.FromArgb(215, 24, 42, 55);
            using (var p = Look.Round(r, Look.S(Style == 3 ? 6 : 8))) using (var br = new SolidBrush(c)) using (var pen = new Pen(over && Enabled ? Look.Glow : Look.Edge)) { g.FillPath(br, p); if (Style == 0) g.DrawPath(pen, p); }
            if (!Enabled) text = Color.FromArgb(110, 130, 140);
        }
        if (Focused && ShowFocusCues) using (var p = Look.Round(new RectangleF(2.5f, 2.5f, Width - 6, Height - 6), Look.S(8))) using (var pen = new Pen(Color.FromArgb(180, 255, 255, 255)) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, p);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}
class Tick : CheckBox {
    public Tick() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; Cursor = Cursors.Hand; AutoSize = false; }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; base.OnPaintBackground(e); g.SmoothingMode = SmoothingMode.AntiAlias; int s = Look.S(18), y = (Height - s) / 2;
        using (var p = Look.Round(new RectangleF(1, y, s, s), Look.S(6))) using (var b = new SolidBrush(Checked ? Look.Glow : Look.Deep)) using (var pen = new Pen(Checked || Focused && ShowFocusCues ? Look.Glow : Color.FromArgb(96, 124, 138))) { g.FillPath(b, p); g.DrawPath(pen, p); }
        if (Checked) using (var pen = new Pen(Look.Deep, Look.S(2.4))) g.DrawLines(pen, new[] { new PointF(1 + s * .24f, y + s * .52f), new PointF(1 + s * .44f, y + s * .72f), new PointF(1 + s * .78f, y + s * .30f) });
        TextRenderer.DrawText(g, Text, Font, new Rectangle(s + Look.S(10), 0, Width - s - Look.S(10), Height), Enabled ? Look.Ink : Look.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak);
    }
}
class Words : Control {
    public ContentAlignment At = ContentAlignment.TopLeft;
    public Words() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); SetStyle(ControlStyles.Selectable, false); BackColor = Color.Transparent; ForeColor = Look.Dim; TabStop = false; }
    public void Say(string s, Color c) { if (Text == s && ForeColor == c) return; ForeColor = c; Text = s; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaintBackground(e); TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | (At == ContentAlignment.MiddleRight ? TextFormatFlags.Right | TextFormatFlags.VerticalCenter : At == ContentAlignment.MiddleLeft ? TextFormatFlags.VerticalCenter : TextFormatFlags.Top) | TextFormatFlags.EndEllipsis); }
}
class Bar : Control {
    double v; public Color Tint = Look.Glow;
    public Bar() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; AccessibleRole = AccessibleRole.ProgressBar; }
    public void Set(double x, Color c) { x = Math.Max(0, Math.Min(1, x)); if ((int)(x * Width) == (int)(v * Width) && c == Tint) return; v = x; Tint = c; AccessibleName = "Готово " + (int)(x * 100) + "%"; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; base.OnPaintBackground(e); g.SmoothingMode = SmoothingMode.AntiAlias; var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var p = Look.Round(r, Height - 1)) using (var b = new SolidBrush(Color.FromArgb(200, 22, 38, 48))) { g.FillPath(b, p); if (v > 0) { g.SetClip(p); using (var f = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(Tint.R * 3 / 4, Tint.G * 3 / 4, Tint.B * 3 / 4), Tint, 0f)) g.FillRectangle(f, 0, 0, (float)(Width * v), Height); g.ResetClip(); } }
    }
}
class Choice : ComboBox {
    public Choice() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed; FlatStyle = FlatStyle.Flat; BackColor = Look.Deep; ForeColor = Look.Ink; AccessibleName = "Частная сеть"; }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Look.Deep); using (var pen = new Pen(Focused ? Look.Glow : Color.FromArgb(100, 100, 100))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(g, SelectedItem == null ? "Частная сеть не найдена" : SelectedItem.ToString(), Font, new Rectangle(Look.S(8), 0, Width - Look.S(34), Height), SelectedItem == null ? Look.Dim : Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        g.SmoothingMode = SmoothingMode.AntiAlias; float x = Width - Look.S(18), y = Height / 2f, d = Look.S(4); using (var pen = new Pen(Look.Ink, Look.S(1.6))) g.DrawLines(pen, new[] { new PointF(x - d, y - d / 2), new PointF(x, y + d / 2), new PointF(x + d, y - d / 2) });
    }
    protected override void OnDrawItem(DrawItemEventArgs e) { if (e.Index < 0) return; bool on = (e.State & DrawItemState.Selected) != 0; using (var b = new SolidBrush(on ? Color.FromArgb(40, 72, 86) : Look.Deep)) e.Graphics.FillRectangle(b, e.Bounds); TextRenderer.DrawText(e.Graphics, Items[e.Index].ToString(), Font, new Rectangle(e.Bounds.X + Look.S(8), e.Bounds.Y, e.Bounds.Width, e.Bounds.Height), Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left); }
}
class Page : Panel {
    readonly bool card; public Page(bool card) { this.card = card; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e) { if (!card) return; var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Look.Round(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), Look.S(14))) using (var b = new SolidBrush(Look.Panel)) using (var pen = new Pen(Look.Edge)) { g.FillPath(b, p); g.DrawPath(pen, p); } }
}

class Window : Form {
    const int W = 980, H = 600;
    readonly Settings set = Settings.Load(); Realm realm; Home home; readonly string workshop = Workshop.Find();
    CancellationTokenSource run; Bridge bridge; Friend guest; bool closing; string shared = "";
    readonly Flat play = new Flat { Style = 1 }, stopWorld = new Flat(), mini = new Flat { Style = 3, Text = "–", AccessibleName = "Свернуть" }, shut = new Flat { Style = 3, Text = "×", AccessibleName = "Закрыть" };
    readonly List<Flat> tabs = new List<Flat>(); readonly List<Page> pages = new List<Page>();
    readonly Words message = new Words(), state = new Words(), stage = new Words(), left = new Words(); readonly Bar bar = new Bar();
    readonly Tick share = new Tick(), auto = new Tick(); readonly Choice via = new Choice(); readonly TextBox invite = new TextBox(), client = new TextBox(), folder = new TextBox(), site = new TextBox(), user = new TextBox(), pass = new TextBox();
    readonly Words shareText = new Words(), joinText = new Words(), clientText = new Words(), setText = new Words(), needText = new Words(); readonly Flat copy = new Flat(), join = new Flat();
    readonly System.Windows.Forms.Timer look = new System.Windows.Forms.Timer { Interval = 5000 };
    Page needs; Color stoneState = Look.Dim; List<Link> links = new List<Link>(); bool filling;

    class Friend { public Bridge Bridge; public Invite Invite; }
    [DllImport("user32.dll")] static extern bool ReleaseCapture(); [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.Style |= 0x20000 | 0x80000; p.ClassStyle |= 0x20000; return p; } }

    public Window() {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Look.K = g.DpiX / 96f;
        var area = Screen.PrimaryScreen.WorkingArea; Look.K = Math.Min(Look.K, Math.Min(area.Width / (float)(W + 20), area.Height / (float)(H + 20)));
        Text = "Waystone"; FormBorderStyle = FormBorderStyle.None; AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Look.S(W), Look.S(H)); DoubleBuffered = true; BackColor = Look.Deep; ForeColor = Look.Ink; Font = Look.F(14);
        using (var s = Res("Waystone.ico")) Icon = new Icon(s);
        using (var s = Res("back.jpg")) using (var i = Image.FromStream(s)) { var b = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(i, 0, 0, b.Width, b.Height); using (var f = new SolidBrush(Color.FromArgb(150, 6, 12, 19))) g.FillRectangle(f, 0, Look.S(H - 96), b.Width, Look.S(96)); } BackgroundImage = b; BackgroundImageLayout = ImageLayout.None; }
        MouseDown += Drag; Build(); Pick(); Tab(0); Refresh_();
        look.Tick += (s, e) => { if (WindowState != FormWindowState.Minimized && run == null) Status(); }; look.Start();
        Shown += (s, e) => { Status(); CheckNews(); }; Resize += (s, e) => { if (WindowState != FormWindowState.Minimized) Status(); };
        FormClosing += (s, e) => { if (run != null && !closing) { closing = true; run.Cancel(); e.Cancel = true; Say("Заканчиваю начатое и закрываюсь…"); return; } if (bridge != null && bridge.Live > 0 && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "Сейчас через лаунчер играют друзья. Закрыть его? Их отключит от мира.", "Waystone", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; closing = false; } };
        FormClosed += (s, e) => { look.Stop(); Drop(ref bridge); if (guest != null) guest.Bridge.Dispose(); };
    }
    static void Drop(ref Bridge b) { if (b != null) b.Dispose(); b = null; }
    static Stream Res(string n) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(n); }
    void Drag(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left && e.Y < Look.S(90)) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } }
    T Put<T>(Control on, T c, double x, double y, double w, double h, float px = 14, bool bold = false) where T : Control { c.SetBounds(Look.S(x), Look.S(y), Look.S(w), Look.S(h)); c.Font = Look.F(px, bold); on.Controls.Add(c); return c; }
    Words Say_(Control on, string t, double x, double y, double w, double h, float px, Color c, bool bold = false) { var l = Put(on, new Words(), x, y, w, h, px, bold); l.Say(t, c); return l; }
    Flat Key(Control on, Flat b, string t, double x, double y, double w, double h, Action go) { b.Text = t; b.Click += (s, e) => go(); return Put(on, b, x, y, w, h, 14); }
    TextBox Box(Control on, TextBox t, double x, double y, double w) { t.BorderStyle = BorderStyle.FixedSingle; t.BackColor = Look.Deep; t.ForeColor = Look.Ink; return Put(on, t, x, y, w, 28, 14); }

    void Build() {
        var title = new Words { Text = "Waystone", ForeColor = Look.Ink }; Put(this, title, 40, 22, 300, 62, 46); title.Font = Look.F(46, false, "Segoe UI Light"); title.MouseDown += Drag;
        string[] names = { "Игра", "С друзьями", "Настройки" };
        for (int i = 0; i < 3; i++) { int k = i; var t = new Flat { Style = 2 }; tabs.Add(t); Key(this, t, names[i], 44 + i * 124, 98, 112, 34, () => Tab(k)); t.Font = Look.F(15); }
        Key(this, mini, "–", W - 86, 14, 34, 30, () => WindowState = FormWindowState.Minimized); Key(this, shut, "×", W - 46, 14, 34, 30, Close); mini.Font = shut.Font = Look.F(18);
        for (int i = 0; i < 3; i++) { var p = new Page(i > 0); pages.Add(p); Put(this, p, 40, 150, i == 0 ? 560 : 640, 336); }
        // the game
        var a = pages[0]; Put(a, state, 4, 8, 540, 28, 17); Put(a, message, 4, 42, 520, 90, 15);
        Key(a, stopWorld, "Остановить мир", 4, 142, 170, 34, () => Act(false, true));
        needs = Put(a, new Page(true), 0, 0, 548, 336); Install(needs);
        // friends
        var f = pages[1]; Say_(f, "Мой мир для друзей", 22, 14, 400, 26, 17, Look.Ink);
        Put(f, share, 22, 46, 250, 28).Text = "Открыть мир друзьям"; share.CheckedChanged += (s, e) => { if (!filling) Share(share.Checked); };
        Put(f, via, 282, 46, 336, 28); via.ItemHeight = Look.S(22); via.SelectedIndexChanged += (s, e) => { if (filling || via.SelectedItem == null) return; set.ShareVia = ((Link)via.SelectedItem).Name; set.Save(); if (share.Checked) Share(true); else Refresh_(); };
        Put(f, shareText, 22, 82, 596, 58, 13); Key(f, copy, "Скопировать приглашение", 22, 142, 210, 32, Copy);
        var acc = Key(f, new Flat(), "Создать вход для друга", 242, 142, 200, 32, Account); acc.Name = "acc";
        Say_(f, "Войти в мир друга", 22, 190, 400, 26, 17, Look.Ink); Box(f, invite, 22, 222, 440); Key(f, join, "Подключиться", 472, 220, 146, 32, Join);
        invite.AccessibleName = "Приглашение"; invite.Text = set.Friend; Put(f, joinText, 22, 260, 596, 66, 13); joinText.Say("Вставь приглашение, которое прислал хозяин. Адрес игры на твоём компьютере при этом не меняется.", Look.Dim);
        // settings
        var c = pages[2]; Put(c, auto, 22, 16, 560, 26).Text = "Обновлять автоматически"; auto.Checked = set.AutoUpdate; auto.CheckedChanged += (s, e) => { set.AutoUpdate = auto.Checked; set.Save(); };
        Say_(c, "Обновление меняет только файлы сборки. Персонажи и мир остаются, перед изменением базы делается копия.", 50, 42, 568, 36, 12.5f, Look.Dim);
        Say_(c, "Папка клиента 3.3.5a", 22, 84, 300, 20, 13, Look.Dim); Box(c, client, 22, 104, 486).ReadOnly = true; Key(c, new Flat(), "Выбрать", 518, 103, 100, 30, Browse); Put(c, clientText, 22, 136, 596, 36, 12.5f);
        Say_(c, "Страница выпуска (GitHub)", 22, 176, 300, 20, 13, Look.Dim); Box(c, site, 22, 196, 486); site.Text = set.Release; Key(c, new Flat(), "Сохранить", 518, 195, 100, 30, SaveSite);
        Key(c, new Flat(), "Проверить файлы", 22, 242, 150, 32, Repair).Name = "repair"; Key(c, new Flat(), "Отключить клиент", 182, 242, 150, 32, Unhook).Name = "unhook"; Key(c, new Flat(), "Папка журналов", 342, 242, 150, 32, () => { string p = home != null ? home.State_("logs") : Settings.Folder; Directory.CreateDirectory(p); Process.Start("explorer.exe", "\"" + p + "\"").Dispose(); });
        Put(c, setText, 22, 284, 596, 44, 12.5f);
        // the line at the bottom
        Put(this, stage, 40, H - 84, 460, 22, 14); stage.At = ContentAlignment.MiddleLeft; Put(this, left, 504, H - 84, 216, 22, 14); left.At = ContentAlignment.MiddleRight; Put(this, bar, 40, H - 52, 680, 14);
        Key(this, play, "Играть", W - 230, H - 80, 190, 60, () => Act(true, false)); play.Font = Look.F(23, true); AcceptButton = null;
    }
    void Install(Page p) {
        Say_(p, "Установка", 22, 12, 300, 28, 19, Look.Ink);
        Put(p, needText, 22, 42, 506, 74, 13); needText.Say("Нет клиента? Нужна World of Warcraft 3.3.5a, сборка 12340, русская (ruRU): сама игра занимает около 17 ГБ и в сборку не входит. Для мира нужно ещё 14 ГБ. Клиент не меняется: наши файлы добавляются рядом и убираются одной кнопкой.", Look.Dim);
        Say_(p, "Папка клиента", 22, 122, 200, 20, 13, Look.Dim); var v = Box(p, new TextBox(), 22, 142, 394); v.ReadOnly = true; v.Name = "c"; Key(p, new Flat(), "Выбрать", 426, 141, 100, 30, Browse); var t = Put(p, new Words(), 22, 174, 506, 34, 12.5f); t.Name = "ct";
        Say_(p, "Куда ставить мир", 22, 208, 200, 20, 13, Look.Dim); Box(p, folder, 22, 228, 394).ReadOnly = true; Key(p, new Flat(), "Выбрать", 426, 227, 100, 30, Where);
        Say_(p, "Придумай вход: имя", 22, 266, 180, 20, 13, Look.Dim); Box(p, user, 22, 288, 190).MaxLength = 16; Say_(p, "и пароль (латиница и цифры)", 226, 266, 300, 20, 13, Look.Dim); Box(p, pass, 226, 288, 190).MaxLength = 16; user.AccessibleName = "Имя для входа"; pass.AccessibleName = "Пароль для входа";
    }
    void Pick() {
        if (workshop != null) { realm = new Workshop(workshop); Log.Where = Path.Combine(Settings.Folder, "launcher.log"); }
        else { if (set.Home == "") set.Home = DefaultHome(); try { home = new Home(set.Home, set); } catch (Exception) { set.Home = DefaultHome(); home = new Home(set.Home, set); } realm = home; Log.Where = Path.Combine(Settings.Folder, "launcher.log"); }
    }
    static string DefaultHome() { var d = DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady).OrderByDescending(x => x.AvailableFreeSpace).FirstOrDefault(); return Path.Combine(d == null ? @"C:\" : d.Name, "Waystone"); }
    bool Ready { get { return workshop != null || home.Ready; } }
    void Tab(int n) { for (int i = 0; i < 3; i++) { tabs[i].On = i == n; tabs[i].Invalidate(); pages[i].Visible = i == n; } if (n == 1) Networks(); Refresh_(); }
    void Refresh_() {
        bool busy = run != null; needs.Visible = !Ready; play.Text = busy ? "Отмена" : Ready ? "Играть" : "Установить"; play.Enabled = true; stopWorld.Enabled = !busy;
        filling = true; share.Enabled = Ready && !busy; share.Checked = bridge != null || shared == "outside"; copy.Enabled = (bridge != null || shared == "outside") && Chosen() != null; pages[1].Controls["acc"].Enabled = home != null && home.Ready && !busy; join.Text = guest == null ? "Подключиться" : "Отключиться"; join.Enabled = !busy; filling = false;
        client.Text = workshop != null ? realm.ClientExe : set.Client; needs.Controls["c"].Text = set.Client; folder.Text = set.Home;
        if (workshop != null) { clientText.Say("Мастерская: клиент и мир из папки проекта.", Look.Dim); foreach (string n in new[] { "repair", "unhook" }) pages[2].Controls[n].Enabled = false; }
        else { var k = Client.Look(set.Client); clientText.Say(k.Text, k.Ok ? Look.Dim : Look.Bad); ((Words)needs.Controls["ct"]).Say(k.Text, k.Ok ? Look.Glow : set.Client == "" ? Look.Dim : Look.Bad); foreach (string n in new[] { "repair", "unhook" }) pages[2].Controls[n].Enabled = !busy && home.Ready; }
        setText.Say("Лаунчер " + Program.Version + (home != null && home.Version != "" ? ", сборка " + home.Version : workshop != null ? ", режим мастерской" : "") + ". Мир слушает только этот компьютер (127.0.0.1).", Look.Dim); ShareWords();
    }
    void Status() {
        if (!Ready) { state.Say("", Look.Dim); stopWorld.Visible = false; if (run == null) { stage.Say("Мир ещё не установлен", Look.Dim); left.Say("", Look.Dim); } return; }
        State s; try { s = realm.Look(); } catch (Exception e) { Log.Say("look: " + e.GetType().Name); s = State.Off; }
        stopWorld.Visible = s == State.Online || s == State.Starting; state.Say(s == State.Online ? "● Мир работает" : s == State.Starting ? "● Мир загружается" : s == State.Broken ? "● Прошлый сеанс оборвался: кнопка «Играть» приведёт всё в порядок" : "● Мир выключен", s == State.Online ? Look.Glow : s == State.Starting ? Color.FromArgb(236, 200, 128) : s == State.Broken ? Look.Bad : Look.Dim);
        if (run == null && message.Text == "") message.Say("Кнопка «Играть» сама поднимет мир и откроет игру.", Look.Dim);
        if (run == null) { stage.Say(guest != null ? "Подключено к миру друга " + guest.Invite.Address : s == State.Online ? "Готово к игре" : "Готово к запуску", Look.Dim); double t; if (s != State.Online && guest == null) { lock (set.Took) t = set.Took.Where(x => x.Key.StartsWith("play/")).Sum(x => x.Value); left.Say(t > 0 ? "обычно " + Files.Time(t) : "", Look.Dim); } else left.Say("", Look.Dim); }
    }
    void Say(string s, bool bad = false) { message.Say(s, bad ? Look.Bad : Look.Ink); if (!pages[0].Visible || needs.Visible) stage.Say(s, bad ? Look.Bad : Look.Ink); }
    DateTime shown; string lastStage;
    void Show_(string s, double p, double sec) {     // from the working thread; the window hears at most eight times a second
        if (s == lastStage && p < 1 && (DateTime.UtcNow - shown).TotalMilliseconds < 120) return; shown = DateTime.UtcNow; lastStage = s;
        Ui(() => { if (run == null) return; if (s != null) stage.Say(s, Look.Ink); bar.Set(p, Look.Glow); left.Say(s == null ? "" : (int)(p * 100) + "%" + (sec > 0 ? ", ещё " + Files.Time(sec) : ""), Look.Dim); });
    }
    void Ui(Action a) { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(a); } catch (InvalidOperationException) { } }
    async void Work(Func<CancellationToken, string> job, Action<string> then = null) {
        if (run != null) return; run = new CancellationTokenSource(); var stop = run.Token; string said; bool bad = false; bar.Set(0, Look.Glow); Refresh_(); message.Say("", Look.Dim);
        try { said = await Task.Run(() => job(stop)); }
        catch (OperationCanceledException) { said = "Остановлено. Можно продолжить с того же места."; }
        catch (PlainError e) { said = e.Message; bad = true; }
        catch (Exception e) { Log.Say(e.ToString()); bad = true; said = e is UnauthorizedAccessException ? "Нет доступа к файлу: " + e.Message : e is IOException ? "Не получилось прочитать или записать файл: " + e.Message : "Неожиданная ошибка (" + e.GetType().Name + "). Подробности в журнале лаунчера."; }
        run.Dispose(); run = null; if (closing) { Close(); return; }
        bar.Set(bad ? 1 : 0, bad ? Look.Bad : Look.Glow); if (then != null && !bad) then(said); Refresh_(); Status(); Say(said, bad); if (bad) stage.Say("Не получилось", Look.Bad);
    }
    void Act(bool client_, bool stop_) {
        if (run != null) { run.Cancel(); Say("Останавливаю…"); return; }
        if (stop_) { Drop(ref bridge); Work(c => { Show_("Мир сохраняется и закрывается", .5, 0); realm.Stop(c); return "Мир сохранён и выключен."; }); return; }
        Action<string> trouble = x => Ui(() => { if (run != null) message.Say(x, Color.FromArgb(236, 200, 128)); });
        if (guest != null) { Work(c => Join_(c)); return; }
        if (!Ready) {
            string u = user.Text.Trim(), p = pass.Text; set.Save();
            if (u.Length < 3 || p.Length < 6) { Say("Придумай имя (от 3 букв) и пароль (от 6 знаков) для входа в свой мир.", true); return; }
            Work(c => { Setup.Run(home, set, u, p, Show_, c); try { Setup.Shortcut(Application.ExecutablePath); } catch (Exception e) { Log.Say("shortcut: " + e.GetType().Name); } return "Готово! Вход: " + u + ". Нажми «Играть»."; }, x => { pass.Text = ""; Paths(); }); return;
        }
        Work(c => home != null ? Flow.Play_(home, set, client_, Show_, trouble, c) : Play.Run(realm, set, client_, Show_, trouble, c), x => { if (set.Share) Share(true); Paths(); });
    }
    CancellationTokenSource paths;
    void Paths() {
        if (home == null || !home.Ready || paths != null || home.Have.Parts.ContainsKey("paths")) return; paths = new CancellationTokenSource(); var c = paths.Token; FormClosed += (s, e) => paths.Cancel();
        Task.Run(() => { try { Setup.Paths(home, x => Ui(() => setText.Say("Считаю пути для ботов в фоне: " + x + ". Играть можно, продолжу при следующем запуске.", Look.Dim)), c); } catch (OperationCanceledException) { } catch (Exception e) { Log.Say("paths: " + e.Message); } });
    }
    async void CheckNews() {
        if (home == null || !home.Ready || !set.AutoUpdate || !Release.Allowed(set.Release)) return;
        try { var n = await Task.Run(() => { var r = new Release(home, set.Release); var m = r.Fetch(); return home.Have.Bad.Contains(m.version) || r.Newer(m).Count == 0 ? null : m.version + ", " + Files.Size(r.Newer(m).Sum(p => p.size)); }); if (n != null && run == null) message.Say("Есть обновление " + n + ". Поставлю его перед следующим запуском мира.", Look.Glow); } catch (PlainError) { } catch (Exception e) { Log.Say("news: " + e.GetType().Name); }
    }
    // ---- folders ----
    static string Ask(string about, string from) { using (var d = new FolderBrowserDialog { Description = about, SelectedPath = Directory.Exists(from) ? from : "", ShowNewFolderButton = true }) return d.ShowDialog() == DialogResult.OK ? d.SelectedPath : null; }
    void Browse() {
        if (workshop != null || run != null) return; string p = Ask("Папка World of Warcraft 3.3.5a (12340), где лежит Wow.exe", set.Client); if (p == null) return; var k = Client.Look(p);
        if (!k.Ok) { MessageBox.Show(this, k.Text, "Клиент не подходит", MessageBoxButtons.OK, MessageBoxIcon.Information); if (set.Client != "") return; }
        try { if (home.Ready && !Procs.Same(p, set.Client == "" ? p : set.Client)) Client.Disconnect(home); } catch (PlainError e) { Say(e.Message, true); return; }
        set.Client = p; set.Save(); Refresh_();
    }
    void Where() { if (run != null) return; string p = Ask("Папка для мира и сервера. Нужно 14 ГБ", Path.GetPathRoot(set.Home)); if (p == null) return; if (Directory.EnumerateFileSystemEntries(p).Any() && !File.Exists(Path.Combine(p, "state", "installed.json"))) p = Path.Combine(p, "Waystone"); if (p.Any(c => c > 126)) { Say("Выбери путь без русских букв: сервер их не понимает.", true); return; } set.Home = p; set.Save(); home = new Home(p, set); realm = home; Refresh_(); }
    void SaveSite() { string s = site.Text.Trim(); if (s != "" && !Release.Allowed(s)) { setText.Say("Адрес должен быть вида https://github.com/имя/проект.", Look.Bad); return; } set.Release = s; set.Save(); setText.Say(s == "" ? "Обновления выключены: адрес пуст." : "Адрес сохранён.", Look.Glow); }
    void Repair() { Work(c => { if (realm.Look() != State.Off) realm.Stop(c); var r = new Release(home, set.Release); var m = r.Fetch(); Show_("Скачиваю сборку заново", 0, 0); r.Download(m.parts, m.tag, (s, p, n) => Show_("Скачиваю сборку: " + n, p * .8, 0), c); r.Apply(m, m.parts, (s, p, n) => Show_("Ставлю файлы", .8 + p * .15, 0), c); Setup.ServerTables(home); Client.Connect(home, set.Client, (s, p, n) => { }); return "Файлы сборки поставлены заново. Персонажи не тронуты."; }); }
    void Unhook() { try { Client.Disconnect(home); setText.Say("Наши файлы убраны из клиента, прежние возвращены. «Играть» подключит их снова.", Look.Glow); } catch (PlainError e) { setText.Say(e.Message, Look.Bad); } }
    // ---- friends ----
    void Networks() { filling = true; links = Links.All(); via.Items.Clear(); foreach (var l in links) via.Items.Add(l); int i = links.FindIndex(l => l.Name == set.ShareVia); via.SelectedIndex = links.Count == 0 ? -1 : Math.Max(0, i); filling = false; ShareWords(); }
    Link Chosen() { return via.SelectedItem as Link; }
    void Share(bool on) {
        Drop(ref bridge); shared = ""; if (links.Count == 0) Networks(); var l = Chosen(); set.Share = on; set.Save();
        if (on && l == null) { shareText.Say("Частная сеть не найдена. Подойдёт Tailscale, ZeroTier, Radmin VPN, Hamachi, WireGuard или общая локальная сеть.", Look.Bad); set.Share = false; set.Save(); filling = true; share.Checked = false; filling = false; return; }
        if (on) {
            var there = Ports.All().Where(p => p.Address.Equals(l.Ip) && (p.Port == realm.AuthPort || p.Port == realm.WorldPort)).ToList();
            if (there.Count == 2) shared = "outside";     // Tailscale serve already carries both ports: nothing to add and nothing to change there
            else { var b = new Bridge(a => IPAddress.IsLoopback(a) || a.Equals(l.Ip) || Bridge.Same(a, l.Ip, l.Kind == "Tailscale" ? IPAddress.Parse("255.192.0.0") : l.Mask)); try { b.Add(l.Ip, realm.AuthPort, "127.0.0.1", realm.AuthPort); b.Add(l.Ip, realm.WorldPort, "127.0.0.1", realm.WorldPort); b.Changed += () => Ui(ShareWords); bridge = b; } catch (PlainError e) { Refresh_(); shareText.Say(e.Message, Look.Bad); return; } }
        }
        Refresh_();
    }
    void ShareWords() {
        var l = Chosen(); bool open = bridge != null || shared == "outside";
        if (l == null) shareText.Say("Частная сеть не найдена. Подойдёт Tailscale, ZeroTier, Radmin VPN, Hamachi, WireGuard или общая локальная сеть.", Look.Dim);
        else if (!open) shareText.Say("Сейчас мир виден только тебе. Адрес в выбранной сети: " + l.Address + ".", Look.Dim);
        else shareText.Say("Открыт в сети " + l.Kind + ": " + l.Address + (shared == "outside" ? " (через настройку Tailscale, она не меняется)." : ". Друзей на связи: " + (bridge.Live + 1) / 2 + ". Не закрывай лаунчер, пока они играют.\nЕсли Windows спросит о доступе к сети, разреши Waystone для этой сети: входящие TCP " + realm.AuthPort + " и " + realm.WorldPort + "."), Look.Glow);
    }
    void Copy() { var l = Chosen(); if (l == null) return; try { Clipboard.SetText(new Invite { Address = l.Address, Auth = realm.AuthPort, World = realm.WorldPort, Kind = l.Kind, Version = realm.Version }.ToString()); copy.Text = "Скопировано"; } catch (ExternalException) { shareText.Say("Буфер обмена занят другой программой. Нажми ещё раз.", Look.Bad); } }
    void Join() { if (guest != null) { guest.Bridge.Dispose(); guest = null; joinText.Say("Отключено от мира друга.", Look.Dim); Refresh_(); Status(); return; } Work(c => { Invite v = null; Invoke((Action)(() => v = Read())); return Connect(v); }, x => joinText.Say(x, Look.Glow)); }
    Invite Read() { var v = Invite.Parse(invite.Text); set.Friend = invite.Text.Trim(); set.Save(); return v; }
    string Connect(Invite v) {
        Show_("Проверяю связь с другом", .3, 0); foreach (int p in new[] { v.Auth, v.World }) { string why = Reach.Why(v.Address, p, v.Kind); if (why != null) throw new PlainError(why); }
        var b = new Bridge(IPAddress.IsLoopback); b.Add(IPAddress.Loopback, 3724, v.Address, v.Auth); b.Add(IPAddress.Loopback, v.World, v.Address, v.World); guest = new Friend { Bridge = b, Invite = v };
        return "Связь есть. Нажми «Играть» и войди под именем, которое дал хозяин." + (v.Version != "" && realm.Version != "" && v.Version != realm.Version ? " Внимание: у хозяина сборка " + v.Version + ", у тебя " + realm.Version + "." : "");
    }
    string Join_(CancellationToken c) { foreach (int p in new[] { guest.Invite.Auth, guest.Invite.World }) { string why = Reach.Why(guest.Invite.Address, p, guest.Invite.Kind); if (why != null) throw new PlainError(why); } return Play.Client(realm, set, Show_, c); }
    void Account() {
        using (var d = new Form { Text = "Вход для друга", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(Look.S(360), Look.S(190)), BackColor = Look.Deep, ForeColor = Look.Ink, Font = Look.F(14) }) {
            var u = new TextBox(); var p = new TextBox(); Say_(d, "Имя (латиница)", 20, 14, 200, 20, 13, Look.Dim); Box(d, u, 20, 34, 320); Say_(d, "Пароль (от 6 знаков)", 20, 70, 200, 20, 13, Look.Dim); Box(d, p, 20, 90, 320);
            Key(d, new Flat(), "Создать", 20, 138, 150, 34, () => d.DialogResult = DialogResult.OK); if (d.ShowDialog(this) != DialogResult.OK) return; string a = u.Text.Trim(), b = p.Text;
            Work(c => { Show_("Создаю вход", .5, 0); if (home.Look() != State.Online) throw new PlainError("Сначала запусти мир."); home.AddAccount(a, b); return "Вход " + a + " создан. Передай другу имя, пароль и приглашение."; }, x => shareText.Say(x, Look.Glow));
        }
    }
    public bool Quiet; protected override bool ShowWithoutActivation { get { return Quiet; } }
    // ---- a still picture of a page, for checking the look ----
    public void Shot(string file, int tab, string demo) {
        look.Stop(); ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Location = new Point(-20000, -20000); Show(); Tab(tab); Status();
        if (demo == "busy") { run = new CancellationTokenSource(); Refresh_(); stage.Say("Загружаю мир", Look.Ink); bar.Set(.64, Look.Glow); left.Say("64%, ещё 15 с", Look.Dim); message.Say("", Look.Dim); }
        if (demo == "open") { shared = ""; bridge = new Bridge(x => false); Refresh_(); bridge.Dispose(); }
        if (demo == "bad") { message.Say("Вход в мир занят: порт 3724 занят программой authserver.exe. Закрой другой сервер WoW и нажми «Играть» снова.", Look.Bad); stage.Say("Не получилось", Look.Bad); bar.Set(1, Look.Bad); }
        Application.DoEvents(); using (var b = new Bitmap(Width, Height)) { DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); b.Save(file); } run = null;
    }
}
}
