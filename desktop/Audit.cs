using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using static GEM.Texts;
namespace GEM {
class Audit {
    public readonly List<Finding> Items=new List<Finding>();
    public int Scanned,Inherited,Reused;
    public class Ref {
        public string Kind,Value,File;
        public int Line;
        public string Key=>Kind+":"+Value;
    }
    public class Doc {
        public readonly List<Ref> Uses=new List<Ref>();
        public List<Ref> TopLevel;
        public readonly HashSet<string> Defines=new HashSet<string>();
        public int Line;
        public string Error;
    }
    struct Frame {
        public char Left;
        public int Start,Count;
        public string Head,Arg;
        public bool Directive;
    }
    static bool Texture(string s)=>s=="diffuse"||s=="bump"||s=="specular"||s=="normal"||s=="emissive";
    static string Resolve(string key,string name){
        var parts=new List<string>();
        string path=name.StartsWith("/",StringComparison.Ordinal)?name:key.Substring(0,key.LastIndexOf('/')+1)+name;
        foreach(var part in path.Split('/')){
            if(part=="."||part=="")continue;
            if(part==".."){if(parts.Count==0)return "";parts.RemoveAt(parts.Count-1);}
            else parts.Add(part);
        }
        return string.Join("/",parts);
    }
    public static Doc Parse(string key,string text,bool defsOnly=false){
        var d=new Doc();int line=1,depth=0;
        var stack=new Frame[16];
        void Fail(int at,string message){d.Error=message;d.Line=at;}
        void Use(string kind,string v,int at){
            if(defsOnly||v.IndexOfAny(new[]{'%','<','>','[',']','*','?','\n','\r'})>=0||v.Length>1024)return;
            if(v.StartsWith("$",StringComparison.Ordinal)&&!v.StartsWith("$/",StringComparison.Ordinal))return;
            if(v==""&&(kind=="include"||kind=="file"||kind=="entity")){Fail(at,T("空引用：","Empty reference: ")+kind);return;}
            if(kind=="include"||kind=="file")v=Resolve(key,v);
            if(kind=="texture"){
                v=v.StartsWith("$/",StringComparison.Ordinal)?"texture/common/"+v.Substring(2):Resolve(key,v);
                if(!v.EndsWith(".dds",StringComparison.Ordinal)&&!v.EndsWith(".tga",StringComparison.Ordinal))v+=".dds";
            }
            if(d.Uses.Count>=50000){Fail(at,T("引用数超限","Reference limit"));return;}
            d.Uses.Add(new Ref{Kind=kind,Value=v,File=key,Line=at});
        }
        for(int i=0;i<text.Length&&d.Error==null;){
            char c=text[i++];
            if(c=='\n'){line++;continue;}
            if(char.IsWhiteSpace(c)||c=='\uFEFF')continue;
            if(c==';'){while(i<text.Length&&text[i]!='\n')i++;continue;}
            if(c=='{'||c=='('){
                if(depth>=256){Fail(line,T("嵌套过深","Nesting limit"));break;}
                if(depth==stack.Length)Array.Resize(ref stack,depth*2);
                if(depth>0)stack[depth-1].Count++;
                stack[depth++]=new Frame{Left=c,Start=line};
                continue;
            }
            if(c=='}'||c==')'){
                if(depth==0||stack[depth-1].Left!=(c=='}'?'{':'(')){Fail(line,T("括号不匹配：","Unexpected delimiter: ")+c);break;}
                var closed=stack[--depth];
                if(!defsOnly&&depth==0&&closed.Directive&&closed.Arg!=null&&closed.Count>=2&&
                    (closed.Head=="define"||closed.Count==2)&&closed.Arg.IndexOfAny(new[]{'%','*','?','$','<' ,'>'})<0){
                    string value=closed.Head=="include"?Resolve(key,closed.Arg):closed.Arg;
                    if(value.Length>0)(d.TopLevel??=new List<Ref>()).Add(
                        new Ref{Kind=closed.Head,Value=value,File=key,Line=closed.Start});
                }
                if(closed.Left=='('&&closed.Count==1&&(closed.Head=="include"||closed.Head=="define"))
                    Fail(closed.Start,T("缺少参数：","Missing argument: ")+closed.Head);
                continue;
            }
            bool quoted=c=='"';int start=i-1,at=line;
            if(quoted){
                start=i;
                while(i<text.Length&&text[i]!='"'){
                    if(text[i]=='\n')line++;
                    if(text[i]=='\\'&&i+1<text.Length&&(text[i+1]=='"'||text[i+1]=='\\'))i++;
                    i++;
                }
                if(i==text.Length){Fail(at,T("字符串未闭合","Unclosed string"));break;}
                i++;
            }else while(i<text.Length&&!char.IsWhiteSpace(text[i])&&"{}()\";".IndexOf(text[i])<0)i++;
            // Include fragments and .ext files may start with a bare type, e.g. actor.
            if(depth==0)continue;
            ref var frame=ref stack[depth-1];
            if(++frame.Count>2||i-start>2048)continue;
            if(!quoted&&frame.Count==2)continue;
            string v=text.Substring(start,i-start-(quoted?1:0)).Replace('\\','/').ToLowerInvariant();
            if(frame.Count==1){
                frame.Head=v;
                frame.Directive=!quoted&&frame.Left=='('&&(v=="include"||v=="define");
                if(quoted&&frame.Left=='('&&(start<3||!char.IsLetterOrDigit(text[start-3])))Use("macro",v,at);
                continue;
            }
            var op=frame.Head;frame.Arg=v;
            if(frame.Left=='('){
                if(op=="define")d.Defines.Add(v);
                else if(op=="include")Use("include",v,at);
            }else if(op=="extension"||op=="volumeview"||op=="mesh"||op=="material"||op=="model"){
                if(v.EndsWith(".mdl",StringComparison.Ordinal)||v.EndsWith(".ply",StringComparison.Ordinal)||v.EndsWith(".mtl",StringComparison.Ordinal)||v.EndsWith(".ext",StringComparison.Ordinal)||v.EndsWith(".vol",StringComparison.Ordinal))Use("file",v,at);
            }else if(op=="entity"&&key.StartsWith("set/stuff/",StringComparison.Ordinal))Use("entity",v,at);
            else if((op=="item"||op=="weapon")&&v.Length>0&&!v.Contains(" ")&&
                !(op=="weapon"&&depth>1&&stack[depth-2].Head=="extender"&&stack[depth-2].Arg=="inventory"))Use("stuff",v,at);
            else if(key.EndsWith(".mtl",StringComparison.Ordinal)&&Texture(op)&&v!="")Use("texture",v,at);
        }
        if(depth>0&&d.Error==null)Fail(stack[depth-1].Start,T("未闭合：","Unclosed: ")+stack[depth-1].Left);
        return d;
    }
    readonly Dictionary<string,Resource> current=new Dictionary<string,Resource>();
    readonly Dictionary<string,Resource> baseSources=new Dictionary<string,Resource>();
    readonly Dictionary<string,string> owners=new Dictionary<string,string>();
    readonly Dictionary<string,byte[]> patch=new Dictionary<string,byte[]>();
    readonly HashSet<string> paths=new HashSet<string>(),names=new HashSet<string>(),definitions=new HashSet<string>();
    readonly Dictionary<string,List<Ref>> edges=new Dictionary<string,List<Ref>>();
    readonly Dictionary<string,List<Ref>> topLevel=new Dictionary<string,List<Ref>>();
    readonly Dictionary<string,HashSet<string>> originalNames=new Dictionary<string,HashSet<string>>();
    readonly Dictionary<string,string> removed=new Dictionary<string,string>();
    readonly List<Ref> refs=new List<Ref>(),stockCalls=new List<Ref>();
    readonly Dictionary<string,HashSet<string>> baseline=new Dictionary<string,HashSet<string>>();
    readonly Dictionary<string,string> sourceIds=new Dictionary<string,string>();
    CancellationToken cancel;
    long bytes;
    static string Asset(string key){
        if(key.StartsWith("entity/",StringComparison.Ordinal)&&key.EndsWith(".def",StringComparison.Ordinal))return "entity:"+Path.GetFileNameWithoutExtension(key);
        if(key.StartsWith("set/stuff/",StringComparison.Ordinal))return "stuff:"+Path.GetFileNameWithoutExtension(key);
        return null;
    }
    static bool Script(string key)=>!key.StartsWith("shader/",StringComparison.Ordinal)&&key!="texture/alpha.inc"&&key!="texture/light.inc"&&
        (Files.Script(key)||key.EndsWith(".presets",StringComparison.Ordinal)||key.EndsWith(".inc",StringComparison.Ordinal)||key.EndsWith(".ext",StringComparison.Ordinal)||key.EndsWith(".mdl",StringComparison.Ordinal)||key.EndsWith(".mtl",StringComparison.Ordinal)||key.EndsWith(".def",StringComparison.Ordinal));
    static string Key(Resource f)=>f.Virtual.StartsWith("resource/",StringComparison.OrdinalIgnoreCase)?f.Virtual.Substring(9).ToLowerInvariant():null;
    string Owner(string path)=>owners.TryGetValue(path,out var owner)?owner:T("原版","Base game");
    static void RegisterAliases(string k,HashSet<string> aliases,HashSet<string> symbols){
        if(k.EndsWith(".ebm",StringComparison.Ordinal)||k.EndsWith(".dds",StringComparison.Ordinal)||k.EndsWith(".tga",StringComparison.Ordinal)){
            int hash=k.LastIndexOf('#');
            if(hash>k.LastIndexOf('/')||!k.EndsWith(".dds",StringComparison.Ordinal))
                aliases.Add(k.Substring(0,hash>k.LastIndexOf('/')?hash:k.Length-4)+".dds");
        }
        string symbol=Asset(k);if(symbol!=null)symbols.Add(symbol);
    }
    void Register(string k){
        if(paths.Add(k))RegisterAliases(k,paths,names);
    }
    StockIndex stockIndex;
    StockMap stockMap;
    internal sealed class StockMap {
        public readonly HashSet<string> Aliases=new HashSet<string>(),Symbols=new HashSet<string>();
        public readonly List<KeyValuePair<string,Resource>> Candidates=new List<KeyValuePair<string,Resource>>();
        public StockMap(StockIndex index,CancellationToken token){
            foreach(var pair in index.Resources()){
                token.ThrowIfCancellationRequested();
                string k=pair.Key;
                RegisterAliases(k,Aliases,Symbols);
                if(Script(k)||index.Ambiguous(k))Candidates.Add(pair);
            }
        }
    }
    Finding Add(Severity level,string group,string message,string key="",int line=0,string owner=null,string origin=null,string modId=null){
        if(Items.Count>=10000){if(Items.Count==10000)Items.Add(new Finding{Group="GEM",Level=Severity.Warning,Message=T("仅列出前 10000 项","First 10,000 results shown")});return null;}
        sourceIds.TryGetValue(origin??key,out var id);
        var item=new Finding{Level=level,Group=group,Message=message,Path=key,Line=line,Owner=owner??Owner(key),ModId=modId??id};
        item.Origin=origin??key;
        if(line>0){
            if(patch.TryGetValue(key,out var content))item.Patch=content;
            else if(current.TryGetValue(key,out var source)||baseSources.TryGetValue(key,out source))item.Source=source;
        }
        Items.Add(item);
        return item;
    }
    void Track(string path,Doc d,bool stock){
        if(stock&&current.ContainsKey(path)){
            baseline[path]=new HashSet<string>(d.Uses.Select(u=>u.Key));
            if(d.TopLevel!=null)originalNames[path]=new HashSet<string>(d.TopLevel.Select(r=>r.Key));
            foreach(var name in d.Defines)removed[name]=path;
            return;
        }
        definitions.UnionWith(d.Defines);
        if(d.TopLevel!=null&&d.Error==null)topLevel[path]=d.TopLevel;
        foreach(var u in d.Uses){
            if(u.Kind=="include"){
                if(!edges.TryGetValue(path,out var list))edges.Add(path,list=new List<Ref>());
                list.Add(u);
            }
            if(!stock)refs.Add(u);
            else if(u.Kind=="macro")stockCalls.Add(u);
        }
        if(!stock){
            Scanned++;
            if(d.Error!=null)Add(Severity.Error,T("语法","Syntax"),d.Error,path,d.Line);
        }
    }
    void ReadScript(PackageSession session,string k,Resource res,bool stock){
        cancel.ThrowIfCancellationRequested();
        if((bytes+=res.Size)>536870912)throw Failure(msg=>new InvalidDataException(msg),"扫描文本超过 512 MiB","Scan exceeded 512 MiB of text");
        try{
            // Resources belong to a single validated index snapshot. Never cache merged
            // output or localized syntax errors. Resolve references against the new order.
            var cached=res.Parsed;
            if(cached!=null){Reused++;Track(k,cached,stock);return;}
            var data=!stock&&patch.TryGetValue(k,out var merged)?merged:session.Read(res);
            if(Array.IndexOf(data,(byte)0)>=0){
                if(!stock)Add(Severity.Warning,T("未检查","Skipped"),T("二进制或非 UTF-8 文本","Binary or non UTF-8 data"),k);
                return;
            }
            var doc=Parse(k,Encoding.UTF8.GetString(data));
            if(res.Disk!=null&&doc.Error==null)res.Parsed=doc;
            Track(k,doc,stock);
        }catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException){
            Add(Severity.Warning,T("未检查","Skipped"),e.Message,k);
        }
    }

