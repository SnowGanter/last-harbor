// WaystoneTests.exe unit | shot FILE TAB [busy|bad] | setup | play | playonly | stop | sql DB Q | account U P | tables DELTA STOCK OUT | idle SECONDS
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
namespace Waystone {
static partial class Tests {
    static int bad; static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
    static bool Throws(Action a, string part) { try { a(); return false; } catch (PlainError e) { return e.Message.Contains(part); } }
    static string last; static void Show(string s, double p, double sec) { string l = s + " " + (int)(p * 10) * 10 + "%"; if (l != last) { last = l; Console.WriteLine("  [" + l + (sec > 0 ? ", ещё " + Files.Time(sec) : "") + "]"); } }
    public static int Run(string[] a) {
        Console.OutputEncoding = Files.Utf; var none = CancellationToken.None;
        try { switch (a[0]) {
            case "shot": using (var w = new Window()) w.Shot(a[1], int.Parse(a[2]), a.Length > 3 ? a[3] : ""); return 0;
            case "unit": Unit(); return bad;
            case "bridge": using (var b = new Bridge(IPAddress.IsLoopback)) { b.Add(IPAddress.Loopback, int.Parse(a[1]), "127.0.0.1", int.Parse(a[2])); Thread.Sleep(int.Parse(a[3]) * 1000); } return 0;
            case "idle": using (var w = new Window { Quiet = true, ShowInTaskbar = false }) { w.StartPosition = System.Windows.Forms.FormStartPosition.Manual; w.Location = new System.Drawing.Point(-20000, -20000); int s = int.Parse(a[1]); TimeSpan c0 = TimeSpan.Zero; var me = Process.GetCurrentProcess(); int n = 0; var t = new System.Windows.Forms.Timer { Interval = 5000 }; Stopwatch q = null;
                t.Tick += (x, y) => { me.Refresh(); if (n++ == 0) { c0 = me.TotalProcessorTime; q = Stopwatch.StartNew(); } else if (q.Elapsed.TotalSeconds >= s) { double d = (me.TotalProcessorTime - c0).TotalSeconds; Console.WriteLine("за {0:0} с потрачено {1:0.000} с процессора = {2:0.00}% одного ядра, {3:0.000}% машины; память {4} МБ", q.Elapsed.TotalSeconds, d, d / q.Elapsed.TotalSeconds * 100, d / q.Elapsed.TotalSeconds * 100 / Environment.ProcessorCount, me.WorkingSet64 >> 20); w.Close(); } }; t.Start(); System.Windows.Forms.Application.Run(w); } return 0;
            case "tables": foreach (var t in Tables.Build(a[1], a[2])) File.WriteAllBytes(Path.Combine(a[3], t.Key + ".dbc"), t.Value); return 0;
            case "mpq": using (var w = new MpqWriter(a[1])) { foreach (string f in Directory.GetFiles(a[2], "*", SearchOption.AllDirectories)) w.Add(f.Substring(a[2].Length + 1), File.ReadAllBytes(f)); w.Finish(); } return 0;
        }
        var set = Settings.Load(); var h = new Home(set.Home == "" ? Path.GetTempPath() : set.Home, set); Log.Where = h.State_("logs", "launcher.log"); Action<string> trouble = x => Console.WriteLine("! " + x); var clock = Stopwatch.StartNew(); string said = "";
        switch (a[0]) {
            case "setup": Setup.Run(h, set, a[1], a[2], Show, none); said = "установлено"; break;
            case "play": said = Flow.Play_(h, set, true, Show, trouble, none); break;
            case "playonly": said = Flow.Play_(h, set, false, Show, trouble, none); break;
            case "stop": h.Stop(none); said = "выключено"; break;
            case "open": h.OpenDb(null, none); break; case "close": h.CloseDb(); break;
            case "sql": Console.WriteLine(h.Sql(a[1], a[2])); return 0;
            case "account": h.AddAccount(a[1], a[2]); break;
            case "look": said = h.Look().ToString(); break;
            case "unhook": Client.Disconnect(h); break;
            case "workshop": var ws = new Workshop(a[1], int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4])); if (a[5] == "look") said = ws.Look().ToString(); else if (a[5] == "stop") ws.Stop(none); else said = Play.Run(ws, set, a[5] == "play", Show, trouble, none); break;
        }
        Console.WriteLine("= " + said + "  (" + clock.Elapsed.TotalSeconds.ToString("0.0") + " с)"); return 0; }
        catch (PlainError e) { Console.WriteLine("ОШИБКА: " + e.Message); return 1; }
    }
    static void Unit() {
        // SRP6 against values computed independently (tests/srp.py)
        var salt = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray(); string want = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "srp.txt")).Trim(); Is(Files.Hex(Home.Verifier("Test", "secret1", salt)) == want, "проверочное число пароля");
        var v = new Invite { Address = "100.64.1.2", Auth = 3724, World = 8085, Kind = "Tailscale", Version = "1.0.0" }; string s = v.ToString(); var b = Invite.Parse("  " + s.Insert(20, "\r\n")); Is(b.Address == v.Address && b.World == 8085 && b.Kind == "Tailscale" && b.Version == "1.0.0", "приглашение туда и обратно: " + s);
        Is(Throws(() => Invite.Parse(s.Substring(0, s.Length - 2)), "не полностью"), "обрезанное приглашение"); Is(Throws(() => Invite.Parse("привет"), "не приглашение"), "чужой текст"); Is(Throws(() => Invite.Parse(new Invite { Address = "8.8.8.8", Auth = 3724, World = 8085, Kind = "", Version = "" }.ToString()), "частной"), "адрес из интернета отклонён"); Is(Invite.Parse("26.1.2.3").World == 8085, "просто адрес");
        Is(Links.Kind("Tailscale", "Tailscale Tunnel", new byte[] { 100, 70, 0, 1 }, false) == "Tailscale" && Links.Kind("ZeroTier One [x]", "ZeroTier Virtual Port", new byte[] { 10, 147, 0, 1 }, false) == "ZeroTier" && Links.Kind("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter", new byte[] { 26, 1, 1, 1 }, true) == "Radmin VPN" && Links.Kind("Hamachi", "LogMeIn Hamachi Virtual Ethernet Adapter", new byte[] { 25, 1, 1, 1 }, false) == "Hamachi" && Links.Kind("wg0", "WireGuard Tunnel", new byte[] { 10, 0, 0, 2 }, false) == "WireGuard" && Links.Kind("Ethernet", "Realtek", new byte[] { 192, 168, 1, 5 }, true) == "Локальная сеть", "имена сетей");
        Is(Links.Kind("vEthernet (WSL)", "Hyper-V Virtual", new byte[] { 172, 20, 0, 1 }, false) == null && Links.Kind("Ethernet", "Realtek", new byte[] { 85, 1, 1, 1 }, true) == null, "виртуальные и внешние адреса не предлагаются"); foreach (var l in Links.All()) Console.WriteLine("      " + l.Kind + " | " + l.Name);
        Is(Home.Forbidden("0001-characters-x.sql", "ALTER TABLE a ADD b INT; UPDATE a SET b=1 WHERE c=2;") == null, "обычное изменение"); foreach (string q in new[] { "DROP TABLE characters;", "truncate characters", "DELETE FROM characters;", "REPLACE INTO characters VALUES(1)", "/*!50000 DROP DATABASE x */", "USE `waystone_auth`; SELECT 1" }) Is(Home.Forbidden("0001-characters-x.sql", q) != null, "запрещено: " + q); Is(Home.Forbidden("0001-world-x.sql", "DELETE FROM creature_text; DROP TABLE IF EXISTS my;") == null, "мир менять можно");
        Is(Throws(() => Files.Inside(@"C:\a", @"..\b"), "путь") && Throws(() => Files.Inside(@"C:\a", @"C:\b"), "путь") && Files.Inside(@"C:\a", "b/c") == @"C:\a\b\c", "пути архива"); Is(Release.Allowed("https://github.com/a/b") && !Release.Allowed("https://github.com.evil.x/a/b") && !Release.Allowed("http://github.com/a/b") && Release.Allowed("http://127.0.0.1:8080/x"), "адрес выпуска");
        // bridge: an echo behind it, refusal by address, clear reasons
        var echo = new TcpListener(IPAddress.Loopback, 0); echo.Start(); int ep = ((IPEndPoint)echo.LocalEndpoint).Port; new Thread(() => { try { while (true) { var c = echo.AcceptTcpClient(); new Thread(() => { try { using (c) { var n = c.GetStream(); var z = new byte[65536]; int k; while ((k = n.Read(z, 0, z.Length)) > 0) n.Write(z, 0, k); } } catch (Exception) { } }) { IsBackground = true }.Start(); } } catch (SocketException) { } }) { IsBackground = true }.Start();
        int bp = Ports.Free(45100); using (var br = new Bridge(x => IPAddress.IsLoopback(x))) {
            br.Add(IPAddress.Loopback, bp, "127.0.0.1", ep); var data = new byte[3 << 20]; new Random(5).NextBytes(data);
            using (var c = new TcpClient("127.0.0.1", bp)) { var n = c.GetStream(); var t = new Thread(() => { n.Write(data, 0, data.Length); c.Client.Shutdown(SocketShutdown.Send); }); t.Start(); var got = new MemoryStream(); var z = new byte[65536]; int k; try { while (got.Length < data.Length && (k = n.Read(z, 0, z.Length)) > 0) got.Write(z, 0, k); } catch (IOException) { } Is(got.ToArray().SequenceEqual(data), "мост: 3 МБ туда и обратно, получено " + got.Length); }
            Thread.Sleep(300); Is(br.Live == 0, "соединения закрываются"); Is(Reach.Why("127.0.0.1", bp, "") == null, "порт отвечает"); Is(Throws(() => new Bridge(x => true).Add(IPAddress.Loopback, bp, "127.0.0.1", ep), "уже работает мир"), "занятый порт у гостя");
        }
        Is(Reach.Why("127.0.0.1", bp, "") .Contains("мир не открыт"), "порт закрыт: причина"); using (var br = new Bridge(x => false)) { br.Add(IPAddress.Loopback, bp, "127.0.0.1", ep); using (var c = new TcpClient("127.0.0.1", bp)) { c.ReceiveTimeout = 2000; int k = -1; try { k = c.GetStream().Read(new byte[1], 0, 1); } catch (IOException) { k = 0; } Is(k == 0, "чужая сеть отклоняется"); } }
        Is(Bridge.Same(IPAddress.Parse("10.1.2.3"), IPAddress.Parse("10.1.9.9"), IPAddress.Parse("255.255.0.0")) && !Bridge.Same(IPAddress.Parse("10.2.2.3"), IPAddress.Parse("10.1.9.9"), IPAddress.Parse("255.255.0.0")), "подсеть");
        // progress never goes back and the estimate follows the last run
        var set = new Settings(); double p0 = 0; bool up = true; var co = new Course(set, "t", new[] { "a", "b" }, new[] { 1.0, 1 }, (n, p, l) => { if (p < p0 - 1e-9) up = false; p0 = p; }); co.Stage(0); for (int i = 0; i < 5; i++) { co.Tick(-1, null); Thread.Sleep(60); } co.Stage(1); co.Tick(.5, null); co.Tick(1, null); Is(up && p0 < 1, "полоса идёт только вперёд"); Console.WriteLine(bad == 0 ? "ВСЕ ПРОШЛИ" : "ПРОВАЛОВ: " + bad);
    }
}
}
