using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace LastHarbor {
sealed class Patch {
    public string Version;
    public string Clean;
    public string Sha;
    public byte[] Raw,Sig;
    public readonly List<Entry> Slots=new List<Entry>();
    static readonly HashSet<string> Names=new HashSet<string>(StringComparer.Ordinal){"patch-ruRU-5.MPQ","patch-ruRU-6.MPQ","patch-ruRU-8.MPQ"};
    public static bool Slot(string n){return n!=null&&Names.Contains(n);}
    public static Patch Parse(byte[] bytes,byte[] sig,RSAParameters key,string clean) {
        Guard.Is(bytes.Length<=32768&&key.Modulus!=null&&key.Modulus.Length>=256&&sig.Length==key.Modulus.Length,
                 "У патчей нет доверенной подписи.");
        using(var rsa=new RSACryptoServiceProvider(new CspParameters(24))){
            rsa.PersistKeyInCsp=false;rsa.ImportParameters(key);
            Guard.Is(rsa.VerifyData(bytes,CryptoConfig.MapNameToOID("SHA256"),sig),"Подпись патчей не подтверждена.");
        }
        XElement node;
        using(var r=XmlReader.Create(new MemoryStream(bytes,false),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                  XmlResolver=null,MaxCharactersInDocument=32768}))node=XDocument.Load(r).Root;
        string v=node==null?null:(string)node.Attribute("version");
        Guard.Is(node!=null&&node.Name=="patches"&&node.Attributes().Count()==3&&
              (string)node.Attribute("clean")==clean&&(string)node.Attribute("build")=="12340"&&v!=null&&
              Guard.VersionForm.IsMatch(v)&&new Version(v).ToString()==v,"Патчи не для этого чистого клиента 12340.");
        var result=new Patch{Version=v,Clean=clean,Raw=bytes,Sig=sig,Sha=Guard.Hash(bytes)};
        foreach(var x in node.Elements()){
            string name=(string)x.Attribute("name"),sha=(string)x.Attribute("sha256");
            Guard.Is(x.Name=="mpq"&&x.Attributes().Count()==3&&!x.Nodes().Any()&&Slot(name)&&
               !result.Slots.Any(s=>s.Path==name),"Патч пытается выйти за список игровых MPQ.");
            Guard.KnownHash(sha);
            result.Slots.Add(new Entry{Path=name,Hash=sha,Size=Guard.Num((string)x.Attribute("length"),4,256L<<20)});
        }
        Guard.Is(result.Slots.Count==3,"В комплекте нужны все 3 согласованных слота MPQ.");
        return result;
    }
}
interface IPatchFiles{Stream Get(Entry e,CancellationToken ct);}
sealed class DiskPatchFiles:IPatchFiles {
    readonly string root;
    public DiskPatchFiles(string path){root=Path.GetFullPath(path);Guard.Inspect(root);}
    public Stream Get(Entry e,CancellationToken ct){
        string p=Guard.In(root,e.Path);Guard.Inspect(p);return File.OpenRead(p);
    }
}
sealed class HubPatchFiles:IPatchFiles {
    readonly GitHubRelease release;
    public HubPatchFiles(GitHubRelease src){release=src;}
    public Stream Get(Entry e,CancellationToken ct){
        return release.PatchAsset(e.Path,e.Size,ct);
    }
}
sealed class PatchStage {
#if FIXTURE
    public int FixtureFailAfter;
#endif
    readonly string root,client;
    readonly RSAParameters key;
    readonly string clean;
    string Pending{get{return Guard.In(client,".harbor-patch-pending");}}
    public PatchStage(string managed,string folder,RSAParameters p,string cleanSha) {
        root=Path.GetFullPath(managed);client=Path.GetFullPath(folder);key=p;clean=cleanSha;
        Guard.KnownHash(clean);
        Guard.Is(client.StartsWith(Guard.In(root,"versions")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&
                 Path.GetDirectoryName(client)==Guard.In(root,"versions")&&Guard.VersionForm.IsMatch(Path.GetFileName(client))&&
                 !LocalProject.Overlaps(client),
                 "Патчи ставятся только в отдельный установленный клиент лаунчера.");
        Guard.Inspect(client);
        string point=Guard.In(client,".harbor-release.xml");Guard.Inspect(point);
        Guard.Is(File.Exists(point)&&Guard.HexFile(point,CancellationToken.None)==clean,"Чистый клиент не подтверждён.");
    }
    string Game(string leaf) {
        Guard.Is(Patch.Slot(leaf),"Это не игровая MPQ из согласованного списка.");
        string path=Guard.In(client,"Data/ruRU/"+leaf);Guard.Inspect(path);return path;
    }
    static string Existing(string p,CancellationToken ct){return File.Exists(p)?Guard.HexFile(p,ct):"-";}
    static void NeedStopped(string exe){
        foreach(var p in Process.GetProcessesByName("Wow")){
            using(p){
                try{Guard.Is(!String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase),
                             "Закрой этот клиент WoW перед обновлением.");}
                catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){throw new InstallError("Не могу подтвердить, что клиент закрыт. Закрой WoW для обновления.");}
            }
        }
    }
    static void Copy(Stream s,string path,long len,CancellationToken ct){
        using(var d=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            var buf=new byte[262144];long n=0;
            while(n<len){
                ct.ThrowIfCancellationRequested();
                int got=s.Read(buf,0,(int)Math.Min(buf.Length,len-n));
                Guard.Is(got>0,"Файл патча скачался не целиком.");n+=got;d.Write(buf,0,got);
            }
            Guard.Is(s.ReadByte()==-1,"Файл патча длиннее подписанного размера."); d.Flush(true);
        }
    }
    static void EnsureMpq(string f,Entry e,CancellationToken ct){
        Guard.Inspect(f);
        Guard.Is(File.Exists(f)&&new FileInfo(f).Length==e.Size&&Guard.HexFile(f,ct)==e.Hash,
                 "Хэш MPQ не совпал: "+e.Path);
        using(var file=File.OpenRead(f))
            Guard.Is(file.ReadByte()=='M'&&file.ReadByte()=='P'&&file.ReadByte()=='Q'&&file.ReadByte()==26,
                     "Неверный заголовок MPQ: "+e.Path);
    }
    static void Replace(string src,string dst) {
        Guard.Inspect(src);Guard.Inspect(dst);
        if(File.Exists(dst))File.Replace(src,dst,null);else File.Move(src,dst);
    }
    static void WriteSync(string p,byte[] bytes){
        using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            f.Write(bytes,0,bytes.Length);f.Flush(true);
        }
    }
    static byte[] ReadSmall(string p,int max){
        Guard.Inspect(p);using(var s=File.OpenRead(p))return Guard.Bounded(s,max,CancellationToken.None);
    }
    public string Preview(Patch p) {
        Guard.Is(p.Clean==clean && !Directory.Exists(Pending),"Нужно завершить предыдущую установку MPQ.");
        return p.Version+" • "+String.Join(", ",p.Slots.Select(e=>e.Path));
    }
    public void Apply(Patch p,IPatchFiles data,Action<string,int> progress,CancellationToken ct){
        Preview(p);
        p=Patch.Parse(p.Raw,p.Sig,key,clean);
        string exe=Guard.In(client,"Wow.exe");
        NeedStopped(exe);
        var marker=Guard.In(client,".harbor-patch-version");
        Guard.Inspect(marker);
        if(File.Exists(marker)){
            string previous=System.Text.Encoding.UTF8.GetString(ReadSmall(marker,256)).Trim();
            string[] parts=previous.Split(' ');
            Guard.Is(parts.Length==2 && Guard.VersionForm.IsMatch(parts[0])&&new Version(p.Version)>=new Version(parts[0]),
                     "Этот выпуск патчей старее установленного.");
            if(parts[0]==p.Version){
                Guard.Is(parts[1]==p.Sha,"Версия MPQ совпала, но запись издателя изменилась.");
                foreach(var e in p.Slots)EnsureMpq(Game(e.Path),e,ct);
                progress("Патчи уже стоят",100);return;
            }
        }
        string transaction=Guard.In(client,".harbor-patch-work-"+Guid.NewGuid().ToString("N"));
        Guard.Create(transaction);
        var log=new XElement("patch-journal",new XAttribute("manifest",p.Sha));
        int i=0;
        foreach(var e in p.Slots){
            ct.ThrowIfCancellationRequested();
            progress("Получаю "+e.Path,55+(i++*8));
            string temp=Guard.In(transaction,"new-"+e.Path),target=Game(e.Path);
            using(var input=data.Get(e,ct))using(var cancel=ct.Register(()=>input.Dispose()))Copy(input,temp,e.Size,ct);
            EnsureMpq(temp,e,ct);
            string current=Existing(target,ct);
            if(current!="-"){
                var backup=Guard.In(transaction,"old-"+e.Path);File.Copy(target,backup,false);
                Guard.Is(Existing(backup,ct)==current,"Не удалось проверить резервную копию MPQ.");
            }
            log.Add(new XElement("old",new XAttribute("name",e.Path),new XAttribute("sha",current)));
        }
        WriteSync(Guard.In(transaction,"patches.xml"),p.Raw);
        WriteSync(Guard.In(transaction,"patches.sig"),p.Sig);
        WriteSync(Guard.In(transaction,"journal.xml"),System.Text.Encoding.UTF8.GetBytes(log.ToString(SaveOptions.DisableFormatting)));
        ct.ThrowIfCancellationRequested();NeedStopped(exe);
        foreach(var n in log.Elements())Guard.Is(Existing(Game((string)n.Attribute("name")),ct)==(string)n.Attribute("sha"),
                                                  "Файлы изменились перед обновлением.");
        Guard.Inspect(Pending);Directory.Move(transaction,Pending);
        try{
            int written=0;
            foreach(var e in p.Slots) {
                Replace(Guard.In(Pending,"new-"+e.Path),Game(e.Path));written++;
#if FIXTURE
                if(FixtureFailAfter==written)throw new InstallError("simulated patch failure");
#endif
            }
            foreach(var e in p.Slots)EnsureMpq(Game(e.Path),e,CancellationToken.None);
            // Save last good exact patch receipt before making the commit visible to the launcher.
            string tmp=Guard.In(Pending,"receipt.tmp");
            WriteSync(tmp,System.Text.Encoding.UTF8.GetBytes(p.Version+" "+p.Sha));
            Replace(tmp,marker);
            ArchivePending();
        }catch{
            Recover();
            throw;
        }
        progress("Проверенные патчи установлены",100);
    }
    void ArchivePending(){
        var archive=Guard.In(client,".harbor-patch-backup-"+Guid.NewGuid().ToString("N"));
        Guard.Inspect(Pending);Guard.Inspect(archive);
        Directory.Move(Pending,archive);
    }
    public void Recover(){
        if(!Directory.Exists(Pending))return;
        Guard.Inspect(Pending);NeedStopped(Guard.In(client,"Wow.exe"));
        var p=Patch.Parse(ReadSmall(Guard.In(Pending,"patches.xml"),32768),
                          ReadSmall(Guard.In(Pending,"patches.sig"),512),key,clean);
        var mark=Guard.In(client,".harbor-patch-version");Guard.Inspect(mark);
        bool committed=File.Exists(mark)&&System.Text.Encoding.UTF8.GetString(ReadSmall(mark,256)).Trim()==p.Version+" "+p.Sha;
        if(committed){
            foreach(var e in p.Slots)EnsureMpq(Game(e.Path),e,CancellationToken.None);
            ArchivePending();return;
        }
        XElement log;
        var set=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16384};
        using(var r=XmlReader.Create(new MemoryStream(ReadSmall(Guard.In(Pending,"journal.xml"),16384),false),set))
            log=XDocument.Load(r).Root;
        Guard.Is(log!=null&&log.Name=="patch-journal"&&(string)log.Attribute("manifest")==p.Sha&&
                 log.Elements().Count()==p.Slots.Count,"Журнал восстановления недействителен.");
        foreach(var e in p.Slots){
            var entry=log.Elements("old").Single(n=>(string)n.Attribute("name")==e.Path);
            string original=(string)entry.Attribute("sha");if(original!="-")Guard.KnownHash(original);
            string target=Game(e.Path),actual=Existing(target,CancellationToken.None);
            if(actual==original)continue;
            Guard.Is(actual==e.Hash,"Один из MPQ изменён вне лаунчера. Откат остановлен без записи.");
            if(original=="-"){File.Delete(target);continue;}
            string backup=Guard.In(Pending,"old-"+e.Path);Guard.Inspect(backup);
            Guard.Is(Existing(backup,CancellationToken.None)==original,"Резервная копия не прошла проверку.");
            string retry=Guard.In(Pending,"recovery-"+Guid.NewGuid().ToString("N")+".mpq");
            File.Copy(backup,retry,false);Replace(retry,target);
        }
        ArchivePending();
    }
}
}