    void Base(string game,Action<string> progress){
        progress(T("索引全部原版包…","Indexing stock packages…"));
        var index=stockIndex=StockIndex.Get(game,cancel);
        stockMap=index.AuditMap??(index.AuditMap=new StockMap(index,cancel));
        using var session=new PackageSession();
        string previous=null;
        foreach(var pair in stockMap.Candidates){
            cancel.ThrowIfCancellationRequested();
            string k=pair.Key;
            if(index.Ambiguous(k)){
                if(current.ContainsKey(k))Add(Severity.Warning,T("原版索引","Stock index"),T("多个原版包定义此路径","Ambiguous stock path"),k);
                continue;
            }
            if(!current.ContainsKey(k)&&!k.EndsWith(".inc",StringComparison.Ordinal)&&!k.EndsWith(".ext",StringComparison.Ordinal)&&!k.EndsWith(".def",StringComparison.Ordinal)&&
                !k.EndsWith(".set",StringComparison.Ordinal)&&!k.EndsWith(".presets",StringComparison.Ordinal)&&!k.StartsWith("set/stuff/",StringComparison.Ordinal))continue;
            var source=pair.Value;
            if(previous!=source.Disk){
                previous=source.Disk;
                progress(T("原版脚本 · ","Base scripts · ")+(source.Package??source.Path));
            }
            baseSources[k]=source;
            ReadScript(session,k,source,true);
        }
    }
    // Follow only unconditional, literal top-level includes. Definitions in
    // unrelated roots or nested scopes do not share a visible namespace.
    void CheckMacroScopes(){
        FindingSite Site(Ref r){
            var site=new FindingSite{Name=r.Value,Owner=Owner(r.File),Path=r.File,Line=r.Line};
            if(patch.TryGetValue(r.File,out var bytes))site.Patch=bytes;
            else if(current.TryGetValue(r.File,out var src)||baseSources.TryGetValue(r.File,out src))site.Source=src;
            return site;
        }
        bool Added(Ref r)=>current.ContainsKey(r.File)&&
            (!originalNames.TryGetValue(r.File,out var before)||!before.Contains(r.Key));
        var reported=new HashSet<string>();
        int budget=1000000;
        foreach(var root in topLevel.Where(p=>p.Value.Any(r=>r.Kind=="include")||
            current.ContainsKey(p.Key)&&p.Value.Count>1)){
            cancel.ThrowIfCancellationRequested();
            var seen=new HashSet<string>();
            var visible=new Dictionary<string,(Ref site,bool changed)>();
            void Walk(string path,bool changed,int depth){
                if(depth>64||!seen.Add(path)||!topLevel.TryGetValue(path,out var list))return;
                foreach(var r in list){
                    if(--budget<0)return;
                    bool added=changed||Added(r);
                    if(r.Kind=="include"){Walk(r.Value,added,depth+1);continue;}
                    if(!visible.TryGetValue(r.Value,out var prev)){
                        visible[r.Value]=(r,added);
                        continue;
                    }
                    if(!added&&!prev.changed)continue;
                    if(!reported.Add(prev.site.File+":"+prev.site.Line+"\n"+r.File+":"+r.Line+"\n"+r.Value))continue;
                    var target=added?r:prev.site;
                    var other=added?prev.site:r;
                    var warning=Add(Severity.Warning,T("宏重名","Duplicate macro"),
                        r.Value+T(" · 同一引用链另有定义："," · Also defined in the same include tree: ")+
                        other.File+":"+other.Line+" · "+root.Key,target.File,target.Line,
                        origin:current.ContainsKey(target.File)?target.File:root.Key);
                    warning?.Link(Site(target));
                    warning?.Link(Site(other));
                }
            }
            Walk(root.Key,false,0);
            if(budget<0){
                Add(Severity.Hint,"include",T("已达宏引用检查上限。","Macro scope scan limit reached."));
                break;
            }
        }
    }
    void ResolveUses(){
        CheckMacroScopes();
        var done=new HashSet<string>();var active=new HashSet<string>();
        void Visit(string path,int depth){
            cancel.ThrowIfCancellationRequested();
            if(!done.Add(path)||!edges.TryGetValue(path,out var list))return;
            if(depth>256){Add(Severity.Warning,"include",T("引用层数超限","Depth limit"),path);return;}
            active.Add(path);
            foreach(var r in list){
                if(active.Contains(r.Value)){
                    if(active.Any(current.ContainsKey))Add(Severity.Error,"include",T("循环引用 → ","Cycle → ")+r.Value,path,r.Line);
                }else Visit(r.Value,depth+1);
            }
            active.Remove(path);
        }
        foreach(string k in current.Keys)Visit(k,0);
        var reported=new HashSet<string>();
        foreach(var r in refs.Concat(stockCalls.Where(r=>removed.ContainsKey(r.Value)))){
            cancel.ThrowIfCancellationRequested();
            bool exists=r.Kind=="macro"?definitions.Contains(r.Value):
                r.Kind=="stuff"||r.Kind=="entity"?names.Contains(r.Key)||stockMap.Symbols.Contains(r.Key):
                paths.Contains(r.Value)||stockMap.Aliases.Contains(r.Value)||stockIndex.Contains(r.Value);
            if(exists)continue;
            if(!reported.Add(r.File+"\n"+r.Key))continue;
            if(r.Kind=="macro"&&removed.TryGetValue(r.Value,out var source)){
                Add(Severity.Warning,T("定义丢失","Removed definition"),r.Value+T(" · 原定义已从最终文件移除："," · No longer defined in ")+source,r.File,r.Line,origin:source);
                continue;
            }
            if(baseline.TryGetValue(r.File,out var prev)&&prev.Contains(r.Key)){Inherited++;continue;}
            Add(r.Kind=="include"?Severity.Error:r.Kind=="file"||r.Kind=="texture"?Severity.Warning:Severity.Hint,
                T("引用","Reference"),T("未找到 · ","Not found · ")+r.Key,r.File,r.Line);
        }
    }

