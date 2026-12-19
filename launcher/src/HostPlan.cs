using System;
using System.Collections.Generic;
using System.Linq;
namespace LastHarbor {
sealed class HostInstallPlan {
    public readonly string Bind="127.0.0.1";
    public readonly string SqlBind="127.0.0.1";
    public readonly bool RemoteAdmin=false;
    public readonly bool FreshDatabase=true;
    public static HostInstallPlan Create(IEnumerable<string> signedNames,bool carryPlayerData){
        Guard.Is(!carryPlayerData,"Существующие аккаунты и базы нельзя переносить в серверный релиз.");
        var names=signedNames.Select(Guard.Relative).ToArray();
        var exact=new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
        Guard.Is(exact.Count==names.Length,"Серверный пакет содержит повтор.");
        foreach(var n in new[]{"authserver.exe","worldserver.exe","mysql/bin/mysqld.exe",
                   "schema/auth.sql","schema/characters.sql","schema/world.sql"})
            Guard.Is(exact.Contains(n),"В серверном пакете нет обязательного компонента: "+n);
        foreach(var n in names){
            bool seed=n.StartsWith("schema/",StringComparison.OrdinalIgnoreCase)||n.StartsWith("seed/",StringComparison.OrdinalIgnoreCase);
            bool asset=(new[]{"Data/dbc/","Data/maps/","Data/vmaps/","Data/mmaps/","Data/Cameras/","lua_scripts/"})
                       .Any(k=>n.StartsWith(k,StringComparison.OrdinalIgnoreCase));
            bool bin=n=="authserver.exe"||n=="worldserver.exe"||
                     (!n.Contains("/")&&n.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))||
                     n.StartsWith("mysql/bin/",StringComparison.OrdinalIgnoreCase)||
                     n.StartsWith("mysql/share/",StringComparison.OrdinalIgnoreCase);
            Guard.Is(seed||asset||bin,"В серверном релизе запрещён файл: "+n);
        }
        Guard.Is(names.Any(n=>n.StartsWith("Data/dbc/"))&&names.Any(n=>n.StartsWith("Data/maps/")),
                 "В релизе нет согласованных игровых данных сервера.");
        return new HostInstallPlan();
    }
}
}

