// Stands in for Wow.exe and, in the failure tests, for the server programs. Behaviour comes from a text file next to it: NAME.txt
using System; using System.IO; using System.Linq; using System.Net; using System.Net.Sockets; using System.Threading;
[assembly: System.Reflection.AssemblyFileVersion("3.3.5.12340")]
static class Stub { static int Main(string[] a) {
    string me = System.Reflection.Assembly.GetExecutingAssembly().Location, t = Path.ChangeExtension(me, ".txt"); string plan = File.Exists(t) ? File.ReadAllText(t) : "sleep 20000";
    var lines = plan.Split('\n').Select(x => x.Trim()).Where(x => x != "").ToList();
    if (lines.Count > 1) File.WriteAllText(t, string.Join("\n", lines.Skip(1)));   // the next run takes the next line
    foreach (string step in lines[0].Split(';')) { var w = step.Trim().Split(' '); if (w[0] == "sleep") Thread.Sleep(int.Parse(w[1])); if (w[0] == "exit") return int.Parse(w[1]); if (w[0] == "listen") new TcpListener(IPAddress.Loopback, int.Parse(w[1])).Start(); if (w[0] == "log") File.AppendAllText(w[1], "line\r\n"); }
    return 0; } }
