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
    [StructLayout(LayoutKind.Sequential)] struct Report {public uint Conflicts,Fallback,Registrations,Outputs;}
    delegate IntPtr Create();
    delegate void Release(IntPtr handle);
    delegate int ReadLayer(IntPtr ctx,uint layer,string path,out Layer data);
    delegate int Apply(IntPtr store,ulong revision,uint mode,[In]Layer[] layers,uint count,ReadLayer read,IntPtr ctx,out Report report);
    delegate IntPtr Acquire(IntPtr store,ulong revision);
    delegate int Write(IntPtr ctx,string path,Layer data);
    delegate int Visit(IntPtr view,Write emit,IntPtr ctx);
    delegate int Decision(IntPtr view,string path);
    Decision decision;
    public int Rule(string key)=>decision(view,key);
    string dll;
    IntPtr module,store,view;
    readonly List<IntPtr> blocks=new List<IntPtr>();
    StockIndex stock;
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
    Layer Index(Dictionary<string,Resource> scripts){
        var names=scripts.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToList();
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
    int Read(IntPtr ctx,uint index,string key,out Layer data){
        data=default;
        try{
            byte[] bytes;
            if(index>0) bytes=session.Read(files[(int)index-1][key]);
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
    public Dictionary<string,byte[]> Merge(string game,List<Dictionary<string,Resource>> scripts,PackageSession packages,out int fallback,System.Threading.CancellationToken token){
        Open();files=scripts;session=packages;
        stock=StockIndex.Get(game,token);
        token.ThrowIfCancellationRequested();
        Layer[] layers=files.Select(Index).ToArray();
        int rc=Symbol<Apply>("reapply")(store,1,1,layers,(uint)layers.Length,Read,IntPtr.Zero,out var report);
        if(error!=null)throw error;
        if(rc!=0&&rc!=1)throw new InvalidDataException(T("无法合并，请检查脚本或取消合并。","Cannot merge. Check scripts or disable merging.")+" GEMCore: "+rc);
        view=Symbol<Acquire>("acquire_for")(store,1);
        decision=Symbol<Decision>("decision");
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
