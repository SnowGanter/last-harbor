// The installed world: folders, private database, start in the right order.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Waystone {
class Home : Realm {
    public class PortSet { public int Db = 43351, Auth = 3724, World = 8085; }
    public class Installed { public string Version = ""; public Dictionary<string, string> Parts = new Dictionary<string, string>(); public List<string> Bad = new List<string>(); public bool Ready; }
    public readonly string Root; public PortSet Port; public Installed Have; readonly Settings set;
    public Home(string root, Settings s) { Root = Path.GetFullPath(root); set = s; Port = Json.Load<PortSet>(State_("ports.json")); Load(); }
    public void Load() { Have = Json.Load<Installed>(State_("installed.json")); Version = Have.Version; }
    public string At(params string[] p) { return Path.Combine(new[] { Root }.Concat(p).ToArray()); }
    public string State_(params string[] p) { return Path.Combine(new[] { Root, "state" }.Concat(p).ToArray()); }
    public bool Ready { get { return Have.Ready; } }
    string Auth { get { return At("server", "authserver.exe"); } }
    string World { get { return At("server", "worldserver.exe"); } }
    string Mysqld { get { return At("mysql", "bin", "mysqld.exe"); } }
    public static readonly string[] Schemas = { "auth", "characters", "world", "playerbots" };

    public override string[] Stages { get { return new[] { "Проверяю файлы", "Запускаю базу", "Обновляю базу", "Запускаю вход", "Загружаю мир" }; } }
    public override double[] Guess { get { return new[] { 1.0, 5, 1, 3, 40 }; } }
    public override int AuthPort { get { return Port.Auth; } }
    public override int WorldPort { get { return Port.World; } }
    public override string ClientExe { get { return Path.Combine(set.Client, "Wow.exe"); } }
    public override State Look() {
        if (Answers(Auth, World)) return State.Online;
        return Procs.Of(World).Count > 0 ? State.Starting : Procs.Of(Auth).Count + Procs.Of(Mysqld).Count > 0 ? State.Broken : State.Off;
    }
    /// This folder belongs to one world, so whatever runs from it is ours: the numbers of processes are not kept at all, and there is
    /// nothing that could go stale after a power cut.
    public override void Recover() { if (Look() != State.Online) Close(true); }
    void Close(bool force) {
        foreach (int p in Procs.Of(World)) Procs.Stop(p, World, 60, force);
        foreach (int p in Procs.Of(Auth)) Procs.Stop(p, Auth, 10, true);
        CloseDb();
    }
    public void CloseDb() {
        foreach (int p in Procs.Of(Mysqld)) {
            try { Sql(null, "SHUTDOWN"); } catch (PlainError) { Procs.Ask(p); }
            if (!Procs.Gone(p, Mysqld, 60)) throw new PlainError("База ещё сохраняет данные. Подожди минуту и попробуй снова.", true);
        }
    }
    public override void Stop(CancellationToken stop) {
        if (Procs.Of(ClientExe).Count > 0) throw new PlainError("Сначала выйди из игры.");
        Close(true); Log.Say("world closed");
    }

