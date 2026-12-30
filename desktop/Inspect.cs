using System;
using System.Text;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using static GEM.View;
using static GEM.Texts;

namespace GEM {
partial class Main {
    // Keep only lightweight paths for collapsed groups. Build WPF controls on first expansion.
    sealed class Folder : TreeViewItem {
        Action populate;
        public Folder(string title,Action<ItemsControl> children){
            Header=title;
            Items.Add(new TreeViewItem());
            populate=()=>children(this);
        }
        public void Materialize(){
            var action=populate;
            if(action==null)return;
            populate=null;
            Items.Clear();
            action();
        }
        protected override void OnExpanded(RoutedEventArgs args){
            Materialize();
            base.OnExpanded(args);
        }
    }
    static void Populate(ItemsControl parent,IEnumerable<Entry> entries,int offset,Review snapshot,bool expand,bool patch){
        var groups=new Dictionary<string,List<Entry>>(StringComparer.Ordinal);
        foreach(var e in entries){
            int slash=e.Key.IndexOf('/',offset);
            if(slash<0){
                bool output=patch&&e.Merged;
                var node=Leaf(e.Key.Substring(offset),e,e,snapshot,output);
                node.ToolTip=e.Key+"\n"+ResolutionTip(e,output)+(!patch&&e.Providers.Count!=0?"\n"+RuleHint:"");
                parent.Items.Add(node);
                continue;
            }
            string name=e.Key.Substring(offset,slash-offset);
            if(!groups.TryGetValue(name,out var bucket)){
                groups.Add(name,bucket=new List<Entry>());
                parent.Items.Add(new Folder(name,p=>Populate(p,bucket,slash+1,snapshot,false,patch)));
            }
            bucket.Add(e);
        }
        if(expand)Expand(parent,true);
    }
    static void Expand(ItemsControl parent,bool expand){
        foreach(TreeViewItem child in parent.Items){
            if(expand&&child is Folder folder)folder.Materialize();
            child.IsExpanded=expand;
            Expand(child,expand);
        }
    }
    static TreeViewItem AddNode(TreeView tree,Dictionary<string,TreeViewItem> folders,FileRow file,Review snapshot,bool patch,bool expand){
        string path=file.Path;
        var parts=path.Split('/');
        ItemsControl parent=tree;
        string dir="";
        foreach(var name in parts.Take(parts.Length-1)){
            dir+=name+"/";
            if(!folders.TryGetValue(dir,out var folder)){
                folders[dir]=folder=new TreeViewItem{Header=name,IsExpanded=expand};
                parent.Items.Add(folder);
            }
            parent=folder;
        }
        var item=Leaf(parts.Last(),file,file.Entry,snapshot,patch);
        parent.Items.Add(item);
        return item;
    }
    void Tree(){
        bool diagnostics=ShowingIssues;
        B("FileRule").Visibility=Visibility.Collapsed;
        bool patch=(order.SelectedItem as Row)?.IsPatch==true;
        bool linked=K("Linked").IsChecked==true;
        bool patchOnly=patch&&linked;
        void Filter(int index,string label){
            var item=(ComboBoxItem)C("Kind").Items[index];
            item.Content=label;item.ToolTip=Tip(label);
        }
        Filter(2,patchOnly?T("直接覆盖","Direct override"):patch?T("补丁文件","Patch files"):T("生成合并","Merged"));
        Filter(3,patchOnly?T("新增文件","New file"):Entry.FailedLabel);
        ((ComboBoxItem)C("Kind").Items[4]).Visibility=patchOnly?Visibility.Collapsed:Visibility.Visible;
        if(patchOnly&&C("Kind").SelectedIndex==4){C("Kind").SelectedIndex=1;return;}
        tree.Visibility=B("Expand").Visibility=B("Collapse").Visibility=diagnostics?Visibility.Collapsed:Visibility.Visible;
        Findings.Visibility=B("BackToFiles").Visibility=diagnostics?Visibility.Visible:Visibility.Collapsed;
        X("Query").ToolTip=L("QueryHint").Text=diagnostics?T("搜索模组、文件或原因","Search mod, file or message"):T("筛选脚本路径","Filter script paths");
        if(diagnostics){ShowReport();return;}
        previousKind=Math.Max(0,C("Kind").SelectedIndex);
        Findings.ItemsSource=null;
        B("Details").Content=T("查看脚本详情","Inspect script");
        tree.Items.Clear();FileSelection();
        L("ReviewTitle").Text=T("兼容性审查","Compatibility");
        int kind=C("Kind").SelectedIndex;
        C("Kind").ToolTip=Tip((C("Kind").SelectedItem as ComboBoxItem)?.Content as string);
        if(result==null)return;
        int i=order.SelectedIndex;
        string query=X("Query").Text.Trim();
        var paths=result.Paths.Values.Where(e=>(query==""||e.Key.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)&&
            (!linked||(patch?e.Merged:e.Extensions.Contains(i)||e.Providers.Contains(i)&&!e.NativeCopies.Contains(i))));
        if(kind==0&&!result.Paths.Values.Any(e=>e.Conflict||e.Merged||e.Forced)){
            locked=true;C("Kind").SelectedIndex=kind=1;locked=false;
            C("Kind").ToolTip=Tip(T("全部脚本","All scripts"));
        }
        var showing=paths.Where(e=>patchOnly
            ?kind<2||kind==2&&!e.NewInPatch||kind==3&&e.NewInPatch
            :kind==1||kind==0&&(e.Conflict||e.Merged||e.Forced)||kind==2&&e.Merged||kind==3&&e.MergeFailed||kind==4&&!e.Merged&&e.Identical).OrderBy(e=>e.Key).ToList();
        L("ReviewTitle").Text+="   "+showing.Count;
        Populate(tree,showing,0,result,showing.Count<100,patch);
        if(showing.Count==0)L("FileName").Text=T("没有匹配的脚本","No matching scripts");
    }
    void FileSelection(){
        if(ShowingIssues)return;
        var e=(tree.SelectedItem as TreeViewItem)?.Tag as Entry;
        L("FileName").Text=e==null?T("双击查看脚本，按需选择对照文件","Double-click to view a script and choose a comparison"):Path.GetFileName(e.Key);
        L("Providers").Text=e==null?"":result.Chain(e);
        L("Providers").ToolTip=e==null?null:ResolutionTip(e,e.Merged&&(order.SelectedItem as Row)?.IsPatch==true);
        B("Details").IsEnabled=e!=null;
        var button=B("FileRule");
        button.Visibility=CanSetRule(e)&&(order.SelectedItem as Row)?.IsPatch!=true?Visibility.Visible:Visibility.Collapsed;
        button.Content=(e!=null&&overrides.Contains(e.Key)?T("强制覆盖","Forced override"):T("自动处理","Automatic"))+"  ▾";
        button.ToolTip=RuleHint;
    }
    static void Docked(DockPanel panel,FrameworkElement child,Dock dock=Dock.Top){
        DockPanel.SetDock(child,dock);panel.Children.Add(child);
    }
    static TextBlock Caption(string text)=>new TextBlock{Text=text,Margin=new Thickness(4,5,4,8),TextWrapping=TextWrapping.Wrap};
    static string Preview(byte[] data){
        string s=Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        if(s.Contains('\0'))return T("不是文本文件","Not a text file");
        return s;
    }
    void ShowScript(TreeViewItem item){
        if(item?.Tag is Entry e&&result!=null)ReviewScript(e);
    }
    void ReviewScript(Entry entry){
        ScriptSource installed=null;
        if(entry.Merged&&order.SelectedItem is Row row&&row.IsPatch&&Files.Safe(entry.Key)){
            string path="resource/"+entry.Key;
            var file=new Resource{Key=entry.Key,Path=path,Disk=Path.Combine(row.Item.Root,path)};
            installed=ScriptSource.FromMod(row.Item,file,ids.Count);
            installed.Read=()=>{
                var parent=row.Item.Root;
                foreach(var name in path.Split('/')){Files.Check(parent);parent=Path.Combine(parent,name);}
                return file.Read();
            };
        }
        int focus=K("Linked").IsChecked==true?order.SelectedIndex:-1;
        ScriptDialog(Win,result,entry,focus,installed);
    }
    sealed class ScriptSource {
        public string Number{get;set;}
        public string Name{get;set;}
        public string Origin{get;set;}
        public string Tone{get;set;}
        public string Tip{get;set;}
        public Func<byte[]> Read;
        public override string ToString()=>Name;
        public static ScriptSource FromMod(Mod mod,Resource file,int index){
            bool local=mod.Id.StartsWith("local/",StringComparison.Ordinal);
            string origin=(local?T("本地","Local"):T("工坊","Workshop"))+"  "+mod.Id.Substring(mod.Id.IndexOf('/')+1);
            return new ScriptSource{
                Name=mod.Name,
                Number=index>=0?(index+1).ToString("00"):"—",Tone=local?Green:Blue,
                Origin=origin+(file.Member==null?"":"  ·  "+Path.GetFileName(file.Disk)),
                Tip=mod.Name+"\n"+mod.Id+"\n"+file.Origin,Read=file.Read
            };
        }
        public static ScriptSource Stock(StockIndex index,string key){
            if(index.Ambiguous(key))return null;
            if(!index.Find(key,out var stock))return new ScriptSource{
                Number="∅",Name=T("原版无此文件","Not in base game"),Origin=T("新增文件","New file"),
                Tip=T("用空白内容对照新增文件。","Compare a new file against an empty document."),Tone=Yellow,Read=()=>Array.Empty<byte>()
            };
            return new ScriptSource{
                Number="◆",Name=T("游戏原版","Base game"),Origin=stock.Package??T("散装文件","Loose file"),
                Tip=stock.Origin,Tone=Yellow,Read=stock.Read
            };
        }
    }

