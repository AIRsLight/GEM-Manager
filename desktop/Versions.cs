using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using static GEM.Texts;

namespace GEM {
sealed class ModCatalog : Dictionary<string,Mod> {
    public readonly GameBuild Build;
    public ModCatalog(GameBuild build):base(StringComparer.OrdinalIgnoreCase){Build=build;}
}

sealed class GameBuild {
    public string Raw,Path;
    public Version Number;
    public string Branch=>Number==null?null:Number.Major+"."+Number.Minor.ToString("D3");
    public string Label=>Number==null?T("版本未知","Unknown version"):"v"+Branch+"."+Number.Build;
    public string Tip=>Path+"\n"+T("文件版本：","File version: ")+(Raw??"—")+"  →  "+Label;
    public static GameBuild Read(string game){
        var build=new GameBuild();
        if(string.IsNullOrEmpty(game))return build;
        build.Path=System.IO.Path.Combine(game,@"binaries\x64\call_to_arms.exe");
        try{
            var info=FileVersionInfo.GetVersionInfo(build.Path);
            build.Raw=info.FileVersion;
            build.Number=Parse(build.Raw);
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is System.ComponentModel.Win32Exception){}
        return build;
    }
    // GoH splits each digit of the release line into a PE field: 1.0.6.9 -> 1.069.0.
    public static Version Parse(string raw){
        var s=raw?.Trim();
        if(s==null||!Version.TryParse(s,out var v)||v.Major==0&&v.Minor==0&&v.Build<=0&&v.Revision<=0)return null;
        if(Regex.IsMatch(s,@"^[0-9]+\.[0-9]\.[0-9]\.[0-9]$"))
            return new Version(v.Major,v.Minor*100+v.Build*10+v.Revision,0);
        return VersionCheck.ParseNumber(s);
    }
}

sealed class VersionCheck {
    public GameBuild Game;
    public string Min,Max;
    public int MinLine,MaxLine;
    public bool Invalid,Outside;
    public bool Warn=>Invalid||Outside;
    public bool Declared=>Min!=null||Max!=null;
    public string Range=>Invalid?T("声明无效","Invalid range"):!Declared?T("未声明","Undeclared"):
        Min==""||Min==null?string.IsNullOrEmpty(Max)?T("不限","Any"):"≤ "+Max:
        string.IsNullOrEmpty(Max)?"≥ "+Min:Min==Max?Min:Min+" – "+Max;
    public string Status=>Invalid?T("版本声明无效","Invalid version range"):Outside?T("版本不符","Version mismatch"):
        !Declared?T("未声明版本","No version declared"):Game.Number==null?T("游戏版本未知","Unknown game version"):
        T("符合声明","Within range");
    public string Description=>Status+"  ·  "+Game.Label+"  /  "+Range;
    public string Tooltip=>Description+"\nminGameVersion: "+(Min==null?"—":Min==""?"any":Min)+
        "    maxGameVersion: "+(Max==null?"—":Max==""?"any":Max);
    public Finding Report(Mod m){
        var upper=ParseNumber(Max);
        int line=MaxLine>0&&(MinLine==0||Outside&&upper!=null&&Game.Number>upper||Invalid&&upper==null)?MaxLine:MinLine;
        return new Finding{IsVersion=true,Owner=m.Name,ModId=m.Id,Group=T("游戏版本","Game version"),
            Level=Warn?Severity.Warning:!Declared||Game.Number==null?Severity.Hint:Severity.Ok,
            Short=Status,Path="mod.info",Message=Description,Line=line,Source=m.Root==null?null:
                new Resource{Disk=Path.Combine(m.Root,"mod.info"),Path="mod.info"}};
    }
    public static Version ParseNumber(string s){
        if(s==null||!Regex.IsMatch(s,@"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z")||!Version.TryParse(s,out var v))return null;
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build));
    }
    public static VersionCheck Parse(string text,GameBuild game){
        var check=new VersionCheck{Game=game};
        // Only direct children of {mod ...}. Ignore examples in descriptions and comments.
        int depth=0,line=1;
        bool head=false,root=false;
        string field=null,value=null;
        foreach(Match token in Profile.Lex.Matches(text)){
            string t=token.Value;
            foreach(char c in t)if(c=='\n')line++;
            if(t[0]==';'||char.IsWhiteSpace(t[0]))continue;
            if(t=="{"||t=="("){
                if(field!=null)check.Invalid=true;
                depth++;head=true;continue;
            }
            if(t=="}"||t==")"){
                if(depth==2&&field!=null){
                    bool lower=field=="mingameversion";
                    if(value==null||(lower?check.Min:check.Max)!=null)check.Invalid=true;
                    if(string.Equals(value,"any",StringComparison.OrdinalIgnoreCase)||value=="*")value="";
                    else if(ParseNumber(value)==null)check.Invalid=true;
                    if(lower)check.Min=value;else check.Max=value;
                    field=value=null;
                }
                depth--;head=false;continue;
            }
            if(head){
                if(depth==1)root=t.Equals("mod",StringComparison.OrdinalIgnoreCase);
                if(depth==2&&root){
                    string key=t.ToLowerInvariant();
                    if(key=="mingameversion"){field=key;check.MinLine=line;}
                    if(key=="maxgameversion"){field=key;check.MaxLine=line;}
                }
                head=false;
            }else if(depth==2&&field!=null){
                if(value!=null)check.Invalid=true;
                value=t.Trim('"').Trim();
            }
        }
        var low=ParseNumber(check.Min);var high=ParseNumber(check.Max);
        if(field!=null||low!=null&&high!=null&&low>high)check.Invalid=true;
        if(!check.Invalid&&game.Number!=null)
            check.Outside=low!=null&&game.Number<low||high!=null&&game.Number>high;
        return check;
    }
}
}
