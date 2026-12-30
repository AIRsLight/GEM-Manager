using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using static GEM.Texts;

namespace GEM {
static class Texts {
    internal static bool English;
    internal static bool UseEnglish(string preference,System.Globalization.CultureInfo environment){
        if(preference=="zh")return false;
        if(preference=="en")return true;
        // Only Simplified Chinese is translated. Do not infer language from the number/date format.
        for(var culture=environment;culture!=null&&culture.Name!="";culture=culture.Parent){
            switch(culture.Name.ToLowerInvariant()){
                case "zh-hant":case "zh-cht":case "zh-hk":case "zh-tw":case "zh-mo":return true;
                case "zh":case "zh-chs":case "zh-hans":case "zh-cn":case "zh-sg":return false;
            }
        }
        return true;
    }
    internal static string T(string zh, string en) => English ? en : zh;
    // Keep the diagnostic paired with its UI message across background tasks and locale changes.
    internal static Exception Failure(Func<string,Exception> create,string zh,string en,string suffix="",string prefix=""){
        var ex=create(prefix+T(zh,en)+suffix);
        ex.Data["GEM.Diagnostic"]=prefix+en+suffix;
        return ex;
    }
    internal static string DiagnosticMessage(Exception ex){
        if(ex.Data["GEM.Diagnostic"] is string message)return message;
        if(ex.InnerException!=null&&ex.Message.EndsWith(ex.InnerException.Message,StringComparison.Ordinal))
            return ex.Message.Substring(0,ex.Message.Length-ex.InnerException.Message.Length)+DiagnosticMessage(ex.InnerException);
        if(ex is System.ComponentModel.Win32Exception native)return $"Windows error {native.NativeErrorCode} (0x{native.HResult:X8})";
        if(ex.TargetSite?.Module.Assembly!=typeof(Texts).Assembly&&ex.Message.Any(c=>c>127))
            return $"System error 0x{ex.HResult:X8}"+(ex is FileNotFoundException file?" "+file.FileName:"");
        return ex.Message;
    }
}
class Mod {
    public string Id,Name,Root,Issue="";
    public VersionCheck Compatibility;
    internal ModInventory Inventory;
    public System.Windows.Media.Imaging.BitmapSource Cover;
    public DateTime? Updated;
    public bool Packed,HasManifest,HasOptions;
    public string[] Requires=Array.Empty<string>();
    public bool Patch => Id.StartsWith("local/",StringComparison.Ordinal) && Files.PatchId.IsMatch(Id) && Root!=null && File.Exists(Path.Combine(Root,"gem-patch.json"));
}
static class Files {
    public static readonly Regex PatchId=new Regex(@"^local/gem_patch_[a-p]{12}$",RegexOptions.IgnoreCase);
    static readonly Regex ValidPath=new Regex(@"\A[a-z0-9_!()\[\]+ -][a-z0-9_!()\[\]+ .-]*(?:/[a-z0-9_!()\[\]+ -][a-z0-9_!()\[\]+ .-]*)*\z",RegexOptions.Compiled);
    static readonly Regex Reserved=new Regex(@"(?:^|/)(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|/|$)",RegexOptions.IgnoreCase);
    static readonly HashSet<string> Ext=new HashSet<string>(".set .inc .reg .ammo .weapon .grenade .mine .pattern .presets .def .ext .dl .fsm .hand .template .mtl .ebm .font .tex .tpl .fx .ctm .etf".Split(' '));
    public static bool Safe(string key) => key.Length<=1024 && ValidPath.IsMatch(key) && !Reserved.IsMatch(key) && !key.Split('/').Any(p=>p.EndsWith(".",StringComparison.Ordinal)||p.EndsWith(" ",StringComparison.Ordinal));
    public static bool Script(string p) {
        if(!(p.StartsWith("set/",StringComparison.Ordinal)||p.StartsWith("entity/",StringComparison.Ordinal)||p.StartsWith("interface/",StringComparison.Ordinal)||
             p.StartsWith("properties/",StringComparison.Ordinal)||p.StartsWith("sound/",StringComparison.Ordinal)||p.StartsWith("texture/",StringComparison.Ordinal)))return false;
        if(p=="texture/alpha.inc"||p=="texture/light.inc")return false;
        bool presets=p.StartsWith("set/stuff/",StringComparison.Ordinal)&&p.EndsWith("/.presets",StringComparison.Ordinal);
        return (Ext.Contains(Path.GetExtension(p))||p.StartsWith("set/stuff/",StringComparison.Ordinal)&&!Path.HasExtension(p)||
                p=="texture/texturemap"||p=="texture/texturequality"||p=="entity/service/land/land") &&
            Safe(presets?p.Substring(0,p.Length-8)+"presets":p);
    }
    public static string Hash(byte[] data) { using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant(); }
    public static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
    public static byte[] Bytes(string s)=>Utf.GetBytes(s);
    public static void Check(string path) {
        if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw Failure(msg=>new IOException(msg),"不支持文件链接：","Links are not supported: ",path);
    }
    public static byte[] Read(string path) {
        Check(path);
        if(new FileInfo(path).Length>8388608) throw Failure(msg=>new IOException(msg),"文件过大：","File too large: ",path);
        return File.ReadAllBytes(path);
    }
    public static IEnumerable<string> Walk(string root)=>WalkInfo(new DirectoryInfo(root)).Select(f=>f.FullName);
    // Windows directory enumeration already returns attributes, size and timestamps.
    public static IEnumerable<FileInfo> WalkInfo(DirectoryInfo root) {
        if((root.Attributes&FileAttributes.ReparsePoint)!=0)throw Failure(msg=>new IOException(msg),"不支持文件链接：","Links are not supported: ",root.FullName);
        var dirs=new List<DirectoryInfo>();
        foreach(var e in root.EnumerateFileSystemInfos()){
            if((e.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            if(e is DirectoryInfo sub)dirs.Add(sub);
            else if(e is FileInfo file)yield return file;
        }
        foreach(var dir in dirs)foreach(var f in WalkInfo(dir))yield return f;
    }
    public static string Relative(string root,string path)=>path.Substring(root.Length+1).Replace('\\','/');
    public static bool IsGame(string dir)=>!string.IsNullOrEmpty(dir)&&File.Exists(Path.Combine(dir,@"resource\gamelogic.pak"))&&File.Exists(Path.Combine(dir,@"binaries\x64\call_to_arms.exe"));
    public static string Discover(){
        for(var d=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);d!=null;d=d.Parent)
            if(IsGame(d.FullName))return d.FullName;
        string game=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 400750","InstallLocation",null) as string;
        if(IsGame(game))return game;
        string steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if(steam==null)return null;
        var libs=new List<string>{steam};
        string index=Path.Combine(steam,@"steamapps\libraryfolders.vdf");
        if(File.Exists(index)) foreach(Match m in Regex.Matches(File.ReadAllText(index),"\"path\"\\s*\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\",@"\"));
        foreach(var lib in libs.Where(l=>Regex.IsMatch(l,@"^[a-zA-Z]:[\\/]"))) {
            game=Path.GetFullPath(Path.Combine(lib,@"steamapps\common\Call to Arms - Gates of Hell"));
            if(IsGame(game))return game;
        }
        return null;
    }
    public static string[] Profiles(){
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),@"My Games\gates of hell\profiles");
        return !Directory.Exists(folder)?Array.Empty<string>():Directory.GetDirectories(folder).Where(d=>Regex.IsMatch(Path.GetFileName(d),@"^\d+$")).Select(d=>Path.Combine(d,"options.set")).Where(File.Exists).ToArray();
    }
    public static ModCatalog Catalog(string game){
        var mods=new ModCatalog(GameBuild.Read(game));
        var installed=ModDisplay.Installed(game);
        foreach(bool local in new[]{true,false}){
            string folder=Path.GetFullPath(Path.Combine(game,local?"mods":@"..\..\workshop\content\400750"));
            if(!Directory.Exists(folder))continue;
            Check(folder);
            foreach(string root in Directory.EnumerateDirectories(folder)){
                string info=Path.Combine(root,"mod.info");
                if(!File.Exists(info)||(File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)continue;
                var name=Path.GetFileName(root);
                Mod m=new Mod{Root=root,Name=name,Id=(local?"local/":"workshop/")+name};
                if(!local&&installed.TryGetValue(name,out var stamp))m.Updated=stamp;
                m.Cover=ModDisplay.Cover(root);
                try{
                    string text=Encoding.UTF8.GetString(Read(info));
                    m.Compatibility=VersionCheck.Parse(text,mods.Build);
                    text=Regex.Replace(text,@"(?m)^\s*;[^\r\n]*","");
                    var match=Regex.Match(text,"(?i)\\{name\\s+\"([^\"\\r\\n]+)\"");
                    if(match.Success)m.Name=match.Groups[1].Value.Trim();
                    m.Requires=Regex.Matches(text,@"(?i);[^\r\n]*|""(?:\\.|[^""\\])*""|\{require\s+""([^""\r\n]+)""")
                        .Cast<Match>().Where(v=>v.Groups[1].Success).Select(v=>v.Groups[1].Value.Trim()).Where(v=>v!="").ToArray();
                    string res=Path.Combine(root,"resource");
                    m.Packed=Directory.EnumerateFiles(root,"*.pat").Any()||Directory.Exists(res)&&Walk(res).Any(Packages.IsPak);
                    string extensions=Path.Combine(root,"extensions");
                    m.HasManifest=Directory.Exists(extensions)&&Walk(extensions).Any(p=>p.EndsWith(".gem",StringComparison.OrdinalIgnoreCase));
                    m.HasOptions=m.HasManifest&&File.Exists(Path.Combine(root,ModSettings.SchemaPath));
                    if(!m.Packed&&!Directory.Exists(res)&&!m.HasManifest)m.Issue="missing resources";
                }catch(Exception){m.Issue="unreadable";}
                mods[m.Id]=m;
            }
        }
        return mods;
    }
    public static string Token(string id){
        if(Regex.IsMatch(id,@"\Aworkshop/[0-9]+\z"))return "mod_"+id.Substring(9)+":0";
        if(Regex.IsMatch(id,@"\Alocal/[\w -]+\z")&&!Regex.IsMatch(id,@"(?i)^local/mod_\d+$"))return id.Substring(6)+":0";
        throw Failure(msg=>new InvalidDataException(msg),"无效模组标识：","Invalid mod ID: ",id);
    }
    public static List<string> Validate(IEnumerable<string> keys){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list=keys.ToList();
        if(list.Count>4096)throw new InvalidDataException();
        foreach(string id in list){
            if(id==null||id.Length>255||!names.Add(id)||PatchId.IsMatch(id))throw Failure(msg=>new InvalidDataException(msg),"列表无效、含重复项或旧补丁。","Invalid list, duplicate or old patch.");
            Token(id);
        }
        return list;
    }
    static HashSet<string> OverrideKeys(IEnumerable<string> values){
        var keys=new HashSet<string>();
        foreach(var key in values){
            if(string.IsNullOrEmpty(key)||key.Length>1024||!(Script(key)||MissionMerge.IsMi(key)&&Safe(key))||
                !keys.Add(key)||keys.Count>4096)throw new InvalidDataException("Invalid file override");
        }
        return keys;
    }
    public static void SaveList(string path,List<string> keys,IEnumerable<string> overrides=null){
        if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path).Equals("gem-patch.json",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        var doc=new Dictionary<string,object>{{"format","gem-order-1"},{"game","400750"},{"mods",Validate(keys)}};
        var rules=OverrideKeys(overrides??Array.Empty<string>());
        if(rules.Count!=0)doc["forceOverrides"]=rules.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
        var json=new JavaScriptSerializer().Serialize(doc);
        Replace(path,Bytes(json),null,null);
    }
    public static List<string> LoadList(string path)=>LoadList(path,out _);
    public static List<string> LoadList(string path,out HashSet<string> overrides){
        var doc=new JavaScriptSerializer().DeserializeObject(Utf.GetString(Read(path)).TrimStart('\uFEFF')) as Dictionary<string,object>;
        if(doc==null||!Equals(doc["format"],"gem-order-1")||!Equals(doc["game"],"400750")||!(doc["mods"] is object[] values))throw new InvalidDataException("GEM list");
        overrides=doc.TryGetValue("forceOverrides",out var raw)
            ?OverrideKeys((raw as object[]??throw new InvalidDataException("Invalid file overrides")).Cast<string>())
            :new HashSet<string>();
        return Validate(values.Cast<string>());
    }
    public static void Replace(string path, byte[] data,string backup,byte[] expected){
        string tmp=Path.Combine(Path.GetDirectoryName(path),".gem-"+Guid.NewGuid().ToString("N"));
        using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)) fs.Write(data,0,data.Length);
        try {
            if(expected!=null&&!expected.SequenceEqual(Read(path)))throw Failure(msg=>new IOException(msg),"配置已变化，请重新读取。","Profile changed. Reload first.");
            if(File.Exists(path)){ Check(path);File.Replace(tmp,path,backup); }
            else File.Move(tmp,path);
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
}

class Profile {
    public string PathName;
    public byte[] Raw;
    public List<string> Order=new List<string>();
    Dictionary<string,string> originals=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    string text;
    int start=-1,end;
    internal static readonly Regex Lex=new Regex(@"\s+|;[^\r\n]*|""(?:\\.|[^""\\])*""|[(){}]|[^\s;""{}()]+");
    public static Profile Open(string path){
        if(Path.GetFileName(path).ToLowerInvariant()!="options.set")throw new InvalidDataException("options.set");
        var p=new Profile {PathName=path,Raw=Files.Read(path)};
        p.text=Files.Utf.GetString(p.Raw);
        var stack=new Stack<char>();
        bool root=false,opened=false,first=false,inMods=false;
        int offset=p.text.StartsWith("\uFEFF",StringComparison.Ordinal)?1:0;
        foreach(Match m in Lex.Matches(p.text,offset)){
            if(m.Index!=offset)throw new InvalidDataException("options.set");
            offset+=m.Length;
            string t=m.Value;
            if(t[0]==';'||char.IsWhiteSpace(t[0]))continue;
            if(stack.Count==0&&(opened||t!="{"))throw new InvalidDataException("options.set");
            if(first&&stack.Count==1){
                if(t!="options")throw new InvalidDataException("options.set");
                root=true;
            }
            if(first&&stack.Count==2&&t=="mods"){
                if(p.start>=0||stack.Peek()!='{')throw new InvalidDataException("options.set: mods");
                p.start=p.end;inMods=true;first=false;continue;
            }
            first=false;
            if(t=="}"||t==")"){
                if(stack.Pop()!=(t=="}"?'{':'('))throw new InvalidDataException("options.set");
                if(inMods){p.end=offset;inMods=false;}
                if(stack.Count==0&&p.start<0)p.end=m.Index;
            }else if(inMods){
                var match=Regex.Match(t,"^\"([^\"\\\\/\\r\\n]+):[0-9]+\"$");
                if(!match.Success)throw new InvalidDataException("options.set: "+t);
                var name=match.Groups[1].Value;
                string id=Regex.IsMatch(name,@"(?i)^mod_\d+$")?"workshop/"+name.Substring(4):"local/"+name;
                p.Order.Add(id);p.originals.Add(id,t);
            }else if(t=="{"||t=="("){
                if(stack.Count==1&&p.start<0)p.end=m.Index;
                stack.Push(t[0]);first=opened=true;
            }
        }
        if(!root||stack.Count>0||offset!=p.text.Length||p.text.Contains('\0'))throw new InvalidDataException("options.set");
        return p;
    }
    public byte[] Render(List<string> keys){
        if(keys.SequenceEqual(Order,StringComparer.OrdinalIgnoreCase))return Raw;
        if(keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=keys.Count)throw new InvalidDataException("Duplicate");
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        string block="{mods"+string.Concat(keys.Select(id=>nl+"\t\t"+(originals.TryGetValue(id,out var t)?t:"\""+Files.Token(id)+"\"")))+nl+"\t}";
        return Files.Bytes((start<0?text.Substring(0,end)+nl+"\t"+block+nl:text.Substring(0,start)+block)+text.Substring(end));
    }
    public static string RunningProcess(){
        foreach(var name in new[]{"call_to_arms","call_to_arms_ed","call_to_arms_server"}){
            var matches=Process.GetProcessesByName(name);
            foreach(var p in matches)p.Dispose();
            if(matches.Length>0)return name;
        }
        return null;
    }
    public static void EnsureClosed(){
        if(RunningProcess()!=null)throw Failure(msg=>new IOException(msg),"请先关闭游戏、编辑器和服务器。","Close the game, editor and server first.");
    }
    public Profile Save(List<string> ids){
        EnsureClosed();
        var data=Render(ids);
        if(!Raw.SequenceEqual(Files.Read(PathName)))throw Failure(msg=>new IOException(msg),"请重新读取配置。","Reload the profile first.");
        if(!Raw.SequenceEqual(data))
            Files.Replace(PathName,data,Path.Combine(Path.GetDirectoryName(PathName),"options.gem-"+Guid.NewGuid().ToString("N")+".bak"),Raw);
        return Open(PathName);
    }
}
}
