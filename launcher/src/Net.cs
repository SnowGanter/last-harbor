// Who listens on a port, which private networks there are, and the bridge that carries the game to a friend.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Waystone {
class Listener { public IPAddress Address; public int Port, Pid; }
static class Ports {
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(byte[] table, ref int size, bool order, int family, int kind, int reserved);
    /// Every IPv4 listener. Reading the table costs well under a millisecond and opens no connection.
    public static List<Listener> All() {
        int size = 0; byte[] b = null; uint rc = 122;
        for (int i = 0; i < 5 && rc == 122; i++) { GetExtendedTcpTable(null, ref size, false, 2, 3, 0); size += 1024; b = new byte[size]; rc = GetExtendedTcpTable(b, ref size, false, 2, 3, 0); }
        var r = new List<Listener>(); if (rc != 0) return r;
        for (int i = 0, n = BitConverter.ToInt32(b, 0); i < n; i++) {
            int o = 4 + i * 24; var a = new byte[4]; Array.Copy(b, o + 4, a, 0, 4);
            r.Add(new Listener { Address = new IPAddress(a), Port = b[o + 8] << 8 | b[o + 9], Pid = BitConverter.ToInt32(b, o + 20) });
        }
        return r;
    }
    /// The process that would answer at 127.0.0.1:port. A listener on a VPN address only (Tailscale, our own bridge) is not the world.
    public static int Local(int port) {
        var x = All().FirstOrDefault(v => v.Port == port && (IPAddress.IsLoopback(v.Address) || v.Address.Equals(IPAddress.Any)));
        return x == null ? 0 : x.Pid;
    }
    /// Null if the port can be taken, otherwise the reason in plain words.
    public static string Busy(int port) {
        int pid = Local(port);
        if (pid != 0) return "порт " + port + " занят программой " + (Procs.Name(pid) ?? "номер " + pid);
        try { using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) { s.ExclusiveAddressUse = true; s.Bind(new IPEndPoint(IPAddress.Loopback, port)); } return null; }
        catch (SocketException e) { return e.SocketErrorCode == SocketError.AccessDenied ? "порт " + port + " зарезервирован Windows (обычно Hyper-V или WSL)" : "порт " + port + " занят"; }
    }
    public static int Free(int from) { for (int p = from; p < from + 60; p++) if (Busy(p) == null) return p; throw new PlainError("Не нашлось свободного порта от " + from + "."); }
}

class Link { public string Kind, Name, Address; public IPAddress Ip, Mask; public override string ToString() { return Kind + "  " + Address; } }
static class Links {
    static readonly string[] Virtual = { "hyper-v", "vethernet", "virtualbox", "vmware", "loopback", "docker", "wsl", "bluetooth", "npcap" };
    /// Name first; the address range only decides where the name says nothing.
    public static string Kind(string name, string about, byte[] ip, bool gateway) {
        string s = (name + " " + about).ToLowerInvariant();
        if (s.Contains("tailscale")) return "Tailscale";
        if (s.Contains("zerotier")) return "ZeroTier";
        if (s.Contains("radmin")) return "Radmin VPN";
        if (s.Contains("hamachi")) return "Hamachi";
        if (s.Contains("wireguard") || s.Contains("wintun")) return "WireGuard";
        if (Virtual.Any(s.Contains)) return null;
        if (ip[0] == 100 && ip[1] >= 64 && ip[1] < 128) return gateway ? null : "Tailscale";
        if (ip[0] == 169 && ip[1] == 254) return null;
        bool home = ip[0] == 10 || ip[0] == 192 && ip[1] == 168 || ip[0] == 172 && ip[1] >= 16 && ip[1] < 32;
        return home ? (gateway ? "Локальная сеть" : "Другая частная сеть") : null;   // an outside address is never offered
    }
    static readonly string[] Order = { "Tailscale", "ZeroTier", "Radmin VPN", "Hamachi", "WireGuard", "Локальная сеть", "Другая частная сеть" };
    public static List<Link> All() {
        var r = new List<Link>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces()) {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var p = n.GetIPProperties(); bool gate = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var u in p.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)) {
                string k = Kind(n.Name, n.Description, u.Address.GetAddressBytes(), gate);
                if (k != null) r.Add(new Link { Kind = k, Name = n.Name, Address = u.Address.ToString(), Ip = u.Address, Mask = u.IPv4Mask });
            }
        }
        return r.OrderBy(x => Array.IndexOf(Order, x.Kind)).ToList();
    }
}

