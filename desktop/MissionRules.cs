using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using static GEM.Texts;

namespace GEM {
sealed partial class MissionMerge {
    // Unknown rows remain an ordered sequence, never guessed by array index.
    sealed class Scope {
        public readonly Block Node;
        public readonly Dictionary<string,Block> Keys=new Dictionary<string,Block>();
        public readonly List<Block> Other=new List<Block>();
        public Scope(Block node){
            Node=node;
            foreach(var b in node.Rows){
                if(b.Id==null)Other.Add(b);
                else if(Keys.ContainsKey(b.Id))throw new InvalidDataException("duplicate "+b.Id);
                else Keys.Add(b.Id,b);
            }
        }
        public Block Find(string id)=>Keys.TryGetValue(id,out var b)?b:null;
        public bool SameOther(Scope o){
            if(Other.Count!=o.Other.Count)return false;
            for(int i=0;i<Other.Count;i++)if(!Other[i].Same(o.Other[i]))return false;
            return true;
        }
    }
    static bool Same(Block a,Block b)=>a==null?b==null:a.Same(b);
    static string Combine(Block original,List<Block> versions,HashSet<string> conflicts){
        var basis=new Scope(original);
        var copies=versions.Select(v=>new Scope(v)).ToList();
        var layout=copies.LastOrDefault(c=>!c.SameOther(basis))??copies.Last();
        if(copies.Any(c=>!c.SameOther(basis)&&!c.SameOther(layout)))conflicts.Add(original.Head+"/?");
        var selected=new Dictionary<string,string>();
        long selectedSize=0;
        foreach(var key in basis.Keys.Keys.Concat(copies.SelectMany(c=>c.Keys.Keys)).Distinct()){
            var start=basis.Find(key);
            var edits=copies.Select(c=>c.Find(key)).Where(b=>!Same(b,start)).ToList();
            var pick=edits.Count==0?start:edits.Last();
            if(edits.Count>1&&edits.Any(e=>!Same(e,pick))){
                if(edits.All(b=>b?.Rows!=null)){
                    var empty=new Block{Rows=new List<Block>(),Head=pick.Head};
                    selected[key]=Combine(start??empty,edits,conflicts);
                    if((selectedSize+=selected[key].Length)>8388608)throw new InvalidDataException("mission size limit");
                    continue;
                }
                conflicts.Add(key);
            }
            if(pick!=null){
                if((selectedSize+=pick.End-pick.Start)>8388608)throw new InvalidDataException("mission size limit");
                selected[key]=pick.Text;
            }
        }
        // Preserve the effective layout. Insert missing blocks by their nearest
        // surviving successor, keeping consecutive additions in author order.
        var before=new Dictionary<string,List<string>>();
        var placed=new HashSet<string>(layout.Keys.Keys.Where(selected.ContainsKey));
        foreach(var copy in copies.Concat(new[]{basis})){
            var pending=new List<string>();
            void Flush(string id){
                if(pending.Count==0)return;
                if(!before.TryGetValue(id,out var list))before[id]=list=new List<string>();
                list.AddRange(pending);pending.Clear();
            }
            foreach(var b in copy.Node.Rows){
                if(b.Id==null||!selected.ContainsKey(b.Id))continue;
                if(layout.Keys.ContainsKey(b.Id))Flush(b.Id);
                else if(placed.Add(b.Id))pending.Add(b.Id);
            }
            Flush("");
        }
        var node=layout.Node;
        var result=new StringBuilder();
        void Insert(string id){
            if(before.TryGetValue(id,out var rows))
                foreach(string key in rows)result.Append('\n').Append(selected[key]).Append('\n');
        }
        int cursor=node.Start;
        foreach(var row in node.Rows){
            result.Append(node.Doc,cursor,row.Start-cursor);
            if(row.Id==null)result.Append(row.Text);
            else if(selected.TryGetValue(row.Id,out string value)){
                Insert(row.Id);
                result.Append(value);
            }
            cursor=row.End;
        }
        Insert("");
        result.Append(node.Doc,cursor,node.End-cursor);
        if(result.Length>8388608)throw new InvalidDataException("mission size limit");
        return result.ToString();
    }
    // Ordinary .mi assets are not automatically registered. Only literal
    // imports added at mission scope are eligible for the menu fast path.
    static List<Block> Imports(Block root)=>root.Rows.Where(row=>IsMi(row.Include)).ToList();
    static string Body(Block root,HashSet<string> extra){
        if(extra.Count==0)return root.Text;
        int cursor=root.Start;
        var result=new StringBuilder();
        foreach(var b in root.Rows){
            if(b.Include==null||!extra.Contains(b.Include))continue;
            int start=b.Start;
            while(start>cursor&&(root.Doc[start-1]==' '||root.Doc[start-1]=='\t'))start--;
            result.Append(root.Doc,cursor,start-cursor);
            cursor=b.End;
            while(cursor<root.End&&(root.Doc[cursor]==' '||root.Doc[cursor]=='\t'))cursor++;
            if(cursor<root.End&&root.Doc[cursor]=='\n')cursor++;
        }
        return result.Append(root.Doc,cursor,root.End-cursor).ToString();
    }
    static string Decode(byte[] data){
        string text=Files.Utf.GetString(data);
        if(text.IndexOf('\0')>=0)throw new InvalidDataException("binary mission");
        return text;
    }
    static string Normal(string text)=>text.Replace("\r\n","\n").Replace('\r','\n');
    // Keep the author's exact set of maps. A glob might affect unrelated DLC.
    internal static string ExportRule(string key,byte[] original,byte[] edited,Dictionary<string,Resource> layer){
        try{
            var stock=new Parser(key,Normal(Decode(original))).Mission();
            var mod=new Parser(key,Normal(Decode(edited))).Mission();
            if(mod.Text==stock.Text)return "";
            var names=new HashSet<string>();
            var clauses=new StringBuilder();
            foreach(var row in mod.Rows){
                var include=row.Include;
                if(!IsMi(include)||!include.StartsWith("map/",StringComparison.Ordinal)||Target(include)||
                    !layer.ContainsKey(include)||Imports(stock).Any(i=>i.Include==include))break;
                if(!names.Add(include))return null;
                clauses.Append("{mission {include \"/").Append(include).Append("\"}}\n");
            }
            return names.Count>0&&Body(mod,names)==stock.Text?clauses.ToString():null;
        }catch(Exception ex)when(Comparable(ex)){return null;}
    }
    internal static bool SameMission(string key,byte[] left,byte[] right){
        var a=new Parser(key,Normal(Decode(left))).Mission();
        var b=new Parser(key,Normal(Decode(right))).Mission();
        var refs=Imports(a).Select(x=>x.Include).ToArray();
        if(!refs.SequenceEqual(Imports(b).Select(x=>x.Include)))return false;
        var skip=new HashSet<string>(refs);
        return Body(a,skip)==Body(b,skip);
    }
    static string AddImports(string key,string text,IEnumerable<string> names){
        var root=new Parser(key,text).Mission();
        var known=new HashSet<string>(Imports(root).Select(b=>b.Include));
        var nl=text.Contains("\r\n")?"\r\n":"\n";
        var insert=new StringBuilder();
        foreach(var path in names)if(known.Add(path))
            insert.Append(nl).Append("\t(include \"/").Append(path).Append("\")");
        if(insert.Length==0)return text;
        if(text[root.Body]!='\n'&&text[root.Body]!='\r')insert.Append(nl);
        return text.Insert(root.Body,insert.ToString());
    }

