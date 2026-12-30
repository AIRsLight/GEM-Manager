using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using static GEM.Texts;

namespace GEM {
partial class Review {
    // Never resolve paths supplied by the manifest. Rebuild it from the directory
    // and verify the content-derived name, including patches from older builds.
    static bool OriginalPatch(string dir,string name){
        var files=new Dictionary<string,string>(StringComparer.Ordinal);
        bool Visit(DirectoryInfo folder){
            bool any=false;
            foreach(var entry in folder.EnumerateFileSystemInfos()){
                if((entry.Attributes&FileAttributes.ReparsePoint)!=0)return false;
                any=true;
                string path=Files.Relative(dir,entry.FullName);
                if(entry is DirectoryInfo child){
                    if(path!="resource"&&!path.StartsWith("resource/",StringComparison.Ordinal)||!Visit(child))return false;
                }else if(path.StartsWith("resource/",StringComparison.Ordinal)){
                    files.Add(path.Substring(9),Files.Hash(Files.Read(entry.FullName)));
                }else if(path!="mod.info"&&path!="gem-patch.json")return false;
            }
            return any;
        }
        Files.Check(dir);
        if(!Visit(new DirectoryInfo(dir))||files.Count==0)return false;
        string marker=Manifest(files);
        if(!Files.Read(Path.Combine(dir,"gem-patch.json")).SequenceEqual(Files.Bytes(marker)))return false;
        byte[] info=Files.Read(Path.Combine(dir,"mod.info"));
        string release=Regex.Match(Files.Utf.GetString(info),"minGameVersion \"(any|[0-9]+\\.[0-9]+)\"").Groups[1].Value;
        return release!=""&&NameFor(release=="any"?null:release,marker)==name&&
            (info.SequenceEqual(PatchInfo(name,release,true))||info.SequenceEqual(PatchInfo(name,release,false)));
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileOperation {
        public IntPtr owner;
        public uint operation;
        public string from,to;
        public ushort flags;
        public int aborted;
        public IntPtr mappings,title;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHFileOperation(ref FileOperation op);

    static void Recycle(string dir){
        // FO_DELETE, FOF_ALLOWUNDO | SILENT | NOCONFIRMATION | NOERRORUI.
        var op=new FileOperation{operation=3,from=dir+"\0\0",flags=0x40|0x04|0x10|0x400};
        if(SHFileOperation(ref op)!=0||op.aborted!=0||Directory.Exists(dir))
            throw Failure(msg=>new IOException(msg),"无法移到回收站。","Could not recycle the patch folder.");
    }

    public static (Profile updated,string notice) Uninstall(string game,Profile before,string id,IEnumerable<string> profiles=null){
        if(id==null||!Files.PatchId.IsMatch(id)||!string.Equals(before.Order.LastOrDefault(),id,StringComparison.OrdinalIgnoreCase))
            throw Failure(msg=>new InvalidDataException(msg),"末位不是指定的合并补丁，请重新读取配置。","The patch is no longer last. Reload the profile.");
        string name=id.Substring("local/".Length);
        string mods=Path.GetFullPath(Path.Combine(game,"mods")),dir=Path.Combine(mods,name);
        // Detach only the saved tail. Never commit a draft or delete a referenced
        // folder if the profile changed or could not be backed up.
        var updated=before.Save(before.Order.Take(before.Order.Count-1).ToList());
        try{
            Files.Check(mods);
            if(!Directory.Exists(dir))return (updated,null);
            foreach(var path in (profiles??Files.Profiles()).Append(before.PathName).Distinct(StringComparer.OrdinalIgnoreCase))
                if(Profile.Open(path).Order.Contains(id,StringComparer.OrdinalIgnoreCase))
                    return (updated,T("其他配置仍在使用，已保留补丁目录：","Still referenced by a profile. Folder retained: ")+dir);
            if(!OriginalPatch(dir,name))
                return (updated,T("补丁内容与生成时不一致，已保留目录：","Patch contents changed. Folder retained: ")+dir);
            Profile.EnsureClosed();
            Recycle(dir);
            return (updated,null);
        }catch(Exception ex){
            return (updated,T("未能安全清理补丁目录：","Could not safely remove the patch folder: ")+dir+"\n"+ex.Message);
        }
    }
}
}
