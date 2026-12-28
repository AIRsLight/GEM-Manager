using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace GEM {
static class ModDisplay {
    // Read only the installed-item section. TimeLastUpdated, timetouched and latest_timeupdated
    // refer to different things and must not be used as an item's installed update date.
    public static Dictionary<string,DateTime> Installed(string game){
        var map=new Dictionary<string,DateTime>(StringComparer.Ordinal);
        if(string.IsNullOrEmpty(game))return map;
        string acf=Path.GetFullPath(Path.Combine(game,@"..\..\workshop\appworkshop_400750.acf"));
        if(!File.Exists(acf))return map;
        try{
            string body=Files.Utf.GetString(Files.Read(acf));
            var section=Regex.Match(body,@"(?i)""WorkshopItemsInstalled""\s*\{");
            if(!section.Success)return map;
            int pos=section.Index+section.Length;
            var item=new Regex(@"\G\s*""([0-9]+)""\s*\{([^{}]*)\}");
            var updated=new Regex(@"(?i)""timeupdated""\s*""([0-9]+)""");
            for(var m=item.Match(body,pos);m.Success;m=m.NextMatch()){
                var t=updated.Match(m.Groups[2].Value);
                if(t.Success&&long.TryParse(t.Groups[1].Value,out long seconds)&&seconds>0&&seconds<=253402300799)
                    map[m.Groups[1].Value]=DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
            }
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException){}
        return map;
    }
    static readonly string[] preferred={"preview","cover","thumbnail","thumb","logo","workshop","icon","mod","image"};
    static readonly HashSet<string> extensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".bmp",".gif"};
    public static BitmapSource Cover(string root){
        try{
            var images=Directory.EnumerateFiles(root).Where(f=>extensions.Contains(Path.GetExtension(f))).ToArray();
            int Rank(string path){
                string stem=Path.GetFileNameWithoutExtension(path);
                int i=Array.FindIndex(preferred,s=>stem.Equals(s,StringComparison.OrdinalIgnoreCase));
                if(i>=0)return i;
                if(stem.Equals(Path.GetFileName(root),StringComparison.OrdinalIgnoreCase))return preferred.Length;
                return int.MaxValue;
            }
            foreach(var path in images.Where(f=>images.Length==1||Rank(f)!=int.MaxValue).OrderBy(Rank).ThenBy(f=>f,StringComparer.Ordinal)){
                var image=Thumbnail(path);
                if(image!=null)return image;
            }
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException){}
        return null;
    }
    // Decode a small frozen bitmap on the catalog worker, without keeping the mod file open.
    static BitmapSource Thumbnail(string path){
        try{
            Files.Check(path);
            using var stream=File.OpenRead(path);
            if(stream.Length<8||stream.Length>8388608)return null;
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            var frame=decoder.Frames[0];
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<=0||h<=0||w>8192||h>8192||(long)w*h>16777216)return null;
            stream.Position=0;
            var bmp=new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption=BitmapCacheOption.OnLoad;
            bmp.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource=stream;
            if(w>=h)bmp.DecodePixelWidth=Math.Min(w,192);
            else bmp.DecodePixelHeight=Math.Min(h,192);
            bmp.EndInit();bmp.Freeze();return bmp;
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException||
            e is FormatException||e is InvalidOperationException||e is NotSupportedException||e is System.Runtime.InteropServices.COMException){}
        return null;
    }
    static readonly string[] colors={"#274659","#384564","#28504E","#534261","#504330","#354D64","#543B41","#335046"};
    public static string Tint(string id){
        uint n=17;
        foreach(char c in id)n=unchecked(n*31+c);
        return colors[n%colors.Length];
    }
    public static string Initials(string title){
        string name=Regex.Replace(title,@"^\s*(?:\[[^\]]{1,30}\]|\(mod\))\s*","",RegexOptions.IgnoreCase);
        var words=Regex.Matches(name,@"[\p{L}\p{Nd}]+");
        if(words.Count==0)return "?";
        string first=words[0].Value;
        if(first.All(char.IsDigit))return first.Substring(0,Math.Min(4,first.Length));
        if(first.Length>1&&first[0]>255)return first.Substring(0,2);
        if(words.Count==1)return first.Substring(0,Math.Min(2,first.Length)).ToUpperInvariant();
        return string.Concat(words.Cast<Match>().Take(3).Select(w=>char.ToUpperInvariant(w.Value[0])));
    }
}
}