    // ---- database ----
    static string Secret() { var b = new byte[24]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Files.Hex(b).ToLowerInvariant(); }
    string Ini(string who) { return State_("private", who + ".ini"); }
    public string Password(string who) { return File.ReadAllText(Ini(who)).Split('=').Last().Trim(); }
    string Cli(string who) { return "--defaults-file=" + Procs.Quote(Ini(who)) + " --no-login-paths --user=" + who + " --protocol=TCP --host=127.0.0.1 --port=" + Port.Db + " --ssl-mode=REQUIRED --default-character-set=utf8mb4 --max-allowed-packet=128M"; }
    public string Sql(string schema, string q, Stream input = null, Action<long> sent = null, CancellationToken stop = default(CancellationToken)) {
        var err = new List<string>(); var o = new MemoryStream();
        int c = Procs.Run(At("mysql", "bin", "mysql.exe"), Cli("keeper") + " --connect-timeout=5 --batch --skip-column-names --raw" + (schema == null ? "" : " --database=waystone_" + schema), Root, stop,
            x => { lock (err) err.Add(x); }, input ?? new MemoryStream(Files.Utf.GetBytes(q)), sent, o);
        if (c != 0) { string e = string.Join(" ", err); Log.Say("sql: " + e); throw new PlainError("База ответила ошибкой: " + (e.Length > 200 ? e.Substring(0, 200) : e)); }
        return Files.Utf.GetString(o.ToArray()).Trim();
    }
    string DbArgs { get { return "--no-defaults --no-monitor --basedir=" + Procs.Quote(At("mysql")) + " --datadir=" + Procs.Quote(State_("database")) + " --tmpdir=" + Procs.Quote(State_("temp")) + " --log-error=" + Procs.Quote(State_("logs", "mysql.log")) +
        " --skip-log-bin --mysqlx=OFF --local-infile=0 --skip-name-resolve --innodb-buffer-pool-size=384M --innodb-redo-log-capacity=192M --performance-schema=OFF --max-connections=40 --max-allowed-packet=128M"; } }
    /// A new empty database with passwords made on this computer.
    public void CreateDb(CancellationToken stop) {
        foreach (string d in new[] { "private", "logs", "temp", "backup" }) Directory.CreateDirectory(State_(d));
        var me = WindowsIdentity.GetCurrent().User; var acl = new DirectorySecurity(); acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow)); Directory.SetAccessControl(State_("private"), acl);
        if (Directory.Exists(State_("database"))) Directory.Move(State_("database"), State_("database-unfinished-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        var q = new StringBuilder("ALTER USER 'root'@'localhost' IDENTIFIED BY '" + Secret() + "';\n");
        foreach (string s in Schemas) q.Append("CREATE DATABASE waystone_" + s + " CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;\n");
        foreach (string who in new[] { "server", "keeper" }) {
            string k = Secret(); File.WriteAllText(Ini(who), "[client]\npassword=" + k + "\n"); q.Append("CREATE USER '" + who + "'@'127.0.0.1' IDENTIFIED BY '" + k + "';\n");
            foreach (string s in Schemas) q.Append("GRANT ALL ON waystone_" + s + ".* TO '" + who + "'@'127.0.0.1';\n");
        }
        q.Append("GRANT SHUTDOWN, PROCESS ON *.* TO 'keeper'@'127.0.0.1';\n");
        string first = State_("private", "first.sql"); File.WriteAllText(first, q.ToString());
        try { int c = Procs.Run(Mysqld, DbArgs + " --initialize --init-file=" + Procs.Quote(first), Root, stop, null); if (c != 0) throw new PlainError("База не создалась (код " + c + "). Подробности: " + State_("logs", "mysql.log")); }
        finally { File.Delete(first); }
    }
    public void OpenDb(Action<string> note, CancellationToken stop) {
        var on = Procs.Of(Mysqld); int pid;
        if (on.Count > 0 && Ports.Local(Port.Db) == on[0]) { Sql(null, "SELECT 1"); return; }
        if (on.Count > 0) CloseDb();
        if (Ports.Busy(Port.Db) != null) { Port.Db = Ports.Free(43351); Json.Save(State_("ports.json"), Port); }   // only our own server uses it, so any free one will do
        Directory.CreateDirectory(State_("temp")); long at = 0; string log = State_("logs", "mysql.log"); if (File.Exists(log)) at = new FileInfo(log).Length;
        pid = Procs.Start(Mysqld, DbArgs + " --bind-address=127.0.0.1 --port=" + Port.Db, At("mysql"));
        for (int i = 0; ; i++) {
            if (stop.WaitHandle.WaitOne(250)) stop.ThrowIfCancellationRequested();
            if (!Procs.Is(pid, Mysqld)) { string t = File.Exists(log) ? Files.Text(log, 6000) : ""; Log.Say("mysqld left: " + t); throw new PlainError(t.Contains("No space") || t.Contains("disk is full") ? "На диске нет места для базы." : "База закрылась при запуске.", true); }
            if (Ports.Local(Port.Db) == pid) try { Sql(null, "SELECT 1"); return; } catch (PlainError) { }
            if (i == 40 && note != null) note("восстанавливается после обрыва");
            if (i > 1200) throw new PlainError("База не ответила за пять минут.", true);
        }
    }
    public string BackupDb(IEnumerable<string> schemas, string tag, Report say, CancellationToken stop) {
        string dir = State_("backup", "db-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + tag), tmp = dir + ".part"; Directory.CreateDirectory(tmp);
        foreach (string s in schemas) {
            if (say != null) say(null, -1, "сохраняю копию: " + s); var err = new List<string>(); int c;
            using (var f = File.Create(Path.Combine(tmp, s + ".sql.gz"))) using (var z = new GZipStream(f, CompressionLevel.Fastest))
                c = Procs.Run(At("mysql", "bin", "mysqldump.exe"), Cli("keeper").Replace(" --connect-timeout=5", "") + " --single-transaction --no-tablespaces --set-gtid-purged=OFF --hex-blob waystone_" + s, Root, stop, x => { lock (err) err.Add(x); }, null, null, z);
            if (c != 0) { Files.Drop(tmp); Log.Say("dump: " + string.Join(" ", err)); throw new PlainError("Не удалось сохранить копию базы, поэтому обновление не начато."); }
        }
        Directory.Move(tmp, dir); return dir;
    }
    public void RestoreDb(string dir, CancellationToken stop) {
        foreach (string f in Directory.GetFiles(dir, "*.sql.gz")) {
            string s = Path.GetFileName(f).Replace(".sql.gz", ""); if (!Schemas.Contains(s)) continue;
            Sql(null, "DROP DATABASE waystone_" + s + "; CREATE DATABASE waystone_" + s + " CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;"); ImportGz(s, f, null, stop);
        }
        Log.Say("database put back from " + dir);
    }
    public void ImportGz(string schema, string file, Action<double> part, CancellationToken stop) {
        using (var f = File.OpenRead(file)) using (var z = new GZipStream(f, CompressionMode.Decompress))
        using (var join = new Chain(Files.Utf.GetBytes("SET FOREIGN_KEY_CHECKS=0;SET UNIQUE_CHECKS=0;\n"), z)) Sql(schema, null, join, n => { if (part != null) part(f.Position / (double)f.Length); }, stop);
    }

    // ---- numbered changes: the only way anything reaches the player's characters ----
    public static readonly Regex StepName = new Regex(@"^(\d{4})-(auth|characters|world|playerbots)-[a-z0-9-]+\.sql$");
    const string Book = "CREATE TABLE IF NOT EXISTS waystone_migrations (id VARCHAR(120) NOT NULL PRIMARY KEY, sha CHAR(64) NOT NULL, applied DATETIME NOT NULL);";
    List<string> StepFiles() { string d = At("changes"); return Directory.Exists(d) ? Directory.GetFiles(d, "*.sql").Where(f => StepName.IsMatch(Path.GetFileName(f))).OrderBy(Path.GetFileName, StringComparer.Ordinal).ToList() : new List<string>(); }
    public void MarkSteps() {   // a fresh base already contains those up to its own number; later ones are applied at the first start
        string level = At("db", "base", "level.txt"); int upto = File.Exists(level) ? int.Parse(File.ReadAllText(level).Trim()) : 0;
        string q = Book; foreach (string f in StepFiles().Where(x => int.Parse(Path.GetFileName(x).Substring(0, 4)) <= upto)) q += "INSERT IGNORE INTO waystone_migrations VALUES('" + Path.GetFileName(f) + "','" + Files.Hash(f) + "',NOW());"; Sql("auth", q);
    }
    /// Characters and accounts are never dropped, emptied or replaced by an update.
    public static string Forbidden(string file, string sql) {
        string s = Regex.Replace(sql, @"/\*(?!!).*?\*/|--[ \t].*?$|#.*?$", " ", RegexOptions.Singleline | RegexOptions.Multiline); string db = StepName.Match(file).Groups[2].Value;
        if (Regex.IsMatch(s, @"\b(DROP|CREATE)\s+(DATABASE|SCHEMA)\b|\bGRANT\b|\bREVOKE\b|\b(CREATE|DROP|ALTER)\s+USER\b|\bUSE\s+`?\w|\bOUTFILE\b|\bwaystone_(auth|characters|world|playerbots)\b", RegexOptions.IgnoreCase)) return "выходит за пределы своей базы";
        if (db != "world" && Regex.IsMatch(s, @"\bDROP\s+TABLE\b|\bTRUNCATE\b|\bREPLACE\s+INTO\b|\bRENAME\s+TABLE\b|\bDELETE\s+FROM\s+[`\w.]+\s*(;|$)", RegexOptions.IgnoreCase)) return "стирает таблицы игрока";
        return null;
    }
    public int Migrate(Report say, Action<string> saved, CancellationToken stop) {
        Sql("auth", Book); var done = Sql("auth", "SELECT id, sha FROM waystone_migrations").Split('\n').Where(x => x.Contains("\t")).ToDictionary(x => x.Split('\t')[0], x => x.Split('\t')[1].Trim());
        var todo = StepFiles().Where(f => !done.ContainsKey(Path.GetFileName(f))).ToList(); if (todo.Count == 0) return 0;
        foreach (string f in todo) { string why = Forbidden(Path.GetFileName(f), File.ReadAllText(f)); if (why != null) throw new PlainError("Обновление базы " + Path.GetFileName(f) + " " + why + ". Оно не применено."); }
        var touched = new[] { "auth", "characters" }.Concat(todo.Select(f => StepName.Match(Path.GetFileName(f)).Groups[2].Value)).Distinct();
        string copy = BackupDb(touched, "before-update", say, stop); if (saved != null) saved(copy);
        try {
            for (int i = 0; i < todo.Count; i++) {
                string n = Path.GetFileName(todo[i]); say(null, i / (double)todo.Count, n);
                using (var f = File.OpenRead(todo[i])) Sql(StepName.Match(n).Groups[2].Value, null, f, null, stop);
                Sql("auth", "INSERT INTO waystone_migrations VALUES('" + n + "','" + Files.Hash(todo[i]) + "',NOW())"); Log.Say("applied " + n);
            }
        } catch (Exception) { RestoreDb(copy, CancellationToken.None); throw; }
        return todo.Count;
    }

    // ---- accounts: the same SRP6 values the server itself would write ----
    static readonly BigInteger N = BigInteger.Parse("0894B645E89E1535BBDAD5B8B290650530801B18EBFBF5E8FAB3C82872A3E9BB7", System.Globalization.NumberStyles.HexNumber);
    static string Upper(string s) { return new string(s.Select(c => c >= 'a' && c <= 'z' ? (char)(c - 32) : c).ToArray()); }
    public static byte[] Verifier(string user, string pass, byte[] salt) {
        using (var h = SHA1.Create()) {
            var x = h.ComputeHash(salt.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(Upper(user) + ":" + Upper(pass)))).ToArray());
            var v = BigInteger.ModPow(7, new BigInteger(x.Concat(new byte[] { 0 }).ToArray()), N).ToByteArray(); Array.Resize(ref v, 32); return v;
        }
    }
    public void AddAccount(string user, string pass) {
        if (!Regex.IsMatch(user ?? "", "^[A-Za-z0-9]{3,16}$")) throw new PlainError("Имя для входа: от 3 до 16 латинских букв и цифр.");
        if (!Regex.IsMatch(pass ?? "", "^[A-Za-z0-9!@#$%^&*_-]{6,16}$")) throw new PlainError("Пароль: от 6 до 16 латинских букв и цифр.");
        if (Upper(user).StartsWith("RNDBOT")) throw new PlainError("Такие имена заняты ботами. Выбери другое.");
        if (Sql("auth", "SELECT COUNT(*) FROM account WHERE username='" + Upper(user) + "'") != "0") throw new PlainError("Вход «" + user + "» уже есть. Выбери другое имя.");
        var salt = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(salt);
        Sql("auth", "INSERT INTO account(username,salt,verifier,expansion,reg_mail,email,joindate) VALUES('" + Upper(user) + "',0x" + Files.Hex(salt) + ",0x" + Files.Hex(Verifier(user, pass, salt)) + ",2,'','',NOW()); INSERT IGNORE INTO realmcharacters(realmid,acctid,numchars) SELECT r.id,a.id,0 FROM realmlist r, account a WHERE a.username='" + Upper(user) + "';");
    }

    // ---- start ----
    void Configs() {
        string from = At("server", "templates"), to = At("server", "configs");
        foreach (string f in Directory.GetFiles(from, "*.conf", SearchOption.AllDirectories)) {
            string t = File.ReadAllText(f).Replace("{{DB}}", "127.0.0.1;" + Port.Db + ";server;" + Password("server") + ";waystone_").Replace("{{AUTHPORT}}", "" + Port.Auth).Replace("{{WORLDPORT}}", "" + Port.World).Replace("{{DATA}}", At("data").Replace('\\', '/')).Replace("{{LOGS}}", State_("logs").Replace('\\', '/'));
            if (t.Contains("{{")) throw new PlainError("Шаблон настроек " + Path.GetFileName(f) + " не подходит к этой версии лаунчера. Обнови лаунчер.");
            Files.Save(Path.Combine(to, f.Substring(from.Length + 1)), t);
        }
    }
    int count; long at;
    public override void Start(Action<int> stage, Report say, CancellationToken stop) {
        stage(0);
        if (!Have.Ready) throw new PlainError("Игра ещё не установлена до конца. Нажми «Установить».");
        foreach (string f in new[] { World, Auth, Mysqld, At("data", "dbc", "Spell.dbc"), At("data", "maps"), At("data", "vmaps"), Ini("server"), Ini("keeper") }) if (!File.Exists(f) && !Directory.Exists(f)) throw new PlainError("Не хватает файла " + f.Substring(Root.Length + 1) + ". Нажми «Проверить файлы» в настройках.");
        if (Files.Free(Root) < 3L << 30) throw new PlainError("На диске " + Path.GetPathRoot(Root) + " свободно " + Files.Size(Files.Free(Root)) + ". Нужно хотя бы 3 ГБ.");
        int alive = Procs.Of(World).FirstOrDefault();
        if (alive == 0 || Procs.Of(Auth).Count == 0 || Procs.Of(Mysqld).Count == 0) { Close(true); alive = 0; }
        if (alive == 0) {
            string b = Ports.Busy(Port.Auth); if (b != null) throw new PlainError("Вход в мир занят: " + b + ". Закрой другой сервер WoW и нажми «Играть» снова.");
            if (Ports.Busy(Port.World) != null) { Port.World = Ports.Free(8085); Json.Save(State_("ports.json"), Port); }
            stage(1); OpenDb(x => say(null, -1, x), stop);
            stage(2); Migrate(say, x => { if (Saved != null) Saved(x); }, stop);
            Sql("auth", "UPDATE realmlist SET address='127.0.0.1',localAddress='127.0.0.1',localSubnetMask='255.255.255.255',port=" + Port.World + ",flag=2 WHERE id=1;"); Configs();
            stage(3); int a = Procs.Start(Auth, "--config " + Procs.Quote(At("server", "configs", "authserver.conf")), At("server")); Await(a, Auth, Port.Auth, 45, "auth.log", null, stop);
            stage(4); count = 0; at = 0; string log = State_("logs", "world.log"); if (File.Exists(log)) { File.Delete(log + ".old"); File.Move(log, log + ".old"); }
            alive = Procs.Start(World, "--config " + Procs.Quote(At("server", "configs", "worldserver.conf")), At("server"));
        } else stage(4);
        Await(alive, World, Port.World, 240, "world.log", p => say(null, p, null), stop);
    }
    public Action<string> Saved;
    /// Ready means: our own process listens on 127.0.0.1. Gives up only when neither the port nor the log moves for the given time.
    void Await(int pid, string exe, int port, int quiet, string logname, Action<double> part, CancellationToken stop) {
        string log = State_("logs", logname); DateTime moved = DateTime.UtcNow; int before = 0; double full; lock (set.Took) if (!set.Took.TryGetValue("lines/" + logname, out full)) full = 900;
        while (true) {
            if (stop.WaitHandle.WaitOne(250)) stop.ThrowIfCancellationRequested();
            if (Ports.Local(port) == pid) { if (count > 100) lock (set.Took) set.Took["lines/" + logname] = count; return; }
            if (!Procs.Is(pid, exe)) throw new PlainError((exe == World ? "Мир закрылся при загрузке." : "Служба входа закрылась при запуске.") + Reason(log), true);
            if (part != null) { int n = Lines(log, ref at, ref count); if (n != before) { before = n; moved = DateTime.UtcNow; } part(Math.Min(.97, n / full)); }
            if ((DateTime.UtcNow - moved).TotalSeconds > quiet) throw new PlainError((exe == World ? "Мир" : "Вход") + " не отвечает уже " + quiet / 60.0 + " мин." + Reason(log), true);
        }
    }
    static string Reason(string log) {
        if (!File.Exists(log)) return ""; string t = Files.Text(log, 20000);
        var x = Regex.Matches(t, @"(?im)^.*(could not|cannot|can't|error|failed|incompatible|not found).*$").Cast<Match>().LastOrDefault(); if (x == null) return "";
        string s = Regex.Replace(x.Value.Trim(), "[a-f0-9]{48}", "***"); return " В журнале: " + (s.Length > 160 ? s.Substring(0, 160) : s);
    }
}
/// A few bytes in front of another stream.
class Chain : Stream {
    readonly byte[] head; readonly Stream rest; int at;
    public Chain(byte[] head, Stream rest) { this.head = head; this.rest = rest; }
    public override int Read(byte[] b, int o, int n) { if (at < head.Length) { n = Math.Min(n, head.Length - at); Buffer.BlockCopy(head, at, b, o, n); at += n; return n; } return rest.Read(b, o, n); }
    public override bool CanRead { get { return true; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return false; } }
    public override long Length { get { throw new NotSupportedException(); } } public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
    public override void Flush() { } public override long Seek(long a, SeekOrigin b) { throw new NotSupportedException(); } public override void SetLength(long v) { throw new NotSupportedException(); } public override void Write(byte[] a, int b, int c) { throw new NotSupportedException(); }
}
}
