// The world on this computer: the installed one (Home) and the workshop of the author (Workshop). Both are driven by Play.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Waystone {
enum State { Off, Starting, Online, Broken }
abstract class Realm {
    public abstract string[] Stages { get; }
    public abstract double[] Guess { get; }
    public abstract int AuthPort { get; }
    public abstract int WorldPort { get; }
    public abstract string ClientExe { get; }
    public virtual string[] OtherClients { get { return new string[0]; } }
    public abstract State Look();                                     // cheap: may be asked every few seconds
    public abstract void Start(Action<int> stage, Report say, CancellationToken stop);
    public abstract void Recover();                                   // clears what a broken run has left; never touches a living world
    public abstract void Stop(CancellationToken stop);
    public virtual void BeforeClient() { }
    public virtual void Dress(ProcessStartInfo si) { }
    public string Version = "";
    /// The world answers on this computer and the port belongs to our own program.
    protected bool Answers(string auth, string world) { return Procs.Is(Ports.Local(AuthPort), auth) && Procs.Is(Ports.Local(WorldPort), world); }
    /// Share of the start by the length of the log against the last full start.
    protected static int Lines(string path, ref long at, ref int count) {
        if (!File.Exists(path)) return count;
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (f.Length < at) { at = 0; count = 0; }
            f.Seek(at, SeekOrigin.Begin); var b = new byte[65536]; int n; while ((n = f.Read(b, 0, b.Length)) > 0) { for (int i = 0; i < n; i++) if (b[i] == 10) count++; at += n; }
        }
        return count;
    }
}

static class Play {
    public const int Tries = 3;
    /// Everything between the button and the game. A second press never gets here (the window holds one run at a time), and a second
    /// launcher neither: the lock is shared by the whole session. Returns what to tell the player.
    public static string Run(Realm r, Settings set, bool client, Action<string, double, double> show, Action<string> trouble, CancellationToken stop) {
        bool mine; string name = @"Local\Waystone.Play." + r.WorldPort;
        using (var one = new Mutex(false, name)) {
            try { mine = one.WaitOne(0); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) throw new PlainError("Запуск уже идёт в другом окне лаунчера.");
            try { return Go(r, set, client, show, trouble, stop); } finally { one.ReleaseMutex(); }
        }
    }
    static string Go(Realm r, Settings set, bool client, Action<string, double, double> show, Action<string> trouble, CancellationToken stop) {
        var names = r.Stages.Concat(new[] { "Открываю игру" }).ToArray(); var guess = r.Guess.Concat(new[] { 3.0 }).ToArray();
        for (int n = 1; ; n++) {
            stop.ThrowIfCancellationRequested();
            bool warm = r.Look() == State.Online;
            var course = warm ? new Course(set, "warm", new[] { "Открываю игру" }, new[] { 3.0 }, show) : new Course(set, "play", names, guess, show);
            try {
                if (!warm) { r.Start(course.Stage, (s, p, note) => course.Tick(p, note), stop); if (r.Look() != State.Online) throw new PlainError("Мир перестал отвечать сразу после запуска.", true); }
                if (!client) { course.Finish(); return "Мир работает."; }
                course.Stage(warm ? 0 : names.Length - 1);
                string said = Open(r, course, stop); course.Finish(); return said;
            } catch (PlainError e) {
                Log.Say("try " + n + ": " + e.Message);
                if (!e.Retry || n == Tries) throw new PlainError(e.Message + (n > 1 ? " Попыток: " + n + "." : ""));
                trouble(e.Message + " Пробую ещё раз (" + (n + 1) + " из " + Tries + ")…");
                r.Recover(); for (int i = 0; i < 10 * n; i++) { stop.ThrowIfCancellationRequested(); Thread.Sleep(200); }
            }
        }
    }
    /// The game alone: the world is a friend's.
    public static string Client(Realm r, Settings set, Action<string, double, double> show, CancellationToken stop) { var c = new Course(set, "warm", new[] { "Открываю игру" }, new[] { 3.0 }, show); c.Stage(0); string s = Open(r, c, stop); c.Finish(); return s; }
    static string Open(Realm r, Course c, CancellationToken stop) {
        string exe = r.ClientExe;
        foreach (string x in new[] { exe }.Concat(r.OtherClients)) if (File.Exists(x)) { var on = Procs.Of(x); if (on.Count > 0) { Procs.Front(on[0]); return "Игра уже открыта."; } }
        if (!File.Exists(exe)) throw new PlainError("Не найдена игра: " + exe + ". Укажи папку клиента в настройках.");
        r.BeforeClient(); stop.ThrowIfCancellationRequested();
        var si = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false }; r.Dress(si);
        Process p; try { p = Process.Start(si); } catch (System.ComponentModel.Win32Exception e) { throw new PlainError("Windows не открыла игру: " + e.Message, false); }
        using (p) {
            for (int i = 0; i < 15; i++) { c.Tick(i / 15.0, null); if (p.WaitForExit(200)) throw new PlainError("Игра закрылась сразу после запуска (код " + p.ExitCode + ").", true); }
            Log.Say("client " + p.Id);
        }
        return "Игра открыта. Приятной игры!";
    }
}

