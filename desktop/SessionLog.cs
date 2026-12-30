using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    const int LogCapacity=200;
    sealed class LogEvent {
        public DateTime At=DateTime.Now;
        public Severity Level;
        public string Time=>At.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        public string Label=>Level==Severity.Error?"Error":Level==Severity.Warning?"Warning":"Info";
        public string Tone=>Level==Severity.Error?Red:Level==Severity.Warning?Yellow:Blue;
        public string Action{get;set;}
        public string Summary{get;set;}
        public string Details;
        public string Report=>FormattableString.Invariant($"[{At:yyyy-MM-dd HH:mm:ss}] [{Label}] {Action}  ·  {Summary}")+(string.IsNullOrEmpty(Details)?"":"\n"+Details);
    }
    readonly ObservableCollection<LogEvent> events=new ObservableCollection<LogEvent>();
    bool unseenFailure;
    void LogCaption(){
        var button=B("Log");
        button.Content=unseenFailure?T("日志  •","Log  •"):T("日志","Log");
        button.Foreground=ColorBrush(unseenFailure?Red:Blue);
        button.ToolTip=T("查看本次会话的日志，复制或保存故障报告。","View session logs and copy or save a diagnostic report.");
    }
    static string TrimLog(string s,int length=8192)=>s.Length>length?s.Substring(0,length)+"…":s;
    string MaskLog(string value){
        if(string.IsNullOrEmpty(value))return "";
        string result=value.Replace("\r\n","\n").Replace('\r','\n');
        foreach(var pair in new[]{(path:profile,tag:"<profile>/options.set"),(path:game,tag:"<game>"),
            (path:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),tag:"<user>")}){
            if(string.IsNullOrWhiteSpace(pair.path))continue;
            foreach(string p in new[]{pair.path.Replace('/','\\'),pair.path.Replace('\\','/')})
                result=Regex.Replace(result,Regex.Escape(p),pair.tag,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        return Regex.Replace(result,@"(?i)(\bprofiles[\\/])\d+(?=[\\/]|$)","$1<id>");
    }
    static string ModLine(Mod mod,int number)=>"#"+number+"  "+TrimLog((mod.Name??mod.Id).Replace('\r',' ').Replace('\n',' '),160)+
        "  ["+mod.Id+"]"+(mod.HasManifest?" [EXT]":"")+(mod.Issue==""?"":" ["+mod.Issue+"]");
    string LogGameVersion=>mods.Build.Number==null?"unknown":mods.Build.Label;
    string LogContext(){
        var orderLines=ids.Select((id,i)=>mods.TryGetValue(id,out var m)?ModLine(m,i+1):"#"+(i+1)+"  "+id);
        return "GoH "+LogGameVersion+"  |  "+(K("Merge").IsChecked==true?"Merge":"Native")+
            "  |  "+(!DraftDirty?"Saved order":"Draft order")+
            "  |  "+(config==null?"Read-only":"Profile loaded")+
            (appliedPatch==null?"":"\nInstalled patch: "+appliedPatch)+
            (overrides.Count==0?"":"\nForced overrides:\n"+string.Join("\n",overrides.OrderBy(k=>k,StringComparer.Ordinal)))+
            "\nLoad order ("+ids.Count+", low → high):\n"+string.Join("\n",orderLines);
    }
    void Record(string action,string summary,Severity level=Severity.Hint,string details=null){
        var entry=new LogEvent{Action=action,Summary=MaskLog(TrimLog(summary)).Replace('\n',' '),Level=level,
            Details=MaskLog(TrimLog(details??"",65536))};
        events.Insert(0,entry);
        if(events.Count>LogCapacity)events.RemoveAt(events.Count-1);
        if(level==Severity.Error){unseenFailure=true;LogCaption();}
    }
    void LogFailure(string action,Exception error,string subject=null){
        string msg=DiagnosticMessage(error);
        var match=Regex.Match(msg,@"GEMCore:\s*-?\d+\s+#(\d+)\s+extensions/[^\r\n]+?\.gem\b");
        if(match.Success&&int.TryParse(match.Groups[1].Value,out int n)&&n>0&&n<=ids.Count&&mods.TryGetValue(ids[n-1],out var mod))
            subject=ModLine(mod,n);
        string summary=subject??error.GetType().Name;
        var reason=Regex.Match(msg,@"(?:missing selector|ambiguous selector|target not found)[^\r\n]*");
        if(reason.Success)summary+="  ·  "+reason.Value;
        else if(subject==null)summary=msg.Split('\n')[0];
        Record(action,summary,Severity.Error,error.GetType().Name+": "+TrimLog(msg)+"\n\n"+LogContext());
    }
    static string WindowsBuild(){
        const string key=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        try{
            var build=Registry.GetValue(key,"CurrentBuildNumber",null);
            var revision=Registry.GetValue(key,"UBR",null);
            if(build!=null)return "Windows build "+build+(revision==null?"":"."+revision);
        }catch(Exception e) when(e is System.Security.SecurityException||e is UnauthorizedAccessException||e is IOException){}
        return "Windows";
    }
    static readonly string platform=WindowsBuild();
    static string LogHeader=>"GEM Manager "+typeof(Main).Assembly.GetName().Version.ToString(3)+
        "  |  "+platform+"  |  "+(Environment.Is64BitProcess?"x64":"x86")+
        "  |  UI: "+(English?"en":"zh-CN");
    string Report(IEnumerable<LogEvent> entries)=>LogHeader+"\n\n"+string.Join("\n\n",entries.Select(e=>e.Report));

    void ShowLog(){
        var dlg=Dialog(T("会话日志","Session log"),990,688);
        var panel=new DockPanel{Margin=new Thickness(17)};dlg.Content=panel;
        var tools=new DockPanel{Margin=new Thickness(0,0,0,11)};Docked(panel,tools);
        var level=new ComboBox{Width=158,Margin=new Thickness(10,0,0,0)};
        Choices(level,new[]{T("全部记录","All events"),T("错误和警告","Errors & warnings"),T("仅错误","Errors only")},0);
        Docked(tools,level,Dock.Right);
        var search=new TextBox{ToolTip=T("搜索模组、路径、错误或其他内容","Search mods, paths, errors or details")};
        var input=new Grid();input.Children.Add(search);
        var placeholder=Caption(T("搜索日志、模组或文件路径","Search log, mods or file paths"));
        placeholder.IsHitTestVisible=false;placeholder.Foreground=ColorBrush(Dim);placeholder.Margin=new Thickness(10,0,0,0);
        input.Children.Add(placeholder);tools.Children.Add(input);
        var footer=new DockPanel{Margin=new Thickness(0,14,0,0)};Docked(panel,footer,Dock.Bottom);
        var copy=Primary(T("复制故障报告","Copy report"));copy.Name="CopyReport";
        var save=new Button{Content=T("保存日志…","Save log…"),Name="SaveLog"};
        var copyAll=new Button{Content=T("复制全部","Copy all")};
        Docked(footer,copy,Dock.Right);Docked(footer,copyAll,Dock.Right);Docked(footer,save,Dock.Right);
        var info=Caption("");info.Foreground=ColorBrush(Dim);info.Margin=new Thickness(0,0,8,0);footer.Children.Add(info);
        var body=new Grid();panel.Children.Add(body);
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=76});
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(12)});
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1.12,GridUnitType.Star),MinHeight=80});
        var list=new ListBox{ItemTemplate=(DataTemplate)Win.Resources["LogRow"],Background=ColorBrush("#171F29"),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#344354")};
        ScrollViewer.SetCanContentScroll(list,true);
        body.Children.Add(list);
        var splitter=new GridSplitter{Height=4,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,
            ResizeDirection=GridResizeDirection.Rows,Background=ColorBrush("#344354")};
        Grid.SetRow(splitter,1);body.Children.Add(splitter);
        var details=new TextBox{Name="Details",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
            FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),Padding=new Thickness(12),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetRow(details,2);body.Children.Add(details);
        copy.ToolTip=T("复制所选记录和当时的诊断信息","Copy this event with its diagnostic context");
        copyAll.ToolTip=save.ToolTip=T("包含本次会话的全部记录，不受筛选影响。","Includes all session events, regardless of filters.");

        void Select(){
            var entry=list.SelectedItem as LogEvent;
            copy.IsEnabled=entry!=null;
            details.Text=entry==null?T("没有匹配的记录。","No matching events."):Report(new[]{entry});
            details.ScrollToHome();
        }
        void Refresh(bool initial=false){
            placeholder.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            string query=search.Text.Trim();
            var selected=list.SelectedItem as LogEvent;
            var rows=events.Where(x=>(level.SelectedIndex==0||(int)x.Level<=2-level.SelectedIndex)&&
                (query.Length==0||x.Report.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
            list.ItemsSource=rows;
            list.SelectedItem=initial&&unseenFailure?rows.FirstOrDefault(e=>e.Level==Severity.Error)??rows.FirstOrDefault():
                selected!=null&&rows.Contains(selected)?selected:rows.FirstOrDefault();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            Select();
            save.IsEnabled=copyAll.IsEnabled=events.Count>0;
            info.Text=rows.Count+" / "+events.Count+T("  ·  仅本次会话，分享前请检查内容。","  ·  This session only. Check before sharing.");
        }
        void Copy(string text){
            try{Clipboard.SetText(text);info.Text=T("已复制到剪贴板。","Copied to clipboard.");}
            catch(Exception ex){Prompt(dlg,T("复制失败","Copy failed"),ex.Message,false);}
        }
        copy.Click+=(s,e)=>{if(list.SelectedItem is LogEvent entry)Copy(Report(new[]{entry}));};
        copyAll.Click+=(s,e)=>Copy(Report(events));
        save.Click+=(s,e)=>{
            try{
                var path=PickPath(dlg,Pick.Log,"GEMManager-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".log");
                if(path==null)return;
                Files.Replace(path,Files.Bytes(Report(events)),null,null);
                info.Text=T("已保存：","Saved: ")+Path.GetFileName(path);
            }catch(Exception ex){Prompt(dlg,T("保存失败","Save failed"),ex.Message,false);}
        };
        list.SelectionChanged+=(s,e)=>Select();
        search.TextChanged+=(s,e)=>Refresh();
        level.SelectionChanged+=(s,e)=>Refresh();
        void OnChange(object sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs args)=>Refresh();
        Refresh(true);
        unseenFailure=false;LogCaption();
        events.CollectionChanged+=OnChange;
        try{dlg.ShowDialog();}finally{events.CollectionChanged-=OnChange;}
    }
}
}