/// WAYSTONE1-<base64url of "address|auth|world|kind|version">-<4 letters that catch a cut-off copy>
class Invite {
    public string Address, Kind, Version; public int Auth, World;
    static string Sum(string s) { using (var h = System.Security.Cryptography.SHA256.Create()) return Files.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Substring(0, 4); }
    public override string ToString() {
        string b = Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("|", Address, Auth, World, Kind, Version))).TrimEnd('=').Replace('+', '.').Replace('/', '_');
        return "WAYSTONE1-" + b + "-" + Sum(b);
    }
    public static Invite Parse(string s) {
        IPAddress ip; s = new string((s ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (s.Length < 300 && IPAddress.TryParse(s, out ip) && ip.AddressFamily == AddressFamily.InterNetwork && s.Count(c => c == '.') == 3) return Checked(new Invite { Address = ip.ToString(), Auth = 3724, World = 8085, Kind = "", Version = "" });
        var p = s.Split('-');
        if (p.Length != 3 || p[0] != "WAYSTONE1" || s.Length > 300) throw new PlainError("Это не приглашение Waystone. Скопируй его целиком: строка начинается с WAYSTONE1.");
        if (Sum(p[1]) != p[2]) throw new PlainError("Приглашение скопировано не полностью. Попроси прислать его ещё раз.");
        try {
            string b = p[1].Replace('.', '+').Replace('_', '/'); b += new string('=', (4 - b.Length % 4) % 4);
            var v = Encoding.UTF8.GetString(Convert.FromBase64String(b)).Split('|');
            return Checked(new Invite { Address = IPAddress.Parse(v[0]).ToString(), Auth = int.Parse(v[1]), World = int.Parse(v[2]), Kind = v[3], Version = v[4] });
        } catch (Exception e) { if (e is PlainError) throw; throw new PlainError("Приглашение повреждено. Попроси прислать его ещё раз."); }
    }
    static Invite Checked(Invite v) {
        var b = IPAddress.Parse(v.Address).GetAddressBytes();
        bool ok = b.Length == 4 && (b[0] == 10 || b[0] == 25 || b[0] == 26 || b[0] == 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 100 && b[1] >= 64 && b[1] < 128);
        if (!ok || v.Auth < 1024 || v.World < 1024 || v.Auth > 65535 || v.World > 65535) throw new PlainError("В приглашении адрес не из частной сети. Подключаться к нему нельзя.");
        return v;
    }
}

static class Reach {
    /// Null when the port answers, otherwise why not and what to do.
    public static string Why(string address, int port, string kind, int wait = 4000) {
        using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) {
            try {
                var a = s.BeginConnect(IPAddress.Parse(address), port, null, null);
                if (!a.AsyncWaitHandle.WaitOne(wait)) return "Хозяин не отвечает (порт " + port + "). Чаще всего это брандмауэр Windows у хозяина или вы в разных сетях" + (string.IsNullOrEmpty(kind) ? "." : " " + kind + ".");
                s.EndConnect(a); return null;
            } catch (SocketException e) {
                switch (e.SocketErrorCode) {
                    case SocketError.ConnectionRefused: return "Компьютер хозяина виден, но мир не открыт (порт " + port + "). Хозяину нужно запустить мир и включить «Открыть мир друзьям».";
                    case SocketError.NetworkUnreachable: case SocketError.HostUnreachable: return "Нет пути к " + address + ". Включи " + (string.IsNullOrEmpty(kind) ? "ту же сеть, что у хозяина" : kind) + " и проверь, что вы в одной сети.";
                    case SocketError.TimedOut: return "Хозяин не отвечает (порт " + port + "). Проверь брандмауэр у хозяина и что вы в одной сети.";
                    default: return "Нет связи с " + address + ":" + port + " (" + e.SocketErrorCode + ").";
                }
            }
        }
    }
}

/// Carries connections from one address to another. The world itself always stays on 127.0.0.1, so realmlist never has to change:
/// the host's bridge listens on the chosen private network only, the guest's bridge listens on 127.0.0.1 only. Idle it costs nothing.
class Bridge : IDisposable {
    readonly List<TcpListener> open = new List<TcpListener>(); readonly Func<IPAddress, bool> allow; int live;
    public int Live { get { return live; } }
    public event Action Changed;
    public Bridge(Func<IPAddress, bool> allow) { this.allow = allow; }
    public void Add(IPAddress on, int port, string to, int toPort) {
        var l = new TcpListener(on, port); l.ExclusiveAddressUse = true;
        try { l.Start(16); }
        catch (SocketException e) {
            Dispose();
            throw new PlainError(e.SocketErrorCode == SocketError.AddressNotAvailable ? "Эта сеть отключилась. Выбери другую." :
                IPAddress.IsLoopback(on) ? "На этом компьютере уже работает мир (" + (Ports.Busy(port) ?? "порт " + port + " занят") + "). Останови его и подключись снова." : "Порт " + port + " в этой сети уже занят.");
        }
        open.Add(l); Accept(l, IPAddress.Parse(to), toPort);
    }
    async void Accept(TcpListener l, IPAddress to, int port) {
        while (true) {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { return; } catch (InvalidOperationException) { return; } catch (SocketException) { if (!open.Contains(l)) return; continue; }
            if (live >= 64 || !allow(((IPEndPoint)c.Client.RemoteEndPoint).Address)) { c.Close(); continue; }
            Pair(c, to, port);
        }
    }
    async void Pair(TcpClient a, IPAddress to, int port) {
        Interlocked.Increment(ref live); Say();
        using (a) using (var b = new TcpClient()) try {
            a.NoDelay = b.NoDelay = true; await b.ConnectAsync(to, port).ConfigureAwait(false);
            var x = a.GetStream(); var y = b.GetStream();
            var one = Flow_(x, y, b.Client); var two = Flow_(y, x, a.Client);
            // one side said its last word: the other may finish its own, but not for ever
            await Task.WhenAny(one, two).ConfigureAwait(false); await Task.WhenAny(Task.WhenAll(one, two), Task.Delay(15000)).ConfigureAwait(false);
        } catch (Exception) { }
        Interlocked.Decrement(ref live); Say();
    }
    static async Task Flow_(Stream from, Stream to, Socket end) { try { await from.CopyToAsync(to, 16384).ConfigureAwait(false); } catch (Exception) { } try { end.Shutdown(SocketShutdown.Send); } catch (Exception) { } }
    void Say() { var c = Changed; if (c != null) c(); }
    public void Dispose() { var o = open.ToArray(); open.Clear(); foreach (var l in o) l.Stop(); }
    public static bool Same(IPAddress a, IPAddress b, IPAddress mask) {
        byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes();
        return x.Length == 4 && Enumerable.Range(0, 4).All(i => (x[i] & m[i]) == (y[i] & m[i]));
    }
}
}
