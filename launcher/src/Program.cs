using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
[assembly: AssemblyTitle("Waystone")]
[assembly: AssemblyProduct("Waystone")]
[assembly: AssemblyDescription("Лаунчер и установщик Waystone")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
namespace Waystone {
static class Program {
    public const string Version = "1.0.0";
    [STAThread] static int Main(string[] a) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
#if TESTS
        if (a.Length > 0) return Tests.Run(a);
#endif
        bool first; using (var one = new Mutex(true, @"Local\Waystone.Launcher", out first)) {
            if (!first) { foreach (int p in Procs.Of(Application.ExecutablePath)) if (p != System.Diagnostics.Process.GetCurrentProcess().Id && Procs.Front(p)) return 0; return 0; }
            Application.ThreadException += (s, e) => { Log.Say(e.Exception.ToString()); MessageBox.Show("Неожиданная ошибка: " + e.Exception.Message, "Waystone"); };
            Application.Run(new Window()); GC.KeepAlive(one); return 0;
        }
    }
}
}
