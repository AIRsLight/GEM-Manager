using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using static GEM.Texts;
namespace GEM {
class Entry {
    public string Key;
    public string Explanation,MacroNotes;
    public string MissionNote;
    public string ConflictSite=>MacroNotes==null?"":" · "+MacroNotes.Split('\n')[0]+(MacroNotes.Contains("\n")?" …":"");
    public List<int> Providers=new List<int>();
    public readonly HashSet<int> NativeCopies=new HashSet<int>();
    public IEnumerable<int> ActiveProviders=>Providers.Where(i=>!NativeCopies.Contains(i));
    public int[] Extensions=Array.Empty<int>();
    public IEnumerable<int> AllSources=>ActiveProviders.Union(Extensions).OrderBy(i=>i);
    // Count an extension once, never the copy it masks (even if its condition was false).
    public int SourceCount=>Extensions.Length==0?Providers.Count-NativeCopies.Count:AllSources.Count();
    public bool Conflict=>SourceCount>1;
    public bool Identical=>Providers.Count>1&&NativeCopies.Count==0&&!Different;
    public bool Keep=>!Merged&&(Identical||!Conflict&&!Forced);
    public static string FailedLabel=>T("合并失败","Merge failed");
    public static string FailedTip=>T("无法合并冲突文件，保留优先级最高版本","Unable to merge conflicting files. The highest-priority version is kept.");
    public bool MergeFailed;
    public string Resolution=>Keep?T("保留","Keep"):Forced?T("强制覆盖","Forced override"):MergeFailed?FailedLabel:
        Merged?(Partial?T("部分合并","Partial merge"):T("合并","Merge")):T("覆盖","Override");
    public HashSet<int> Lost=new HashSet<int>();
    public int Last=>Providers.Last();
    public bool Merged,Partial,Fallback,Compared,NewInPatch,Forced;
    public string PatchStatus=>NewInPatch?T("新增文件","New file"):T("直接覆盖","Direct override");
    public string PatchExplanation=>NewInPatch
        ?T("新增文件：原版和前面的模组都没有这个路径。","New file: neither the base game nor an earlier mod supplies this path.")
        :T("直接覆盖：游戏最后加载补丁，使用这份完整文件替代同路径的原版或模组文件。","Direct override: the game loads this patch last, replacing the entire file at this path.");
    public bool Different=>Lost.Count!=0;
    public string Decision=>Forced?T("强制覆盖","Forced override"):Merged?(Partial?T("部分合并","Partial merge"):T("生成合并","Merged")):MergeFailed?FailedLabel:Partial?T("冲突覆盖","Conflict override"):Providers.Count==1?T("原文件","Original"):Different?T("覆盖","Override"):T("相同副本","Identical");
}
partial class Review {
    public StockIndex Stock;
    public readonly HashSet<string> Forced=new HashSet<string>();
    public Mod[] Mods;
    public Dictionary<string,Entry> Paths=new Dictionary<string,Entry>();
    public Dictionary<string,byte[]> Patch=new Dictionary<string,byte[]>();
    public List<Dictionary<string,Resource>> Layers=new List<Dictionary<string,Resource>>();
    public ModInventory[] Inventories;
    public readonly Dictionary<int,(int hit,int skipped)> Conditions=new Dictionary<int,(int,int)>();
    public readonly List<(int layer,string pattern)> MissionFallbacks=new List<(int,string)>();
    public readonly HashSet<int> Unchecked=new HashSet<int>();
    public readonly List<Finding> MissionFindings=new List<Finding>();
    public int[] Lost,Won,Total,Combined,FinalLost,FinalWon,Conflicts;
    public bool Native;
    public int Fallback;
    public string[] Warnings;
    string branch;
    public string Chain(Entry e){
        var sources=e.AllSources.Select(i=>Mods[i].Name+(e.Extensions.Contains(i)?T(" [扩展]"," [EXT]"):""));
        return string.Join("  →  ",sources.DefaultIfEmpty(T("游戏原版","Base game")))+(e.Merged?"  →  "+T("合并补丁","Merge patch"):"");
    }
    public byte[] Source(Entry e,int i)=>Layers[i][e.Key].Read();
    public string ExtensionSource(int layer,string target){
        if(MissionMerge.IsMi(target)&&Layers[layer].ContainsKey("extensions/"+target))return "extensions/"+target;
        string linked=Packages.RuleFile(target);
        return Layers[layer].ContainsKey(linked)?linked:Packages.Manifest;
    }
    public byte[] Final(Entry e)=>e.Merged?Patch[e.Key]:Source(e,e.Last);
    public string Explain(Entry e){
        if(e.Identical&&!e.Merged)return T("同路径文件内容一致，全部保留，无需合并。","All copies have identical contents. Keep them all; no merge is needed.")+
            (e.Forced?T(" 此路径已设置强制覆盖。"," Forced override is set for this path."):"");
        if(e.Keep)return T("只有一个来源，保留原文件。","Only one source. Keep the original file.");
        if(e.Forced)return T("强制覆盖：跳过此路径的合并和扩展，直接使用最高优先级的完整文件。来源：","Forced override: skip merging and extensions for this path. Use the highest-priority file from ")+Mods[e.Last].Name;
        string Names(IEnumerable<int> ids)=>string.Join(T("、",", "),ids.Distinct().OrderBy(i=>i).Select(i=>Mods[i].Name));
        if(e.Merged&&e.Extensions.Length>0){
            string names=Names(e.Extensions);
            return T($"已使用来自 {names} 的扩展脚本进行合并",$"Merged using extension scripts from {names}.");
        }
        if(e.MergeFailed)return Entry.FailedTip;
        if(e.NativeCopies.Count!=0&&!e.Conflict)return "";
        return ExplainResult(e);
    }
    string ExplainResult(Entry e){
        if(e.MissionNote!=null)return e.MissionNote;
        if(e.Merged){
            string rule="";
            if(e.Key=="set/registry/unit.reg")
                rule=T("按单位名合并。混合表保留外部引用和成组的重名行。","Merged by unit ID. Mixed tables retain includes and repeated row groups.");
            else if(e.Key=="set/breed/presets/perks/specialties.inc"||e.Key=="set/breed/presets/perks/skills.inc")
                rule=T("按宏名和字段合并，缺失的原版字段视为删除。","Merged by definition and field. Missing stock fields count as deletions.");
            else if(e.Key=="set/interaction_entity/entity.set")
                rule=T("按引用与相邻位置合并，保留高优先级顺序。","Merged includes at their anchors, respecting higher-priority order.");
            else rule=T("合并独立的 GEM 节点；冲突字段或不可拆分的块按修改优先级选择。","Merged independent GEM nodes; competing edits to fields or indivisible blocks use mod priority.");
            if(e.Partial)rule=T("部分合并：存在竞争修改，冲突字段或整个逻辑块采用较高优先级的修改。请查看最终内容。","Partial merge: competing edits use the higher-priority field or entire logic block. Inspect the final text.");
            return (rule+e.ConflictSite+" "+T("已生成合并预览，应用后使用末位补丁。","Merged preview ready. Apply to use the patch loaded last.")).Trim();
        }
        if(!e.Different)return View.Tip(e.Decision);
        if(e.Partial)return T("存在竞争修改，按优先级取舍后结果与末位文件一致。最终来源：","Conflicting edits resolve to the last file. Final provider: ")+Mods[e.Last].Name+e.ConflictSite;
        string reason=Native?T("本轮按原生规则处理。","Native mode is active."):e.Explanation??
            T("比较后结果与末位文件相同，不需要额外补丁。","The result matches the last file. No extra patch is required.");
        return reason+"  "+T("最终来源：","Final provider: ")+Mods[e.Last].Name;
    }
    public string Reason(Mod m){
        switch(m.Issue){
            case "missing resources":return T("缺少资源","No resources");
            case "missing":return T("未找到","Missing");
            case "unreadable":return T("无法读取","Unreadable");
            default:return "";
        }
    }
    public static Review Run(string game,Mod[] mods,bool merge,Dependencies requirements=null,System.Threading.CancellationToken token=default,IEnumerable<string> overrides=null){
        using var packages=new PackageSession();
        int n=mods.Length;
        var r=new Review{Mods=mods,Lost=new int[n],Won=new int[n],Total=new int[n],Combined=new int[n],Native=!merge||mods.Any(m=>m.Issue!="")};
        r.branch=mods.Select(m=>m.Compatibility?.Game.Branch).FirstOrDefault(b=>b!=null)??GameBuild.Read(game).Branch;
        r.FinalLost=new int[n];r.FinalWon=new int[n];
        r.Conflicts=new int[n];
        r.Inventories=new ModInventory[n];
        var alerts=new List<string>();
        if(requirements==null)requirements=Dependencies.Check(mods,mods);
        alerts.AddRange(requirements.Items.Where(f=>f.Level!=Severity.Ok).Select(f=>f.Owner+" · "+f.Message));
        for(int i=0;i<n;i++){
            token.ThrowIfCancellationRequested();
            Mod m=mods[i];
            if(m.Issue!="")alerts.Add(m.Name+" · "+r.Reason(m));
            var layer=new Dictionary<string,Resource>();
            if(m.Issue==""){
                try{
                    r.Inventories[i]=ModInventory.Get(m,packages,token);
                    layer=r.Inventories[i].Scripts;
                }catch(Exception ex) when(ex is InvalidDataException||ex is IOException||ex is UnauthorizedAccessException||ex is NotSupportedException){
                    r.Native=true;r.Unchecked.Add(i);
                    alerts.Add(m.Name+" · "+T("未完整审查，已停用合并：","Incomplete review, merging disabled: ")+ex.Message);
                }
            }
            r.Layers.Add(layer);
            foreach(string key in layer.Keys.Where(k=>Files.Script(k)||MissionMerge.IsMi(k)&&!k.StartsWith("extensions/",StringComparison.Ordinal))){
                if(!r.Paths.TryGetValue(key,out var e))r.Paths[key]=e=new Entry{Key=key};
                e.Providers.Add(i);
                r.Total[i]++;
            }
        }
        if(r.Native&&mods.Any(m=>m.HasManifest))alerts.Add(T("原生模式：扩展脚本不生效。","Native mode: extension scripts are inactive."));
        // A dormant rule must never suppress an extension-only target with no native provider.
        if(!r.Native&&overrides!=null)foreach(var key in overrides)
            if(r.Paths.TryGetValue(key,out var entry)){entry.Forced=true;r.Forced.Add(key);}
        r.Warnings=alerts.ToArray();
        using var engine=new Core();
        token.ThrowIfCancellationRequested();
        if(!r.Native&&n>0)r.Patch=engine.Merge(game,r,packages,out r.Fallback,token);
        if(r.Native&&r.Paths.Count>0)r.Stock=StockIndex.ForMarkers(game,token);
        MissionMerge.Run(game,r,packages,engine,token);
        foreach(var key in r.Patch.Keys){
            if(r.Forced.Contains(key))throw new InvalidDataException("Unexpected output for forced override: "+key);
            if(!r.Paths.TryGetValue(key,out var e))r.Paths[key]=e=new Entry{Key=key};
            e.Merged=true;
            e.NewInPatch=e.Providers.Count==0&&!engine.HasStockFile(key);
            if(!MissionMerge.IsMi(key))e.Extensions=engine.Contributors(key);
            if(e.Extensions.Length>0&&!MissionMerge.IsMi(key)){
                e.Partial=engine.Rule(key)==1;
                if(e.Partial)e.MacroNotes=engine.MacroNotes(key);
            }
            foreach(int i in e.ActiveProviders.Union(e.Extensions))r.Combined[i]++;
        }
        foreach(var e in r.Paths.Values.Where(x=>x.Conflict)){
            if(e.Providers.Count<2)continue;
            token.ThrowIfCancellationRequested();
            byte[] winner=null;
            if(!e.Compared&&e.Providers.Count-e.NativeCopies.Count>1){
                int last=e.ActiveProviders.Last();
                winner=packages.Read(r.Layers[last][e.Key]);
                foreach(int i in e.ActiveProviders.Where(i=>i!=last))
                    if(!winner.SequenceEqual(packages.Read(r.Layers[i][e.Key])))e.Lost.Add(i);
            }
            if(e.Identical&&!e.Merged)foreach(int i in e.Providers)r.Conflicts[i]++;
            foreach(int i in e.Lost)r.Lost[i]++;
            if(e.Different)r.Won[e.ActiveProviders.Last()]++;
            if(e.Different&&!r.Native&&!e.Forced&&!MissionMerge.IsMi(e.Key)){
                var rule=engine.Rule(e.Key);
                e.Partial=rule==1;e.Fallback=rule==2;
                if(e.Partial)e.MacroNotes=engine.MacroNotes(e.Key);
            }
            if(e.Different&&!e.Merged){
                r.FinalWon[e.Last]++;
                foreach(int i in e.Lost)r.FinalLost[i]++;
                if(e.Forced||r.Native)continue;
                // No output is also the normal result when the merge already
                // matches the last input. Only mark paths we couldn't merge.
                e.MergeFailed=e.Fallback||!engine.HasStockFile(e.Key)||
                    (MissionMerge.IsMi(e.Key)&&!MissionMerge.Target(e.Key));
                if(!e.MergeFailed&&!MissionMerge.IsMi(e.Key))e.Explanation=engine.Explain(e,mods,winner);
            }
        }
        return r;
    }
    static string Manifest(IEnumerable<KeyValuePair<string,string>> hashes)=>"{\n"+string.Join(",\n",hashes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>"  \""+p.Key+"\": \""+p.Value+"\""))+"\n}";
    public string Marker=>Manifest(Patch.Select(p=>new KeyValuePair<string,string>(p.Key,Files.Hash(p.Value))));
    // Retain the original 1.069 patch IDs; never reuse those files for another release.
    static string NameFor(string branch,string marker){
        string key=branch=="1.069"?marker:branch+"\n"+marker;
        return "gem_patch_"+new string(Files.Hash(Files.Bytes(key)).Substring(0,12).Select(c=>c<='9'?(char)('g'+c-'0'):c).ToArray());
    }
    public string PatchName=>NameFor(branch,Marker);
    static byte[] PatchInfo(string name,string release,bool english){
        const string zh="由 GEM Manager 自动生成的脚本合并补丁。请将本补丁放在模组加载顺序的最后。";
        const string en="GEM Manager - generated script patch. Load last.";
        return Files.Bytes("{mod\n\t{name \""+name+"\"}\n\t{desc \""+(english?en:zh)+"\"}\n\t{minGameVersion \""+release+"\"}\n\t{maxGameVersion \""+release+"\"}\n}\n");
    }
    public string Install(string game){
        if(Native||Patch.Count==0)throw new InvalidOperationException();
        string mods=Path.Combine(game,"mods"),name=PatchName,dir=Path.Combine(mods,name);
        Files.Check(mods);
        var data=Patch.ToDictionary(k=>"resource/"+k.Key,k=>k.Value);
        data["gem-patch.json"]=Files.Bytes(Marker);
        var release=branch??"any";
        data["mod.info"]=PatchInfo(name,release,English);
        if(Directory.Exists(dir)){
            Files.Check(dir);
            var current=Files.Walk(dir).ToDictionary(f=>Files.Relative(dir,f));
            if(current.Count!=data.Count||!current.TryGetValue("mod.info",out var infoPath)||
               data.Any(p=>p.Key!="mod.info"&&(!current.TryGetValue(p.Key,out var f)||!Files.Read(f).SequenceEqual(p.Value))))
                throw Failure(msg=>new IOException(msg),"现有补丁已被修改，未覆盖：","Existing patch modified: ",dir);
            // Only migrate an exact manager-generated descriptor, including the legacy English one.
            var previous=Files.Read(infoPath);
            if(!previous.SequenceEqual(data["mod.info"])){
                if(!previous.SequenceEqual(PatchInfo(name,release,!English)))
                    throw Failure(msg=>new IOException(msg),"现有补丁已被修改，未覆盖：","Existing patch modified: ",infoPath);
                Files.Replace(infoPath,data["mod.info"],null,previous);
            }
        }else{
            string staging=Path.Combine(mods,".gem-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            foreach(var p in data){
                string target=Path.Combine(staging,p.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using(var f=new FileStream(target,FileMode.CreateNew,FileAccess.Write))f.Write(p.Value,0,p.Value.Length);
            }
            Directory.Move(staging,dir);
        }
        return "local/"+name;
    }
    public Profile Apply(string game,Profile before){
        Profile.EnsureClosed();
        if(!before.Raw.SequenceEqual(Files.Read(before.PathName)))throw Failure(msg=>new IOException(msg),"配置已改变，请重读。","Reload the changed profile.");
        var fresh=Files.Catalog(game);
        if(fresh.Build.Branch!=branch)throw Failure(msg=>new IOException(msg),"游戏版本已变化，请重新审查。","Game version changed. Rescan first.");
        var ids=Mods.Select(m=>m.Id).ToList();
        var selected=ids.Select(id=>fresh[id]).ToArray();
        var now=Run(game,selected,!Native,Dependencies.Check(selected,fresh.Values.ToArray()),overrides:Forced);
        if(now.Marker!=Marker||now.Native!=Native||now.Fallback!=Fallback||!now.Warnings.SequenceEqual(Warnings))throw Failure(msg=>new IOException(msg),"来源已变化，请重新审查。","Sources changed. Rescan.");
        if(Patch.Count>0)ids.Add(Install(game));
        return before.Save(ids);
    }
}
}
