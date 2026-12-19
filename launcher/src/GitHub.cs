using System;
using System.Collections.Generic;
using System.IO;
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
sealed class Part {
    public string Name, Hash;
    public long Length;
}
sealed class PartPlan {
    public long Size;
    public readonly List<Part> Parts=new List<Part>();
    public static PartPlan Open(byte[] raw,byte[] sig,RSAParameters key,Release release){
        Guard.Is(raw.Length>0&&raw.Length<=1048576&&key.Modulus!=null&&key.Modulus.Length>=256&&
                 key.Modulus.Length<=512&&sig.Length==key.Modulus.Length,"Некорректная подпись списка частей.");
        using(var rsa=new RSACryptoServiceProvider(new CspParameters(24))){
            rsa.PersistKeyInCsp=false;rsa.ImportParameters(key);
            Guard.Is(rsa.VerifyData(raw,CryptoConfig.MapNameToOID("SHA256"),sig),"Подпись списка частей не подтверждена.");
        }
        var set=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576};
        XElement root;
        using(var r=XmlReader.Create(new MemoryStream(raw,false),set))root=XDocument.Load(r).Root;
        Guard.Is(root!=null&&root.Name=="parts"&&root.Attributes().Count()==3&&
            (string)root.Attribute("version")==release.Version&&(string)root.Attribute("releaseSha")==Guard.Hash(release.Raw)&&
            (string)root.Attribute("protocol")=="1","Части не принадлежат проверенному выпуску.");
        var plan=new PartPlan();
        foreach(var p in root.Elements()){
            int i=plan.Parts.Count+1;
            string n=(string)p.Attribute("name"),h=(string)p.Attribute("sha256");
            Guard.Is(i<=996&&p.Name=="part"&&p.Attributes().Count()==3&&!p.Nodes().Any()&&n==String.Format((release.Role=="host"?"server":"client")+"-{0:0000}.part",i),
                "Неверный порядок или имя части.");
            Guard.KnownHash(h);
            long size=Guard.Num((string)p.Attribute("length"),1,(2L<<30)-1);
            plan.Parts.Add(new Part{Name=n,Hash=h,Length=size});
            plan.Size=checked(plan.Size+size);
            Guard.Is(plan.Size<=release.ArchiveSize,"Список частей слишком большой.");
        }
        Guard.Is(plan.Parts.Count>0&&plan.Size==release.ArchiveSize,"Неполный список частей клиента.");
        return plan;
    }
}
interface IPartFetch { Response Read(Part part,long offset,CancellationToken ct); }
sealed class Multipart : Stream {
    readonly PartPlan plan;
    readonly IPartFetch fetcher;
    readonly CancellationToken ct;
    readonly byte[] scratch=new byte[262144];
    int index;
    long used, total;
    SHA256 partHasher;
    Response response;
    public Multipart(PartPlan p,IPartFetch f,string prefix,long requested,CancellationToken token){
        plan=p;fetcher=f;ct=token;partHasher=SHA256.Create();
        if(requested==0)return;
        Guard.Inspect(prefix);
        using(var file=new FileStream(prefix,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Guard.Is(file.Length==requested,"Загрузка изменилась во время проверки.");
            foreach(var item in plan.Parts){
                long count=Math.Min(item.Length,requested-total); 
                for(long left=count;left>0;){
                    ct.ThrowIfCancellationRequested();
                    int n=file.Read(scratch,0,(int)Math.Min(scratch.Length,left));
                    Guard.Is(n>0,"Временная загрузка повреждена.");
                    partHasher.TransformBlock(scratch,0,n,scratch,0);left-=n;
                }
                if(count<item.Length){total+=count;used=count;break;}
                partHasher.TransformFinalBlock(new byte[0],0,0);
                bool matches=Guard.Hex(partHasher.Hash)==item.Hash;
                partHasher.Dispose();partHasher=SHA256.Create();
                // Preserve only the preceding fully proven parts on a bad completed piece.
                if(!matches)break;
                total+=count; index++;
                if(total==requested)break;
            }
        }
    }
    public long ResumeOffset {get{return total;}}
    public override long Length {get{return plan.Size;}}
    public override long Position{get{return total;}set{throw new NotSupportedException();}}
    public override bool CanRead{get{return true;}}
    public override bool CanWrite{get{return false;}}
    public override bool CanSeek{get{return false;}}
    public override void Flush(){}
    public override void SetLength(long value){throw new NotSupportedException();}
    public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}
    public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
    public override int Read(byte[] target,int at,int count){
        ct.ThrowIfCancellationRequested();
        if(count==0||index==plan.Parts.Count)return 0;
        Part piece=plan.Parts[index];
        if(response==null){
            response=fetcher.Read(piece,used,ct);
            Guard.Is((response.Offset==used||response.Offset==0)&&response.Total==piece.Length&&
              response.Length==piece.Length-response.Offset,"У части GitHub неправильный размер или диапазон.");
            long skip=used-response.Offset;
            while(skip>0){
                ct.ThrowIfCancellationRequested();
                int n=response.Body.Read(scratch,0,(int)Math.Min(scratch.Length,skip));
                Guard.Is(n>0,"Часть загрузки GitHub оборвалась.");
                skip-=n;
            }
        }
        int got=response.Body.Read(target,at,(int)Math.Min(count,piece.Length-used));
        Guard.Is(got>0,"Часть загрузки GitHub оборвалась. Нажми «Скачать», чтобы продолжить.");
        partHasher.TransformBlock(target,at,got,target,at);used+=got;total+=got;
        if(used==piece.Length){
            partHasher.TransformFinalBlock(new byte[0],0,0);
            Guard.Is(response.Body.ReadByte()==-1&&Guard.Hex(partHasher.Hash)==piece.Hash,
                     "Часть GitHub не прошла проверку SHA-256. Продолжи загрузку с последней проверенной части.");
            response.Dispose();response=null;partHasher.Dispose();partHasher=SHA256.Create();used=0;index++;
        }
        return got;
    }
    protected override void Dispose(bool disposing){
        if(disposing){if(response!=null){response.Dispose();response=null;}if(partHasher!=null){partHasher.Dispose();partHasher=null;}}
        base.Dispose(disposing);
    }
}
sealed class GitHubRelease:IReleaseSource, IPartFetch, IDisposable {
    static readonly Regex Segment=new Regex(@"\A[A-Za-z0-9_.-]{1,90}\z",RegexOptions.CultureInvariant);
    static readonly HashSet<string> Cdns=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "release-assets.githubusercontent.com","objects.githubusercontent.com"};
    readonly Uri root;
    readonly RSAParameters key;
    readonly HttpClient http;
    readonly string installHome,role;
    byte[] manifest, manifestSig;
    public GitHubRelease(string owner,string repo,string tag,RSAParameters publicKey,string home,string expectedRole="guest"){
        Guard.Is(new[]{owner,repo,tag}.All(s=>!String.IsNullOrWhiteSpace(s)&&s!="."&&s!=".."&&Segment.IsMatch(s)),
                 "GitHub-репозиторий или выпуск не подтверждён.");
        root=new Uri("https://github.com/"+owner+"/"+repo+"/releases/download/"+tag+"/");
        installHome=home;key=publicKey;role=expectedRole;
        ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
        http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseDefaultCredentials=false,
               UseCookies=false,AutomaticDecompression=DecompressionMethods.None});
        http.Timeout=TimeSpan.FromSeconds(25);
    }
    public static bool SafeCdn(Uri u){
        return u!=null&&u.IsAbsoluteUri&&u.Scheme=="https"&&u.Port==443&&u.UserInfo==""&&u.Fragment==""&&Cdns.Contains(u.Host);
    }
    HttpResponseMessage Get(string name,long offset,CancellationToken ct){
        Guard.Is(Segment.IsMatch(name)&&name!="."&&name!="..","Неверный файл GitHub.");
        Uri next=new Uri(root,name);
        Guard.Is(next.Host=="github.com"&&next.AbsolutePath.StartsWith(root.AbsolutePath,StringComparison.Ordinal),"Неверный выпуск GitHub.");
        for(int hop=0;hop<2;hop++){
            using(var q=new HttpRequestMessage(HttpMethod.Get,next)){
                q.Headers.UserAgent.ParseAdd("LastHarbor-Launcher/0.4");
                if(offset>0)q.Headers.Range=new RangeHeaderValue(offset,null);
                var r=http.SendAsync(q,HttpCompletionOption.ResponseHeadersRead,ct).GetAwaiter().GetResult();
                int status=(int)r.StatusCode;
                if(status==301||status==302||status==303||status==307||status==308){
                    next=r.Headers.Location;r.Dispose();
                    Guard.Is(hop==0&&SafeCdn(next),"GitHub перенаправил на неподтверждённый адрес.");
                    continue;
                }
                return r;
            }
        }
        throw new InstallError("Ссылки GitHub Release не отвечают.");
    }
    public byte[] Small(string name,int max,CancellationToken ct){
        using(var r=Get(name,0,ct)){
            Guard.Is(r.StatusCode==HttpStatusCode.OK&&!r.Content.Headers.ContentEncoding.Any(),"Файл манифеста GitHub недоступен.");
            using(var s=r.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
            using(var cancel=ct.Register(()=>s.Dispose()))return Guard.Bounded(s,max,ct);
        }
    }
    public byte[] Manifest(CancellationToken ct){return manifest=Small(role=="host"?"server.xml":"release.xml",role=="host"?8388608:1048576,ct);}
    public byte[] Signature(CancellationToken ct){return manifestSig=Small(role=="host"?"server.sig":"release.sig",512,ct);}
    public Response Archive(string version,long offset,CancellationToken ct){
        Guard.Is(manifest!=null&&manifestSig!=null,"Перед архивом нужен подтверждённый выпуск.");
        var release=Release.Parse(manifest,manifestSig,key,role);
        Guard.Is(release.Version==version,"Версия GitHub Release изменилась.");
        var parts=PartPlan.Open(Small(role=="host"?"server-parts.xml":"parts.xml",1048576,ct),Small(role=="host"?"server-parts.sig":"parts.sig",512,ct),key,release);
        var merged=new Multipart(parts,this,Guard.In(installHome,"download-"+release.Hash+".part"),offset,ct);
        long actual=merged.ResumeOffset;
        return new Response{Body=merged,Offset=actual,Length=parts.Size-actual,Total=parts.Size};
    }
    public Response Read(Part p,long offset,CancellationToken ct) {
        var r=Get(p.Name,offset,ct);
        try{
            long start=0;
            var h=r.Content.Headers;var cr=h.ContentRange;
            if(r.StatusCode==HttpStatusCode.PartialContent)
            {
                Guard.Is(offset>0&&cr!=null&&cr.Unit=="bytes"&&cr.From==offset&&cr.To==p.Length-1&&cr.Length==p.Length,
                    "GitHub вернул другую часть файла.");
                start=offset;
            } else Guard.Is(r.StatusCode==HttpStatusCode.OK&&cr==null,"Часть файла недоступна на GitHub.");
            Guard.Is(h.ContentLength==p.Length-start&&!h.ContentEncoding.Any(),"GitHub не подтвердил размер части.");
            return new Response{Owner=r,Body=r.Content.ReadAsStreamAsync().GetAwaiter().GetResult(),Offset=start,Total=p.Length,Length=p.Length-start};
        }catch{r.Dispose();throw;}
    }
    public Stream PatchAsset(string name,long length,CancellationToken ct){
        Guard.Is(Patch.Slot(name),"Разрешены только согласованные MPQ.");
        var result=Get(name,0,ct);
        try{
            Guard.Is(result.StatusCode==HttpStatusCode.OK&&result.Content.Headers.ContentLength==length&&
                  !result.Content.Headers.ContentEncoding.Any(),"Размер MPQ на GitHub не подтверждён.");
            // Closing the stream releases the underlying HTTP response connection.
            return result.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
        }catch{result.Dispose();throw;}
    }
    public void Dispose(){http.Dispose();}
}
static class GitHubTrust {
    public const string Owner=PublicReleaseConfig.Owner,Repo=PublicReleaseConfig.Repo,Tag=PublicReleaseConfig.Tag,KeyModulus=PublicReleaseConfig.PatchAndServerPublicRsaModulusBase64;
    public static bool Ready {get{return Owner.Length>0&&Repo.Length>0&&Tag.Length>0&&KeyModulus.Length>0;}}
    public static RSAParameters Key() {
        Guard.Is(Ready,"Для скачивания нужен утверждённый GitHub Release с ключом выпуска.");
        return new RSAParameters{Modulus=Convert.FromBase64String(KeyModulus),Exponent=new byte[]{1,0,1}};
    }
}
}

