// Small shared pieces: errors the player can read, settings, log, files, hashes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Waystone {
/// Message is shown to the player as it is. Retry: another attempt may help without the player doing anything.
class PlainError : Exception {
    public readonly bool Retry;
    public PlainError(string text, bool retry = false) : base(text) { Retry = retry; }
}
/// Where the work reports to: stage name, share done 0..1 (below 0: unknown), extra words.
delegate void Report(string stage, double part, string note);

static class Files {
    public static readonly UTF8Encoding Utf = new UTF8Encoding(false);
    public static string Hash(string path, CancellationToken stop = default(CancellationToken), Action<long> read = null) {
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan))
        using (var h = SHA256.Create()) {
            var b = new byte[1 << 20]; int n; long all = 0;
            while ((n = f.Read(b, 0, b.Length)) > 0) { stop.ThrowIfCancellationRequested(); h.TransformBlock(b, 0, n, null, 0); all += n; if (read != null) read(all); }
            h.TransformFinalBlock(b, 0, 0);
            return Hex(h.Hash);
        }
    }
    public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", ""); }
    /// Written beside and swapped in, so a power cut leaves either the old file or the new one.
    public static void Save(string path, string text) { Save(path, Utf.GetBytes(text)); }
    public static void Save(string path, byte[] data) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string t = path + ".new";
        using (var f = new FileStream(t, FileMode.Create, FileAccess.Write)) { f.Write(data, 0, data.Length); f.Flush(true); }
        if (File.Exists(path)) File.Replace(t, path, null); else File.Move(t, path);
    }
    public static string Text(string path, int max = 1 << 20) {
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (f.Length > max) f.Seek(-max, SeekOrigin.End);
            using (var r = new StreamReader(f, Utf)) return r.ReadToEnd();
        }
    }
    public static long Free(string path) { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
    public static string Size(long n) {
        if (n >= 1L << 30) return (n / 1073741824.0).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " ГБ";
        if (n >= 1L << 20) return (n / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " МБ";
        return Math.Max(1, n / 1024) + " КБ";
    }
    public static string Time(double seconds) {
        if (seconds < 1.5) return "секунду";
        if (seconds < 90) return Math.Ceiling(seconds / 5) * 5 + " с";
        if (seconds < 5400) return Math.Ceiling(seconds / 60) + " мин";
        return (int)(seconds / 3600) + " ч " + (int)(seconds % 3600 / 60) + " мин";
    }
    /// A path from an archive or a manifest, kept inside its folder.
    public static string Inside(string root, string name) {
        string full = Path.GetFullPath(root).TrimEnd('\\') + "\\", p = Path.GetFullPath(Path.Combine(full, name.Replace('/', '\\')));
        if (!p.StartsWith(full, StringComparison.OrdinalIgnoreCase) || name.IndexOf(':') >= 0) throw new PlainError("В пакете недопустимый путь. Такой пакет ставить нельзя.");
        return p;
    }
    public static void Drop(string dir) {
        if (!Directory.Exists(dir)) return;
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(dir, true);
    }
}

static class Json {
    static JavaScriptSerializer S() { return new JavaScriptSerializer { MaxJsonLength = 64 << 20, RecursionLimit = 40 }; }
    public static T Read<T>(string text) { return S().Deserialize<T>(text); }
    public static T Load<T>(string path) where T : class, new() {
        try { return File.Exists(path) ? S().Deserialize<T>(Files.Text(path, 16 << 20)) ?? new T() : new T(); }
        catch (Exception e) { Log.Say("json " + Path.GetFileName(path) + ": " + e.GetType().Name); return new T(); }
    }
    public static void Save(string path, object v) { Files.Save(path, S().Serialize(v)); }
}

static class Log {
    static readonly object gate = new object();
    public static string Where;
    public static void Say(string s) {
        if (Where == null) return;
        lock (gate) try {
            Directory.CreateDirectory(Path.GetDirectoryName(Where));
            if (File.Exists(Where) && new FileInfo(Where).Length > 2 << 20) { File.Delete(Where + ".old"); File.Move(Where, Where + ".old"); }
            File.AppendAllText(Where, DateTime.Now.ToString("dd.MM HH:mm:ss ") + s + "\r\n", Files.Utf);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// Kept in %LOCALAPPDATA%\Waystone\settings.json. No passwords here.
class Settings {
    public string Home = "";          // folder of the installed game (server, database, maps)
    public string Client = "";        // the player's own 3.3.5a folder
    public string Release = Page;     // https://github.com/OWNER/REPO
    public const string Page = "https://github.com/SnowGanter/last-harbor";
    public bool AutoUpdate = true;
    public bool Share;                // open the world to friends when it starts
    public string ShareVia = "";      // name of the chosen network adapter
    public string Friend = "";        // last invitation
    public Dictionary<string, double> Took = new Dictionary<string, double>();   // seconds each stage lasted last time
    static string folder;
    public static string Folder {
        get { return folder ?? (folder = Environment.GetEnvironmentVariable("WAYSTONE_SETTINGS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Waystone")); }
    }
    static string Where { get { return Path.Combine(Folder, "settings.json"); } }
    public static Settings Load() { var s = Json.Load<Settings>(Where); if (string.IsNullOrEmpty(s.Release)) s.Release = Page; if (s.Took == null) s.Took = new Dictionary<string, double>(); return s; }
    public void Save() { lock (Took) Json.Save(Where, this); }
}

/// Turns stages into one bar with an estimate built from the last runs.
class Course {
    readonly string[] names; readonly double[] secs; readonly Settings set; readonly Action<string, double, double> show; readonly string key;
    int at = -1; DateTime began;
    public Course(Settings s, string key, string[] names, double[] guess, Action<string, double, double> show) {
        set = s; this.key = key; this.names = names; this.show = show; secs = new double[names.Length];
        for (int i = 0; i < names.Length; i++) { double v; lock (s.Took) secs[i] = s.Took.TryGetValue(key + "/" + names[i], out v) ? Math.Max(.3, v) : guess[i]; }
    }
    public void Stage(int i) { Done(); at = i; began = DateTime.UtcNow; Tick(0, null); }
    void Done() {
        if (at < 0) return;
        double t = (DateTime.UtcNow - began).TotalSeconds, old; string k = key + "/" + names[at];
        lock (set.Took) set.Took[k] = set.Took.TryGetValue(k, out old) ? old * .4 + t * .6 : t;
        at = -1;
    }
    public void Finish() { Done(); set.Save(); show(null, 1, 0); }
    /// part below 0: judge by the clock alone, never quite reaching the end of the stage.
    public void Tick(double part, string note) {
        if (at < 0) return;
        double t = (DateTime.UtcNow - began).TotalSeconds, want = secs[at];
        double by = part < 0 ? 1 - Math.Exp(-1.6 * t / want) : Math.Min(1, part);
        double left = part > .05 ? Math.Min(t / part * (1 - part), Math.Max(want * 3, t * 3)) : Math.Max(want - t, want * .1);
        double all = secs.Sum(), before = secs.Take(at).Sum();
        show(names[at] + (note == null ? "" : ": " + note), Math.Min(.995, (before + want * by) / all), left + secs.Skip(at + 1).Sum());
    }
}
}
