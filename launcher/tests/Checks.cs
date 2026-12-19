using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace LastHarbor {
#if FIXTURE
sealed class Fake : IReleaseSource {
    public byte[] Bytes, Raw, Sig;
    public long LastOffset = -1;
    public int Requests;
    public bool IgnoreResume, BadRange, Break;
    public byte[] Manifest(CancellationToken ct) {return Raw;}
    public byte[] Signature(CancellationToken ct) {return Sig;}
    public Response Archive(string v,long start,CancellationToken ct) {
        LastOffset=start;Requests++;
        long i=IgnoreResume?0:start;
        return new Response{Offset=i,Total=Bytes.Length+(BadRange?1:0),
            Length=Bytes.Length-i,Body=new MemoryStream(Bytes,(int)i,
                (int)Math.Min(Bytes.Length-i,Break?80000:Bytes.Length),false)};
    }
}
static class Checks {
    static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
    public static void Log(string t){Console.WriteLine(t);File.AppendAllText(Path.Combine(Base,"r04-fixture-proof.txt"),t+Environment.NewLine,new UTF8Encoding(false));}
    static void True(bool x,string why){if(!x)throw new Exception(why);}
    static void Rejected(Action test) {try{test();}catch(InstallError){return;}throw new Exception("Did not reject");}
    static byte[] Make(Dictionary<string,byte[]> c,bool unsafePath){
        using(var m=new MemoryStream()){
            using(var z=new ZipArchive(m,ZipArchiveMode.Create,true))
            foreach(var item in c){
                string name=unsafePath&&item.Key.StartsWith("Data/",StringComparison.Ordinal)?"../outside.bin":item.Key;
                var e=z.CreateEntry(name,CompressionLevel.NoCompression);
                using(var dst=e.Open())dst.Write(item.Value,0,item.Value.Length);
            }
            return m.ToArray();
        }
    }
    static Fake Package(Dictionary<string,byte[]> files,RSACryptoServiceProvider rsa,string v="0.3.0",bool unsafePath=false){
        var z=Make(files,unsafePath);
        var x=new XElement("release",new XAttribute("protocol","1"),new XAttribute("version",v),
              new XAttribute("role","guest"),new XAttribute("length",z.Length),new XAttribute("sha256",Guard.Hash(z)));
        foreach(var f in files)x.Add(new XElement("file",new XAttribute("path",f.Key),new XAttribute("length",f.Value.Length),
                                                  new XAttribute("sha256",Guard.Hash(f.Value))));
        var raw=Encoding.UTF8.GetBytes(x.ToString(SaveOptions.DisableFormatting));
        return new Fake{Bytes=z,Raw=raw,Sig=rsa.SignData(raw,CryptoConfig.MapNameToOID("SHA256"))};
    }
    public static void Run(){
        var root=Guard.In(Base,"fixture-"+Guid.NewGuid().ToString("N"));
        Guard.Create(root);
        File.WriteAllText(Path.Combine(Base,"r04-fixture-proof.txt"),"R04 fixture; no real HTTP, WoW, admin or database."+Environment.NewLine,new UTF8Encoding(false));
        using(var rsa=new RSACryptoServiceProvider(2048,new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
            rsa.PersistKeyInCsp=false;
            RSAParameters key=rsa.ExportParameters(false);
            var testContent=new byte[612000];new Random(5702).NextBytes(testContent);
            var files=new Dictionary<string,byte[]>{
                {"Wow.exe",Encoding.ASCII.GetBytes("INERT FIXTURE. NOT A WINDOWS EXECUTABLE.")},
                {"Data/ruRU/test.MPQ",testContent},
                {"d3d-fixture.dll",Encoding.ASCII.GetBytes("INERT FIXTURE DLL")}
            };
            Action<string,int> silent=(a,b)=>{};
            var source=Package(files,rsa);var home=Guard.In(root,"fresh-windows-user");
            var app=new Install(home,key);True(app.Installed()==null,"Fresh install already exists");
            using(var cancel=new CancellationTokenSource()){
                try {
                    app.Run(source,(phase,n)=>{if(n>10)cancel.Cancel();},cancel.Token);
                    throw new Exception("Installation did not cancel");
                }catch(OperationCanceledException){}
            }
            True(app.Installed()==null,"Cancelled version became active");
            var partial=Directory.GetFiles(home,"download-*.part").Single();
            var offset=new FileInfo(partial).Length;
            True(offset>0&&offset<source.Bytes.Length,"No reusable partial download");
            var ready=app.Run(source,silent,CancellationToken.None);
            True(source.LastOffset==offset&&app.Installed()==ready,"Did not resume and commit");
            foreach(var f in files)True(File.ReadAllBytes(Guard.In(ready,f.Key)).SequenceEqual(f.Value),"Incorrect payload");
            True(app.VerifiedExecutable(ready,CancellationToken.None).EndsWith("Wow.exe"),"Executable cannot verify");
            True(!File.Exists(partial),"Successful ready left partial");
            Log("PASS clean PC → pause → resume from byte "+offset+" → verify hash → atomic commit ("+source.Bytes.Length+" byte ZIP)");
            int old=source.Requests;
            True(app.Run(source,silent,CancellationToken.None)==ready&&source.Requests==old,"Idempotent installation did more archive work");
            Log("PASS existing signed installation reused without downloading");
            var unknown=Guard.In(ready,"foreign-fixture.dll");File.WriteAllText(unknown,"Not in signed manifest");
            Rejected(()=>app.VerifiedExecutable(ready,CancellationToken.None));File.Delete(unknown);
            File.AppendAllText(Guard.In(ready,"Wow.exe"),"tampered");
            Rejected(()=>app.VerifiedExecutable(ready,CancellationToken.None));
            Log("PASS altered Wow.exe and unsigned DLL are rejected");

            var badSource=Package(files,rsa,"0.4.0");badSource.Sig[0]^=1;
            var bad=new Install(Guard.In(root,"bad-signature"),key);
            Rejected(()=>bad.Run(badSource,silent,CancellationToken.None));
            True(!Directory.Exists(bad.Home)&&badSource.Requests==0,"Bad signature reached download");
            Log("PASS bad manifest signature rejected before install or archive request");

            var corrupt=Package(files,rsa,"0.5.0");corrupt.Bytes[146]^=1;
            var checkCorrupt=new Install(Guard.In(root,"bad-digest"),key);
            Rejected(()=>checkCorrupt.Run(corrupt,silent,CancellationToken.None));
            True(checkCorrupt.Installed()==null,"Corrupt version was committed");
            Log("PASS corrupt matching-length ZIP rejected; no active install");

            var zipEscape=Package(files,rsa,"0.6.0",true);
            var escape=new Install(Guard.In(root,"zip-escape"),key);
            Rejected(()=>escape.Run(zipEscape,silent,CancellationToken.None));
            True(escape.Installed()==null&&!File.Exists(Guard.In(escape.Home,"outside.bin")),"ZIP path escaped");
            foreach (var p in new[]{"../foo","/foo","a/../foo","C:/foo","x:plain","Data/CON.txt","foo .","foo\\bar","Data//foo"})
                Rejected(()=>Guard.Relative(p));
            Log("PASS ZIP traversal, path conflicts and Windows reserved paths rejected");

            var never=new Install(Guard.In(root,"bad-range"),key);
            var range=Package(files,rsa);
            range.BadRange=true;
            Rejected(()=>never.Run(range,silent,CancellationToken.None));
            True(never.Installed()==null,"Bad range became installed");
            range.BadRange=false;range.Break=true;
            Rejected(()=>never.Run(range,silent,CancellationToken.None));
            range.Break=false;range.IgnoreResume=true;
            var recovered=never.Run(range,silent,CancellationToken.None);
            True(range.LastOffset==80000&&never.Installed()==recovered,"Ignored Range failed to safely reset download");
            Log("PASS invalid range/short transfer no install; ignored range safely restarts byte zero");
            var older=Package(files,rsa,"0.2.9");
            Rejected(()=>app.Run(older,silent,CancellationToken.None));
            True(older.Requests==0,"Rollback was fetched");
            Rejected(()=>new HttpsSource("http://example.invalid/"));
            Rejected(()=>new HttpsSource("https://127.0.0.1/"));
            True(!GitHubTrust.Ready&&!CleanPin.Ready,"Fixture must not use a remote release");
            Log("PASS downgrade and unsuitable source rejected; no remote release configured");
            R04Tests.Run(rsa,root);
        }
        Log("PASS all scenarios. No real client, listener or database started.");
    }
}
#endif
}

