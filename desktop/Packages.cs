using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static GEM.Texts;

namespace GEM {
// Entry names are lookup keys, never local output paths. Preview copies use generated names.
sealed class Resource {
    internal Audit.Doc Parsed;
    public string Disk,Member,Path,Key,Package,Virtual;
    public long Size;
    public int Rank;
    public string Origin=>Member==null?Path:Package+" :: "+Member;
    public byte[] Read(){
        using(var session=new PackageSession())return session.Read(this);
    }
    public static byte[] ReadEntry(ZipArchiveEntry entry){
        if(entry.Length>8388608)throw Failure(msg=>new InvalidDataException(msg),"脚本超过 8 MiB：","Script exceeds 8 MiB: ",entry.FullName);
        byte[] bytes=new byte[entry.Length];
        using(var s=entry.Open()){
            int pos=0;
            while(pos<bytes.Length){
                int n=s.Read(bytes,pos,bytes.Length-pos);
                if(n==0)throw new EndOfStreamException(entry.FullName);
                pos+=n;
            }
            if(s.ReadByte()!=-1)throw new InvalidDataException(entry.FullName);
        }
        return bytes;
    }
}

sealed class PackageSession : IDisposable {
    readonly Dictionary<string,ZipArchive> open=new Dictionary<string,ZipArchive>();
    public ZipArchive Archive(string disk){
        if(open.TryGetValue(disk,out var zip))return zip;
        Files.Check(disk);
        var stream=File.OpenRead(disk);
        try{
            zip=new ZipArchive(stream,ZipArchiveMode.Read);
            open.Add(disk,zip);
            return zip;
        }catch{stream.Dispose();throw;}
    }
    public byte[] Read(Resource r){
        if(r.Member==null)return Files.Read(r.Disk);
        try{
            var entry=Archive(r.Disk).GetEntry(r.Member);
            if(entry==null||entry.Length!=r.Size)throw Failure(msg=>new InvalidDataException(msg),"资源已变化，请重新审查","Resource changed. Rescan.");
            return Resource.ReadEntry(entry);
        }catch(Exception e) when(e is InvalidDataException||e is IOException||e is NotSupportedException){
            throw new InvalidDataException(r.Origin+": "+e.Message,e);
        }
    }
    public void Dispose(){foreach(var zip in open.Values)zip.Dispose();open.Clear();}
}

// Kept on a mod only for this catalog. A fresh catalog (rescan/apply) never shares this snapshot.
sealed class ModInventory {
    public readonly List<Resource> Assets;
    public readonly Dictionary<string,Resource> Scripts;
    readonly string stamp;
    public ModInventory(string id,List<Resource> assets,PackageSession session){
        stamp=id;
        Assets=assets;
        Scripts=Packages.Scripts(assets,session);
    }
    public static ModInventory Get(Mod mod,PackageSession session,CancellationToken token){
        Files.Check(mod.Root);
        var info=Packages.Inputs(mod,false).ToArray();
        token.ThrowIfCancellationRequested();
        var id=new System.Text.StringBuilder();
        foreach(var f in info)id.Append(f.FullName).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append('\n');
        var stamp=id.ToString();
        var old=mod.Inventory;
        if(old!=null&&old.stamp==stamp)return old;
        var assets=new List<Resource>();
        foreach(var a in Packages.Entries(mod,session,info,token))assets.Add(a);
        return mod.Inventory=new ModInventory(stamp,assets,session);
    }
}

static class Packages {
    public const string Manifest="extensions/manifest.gem";
    public static string RuleFile(string key)=>"extensions/"+key+".gem";
    public static string RuleTarget(string path)=>path.Substring("extensions/".Length,path.Length-"extensions/".Length-".gem".Length);
    public static bool IsRule(string path)=>path.StartsWith("extensions/",StringComparison.OrdinalIgnoreCase)&&
        path.EndsWith(".gem",StringComparison.OrdinalIgnoreCase);
    public static bool IsPak(string path)=>path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase);
    static string ScriptKey(string relative){
        string path=relative.ToLowerInvariant();
        if(IsRule(path)){
            if(!Files.Safe(path)&&!(path.StartsWith("extensions/set/stuff/",StringComparison.Ordinal)&&
                path.EndsWith("/.presets.gem",StringComparison.Ordinal)&&Files.Safe(path.Replace("/.presets.gem","/presets.gem"))))
                throw new InvalidDataException("Invalid extension path: "+relative);
            return path;
        }
        if(path.StartsWith("extensions/",StringComparison.Ordinal)&&path.EndsWith(".inc",StringComparison.Ordinal)&&Files.Safe(path))return path;
        if(path.StartsWith("extensions/map/",StringComparison.Ordinal)&&MissionMerge.IsMi(path)&&Files.Safe(path))return path;
        if(!path.StartsWith("resource/",StringComparison.Ordinal))return null;
        string key=path.Substring(9);
        if(MissionMerge.IsMi(key)&&Files.Safe(key))return key;
        return Files.Script(key)||key.StartsWith("gem_extensions/",StringComparison.Ordinal)&&Files.Safe(key)&&key.EndsWith(".inc",StringComparison.Ordinal)?key:null;
    }
    static IEnumerable<Resource> Members(string disk,string path,PackageSession session,bool patch){
        string prefix=patch?"resource/":path.Substring(0,path.LastIndexOf('/')+1);
        ZipArchive zip;
        try{zip=session.Archive(disk);}
        catch(InvalidDataException ex){throw new InvalidDataException(path+": "+ex.Message,ex);}
        if(zip.Entries.Count>500000)throw Failure(msg=>new InvalidDataException(msg),"包内文件数超限","Too many archive members",prefix:path+": ");
        int rank=0;
        if(patch){
            if(!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(path),out rank)||rank<1)
                throw Failure(msg=>new InvalidDataException(msg),"无法确定补丁序号","Unknown patch order",prefix:path+": ");
            var meta=zip.GetEntry(".patch");
            if(meta!=null){
                string text=Files.Utf.GetString(Resource.ReadEntry(meta));
                var id=System.Text.RegularExpressions.Regex.Match(text,@"(?i)\{id\s+(\d+)\s*\}");
                if(!id.Success||!int.TryParse(id.Groups[1].Value,out int value)||value!=rank)
                    throw Failure(msg=>new InvalidDataException(msg),"补丁序号不匹配","Patch ID mismatch",prefix:path+": ");
            }
        }
        foreach(var item in zip.Entries){
            var name=item.FullName.Replace('\\','/');
            if(name.EndsWith("/",StringComparison.Ordinal)||name==".patch")continue;
            if(name.Length>2048||name.IndexOfAny(new[]{':','\0','\r','\n'})>=0||name.Split('/').Any(s=>s==""||s=="."||s==".."))
                throw Failure(msg=>new InvalidDataException(msg),"无效的包内路径","Invalid member path",prefix:path+": ");
            string relative=patch&&name.StartsWith("resource/",StringComparison.OrdinalIgnoreCase)?name:prefix+name;
            if(IsPak(relative)&&relative.StartsWith("resource/",StringComparison.OrdinalIgnoreCase))
                throw Failure(msg=>new InvalidDataException(msg),"尚不支持嵌套资源包","Nested packages are not supported",prefix:path+": ");
            yield return new Resource{Disk=disk,Package=path,Path=path+"/"+name,Member=item.FullName,Size=item.Length,Key=ScriptKey(relative),Virtual=relative,Rank=rank};
        }
    }
    internal static IEnumerable<FileInfo> Inputs(Mod mod,bool all){
        var root=new DirectoryInfo(mod.Root);
        return root.EnumerateFiles().Concat(new[]{"resource","extensions","localizations"}.Where(n=>all||n!="localizations")
            .Select(n=>new DirectoryInfo(Path.Combine(mod.Root,n))).Where(d=>d.Exists).SelectMany(Files.WalkInfo));
    }
    public static IEnumerable<Resource> Inventory(Mod mod,PackageSession session,bool all){
        Files.Check(mod.Root);
        return Entries(mod,session,Inputs(mod,all),default).Where(r=>all||r.Key!=null);
    }
    public static IEnumerable<Resource> AuditFiles(Mod mod,ModInventory snapshot,PackageSession session,CancellationToken token){
        if(snapshot==null)return Inventory(mod,session,true);
        var dir=new DirectoryInfo(Path.Combine(mod.Root,"localizations"));
        if(!dir.Exists)return snapshot.Assets;
        return snapshot.Assets.Concat(Entries(mod,session,Files.WalkInfo(dir),token,snapshot.Assets.Count(r=>r.Member!=null)));
    }
    internal static IEnumerable<Resource> Entries(Mod mod,PackageSession session,IEnumerable<FileInfo> paths,CancellationToken token,int entries=0){
        foreach(var file in paths){
            token.ThrowIfCancellationRequested();
            string disk=file.FullName;
            string path=Files.Relative(mod.Root,disk);
            bool pat=path.IndexOf('/')<0&&path.EndsWith(".pat",StringComparison.OrdinalIgnoreCase);
            bool pak=IsPak(path)&&(path.StartsWith("resource/",StringComparison.OrdinalIgnoreCase)||
                path.StartsWith("localizations/",StringComparison.OrdinalIgnoreCase));
            if((file.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException(path);
            if(pat||pak){
                foreach(var entry in Members(disk,path,session,pat)){
                    if(++entries>500000)throw Failure(msg=>new InvalidDataException(msg),"包内文件数超限","Too many archive entries");
                    token.ThrowIfCancellationRequested();
                    yield return entry;
                }
            }else{
                yield return new Resource{Disk=disk,Path=path,Virtual=path,Size=file.Length,Key=ScriptKey(path),Rank=0};
            }
        }
    }
    public static Dictionary<string,Resource> Scripts(IEnumerable<Resource> files,PackageSession session){
        var map=new Dictionary<string,Resource>();
        foreach(var f in files){
            if(f.Key==null)continue;
            if(map.TryGetValue(f.Key,out var prev)){
                if(f.Rank<prev.Rank)continue;
                if(f.Rank==prev.Rank){
                    if(f.Disk==prev.Disk||f.Size!=prev.Size||!session.Read(prev).SequenceEqual(session.Read(f)))
                        throw Failure(msg=>new InvalidDataException(msg),"模组内部同路径优先级不明确：","Ambiguous within-mod path: ",prev.Origin+" / "+f.Origin);
                    continue;
                }
            }
            map[f.Key]=f;
        }
        return map;
    }
}
}
