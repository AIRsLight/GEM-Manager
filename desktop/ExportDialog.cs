using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static GEM.Texts;

namespace GEM {
partial class Main {
    static string ExportBlocked(Row row){
        var m=row.Item;
        if(row.IsPatch||m.Patch)return T("不能导出已生成的合并补丁。","Generated merge patches cannot be exported.");
        if(m.HasManifest)return T("该模组已包含扩展脚本。","This mod already contains extension scripts.");
        if(m.Issue!=""||!Directory.Exists(m.Root))return T("无法完整读取模组。","The mod cannot be read in full.");
        return null;
    }
    void ExportSelected(Row row){
        if(busy||ExportBlocked(row)!=null)return;
        var m=row.Item;
        var dlg=Dialog(T("导出扩展包","Export extension"),600,0);
        var panel=new StackPanel{Margin=new Thickness(22)};dlg.Content=panel;
        var title=Caption(m.Name);title.FontSize=18;title.FontWeight=FontWeights.SemiBold;
        panel.Children.Add(title);
        panel.Children.Add(Caption(T("只转换这个模组。对照本机原版生成增量指令，保留新增资源及无法安全转换的脚本。不会修改原模组或当前排序。",
            "Only this mod is converted. New assets and scripts that cannot be converted safely stay native. The source and load order are unchanged.")));
        var keep=new CheckBox{Content=T("保留原生兼容副本（扩展优先）","Keep native fallback copies (extensions first)"),
            Margin=new Thickness(4,10,4,3),IsChecked=false};
        panel.Children.Add(keep);
        var mode=Caption("");
        void UpdateMode()=>mode.Text=keep.IsChecked==true?
            T("不使用管理器也能读取原生脚本。开启合并后，同一文件只按扩展脚本处理。","Native scripts remain usable without the manager. Merging uses only the extension rules for those files."):
            T("仅保存已转换脚本的增量指令。使用时请勾选「生成合并补丁」。","Only the changes to converted scripts are saved. Enable Build merge patch to use them.");
        keep.Click+=(s,e)=>UpdateMode();UpdateMode();panel.Children.Add(mode);
        var hint=Caption(T("条件补丁需手写。文件夹可放入 mods，ZIP 需解压。请停用原模组再启用副本。",
            "Conditions must be written by hand. Place the folder in mods, or unpack the ZIP. Disable the original before enabling this copy."));
        panel.Children.Add(hint);
        var progress=new ProgressBar{Height=4,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(0,12,0,8)};
        panel.Children.Add(progress);
        var status=Caption(T("保存到新位置，不覆盖已有文件。","Choose a new destination. Existing files will not be overwritten."));
        status.MaxHeight=130;panel.Children.Add(status);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var folder=new Button{Content=T("保存为文件夹…","Save folder…")};
        var zip=new Button{Content=T("保存 ZIP…","Save ZIP…")};
        var close=new Button{Content=T("取消","Cancel")};
        actions.Children.Add(folder);actions.Children.Add(zip);actions.Children.Add(close);panel.Children.Add(actions);
        CancellationTokenSource task=null;
        dlg.Closing+=(s,e)=>{if(task!=null){task.Cancel();e.Cancel=true;}};
        close.Click+=(s,e)=>dlg.Close();
        async void Save(bool archive){
            if(task!=null)return;
            string stem=Regex.Replace(m.Name,@"[^\w -]+","_").Trim();
            if(stem.Length>58)stem=stem.Substring(0,58);
            string destination=PickPath(dlg,archive?Pick.Zip:Pick.Folder,stem+"_EXT"+(archive?".zip":""));
            if(destination==null)return;
            bool compatible=keep.IsChecked==true;
            keep.IsEnabled=folder.IsEnabled=zip.IsEnabled=false;progress.Visibility=Visibility.Visible;
            var job=new CancellationTokenSource();task=job;
            var updates=new Progress<string>(s=>{if(task==job)status.Text=s;});
            try{
                status.Text=T("索引本机原版和源模组…","Indexing game and mod…");
                var output=await Task.Run(()=>ExtensionExport.Run(game,m,destination,archive,updates,job.Token,compatible));
                title.Text=T("扩展包已保存","Extension saved");
                status.Text=output.Summary+"\n"+destination+"\n"+T("详细清单：gem-export.txt","Report: gem-export.txt");
                status.ToolTip=status.Text;
                folder.Visibility=zip.Visibility=Visibility.Collapsed;
                Tell(title.Text+" · "+destination);
                Record("Export extension",m.Id+"  ·  "+output.EnglishSummary);
            }catch(OperationCanceledException){status.Text=T("已取消导出。","Export cancelled.");}
            catch(Exception e){LogFailure("Export extension",e,m.Id);status.Text=T("导出失败：","Export failed: ")+e.Message;status.ToolTip=status.Text;}
            finally{
                job.Dispose();task=null;
                folder.IsEnabled=zip.IsEnabled=true;
                keep.IsEnabled=folder.Visibility==Visibility.Visible;
                progress.Visibility=Visibility.Collapsed;
                close.Content=T("关闭","Close");
            }
        }
        folder.Click+=(s,e)=>Save(false);zip.Click+=(s,e)=>Save(true);
        dlg.ShowDialog();
    }
}
}
