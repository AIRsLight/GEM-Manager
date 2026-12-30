using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using static GEM.Texts;

namespace GEM {
partial class Main {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct OpenAsInfo { public string File,ClassName; public uint Flags; }
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHOpenWithDialog(IntPtr owner,ref OpenAsInfo info);
    static bool UseDefaultViewer(string ext)=>Regex.IsMatch(ext,
        @"^\.(png|jpe?g|gif|bmp|webp|tga|dds|tiff?|txt|md|json|wav|ogg|mp3|flac|mp4|avi|webm|pdf|po|pot|ply|mdl|anm|vol)$",RegexOptions.CultureInvariant);
    static string PreviewExtension(Resource file){
        var ext=Path.GetExtension(file.Member??file.Disk).ToLowerInvariant();
        if(!Regex.IsMatch(ext,@"^\.[a-z0-9_+-]{1,24}$")||
            Regex.IsMatch(ext,@"^\.(exe|com|dll|bat|cmd|ps1|psm1|psd1|vbs|vb|vbe|scr|sys|pif|js|jse|wsf|wsh|hta|jar|msi|msp|msc|cpl|reg|url|lnk|scf|appref-ms|application|gadget|inf|chm|search-ms|library-ms)$"))
            return ".txt";
        return ext;
    }
    static string ExternalPath(Resource file,string extension){
        Files.Check(file.Disk);
        if(file.Member==null&&string.Equals(Path.GetExtension(file.Disk),extension,StringComparison.OrdinalIgnoreCase))
            return file.Disk;
        if(file.Size<0||file.Size>256L*1024*1024)
            throw Failure(msg=>new IOException(msg),"临时预览上限为 256 MiB。","Preview copy exceeds 256 MiB.");
        using var session=new PackageSession();
        var entry=file.Member==null?null:session.Archive(file.Disk).GetEntry(file.Member);
        if(file.Member!=null&&entry?.Length!=file.Size||file.Member==null&&new FileInfo(file.Disk).Length!=file.Size)
            throw Failure(msg=>new InvalidDataException(msg),"资源已变化，请重新审查。","Resource changed. Rescan.");
        using Stream source=entry==null?File.OpenRead(file.Disk):entry.Open();
        string path=Path.Combine(Path.GetTempPath(),"GEM-preview-"+Guid.NewGuid().ToString("N")+extension);
        var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try{
            using(output){
                var buf=new byte[81920];
                long left=file.Size;
                while(left>0){
                    int n=source.Read(buf,0,(int)Math.Min(buf.Length,left));
                    if(n==0)throw new EndOfStreamException(file.Origin);
                    output.Write(buf,0,n);left-=n;
                }
                if(source.ReadByte()!=-1)throw new InvalidDataException(file.Origin);
            }
            return path;
        }catch{File.Delete(path);throw;}
    }
    async Task OpenExternal(Window owner,Resource file,TextBlock detail){
        try{
            var ext=PreviewExtension(file);
            var path=await Task.Run(()=>ExternalPath(file,ext));
            if(path!=file.Disk){
                var stamp=File.GetLastWriteTimeUtc(path);
                void Cleanup(){
                    try{if(File.GetLastWriteTimeUtc(path)==stamp)File.Delete(path);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
                if(!owner.IsVisible){Cleanup();return;}
                Win.Closed+=(s,e)=>Cleanup();
                detail.Text=file.Origin+"\n"+(ext!=Path.GetExtension(file.Member??file.Disk).ToLowerInvariant()
                    ?T("仅以文本副本查看：","Text-only copy: "):T("临时副本：","Temporary copy: "))+path;
            }
            if(owner.IsVisible)OpenViewer(owner,path,ext);
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){}
        catch(Exception ex){LogFailure("Open external file",ex,file.Origin);detail.Text=ex.Message;}
    }
    static void OpenViewer(Window owner,string path,string ext){
        if(UseDefaultViewer(ext)){
            try{
                using var process=Process.Start(new ProcessStartInfo(path){UseShellExecute=true,Verb="open"});
                return;
            }catch(Win32Exception e) when(e.NativeErrorCode==1155||e.NativeErrorCode==31){}
        }
        var info=new OpenAsInfo{File=path,Flags=4}; // OAIF_EXEC, no change to associations
        int hr=SHOpenWithDialog(new WindowInteropHelper(owner).Handle,ref info);
        if(hr!=unchecked((int)0x800704C7))Marshal.ThrowExceptionForHR(hr);
    }
}
}
