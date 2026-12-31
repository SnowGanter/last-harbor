// Downloads from the release page and careful replacement: copy first, swap by renaming, put back if the new version does not start.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace Waystone {
class Part { public string id = "", version = "", file = "", sha256 = ""; public long size = 0; }
class Manifest { public int format = 0; public string version = "", tag = "", notes = ""; public Part launcher = null; public List<Part> parts = new List<Part>(); }
class Pending { public string From = "", To = "", Stage = "", Db = ""; public List<string> Ids = new List<string>(); }

class Release {
    public static readonly string[] Ids = { "server", "mysql", "tools", "db", "changes", "client" };
    static readonly string[] Lasting = { "replays" };   // written by the world itself inside its folder
    readonly Home h; readonly string site;
    public Release(Home h, string site) { this.h = h; this.site = (site ?? "").Trim().TrimEnd('/'); ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
    public static bool Allowed(string s) { Uri u; return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "https" && u.Host == "github.com" && Regex.IsMatch(u.AbsolutePath, @"^/[\w.-]+/[\w.-]+/?$") || u.Scheme == "http" && u.Host == "127.0.0.1"); }
    string Url(string file, string tag) {
        if (!Allowed(site)) throw new PlainError(site == "" ? "Адрес выпуска ещё не указан: он появится, когда автор опубликует сборку." : "Адрес выпуска должен быть вида https://github.com/имя/проект.");
        if (!site.StartsWith("https")) return site + "/" + file;
        return site + (string.IsNullOrEmpty(tag) ? "/releases/latest/download/" : "/releases/download/" + tag + "/") + file;
    }
    static HttpWebResponse Ask(string url, long from) {
        var q = (HttpWebRequest)WebRequest.Create(url); q.UserAgent = "Waystone-Launcher"; q.Timeout = 20000; q.ReadWriteTimeout = 30000; q.AutomaticDecompression = DecompressionMethods.None; if (from > 0) q.AddRange(from);
        return (HttpWebResponse)q.GetResponse();
    }
    static string Words(WebException e) {
        var r = e.Response as HttpWebResponse;
        if (r != null) return r.StatusCode == HttpStatusCode.NotFound ? "На странице выпуска нет нужного файла." : r.StatusCode == (HttpStatusCode)403 || r.StatusCode == (HttpStatusCode)429 ? "GitHub просит подождать. Попробуй через несколько минут." : "Сервер загрузки ответил ошибкой " + (int)r.StatusCode + ".";
        return "Нет связи с сервером загрузки. Проверь интернет.";
    }
    public Manifest Fetch() {
        try {
            using (var r = Ask(Url("manifest.json", null), 0)) using (var s = new StreamReader(r.GetResponseStream(), Files.Utf)) {
                var b = new char[1 << 20]; int n = s.ReadBlock(b, 0, b.Length); return Check(Json.Read<Manifest>(new string(b, 0, n)));
            }
        } catch (WebException e) { throw new PlainError(Words(e), true); } catch (ArgumentException) { throw new PlainError("Описание выпуска повреждено."); }
    }
    static Manifest Check(Manifest m) {
        var all = m == null ? null : m.parts.Concat(m.launcher == null ? new Part[0] : new[] { m.launcher }).ToList();
        if (m == null || m.format != 1 || !Regex.IsMatch(m.version, @"^[\w.-]{1,40}$") || !Regex.IsMatch(m.tag ?? "", @"^[\w.-]{0,60}$") || all.Any(p => !Regex.IsMatch(p.file, @"^[\w.-]+$") || !Regex.IsMatch(p.sha256, "^[A-Fa-f0-9]{64}$") || p.size <= 0 || p.size > 2147483647L) || m.parts.Any(p => !Ids.Contains(p.id)))
            throw new PlainError(m != null && m.format > 1 ? "Вышла новая версия лаунчера. Скачай её со страницы выпуска." : "Описание выпуска повреждено.");
        return m;
    }
    public List<Part> Newer(Manifest m) { return m.parts.Where(p => { string v; if (p.id == "db" && h.Have.Ready) return false;   /* the first filling of the base, of no use later */ return !h.Have.Parts.TryGetValue(p.id, out v) || !v.Equals(p.sha256, StringComparison.OrdinalIgnoreCase); }).ToList(); }
    string Store(Part p) { return h.State_("download", p.sha256.ToUpperInvariant() + ".zip"); }
    /// Continues where it stopped; a file is used only when its hash is right.
    public void Download(List<Part> parts, string tag, Report say, CancellationToken stop) {
        Directory.CreateDirectory(h.State_("download")); long all = parts.Sum(p => p.size), before = 0;
        long need = parts.Where(p => !File.Exists(Store(p))).Sum(p => p.size) * 3 + (1L << 30); if (Files.Free(h.Root) < need) throw new PlainError("Для загрузки и распаковки нужно " + Files.Size(need) + ", а свободно " + Files.Size(Files.Free(h.Root)) + ".");
        foreach (var p in parts) {
            string to = Store(p), tmp = to + ".part"; long base_ = before; before += p.size;
            if (File.Exists(to)) { if (new FileInfo(to).Length == p.size && Files.Hash(to, stop) == p.sha256.ToUpperInvariant()) continue; File.Delete(to); }
            for (int miss = 0; ;) {
                long have = File.Exists(tmp) ? new FileInfo(tmp).Length : 0; if (have > p.size) { File.Delete(tmp); have = 0; }
                try {
                    if (have < p.size) using (var r = Ask(Url(p.file, tag), have)) {
                        if (have > 0 && r.StatusCode != HttpStatusCode.PartialContent) have = 0;
                        using (var s = r.GetResponseStream()) using (var f = new FileStream(tmp, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write)) {
                            var b = new byte[1 << 16]; int n; int tick = 0;
                            while ((n = s.Read(b, 0, b.Length)) > 0) { stop.ThrowIfCancellationRequested(); f.Write(b, 0, n); have += n; miss = 0; if (have > p.size) break; if (Environment.TickCount - tick > 150) { tick = Environment.TickCount; say(null, (base_ + have) / (double)all, Files.Size(base_ + have) + " из " + Files.Size(all)); } }
                        }
                    }
                    if (have < p.size) throw new IOException("short");
                    if (Files.Hash(tmp, stop) == p.sha256.ToUpperInvariant()) { File.Move(tmp, to); break; }
                    File.Delete(tmp); Log.Say("wrong hash " + p.file); if (++miss > 2) throw new PlainError("Файл " + p.file + " приходит повреждённым. Он не установлен. Попробуй позже.");
                } catch (WebException e) { if (++miss > 5) throw new PlainError(Words(e) + " Скачанное сохранено: загрузка продолжится с того же места.", true); }
                catch (IOException) { if (++miss > 5) throw new PlainError("Связь обрывается. Скачанное сохранено: нажми кнопку снова, загрузка продолжится.", true); }
                if (stop.WaitHandle.WaitOne(700 * miss)) stop.ThrowIfCancellationRequested();
            }
        }
    }
    static void Unzip(string zip, string to, Action<double> part, CancellationToken stop) {
        Files.Drop(to); Directory.CreateDirectory(to);
        using (var z = ZipFile.OpenRead(zip)) {
            long all = Math.Max(1, z.Entries.Sum(e => e.Length)), done = 0; if (all > 8L << 30) throw new PlainError("Пакет подозрительно велик.");
            foreach (var e in z.Entries) {
                stop.ThrowIfCancellationRequested(); string p = Files.Inside(to, e.FullName); if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(p); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(p)); e.ExtractToFile(p); done += e.Length; if (part != null) part(done / (double)all);
            }
        }
    }
    string PendingFile { get { return h.State_("pending.json"); } }
    public Pending Waiting { get { return File.Exists(PendingFile) ? Json.Load<Pending>(PendingFile) : null; } }
    void Move(string a, string b) { for (int i = 0; ; i++) try { Directory.CreateDirectory(Path.GetDirectoryName(b)); Directory.Move(a, b); return; } catch (IOException) { if (i > 20) throw new PlainError("Папка " + Path.GetFileName(a) + " занята другой программой (часто это антивирус или открытый Проводник).", true); Thread.Sleep(300); } }
    /// World closed. New folders are unpacked beside the old ones first; the exchange itself is a handful of renames.
    public void Apply(Manifest m, List<Part> parts, Report say, CancellationToken stop) {
        Settle(); int i = 0; foreach (var p in parts) { int k = i++; Unzip(Store(p), h.At(p.id + ".new"), x => say(null, (k + x) / parts.Count, null), stop); }
        string old = h.State_("backup", "files"); Files.Drop(old);
        var w = new Pending { From = h.Have.Version, To = m.version, Stage = "files", Ids = parts.Select(p => p.id).ToList() }; Json.Save(PendingFile, w);
        Json.Save(h.State_("backup", "installed.json"), h.Have);
        foreach (string id in w.Ids) { if (Directory.Exists(h.At(id))) Move(h.At(id), Path.Combine(old, id)); Move(h.At(id + ".new"), h.At(id)); foreach (string k in Lasting) if (Directory.Exists(Path.Combine(old, id, k)) && !Directory.Exists(h.At(id, k))) Copy(Path.Combine(old, id, k), h.At(id, k)); }
        foreach (var p in parts) h.Have.Parts[p.id] = p.sha256; h.Have.Version = m.version; Json.Save(h.State_("installed.json"), h.Have); h.Load();
        w.Stage = "started"; Json.Save(PendingFile, w); Log.Say("files of " + m.version + " are in place: " + string.Join(",", w.Ids));
    }
    static void Copy(string a, string b) { Directory.CreateDirectory(b); foreach (string f in Directory.GetFiles(a)) File.Copy(f, Path.Combine(b, Path.GetFileName(f)), true); foreach (string d in Directory.GetDirectories(a)) Copy(d, Path.Combine(b, Path.GetFileName(d))); }
    public void SavedDb(string dir) { var w = Waiting; if (w != null) { w.Db = dir; Json.Save(PendingFile, w); } }
    /// A power cut in the middle of the exchange: the old folders go back.
    public void Settle() { var w = Waiting; if (w != null && w.Stage == "files") Back(w, null); }
    void Back(Pending w, CancellationToken? stop) {
        string old = h.State_("backup", "files");
        foreach (string id in w.Ids) { if (Directory.Exists(Path.Combine(old, id))) { if (Directory.Exists(h.At(id))) { Files.Drop(h.At(id + ".bad")); Move(h.At(id), h.At(id + ".bad")); } Move(Path.Combine(old, id), h.At(id)); Files.Drop(h.At(id + ".bad")); } Files.Drop(h.At(id + ".new")); }
        var was = Json.Load<Home.Installed>(h.State_("backup", "installed.json")); if (stop != null && !was.Bad.Contains(w.To)) was.Bad.Add(w.To);
        if (was.Version != "") Json.Save(h.State_("installed.json"), was); h.Load(); File.Delete(PendingFile); Log.Say("files of " + w.From + " are back");
    }
    /// The new version did not start: files and, if it was already changed, the database return to the state before the update.
    public string Undo(CancellationToken stop) {
        var w = Waiting; if (w == null) return null; h.Recover();
        if (!string.IsNullOrEmpty(w.Db) && Directory.Exists(w.Db)) { h.OpenDb(null, stop); h.RestoreDb(w.Db, stop); h.CloseDb(); }
        Back(w, stop); return w.To;
    }
    public void Accept() {
        if (!File.Exists(PendingFile)) return; File.Delete(PendingFile);
        try { foreach (string f in Directory.GetFiles(h.State_("download"))) File.Delete(f); foreach (var d in new DirectoryInfo(h.State_("backup")).GetDirectories("db-*").OrderByDescending(x => x.Name).Skip(5)) Files.Drop(d.FullName); } catch (IOException) { }
    }
}
}
