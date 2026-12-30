using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using static GEM.Texts;

namespace GEM {
// Stable resource snapshot. Lazily memoize audit metadata, never open handles or raw file bytes.
sealed class StockIndex {
    internal Audit.StockMap AuditMap;
    static readonly object gate=new object();
    static StockIndex cached;
    readonly string stamp;
    readonly Dictionary<string,Resource> sources=new Dictionary<string,Resource>(StringComparer.Ordinal);
    readonly HashSet<string> ambiguous=new HashSet<string>(StringComparer.Ordinal);
    public int PackagesIndexed {get;private set;}
    public int Count=>sources.Count;
    string[] scripts;
    public string[] ScriptNames(CancellationToken token){
        var cachedNames=Volatile.Read(ref scripts);
        if(cachedNames!=null)return cachedNames;
        var names=new List<string>();
        foreach(var item in Resources()){
            token.ThrowIfCancellationRequested();
            if(Files.Script(item.Key))names.Add(item.Key);
        }
        var built=names.ToArray();
        return Interlocked.CompareExchange(ref scripts,built,null)??built;
    }
    public IEnumerable<string> Names=>sources.Keys;
    public bool Ambiguous(string key)=>ambiguous.Contains("resource/"+key);
    public bool Contains(string key)=>sources.ContainsKey("resource/"+key);
    public bool AddedByMod(string virtualPath){
        if(string.IsNullOrEmpty(virtualPath)||Count==0)return false;
        string path=virtualPath.Replace('\\','/').ToLowerInvariant();
        return (path.StartsWith("resource/",StringComparison.Ordinal)||path.StartsWith("localizations/",StringComparison.Ordinal))
            &&!sources.ContainsKey(path);
    }
    // Missing metadata must not block native-only review or inspection.
    public static StockIndex ForMarkers(string game,CancellationToken cancel=default){
        if(string.IsNullOrEmpty(game))return null;
        try{return Get(game,cancel);}
        catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is NotSupportedException){return null;}
    }
    public bool Find(string key,out Resource source){
        source=null;
        return !Ambiguous(key)&&sources.TryGetValue("resource/"+key,out source);
    }
    void Record(string name,Resource source){
        if(sources.Count>=2000000)throw Failure(msg=>new InvalidDataException(msg),"原版索引超过限制","Stock index limit exceeded");
        if(sources.TryGetValue(name,out var prev)){
            if(prev.Member==null&&source.Member!=null)return;
            if(prev.Member!=null&&source.Member==null)ambiguous.Remove(name);
            else ambiguous.Add(name);
        }
        sources[name]=source;
    }
    static string Fingerprint(IEnumerable<FileInfo> entries)=>string.Join("\n",entries.Select(f=>f.FullName+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks));
    public static StockIndex Get(string game,CancellationToken cancel=default){
        var root=Path.GetFullPath(game).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        lock(gate){
            cancel.ThrowIfCancellationRequested();
            var files=new[]{"resource","localizations"}.Select(dir=>new DirectoryInfo(Path.Combine(root,dir)))
                .Where(dir=>dir.Exists).SelectMany(Files.WalkInfo).OrderBy(f=>f.FullName,StringComparer.Ordinal).ToArray();
            string id=root+"\n"+Fingerprint(files);
            if(cached==null||id!=cached.stamp)cached=new StockIndex(root,files,id,cancel);
            return cached;
        }
    }
    StockIndex(string root,FileInfo[] files,string id,CancellationToken cancel){
        stamp=id;
        foreach(var f in files){
            cancel.ThrowIfCancellationRequested();
            string rel=Files.Relative(root,f.FullName).ToLowerInvariant();
            if(!Packages.IsPak(rel)){
                Record(rel,new Resource{Disk=f.FullName,Path=rel,Size=f.Length});
                continue;
            }
            string prefix=rel.Substring(0,rel.LastIndexOf('/')+1);
            using var session=new PackageSession();
            var entries=session.Archive(f.FullName).Entries;
            if(entries.Count>500000)throw new InvalidDataException(rel+": too many entries");
            int n=0;
            foreach(var e in entries){
                if(++n%1024==0)cancel.ThrowIfCancellationRequested();
                if(e.Name.Length==0)continue;
                string name=e.FullName.Replace('\\','/');
                if(name.Length>2048||name.IndexOfAny(new[]{':','\0','\r','\n'})>=0||
                    name.Split('/').Any(s=>s==""||s=="."||s==".."))throw new InvalidDataException(rel+": "+name);
                Record(prefix+name.ToLowerInvariant(),new Resource{Disk=f.FullName,Package=rel,Member=e.FullName,Size=e.Length});
            }
            PackagesIndexed++;
        }
        foreach(var file in files)file.Refresh();
        if(root+"\n"+Fingerprint(files)!=stamp)throw Failure(msg=>new IOException(msg),"原版资源已变化，请重新扫描。","Game resources changed. Rescan.");
    }
    public IEnumerable<KeyValuePair<string,Resource>> Resources(){
        foreach(var p in sources)
            if(p.Key.StartsWith("resource/",StringComparison.Ordinal))
                yield return new KeyValuePair<string,Resource>(p.Key.Substring(9),p.Value);
    }
}
}
