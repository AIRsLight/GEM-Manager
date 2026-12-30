using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    static (string name,string tone) FileKind(Resource file){
        string path=(file.Virtual??file.Path).Replace('\\','/').ToLowerInvariant();
        string ext=Path.GetExtension(path);
        if(path=="mod.info")return (T("模组信息","Mod info"),Yellow);
        if(path==ModSettings.SchemaPath)return (T("扩展配置","EXT settings"),Yellow);
        if(path==Packages.Manifest)return (T("扩展清单","EXT manifest"),Yellow);
        if(Packages.IsRule(path))return (T("扩展脚本","EXT rule"),Yellow);
        if(path.StartsWith("extensions/",StringComparison.Ordinal)&&file.Key!=null)return (T("扩展片段","EXT fragment"),Yellow);
        if(path.StartsWith("resource/set/stuff/",StringComparison.Ordinal)&&file.Key!=null)return (T("物品定义","Item"),Green);
        switch(ext){
            case ".mi":return (T("任务","Mission"),Green);
            case ".def":return (T("实体定义","Entity"),Green);
            case ".ext":return (T("属性扩展","Properties"),Green);
            case ".inc":return (T("导入片段","Include"),Green);
            case ".reg":return (T("注册表","Registry"),Green);
            case ".set":return (T("设置","Settings"),Green);
            case ".mdl":case ".ply":return (T("模型","Model"),Blue);
            case ".vol":return (T("碰撞体","Volume"),Blue);
            case ".anm":case ".ani":return (T("动画","Animation"),Blue);
            case ".mtl":return (T("材质","Material"),Blue);
            case ".dds":case ".tga":case ".tex":return (T("贴图","Texture"),Blue);
            case ".bmp":case ".png":case ".jpg":case ".jpeg":case ".gif":case ".webp":return (T("图片","Image"),Blue);
            case ".wav":case ".mp3":case ".ogg":case ".flac":return (T("音频","Audio"),Blue);
            case ".po":case ".pot":case ".mo":return (T("本地化","Translation"),Yellow);
            case ".txt":case ".md":return (T("文本","Text"),Dim);
            case ".lua":case ".xml":case ".json":return (ext.Substring(1).ToUpperInvariant(),Green);
            default:
                if(file.Key!=null)return (T("GEM 脚本","GEM script"),Green);
                return (Regex.IsMatch(ext,@"^\.[a-z0-9]{1,10}$")?ext.Substring(1).ToUpperInvariant():T("未知","Unknown"),Dim);
        }
    }
    static string FileInfoLabel(FileRow row)=>FileKind(row.File).name+"  ·  "+
        (row.Size<1024?row.Size+" B":(row.Size/1024d).ToString("N1")+" KB");
    static Border FileTag(string text,string tone,string tip){
        return new Border{
            Background=ColorBrush("#20"+tone.Substring(1)),CornerRadius=new CornerRadius(4),
            Margin=new Thickness(6,1,0,1),Padding=new Thickness(6,1,6,1),VerticalAlignment=VerticalAlignment.Center,
            ToolTip=tip,Child=new TextBlock{Text=text,FontSize=12,Foreground=ColorBrush(tone)}
        };
    }
    static string SourceTip(Review review,Entry entry){
        if(!entry.Conflict)return T("该文件在最终结果中唯一","This file has a single source in the final result.");
        string Line(int i){
            var mod=review.Mods[i];
            return (i+1).ToString("00")+"  "+mod.Name+"  ["+mod.Id+"]";
        }
        return T("冲突来源（优先级从低到高）","Sources (low to high priority)")+"\n"+string.Join("\n",entry.AllSources.Select(Line));
    }
    static string ResolutionTip(Entry entry,bool output){
        if(output)return entry.NewInPatch?T("补丁新增了该文件。","The patch adds this file."):
            T("补丁替换了原有文件。","The patch replaces the existing file.");
        if(entry.Keep)return entry.Identical?T("文件内容一致，无需合并。","The files are identical. No merge is needed."):
            T("保留原文件，不做修改。","The original file is kept unchanged.");
        if(entry.Forced)return T("按你的设置，只使用优先级最高的文件。","Your rule keeps only the highest-priority file.");
        if(entry.MergeFailed)return Entry.FailedTip;
        if(!entry.Merged)return T("使用优先级最高的文件。","The highest-priority file is used.");
        // Different compares only active full files, excluding masked compatibility copies.
        bool extension=entry.Extensions.Length>0;
        string text=!extension||entry.Different?T("已合并对相同文件的更改","Changes to the same file have been merged."):"";
        if(extension)text+=(text.Length==0?"":"\n")+T("已合并扩展修改","Extension changes have been merged.");
        if(entry.Partial)text+="\n"+T("冲突部分按优先级取舍","Higher priority wins for conflicting changes.");
        return text;
    }
    static TreeViewItem Leaf(string name,object data,Entry entry,Review review,bool output){
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new TextBlock{Text=name,Foreground=System.Windows.Media.Brushes.White,MaxWidth=data is FileRow?360:240,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        // File provenance is independent of competing providers and the patch decision.
        bool added=entry!=null&&review?.Stock!=null?review.Stock.AddedByMod("resource/"+entry.Key):data is FileRow row&&row.AddedByMod;
        if(added){
            var marker=new TextBlock{Name="NewFileMarker",Text=T("新增","New"),ToolTip=T("模组添加的新文件","New file added by a mod"),
                FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=ColorBrush("#CFBBFF"),
                Margin=new Thickness(7,0,1,0),VerticalAlignment=VerticalAlignment.Center};
            line.Children.Add(marker);
        }
        if(entry!=null){
            int n=entry.SourceCount;
            var conflict=FileTag(n>1?T(n+"冲突",n+" sources"):T("无冲突","No conflicts"),n>1?Yellow:Dim,
                SourceTip(review,entry));
            ToolTipService.SetShowDuration(conflict,30000);
            line.Children.Add(conflict);
            string tone=output?(entry.NewInPatch?Green:Blue):entry.Keep?Dim:entry.Forced?Blue:
                entry.Merged&&!entry.Partial?Green:Yellow;
            line.Children.Add(FileTag(output?entry.PatchStatus:entry.Resolution,tone,ResolutionTip(entry,output)));
        }
        return new TreeViewItem{Header=line,Tag=data};
    }
}
}
