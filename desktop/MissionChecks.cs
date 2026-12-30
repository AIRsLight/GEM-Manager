using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static GEM.Texts;
namespace GEM {
sealed partial class MissionMerge {
    sealed class Warning {
        public string Key,Text;
        public SortedSet<int> Owners=new SortedSet<int>();
        public int Count;
    }
    readonly Dictionary<string,Warning> warnings=new Dictionary<string,Warning>();
    void Warn(string key,string code,string message,IEnumerable<int> owners){
        if(!warnings.TryGetValue(code,out var w))warnings[code]=w=new Warning{Key=key,Text=message};
        w.Count++;w.Owners.UnionWith(owners);
    }
    void Report(Entry e,string code,string message)=>Warn(e.Key,code+":"+string.Join(",",e.AllSources),message,e.AllSources);
    void Finish(){
        foreach(var w in warnings.Values){
            review.MissionFindings.Add(new Finding{
                Group=T("任务兼容性","Mission compatibility"),Level=Severity.Warning,Path=w.Key,
                Owner=T("涉及任务：","Missions: ")+w.Count,RelatedMods=w.Owners.Select(i=>review.Mods[i].Id).ToArray(),
                Message=w.Text+"\n"+string.Join(" · ",w.Owners.Select(i=>review.Mods[i].Name))
            });
        }
    }
    sealed class Symbols {
        public readonly HashSet<string> Names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<int> Mods=new HashSet<int>();
        public readonly HashSet<string> Includes=new HashSet<string>();
    }
    readonly Dictionary<string,Symbols> cache=new Dictionary<string,Symbols>();
    readonly Dictionary<string,string> comparisons=new Dictionary<string,string>();
    Symbols Import(string key,string scope,HashSet<string> active){
        if(active.Count>=32||!active.Add(key))throw new InvalidDataException("recursive include: "+key);
        string id=scope+"|"+key;
        try{
            if(cache.TryGetValue(id,out var old))return old;
            if(cache.Count>=512)throw new InvalidDataException("mission dependency limit");
            var result=new Symbols();
            byte[] data;
            int owner=-1;
            if(!Target(key)&&review.Patch.TryGetValue(key,out var fragment)){
                data=fragment;owner=review.Paths[key].Extensions.Single();result.Mods.Add(owner);
            }else if(review.Paths.TryGetValue(key,out var source)){
                data=Read(review.Layers[source.Last][key]);result.Mods.Add(source.Last);
            }else if(stock.Find(key,out var file))data=Read(file);
            else throw new InvalidDataException("missing include: "+key);
            void Collect(List<Block> blocks,string parent){
                foreach(var b in blocks){
                    if(b.Rows!=null)Collect(b.Rows,b.Id);
                    else if(IsMi(b.Include)){
                        if(Target(b.Include))throw new InvalidDataException("mission imported as fragment: "+b.Include);
                        if(owner>=0&&b.Include.StartsWith("map/",StringComparison.Ordinal)&&
                            review.Layers[owner].TryGetValue("extensions/"+b.Include,out var child))
                            StageFragment(owner,b.Include,child);
                        var nested=Import(b.Include,parent,active);
                        result.Includes.Add(b.Include);
                        result.Includes.UnionWith(nested.Includes);
                        result.Mods.UnionWith(nested.Mods);
                        result.Names.UnionWith(nested.Names);
                    }else if(b.Id!=null&&(b.Id.StartsWith("entity:")||b.Id.StartsWith("event:")||
                        b.Id.StartsWith("triggers:")||b.Id.StartsWith("reinforcements:")))result.Names.Add(b.Id);
                }
            }
            var blocks=new Parser(key,Decode(data)).Fragment(scope);
            if(blocks.Count==0||blocks.Any(b=>b.Head.Equals(Root,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("expected a mission fragment: "+key);
            Collect(blocks,scope);
            cache[id]=result;
            return result;
        }finally{active.Remove(key);}
    }
    void InspectImports(string target,string[] names){
        var sets=new List<(string path,Symbols symbols)>();
        foreach(var path in names){
            var symbols=Import(path,Root,new HashSet<string>());
            if(names.Any(symbols.Includes.Contains))throw new InvalidDataException("nested duplicate import: "+path);
            foreach(var other in sets){
                if(!symbols.Mods.Except(other.symbols.Mods).Any()&&!other.symbols.Mods.Except(symbols.Mods).Any())continue;
                string code=other.path+"|"+path;
                if(!comparisons.TryGetValue(code,out var note)){
                    var overlaps=symbols.Names.Where(other.symbols.Names.Contains)
                        .GroupBy(s=>s.Substring(0,s.IndexOf(':'))).OrderBy(g=>g.Key,StringComparer.Ordinal)
                        .Select(g=>g.Key+" × "+g.Count()+" ("+string.Join(", ",g.Take(2).Select(v=>v.Substring(v.IndexOf(':')+1)))+")");
                    note=string.Join("; ",overlaps);
                    comparisons[code]=note;
                }
                if(note!="")Warn(target,code,T("导入中有重名标识，未自动改号。请核对：","Overlapping identifiers, not renumbered. Review: ")+
                    note+"\n"+other.path+" + "+path,symbols.Mods.Concat(other.symbols.Mods));
            }
            sets.Add((path,symbols));
        }
    }
}
}
