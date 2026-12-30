using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using static GEM.Texts;

namespace GEM {
// Export one replacement mod. Native copies are either omitted (including
// inside PAK files) or explicitly marked as fallback-only in the manifest.
sealed class ExtensionExport {
    public readonly List<string> Converted=new List<string>(),Retained=new List<string>(),Skipped=new List<string>();
    public int Missions,Unchanged;
    bool keepNative;
    public string Destination;
    readonly Dictionary<string,string> rules=new Dictionary<string,string>();
    readonly HashSet<string> omit=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Mod mod;
    readonly string game;
    readonly CancellationToken cancel;
    readonly IProgress<string> progress;
    ExtensionExport(string game,Mod mod,IProgress<string> progress,CancellationToken cancel){
        this.game=game;this.mod=mod;this.progress=progress;this.cancel=cancel;
    }
    public string Summary=>T($"转换 {Converted.Count} 份脚本（含 {Missions} 份任务） · 原样保留 {Retained.Count} 份 · 省略相同副本 {Unchanged} 份 · 跳过 {Skipped.Count} 个文件",
        EnglishSummary);
    public string EnglishSummary=>$"Converted {Converted.Count} scripts ({Missions} missions) · Kept {Retained.Count} native · Omitted {Unchanged} identical copies · Skipped {Skipped.Count} files";
    static readonly HashSet<string> Excluded=new HashSet<string>(new[]{
        ".exe",".dll",".com",".bat",".cmd",".ps1",".vbs",".msi",".scr",".lnk",".url",".hta",".sys",".asi",".pif",".regedit",".jar",".js",".wsf"
    },StringComparer.OrdinalIgnoreCase);
    static bool OutsideGame(string name)=>Excluded.Contains(Path.GetExtension(name));
    static string Rel(string root,string disk)=>Files.Relative(root,disk).Replace('\\','/');
    static IEnumerable<FileInfo> SourceFiles(DirectoryInfo dir,bool top=true){
        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException(dir.FullName);
        foreach(var e in dir.EnumerateFileSystemInfos()){
            if((e.Attributes&FileAttributes.ReparsePoint)!=0)throw Failure(msg=>new IOException(msg),"不能导出链接：","Cannot export links: ",e.FullName);
            if(e is FileInfo file)yield return file;
            else if(e is DirectoryInfo sub&&!e.Name.Equals(".git",StringComparison.OrdinalIgnoreCase)&&
                !(top&&e.Name.Equals("tools",StringComparison.OrdinalIgnoreCase)))
                foreach(var item in SourceFiles(sub,false))yield return item;
        }
    }
    static string Stamp(FileInfo[] files)=>string.Join("\n",files.OrderBy(f=>f.FullName,StringComparer.Ordinal)
        .Select(f=>f.FullName+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks));
    static string Target(string root,string rel){
        string full=Path.GetFullPath(Path.Combine(root,rel));
        if(!full.StartsWith(root.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException(rel);
        return full;
    }
    void Plan(StockIndex index,Dictionary<string,Resource> layer,List<Resource> assets,Core core,PackageSession packages){
        int n=0,steps=0,missionRules=0;
        long total=0,nativeBytes=0;
        var repeated=assets.Where(f=>f.Key!=null).GroupBy(f=>f.Key).Where(g=>g.Count()>1).Select(g=>g.Key);
        var duplicates=new HashSet<string>(repeated);
        foreach(var kv in layer.OrderBy(p=>p.Key,StringComparer.Ordinal)){
            cancel.ThrowIfCancellationRequested();
            var key=kv.Key;var file=kv.Value;
            if(++n%25==1)progress?.Report(T("比对原版","Comparing stock")+$"   {n} / {layer.Count}   "+key);
            if(file.Rank>0||duplicates.Contains(key)||file.Size>8388608||
               !index.Find(key,out var stock)||stock.Size>8388608||
               !(Files.Script(key)||MissionMerge.Target(key))){
                Retained.Add(key);continue;
            }
            var original=packages.Read(stock);
            var edited=packages.Read(file);
            bool mission=MissionMerge.Target(key);
            string patch=edited.SequenceEqual(original)?"":mission?
                MissionMerge.ExportRule(key,original,edited,layer):core.Delta(key,original,edited);
            if(patch==null){Retained.Add(key);continue;}
            if(patch!=""){
                int bytes=Encoding.UTF8.GetByteCount(patch);
                int count=patch.Count(c=>c=='{');
                if(total+bytes>1024*1024||steps+count>7500||mission&&missionRules+count/2>1900||
                    !mission&&(nativeBytes+file.Size>56L*1048576||rules.Count-Missions>=960)){
                    Retained.Add(key);continue;
                }
                if(mission){Missions++;missionRules+=count/2;}
                else nativeBytes+=file.Size;
                steps+=count;total+=bytes;
                rules.Add(key,patch);Converted.Add(key);
            }else Unchanged++;
            if(!keepNative||patch=="")omit.Add(key);
        }
    }
    void Copy(Stream input,Stream output){
        var buffer=new byte[81920];
        int size;
        while((size=input.Read(buffer,0,buffer.Length))!=0){
            cancel.ThrowIfCancellationRequested();
            output.Write(buffer,0,size);
        }
    }
    static FileStream Create(string file){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        return new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    }
    void Materialize(string root,FileInfo[] files,List<Resource> assets,PackageSession packages){
        var remove=assets.Where(r=>r.Member!=null&&(omit.Contains(r.Key)||OutsideGame(r.Member)))
            .GroupBy(r=>r.Disk).ToDictionary(g=>g.Key,g=>new HashSet<string>(g.Select(r=>r.Member)));
        var loose=new HashSet<string>(assets.Where(r=>r.Member==null&&omit.Contains(r.Key)).Select(r=>r.Disk));
        foreach(var f in assets.Where(e=>e.Member!=null&&OutsideGame(e.Member)))Skipped.Add(f.Origin);
        int n=0;
        foreach(var f in files){
            cancel.ThrowIfCancellationRequested();
            string path=Rel(mod.Root,f.FullName);
            if(++n%100==1)progress?.Report(T("打包资源","Copying assets")+$"   {n} / {files.Length}");
            if(loose.Contains(f.FullName))continue;
            if(OutsideGame(path)){Skipped.Add(path);continue;}
            if(path.Equals("gem-export.txt",StringComparison.OrdinalIgnoreCase))throw new IOException("gem-export.txt");
            string dest=Target(root,path);
            if(!remove.TryGetValue(f.FullName,out var skip)){
                using var input=f.OpenRead();
                using var output=Create(dest);
                Copy(input,output);
            }else{
                if(f.Extension.Equals(".pat",StringComparison.OrdinalIgnoreCase))throw Failure(msg=>new IOException(msg),"无法安全改写 PAT：","Cannot safely rewrite PAT: ",path);
                var archive=packages.Archive(f.FullName);
                if(!archive.Entries.Any(e=>!skip.Contains(e.FullName)&&e.Name!=""))continue;
                using var output=Create(dest);
                using var zip=new ZipArchive(output,ZipArchiveMode.Create);
                foreach(var member in archive.Entries){
                    if(skip.Contains(member.FullName)||member.Name=="")continue;
                    var next=zip.CreateEntry(member.FullName,CompressionLevel.Fastest);
                    next.LastWriteTime=member.LastWriteTime;
                    using var stream=member.Open();
                    using var to=next.Open();
                    Copy(stream,to);
                }
            }
        }
        foreach(var key in Converted){
            cancel.ThrowIfCancellationRequested();
            using var writer=new StreamWriter(Create(Target(root,Packages.RuleFile(key))),Files.Utf);
            writer.Write(rules[key]);
        }
        if(keepNative){
            using var writer=new StreamWriter(Create(Target(root,Packages.Manifest)),Files.Utf);
            writer.Write("{extension\n    {prefer_extension}\n}\n");
        }
    }
    void Verify(string stage,Dictionary<string,Resource> layer,PackageSession packages,Core core){
        progress?.Report(T("重新编译并核对导出结果…","Recompiling and verifying output…"));
        var generated=new Mod{Root=stage,Id="local/export_test",Name=mod.Name,HasManifest=true};
        var review=Review.Run(game,new[]{generated},true,token:cancel);
        if(review.Native||review.Patch.Count!=rules.Count)
            throw Failure(msg=>new InvalidDataException(msg),"回读时输出数量不匹配。","Unexpected output count on verification."," "+string.Join(" ",review.Warnings));
        foreach(string key in Converted){
            cancel.ThrowIfCancellationRequested();
            if(review.Layers[0].ContainsKey(key)!=keepNative||!review.Patch.TryGetValue(key,out var result))throw new InvalidDataException(key);
            var edited=packages.Read(layer[key]);
            if(keepNative&&(!review.Paths[key].NativeCopies.Contains(0)||!edited.SequenceEqual(packages.Read(review.Layers[0][key]))))
                throw Failure(msg=>new InvalidDataException(msg),"原生兼容副本校验失败：","Native fallback verification failed: ",key);
            if(!(MissionMerge.IsMi(key)?MissionMerge.SameMission(key,edited,result):core.Equivalent(edited,result)))
                throw Failure(msg=>new InvalidDataException(msg),"回读与原模组不符：","Round-trip mismatch: ",key);
        }
        foreach(var key in Retained)
            if(!review.Layers[0].TryGetValue(key,out var src)||src.Size!=layer[key].Size)throw new InvalidDataException(key);
    }
    void Zip(string root,string file){
        progress?.Report(T("写入 ZIP…","Writing ZIP…"));
        using var output=Create(file);
        using var zip=new ZipArchive(output,ZipArchiveMode.Create);
        foreach(var src in SourceFiles(new DirectoryInfo(root))){
            cancel.ThrowIfCancellationRequested();
            using var input=src.OpenRead();
            using var target=zip.CreateEntry(Rel(root,src.FullName),CompressionLevel.Fastest).Open();
            Copy(input,target);
        }
    }
    void Build(string stage){
        if(Directory.Exists(Path.Combine(mod.Root,"tools")))Skipped.Add("tools/");
        var files=SourceFiles(new DirectoryInfo(mod.Root)).ToArray();
        if(!files.Any(f=>Rel(mod.Root,f.FullName).Equals("mod.info",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("mod.info");
        if(files.Any(f=>Packages.IsRule(Rel(mod.Root,f.FullName))))
            throw Failure(msg=>new InvalidDataException(msg),"已是扩展模组，无需转换。","This mod already contains extension scripts.");
        string before=Stamp(files);
        using var packages=new PackageSession();
        using var core=new Core();
        var assets=Packages.Entries(mod,packages,files,cancel).ToList();
        var layer=Packages.Scripts(assets,packages);
        Plan(StockIndex.Get(game,cancel),layer,assets,core,packages);
        if(rules.Count==0)throw Failure(msg=>new InvalidDataException(msg),
            "没有可安全转换的差异。只有新增资源、与原版相同或无法可靠定位的脚本时，不生成空扩展包。",
            "No safely convertible changes. New, identical or ambiguous scripts alone do not produce an extension package.");
        Materialize(stage,files,assets,packages);
        Verify(stage,layer,packages,core);
        if(Stamp(SourceFiles(new DirectoryInfo(mod.Root)).ToArray())!=before)
            throw Failure(msg=>new IOException(msg),"导出期间源文件已变动，请重试。","Source changed during export. Try again.");
        var report=new[]{"GEM Manager "+typeof(ExtensionExport).Assembly.GetName().Version.ToString(3)+" · "+mod.Id,EnglishSummary,
            keepNative?"Native fallback copies included. Extensions take priority with merging on.":
            "Enable this copy instead of the source, turn on Build merge patch and apply.",
            "\n[EXT]"} .Concat(Converted.Select(Packages.RuleFile)).Concat(new[]{"\n[Native]"}).Concat(Retained)
            .Concat(new[]{"\n[Skipped]"}).Concat(Skipped);
        using var writer=new StreamWriter(Create(Target(stage,"gem-export.txt")),Files.Utf);
        foreach(var line in report)writer.WriteLine(line);
    }
    public static ExtensionExport Run(string game,Mod mod,string destination,bool zip,IProgress<string> progress=null,CancellationToken cancel=default,bool keepNative=false){
        if(mod.Root==null||mod.Issue!=""||mod.Patch||mod.HasManifest)throw new InvalidDataException(mod.Name);
        string dest=Path.GetFullPath(destination),parent=Path.GetDirectoryName(dest);
        if(string.IsNullOrEmpty(parent)||!Directory.Exists(parent)||Directory.Exists(dest)||File.Exists(dest))
            throw Failure(msg=>new IOException(msg),"请选择一个尚不存在的名称：","Choose a new output name: ",dest);
        if(zip&&!dest.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(".zip");
        if(!zip)Files.Token("local/"+Path.GetFileName(dest));
        var source=Path.GetFullPath(mod.Root).TrimEnd('\\','/');
        for(var d=new DirectoryInfo(parent);d!=null;d=d.Parent){
            Files.Check(d.FullName);
            if(d.FullName.Equals(source,StringComparison.OrdinalIgnoreCase)||File.Exists(Path.Combine(d.FullName,"mod.info")))
                throw Failure(msg=>new IOException(msg),"请保存到模组目录以外。","Do not export inside a mod.");
        }
        var job=new ExtensionExport(game,mod,progress,cancel){Destination=dest,keepNative=keepNative};
        cancel.ThrowIfCancellationRequested();
        var temp=Target(parent,".gem-"+Guid.NewGuid().ToString("N").Substring(0,16));
        if(Directory.Exists(temp))throw new IOException(temp);
        Directory.CreateDirectory(temp);
        try{
            var stage=Target(temp,"m");
            Directory.CreateDirectory(stage);
            job.Build(stage);
            if(zip){
                var archive=Target(temp,"output.zip");
                job.Zip(stage,archive);
                cancel.ThrowIfCancellationRequested();
                File.Move(archive,dest);
            }else{
                cancel.ThrowIfCancellationRequested();
                Directory.Move(stage,dest);
            }
            return job;
        }finally{
            // Only clean this invocation's private staging directory.
            try{
                if(Directory.Exists(temp)&&Path.GetDirectoryName(temp).Equals(parent,StringComparison.OrdinalIgnoreCase)){
                    Files.Check(temp);
                    Directory.Delete(temp,true);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
}
