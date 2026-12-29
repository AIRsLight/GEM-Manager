using System;
using System.Text;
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
                var node=Leaf(e.Key.Substring(offset),output?e.PatchStatus:e.Decision,
                    output?(e.NewInPatch?Green:Blue):e.Merged&&!e.Partial?Green:e.Different?Yellow:Dim,e);
                node.ToolTip=e.Key+"\n"+(output?e.PatchExplanation:snapshot.Explain(e));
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
    static TreeViewItem AddNode(TreeView tree,Dictionary<string,TreeViewItem> folders,string path,string tag,string tone,object data,bool expand){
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
        var item=Leaf(parts.Last(),tag,tone,data);
        parent.Items.Add(item);
        return item;
    }
    static TreeViewItem Leaf(string name,string tag,string tone,object data){
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new TextBlock{Text=name,Foreground=Brushes.White,MaxWidth=360});
        line.Children.Add(new TextBlock{Text=tag,Foreground=ColorBrush(tone),Margin=new Thickness(14,0,0,0),FontSize=12});
        return new TreeViewItem{Header=line,Tag=data};
    }
    void Tree(){
        bool diagnostics=ShowingIssues;
        bool patch=(order.SelectedItem as Row)?.IsPatch==true;
        bool linked=K("Linked").IsChecked==true;
        bool patchOnly=patch&&linked;
        void Filter(int index,string label){
            var item=(ComboBoxItem)C("Kind").Items[index];
            item.Content=label;item.ToolTip=Tip(label);
        }
        Filter(2,patchOnly?T("直接覆盖","Direct override"):patch?T("补丁文件","Patch files"):T("生成合并","Merged"));
        Filter(3,patchOnly?T("新增文件","New file"):T("原生优先","Native priority"));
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
            (!linked||(patch?e.Merged:e.Providers.Contains(i)||e.Extensions.Contains(i))));
        if(kind==0&&!result.Paths.Values.Any(e=>e.Different||e.Merged)){
            locked=true;C("Kind").SelectedIndex=kind=1;locked=false;
            C("Kind").ToolTip=Tip(T("全部脚本","All scripts"));
        }
        var showing=paths.Where(e=>patchOnly
            ?kind<2||kind==2&&!e.NewInPatch||kind==3&&e.NewInPatch
            :kind==1||kind==0&&(e.Different||e.Merged)||kind==2&&e.Merged||kind==3&&!e.Merged&&e.Different||kind==4&&!e.Merged&&!e.Different&&e.Providers.Count>1).OrderBy(e=>e.Key).ToList();
        L("ReviewTitle").Text+="   "+showing.Count;
        Populate(tree,showing,0,result,showing.Count<100,patch);
        if(showing.Count==0)L("FileName").Text=T("没有匹配的脚本","No matching scripts");
    }
    void FileSelection(){
        if(ShowingIssues)return;
        var e=(tree.SelectedItem as TreeViewItem)?.Tag as Entry;
        L("FileName").Text=e==null?T("双击脚本查看差异","Double-click a script to compare"):Path.GetFileName(e.Key);
        L("Providers").Text=e==null?"":result.Chain(e);
        L("Providers").ToolTip=e==null?null:e.Merged&&(order.SelectedItem as Row)?.IsPatch==true?e.PatchExplanation:result.Explain(e);
        B("Details").IsEnabled=e!=null;
    }
    Window Dialog(string title,double width=975,double height=710){
        return new Window{Owner=Win,Title=title,Background=Win.Background,Foreground=Win.Foreground,Resources=Win.Resources,
            Width=Math.Min(width,Win.ActualWidth-30),Height=Math.Min(height,Win.ActualHeight-30),WindowStartupLocation=WindowStartupLocation.CenterOwner,MinWidth=660,MinHeight=430};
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
        ScriptDialog(Win,result,entry,installed:installed);
    }
    sealed class ScriptSource {
        public string Number{get;set;}
        public string Name{get;set;}
        public string Origin{get;set;}
        public string Tone{get;set;}
        public string Tip{get;set;}
        public Func<byte[]> Read;
        public override string ToString()=>Name;
        public static ScriptSource FromMod(Mod mod,Resource file,int index,bool fallback=false){
            bool local=mod.Id.StartsWith("local/",StringComparison.Ordinal);
            string origin=(local?T("本地","Local"):T("工坊","Workshop"))+"  "+mod.Id.Substring(mod.Id.IndexOf('/')+1);
            return new ScriptSource{
                Name=mod.Name+(fallback?T(" [原生兼容副本]"," [Native fallback]"):""),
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

    void ScriptDialog(Window owner,Review review,Entry e,int inspectedIndex=-1,ScriptSource installed=null){
        var sources=e.Providers.Select(i=>ScriptSource.FromMod(review.Mods[i],review.Layers[i][e.Key],i,e.NativeCopies.Contains(i))).ToList();
        bool draft=!ids.SequenceEqual(saved);
        var final=new ScriptSource{
            Number="Σ",Name=T("最终结果","Final result"),Tone="#CEB6FA",
            Origin=draft?T("排序草稿 · 未应用","Draft · Not applied"):T("当前排序","Load order"),
            Tip=review.Chain(e),Read=()=>review.Final(e)
        };
        // The entry point determines the initial right side, not the available sources.
        int selected=e.Providers.IndexOf(inspectedIndex);
        var target=installed??(selected<0?final:sources[selected]);
        sources.Add(final);
        if(installed!=null){
            final.Name=T("合并预览","Merge preview");
            installed.Name=T("已应用补丁","Applied patch");
            installed.Tone="#CFBBFF";
            sources.Add(installed);
        }
        string log=e.Decision+"\n"+review.Explain(e)+"\n"+review.Chain(e)+"\n"+T("来源数量：","Providers: ")+e.AllSources.Count()+
            string.Concat(e.Extensions.Select(j=>"\n"+review.Mods[j].Id+"  /  extensions/manifest.gem"))+
            "\n"+string.Join("\n",e.Providers.Select(j=>review.Mods[j].Id+"  /  "+review.Layers[j][e.Key].Origin))+
            (e.MacroNotes==null?"":T("\n\n宏冲突（按优先级取舍）\n","\n\nMacro conflicts (resolved by priority)\n")+e.MacroNotes);
        CompareDialog(owner,e.Key,sources,target,review.Chain(e),installed!=null?e.PatchExplanation:review.Explain(e),
            installed!=null?(e.NewInPatch?Green:Blue):e.Merged&&!e.Partial?Green:e.Different?Yellow:Dim,log);
    }
    void InspectScript(Window owner,Mod mod,FileRow row,int index,Review snapshot){
        if(row.Entry!=null&&(row.Entry.Providers.Count>1||row.Entry.Merged)){
            ScriptDialog(owner,snapshot,row.Entry,index,mod.Id==appliedPatch?ScriptSource.FromMod(mod,row.File,index):null);
            return;
        }
        var file=row.File;
        var target=ScriptSource.FromMod(mod,file,index);
        string state=index<0?T("未加入当前排序","Not in load order"):T("当前排序 #","Load order #")+(index+1).ToString("00");
        CompareDialog(owner,file.Key,new List<ScriptSource>{target},target,mod.Name+"  ·  "+state,
            T("单模组检查：仅查看此文件，不包含其他模组或合并补丁。","Single-mod inspection: excludes other mods and the merged patch."),Blue,null);
    }
    void CompareDialog(Window owner,string key,List<ScriptSource> sources,ScriptSource target,string chain,string info,string tone,string log){
        bool single=log==null;
        var dlg=Dialog(key,1380,820);dlg.Owner=owner;
        var panel=new DockPanel{Margin=new Thickness(17),Background=Win.Background};dlg.Content=panel;
        Docked(panel,Caption(key+"\n"+chain));
        var explanation=Caption(info);explanation.Foreground=ColorBrush(tone);Docked(panel,explanation);
        var tools=new DockPanel{Margin=new Thickness(0,4,0,12)};Docked(panel,tools);
        var mode=new ComboBox{Width=155,Margin=new Thickness(12,0,0,0)};
        Docked(tools,mode,Dock.Right);
        var picks=new Grid();
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        picks.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        tools.Children.Add(picks);
        ComboBox Picker(int col){
            var picker=new ComboBox{ItemTemplate=(DataTemplate)Win.Resources["ScriptSource"],MinWidth=0};
            Grid.SetColumn(picker,col);picks.Children.Add(picker);
            return picker;
        }
        var from=Picker(0);var to=Picker(2);
        var arrow=new TextBlock{Text="→",FontSize=16,Foreground=ColorBrush(Dim),Margin=new Thickness(10,0,10,0)};
        Grid.SetColumn(arrow,1);picks.Children.Add(arrow);
        var text=new ScriptView();panel.Children.Add(text);
        dlg.PreviewKeyDown+=text.Navigate;
        CancellationTokenSource comparingFiles=null;
        dlg.Closed+=(s,e)=>comparingFiles?.Cancel();
        async void Render(){
            comparingFiles?.Cancel();
            using var job=new CancellationTokenSource();
            comparingFiles=job;
            try{
                int view=mode.SelectedIndex;
                var a=from.SelectedItem as ScriptSource;
                var b=to.SelectedItem as ScriptSource;
                from.ToolTip=a?.Tip;to.ToolTip=b?.Tip;
                from.IsEnabled=view<2&&from.Items.Count>1;
                to.IsEnabled=(view==0||view==2)&&to.Items.Count>1;
                if(view==3){text.Display(log,3);return;}
                if(view==0&&a!=null){
                    var x=a.Read();var y=b.Read();
                    if(x.Length+y.Length<96000)text.Compare(x,y,a.Name,b.Name);
                    else{
                        text.Display(T("正在对比脚本…","Comparing scripts…"),3);
                        var diff=await Task.Run(()=>new ScriptDiff(x,y,job.Token),job.Token);
                        if(!job.IsCancellationRequested&&dlg.IsVisible)text.Compare(diff,a.Name,b.Name);
                    }
                    return;
                }
                text.Display(Preview(view==1&&a!=null?a.Read():b.Read()),1);
            }catch(Exception ex){if(!job.IsCancellationRequested)text.Display(ex.Message,3);}
            finally{if(comparingFiles==job)comparingFiles=null;}
        }
        picks.IsEnabled=mode.IsEnabled=false;
        text.Display(T("正在查找原版文件…","Looking up the base game file…"),3);
        dlg.Loaded+=async(s,args)=>{
            string note=null;
            ScriptSource stock=null;
            try{
                var folder=game;
                var data=await Task.Run(()=>StockIndex.Get(folder));
                if(!dlg.IsVisible)return;
                stock=ScriptSource.Stock(data,key);
                if(stock==null)note=T("多个原版资源包包含同一路径，无法确定原版文件。","Several game archives contain this path. No unique baseline.");
            }catch(Exception ex){note=T("无法读取原版索引：","Base game index unavailable: ")+ex.Message;}
            if(!dlg.IsVisible)return;
            if(note!=null){explanation.Text+="\n"+note;explanation.Foreground=ColorBrush(Yellow);}
            if(stock!=null)sources.Insert(0,stock);
            from.ItemsSource=sources;to.ItemsSource=sources;
            from.SelectedItem=sources.FirstOrDefault(x=>x!=target);to.SelectedItem=target;
            var modes=new List<string>{T("双列差异","Side-by-side diff"),T("左侧原文","Left file"),T("右侧原文","Right file")};
            if(!single)modes.Add(T("处理记录","Review log"));
            bool compare=sources.Count>1;
            Choices(mode,modes.ToArray(),compare?0:2);
            if(!compare){
                ((ComboBoxItem)mode.Items[0]).IsEnabled=((ComboBoxItem)mode.Items[1]).IsEnabled=false;
                from.Visibility=arrow.Visibility=Visibility.Collapsed;
                Grid.SetColumn(to,0);Grid.SetColumnSpan(to,3);
            }
            picks.IsEnabled=mode.IsEnabled=true;
            void SelectSide(object sender,SelectionChangedEventArgs change){
                if(from.SelectedItem==to.SelectedItem&&change.RemovedItems.Count!=0){
                    (sender==from?to:from).SelectedItem=change.RemovedItems[0];return;
                }
                Render();
            }
            from.SelectionChanged+=SelectSide;to.SelectionChanged+=SelectSide;mode.SelectionChanged+=(o,ev)=>Render();
            Render();
        };
        dlg.ShowDialog();
    }

    class FileRow {
        public Resource File;
        public string Path,Key,State,Decision;
        public long Size;
        public Entry Entry;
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
        List<FileRow> rows=null;
        Review snapshot=null;
        string ExplainFile(FileRow f)=>f.Entry==null?Tip(f.Decision):selected.IsPatch?f.Entry.PatchExplanation:snapshot.Explain(f.Entry);
        bool Matches(FileRow f,int kind){
            if(kind==0)return true;
            if(kind==1)return f.Key!=null;
            if(selected.IsPatch)return kind==4?f.Key==null:f.Entry!=null&&f.Entry.NewInPatch==(kind==3);
            if(kind==5)return f.Key==null;
            return f.Entry!=null&&(kind==2&&f.Entry.Lost.Contains(index)||kind==3&&f.Entry.Different&&f.Entry.Last==index||
                kind==4&&f.Entry.Merged||kind==6&&f.Entry.Providers.Count==1||kind==7&&f.State==T("相同副本","Identical"));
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
                string tag=f.Size<1024?f.Size+" B":(f.Size/1024d).ToString("N1")+" KB";
                if(f.Key!=null)tag+="    "+f.State+(f.Decision==null?"":"   →   "+f.Decision);
                string tone=selected.IsPatch&&f.Entry!=null?(f.Entry.NewInPatch?Green:Blue):f.Entry?.Merged==true&&!f.Entry.Partial?Green:f.Entry?.Different==true?Yellow:Dim;
                var node=AddNode(files,folders,f.Path,tag,tone,f,group.Count<=100);
                node.ToolTip=f.File.Origin+"\n"+f.Key+"\n"+Tip(f.State)+"\n"+ExplainFile(f);
            }
            count.Text=$"{group.Count:N0}   ·   {page+1} / {Math.Max(1,(group.Count+999)/1000)}";
            prev.IsEnabled=page>0;next.IsEnabled=group.Count>(page+1)*1000;
            detail.Text=T("文件大小  ·  当前排序中的覆盖关系  ·  双击脚本与原版比较","Size  ·  Load order status  ·  Double-click a script to compare with the base game");
        }
        prev.Click+=(s,e)=>{page--;Render();};next.Click+=(s,e)=>{page++;Render();};
        mode.SelectionChanged+=(s,e)=>{page=0;Render();};filter.TextChanged+=(s,e)=>{page=0;Render();};
        files.SelectedItemChanged+=(s,e)=>{
            if((files.SelectedItem as TreeViewItem)?.Tag is FileRow f)
                detail.Text=f.Path+(f.Entry!=null?"\n"+T("当前排序：","Load order: ")+snapshot.Chain(f.Entry)+"\n"+ExplainFile(f):"");
        };
        files.MouseDoubleClick+=(s,e)=>{
            if(!(Parent<TreeViewItem>(e.OriginalSource as DependencyObject)?.Tag is FileRow f))return;
            e.Handled=true;
            if(f.Key!=null&&!f.Key.StartsWith("extensions/",StringComparison.Ordinal))InspectScript(dlg,m,f,index,snapshot);
            else if(f.Key!=null||f.Path.ToLowerInvariant()=="mod.info"){
                try{var raw=Dialog(f.Path);raw.Owner=dlg;var text=new ScriptView();text.Display(Preview(f.File.Read()),1);raw.Content=text;raw.ShowDialog();}
                catch(Exception ex){detail.Text=ex.Message;}
            }
        };
        dlg.Loaded+=async(s,args)=>{
            try{
                var raw=await Task.Run(()=>{
                    using var packages=new PackageSession();
                    return Packages.Inventory(m,packages,true).Select(f=>new FileRow{Path=f.Path,Size=f.Size,Key=f.Key,File=f})
                        .OrderBy(x=>x.Path).ToList();
                });
                while(index>=0&&result==null&&dlg.IsVisible&&L("Status").Text==T("正在审查兼容性…","Reviewing compatibility…"))await Task.Delay(60);
                if(!dlg.IsVisible)return;
                rows=raw;snapshot=result;
                foreach(var f in rows.Where(f=>f.Key!=null)){
                    if(f.Key.StartsWith("extensions/",StringComparison.Ordinal)){
                        f.State=f.Key=="extensions/manifest.gem"?T("拓展清单","EXT manifest"):T("拓展片段","Extension fragment");
                        continue;
                    }
                    f.State=index<0?T("未启用","Disabled"):T("未审查","Not reviewed");
                    if(snapshot==null||!snapshot.Paths.TryGetValue(f.Key,out var entry))continue;
                    if(selected.IsPatch){
                        if(entry.Merged){f.Entry=entry;f.State=entry.PatchStatus;}
                    }else if(entry.Providers.Contains(index)){
                        if(snapshot.Layers[index][f.Key].Origin==f.File.Origin){
                            f.Entry=entry;f.State=entry.Status(index);f.Decision=entry.Decision;
                        }else f.State=T("模组内部副本","Internal copy");
                    }
                }
                stats.Text=$"{rows.Count:N0} "+T("文件","files")+$"    /    {rows.Sum(f=>f.Size)/1048576d:N1} MB     ·     "+T("可审查脚本 ","Supported scripts ")+rows.Count(f=>f.Key!=null)
                    +T("   ·   包内脚本 ","   ·   Packed scripts ")+rows.Count(f=>f.Key!=null&&f.File.Member!=null)+(index<0?T("    ·   未启用","    ·    Disabled"):"");
                page=0;Render();
            }catch(Exception ex){stats.Text=ex.Message;}
        };
        dlg.ShowDialog();
    }
}
}