    void ScriptDialog(Window owner,Review review,Entry e,int inspectedIndex=-1,ScriptSource installed=null,Resource openedFile=null){
        // Only effective inputs are comparison choices. A file explicitly opened
        // from a mod's inventory stays on the left even when masked by an extension.
        var providers=e.ActiveProviders.ToList();
        var sources=providers.Where(i=>i!=inspectedIndex).Select(i=>ScriptSource.FromMod(review.Mods[i],review.Layers[i][e.Key],i)).ToList();
        bool draft=optionsChanged||DraftDirty;
        var final=new ScriptSource{
            Number="Σ",Name=T("最终结果","Final result"),Tone="#CEB6FA",
            Origin=draft?T("排序草稿 · 未应用","Draft · Not applied"):T("当前排序","Load order"),
            Tip=review.Chain(e),Read=()=>review.Final(e)
        };
        if(openedFile==null&&providers.Contains(inspectedIndex))openedFile=review.Layers[inspectedIndex][e.Key];
        var target=installed??(openedFile==null?final:ScriptSource.FromMod(review.Mods[inspectedIndex],openedFile,inspectedIndex));
        sources.Add(final);
        if(installed!=null){
            final.Name=T("合并预览","Merge preview");
            installed.Name=T("已应用补丁","Applied patch");
            installed.Tone="#CFBBFF";
        }
        string log=$"Merged: {e.Merged}  ·  Partial: {e.Partial}  ·  Fallback: {e.Fallback}"+
            (e.Forced?"\nForced override: "+review.Mods[e.Last].Id:"")+"\nProviders: "+e.AllSources.Count()+
            string.Concat(e.Extensions.Select(j=>"\n"+review.Mods[j].Id+"  /  "+review.ExtensionSource(j,e.Key)))+
            "\n"+string.Join("\n",providers.Select(j=>review.Mods[j].Id+"  /  "+review.Layers[j][e.Key].Origin))+
            (e.MacroNotes==null?"":"\n\nMacro conflicts (resolved by priority)\n"+e.MacroNotes);
        CompareDialog(owner,e.Key,sources,target,review.Chain(e),installed!=null?e.PatchExplanation:review.Explain(e),
            installed!=null?(e.NewInPatch?Green:Blue):e.Merged&&!e.Partial?Green:e.Different?Yellow:Dim,log);
    }
    void InspectScript(Window owner,Mod mod,FileRow row,int index,Review snapshot){
        if(row.Entry!=null){
            if(mod.Id==appliedPatch)ScriptDialog(owner,snapshot,row.Entry,installed:ScriptSource.FromMod(mod,row.File,index));
            else ScriptDialog(owner,snapshot,row.Entry,index,openedFile:row.File);
            return;
        }
        var file=row.File;
        var target=ScriptSource.FromMod(mod,file,index);
        string state=index<0?T("未加入当前排序","Not in load order"):T("当前排序 #","Load order #")+(index+1).ToString("00");
        CompareDialog(owner,file.Key,new List<ScriptSource>{target},target,mod.Name+"  ·  "+state,
            T("单模组检查：仅查看此文件，不包含其他模组或合并补丁。","Single-mod inspection: excludes other mods and the merged patch."),Blue,null);
    }
    void CompareDialog(Window owner,string key,List<ScriptSource> sources,ScriptSource target,string chain,string info,string tone,string log){
        var dlg=Dialog(key,1380,820,owner);
        var panel=new DockPanel{Margin=new Thickness(17),Background=Win.Background};dlg.Content=panel;
        Docked(panel,Caption(key+"\n"+chain));
        var explanation=Caption(info);explanation.Foreground=ColorBrush(tone);Docked(panel,explanation);
        var tools=new DockPanel{Margin=new Thickness(0,4,0,12)};Docked(panel,tools);
        var text=new ScriptView();panel.Children.Add(text);
        var history=new Button{Name="History",Content=T("处理记录","Review log"),Margin=new Thickness(10,0,0,0),
            Visibility=log==null?Visibility.Collapsed:Visibility.Visible};
        Docked(tools,history,Dock.Right);
        var picks=new Grid();
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        picks.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        picks.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        tools.Children.Add(picks);
        var template=(DataTemplate)Win.Resources["ScriptSource"];
        var fixedSource=new ContentControl{Content=target,ContentTemplate=template,ToolTip=target.Tip,
            Background=ColorBrush("#1A2430"),BorderBrush=ColorBrush("#344354"),BorderThickness=new Thickness(1),
            Padding=new Thickness(10,5,10,5),VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        picks.Children.Add(fixedSource);
        var arrow=new TextBlock{Text="←",FontSize=16,Foreground=ColorBrush(Dim),Margin=new Thickness(10,0,10,0),
            ToolTip=T("左侧文件相对右侧对照文件的改动","Changes in the left file relative to the right file")};
        Grid.SetColumn(arrow,1);picks.Children.Add(arrow);
        var to=new ComboBox{ItemTemplate=template,MinWidth=0,Name="CompareWith"};
        Grid.SetColumn(to,2);picks.Children.Add(to);
        var hint=new TextBlock{Text=T("选择对照文件…","Compare with…"),IsHitTestVisible=false,Foreground=ColorBrush("#BCD0E4"),
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(11,0,27,0)};
        Grid.SetColumn(hint,2);picks.Children.Add(hint);
        string clearLabel=T("取消对比，恢复全宽","Clear comparison and restore full width");
        var clear=new Button{Name="ClearComparison",Content="×",ToolTip=clearLabel,Padding=new Thickness(10,2,10,3),
            Margin=new Thickness(6,0,0,0),FontSize=17,IsEnabled=false};
        System.Windows.Automation.AutomationProperties.SetName(clear,clearLabel);
        System.Windows.Automation.AutomationProperties.SetName(to,hint.Text);
        Grid.SetColumn(clear,3);picks.Children.Add(clear);
        foreach(var other in sources)if(other!=target)to.Items.Add(other);
        clear.Click+=(s,e)=>to.SelectedIndex=-1;
        dlg.PreviewKeyDown+=text.Navigate;
        CancellationTokenSource comparingFiles=null;
        dlg.Closed+=(s,e)=>comparingFiles?.Cancel();
        byte[] pinned=null;
        bool showLog=false;
        async void Render(){
            comparingFiles?.Cancel();
            using var job=new CancellationTokenSource();
            comparingFiles=job;
            var other=to.SelectedItem as ScriptSource;
            hint.Visibility=other==null?Visibility.Visible:Visibility.Collapsed;
            clear.IsEnabled=other!=null;
            to.ToolTip=other?.Tip??hint.Text;
            history.Content=showLog?T("返回脚本","Back to script"):T("处理记录","Review log");
            try{
                if(showLog){text.Display(log,3);return;}
                pinned??=target.Read();
                if(other==null){text.Display(Preview(pinned),1);return;}
                var y=other.Read();
                if(pinned.Length+y.Length<96000)text.Compare(pinned,y,target.Name,other.Name);
                else{
                    text.Display(T("正在对比脚本…","Comparing scripts…"),3);
                    var diff=await Task.Run(()=>new ScriptDiff(pinned,y,job.Token),job.Token);
                    if(!job.IsCancellationRequested&&dlg.IsVisible)text.Compare(diff,target.Name,other.Name);
                }
            }catch(Exception ex){
                if(!job.IsCancellationRequested){
                    LogFailure("File comparison",ex,key);
                    if(pinned!=null){
                        to.SelectedIndex=-1;
                        explanation.Text=ex.Message;explanation.Foreground=ColorBrush(Yellow);
                    }else text.Display(ex.Message,3);
                }
            }finally{if(comparingFiles==job)comparingFiles=null;}
        }
        history.Click+=(s,e)=>{showLog=!showLog;Render();};
        to.SelectionChanged+=(s,e)=>{showLog=false;Render();};
        dlg.Loaded+=async(s,args)=>{
            Render();
            string note=null;
            try{
                var folder=game;
                var data=await Task.Run(()=>StockIndex.Get(folder));
                if(!dlg.IsVisible)return;
                var stock=ScriptSource.Stock(data,key);
                if(stock!=null)to.Items.Insert(0,stock);
                else note=T("多个原版资源包包含同一路径，无法确定原版文件。","Several game archives contain this path. No unique baseline.");
            }catch(Exception ex){LogFailure("Base game index",ex,key);note=T("无法读取原版索引：","Base game index unavailable: ")+ex.Message;}
            if(!dlg.IsVisible)return;
            if(note!=null){explanation.Text+="\n"+note;explanation.Foreground=ColorBrush(Yellow);}
            to.IsEnabled=to.Items.Count!=0;
            if(!to.IsEnabled)hint.Text=T("没有可用的对照文件","No comparison available");
        };
        dlg.ShowDialog();
    }

    class FileRow {
        public Resource File;
        public bool AddedByMod;
        public string Path,Key,State,Decision;
        public long Size;
        public Entry Entry;
    }
    static string FolderLabel=>T("在资源管理器中打开模组文件夹","Open mod folder in Explorer");
    static void FolderState(Control button,Mod mod){
        string root=mod?.Root;
        button.IsEnabled=Directory.Exists(root);
        button.ToolTip=button.IsEnabled?FolderLabel+"\n"+root:T("模组目录不可用","Mod folder unavailable");
        System.Windows.Automation.AutomationProperties.SetName(button,FolderLabel);
    }
    void AttachModMenu(ListBox list){
        var menu=new ContextMenu{Template=(ControlTemplate)Win.Resources["ModMenu"],FontFamily=Win.FontFamily,FontSize=Win.FontSize};
        MenuItem Add(string icon){
            var item=new MenuItem{Template=(ControlTemplate)Win.Resources["ModMenuItem"],Icon=((DataTemplate)Win.Resources[icon]).LoadContent()};
            ToolTipService.SetShowOnDisabled(item,true);
            menu.Items.Add(item);
            return item;
        }
        var open=Add("FolderIcon");
        var export=Add("ExportIcon");
        open.Click+=(s,e)=>OpenFolder(Win,((Row)menu.DataContext).Item);
        export.Click+=(s,e)=>ExportSelected((Row)menu.DataContext);
        list.ContextMenu=menu;
        list.ContextMenuOpening+=(s,e)=>{
            var container=Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            var target=container?.DataContext as Row;
            if(target==null&&e.CursorLeft<0)target=list.SelectedItem as Row;
            if(!PrepareModMenu(list,target))e.Handled=true;
        };
    }
    bool PrepareModMenu(ListBox list,Row target){
        if(target==null||busy||source!=null||!list.Items.Contains(target))return false;
        list.SelectedItem=target;
        // Background reviews may replace the list rows while the menu is open.
        var menu=list.ContextMenu;
        menu.DataContext=target;
        var open=(MenuItem)menu.Items[0];
        open.Header=FolderLabel;
        FolderState(open,target.Item);
        var export=(MenuItem)menu.Items[1];
        export.Header=T("导出扩展包…","Export extension…");
        string reason=ExportBlocked(target);
        export.IsEnabled=reason==null;
        export.ToolTip=reason??T("对照本机原版生成独立副本，可保存为文件夹或 ZIP。","Create a replacement folder or ZIP against the installed game.");
        return true;
    }
    static ProcessStartInfo FolderRequest(Mod mod){
        // Use the catalog directory, not the display name, file selection or archive member.
        string root=mod?.Root;
        if(!Directory.Exists(root))throw Failure(msg=>new DirectoryNotFoundException(msg),"模组文件夹不存在，请重新审查。","Mod folder not found. Rescan the mod list.","\n"+root);
        Files.Check(root);
        return new ProcessStartInfo(Path.GetFullPath(root)){UseShellExecute=true,Verb="open"};
    }
    void OpenFolder(Window owner,Mod mod){
        try{Process.Start(FolderRequest(mod))?.Dispose();}
        catch(Exception ex){LogFailure("Open folder",ex,mod?.Id);Prompt(owner,T("无法打开模组文件夹","Could not open mod folder"),ex.Message,false);}
    }
    void Inspect(ListBox list){
        var selected=list.SelectedItem as Row;
        if(selected?.Item.Root==null)return;
        Mod m=selected.Item;int index=selected.IsPatch?ids.Count:ids.IndexOf(m.Id);
        var dlg=Dialog(T("检查文件","Inspect files")+"  /  "+m.Name);
        var panel=new DockPanel{Margin=new Thickness(16)};dlg.Content=panel;
        Docked(panel,Caption(m.Name+"\n"+m.Root));
        var stats=Caption(T("正在读取…","Reading…"));Docked(panel,stats);
        var tools=new DockPanel{Margin=new Thickness(0,4,0,12)};Docked(panel,tools);
        var open=new Button{Style=(Style)Win.Resources["FolderButton"]};
        FolderState(open,m);
        open.Click+=(s,e)=>OpenFolder(dlg,m);
        Docked(tools,open,Dock.Right);
        var filter=new TextBox{ToolTip=T("路径、文件名或扩展名","Path, name or extension")};
        var mode=new ComboBox{Width=150,Margin=new Thickness(10,0,0,0)};
        Choices(mode,selected.IsPatch
            ?new[]{T("全部文件","All files"),T("可审查脚本","Supported scripts"),T("直接覆盖","Direct override"),T("新增文件","New file"),T("其他文件","Other files")}
            :new[]{T("全部文件","All files"),T("可审查脚本","Supported scripts"),T("被覆盖","Overridden"),T("覆盖其他","Overrides"),T("生成合并","Merged"),T("其他文件","Other files"),T("单一来源","One source"),T("相同副本","Identical")},0);
        Docked(tools,mode,Dock.Right);tools.Children.Add(filter);
        var detail=Caption("");Docked(panel,detail,Dock.Bottom);
        var bar=new DockPanel{Margin=new Thickness(0,8,0,0)};Docked(panel,bar,Dock.Bottom);
        var prev=new Button{Content=T("上一页","Previous")};var next=new Button{Content=T("下一页","Next")};var count=Caption("");
        Docked(bar,next,Dock.Right);Docked(bar,prev,Dock.Right);bar.Children.Add(count);
        var files=new TreeView();panel.Children.Add(files);
        if(!selected.IsPatch&&index>=0)AttachRuleMenu(files,dlg);
        List<FileRow> rows=null;
        Review snapshot=null;
        string ExplainFile(FileRow f)=>ResolutionTip(f.Entry,selected.IsPatch);
        bool Matches(FileRow f,int kind){
            if(kind==0)return true;
            if(kind==1)return f.Key!=null;
            if(selected.IsPatch)return kind==4?f.Key==null:f.Entry!=null&&f.Entry.NewInPatch==(kind==3);
            if(kind==5)return f.Key==null;
            return f.Entry!=null&&(kind==2&&f.Entry.Lost.Contains(index)||kind==3&&f.Entry.Different&&f.Entry.Last==index||
                kind==4&&f.Entry.Merged||kind==6&&!f.Entry.Conflict||kind==7&&f.Entry.Identical&&!f.Entry.Merged);
        }
        int page=0;
        void Render(){
            if(rows==null)return;
            int kind=mode.SelectedIndex;
            var group=rows.Where(f=>(f.Path.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0||f.Key?.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0)&&
                Matches(f,kind)).ToList();
            files.Items.Clear();
            var folders=new Dictionary<string,TreeViewItem>();
            foreach(var f in group.Skip(page*1000).Take(1000)){
                var node=AddNode(files,folders,f,snapshot,selected.IsPatch,group.Count<=100);
                node.ToolTip=f.File.Origin+"\n"+FileInfoLabel(f)+(f.Entry==null?(f.State==null?"":"\n"+f.State):
                    "\n"+ExplainFile(f)+(!selected.IsPatch&&CanSetRule(f.Entry)?"\n"+RuleHint:""));
            }
            count.Text=$"{group.Count:N0}   ·   {page+1} / {Math.Max(1,(group.Count+999)/1000)}";
            prev.IsEnabled=page>0;next.IsEnabled=group.Count>(page+1)*1000;
            detail.Text=T("悬停标签查看来源和处理原因  ·  双击打开文件","Hover over badges for sources and resolution details  ·  Double-click to open");
        }
        prev.Click+=(s,e)=>{page--;Render();};next.Click+=(s,e)=>{page++;Render();};
        mode.SelectionChanged+=(s,e)=>{page=0;Render();};filter.TextChanged+=(s,e)=>{page=0;Render();};
        files.SelectedItemChanged+=(s,e)=>{
            if((files.SelectedItem as TreeViewItem)?.Tag is FileRow f)
                detail.Text=f.Path+"  ·  "+FileInfoLabel(f)+(f.Entry!=null?"\n"+T("当前排序：","Load order: ")+snapshot.Chain(f.Entry)+"\n"+ExplainFile(f):f.State==null?"":"\n"+f.State);
        };
        files.MouseDoubleClick+=async(s,e)=>{
            if(!(Parent<TreeViewItem>(e.OriginalSource as DependencyObject)?.Tag is FileRow f))return;
            e.Handled=true;
            if(f.Key!=null&&!f.Key.StartsWith("extensions/",StringComparison.Ordinal))InspectScript(dlg,m,f,index,snapshot);
            else if(f.Key!=null||f.Path.ToLowerInvariant()=="mod.info"){
                try{var raw=Dialog(f.Path);raw.Owner=dlg;var text=new ScriptView();text.Display(Preview(f.File.Read()),1);raw.Content=text;raw.ShowDialog();}
                catch(Exception ex){LogFailure("Inspect file",ex,f.Path);detail.Text=ex.Message;}
            }else await OpenExternal(dlg,f.File,detail);
        };
        dlg.Loaded+=async(s,args)=>{
            try{
                string folder=game;
                var baseline=result?.Stock;
                var raw=await Task.Run(()=>{
                    using var packages=new PackageSession();
                    var stock=baseline??StockIndex.ForMarkers(folder);
                    return Packages.Inventory(m,packages,true).Select(f=>new FileRow{Path=f.Path,Size=f.Size,Key=f.Key,File=f,
                            AddedByMod=stock?.AddedByMod(f.Virtual)==true})
                        .OrderBy(x=>x.Path).ToList();
                });
                while(index>=0&&result==null&&dlg.IsVisible&&L("Status").Text==T("正在审查兼容性…","Reviewing compatibility…"))await Task.Delay(60);
                if(!dlg.IsVisible)return;
                rows=raw;snapshot=result;
                foreach(var f in rows.Where(f=>f.Key!=null)){
                    if(f.Key.StartsWith("extensions/",StringComparison.Ordinal)){
                        f.State=Packages.IsRule(f.Key)&&f.Key!=Packages.Manifest?
                            T("目标：","Target: ")+"resource/"+Packages.RuleTarget(f.Key):FileKind(f.File).name;
                        continue;
                    }
                    f.State=index<0?T("未启用","Disabled"):T("未审查","Not reviewed");
                    if(snapshot==null||!snapshot.Paths.TryGetValue(f.Key,out var entry))continue;
                    if(selected.IsPatch){
                        if(entry.Merged){f.Entry=entry;f.State=entry.PatchStatus;}
                    }else if(entry.Providers.Contains(index)){
                        if(snapshot.Layers[index][f.Key].Origin==f.File.Origin){
                            f.Entry=entry;f.State=null;f.Decision=entry.Decision;
                        }else f.State=T("模组内部副本","Internal copy");
                    }
                }
                stats.Text=$"{rows.Count:N0} "+T("文件","files")+$"    /    {rows.Sum(f=>f.Size)/1048576d:N1} MB     ·     "+T("可审查脚本 ","Supported scripts ")+rows.Count(f=>f.Key!=null)
                    +T("   ·   包内脚本 ","   ·   Packed scripts ")+rows.Count(f=>f.Key!=null&&f.File.Member!=null)+(index<0?T("    ·   未启用","    ·    Disabled"):"");
                page=0;Render();
            }catch(Exception ex){LogFailure("Inspect files",ex,m.Id);stats.Text=ex.Message;}
        };
        dlg.ShowDialog();
    }
}
}
