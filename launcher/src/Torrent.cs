using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace LastHarbor {
sealed class TorrentInfo {
    public long Size;
    public int Files;
    public bool HasWow;
    public string DirectoryName,WowDirectory;
    public long PieceLength; public byte[] Pieces;
    public readonly Dictionary<string,long> Members=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    public readonly List<KeyValuePair<string,long>> Ordered=new List<KeyValuePair<string,long>>();
    public byte[] Raw;
}
sealed class TorrentReader {
    readonly byte[] b;
    int at,nodes;
    static readonly UTF8Encoding Strict=new UTF8Encoding(false,true);
    TorrentReader(byte[] a){b=a;}
    void Expect(byte c){Guard.Is(at<b.Length&&b[at++]==c,"Некорректный .torrent.");}
    long Integer(byte end, int maxDigits=19){
        int start=at;
        while(at<b.Length&&b[at]>='0'&&b[at]<='9'&&at-start<maxDigits)at++;
        Guard.Is(at>start&&at<b.Length&&b[at]==end&&(at-start==1||b[start]!='0'),"Неверное число в .torrent.");
        string s=Encoding.ASCII.GetString(b,start,at-start);at++;
        return Guard.Num(s,0,long.MaxValue);
    }
    object Item(int depth){
        Guard.Is(at<b.Length&&depth<=12&&++nodes<=48000,"Метаданные торрента слишком сложны.");
        byte ch=b[at];
        if(ch=='i'){at++;return Integer((byte)'e');}
        if(ch=='l'){
            at++;var parts=new List<object>();
            while(at<b.Length&&b[at]!='e')parts.Add(Item(depth+1)); Expect((byte)'e');return parts;
        }
        if(ch=='d'){
            at++;var map=new Dictionary<string,object>(StringComparer.Ordinal);
            while(at<b.Length&&b[at]!='e'){
                var k=Item(depth+1) as byte[];
                Guard.Is(k!=null&&k.Length>0&&k.Length<=160,"Неверный ключ .torrent.");
                string name=Strict.GetString(k);Guard.Is(!map.ContainsKey(name),"Повтор ключа .torrent.");
                map.Add(name,Item(depth+1));
            }
            Expect((byte)'e');return map;
        }
        Guard.Is(ch>='0'&&ch<='9',"Неверное поле .torrent.");
        long len=Integer((byte)':',7);
        Guard.Is(len<=b.Length-at,"Торрент повреждён или неполный.");
        byte[] x=new byte[(int)len];Buffer.BlockCopy(b,at,x,0,x.Length);at+=x.Length;return x;
    }
    static object Get(Dictionary<string,object> d,string k){object x;return d.TryGetValue(k,out x)?x:null;}
    static string S(object x){var b=x as byte[];Guard.Is(b!=null,"Нет имени в .torrent.");return Strict.GetString(b);}
    static long N(object x){Guard.Is(x is long,"Нет размера в .torrent.");return (long)x;}
    static string Seg(object x){
        string q=S(x);
        Guard.Is(!q.Contains("/")&&!q.Contains("\\")&&q!="."&&q!="..","Небезопасный путь в торренте.");
        return Guard.Relative(q);
    }
    public static TorrentInfo Read(byte[] bytes) {
        Guard.Is(bytes!=null&&bytes.Length>20&&bytes.Length<=2*1024*1024,"Повреждённый или слишком большой .torrent.");
        var parser=new TorrentReader(bytes);
        try{
            var root=parser.Item(0) as Dictionary<string,object>;
            Guard.Is(root!=null&&parser.at==bytes.Length,"Неполный .torrent.");
            var info=Get(root,"info") as Dictionary<string,object>;
            Guard.Is(info!=null,"Нет секции info в торренте.");
            string n=Seg(Get(info,"name.utf-8")??Get(info,"name"));
            var pl=N(Get(info,"piece length"));
            var pieces=Get(info,"pieces") as byte[];
            Guard.Is(pl>=8192&&pl<=32L*1024*1024&&(pl&(pl-1))==0&&pieces!=null&&pieces.Length%20==0,
                "Поддерживается обычный .torrent с проверяемыми частями.");
            var r=new TorrentInfo{Raw=bytes,DirectoryName=n,PieceLength=pl,Pieces=pieces};
            var files=Get(info,"files") as List<object>;
            if(files==null){r.Size=N(Get(info,"length"));r.Files=1;r.HasWow=n.Equals("Wow.exe",StringComparison.OrdinalIgnoreCase);}
            else{
                Guard.Is(files.Count>0&&files.Count<=10000,"Слишком много файлов в .torrent.");
                var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var f in files){
                    var map=f as Dictionary<string,object>;Guard.Is(map!=null,"Неверная запись файла.");
                    var attr=Get(map,"attr") as byte[];
                    Guard.Is(attr==null||!S(attr).Contains("l"),"Торрент с символьными ссылками не поддерживается.");
                    var parts=(Get(map,"path.utf-8")??Get(map,"path")) as List<object>;
                    Guard.Is(parts!=null&&parts.Count>0&&parts.Count<=12,"Некорректный путь в .torrent.");
                    var path=String.Join("/",parts.Select(Seg));
                    Guard.Is(paths.Add(path),"Файл повторяется в .torrent.");
                    long size=N(Get(map,"length"));
                    r.Members.Add(path,size);r.Ordered.Add(new KeyValuePair<string,long>(path,size));
                    r.Size=checked(r.Size+size);r.Files++;
                    if(path.Split('/').Last().Equals("Wow.exe",StringComparison.OrdinalIgnoreCase)){
                        Guard.Is(!r.HasWow,"В торренте больше одного клиента WoW.");
                        r.HasWow=true;r.WowDirectory=path.Contains("/")?path.Substring(0,path.LastIndexOf('/')):".";
                    }
                }
            }
            Guard.Is(r.Size>0&&r.Size<=100L<<30 && (r.Size+pl-1)/pl==pieces.Length/20,"Размер и таблица частей в .torrent не совпали.");
            return r;
        }catch(DecoderFallbackException){throw new InstallError("Строки .torrent не читаются как UTF-8.");}
    }
    public static TorrentInfo ReadFile(string path){
        Guard.Is(Path.GetExtension(path).Equals(".torrent",StringComparison.OrdinalIgnoreCase),"Выбери файл .torrent.");
        Guard.Inspect(path);
        using(var f=File.OpenRead(path))return Read(Guard.Bounded(f,2*1024*1024,CancellationToken.None));
    }
    public static void DispatchApproved(TorrentInfo picked,string home){
        Guard.Is(picked!=null,"Сначала выбери .torrent.");
        Guard.Create(home);
        string p=Guard.In(home,"selected-"+Guard.Hash(picked.Raw)+".torrent");Guard.Inspect(p);
        if(!File.Exists(p))using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write))f.Write(picked.Raw,0,picked.Raw.Length);
        Guard.Is(Guard.HexFile(p,CancellationToken.None)==Guard.Hash(picked.Raw),"Скопированный .torrent изменился.");
        try{
            using(var launched=Process.Start(new ProcessStartInfo(p){UseShellExecute=true,Verb="open"})){}
        }catch(Win32Exception){throw new InstallError("Windows не нашла программу для .torrent. Открой его в своём торрент-клиенте.");}
    }
}
static class CleanPin {
    public const string PublicModulus=PublicReleaseConfig.CleanClientPublicRsaModulusBase64,TorrentSha=PublicReleaseConfig.ExpectedTorrentSha256;
    public static bool Ready{get{return PublicModulus.Length>0&&TorrentSha.Length==64;}}
    public static RSAParameters Key(){
        Guard.Is(Ready,"Нет доверенного списка файлов чистого клиента 12340.");
        return new RSAParameters{Modulus=Convert.FromBase64String(PublicModulus),Exponent=new byte[]{1,0,1}};
    }
}
sealed class ImportClean {
    public static readonly string Home=Path.Combine(Install.DefaultHome,"managed-r04");

