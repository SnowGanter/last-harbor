using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace LastHarbor {
sealed class InstallError : Exception { public InstallError(string m) : base(m) {} }
static class Guard {
    public static void Is(bool ok,string info) {if(!ok) throw new InstallError(info);}
    public static string Hash(byte[] data) {using(var s=SHA256.Create()) return Hex(s.ComputeHash(data));}
    public static string Hex(byte[] data) {return BitConverter.ToString(data).Replace("-","").ToLowerInvariant();}
    public static string HexFile(string p,CancellationToken ct) {
        using(var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan))
        using(var sha=SHA256.Create()) {
            byte[] b=new byte[262144];int n;
            while((n=f.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(b,0,n,b,0);}
            sha.TransformFinalBlock(new byte[0],0,0);
            return Hex(sha.Hash);
        }
    }
    public static readonly Regex VersionForm=new Regex(@"\A[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\z",RegexOptions.CultureInvariant);
    static readonly Regex Part=new Regex(@"\A[A-Za-z0-9_. -]{1,88}\z",RegexOptions.CultureInvariant);
    static readonly Regex Denied=new Regex(@"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static string Relative(string value) {
        Is(value!=null && value.Length>0 && value.Length<=160 && !value.Contains("\\"),"В пакете недопустимый путь.");
        var parts=value.Split('/');
        Is(parts.Length<=12 && parts.All(p=>Part.IsMatch(p) && !p.StartsWith(" ") && !p.EndsWith(".") && !p.EndsWith(" ") && !Denied.IsMatch(p)),
           "В пакете небезопасное имя файла.");
        Is(!parts[0].StartsWith(".harbor-",StringComparison.OrdinalIgnoreCase),"Служебное имя пакета занято.");
        return String.Join("/",parts);
    }
    public static string In(string root,string leaf) {
        string head=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        string dst=Path.GetFullPath(Path.Combine(head,leaf.Replace('/',Path.DirectorySeparatorChar)));
        Is(dst.StartsWith(head,StringComparison.OrdinalIgnoreCase),"Путь выходит за границу установки.");
        return dst;
    }
    public static void Inspect(string path) {
        string at=Path.GetFullPath(path);
        Is(!at.StartsWith(@"\\") && !at.StartsWith(@"\\?"),"Для установки нужен локальный диск Windows.");
        while(!String.IsNullOrWhiteSpace(at)) {
            try{Is((File.GetAttributes(at)&FileAttributes.ReparsePoint)==0,"Ссылка или точка подключения в папке игры не разрешена.");}
            catch(FileNotFoundException){} catch(DirectoryNotFoundException){}
            at=Path.GetDirectoryName(at);
        }
    }
    public static void Create(string path) {Inspect(path); Directory.CreateDirectory(path); Inspect(path);}
    public static long Num(string s,long min,long max) {
        long value;
        Is(long.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value)&&value>=min&&value<=max,"Неверный размер пакета.");
        return value;
    }
    public static void KnownHash(string s) {
        Is(s!=null && Regex.IsMatch(s,@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant),"В подписанном пакете неверный SHA-256.");
    }
    public static byte[] Bounded(Stream s,int max,CancellationToken ct) {
        using(var m=new MemoryStream()) {
            byte[] buffer=new byte[8192];int n;
            while((n=s.Read(buffer,0,Math.Min(buffer.Length,max+1-(int)m.Length)))>0) {
                ct.ThrowIfCancellationRequested();
                Is(m.Length+n<=max,"Манифест слишком большой."); m.Write(buffer,0,n);
            }
            return m.ToArray();
        }
    }
}

