using System;
using System.IO;

namespace LastHarbor {
    internal static class LocalProject {
        public static readonly string Root=Read();
        static string Read(){
            string candidate=PublicReleaseConfig.DeveloperProjectRoot;
            if(String.IsNullOrWhiteSpace(candidate))return null;
            Guard.Is(Path.IsPathRooted(candidate),"Папка проекта разработчика должна быть полной.");
            string full=Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar);
            Guard.Inspect(full);return full;
        }
        public static bool Usable {
            get {
                return Root!=null &&
                    File.Exists(Path.Combine(Root,@"client\CircleL\Wow.exe")) &&
                    File.Exists(Path.Combine(Root,"WoW-Preview.cmd"));
            }
        }
        static bool SameOrChild(string parent,string path){
            return String.Equals(parent,path,StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        }
        public static bool Overlaps(string path){
            if(Root==null)return false;
            string p=Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            return SameOrChild(Root,p)||SameOrChild(p,Root);
        }
    }
}