    readonly string home;
    readonly RSAParameters key;
    readonly Func<string,bool> version;
    public ImportClean(string h,RSAParameters p){home=Path.GetFullPath(h);key=p;version=IsBuild;}
#if FIXTURE
    public ImportClean(string h,RSAParameters p,Func<string,bool> testVersion){home=Path.GetFullPath(h);key=p;version=testVersion;}
#endif
    public static bool IsBuild(string p) {
        var v=FileVersionInfo.GetVersionInfo(p);
        return v.FileMajorPart==3&&v.FileMinorPart==3&&v.FileBuildPart==5&&v.FilePrivatePart==12340;
    }
    public string Versions {get{return Guard.In(home,"versions");}}
    public Release Catalog(string folder){
        string a=Guard.In(folder,"release.xml"),b=Guard.In(folder,"release.sig");
        Guard.Inspect(a);Guard.Inspect(b);
        using(var f=File.OpenRead(a))using(var s=File.OpenRead(b))
            return Release.Parse(Guard.Bounded(f,1048576,CancellationToken.None),Guard.Bounded(s,512,CancellationToken.None),key);
    }
    static bool GameFile(Entry e) {
        string first=e.Path.Split('/')[0];
        // Never copy saved account/WTF, sessions, Cache, old addons, keys, scripts, or configs with this import.
        if(first.Equals("Data",StringComparison.OrdinalIgnoreCase))
            return e.Path.EndsWith(".mpq",StringComparison.OrdinalIgnoreCase)||e.Path.EndsWith("/realmlist.wtf",StringComparison.OrdinalIgnoreCase);
        return !e.Path.Contains("/")&&(e.Path.Equals("Wow.exe",StringComparison.OrdinalIgnoreCase)||
               e.Path.Equals("WowError.exe",StringComparison.OrdinalIgnoreCase)||e.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
    }
    public string Import(string from,Release r,Action<string,int> progress,CancellationToken ct){
        from=Path.GetFullPath(from);Guard.Inspect(from);
        Guard.Is(!LocalProject.Overlaps(from)&&
           !from.StartsWith(home+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&from!=home,
                 "Не выбирай рабочий WoW или внутреннюю папку лаунчера.");
        var original=Guard.In(from,"Wow.exe");Guard.Inspect(original);
        Guard.Is(File.Exists(original)&&version(original),"Нужен именно клиент 3.3.5a, сборка 12340.");
        Guard.Is(r.Files.Values.All(GameFile),"Эталон включает данные аккаунта, скрипты или лишние файлы.");
        Guard.Create(Versions);
        string dest=Guard.In(Versions,r.Version),pending=Guard.In(Versions,".harbor-clean-"+Guid.NewGuid().ToString("N"));
        Guard.Is(!Directory.Exists(dest),"Чистый клиент этой версии уже установлен. Ничего не перезаписано.");
        Guard.Is(new DriveInfo(Path.GetPathRoot(home)).AvailableFreeSpace>=r.Expanded,"Не хватает места для отдельной проверенной копии.");
        Guard.Create(pending);
        long copied=0;
        foreach(var e in r.Files.Values){
            ct.ThrowIfCancellationRequested();
            string source=Guard.In(from,e.Path),target=Guard.In(pending,e.Path);
            Guard.Inspect(source);Guard.Create(Path.GetDirectoryName(target));
            Guard.Is(File.Exists(source)&&new FileInfo(source).Length==e.Size,"Не хватает проверенного файла: "+e.Path);
            using(var src=File.OpenRead(source))using(var dst=new FileStream(target,FileMode.CreateNew,FileAccess.Write))
            using(var sha=SHA256.Create()){
                long total=0;byte[] buffer=new byte[262144];int n;
                while((n=src.Read(buffer,0,buffer.Length))>0){
                    ct.ThrowIfCancellationRequested();total+=n;
                    Guard.Is(total<=e.Size,"Размер клиента изменился при импорте.");
                    sha.TransformBlock(buffer,0,n,buffer,0);dst.Write(buffer,0,n);
                    progress("Проверяю и копирую "+Path.GetFileName(e.Path),(int)((copied+total)*98/Math.Max(1,r.Expanded)));
                }
                sha.TransformFinalBlock(new byte[0],0,0);
                Guard.Is(total==e.Size&&Guard.Hex(sha.Hash)==e.Hash,"Не совпал SHA-256: "+e.Path);
            }
            copied+=e.Size;
        }
        File.WriteAllBytes(Guard.In(pending,".harbor-release.xml"),r.Raw);
        File.WriteAllBytes(Guard.In(pending,".harbor-release.sig"),r.Signature);
        ct.ThrowIfCancellationRequested();Guard.Inspect(pending);Guard.Inspect(dest);Directory.Move(pending,dest);
        progress("Чистый клиент 12340 готов",100);return dest;
    }
}
}