    public void Run(string game,Review review,CancellationToken token,Action<string> progress){
        cancel=token;
        for(int i=0;i<review.Mods.Length;i++){
            var m=review.Mods[i];
            if(m.Issue!="")continue;
            progress(T("读取资源 · ","Assets · ")+m.Name);
            try{
                using var session=new PackageSession();
                var local=new Dictionary<string,Resource>();
                foreach(var f in Packages.AuditFiles(m,review.Inventories[i],session,cancel)){
                    cancel.ThrowIfCancellationRequested();
                    string k=Key(f);if(k==null)continue;
                    Register(k);
                    if(Script(k)&&(!local.TryGetValue(k,out var prior)||f.Rank>prior.Rank))local[k]=f;
                }
                foreach(var pair in local){current[pair.Key]=pair.Value;owners[pair.Key]=m.Name;sourceIds[pair.Key]=m.Id;}
            }catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||ex is InvalidDataException||ex is NotSupportedException){
                Add(Severity.Warning,T("未完整检查","Incomplete"),ex.Message,owner:m.Name,modId:m.Id);
            }
            foreach(var pair in review.Layers[i]){
                if(pair.Key.StartsWith("extensions/",StringComparison.Ordinal)||MissionMerge.IsMi(pair.Key))continue;
                sourceIds[pair.Key]=m.Id;
                Register(pair.Key);current[pair.Key]=pair.Value;owners[pair.Key]=m.Name;
            }
        }
        foreach(var pair in review.Patch){
            if(MissionMerge.IsMi(pair.Key)){Register(pair.Key);continue;}
            Register(pair.Key);patch[pair.Key]=pair.Value;sourceIds.Remove(pair.Key);
            current[pair.Key]=new Resource{Size=pair.Value.Length};owners[pair.Key]=T("合并补丁","Merge patch");
        }
        if(current.Count==0)return;
        Base(game,progress);
        using(var session=new PackageSession()){
            foreach(var pair in review.Paths.Where(p=>p.Value.Merged||p.Value.Different)){
                if(MissionMerge.IsMi(pair.Key))continue;
                foreach(var index in pair.Value.ActiveProviders){
                    cancel.ThrowIfCancellationRequested();
                    if(!pair.Value.Merged&&index==pair.Value.Last)continue;
                    var source=review.Layers[index][pair.Key];
                    if((bytes+=source.Size)>536870912)throw new InvalidDataException("512 MiB");
                    var old=Parse(pair.Key,Encoding.UTF8.GetString(session.Read(source)),true);
                    foreach(var name in old.Defines){
                        removed[name]=pair.Key;
                    }
                }
            }
            int n=0;
            foreach(var pair in current){
                if(++n%150==1)progress(T("最终脚本 · ","Final scripts · ")+n+" / "+current.Count);
                ReadScript(session,pair.Key,pair.Value,false);
            }
        }
        ResolveUses();
    }
}
}