sealed class Entry {
    public string Path, Hash;
    public long Size;
}
sealed class Release {
    public string Version, Hash, Role;
    public long ArchiveSize, Expanded;
    public byte[] Raw, Signature;
    public readonly Dictionary<string,Entry> Files = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    public static Release Parse(byte[] bytes,byte[] sig, RSAParameters publicKey,string role="guest") {
        int limit=role=="host"?8388608:1048576;
        Guard.Is(bytes.Length<=limit && bytes.Length>0 && publicKey.Modulus!=null &&
                 publicKey.Modulus.Length>=256 && publicKey.Modulus.Length<=512 &&
                 sig.Length==publicKey.Modulus.Length,"Не настроен или повреждён ключ выпуска.");
        using(var rsa=new RSACryptoServiceProvider()) {
            rsa.PersistKeyInCsp=false; rsa.ImportParameters(publicKey);
            Guard.Is(rsa.VerifyData(bytes,CryptoConfig.MapNameToOID("SHA256"),sig),"Подпись пакета не совпала. Скачивание остановлено.");
        }
        var set=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=limit};
        XElement p;
        using(var r=XmlReader.Create(new MemoryStream(bytes,false),set)) p=XDocument.Load(r).Root;
        Guard.Is(p!=null && p.Name=="release" && Fields(p,"version","length","sha256","role","protocol") &&
                 (role=="guest"||role=="host") && (string)p.Attribute("role")==role && (string)p.Attribute("protocol")=="1","Неподдерживаемый формат выпуска.");
        var v=(string)p.Attribute("version");
        Guard.Is(v!=null&&Guard.VersionForm.IsMatch(v)&&new Version(v).ToString()==v,"У выпуска неверный номер.");
        var outp=new Release{Version=v,Role=role,ArchiveSize=Guard.Num((string)p.Attribute("length"),1,64L<<30),
                    Hash=(string)p.Attribute("sha256"),Raw=bytes,Signature=sig};
        Guard.KnownHash(outp.Hash);
        foreach(var f in p.Elements()){
            Guard.Is(f.Name=="file" && !f.HasElements && Fields(f,"path","length","sha256") &&
                     !f.Nodes().Any() && outp.Files.Count<(role=="host"?40000:3000),"Список файлов повреждён.");
            var i=new Entry{Path=Guard.Relative((string)f.Attribute("path")),Size=Guard.Num((string)f.Attribute("length"),0,64L<<30),
                            Hash=(string)f.Attribute("sha256")};
            Guard.KnownHash(i.Hash);
            Guard.Is(!outp.Files.ContainsKey(i.Path),"В пакете повторяются имена файлов.");
            outp.Files.Add(i.Path,i); outp.Expanded=checked(outp.Expanded+i.Size);
            Guard.Is(outp.Expanded<=100L<<30,"Распакованный клиент слишком большой.");
        }
        foreach(var name in outp.Files.Keys) {
            for(int sep=name.IndexOf('/');sep>=0;sep=name.IndexOf('/',sep+1))
                Guard.Is(!outp.Files.ContainsKey(name.Substring(0,sep)),"Файл конфликтует с папкой.");
        }
        if(role=="host")HostInstallPlan.Create(outp.Files.Keys,false);
        else Guard.Is(outp.Files.ContainsKey("Wow.exe") && outp.Files.Keys.Any(k=>k.StartsWith("Data/",StringComparison.Ordinal)),
                 "В пакете нет требуемого клиента WoW.");
        return outp;
    }
    static bool Fields(XElement e,params string[] names) {
        return e.Attributes().Count()==names.Length && names.All(n=>e.Attribute(n)!=null);
    }
}