/// The author's workshop: WoW-Preview.cmd stays the only one that starts and stops that world. Added here: a dead session is
/// recognised and its marks are put aside, the wait is visible, and the game opens only when the world listens on 127.0.0.1.
class Workshop : Realm {
    readonly string root, solo, live, marks, logs; const int Db = 43350;
    readonly int auth, world, db;
    public Workshop(string root, int auth = 3724, int world = 8085, int db = Db) {
        this.root = root; this.auth = auth; this.world = world; this.db = db; solo = Path.Combine(root, @"run\solo-local-v1"); marks = Path.Combine(solo, "meta"); logs = Path.Combine(solo, "logs");
        live = Path.Combine(solo, "live-v4-apex-preview-e717c6c225f6"); Version = "мастерская";
    }
    public static string Find() {
        string e = Environment.GetEnvironmentVariable("WAYSTONE_PROJECT"); if (e == "-") return null;
        for (var d = new DirectoryInfo(e ?? AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "WoW-Preview.cmd")) && Directory.Exists(Path.Combine(d.FullName, @"run\solo-local-v1\meta"))) return d.FullName;
        return null;
    }
    public override string[] Stages { get { return new[] { "Проверяю прошлый сеанс", "Запускаю базу и вход", "Загружаю мир" }; } }
    public override double[] Guess { get { return new[] { 1.0, 25, 25 }; } }
    public override int AuthPort { get { return auth; } }
    public override int WorldPort { get { return world; } }
    // Two clients of the workshop sign in to two different accounts. The one played last is the one he means: its settings are written on every exit.
    string[] Clients { get { return new[] { @"client\Waystone-Guest", @"staging\last-harbor-native-worldtext-r01\smoke-client" }.Select(x => Path.Combine(root, x, "WowClient64.exe")).OrderByDescending(x => File.Exists(x) ? File.GetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(x), @"WTF\Config.wtf")) : DateTime.MinValue).ToArray(); } }
    public override string ClientExe { get { return Clients[0]; } }
    public override string[] OtherClients { get { return new[] { Clients[1] }; } }
    string Exe(string n) { return Path.Combine(live, n); }
    string Mysqld { get { return Path.Combine(root, @"deps\mysql-8.4.13.1-winx64\bin\mysqld.exe"); } }
    string Intent { get { return Path.Combine(root, @"staging\wow-apex-retribution-five-r01\preview-launcher-e717c6c225f6\start-intent.json"); } }
    string[] Marks { get { return new[] { Path.Combine(marks, "active"), Path.Combine(marks, "stop-request"), Path.Combine(solo, "mysql.pid"), Intent }; } }
    public override State Look() {
        if (Answers(Exe("authserver.exe"), Exe("worldserver.exe"))) return File.Exists(Marks[0]) || Supervisor() == 0 ? State.Online : State.Starting;
        return Supervisor() != 0 ? State.Starting : Marks.Any(File.Exists) ? State.Broken : State.Off;
    }
    class Session { public int pid = 0, mysql = 0; }
    /// Alive, ours by path, and older than the mark itself: a number handed out again later belongs to somebody else.
    static bool Lives(int pid, Func<string, bool> ours, DateTime mark) {
        string p = Procs.Image(pid); if (p == null || !ours(p)) return false;
        try { using (var x = Process.GetProcessById(pid)) return x.StartTime <= mark.AddSeconds(5); } catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; } catch (System.ComponentModel.Win32Exception) { return true; }
    }
    static bool Python(string p) { return Path.GetFileName(p).Equals("python.exe", StringComparison.OrdinalIgnoreCase); }
    int Supervisor() {
        foreach (string f in new[] { Marks[0], Intent }) if (File.Exists(f)) try {
            var s = Json.Read<Session>(Files.Text(f)); if (s != null && Lives(s.pid, Python, File.GetLastWriteTime(f))) return s.pid;
            // the starter writes its number a moment later: until then somebody else is at work
            if (f == Intent && (s == null || s.pid == 0) && DateTime.Now - File.GetLastWriteTime(f) < TimeSpan.FromSeconds(30)) return -1;
        } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (IOException) { }
        return 0;
    }
    public override void Recover() { if (!Answers(Exe("authserver.exe"), Exe("worldserver.exe"))) Clear(); }
    void Clear() {
        if (!Marks.Any(File.Exists) || Supervisor() != 0) return;
        // The supervisor is dead and the world does not answer: what is left of that session cannot be used by anybody.
        foreach (string n in new[] { "worldserver.exe", "authserver.exe" }) foreach (int pid in Procs.Of(Exe(n))) Procs.Stop(pid, Exe(n), 50, true);
        string pf = Marks[2]; int sql = 0; if (File.Exists(pf)) int.TryParse(Files.Text(pf).Trim(), out sql);
        if (sql != 0 && Lives(sql, p => Procs.Same(p, Mysqld), File.GetLastWriteTime(pf)) && Ports.Local(db) == sql) {
            Procs.Run(Path.Combine(Path.GetDirectoryName(Mysqld), "mysql.exe"), "--defaults-file=" + Procs.Quote(Path.Combine(solo, @"config\supervisor.ini")) + " --no-login-paths --user=supervisor --protocol=TCP --host=127.0.0.1 --port=" + db + " --ssl-mode=REQUIRED -e SHUTDOWN", solo, CancellationToken.None, null);
            if (!Procs.Gone(sql, Mysqld, 45)) throw new PlainError("База прошлого сеанса ещё закрывается. Подожди минуту и нажми «Играть» снова.");
        }
        foreach (int p in new[] { db, auth, world }) { string why = Ports.Busy(p); if (why != null) throw new PlainError("Мир не может запуститься: " + why + "."); }
        string aside = Path.Combine(marks, "interrupted-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); Directory.CreateDirectory(aside);
        foreach (string f in Marks) if (File.Exists(f)) File.Move(f, Path.Combine(aside, Path.GetFileName(f)));
        Log.Say("put aside a dead session: " + aside);
    }
    public override void Start(Action<int> stage, Report say, CancellationToken stop) {
        stage(0);
        for (int i = 0; i < 300 && Look() == State.Starting; i++) { say(null, -1, "мир уже поднимается"); if (stop.WaitHandle.WaitOne(2000)) stop.ThrowIfCancellationRequested(); }
        if (Look() == State.Online) return;
        if (Look() == State.Starting) throw new PlainError("Прошлый запуск не закончился за десять минут. Останови мир и попробуй снова.");
        Recover();
        if (Files.Free(root) < 30L << 30) throw new PlainError("На диске " + Path.GetPathRoot(root) + " свободно " + Files.Size(Files.Free(root)) + ". Миру нужно 30 ГБ: освободи место.");
        foreach (int p in new[] { db, auth, world }) { string why = Ports.Busy(p); if (why != null) throw new PlainError("Мир не может запуститься: " + why + "."); }
        stage(1); var from = DateTime.Now.AddSeconds(-1); var said = new List<string>(); int code = -1; Exception fail = null; bool second = false; long at = 0; int count = 0;
        var t = new Thread(() => { try { code = Procs.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \".\\WoW-Preview.cmd start\"", root, stop, x => { lock (said) said.Add(x); }); } catch (Exception e) { fail = e; } });
        t.IsBackground = true; t.Start();
        while (!t.Join(700)) {
            var f = new DirectoryInfo(logs).GetFiles("worldserver-live-*.log").Where(x => x.CreationTime > from).OrderBy(x => x.Name).LastOrDefault();
            if (f != null && !second) { second = true; stage(2); }
            if (second) say(null, Math.Min(.97, Lines(f.FullName, ref at, ref count) / 890.0), null); else say(null, -1, null);
        }
        if (fail != null) { if (fail is OperationCanceledException) throw new OperationCanceledException(); throw fail; }
        if (code == 0 && Look() == State.Online) return;
        string why2; lock (said) why2 = said.LastOrDefault(x => x.StartsWith("PREVIEW:")) ?? said.LastOrDefault(x => x.Trim().Length > 0) ?? "нет ответа";
        bool again = !Regex.IsMatch(why2, "Не совпадает|Нет проверенного|Не активирован");
        throw new PlainError("Мир не поднялся. " + why2.Replace("PREVIEW:", "").Trim(), again);
    }
    public override void Stop(CancellationToken stop) {
        if (Procs.Of(ClientExe).Count + OtherClients.Sum(x => Procs.Of(x).Count) > 0) throw new PlainError("Сначала закрой игру: в мире есть игроки с этого компьютера.");
        if (Supervisor() == 0) { Clear(); return; }   // nobody looks after this world any more: the launcher closes it itself
        string last = ""; int c = Procs.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \".\\WoW-Stop.cmd --no-pause\"", root, stop, x => last = x);
        if (c != 0) throw new PlainError("Мир не остановился: " + last);
    }
    public override void Dress(ProcessStartInfo si) { si.EnvironmentVariables["LAST_HARBOR_LOCAL_LOGIN"] = "A"; }
}
}
