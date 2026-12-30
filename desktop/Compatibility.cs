using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static GEM.Texts;

namespace GEM {
// Semantic rules consume the resolved file layer, not the syntax scanner or its parse cache.
static class Compatibility {
    public static List<Finding> Check(string game,Review review,CancellationToken cancel){
        var warnings=new List<Finding>(review.MissionFindings);
        foreach(var e in review.Paths.Values.Where(e=>e.MacroNotes!=null)){
            cancel.ThrowIfCancellationRequested();
            var finding=new Finding{Level=Severity.Warning,Group=T("宏冲突","Macro conflict"),Path=e.Key,Origin=e.Key,
                RelatedMods=e.AllSources.Select(i=>review.Mods[i].Id).ToArray(),Owner=review.Chain(e),
                Message=T("按优先级取舍：","Resolved by priority: ")+e.MacroNotes.Replace("\n"," · ")};
            MacroLocations.Link(finding,review,e,cancel);
            warnings.Add(finding);
        }
        if(!review.Paths.Keys.Any(PanelSlots.IsPanel))return warnings;
        try{
            using var packages=new PackageSession();
            var slots=new PanelSlots(review,StockIndex.Get(game,cancel),packages,cancel);
            foreach(string key in review.Paths.Keys.Where(PanelSlots.IsPanel).OrderBy(k=>k,StringComparer.Ordinal)){
                cancel.ThrowIfCancellationRequested();
                try{warnings.AddRange(slots.Inspect(key));}
                catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException||e is FormatException){
                    var entry=review.Paths[key];
                    warnings.Add(new Finding{Level=Severity.Warning,Group=T("按钮检查","Panel check"),Path=key,Origin=key,
                        ModId=entry.Merged?null:review.Mods[entry.Last].Id,Owner=review.Chain(entry),
                        Message=T("面板未完整检查：","Incomplete panel check: ")+e.Message});
                }
            }
        }catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is not OutOfMemoryException){
            warnings.Add(new Finding{Level=Severity.Warning,Group=T("兼容性","Compatibility"),Owner="GEM",
                Message=T("按钮检查未完成：","Panel check failed: ")+e.Message});
        }
        return warnings;
    }
}

