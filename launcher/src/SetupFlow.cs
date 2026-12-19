using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LastHarbor {
static class SetupFlow {
    public static readonly string Config=Path.Combine(Install.DefaultHome,"r04-settings");
    public static string SelectedRoot(){
        try{
            string p=Guard.In(Config,"folder.txt");Guard.Inspect(p);
            if(!File.Exists(p)||new FileInfo(p).Length>2000)return null;
            var folder=File.ReadAllText(p,Encoding.UTF8);Guard.Inspect(folder);return ValidateRoot(folder);
        }catch{return null;}
    }
    public static string ValidateRoot(string selected){
        var q=Path.GetFullPath(selected).TrimEnd(Path.DirectorySeparatorChar);
        Guard.Is(q.Length>Path.GetPathRoot(selected).Length && !LocalProject.Overlaps(q),
           "Выбери отдельную папку, не диск целиком и не папку существующего WoW.");
        Guard.Inspect(q);return q;
    }
    public static void SaveRoot(string root){
        root=ValidateRoot(root);Guard.Create(Config);Guard.Create(root);
        string p=Guard.In(Config,"folder.txt"),tmp=Guard.In(Config,"folder-"+Guid.NewGuid().ToString("N")+".tmp");
        Guard.Inspect(p);File.WriteAllText(tmp,root,new UTF8Encoding(false));
        if(File.Exists(p))File.Replace(tmp,p,null);else File.Move(tmp,p);
    }
    public static string SelectedTorrent(string root){return Guard.In(root,"last-harbor-source.torrent");}
    public static string DownloadRoot(string root){return Guard.In(root,"torrent");}
    public static string ManagedRoot(string root){return Guard.In(root,"game");}
    public static string ExistingQb(){
        foreach(var known in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}){
            if(String.IsNullOrWhiteSpace(known))continue;
            string p=Path.Combine(known,@"qBittorrent\qbittorrent.exe");
            if(File.Exists(p)){
                Guard.Inspect(p);
                if((FileVersionInfo.GetVersionInfo(p).ProductName??"").IndexOf("qBittorrent",StringComparison.OrdinalIgnoreCase)>=0)
                    return p;
            }
        }
        return null;
    }
    public static string QbArgs(string torrent,string download){
        string t=Path.GetFullPath(torrent),d=Path.GetFullPath(download).TrimEnd(Path.DirectorySeparatorChar);
        Guard.Is(t.IndexOf('"')<0&&d.IndexOf('"')<0&&t.EndsWith(".torrent",StringComparison.OrdinalIgnoreCase),
                 "Недопустимый путь qBittorrent.");
        return "--save-path=\""+d+"\" --skip-dialog=true \""+t+"\"";
    }
    public static void QbStart(string exe,string path,string folder){
        Guard.Is(exe!=null&&exe==ExistingQb(),"Не найден установленный qBittorrent. Лаунчер его сам не ставит.");
        Guard.Inspect(exe);Guard.Create(folder);Guard.Inspect(path);
        var start=new ProcessStartInfo(exe,QbArgs(path,folder)){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)};
        foreach(string k in start.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("QBT_",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.EnvironmentVariables.Remove(k);
        using(var p=Process.Start(start)){}
    }
    public static string ReadyFolder(string download,TorrentInfo t,Release manifest){
        if(!t.HasWow||String.IsNullOrWhiteSpace(t.WowDirectory))return null;
        var root=Guard.In(download,t.DirectoryName);
        var source=t.WowDirectory=="."?root:Guard.In(root,t.WowDirectory);
        Guard.Inspect(source);
        foreach(var f in manifest.Files.Values){
            var relative=t.WowDirectory=="."?f.Path:t.WowDirectory+"/"+f.Path;
            long fileSize;
            Guard.Is(t.Members.TryGetValue(relative,out fileSize)&&fileSize==f.Size,
                     "Состав этого .torrent не совпал с утверждённым чистым клиентом 12340.");
            string disk=Guard.In(source,f.Path);Guard.Inspect(disk);
            if(!File.Exists(disk)||new FileInfo(disk).Length!=f.Size || File.Exists(disk+".!qB"))return null;
        }
        return source;
    }
    static string FileProof(string root){return Guard.In(root,".harbor-stack-ready");}
    public static string ReadyInstall(string root){
        if(!CleanPin.Ready||!GitHubTrust.Ready||String.IsNullOrWhiteSpace(root))return null;
        var marker=FileProof(root);Guard.Inspect(marker);
        if(!File.Exists(marker)||new FileInfo(marker).Length>500)return null;
        var good=File.ReadAllLines(marker,Encoding.UTF8);
        if(good.Length!=4||!Guard.VersionForm.IsMatch(good[0])||!Guard.VersionForm.IsMatch(good[1]))
             return null;
        var client=Guard.In(ManagedRoot(root),"versions/"+good[0]);
        var server=Guard.In(Guard.In(root,"server"),"versions/"+good[1]);
        var patch=Guard.In(client,".harbor-patch-version");
        var host=Guard.In(server,".harbor-release.xml");
        Guard.Inspect(client);Guard.Inspect(server);Guard.Inspect(patch);Guard.Inspect(host);
        return !Directory.Exists(Guard.In(client,".harbor-patch-pending")) &&
               File.Exists(Guard.In(client,"Wow.exe")) && File.Exists(host) &&
               Guard.HexFile(host,CancellationToken.None)==good[3]&&
               File.Exists(patch)&&File.ReadAllText(patch,Encoding.UTF8).TrimEnd().EndsWith(" "+good[2],StringComparison.Ordinal)
               ?client:null;
    }
    static void ReadyReceipt(string root,string client,string host,Patch p){
        var stamp=FileProof(root);Guard.Inspect(stamp);
        var timer=Guard.In(root,".harbor-ready-"+Guid.NewGuid().ToString("N"));
        string manifest=Guard.In(host,".harbor-release.xml");Guard.Inspect(manifest);
        File.WriteAllLines(timer,new[]{Path.GetFileName(client),Path.GetFileName(host),p.Sha,
             Guard.HexFile(manifest,CancellationToken.None)},new UTF8Encoding(false));
        if(File.Exists(stamp))File.Replace(timer,stamp,null);else File.Move(timer,stamp);
    }

    public static string Auto(string root,TorrentInfo t,string qb,Action<string,int> report,CancellationToken ct){
        Guard.Is(CleanPin.Ready&&GitHubTrust.Ready,
                 "Не подключены доверенный эталон 12340 и подписанный GitHub Release патчей.");
        Guard.Is(CleanPin.TorrentSha==Guard.Hash(t.Raw),"Выпуск поддерживает другой .torrent.");
        Guard.Is(t.HasWow,"В .torrent не видно готовой папки Wow.exe. Нужна ручная распаковка одобренного клиента.");
        var key=CleanPin.Key();
        var managed=ManagedRoot(root);var download=DownloadRoot(root); var serverHome=Guard.In(root,"server");
        var importer=new ImportClean(managed,key);var game=new Install(managed,key);
        using(var gh=new GitHubRelease(GitHubTrust.Owner,GitHubTrust.Repo,GitHubTrust.Tag,GitHubTrust.Key(),managed)){
            report("Сверяю эталон клиента 12340",2);
            var baseline=Release.Parse(gh.Small("clean-12340.xml",1048576,ct),
                         gh.Small("clean-12340.sig",512,ct),key);
            var cleanHash=Guard.Hash(baseline.Raw);
            // Validate the exact patch authorization before the player downloads a large client.
            var patch=Patch.Parse(gh.Small("patches.xml",32768,ct),gh.Small("patches.sig",512,ct),GitHubTrust.Key(),cleanHash);
            var declaredHost=Release.Parse(gh.Small("server.xml",8388608,ct),
                             gh.Small("server.sig",512,ct),GitHubTrust.Key(),"host");
            PartPlan.Open(gh.Small("server-parts.xml",1048576,ct),gh.Small("server-parts.sig",512,ct),GitHubTrust.Key(),declaredHost);
            string installed=game.Installed();
            if(installed==null){
                string src=ReadyFolder(download,t,baseline);
                bool waitTorrent=src==null;
                if(waitTorrent){
                    Guard.Is(qb!=null,"Не установлен qBittorrent. Вернись после установки клиента для .torrent.");
                    string selected=SelectedTorrent(root);Guard.Inspect(selected);
                    Guard.Is(File.Exists(selected)&&Guard.HexFile(selected,ct)==Guard.Hash(t.Raw),
                             "Выбранный .torrent изменился.");
                    QbStart(qb,selected,download);
                }
                while(true){
                    ct.ThrowIfCancellationRequested();
                    src=ReadyFolder(download,t,baseline);
                    if(src!=null){
                        string exe=Guard.In(src,"Wow.exe");
                        Entry expected=baseline.Files["Wow.exe"];
                        if(ImportClean.IsBuild(exe)&&Guard.HexFile(exe,ct)==expected.Hash){
                            report("Файлы появились: проверяю полноту раздачи",-1);
                            try{
                                if(TorrentComplete(t,download,ct)){
                                    installed=importer.Import(src,baseline,(m,n)=>report(m,20+n*55/100),ct);break;
                                }
                            }catch(IOException){ }
                            catch(InstallError e){
                                if(!e.Message.StartsWith("Не совпал SHA",StringComparison.Ordinal))throw;
                            }
                        }
                    }
                    report("Ожидаю полную раздачу qBittorrent",-1);
                    ct.WaitHandle.WaitOne(6000);
                }
            }
            game.VerifiedExecutable(installed,ct);
            var patches=new PatchStage(managed,installed,GitHubTrust.Key(),cleanHash);
            patches.Recover();patches.Preview(patch);
            patches.Apply(patch,new HubPatchFiles(gh),(m,n)=>report(m,n==100?100:-1),ct);
            report("Скачиваю файлы нового сервера из GitHub", -1);
            using(var hostSource=new GitHubRelease(GitHubTrust.Owner,GitHubTrust.Repo,GitHubTrust.Tag,GitHubTrust.Key(),serverHome,"host")){
                var setup=new Install(serverHome,GitHubTrust.Key(),"host");
                var hostFolder=setup.Run(hostSource,(m,n)=>report("Сервер: "+m,n>=100?100:-1),ct);
                // The approved payload consists of runtime and fresh schemas only. No copying live DB;
                // no world/auth/MySQL process is launched by installation.
                Guard.Is(Guard.HexFile(Guard.In(hostFolder,".harbor-release.xml"),ct)==Guard.Hash(declaredHost.Raw),"Серверный выпуск изменился во время установки.");
                ReadyReceipt(root,installed,hostFolder,patch);
            }
            report("Клиент, патчи и файлы сервера установлены",100);

            return installed;
        }
    }
    public static bool TorrentComplete(TorrentInfo t,string download,CancellationToken ct){
        var root=Guard.In(download,t.DirectoryName);int pieceIndex=0;long seen=0;byte[] buffer=new byte[262144];
        using(var shaManaged=System.Security.Cryptography.SHA1.Create()){
            // Standard v1 torrent piece verification of bytes in the customer's chosen folder.
            // Independent signed SHA-256 baseline verification is required afterward.
            foreach(var row in t.Ordered){
                string p=Guard.In(root,row.Key);Guard.Inspect(p);
                if(!File.Exists(p)||new FileInfo(p).Length!=row.Value)return false;
                using(var stream=File.OpenRead(p)){
                    long left=row.Value;
                    while(left>0){
                        ct.ThrowIfCancellationRequested();
                        int n=stream.Read(buffer,0,(int)Math.Min(buffer.Length,Math.Min(left,t.PieceLength-seen)));
                        if(n<=0)return false;
                        shaManaged.TransformBlock(buffer,0,n,buffer,0);seen+=n;left-=n;
                        if(seen==t.PieceLength){
                            shaManaged.TransformFinalBlock(new byte[0],0,0);
                            if(!SamePiece(t,shaManaged.Hash,pieceIndex++))return false;
                            seen=0;shaManaged.Initialize();
                        }
                    }
                }
            }
            if(seen>0){
                shaManaged.TransformFinalBlock(new byte[0],0,0);
                if(!SamePiece(t,shaManaged.Hash,pieceIndex++))return false;
            }
        }
        return pieceIndex*20==t.Pieces.Length;
    }
    static bool SamePiece(TorrentInfo t,byte[] hash,int pos){
        if(pos*20+20>t.Pieces.Length)return false;
        for(int i=0;i<20;i++)if(t.Pieces[pos*20+i]!=hash[i])return false;
        return true;
    }
}
}

