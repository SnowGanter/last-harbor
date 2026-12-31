// Hidden background programs: start, recognise by exact path, stop politely. Nothing is ever stopped by name.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Waystone {
static class Procs {
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr f, bool add);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GenerateConsoleCtrlEvent(uint kind, int group);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info { public int cb; public string r, desk, title; public int x, y, w, h, cw, ch, fill, flags; public short show, n; public IntPtr p, i, o, e; }
    [StructLayout(LayoutKind.Sequential)] struct Made { public IntPtr p, t; public int pid, tid; }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessW(string app, StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref Info i, out Made m);

    /// Full path of a living process; null if there is none. The path is compared, because numbers of dead processes are given out again.
    public static string Image(int pid) {
        if (pid <= 0) return null;
        IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
        try { uint code; if (GetExitCodeProcess(h, out code) && code != 259) return null; var b = new StringBuilder(4096); int n = b.Capacity; return QueryFullProcessImageNameW(h, 0, b, ref n) ? b.ToString() : null; }
        finally { CloseHandle(h); }
    }
    public static string Name(int pid) { string p = Image(pid); if (p != null) return Path.GetFileName(p); try { using (var x = Process.GetProcessById(pid)) return x.ProcessName; } catch (Exception) { return null; } }
    public static bool Is(int pid, string exe) { string p = Image(pid); return p != null && Same(p, exe); }
    public static bool Same(string a, string b) { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
    public static List<int> Of(string exe) {
        var r = new List<int>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) using (p) if (Is(p.Id, exe)) r.Add(p.Id);
        return r;
    }
    public static string Quote(string s) { return s.IndexOfAny(new[] { ' ', '\t' }) < 0 ? s : "\"" + s + "\""; }
    /// Runs on after the launcher is closed; own hidden console, so that it can be asked to finish.
    public static int Start(string exe, string args, string dir) {
        var i = new Info(); i.cb = Marshal.SizeOf(typeof(Info)); i.flags = 1; i.show = 0; Made m;
        if (!CreateProcessW(exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0x08000000 | 0x200 | 0x4000, IntPtr.Zero, dir, ref i, out m)) {
            int e = Marshal.GetLastWin32Error();
            throw new PlainError(e == 2 ? "Нет файла " + Path.GetFileName(exe) + ". Возможно, его убрал антивирус. Нажми «Проверить файлы» в настройках." : e == 225 ? "Антивирус не дал запустить " + Path.GetFileName(exe) + "." : "Windows не запустила " + Path.GetFileName(exe) + " (ошибка " + e + ").", e != 2 && e != 225);
        }
        CloseHandle(m.t); CloseHandle(m.p); Log.Say("start " + Path.GetFileName(exe) + " " + m.pid); return m.pid;
    }
    static readonly object console = new object();
    /// Ctrl+Break to the hidden console of exactly this process: the world saves everyone and leaves.
    public static bool Ask(int pid) {
        lock (console) {
            FreeConsole(); if (!AttachConsole(pid)) return false;
            SetConsoleCtrlHandler(IntPtr.Zero, true);
            try { return GenerateConsoleCtrlEvent(1, pid); } finally { Thread.Sleep(120); FreeConsole(); SetConsoleCtrlHandler(IntPtr.Zero, false); }
        }
    }
    public static bool Gone(int pid, string exe, int seconds) {
        for (int i = 0; i < seconds * 5; i++) { if (!Is(pid, exe)) return true; Thread.Sleep(200); }
        return !Is(pid, exe);
    }
    /// Polite first; by force only a process that is ours by its exact path and has not left in time.
    public static void Stop(int pid, string exe, int seconds, bool force) {
        if (!Is(pid, exe)) return;
        Ask(pid); if (Gone(pid, exe, seconds) || !force) return;
        Log.Say("kill " + Path.GetFileName(exe) + " " + pid);
        try { using (var p = Process.GetProcessById(pid)) if (Is(pid, exe)) { p.Kill(); p.WaitForExit(8000); } } catch (ArgumentException) { } catch (System.ComponentModel.Win32Exception) { }
    }
    /// A short helper program: output lines go to the callback, the error text comes back with the code.
    public static int Run(string exe, string args, string dir, CancellationToken stop, Action<string> line, Stream input = null, Action<long> sent = null, Stream output = null, bool idle = false) {
        var si = new ProcessStartInfo(exe, args) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8 };
        Process p;
        try { p = Process.Start(si); } catch (System.ComponentModel.Win32Exception e) { throw new PlainError(e.NativeErrorCode == 2 ? "Нет файла " + Path.GetFileName(exe) + ". Нажми «Проверить файлы» в настройках." : "Windows не запустила " + Path.GetFileName(exe) + "."); }
        using (p) {
            try { p.PriorityClass = idle ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            using (stop.Register(() => { try { p.Kill(); } catch (Exception) { } })) {
                var ends = new CountdownEvent(output == null ? 2 : 1); p.ErrorDataReceived += (s, e) => { if (e.Data == null) ends.Signal(); else if (line != null) line(e.Data); }; p.BeginErrorReadLine();
                Thread copy = null;
                if (output != null) { copy = new Thread(() => { try { p.StandardOutput.BaseStream.CopyTo(output); } catch (IOException) { } }); copy.IsBackground = true; copy.Start(); }
                else { p.OutputDataReceived += (s, e) => { if (e.Data == null) ends.Signal(); else if (line != null) line(e.Data); }; p.BeginOutputReadLine(); }
                try {
                    if (input != null) { var b = new byte[1 << 17]; int n; long all = 0; while ((n = input.Read(b, 0, b.Length)) > 0) { p.StandardInput.BaseStream.Write(b, 0, n); all += n; if (sent != null) sent(all); } }
                    p.StandardInput.Close();
                } catch (IOException) { }   // the program has left early: its code and words tell why
                while (!p.WaitForExit(1000)) { }
                if (copy != null) copy.Join(); ends.Wait(3000);   // a grandchild may have kept the pipe open: its silence must not hold us
            }
            stop.ThrowIfCancellationRequested(); return p.ExitCode;
        }
    }
    public static bool Front(int pid) {
        try { using (var p = Process.GetProcessById(pid)) { IntPtr h = p.MainWindowHandle; if (h == IntPtr.Zero) return false; if (IsIconic(h)) ShowWindow(h, 9); return SetForegroundWindow(h); } } catch (ArgumentException) { return false; }
    }
}
}
