// First installation: the player's own client is checked and read, never changed except for files listed in state\client-files.json.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Waystone {
class ClientCheck { public bool Ok; public string Text = "", Locale = ""; public List<string> Extra = new List<string>(); }
static class Client {
    static readonly string[] Common = { "common.MPQ", "common-2.MPQ", "expansion.MPQ", "lichking.MPQ", "patch.MPQ", "patch-2.MPQ", "patch-3.MPQ" };
    static readonly string[] Local = { "locale-{0}.MPQ", "expansion-locale-{0}.MPQ", "lichking-locale-{0}.MPQ", "patch-{0}.MPQ", "patch-{0}-2.MPQ", "patch-{0}-3.MPQ" };
    static IEnumerable<string> Stock(string loc) { return Common.Select(x => @"Data\" + x).Concat(Local.Select(x => @"Data\" + loc + @"\" + string.Format(x, loc))); }
    public static ClientCheck Look(string dir) {
        var r = new ClientCheck(); if (string.IsNullOrWhiteSpace(dir)) { r.Text = "Папка не выбрана."; return r; }
        string exe = Path.Combine(dir, "Wow.exe"); if (!File.Exists(exe)) { r.Text = "В этой папке нет Wow.exe. Выбери папку, где лежит сама игра."; return r; }
        var v = FileVersionInfo.GetVersionInfo(exe);
        if (v.FileMajorPart != 3 || v.FileMinorPart != 3 || v.FileBuildPart != 5 || v.FilePrivatePart != 12340) { r.Text = "Это версия " + v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + " (" + v.FilePrivatePart + "). Нужна 3.3.5a, сборка 12340."; return r; }
        r.Locale = "ruRU"; var miss = Stock(r.Locale).Where(x => !File.Exists(Path.Combine(dir, x))).ToList();
        if (!Directory.Exists(Path.Combine(dir, @"Data\ruRU"))) { r.Text = "Клиент не русский: нет папки Data\\ruRU. Пока поддержан только ruRU."; return r; }
        if (miss.Count > 0) { r.Text = "Клиент неполный, не хватает: " + string.Join(", ", miss.Select(Path.GetFileName).Take(4)) + (miss.Count > 4 ? " и ещё " + (miss.Count - 4) : "") + "."; return r; }
        r.Extra = Directory.GetFiles(Path.Combine(dir, "Data"), "patch-?.MPQ").Concat(Directory.GetFiles(Path.Combine(dir, @"Data\ruRU"), "patch-ruRU-?.MPQ")).Where(x => !Regex.IsMatch(x, @"-[23]\.MPQ$", RegexOptions.IgnoreCase) && !Path.GetFileName(x).Equals(Patch, StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).ToList();
        r.Ok = true; r.Text = "Клиент подходит: 3.3.5a (12340), ruRU." + (r.Extra.Count > 0 ? " Есть посторонние патчи (" + string.Join(", ", r.Extra.Take(4)) + "): они могут мешать." : ""); return r;
    }
    public const string Patch = "patch-ruRU-W.MPQ";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLinkW(string name, string from, IntPtr z);
    /// Only the twelve or so original archives, seen through hard links: other people's patches never reach the server's data.
    public static string Clean(string dir) {
        string v = Path.Combine(dir, ".waystone-read"); Unlink(v);
        foreach (string x in Stock("ruRU").Concat(new[] { @"Data\ruRU\base-ruRU.MPQ", @"Data\ruRU\backup-ruRU.MPQ" }).Where(x => File.Exists(Path.Combine(dir, x)))) {
            string to = Path.Combine(v, x); Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (!CreateHardLinkW(to, Path.Combine(dir, x), IntPtr.Zero)) { Unlink(v); return null; }
        }
        return v;
    }
    /// Removes the links only; the archives they point to stay. A read-only mark is shared with the original, so it is put back.
    public static void Unlink(string v) {
        if (v == null || Path.GetFileName(v) != ".waystone-read" || !Directory.Exists(v)) return;
        foreach (string f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) {
            string own = Path.Combine(Path.GetDirectoryName(v), f.Substring(v.Length + 1)); if (!File.Exists(own)) continue;   // never the last name of an archive
            var a = File.GetAttributes(f); bool ro = (a & FileAttributes.ReadOnly) != 0; if (ro) File.SetAttributes(f, a & ~FileAttributes.ReadOnly); File.Delete(f); if (ro) File.SetAttributes(own, a);
        }
        if (!Directory.EnumerateFiles(v, "*", SearchOption.AllDirectories).Any()) Directory.Delete(v, true);
    }

    class Added { public List<string> Files = new List<string>(); public Dictionary<string, string> Kept = new Dictionary<string, string>(); public string Client = "", Pack = ""; }
    static string Book(Home h) { return h.State_("client-files.json"); }
    public static bool Connected(Home h, string client) { var a = Json.Load<Added>(Book(h)); string p; h.Have.Parts.TryGetValue("client", out p); return a.Files.Count > 0 && a.Pack == p && string.Equals(a.Client, client, StringComparison.OrdinalIgnoreCase) && a.Files.All(f => File.Exists(Path.Combine(client, f))); }
    /// Our patch, our addons and the local address. Whatever had the same name is moved into state\client-kept and comes back with Disconnect.
    public static void Connect(Home h, string client, Report say) {
        if (Procs.Of(Path.Combine(client, "Wow.exe")).Count > 0) throw new PlainError("Закрой игру: её файлы нужно обновить.");
        Disconnect(h); var a = new Added { Client = client }; h.Have.Parts.TryGetValue("client", out a.Pack); string kept = h.State_("client-kept", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Action<string> free = rel => { string p = Path.Combine(client, rel); if (File.Exists(p) || Directory.Exists(p)) { string k = Path.Combine(kept, rel); Directory.CreateDirectory(Path.GetDirectoryName(k)); if (File.Exists(p)) { File.Copy(p, k); File.Delete(p); } else { CopyDir(p, k); Files.Drop(p); } a.Kept[rel] = k; Json.Save(Book(h), a); } };
        string pack = h.At("client");
        foreach (string d in Directory.GetDirectories(Path.Combine(pack, "AddOns"))) {
            string rel = @"Interface\AddOns\" + Path.GetFileName(d); free(rel);
            foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) { string r = rel + f.Substring(d.Length), to = Path.Combine(client, r); a.Files.Add(r); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to, true); }
            Json.Save(Book(h), a);
        }
        say(null, .3, "собираю патч"); string mpq = @"Data\ruRU\" + Patch, tmp = h.State_("temp", Patch); Directory.CreateDirectory(h.State_("temp"));
        using (var w = new MpqWriter(tmp)) {
            foreach (var t in Tables.Build(Path.Combine(pack, "tables.wsd"), h.At("data", "stock"))) w.Add(@"DBFilesClient\" + t.Key + ".dbc", t.Value);
            string p = Path.Combine(pack, "patch"); foreach (string f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) w.Add(f.Substring(p.Length + 1), File.ReadAllBytes(f)); w.Finish();
        }
        free(mpq); a.Files.Add(mpq); File.Copy(tmp, Path.Combine(client, mpq)); File.Delete(tmp);
        foreach (string f in new[] { @"Data\ruRU\realmlist.wtf", "realmlist.wtf" }) if (f.StartsWith("Data") || File.Exists(Path.Combine(client, f))) { free(f); a.Files.Add(f); File.WriteAllText(Path.Combine(client, f), "set realmlist 127.0.0.1\r\n"); }
        string cfg = Path.Combine(client, @"WTF\Config.wtf"); if (File.Exists(cfg)) { string t = File.ReadAllText(cfg), n = Regex.Replace(t, @"(?im)^SET\s+realmList\s+"".*?""", "SET realmList \"127.0.0.1\""); if (n != t) { string k = Path.Combine(kept, @"WTF\Config.wtf"); Directory.CreateDirectory(Path.GetDirectoryName(k)); File.Copy(cfg, k); File.WriteAllText(cfg, n, Files.Utf); } }
        Json.Save(Book(h), a); Log.Say("client connected: " + a.Files.Count + " files");
    }
    public static void Disconnect(Home h) {
        if (!File.Exists(Book(h))) return; var a = Json.Load<Added>(Book(h)); if (a.Client == "" || !Directory.Exists(a.Client)) { File.Delete(Book(h)); return; }
        if (Procs.Of(Path.Combine(a.Client, "Wow.exe")).Count > 0) throw new PlainError("Закрой игру: её файлы нужно обновить.");
        foreach (string f in a.Files) { string p = Files.Inside(a.Client, f); if (File.Exists(p)) File.Delete(p); }
        foreach (string d in a.Files.Where(f => f.StartsWith(@"Interface\AddOns\")).Select(f => Path.Combine(a.Client, string.Join("\\", f.Split('\\').Take(3)))).Distinct()) if (Directory.Exists(d) && !Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any()) Directory.Delete(d, true);
        foreach (var k in a.Kept) { string p = Files.Inside(a.Client, k.Key); if (File.Exists(k.Value)) { if (!File.Exists(p)) File.Copy(k.Value, p); } else if (Directory.Exists(k.Value) && !Directory.Exists(p)) CopyDir(k.Value, p); }
        File.Delete(Book(h)); Log.Say("client disconnected");
    }
    static void CopyDir(string a, string b) { Directory.CreateDirectory(b); foreach (string f in Directory.GetFiles(a)) File.Copy(f, Path.Combine(b, Path.GetFileName(f)), true); foreach (string d in Directory.GetDirectories(a)) CopyDir(d, Path.Combine(b, Path.GetFileName(d))); }
}

static class Setup {
    public const long Room = 14L << 30;
    class Done { public List<string> Steps = new List<string>(); }
    public static readonly string[] Stages = { "Скачиваю сборку", "Распаковываю", "Читаю карты из клиента", "Читаю здания из клиента", "Создаю базу", "Наполняю мир", "Подключаю клиент" };
    static readonly double[] Guess = { 240, 30, 240, 600, 20, 240, 20 };
    /// Every finished step is written down, so a stopped installation goes on from the same place.
    public static void Run(Home h, Settings set, string user, string pass, Action<string, double, double> show, CancellationToken stop) {
        var c = Client.Look(set.Client); if (!c.Ok) throw new PlainError(c.Text);
        if (!Release.Allowed(set.Release)) throw new PlainError("Адрес выпуска ещё не указан: он появится, когда автор опубликует сборку.");
        string mark = h.State_("setup.json"); var done = Json.Load<Done>(mark);
        if (done.Steps.Count == 0 && Files.Free(h.Root) < Room) throw new PlainError("На диске " + Path.GetPathRoot(h.Root) + " свободно " + Files.Size(Files.Free(h.Root)) + ", а нужно " + Files.Size(Room) + ".");
        Log.Where = h.State_("logs", "launcher.log"); var course = new Course(set, "setup", Stages, Guess, show); Report say = (s, p, n) => course.Tick(p, n);
        Action<int, string, Action> step = (i, name, work) => { if (done.Steps.Contains(name)) return; course.Stage(i); work(); done.Steps.Add(name); Json.Save(mark, done); Log.Say("setup: " + name); };
        var rel = new Release(h, set.Release);
        step(0, "files", () => { var m = rel.Fetch(); var miss = Release.Ids.Where(x => m.parts.All(p => p.id != x)).ToList(); if (miss.Count > 0) throw new PlainError("В выпуске не хватает частей: " + string.Join(", ", miss) + "."); var parts = rel.Newer(m); rel.Download(parts, m.tag, say, stop); course.Stage(1); if (parts.Count > 0) rel.Apply(m, parts, say, stop); rel.Accept(); });
        step(2, "maps", () => {
            string data = h.At("data"); Directory.CreateDirectory(data); string clean = Client.Clean(set.Client); int maps = 0; string build = "";
            try { Tool(h, "map_extractor.exe", "-i " + Procs.Quote(clean ?? set.Client) + " -o " + Procs.Quote(data) + " -e 7", data, stop, x => { var k = Regex.Match(x, @"Detected client build: (\d+)"); if (k.Success) build = k.Groups[1].Value; if (x.Contains("Extract") || x.Contains("(")) maps++; say(null, Math.Min(.97, Count(data, "maps", "*.map") / 5744.0), null); }); }
            finally { Client.Unlink(clean); }
            if (build != "12340") throw new PlainError("В клиенте другая сборка (" + build + "). Нужна 12340.");
            if (Count(data, "maps", "*.map") < 5700 || !File.Exists(Path.Combine(data, @"dbc\Spell.dbc"))) throw new PlainError("Карты прочитались не полностью. Проверь клиент и место на диске, затем нажми «Установить» снова.", true);
            Files.Drop(h.At("data", "stock")); Directory.Move(h.At("data", "dbc"), h.At("data", "stock"));
        });
        step(3, "buildings", () => {
            string data = h.At("data"), clean = Client.Clean(set.Client); Files.Drop(Path.Combine(data, "Buildings")); Files.Drop(Path.Combine(data, "vmaps")); Directory.CreateDirectory(Path.Combine(data, "vmaps"));
            try { Tool(h, "vmap4_extractor.exe", "-s -d " + Procs.Quote(Path.Combine(clean ?? set.Client, "Data")), data, stop, x => say(null, -1, null)); } finally { Client.Unlink(clean); }
            Tool(h, "vmap4_assembler.exe", "Buildings vmaps", data, stop, x => say(null, -1, "собираю"));
            if (Count(data, "vmaps", "*.vmtree") < 90) throw new PlainError("Здания прочитались не полностью. Нажми «Установить» снова.", true); Files.Drop(Path.Combine(data, "Buildings"));
        });
        step(4, "base", () => { h.CloseDb(); h.CreateDb(stop); });
        step(5, "world", () => {
            h.OpenDb(null, stop); try { var all = Directory.GetFiles(h.At("db", "base"), "*.sql.gz"); double size = all.Sum(f => (double)new FileInfo(f).Length), before = 0;
                foreach (string f in all) { string s = Path.GetFileName(f).Replace(".sql.gz", ""); h.Sql(null, "DROP DATABASE waystone_" + s + "; CREATE DATABASE waystone_" + s + " CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;"); h.ImportGz(s, f, p => say(null, (before + p * new FileInfo(f).Length) / size * .98, null), stop); before += new FileInfo(f).Length; }
                h.MarkSteps(); h.AddAccount(user, pass); } finally { h.CloseDb(); }
        });
        step(6, "client", () => { ServerTables(h); Client.Connect(h, set.Client, say); });
        h.Have.Ready = true; Json.Save(h.State_("installed.json"), h.Have); h.Load(); course.Finish();
    }
    static int Count(string data, string dir, string mask) { string d = Path.Combine(data, dir); return Directory.Exists(d) ? Directory.EnumerateFiles(d, mask).Count() : 0; }
    static void Tool(Home h, string exe, string args, string dir, CancellationToken stop, Action<string> line) {
        string last = ""; DateTime tick = DateTime.MinValue; int c = Procs.Run(h.At("tools", exe), args, dir, stop, x => { if (x.Trim() != "") last = x; if (x.Contains("build") || (DateTime.UtcNow - tick).TotalMilliseconds > 500) { tick = DateTime.UtcNow; line(x); } }, new MemoryStream(Encoding.ASCII.GetBytes("\n")));
        if (c != 0) { Log.Say(exe + " " + c + ": " + last); throw new PlainError(exe + " остановился с ошибкой " + c + ". " + (last.Length > 160 ? last.Substring(0, 160) : last), true); }
    }
    /// data\dbc = the player's stock tables with our server differences.
    public static void ServerTables(Home h) {
        string stock = h.At("data", "stock"), to = h.At("data", "dbc.new"); Files.Drop(to); Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(stock, "*.dbc")) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var t in Tables.Build(h.At("client", "tables.wsd"), stock)) File.WriteAllBytes(Path.Combine(to, t.Key + ".dbc"), t.Value);
        foreach (var t in Tables.Build(h.At("client", "tables-server.wsd"), stock)) File.WriteAllBytes(Path.Combine(to, t.Key + ".dbc"), t.Value);
        Files.Drop(h.At("data", "dbc")); Directory.Move(to, h.At("data", "dbc"));
    }
    /// Paths for the bots: hours of work, so it runs at the lowest priority while the launcher is open and continues next time.
    public static void Paths(Home h, Action<string> note, CancellationToken stop) {
        string data = h.At("data"); Directory.CreateDirectory(Path.Combine(data, "mmaps")); int n = 0;
        int c = Procs.Run(h.At("tools", "mmaps_generator.exe"), "--config " + Procs.Quote(h.At("tools", "mmaps-config.yaml")) + " --threads 1 --silent", data, stop, x => { var k = Regex.Match(x, @"(\d+)%"); if (k.Success && ++n % 20 == 0) note(k.Groups[1].Value + "%"); }, null, null, null, true);
        if (c == 0) { h.Have.Parts["paths"] = "ready"; Json.Save(h.State_("installed.json"), h.Have); }
    }
    public static void Shortcut(string exe) {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic l = sh.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Waystone.lnk"));
        l.TargetPath = exe; l.WorkingDirectory = Path.GetDirectoryName(exe); l.Description = "Waystone"; l.Save();
    }
}

/// The whole path behind the button for an installed game: update if allowed, start, and go back if the new version fails.
static class Flow {
    public static string Play_(Home h, Settings set, bool client, Action<string, double, double> show, Action<string> trouble, CancellationToken stop) {
        if (!h.Ready) throw new PlainError("Игра ещё не установлена до конца. Нажми «Установить».");
        var rel = new Release(h, set.Release); rel.Settle(); string word = null; bool quiet = h.Look() == State.Off || h.Look() == State.Broken;
        if (quiet && Procs.Of(h.ClientExe).Count == 0) {
            if (set.AutoUpdate && Release.Allowed(set.Release)) try {
                show("Проверяю обновления", 0, 0); var m = rel.Fetch(); var parts = h.Have.Bad.Contains(m.version) ? new List<Part>() : rel.Newer(m);
                if (parts.Count > 0) { var c = new Course(set, "update", new[] { "Скачиваю обновление", "Ставлю обновление" }, new[] { 60.0, 10 }, show); c.Stage(0); rel.Download(parts, m.tag, (s, p, n) => c.Tick(p, n), stop); h.Recover(); c.Stage(1); rel.Apply(m, parts, (s, p, n) => c.Tick(p, n), stop); c.Finish(); word = "Установлена версия " + m.version + ". "; }
            } catch (PlainError e) { trouble("Обновление отложено: " + e.Message + " Запускаю то, что установлено."); Log.Say("update: " + e.Message); }
            h.Saved = rel.SavedDb;
        }
        try {
            if (rel.Waiting != null && rel.Waiting.Ids.Contains("client")) Setup.ServerTables(h);
            if (Directory.Exists(set.Client) && !Client.Connected(h, set.Client) && Procs.Of(h.ClientExe).Count == 0) Client.Connect(h, set.Client, (s, p, n) => show("Обновляю файлы клиента", p, 0));
            string said = Play.Run(h, set, client && rel.Waiting == null, show, trouble, stop); bool fresh = rel.Waiting != null; rel.Accept();
            if (client && fresh) said = Play.Run(h, set, true, show, trouble, stop);   // the update has proved itself, now the game
            return word + said;
        } catch (PlainError e) {
            if (rel.Waiting == null) throw;
            trouble("Новая версия не запустилась, возвращаю прежнюю…"); Log.Say("undo: " + e.Message); string bad = rel.Undo(CancellationToken.None);
            if (Procs.Of(h.ClientExe).Count == 0 && Directory.Exists(set.Client)) { Setup.ServerTables(h); Client.Connect(h, set.Client, (s, p, n) => show("Возвращаю файлы клиента", p, 0)); }
            return "Версия " + bad + " не запустилась и отменена, персонажи не тронуты. " + Play.Run(h, set, client, show, trouble, stop);
        }
    }
}
}
