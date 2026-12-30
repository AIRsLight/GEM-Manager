using System;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Linq;
using static GEM.Texts;

namespace GEM {
sealed partial class Core : IDisposable {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
    static extern IntPtr GetProcAddress(IntPtr module,string symbol);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    [StructLayout(LayoutKind.Sequential)] struct Layer { public IntPtr Data;public uint Count; }
    [StructLayout(LayoutKind.Sequential)] struct Report {public uint Conflicts,Fallback,Includes,Outputs;}
    delegate IntPtr Create();
    delegate void Release(IntPtr handle);
    delegate int ReadLayer(IntPtr ctx,uint layer,string path,out Layer data);
    delegate int Query(IntPtr ctx,uint layer,string kind,Layer argument);
    delegate int Counts(IntPtr view,uint layer,out int matched,out int skipped);
    delegate int Expand(IntPtr ctx,uint layer,string pattern,int copiesOnly,Layer created,out Layer result);
    delegate int Apply(IntPtr store,ulong revision,uint mode,[In]Layer[] layers,uint count,ReadLayer read,IntPtr ctx,out Report report,Query query,Layer overrides,Expand expand);
    delegate IntPtr Acquire(IntPtr store,ulong revision);
    delegate int Write(IntPtr ctx,string path,Layer data);
    delegate int Visit(IntPtr view,Write emit,IntPtr ctx);
    delegate int MissionRule(IntPtr ctx,uint layer,string pattern,string include);
    delegate int MissionVisit(IntPtr view,MissionRule emit,IntPtr ctx);
    delegate int FallbackFile(IntPtr ctx,uint layer,string path);
    delegate int FallbackVisit(IntPtr view,FallbackFile emit,IntPtr ctx);
    internal readonly List<(int layer,string pattern,string include)> Missions=new List<(int,string,string)>();
    delegate int Decision(IntPtr view,string path);
    delegate int Sources(IntPtr view,string path,[Out] uint[] ids,uint capacity);
    delegate int Diagnostic(IntPtr store,[Out] byte[] text,uint capacity);
    delegate int ConvertScript(string key,Layer original,Layer edited,[Out] byte[] result,uint capacity);
    delegate int CompareScript(Layer a,Layer b);
    ConvertScript converter;
    CompareScript comparer;
    byte[] declaration;
    static int Pinned(byte[] a,byte[] b,Func<Layer,Layer,int> call){
        var first=GCHandle.Alloc(a,GCHandleType.Pinned);
        try{
            var second=GCHandle.Alloc(b,GCHandleType.Pinned);
            try{return call(new Layer{Data=first.AddrOfPinnedObject(),Count=(uint)a.Length},
                new Layer{Data=second.AddrOfPinnedObject(),Count=(uint)b.Length});}
            finally{second.Free();}
        }finally{first.Free();}
    }
    public string Delta(string key,byte[] original,byte[] edited){
        if(module==IntPtr.Zero)Open();
        converter??=Symbol<ConvertScript>("export_rule");
        declaration??=new byte[512*1024];
        int n=Pinned(original,edited,(a,b)=>converter(key,a,b,declaration,(uint)declaration.Length));
        return n==1?"":n>2&&n<=declaration.Length?Files.Utf.GetString(declaration,0,n):null;
    }
    public bool Equivalent(byte[] left,byte[] right){
        if(module==IntPtr.Zero)Open();
        comparer??=Symbol<CompareScript>("compare_script");
        return Pinned(left,right,(a,b)=>comparer(a,b))==0;
    }
    readonly uint[] extensions=new uint[1024];
    Sources sources;
    public int[] Contributors(string key){
        int n=sources(view,key,extensions,(uint)extensions.Length);
        if(n<0||n>extensions.Length)throw new InvalidDataException("GEMCore: extension sources");
        return extensions.Take(n).Select(x=>checked((int)x-1)).ToArray();
    }
    delegate int Notes(IntPtr view,string path,out Layer notes);
    Notes notes;
    public string MacroNotes(string key){
        int rc=notes(view,key,out var text);
        if(rc==1)return null;
        if(rc!=0||text.Count>4096)throw new InvalidDataException("GEMCore: macro notes");
        var bytes=new byte[text.Count];
        Marshal.Copy(text.Data,bytes,0,bytes.Length);
        return Encoding.UTF8.GetString(bytes);
    }
    Decision decision;
    public int Rule(string key)=>decision(view,key);
    string dll;
    IntPtr module,store,view;
    readonly List<IntPtr> blocks=new List<IntPtr>();
    StockIndex stock;
    public bool HasStockFile(string key)=>stock.Contains(key);
    List<Dictionary<string,Resource>> files;
    PackageSession session;
    readonly Dictionary<string,byte[]> outputs=new Dictionary<string,byte[]>();
    Exception error;
    GCHandle buffer;
    D Symbol<D>(string name) where D:Delegate => Marshal.GetDelegateForFunctionPointer<D>(GetProcAddress(module,"gem_"+name));
    void Open(){
        // Only this build's embedded image is allowed. Never search mod or game directories.
        dll=Path.Combine(Path.GetTempPath(),"gem-"+Guid.NewGuid().ToString("N")+".dll");
        using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("GEMCore.dll"))
        using(var file=new FileStream(dll,FileMode.CreateNew,FileAccess.Write,FileShare.None)) src.CopyTo(file);
        using(var guard=File.Open(dll,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(Files.Hash(Files.Read(dll))!=Digest)throw new InvalidDataException("GEMCore");
            module=LoadLibraryEx(dll,IntPtr.Zero,0x800);
            if(module==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        store=Symbol<Create>("create")();
        if(store==IntPtr.Zero)throw new InvalidOperationException("GEMCore");
    }
    Layer Index(IEnumerable<string> scripts){
        var names=scripts.Where(k=>!MissionMerge.IsMi(k)).OrderBy(k=>k,StringComparer.Ordinal).ToList();
        if(names.Count==0)return default;
        int bytes=checked(names.Count*IntPtr.Size+names.Sum(s=>s.Length+1));
        IntPtr block=Marshal.AllocHGlobal(bytes);
        blocks.Add(block);
        IntPtr cursor=block+names.Count*IntPtr.Size;
        for(int i=0;i<names.Count;i++){
            byte[] name=Encoding.ASCII.GetBytes(names[i]+"\0");
            Marshal.WriteIntPtr(block,i*IntPtr.Size,cursor);
            Marshal.Copy(name,0,cursor,name.Length);
            cursor+=name.Length;
        }
        return new Layer{Data=block,Count=(uint)names.Count};
    }
    readonly Dictionary<uint,ModSettings> settings=new Dictionary<uint,ModSettings>();
    // Mission fragments and ordinary rules must see the very same settings snapshot.
    internal byte[] ExpandExtension(int layer,byte[] bytes){
        settings.TryGetValue((uint)layer+1,out var options);
        return ModSettings.Expand(bytes,options);
    }
    int Read(IntPtr ctx,uint index,string key,out Layer data){
        data=default;
        try{
            byte[] bytes;
            if(index>0){
                bytes=session.Read(files[(int)index-1][key]);
                if(key.StartsWith("extensions/",StringComparison.Ordinal))bytes=ExpandExtension((int)index-1,bytes);
            }
            else{
                if(stock.Ambiguous(key))return 2;
                if(!stock.Find(key,out var entry))return 1;
                bytes=session.Read(entry);
            }
            if(buffer.IsAllocated)buffer.Free();
            buffer=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            data=new Layer{Data=buffer.AddrOfPinnedObject(),Count=(uint)bytes.Length};
            return 0;
        }catch(Exception e){error=e;return -4;}
    }
    int Emit(IntPtr ctx,string key,Layer data){
        try{
            if(!Files.Script(key)||data.Count>8388608)throw new InvalidDataException(key);
            byte[] bytes=new byte[data.Count];
            Marshal.Copy(data.Data,bytes,0,bytes.Length);
            outputs.Add(key,bytes);
            return 0;
        }catch(Exception e){error=e;return -4;}
    }
    public Dictionary<string,byte[]> Merge(string game,Review review,PackageSession packages,out int fallback,System.Threading.CancellationToken token){
        Open();files=review.Layers;session=packages;
        stock=review.Stock=StockIndex.Get(game,token);
        token.ThrowIfCancellationRequested();
        Layer[] layers=files.Select(layer=>Index(layer.Keys)).ToArray();
        var enabled=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<review.Mods.Length;i++){
            var mod=review.Mods[i];
            enabled[mod.Id]=i+1;
            if(mod.HasOptions)settings.Add((uint)i+1,ModSettings.Load(mod));
        }
        // Index non-script assets only if a manifest asks for a non-stock path.
        var resources=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        int indexed=0;
        int Match(IntPtr ctx,uint layer,string kind,Layer argument){
            try{
                var data=new byte[argument.Count];
                Marshal.Copy(argument.Data,data,0,data.Length);
                var key=Files.Utf.GetString(data);
                if(kind=="config"){
                    if(!settings.TryGetValue(layer,out var options))
                        throw new InvalidDataException(review.Mods[(int)layer-1].Id+": missing "+ModSettings.SchemaPath);
                    return options.Match(key)?1:0;
                }
                if(kind=="stock")return stock.Contains(key)?1:0;
                if(kind=="file"){
                    if(stock.Contains(key))return 1;
                    while(indexed<layer){
                        token.ThrowIfCancellationRequested();
                        foreach(var asset in review.Inventories[indexed].Assets){
                            string v=asset.Virtual;
                            if(v.StartsWith("resource/",StringComparison.OrdinalIgnoreCase)&&!resources.ContainsKey(v))
                                resources.Add(v,indexed+1);
                        }
                        indexed++;
                    }
                    return resources.TryGetValue("resource/"+key,out int first)&&first<=layer?1:0;
                }
                if(kind!="mod"&&kind!="before")return -1;
                if(key.All(c=>c>='0'&&c<='9'))key="workshop/"+key;
                if(!System.Text.RegularExpressions.Regex.IsMatch(key,@"\A(workshop/[0-9]+|local/[\w -]+)\z",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant))return -1;
                return enabled.TryGetValue(key,out int id)&&(kind=="mod"||id<layer)?1:0;
            }catch(Exception e){error=e;return -1;}
        }
        // Only build the script index for a live bulk rule. Native layer N is
        // visible to N's manifest, but files first introduced later are not.
        HashSet<string> visible=null;
        int through=0;
        Layer previous=default;
        int ExpandScripts(IntPtr ctx,uint layer,string pattern,int copiesOnly,Layer created,out Layer result){
            result=default;
            try{
                token.ThrowIfCancellationRequested();
                int owner=checked((int)layer-1);
                var matches=PathPattern.Compile(pattern,review.Mods[owner].Id+" "+Packages.Manifest+": ",false);
                IEnumerable<string> candidates;
                if(copiesOnly!=0)candidates=files[owner].Keys.Where(Files.Script);
                else{
                    if(visible==null)visible=new HashSet<string>(stock.ScriptNames(token),StringComparer.Ordinal);
                    while(through<layer)visible.UnionWith(files[through++].Keys.Where(Files.Script));
                    for(int i=0;i<created.Count;i++){
                        var key=Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(created.Data,i*IntPtr.Size));
                        if(Files.Script(key))visible.Add(key);
                    }
                    candidates=visible;
                }
                var keys=new List<string>();
                foreach(string key in candidates){
                    token.ThrowIfCancellationRequested();
                    if(key=="set/interaction_entity/construction/placement.inc"||!matches(key))continue;
                    keys.Add(key);
                    if(keys.Count>4096)throw Failure(msg=>new InvalidDataException(msg),"脚本匹配超过 4096 个文件：","More than 4096 script matches: ",pattern);
                }
                if(previous.Data!=IntPtr.Zero){
                    blocks.Remove(previous.Data);
                    Marshal.FreeHGlobal(previous.Data);
                    previous=default;
                }
                result=previous=Index(keys);
                return 0;
            }catch(Exception ex){error=ex;return -1;}
        }
        int rc=Symbol<Apply>("reapply_with_patterns")(store,1,1,layers,(uint)layers.Length,Read,IntPtr.Zero,out var report,Match,Index(review.Forced),ExpandScripts);
        if(error is OperationCanceledException)throw error;
        if(rc!=0&&rc!=1){
            var text=new byte[4096];
            int n=Symbol<Diagnostic>("error_text")(store,text,(uint)text.Length);
            var detail=n>0?Encoding.UTF8.GetString(text,0,n):"";
            if(error!=null){
                if(!detail.Contains("extensions/"))throw error;
                throw new InvalidDataException($"GEMCore: {rc} {detail}: {error.Message}",error);
            }
            if(!English&&detail.Contains("register removed:"))
                detail=detail.Replace("register removed: use patch + append (include ...) instead","已移除 register，请改用 patch + append (include ...) 指定目标文件和节点。");
            throw Failure(msg=>new InvalidDataException(msg),"无法合并，请检查脚本或取消合并。","Cannot merge. Check scripts or disable merging."," GEMCore: "+rc+" "+detail);
        }
        if(error!=null)throw error;
        view=Symbol<Acquire>("acquire_for")(store,1);
        if(Symbol<FallbackVisit>("native_fallbacks")(view,(ctx,layer,path)=>{
            int i=(int)layer-1;
            if(path.StartsWith("map/",StringComparison.Ordinal)||path.StartsWith("regex:",StringComparison.Ordinal))
                review.MissionFallbacks.Add((i,path));
            else if(review.Paths.TryGetValue(path,out var entry))entry.NativeCopies.Add(i);
            else return -1;
            return 0;
        },IntPtr.Zero)!=0)throw new InvalidDataException("GEMCore: prefer_extension");
        var counts=Symbol<Counts>("when_counts");
        for(int i=0;i<layers.Length;i++){
            if(counts(view,(uint)i+1,out int hit,out int skipped)!=0)throw new InvalidDataException("GEMCore: conditions");
            if(hit+skipped>0)review.Conditions[i]=(hit,skipped);
        }
        decision=Symbol<Decision>("decision");
        notes=Symbol<Notes>("macro_notes");
        sources=Symbol<Sources>("extension_sources");
        if(Symbol<MissionVisit>("mission_rules")(view,(ctx,layer,pattern,include)=>{
            Missions.Add(((int)layer-1,pattern,include));return 0;
        },IntPtr.Zero)!=0)throw new InvalidDataException("GEMCore: mission rules");
        if(view==IntPtr.Zero||Symbol<Visit>("visit")(view,Emit,IntPtr.Zero)!=0||outputs.Count!=report.Outputs)throw error??new InvalidDataException("GEMCore");
        fallback=(int)report.Fallback;
        return outputs;
    }
    public void Dispose(){
        if(view!=IntPtr.Zero)Symbol<Release>("release")(view);
        if(store!=IntPtr.Zero)Symbol<Release>("destroy")(store);
        if(module!=IntPtr.Zero)FreeLibrary(module);
        if(buffer.IsAllocated)buffer.Free();
        foreach(var block in blocks)Marshal.FreeHGlobal(block);
        if(dll!=null)try{File.Delete(dll);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // Explain only conditions that can be checked against the exact inputs.
    public string Explain(Entry e,Mod[] mods,byte[] winner){
        if(stock.Ambiguous(e.Key))return T("多个原版包提供同一路径，无法确定比较基线。","Ambiguous stock package path.");
        if(!stock.Find(e.Key,out _))return Entry.FailedTip;
        if(e.Key=="set/registry/unit.reg"&&stock.Find(e.Key,out var original)){
            var token=new System.Text.RegularExpressions.Regex(@";[^\r\n]*|""(?:\\.|[^""\\])*""|[{}]");
            Dictionary<string,int> Counts(byte[] bytes){
                var counts=new Dictionary<string,int>();
                int depth=0;bool name=false;
                foreach(System.Text.RegularExpressions.Match m in token.Matches(Encoding.UTF8.GetString(bytes))){
                    string t=m.Value;
                    if(t[0]==';')continue;
                    if(t=="{"){name=++depth==2;continue;}
                    if(t=="}"){depth--;name=false;continue;}
                    if(!name)continue;
                    string key=t.Trim('"');name=false;
                    counts.TryGetValue(key,out int count);counts[key]=count+1;
                }
                return counts;
            }
            var baseline=Counts(session.Read(original));
            foreach(int i in e.Providers){
                var local=Counts(i==e.Last?winner:session.Read(files[i][e.Key]));
                var different=local.Where(p=>baseline.TryGetValue(p.Key,out int n)?
                    n!=p.Value&&(p.Value>1||n>1):p.Value>1).Take(6)
                    .Select(p=>p.Key+" ("+(baseline.TryGetValue(p.Key,out int n)?n:0)+" → "+p.Value+")").ToArray();
                if(different.Length>0)return mods[i].Name+T(" 与原版重名项次数不同（相同的额外副本可合并）："," has different occurrence counts (redundant copies can be merged): ")+string.Join(", ",different)+".";
            }
        }
        if(e.Key.EndsWith("/specialties.inc")&&System.Text.RegularExpressions.Regex.IsMatch(Encoding.UTF8.GetString(winner),@"(?m)^\s*\((include|define)\s"))
            return T("职业预设按宏名和字段合并。结果与末位相同，或含不支持的结构。","Specialties merge by definition and field. The result matches the last provider or the structure is unsupported.");
        return null;
    }
}
}