interface IReleaseSource {
    byte[] Manifest(CancellationToken ct);
    byte[] Signature(CancellationToken ct);
    Response Archive(string version,long start,CancellationToken ct);
}
sealed class Response : IDisposable {
    public Stream Body;
    public long Offset;
    public long Length;
    public long Total;
    public IDisposable Owner;
    public void Dispose(){if(Body!=null)Body.Dispose();if(Owner!=null)Owner.Dispose();}
}
sealed class HttpsSource:IReleaseSource,IDisposable {
    readonly Uri origin;
    readonly HttpClient http;
    public HttpsSource(string pinned) {
        origin=new Uri(pinned,UriKind.Absolute);
        Guard.Is(origin.Scheme=="https"&&origin.HostNameType==UriHostNameType.Dns&&!origin.IsLoopback&&
            origin.Port==443&&origin.UserInfo==""&&origin.Fragment==""&&origin.Query==""&&origin.AbsolutePath.EndsWith("/"),
            "Неверный доверенный HTTPS-адрес.");
        // Use Windows TLS certificate validation. Never install a certificate bypass.
        ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
        var h=new HttpClientHandler{AllowAutoRedirect=false,UseDefaultCredentials=false,
                                    UseCookies=false,AutomaticDecompression=DecompressionMethods.None};
        http=new HttpClient(h);http.Timeout=TimeSpan.FromSeconds(24);
    }
    HttpResponseMessage Get(string path,long n,CancellationToken ct) {
        var u=new Uri(origin,path);
        Guard.Is(u.Scheme=="https" && u.Host==origin.Host && u.Port==origin.Port &&
                   u.AbsolutePath.StartsWith(origin.AbsolutePath,StringComparison.Ordinal),"Адрес не входит в источник выпуска.");
        using(var q=new HttpRequestMessage(HttpMethod.Get,u)) {
            if(n>0)q.Headers.Range=new RangeHeaderValue(n,null);
            return http.SendAsync(q,HttpCompletionOption.ResponseHeadersRead,ct).GetAwaiter().GetResult();
        }
    }
    byte[] Small(string path,int limit,CancellationToken ct) {
        using(var r=Get(path,0,ct)) {
            Guard.Is(r.StatusCode==HttpStatusCode.OK && !r.Content.Headers.ContentEncoding.Any(),"Ссылка на манифест недоступна.");
            using(var s=r.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
            using(var cancel=ct.Register(()=>s.Dispose())) return Guard.Bounded(s,limit,ct);
        }
    }
    public byte[] Manifest(CancellationToken ct){return Small("release.xml",1048576,ct);}
    public byte[] Signature(CancellationToken ct){return Small("release.sig",512,ct);}
    public Response Archive(string version,long offset,CancellationToken ct){
        Guard.Is(Guard.VersionForm.IsMatch(version),"Версия пакета недействительна.");
        var r=Get("versions/"+version+"/client.zip",offset,ct);
        try{
            var len=r.Content.Headers.ContentLength;
            var cr=r.Content.Headers.ContentRange;
            Guard.Is(len.HasValue && !r.Content.Headers.ContentEncoding.Any(),"Сервер не подтвердил размер файла.");
            long from=0, total=len.Value;
            if(r.StatusCode==HttpStatusCode.PartialContent){
                Guard.Is(offset>0&&cr!=null&&cr.Unit=="bytes"&&cr.From==offset&&cr.To.HasValue&&cr.Length.HasValue&&
                    cr.To.Value==cr.Length.Value-1&&len.Value==cr.Length.Value-offset,"Сервер вернул неподходящую часть архива.");
                from=offset;total=cr.Length.Value;
            } else Guard.Is(r.StatusCode==HttpStatusCode.OK&&cr==null,"Архив недоступен; перенаправление не разрешено.");
            return new Response{Body=r.Content.ReadAsStreamAsync().GetAwaiter().GetResult(),Length=len.Value,Offset=from,Total=total,Owner=r};
        }catch{r.Dispose();throw;}
    }
    public void Dispose(){http.Dispose();}
}

sealed class Install {
    public static readonly string DefaultHome=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LastHarbor");
    public readonly string Home;
    readonly RSAParameters key;
    readonly string role;
    string Versions{get{return Guard.In(Home,"versions");}}
    public Install(string home,RSAParameters verifiedKey,string expectedRole="guest"){Home=Path.GetFullPath(home);key=verifiedKey;role=expectedRole;}
    string Part(Release r){return Guard.In(Home,"download-"+r.Hash+".part");}
    string Final(Release r){return Guard.In(Versions,r.Version);}
    Release InspectRelease(string p) {
        Guard.Inspect(p);
        var m=Guard.In(p,".harbor-release.xml");var s=Guard.In(p,".harbor-release.sig");
        Guard.Inspect(m);Guard.Inspect(s);
        using(var raw=File.OpenRead(m)) using(var sig=File.OpenRead(s))
            return Release.Parse(Guard.Bounded(raw,role=="host"?8388608:1048576,CancellationToken.None),
                                 Guard.Bounded(sig,512,CancellationToken.None),key,role);
    }
    public string Installed() {
        Guard.Inspect(Versions);
        if(!Directory.Exists(Versions))return null;
        foreach(var d in Directory.GetDirectories(Versions).Where(d=>Guard.VersionForm.IsMatch(Path.GetFileName(d)))
            .OrderByDescending(d=>new Version(Path.GetFileName(d)))) {
            try{var r=InspectRelease(d);
                if(Final(r)==d)return d;
            }catch(InstallError){}catch(IOException){}catch(XmlException){}
        }
        return null;
    }
    public string VerifiedExecutable(string p,CancellationToken ct) {
        var r=InspectRelease(p);
        Guard.Is(Final(r)==p,"Игровой пакет в неожиданной папке.");
        // Revalidate executable and executables' local DLL dependencies before launch.
        foreach(var e in r.Files.Values.Where(e=>!e.Path.Contains("/")&&
                 (e.Path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||e.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)))){
            string to=Guard.In(p,e.Path); Guard.Inspect(to);
            Guard.Is(File.Exists(to)&&new FileInfo(to).Length==e.Size&&Guard.HexFile(to,ct)==e.Hash,
                     "Проверка клиента не прошла. Файлы были изменены.");
        }
        var allowed=new HashSet<string>(r.Files.Keys,StringComparer.OrdinalIgnoreCase);
        foreach(var path in Directory.GetFiles(p,"*.dll",SearchOption.TopDirectoryOnly))
            Guard.Is(allowed.Contains(Path.GetFileName(path)),"В папке игры обнаружена неподписанная DLL.");
        return Guard.In(p,"Wow.exe");
    }
    public string Run(IReleaseSource provider,Action<string,int> progress,CancellationToken ct) {
        progress("Проверяю выпуск",0);
        Release r=Release.Parse(provider.Manifest(ct),provider.Signature(ct),key,role);
        Guard.Create(Home);Guard.Create(Versions);
        string final=Final(r), part=Part(r);Guard.Inspect(part);
        var current=Installed();
        if(current!=null)Guard.Is(new Version(r.Version)>=new Version(Path.GetFileName(current)),
                                  "Сервер выпуска предлагает более старую сборку.");
        if(Directory.Exists(final)) {
            var ex=InspectRelease(final);
            Guard.Is(Guard.Hash(r.Raw)==Guard.Hash(ex.Raw),"Та же версия опубликована с другим содержимым.");
            if(role=="guest")VerifiedExecutable(final,ct);
            else foreach(var e in r.Files.Values){ string file=Guard.In(final,e.Path);Guard.Inspect(file);Guard.Is(File.Exists(file)&&Guard.HexFile(file,ct)==e.Hash,"Файл серверного выпуска изменён."); } progress("Готово к игре",100);return final;
        }
        long offset=File.Exists(part)?new FileInfo(part).Length:0;
        var disk=new DriveInfo(Path.GetPathRoot(Home));
        Guard.Is(disk.AvailableFreeSpace>=Math.Max(0,r.ArchiveSize-offset)+r.Expanded,
                 "На диске не хватает места для архива и распакованной игры.");
        Guard.Is(offset<=r.ArchiveSize,"Остаток прежней загрузки повреждён.");
        if(offset<r.ArchiveSize) {
            progress(offset==0?"Скачиваю клиент":"Продолжаю скачивание",(int)(offset*75/r.ArchiveSize));
            using(var response=provider.Archive(r.Version,offset,ct))
            using(var cancel=ct.Register(()=>response.Body.Dispose())) {
                Guard.Is((response.Offset>=0&&response.Offset<=offset) && response.Total==r.ArchiveSize &&
                         response.Length==r.ArchiveSize-response.Offset,"Источник вернул архив другого размера.");
                using(var dest=new FileStream(part,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,262144)) {
                    dest.SetLength(response.Offset);dest.Position=response.Offset;
                    Copy(response.Body,dest,response.Length,ct,x=>progress("Скачиваю клиент",(int)((x+response.Offset)*75/r.ArchiveSize)));
                    dest.Flush(true);
                }
            }
        }
        progress("Проверяю архив",76);
        if(Guard.HexFile(part,ct)!=r.Hash) {
            Guard.Inspect(part);File.Delete(part);
            throw new InstallError("Загрузился повреждённый архив. Нажми «Скачать» для новой попытки.");
        }
        var pending=Guard.In(Versions,".harbor-work-"+Guid.NewGuid().ToString("N"));
        Guard.Create(pending);
        using(var zip=new ZipArchive(File.OpenRead(part),ZipArchiveMode.Read)) {
            Guard.Is(zip.Entries.Count==r.Files.Count,"Архив не совпал с перечнем файлов.");
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int completed=0;
            foreach(var z in zip.Entries) {
                ct.ThrowIfCancellationRequested();
                string leaf=Guard.Relative(z.FullName);
                Entry f;
                Guard.Is(r.Files.TryGetValue(leaf,out f)&&leaf==f.Path&&seen.Add(leaf)&&z.Length==f.Size,
                         "В архиве неизвестный или повреждённый файл.");
                // Do not use archive file attributes or restore links/permissions; create regular files only.
                var output=Guard.In(pending,leaf);
                Guard.Create(Path.GetDirectoryName(output));Guard.Inspect(output);
                using(var src=z.Open())using(var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    Copy(src,dest,f.Size,ct,x=>{});
                Guard.Is(Guard.HexFile(output,ct)==f.Hash,"Один из файлов не прошёл проверку.");
                progress("Устанавливаю клиент",77+(++completed*22/r.Files.Count));
            }
        }
        File.WriteAllBytes(Guard.In(pending,".harbor-release.xml"),r.Raw);
        File.WriteAllBytes(Guard.In(pending,".harbor-release.sig"),r.Signature);
        ct.ThrowIfCancellationRequested();
        Guard.Inspect(pending);Guard.Inspect(final);
        Directory.Move(pending,final); // same volume; only complete verified trees acquire a visible version name
        try{Guard.Inspect(part);File.Delete(part);}catch(IOException){}catch(UnauthorizedAccessException){}
        progress("Готово к игре",100);return final;
    }
    static void Copy(Stream from,Stream to,long length,CancellationToken ct,Action<long> onProgress) {
        byte[] buf=new byte[262144];long seen=0;
        while(seen<length){
            ct.ThrowIfCancellationRequested();
            int n=from.Read(buf,0,(int)Math.Min(buf.Length,length-seen));
            Guard.Is(n>0,"Передача оборвалась. Нажми «Скачать», чтобы продолжить.");
            to.Write(buf,0,n);seen+=n;onProgress(seen);
        }
        ct.ThrowIfCancellationRequested();
        Guard.Is(from.ReadByte()==-1,"Источник прислал лишние данные.");
    }
}

static class TrustedDistribution {
    // Filled only when there is a rights-cleared, owner-approved source and signing public key.
    public const string Origin="";
    public const string ModulusBase64="";
    public static bool Ready { get { return Origin.Length>0 && ModulusBase64.Length>0; } }
    public static RSAParameters Key() {
        Guard.Is(Ready,"Не настроен разрешённый источник скачивания.");
        return new RSAParameters{Modulus=Convert.FromBase64String(ModulusBase64),Exponent=new byte[]{1,0,1}};
    }
}
}

