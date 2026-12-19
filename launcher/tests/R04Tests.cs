#if FIXTURE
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
sealed class OfflineParts:IPartFetch {
    public readonly Dictionary<string,byte[]> Bytes=new Dictionary<string,byte[]>();
    public long LastOffset;
    public bool Ignore;
    public Response Read(Part p,long offset,CancellationToken ct){
        LastOffset=offset;var all=Bytes[p.Name];long from=Ignore?0:offset;
        return new Response{Offset=from,Length=all.Length-from,Total=all.Length,
                            Body=new MemoryStream(all,(int)from,(int)(all.Length-from),false)};
    }
}
static class R04Tests {
    static readonly CancellationToken None=CancellationToken.None;
    static readonly Action<string,int> Quiet=(s,n)=>{};
    static void Check(bool b,string e){if(!b)throw new Exception(e);}
    static void No(Action a){try{a();}catch(InstallError){return;}throw new Exception("Expected rejection");}
    static byte[] B(string s){return Encoding.UTF8.GetBytes(s);}
    static void Add(MemoryStream s,string t){var b=B(t);s.Write(b,0,b.Length);}
    static void Str(MemoryStream s,string t){Add(s,B(t).Length+":"+t);}
    static void Bin(MemoryStream s,byte[] b){Add(s,b.Length+":");s.Write(b,0,b.Length);}
    static byte[] Sign(RSACryptoServiceProvider r,byte[] b){return r.SignData(b,CryptoConfig.MapNameToOID("SHA256"));}
    static Fake Package(RSACryptoServiceProvider rsa,Dictionary<string,byte[]> files,string role){
        byte[] all;
        using(var m=new MemoryStream()){
            using(var z=new ZipArchive(m,ZipArchiveMode.Create,true))
            foreach(var f in files){
                var e=z.CreateEntry(f.Key,CompressionLevel.NoCompression);
                using(var s=e.Open())s.Write(f.Value,0,f.Value.Length);
            }
            all=m.ToArray();
        }
        var p=new XElement("release",new XAttribute("version","0.4.0"),new XAttribute("role",role),new XAttribute("protocol","1"),
            new XAttribute("length",all.Length),new XAttribute("sha256",Guard.Hash(all)));
        foreach(var f in files)p.Add(new XElement("file",new XAttribute("path",f.Key),
                               new XAttribute("length",f.Value.Length),new XAttribute("sha256",Guard.Hash(f.Value))));
        byte[] raw=B(p.ToString(SaveOptions.DisableFormatting));
        return new Fake{Bytes=all,Raw=raw,Sig=Sign(rsa,raw)};
    }
    static byte[] Torrent(Dictionary<string,byte[]> f,bool unsafePath=false){
        var all=f.SelectMany(x=>x.Value).ToArray();
        var digests=new List<byte>();int size=16384;
        using(var sha=SHA1.Create()){
            for(int n=0;n<all.Length;n+=size)
                digests.AddRange(sha.ComputeHash(all,n,Math.Min(all.Length-n,size)));
        }
        using(var s=new MemoryStream()){
            Add(s,"d4:infod5:filesl");
            foreach(var p in f){
                Add(s,"d6:lengthi"+p.Value.Length+"e4:pathl");
                foreach(var seg in (unsafePath&&p.Key=="Wow.exe"?"../Wow.exe":p.Key).Split('/'))Str(s,seg);
                Add(s,"ee");
            }
            Add(s,"e4:name");Str(s,"Fixture12340");Add(s,"12:piece lengthi"+size+"e6:pieces");
            Bin(s,digests.ToArray());Add(s,"ee");return s.ToArray();
        }
    }
    static void WriteFiles(string root,Dictionary<string,byte[]> f){
        foreach(var p in f){string dest=Guard.In(root,p.Key);Guard.Create(Path.GetDirectoryName(dest));File.WriteAllBytes(dest,p.Value);}
    }
    static Dictionary<string,byte[]> Mpqs(byte baseVal){
        var d=new Dictionary<string,byte[]>();
        foreach(int slot in new[]{5,6,8})d.Add("patch-ruRU-"+slot+".MPQ",new byte[]{77,80,81,26,(byte)(baseVal+slot),12});
        return d;
    }
    static Patch MakePatch(RSACryptoServiceProvider rsa,string clean,Dictionary<string,byte[]> mpq,string version){
        var x=new XElement("patches",new XAttribute("build","12340"),new XAttribute("clean",clean),new XAttribute("version",version));
        foreach(var i in mpq)x.Add(new XElement("mpq",new XAttribute("name",i.Key),new XAttribute("length",i.Value.Length),
                       new XAttribute("sha256",Guard.Hash(i.Value))));
        byte[] raw=B(x.ToString(SaveOptions.DisableFormatting));
        return Patch.Parse(raw,Sign(rsa,raw),rsa.ExportParameters(false),clean);
    }
    public static void Run(RSACryptoServiceProvider rsa,string checkpoint){
        var key=rsa.ExportParameters(false);
        var root=Guard.In(checkpoint,"r04");Guard.Create(root);
        var fixture=new byte[70012];new Random(40).NextBytes(fixture);
        var baseFiles=new Dictionary<string,byte[]>{
           {"Wow.exe",B("INERT KNOWN VERSION FIXTURE 12340")},
           {"Data/ruRU/locale-ruRU.MPQ",fixture},
           {"Data/ruRU/patch-ruRU-5.MPQ",Mpqs(10)["patch-ruRU-5.MPQ"]}
        };
        var download=Guard.In(root,"torrent");var disk=Guard.In(download,"Fixture12340");
        var seeded=new Dictionary<string,byte[]>(baseFiles);
        seeded.Add("WTF/Config.wtf",B("SYNTHETIC ACCOUNT SETTINGS DO NOT COPY"));
        var bytes=Torrent(seeded);var probe=TorrentReader.Read(bytes);
        No(()=>TorrentReader.Read(Torrent(seeded,true)));
        No(()=>TorrentReader.Read(bytes.Concat(new byte[]{1}).ToArray()));
        Check(probe.HasWow&&probe.WowDirectory=="."&&probe.Members.Count==4,"Torrent fixture shape");
        var cleanSource=Package(rsa,baseFiles,"guest");
        var catalog=Release.Parse(cleanSource.Raw,cleanSource.Sig,key);
        Check(SetupFlow.ReadyFolder(download,probe,catalog)==null,"Partial folder should not be accepted");
        WriteFiles(disk,seeded);
        Check(SetupFlow.ReadyFolder(download,probe,catalog)==disk&&SetupFlow.TorrentComplete(probe,download,None),
              "Cross-file torrent blocks must pass");
        var stock=Guard.In(disk,"Data/ruRU/locale-ruRU.MPQ");
        var fake=(byte[])fixture.Clone();fake[133]^=1;File.WriteAllBytes(stock,fake);
        Check(!SetupFlow.TorrentComplete(probe,download,None),"Corrupt torrent piece escaped");
        File.WriteAllBytes(stock,fixture);
        string cmd=SetupFlow.QbArgs(Path.Combine(root,"fixture test.torrent"),Path.Combine(root,"download with spaces"));
        Check(cmd.Contains("--save-path=\"")&&cmd.Contains("--skip-dialog=true")&&!cmd.Contains("--profile"),"qB args");
        Checks.Log("PASS .torrent shape/unsafe names, incomplete folder, verified cross-file pieces, safe CLI arguments. No qB started.");

        var separate=Guard.In(root,"game");
        var importer=new ImportClean(separate,key,p=>File.ReadAllBytes(p).SequenceEqual(baseFiles["Wow.exe"]));
        string client=importer.Import(disk,catalog,Quiet,None);
        Check(!Directory.Exists(Guard.In(client,"WTF"))&&File.Exists(Guard.In(client,"Wow.exe")),"Settings copied or missing client");
        var rel=Guard.Hash(catalog.Raw);var ps=new PatchStage(separate,client,key,rel);
        var mpq=Mpqs(60);var signed=MakePatch(rsa,rel,mpq,"0.4.0");
        var folder=Guard.In(root,"patches");WriteFiles(folder,mpq);
        No(()=>MakePatch(rsa,rel,new Dictionary<string,byte[]>{{"Wow.exe",B("patch")}},"0.5.0"));
        Check(ps.Preview(signed).Contains("patch-ruRU-8.MPQ"),"Preview missing signed slot");
        ps.FixtureFailAfter=1;No(()=>ps.Apply(signed,new DiskPatchFiles(folder),Quiet,None));ps.FixtureFailAfter=0;
        Check(!Directory.Exists(Guard.In(client,".harbor-patch-pending"))&&
              File.ReadAllBytes(Guard.In(client,"Data/ruRU/patch-ruRU-5.MPQ")).SequenceEqual(baseFiles["Data/ruRU/patch-ruRU-5.MPQ"])&&
              !File.Exists(Guard.In(client,"Data/ruRU/patch-ruRU-6.MPQ")),"Rollback did not restore old files");
        ps.Apply(signed,new DiskPatchFiles(folder),Quiet,None);
        ps.Apply(signed,new DiskPatchFiles(folder),Quiet,None);
        Check(File.ReadAllBytes(Guard.In(client,"Data/ruRU/patch-ruRU-8.MPQ")).SequenceEqual(mpq["patch-ruRU-8.MPQ"])&&
          File.ReadAllBytes(Guard.In(disk,"Data/ruRU/patch-ruRU-5.MPQ")).SequenceEqual(baseFiles["Data/ruRU/patch-ruRU-5.MPQ"]),
          "Original seeding baseline touched");
        No(()=>new PatchStage(separate,disk,key,rel));
        Checks.Log("PASS clean import separated, no WTF, signed MPQ slots only, injected partial failure rolled back, clean torrent bytes unchanged.");

        var hf=new Dictionary<string,byte[]>();
        foreach(var n in new[]{"authserver.exe","worldserver.exe","mysql/bin/mysqld.exe","schema/auth.sql","schema/characters.sql",
               "schema/world.sql","Data/dbc/Spell.dbc","Data/maps/Map.bin"})hf.Add(n,B("INERT HOST FIXTURE"));
        var model=HostInstallPlan.Create(hf.Keys,false);
        Check(model.FreshDatabase&&model.Bind=="127.0.0.1"&&!model.RemoteAdmin,"Unsafe native role");
        No(()=>HostInstallPlan.Create(hf.Keys,true));No(()=>HostInstallPlan.Create(hf.Keys.Concat(new[]{"accounts.json"}),false));
        var hs=Package(rsa,hf,"host");var host=Release.Parse(hs.Raw,hs.Sig,key,"host");
        var large=System.Xml.Linq.XElement.Parse(Encoding.UTF8.GetString(hs.Raw));
        for(int i=0;i<3100;i++)large.Add(new XElement("file",new XAttribute("path","Data/vmaps/fixture"+i+".vmap"),
                              new XAttribute("length",0),new XAttribute("sha256",Guard.Hash(new byte[0]))));
        var big=B(large.ToString(SaveOptions.DisableFormatting));
        Check(Release.Parse(big,Sign(rsa,big),key,"host").Files.Count==3108,"Host catalog must exceed previous 3000 file cap");
        Checks.Log("PASS host catalog accepts larger approved map inventories.");
        No(()=>Release.Parse(hs.Raw,hs.Sig,key));
        No(()=>Release.Parse(cleanSource.Raw,cleanSource.Sig,key,"host"));
        var hh=Guard.In(root,"server");var hostSetup=new Install(hh,key,"host");
        Check(hostSetup.Run(hs,Quiet,None)==hostSetup.Installed(),"Host signed fake package did not commit");
        Checks.Log("PASS separate signed host archive; loopback-only plan uses fresh schema; rejects player data; no DB or server launched.");

        var partDoc=new XElement("parts",new XAttribute("protocol","1"),new XAttribute("releaseSha",Guard.Hash(host.Raw)),
                                 new XAttribute("version",host.Version));
        var fakeSource=new OfflineParts();int offset=0;
        for(int i=0;i<3;i++){
            byte[] b=hs.Bytes.Skip(offset).Take(i==2?hs.Bytes.Length:hs.Bytes.Length/3).ToArray();
            string n=String.Format("server-{0:0000}.part",i+1);offset+=b.Length;fakeSource.Bytes[n]=b;
            partDoc.Add(new XElement("part",new XAttribute("name",n),new XAttribute("sha256",Guard.Hash(b)),new XAttribute("length",b.Length)));
        }
        var pdoc=B(partDoc.ToString(SaveOptions.DisableFormatting));
        var plan=PartPlan.Open(pdoc,Sign(rsa,pdoc),key,host);
        string prefix=Guard.In(root,"part-prefix");
        int begin=(int)plan.Parts[0].Length+10;
        File.WriteAllBytes(prefix,hs.Bytes.Take(begin).ToArray());
        using(var multipart=new Multipart(plan,fakeSource,prefix,begin,None))using(var outp=new MemoryStream()){
            Check(multipart.ResumeOffset==begin,"Chunk resume");multipart.CopyTo(outp);
            Check(outp.ToArray().SequenceEqual(hs.Bytes.Skip(begin)),"Streamed bytes differ");
        }
        fakeSource.Ignore=true; using(var full=new Multipart(plan,fakeSource,prefix,begin,None))using(var joined=new MemoryStream()){full.CopyTo(joined);Check(joined.ToArray().SequenceEqual(hs.Bytes.Skip(begin)),"CDN fallback Range handling");}
        byte[] corrupted=hs.Bytes.Take(begin).ToArray();corrupted[0]^=7;File.WriteAllBytes(prefix,corrupted);
        using(var recheck=new Multipart(plan,fakeSource,prefix,begin,None)){
            Check(recheck.ResumeOffset==0,"Unverified previous part accepted");
        }
        Check(GitHubRelease.SafeCdn(new Uri("https://release-assets.githubusercontent.com/item?verified=1"))&&
             !GitHubRelease.SafeCdn(new Uri("https://release-assets.githubusercontent.com.bad.invalid/p")),"CDN trust");
        Checks.Log("PASS segmented GitHub server fixture, cross-part resume + bad prefix rollback, exact allowed CDN. No network.");
    }
}
}
#endif