sealed class PanelSlots {
    readonly Review review;
    readonly StockIndex stock;
    readonly PackageSession files;
    readonly CancellationToken cancel;
    public PanelSlots(Review review,StockIndex stock,PackageSession files,CancellationToken cancel){
        this.review=review;this.stock=stock;this.files=files;this.cancel=cancel;
    }
    public static bool IsPanel(string key)=>key.StartsWith("set/panel_control/right_",StringComparison.Ordinal)
        &&key.EndsWith(".set",StringComparison.Ordinal);
    sealed class Button {
        public string Id,Path,Cell;
        public int Line;
        public HashSet<string> Tags=new HashSet<string>(StringComparer.Ordinal);
        public string Signature=>Cell+"|"+Id+"|"+string.Join(" ",Tags.OrderBy(t=>t,StringComparer.Ordinal));
        public bool SameAudience(Button b){
            if(Tags.Contains("single")&&b.Tags.Contains("multiple")||Tags.Contains("multiple")&&b.Tags.Contains("single"))return false;
            bool Vehicle(HashSet<string> t)=>t.Contains("vehicle")||t.Contains("tank")||t.Contains("cannon")||t.Contains("tractor");
            if(Tags.Contains("human")&&Vehicle(b.Tags)||b.Tags.Contains("human")&&Vehicle(Tags))return false;
            // Custom unit tags can be unrelated. Require shared criteria or an unrestricted side.
            return Tags.Count==0||b.Tags.Count==0||Tags.Any(t=>t!="single"&&t!="multiple"&&b.Tags.Contains(t))
                ||Tags.IsSubsetOf(b.Tags)||b.Tags.IsSubsetOf(Tags);
        }
    }
    sealed class Node {
        public string Name;
        public int Line;
        public bool Call;
        public readonly List<string> Args=new List<string>();
        public readonly List<Node> Children=new List<Node>();
    }
    int budget;
    List<Node> Parse(byte[] bytes){
        if((budget-=bytes.Length)<0)throw new InvalidDataException("panel > 8 MiB");
        var text=Encoding.UTF8.GetString(bytes);
        var stack=new Stack<Node>();stack.Push(new Node());
        int line=1,n=0;
        for(var m=Profile.Lex.Match(text);m.Success;m=m.NextMatch()){
            if((++n&1023)==0)cancel.ThrowIfCancellationRequested();
            if(n>180000||stack.Count>80)throw new InvalidDataException("panel limit");
            string t=m.Value;
            int at=line;
            foreach(char c in t)if(c=='\n')line++;
            if(t[0]==';'||char.IsWhiteSpace(t[0]))continue;
            var parent=stack.Peek();
            if(t=="{"||t=="("){
                var child=new Node{Line=at,Call=t=="("};
                parent.Children.Add(child);stack.Push(child);
            }else if(t=="}"||t==")"){
                if(stack.Count<=1||parent.Call!=(t==")"))return new List<Node>();
                stack.Pop();
            }else if(parent.Name==null)parent.Name=t.Trim('"').ToLowerInvariant();
            else parent.Args.Add(t.Trim('"'));
        }
        return stack.Count==1?stack.Peek().Children:new List<Node>();
    }
    static string Include(string key,string path){
        path=path.Replace('\\','/').ToLowerInvariant();
        var parts=new List<string>();
        string value=path.StartsWith("/",StringComparison.Ordinal)?path:key.Substring(0,key.LastIndexOf('/')+1)+path;
        foreach(string part in value.Split('/')){
            if(part==""||part==".")continue;
            if(part==".."){if(parts.Count==0)return null;parts.RemoveAt(parts.Count-1);}
            else parts.Add(part);
        }
        var resolved=string.Join("/",parts);
        return Files.Safe(resolved)&&Files.Script(resolved)?resolved:null;
    }
    static Button ReadButton(Node n,string key){
        if(n.Call||string.IsNullOrEmpty(n.Name))return null;
        var pos=n.Children.FirstOrDefault(p=>!p.Call&&p.Name=="position");
        if(pos==null||pos.Args.Count!=2||!int.TryParse(pos.Args[0],out int x)||!int.TryParse(pos.Args[1],out int y)
            ||x<0||y<0||x>999||y>999)return null;
        var button=new Button{Id=n.Name,Line=n.Line,Path=key,Cell=x+" "+y};
        foreach(var c in n.Children.Where(p=>!p.Call&&p.Name=="condition"))
            foreach(string arg in c.Args)foreach(var t in arg.ToLowerInvariant().Split((char[])null,StringSplitOptions.RemoveEmptyEntries))
                if(t!="disabled")button.Tags.Add(t);
        return button;
    }
    static IEnumerable<Node> Rows(IEnumerable<Node> nodes){
        foreach(var n in nodes){
            if(!n.Call&&n.Name=="panel_control"){foreach(var child in n.Children)yield return child;}
            else yield return n;
        }
    }
    // Only literal, effective includes. Do not execute macros or assume conditional branches are live.
    void Read(string key,bool original,HashSet<string> visited,List<Button> buttons){
        cancel.ThrowIfCancellationRequested();
        if(key==null||!visited.Add(key))return;
        if(visited.Count>64)throw new InvalidDataException("panel include limit");
        byte[] data;
        if(!original&&review.Patch.TryGetValue(key,out var merged))data=merged;
        else if(!original&&review.Paths.TryGetValue(key,out var entry))data=files.Read(review.Layers[entry.Last][key]);
        else if(stock.Find(key,out var source))data=files.Read(source);
        else return;
        foreach(var n in Rows(Parse(data))){
            if(n.Call&&n.Name=="include"&&n.Args.Count==1){Read(Include(key,n.Args[0]),original,visited,buttons);continue;}
            var button=ReadButton(n,key);
            if(button!=null)buttons.Add(button);
            if(buttons.Count>1024)throw new InvalidDataException("panel button limit");
        }
    }
    static string Page(string key){
        string id=Path.GetFileNameWithoutExtension(key);
        switch(id){
            case "right_emplacement":return T("建造","Construction");
            case "right_main":return T("主面板","Main");
            case "right_special":return T("特殊操作","Special");
            case "right_attack":return T("攻击","Attack");
            case "right_useitem":return T("物品","Items");
            default:return id;
        }
    }
    public List<Finding> Inspect(string key){
        var warnings=new List<Finding>();
        if(stock.Ambiguous(key))return warnings;
        budget=8388608;
        var baseline=new List<Button>();
        Read(key,true,new HashSet<string>(),baseline);
        var original=new HashSet<string>(baseline.Select(b=>b.Signature));
        budget=8388608;
        var final=new List<Button>();
        Read(key,false,new HashSet<string>(),final);
        var changed=new HashSet<Button>(final.Where(b=>!original.Contains(b.Signature)));
        if(changed.Count==0)return warnings;
        // Identify contributors from the effective rows, not every provider of the file.
        var authors=new Dictionary<string,HashSet<int>>();
        foreach(var path in changed.Select(b=>b.Path).Distinct()){
            if(!review.Paths.TryGetValue(path,out var entry))continue;
            if(!entry.Merged)continue;
            budget=8388608;
            foreach(var i in entry.ActiveProviders){
                cancel.ThrowIfCancellationRequested();
                foreach(var n in Rows(Parse(files.Read(review.Layers[i][path])))){
                    var b=ReadButton(n,path);if(b==null)continue;
                    if(!authors.TryGetValue(b.Signature,out var owners))authors.Add(b.Signature,owners=new HashSet<int>());
                    owners.Add(i);
                }
            }
        }
        foreach(var group in final.GroupBy(b=>b.Cell)){
            cancel.ThrowIfCancellationRequested();
            var all=group.ToList();
            if(all.Count<2)continue;
            var contenders=new HashSet<Button>();
            foreach(var a in all.Where(changed.Contains)){
                foreach(var b in all){
                    if(a.Id==b.Id||!a.SameAudience(b))continue;
                    contenders.Add(a);contenders.Add(b);
                }
            }
            if(contenders.Count==0)continue;
            var rows=all.Where(contenders.Contains).ToList();
            var target=rows.First(changed.Contains);
            var contributors=new SortedSet<int>();
            foreach(var b in rows.Where(changed.Contains)){
                if(!review.Paths.TryGetValue(b.Path,out var path))continue;
                if(!path.Merged)contributors.Add(path.Last);
                else if(authors.TryGetValue(b.Signature,out var sources))contributors.UnionWith(sources);
                else contributors.UnionWith(path.AllSources);
            }
            if(contributors.Count==0)contributors.UnionWith(review.Paths[key].AllSources);
            var mods=contributors.Select(i=>review.Mods[i]).ToArray();
            var cell=group.Key.Split(' ');
            int x=int.Parse(cell[0])+1,y=int.Parse(cell[1])+1;
            string where=Page(key)+" · "+T($"第 {y} 行第 {x} 列",$"row {y}, column {x}");
            var names=rows.Select(b=>b.Id).Distinct().ToArray();
            string order=string.Join(" → ",names.Take(10))+(names.Length>10?" … ("+names.Length+")":"");
            var finding=new Finding{
                Level=Severity.Warning,Group=T("按钮占位","Button slot"),Owner=where,
                RelatedMods=mods.Select(m=>m.Id).ToArray(),Path=target.Path,Line=target.Line,Origin=key,
                Message=T("按钮优先级（高 → 低）：","Button priority (high → low): ")+order+
                    "\n"+T("涉及：","Involved: ")+string.Join(" · ",mods.Select(m=>m.Name))
            };
            foreach(var button in rows.OrderByDescending(b=>b==target)){
                var site=new FindingSite{Name=button.Id,Path=button.Path,Line=button.Line};
                if(review.Patch.TryGetValue(button.Path,out var bytes)){
                    site.Patch=bytes;site.Owner=T("合并补丁","Merge patch");
                }else if(review.Paths.TryGetValue(button.Path,out var entry)){
                    site.Source=review.Layers[entry.Last][button.Path];site.Owner=review.Mods[entry.Last].Name;
                }else if(stock.Find(button.Path,out var source)){
                    site.Source=source;site.Owner=T("原版","Base game");
                }
                finding.Link(site);
            }
            warnings.Add(finding);
        }
        return warnings;
    }
}
}