    readonly Review review;
    readonly Core engine;
    readonly PackageSession packages;
    readonly StockIndex stock;
    readonly CancellationToken cancel;
    readonly Dictionary<string,List<(int layer,string include)>> requests=new Dictionary<string,List<(int,string)>>();
    long outputBytes,inputBytes;
    MissionMerge(Review r,PackageSession session,StockIndex index,Core core,CancellationToken token){
        review=r;packages=session;stock=index;engine=core;cancel=token;
    }
    Predicate<string> Selector(int layer,string pattern)=>
        PathPattern.Compile(pattern,review.Mods[layer].Id+" "+review.ExtensionSource(layer,pattern)+": ",true);
    // A loose extension fragment is private until an active mission requests it.
    // The output is shared across maps and must never overwrite an unrelated file.
    void StageFragment(int layer,string key,Resource file){
        if(review.Paths.TryGetValue(key,out var entry)){
            if(entry.Providers.Count==0&&entry.Extensions.Contains(layer))return;
            throw new InvalidDataException("Mission fragment path already provided: "+key);
        }
        if(stock.Contains(key)||stock.Ambiguous(key))throw new InvalidDataException("Mission fragment conflicts with stock: "+key);
        byte[] data;
        try{data=engine.ExpandExtension(layer,Read(file));}
        catch(Exception ex)when(Comparable(ex)){throw new InvalidDataException(review.Mods[layer].Id+" / "+file.Path+": "+ex.Message,ex);}
        CheckOutputSize(data);
        review.Patch.Add(key,data);
        review.Paths.Add(key,new Entry{Key=key,Extensions=new[]{layer}});
    }
    void CheckOutputSize(byte[] data){
        if(data.Length>8388608||(outputBytes+=data.Length)>384L*1048576)
            throw Failure(msg=>new IOException(msg),"任务补丁超过大小限制","Mission output size limit exceeded");
    }
    void Request(int layer,string pattern,string include,List<string> targets){
        string mod=review.Mods[layer].Id;
        string source=mod+" "+review.ExtensionSource(layer,pattern)+": ";
        var matches=Selector(layer,pattern);
        review.Layers[layer].TryGetValue("extensions/"+include,out var fragment);
        if(!IsMi(include)||!include.StartsWith("map/",StringComparison.Ordinal)||Target(include)||
            !Files.Safe(include)||(fragment==null&&!review.Layers[layer].ContainsKey(include)))
            throw Failure(msg=>new InvalidDataException(msg),"无效任务匹配或缺少本地导入：","Invalid mission pattern or missing local include: ",pattern+" → "+include,prefix:source);
        bool matched=false;
        foreach(string key in targets){
            cancel.ThrowIfCancellationRequested();
            if(!matches(key))continue;
            matched=true;
            if(review.Forced.Contains(key))continue;
            if(fragment!=null){
                try{StageFragment(layer,include,fragment);}
                catch(InvalidDataException ex){throw new InvalidDataException(source+ex.Message,ex);}
                fragment=null;
            }
            if(!requests.TryGetValue(key,out var refs))requests[key]=refs=new List<(int,string)>();
            if(!refs.Contains((layer,include)))refs.Add((layer,include));
            if(requests.Count>2048||refs.Count>64)throw new InvalidDataException("mission expansion limit");
        }
        if(!matched)throw Failure(msg=>new InvalidDataException(msg),"没有匹配的原版任务：","No matching stock missions: ",pattern,prefix:source);
    }
    static bool Comparable(Exception ex)=>ex is InvalidDataException||ex is DecoderFallbackException;
    byte[] Read(Resource file){
        cancel.ThrowIfCancellationRequested();
        if((inputBytes+=file.Size)>1536L*1048576)throw new InvalidDataException("mission input limit");
        return packages.Read(file);
    }
    string Process(Entry entry,List<(int layer,string include)> planned){
        string key=entry.Key;
        if(!stock.Find(key,out var original))throw Failure(msg=>new InvalidDataException(msg),"缺少唯一的原版任务","No unique stock mission");
        var providers=entry.ActiveProviders.ToArray();
        bool masked=entry.Providers.Count>0&&entry.NativeCopies.Contains(entry.Last);
        if(providers.Length>64)throw new InvalidDataException("mission layer limit");
        string raw=Decode(Read(original));
        var root=new Parser(key,Normal(raw)).Mission();
        string baseline=root.Text;
        var stockIncludes=new HashSet<string>(Imports(root).Select(b=>b.Include));
        var extra=new List<(int layer,string include)>();
        var copies=new List<Block>();
        string body=raw;
        long size=original.Size;
        foreach(var i in providers)size+=review.Layers[i][key].Size;
        if(size>64L*1048576)throw new InvalidDataException("mission comparison limit");
        string last=providers.Length==0?raw:Decode(Read(review.Layers[providers.Last()][key]));
        string priorBody=null;
        bool changed=false;
        foreach(var layer in providers){
            string text=layer==providers.Last()?last:Decode(Read(review.Layers[layer][key]));
            if(text!=last)entry.Lost.Add(layer);
            var candidate=new Parser(key,Normal(text)).Mission();
            var added=new HashSet<string>();
            foreach(var b in candidate.Rows){
                if(IsMi(b.Include)&&!stockIncludes.Contains(b.Include)){
                    if(!added.Add(b.Include))throw new InvalidDataException("duplicate include: "+b.Include);
                    extra.Add((layer,b.Include));
                }else break;
            }
            string stripped=Body(candidate,added);
            if(!string.Equals(stripped,baseline,StringComparison.Ordinal)){
                body=text;
                changed=true;
                if(priorBody!=stripped)
                    copies.Add(added.Count==0?candidate:new Parser(key,stripped).Mission());
                priorBody=stripped;
            }
        }
        entry.Compared=true;
        if(planned==null&&entry.Lost.Count==0)return masked?last:null;
        var conflicts=new HashSet<string>();
        if(copies.Count>1){
            string combined;
            try{
                combined=Combine(root,copies,conflicts);
                new Parser(key,combined).Mission();
            }catch(InvalidDataException ex){
                conflicts.Add(ex.Message);
                combined=copies.Last().Text;
            }
            var shell=new Parser(key,body).Mission();
            if(body.Contains("\r\n"))combined=combined.Replace("\n","\r\n");
            body=body.Substring(0,shell.Start)+combined+body.Substring(shell.End);
        }else if(changed){
            // Keep author bytes for a single edited body; only strip the
            // leading imports if another mod must be ordered alongside it.
            if(extra.Count>0){
                var shell=new Parser(key,body).Mission();
                string content=copies.Last().Text;
                if(body.Contains("\r\n"))content=content.Replace("\n","\r\n");
                body=body.Substring(0,shell.Start)+content+body.Substring(shell.End);
            }
        }else body=raw;
        if(planned!=null)extra.AddRange(planned);
        var seen=new HashSet<string>();
        var names=extra.OrderBy(p=>p.layer).Select(p=>p.include).Where(seen.Add).ToArray();
        if(names.Length>64)throw new InvalidDataException("mission include limit");
        foreach(string path in names)
            if(path==key||(!review.Paths.ContainsKey(path)&&!stock.Find(path,out _)))throw new InvalidDataException("missing include: "+path);
        if(planned!=null)entry.Extensions=planned.Select(p=>p.layer).Distinct().ToArray();
        if(names.Length>0)InspectImports(key,names);
        string final=AddImports(key,body,names);
        if(final==last&&!masked&&conflicts.Count==0)return null;
        entry.Partial=conflicts.Count>0;
        string message=!changed?T("基于当前原版任务","Based on the installed mission"):
            copies.Count==1?T("保留修改后的任务正文","Preserved the edited mission body"):
            T("按任务记录合并","Merged mission records");
        entry.MissionNote=message+T("，新增导入：","; added includes: ")+names.Length+
            (conflicts.Count==0?"":T("。冲突记录按优先级取舍：",". Competing records resolved by priority: ")+string.Join(", ",conflicts.Take(5)));
        if(conflicts.Count>0)Report(entry,"body",T("任务正文有竞争修改，冲突记录采用较高优先级。","Competing mission edits; the higher-priority records were used."));
        return final==last&&!masked?null:final;
    }
    public static void Run(string game,Review r,PackageSession session,Core engine,CancellationToken token){
        if(r.Native)return;
        var rules=engine.Missions;
        var work=new HashSet<string>(r.Paths.Values.Where(e=>!e.Forced&&e.Providers.Count>1&&Target(e.Key)).Select(e=>e.Key));
        if(work.Count==0&&rules.Count==0&&r.MissionFallbacks.Count==0)return;
        var merge=new MissionMerge(r,session,StockIndex.Get(game,token),engine,token);
        foreach(var group in r.MissionFallbacks.GroupBy(x=>x.layer)){
            var copies=r.Layers[group.Key].Keys.Where(k=>Target(k)&&merge.stock.Contains(k)).ToArray();
            if(group.Count()>2048)throw new InvalidDataException("mission fallback rule limit");
            foreach(var op in group){
                token.ThrowIfCancellationRequested();
                var matches=merge.Selector(group.Key,op.pattern);
                foreach(string k in copies){
                    token.ThrowIfCancellationRequested();
                    if(r.Forced.Contains(k)||!matches(k))continue;
                    r.Paths[k].NativeCopies.Add(group.Key);
                    work.Add(k);
                }
            }
        }
        if(rules.Count>0){
            var targets=merge.stock.Resources().Select(p=>p.Key).Where(Target).ToList();
            foreach(var op in rules)merge.Request(op.layer,op.pattern,op.include,targets);
            work.UnionWith(merge.requests.Keys);
        }
        foreach(string key in work.OrderBy(s=>s,StringComparer.Ordinal)){
            token.ThrowIfCancellationRequested();
            bool exists=r.Paths.TryGetValue(key,out var entry);
            if(!exists)entry=new Entry{Key=key};
            merge.requests.TryGetValue(key,out var additions);
            if(additions==null&&!merge.stock.Contains(key)){
                entry.Explanation=T("新增任务没有原版基准，同路径保留最后一份。","No stock mission; using the last whole file.");
                continue;
            }
            try{
                string final=merge.Process(entry,additions);
                if(final==null)continue;
                var data=Files.Bytes(final);
                merge.CheckOutputSize(data);
                r.Paths[key]=entry;r.Patch.Add(key,data);
            }catch(Exception e)when(Comparable(e)){
                if(additions!=null||entry.NativeCopies.Count>0){
                    var owners=entry.NativeCopies.Union(additions?.Select(a=>a.layer)??Enumerable.Empty<int>());
                    var sources=owners.Select(i=>r.Mods[i].Id+" "+r.ExtensionSource(i,key));
                    throw new InvalidDataException(string.Join(", ",sources)+": "+key+" · "+e.Message,e);
                }
                entry.Fallback=true;r.Fallback++;
                entry.MissionNote=T("无安全合并方式，保留最后一份任务：","Cannot merge reliably. Keeping the last mission: ")+e.Message;
                merge.Report(entry,"fallback",entry.MissionNote);
            }
        }
        merge.Finish();
    }
}
}
