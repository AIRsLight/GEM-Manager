using System;
using System.Text;
using System.IO;
using System.Linq;
using System.Collections.Generic;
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
    static void Populate(ItemsControl parent,IEnumerable<Entry> entries,int offset,Review snapshot,bool expand){
        var groups=new Dictionary<string,List<Entry>>(StringComparer.Ordinal);
        foreach(var e in entries){
            int slash=e.Key.IndexOf('/',offset);
            if(slash<0){
                var node=Leaf(e.Key.Substring(offset),e.Decision,e.Merged&&!e.Partial?Green:e.Different?Yellow:Dim,e);
                node.ToolTip=e.Key+"\n"+snapshot.Explain(e);
                parent.Items.Add(node);
                continue;
            }
            string name=e.Key.Substring(offset,slash-offset);
            if(!groups.TryGetValue(name,out var bucket)){
                groups.Add(name,bucket=new List<Entry>());
                parent.Items.Add(new Folder(name,p=>Populate(p,bucket,slash+1,snapshot,false)));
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
        bool linked=K("Linked").IsChecked==true;
        var paths=result.Paths.Values.Where(e=>(query==""||e.Key.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)&&
            (!linked||e.Providers.Contains(i)));
        if(kind==0&&!result.Paths.Values.Any(e=>e.Different||e.Merged)){
            locked=true;C("Kind").SelectedIndex=kind=1;locked=false;
            C("Kind").ToolTip=Tip(T("全部脚本","All scripts"));
        }
        var showing=paths.Where(e=>kind==1||kind==0&&(e.Different||e.Merged)||kind==2&&e.Merged||kind==3&&!e.Merged&&e.Different||kind==4&&!e.Merged&&!e.Different&&e.Providers.Count>1).OrderBy(e=>e.Key).ToList();
        L("ReviewTitle").Text+="   "+showing.Count;
        Populate(tree,showing,0,result,showing.Count<100);
        if(showing.Count==0)L("FileName").Text=T("没有匹配的脚本","No matching scripts");
    }
    void FileSelection(){
        if(ShowingIssues)return;
        var e=(tree.SelectedItem as TreeViewItem)?.Tag as Entry;
        L("FileName").Text=e==null?T("双击脚本查看差异","Double-click a script to compare"):Path.GetFileName(e.Key);
        L("Providers").Text=e==null?"":result.Chain(e);
        L("Providers").ToolTip=e==null?null:result.Explain(e);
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
        return s.Length>200000?s.Substring(0,200000)+T("\n…预览截断","\n…Preview truncated"):s;
    }
    static string Diff(byte[] a,byte[] b){
        if(a.SequenceEqual(b))return T("与最终内容一致。","Identical to the final content.");
        if(Math.Max(a.Length,b.Length)>200000)return T("文件过大，请分别查看原文和最终内容。","Too large for diff. Compare Source and Final.");
        var x=Preview(a).Replace("\r","").Split('\n');var y=Preview(b).Replace("\r","").Split('\n');
        if((long)x.Length*y.Length>8000000)return T("行数过多，请分别查看。","Too many lines. Compare separately.");
        int[,] len=new int[x.Length+1,y.Length+1];
        for(int i=x.Length-1;i>=0;i--)for(int j=y.Length-1;j>=0;j--)
            len[i,j]=x[i]==y[j]?len[i+1,j+1]+1:Math.Max(len[i+1,j],len[i,j+1]);
        var text=new StringBuilder("--- "+T("源文件","Source")+"\n+++ "+T("最终结果","Final")+"\n");
        int l=0,r=0;
        while(l<x.Length||r<y.Length){
            if(l<x.Length&&r<y.Length&&x[l]==y[r]){l++;r++;continue;}
            text.AppendLine($"@@ -{l+1} +{r+1} @@");
            while((l<x.Length||r<y.Length)&&!(l<x.Length&&r<y.Length&&x[l]==y[r])){
                if(r==y.Length||l<x.Length&&len[l+1,r]>=len[l,r+1])text.AppendLine("- "+x[l++]);
                else text.AppendLine("+ "+y[r++]);
            }
        }
        return text.ToString();
    }
    void ShowScript(TreeViewItem item){
        if(item?.Tag is Entry e&&result!=null)ScriptDialog(Win,result,e,-1);
    }
    void ScriptDialog(Window owner,Review review,Entry e,int i){
        var dlg=Dialog(e.Key);dlg.Owner=owner;
        var panel=new DockPanel{Margin=new Thickness(17),Background=Win.Background};dlg.Content=panel;
        Docked(panel,Caption(e.Key+"\n"+review.Chain(e)));
        var explanation=Caption(review.Explain(e));
        explanation.Foreground=ColorBrush(e.Merged&&!e.Partial?Green:e.Different?Yellow:Dim);
        Docked(panel,explanation);
        var tools=new DockPanel{Margin=new Thickness(0,4,0,12)};Docked(panel,tools);
        var provider=new ComboBox{MaxWidth=390,HorizontalAlignment=HorizontalAlignment.Left};
        var mode=new ComboBox{Width=155,Margin=new Thickness(12,0,0,0)};
        Docked(tools,mode,Dock.Right);tools.Children.Add(provider);
        foreach(int index in e.Providers){
            Resource sourceFile=review.Layers[index][e.Key];
            provider.Items.Add($"{index+1:00}   {review.Mods[index].Name}   /   "+(sourceFile.Member==null?review.Mods[index].Id:Path.GetFileName(sourceFile.Disk)));
        }
        provider.SelectedIndex=Math.Max(0,e.Providers.IndexOf(i));
        Choices(mode,new[]{T("差异","Diff"),T("源文件","Source"),T("最终内容","Final"),T("处理记录","Review log")},e.Providers.Count<2?2:0);
        var text=new ScriptView();panel.Children.Add(text);
        void Render(){
            try{
                string content;
                provider.IsEnabled=mode.SelectedIndex<2&&e.Providers.Count>0;
                if(mode.SelectedIndex==3)content=e.Decision+"\n"+review.Explain(e)+"\n"+review.Chain(e)+"\n"+T("来源数量：","Providers: ")+e.Providers.Count+
                    "\n"+string.Join("\n",e.Providers.Select(j=>review.Mods[j].Id+"  /  "+review.Layers[j][e.Key].Origin));
                else if(mode.SelectedIndex==2||e.Providers.Count==0)content=Preview(review.Final(e));
                else{
                    var bytes=review.Source(e,e.Providers[provider.SelectedIndex]);
                    content=mode.SelectedIndex==1?Preview(bytes):Diff(bytes,review.Final(e));
                }
                text.Display(content,mode.SelectedIndex);
            }catch(Exception ex){text.Display(ex.Message,3);}
        }
        provider.SelectionChanged+=(s,args)=>Render();mode.SelectionChanged+=(s,args)=>Render();Render();dlg.ShowDialog();
    }

    class FileRow {
        public Resource File;
        public string Path,Key,State,Decision;
        public long Size;
        public Entry Entry;
    }
    void Inspect(ListBox list){
        string id=Selected(list);
        if(id==null||mods[id].Root==null)return;
        Mod m=mods[id];int index=ids.IndexOf(id);
        var dlg=Dialog(T("检查文件","Inspect files")+"  /  "+m.Name);
        var panel=new DockPanel{Margin=new Thickness(16)};dlg.Content=panel;
        Docked(panel,Caption(m.Name+"\n"+m.Root));
        var stats=Caption(T("正在读取…","Reading…"));Docked(panel,stats);
        var tools=new DockPanel{Margin=new Thickness(0,4,0,12)};Docked(panel,tools);
        var filter=new TextBox{ToolTip=T("路径、文件名或扩展名","Path, name or extension")};
        var mode=new ComboBox{Width=150,Margin=new Thickness(10,0,0,0)};
        Choices(mode,new[]{T("全部文件","All files"),T("可审查脚本","Supported scripts"),T("被覆盖","Overridden"),T("覆盖其他","Overrides"),T("生成合并","Merged"),T("其他文件","Other files"),T("单一来源","One source"),T("相同副本","Identical")},0);
        Docked(tools,mode,Dock.Right);tools.Children.Add(filter);
        var detail=Caption("");Docked(panel,detail,Dock.Bottom);
        var bar=new DockPanel{Margin=new Thickness(0,8,0,0)};Docked(panel,bar,Dock.Bottom);
        var prev=new Button{Content=T("上一页","Previous")};var next=new Button{Content=T("下一页","Next")};var count=Caption("");
        Docked(bar,next,Dock.Right);Docked(bar,prev,Dock.Right);bar.Children.Add(count);
        var files=new TreeView();panel.Children.Add(files);
        List<FileRow> rows=null;
        Review snapshot=null;
        int page=0;
        void Render(){
            if(rows==null)return;
            snapshot=result;
            int kind=mode.SelectedIndex;
            var group=rows.Where(f=>(f.Path.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0||f.Key?.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0)&&
                (kind==0||kind==1&&f.Key!=null||kind==5&&f.Key==null||f.Entry!=null&&
                (kind==2&&f.Entry.Lost.Contains(index)||kind==3&&f.Entry.Different&&f.Entry.Last==index||kind==4&&f.Entry.Merged||
                 kind==6&&f.Entry.Providers.Count==1||kind==7&&f.State==T("相同副本","Identical")))).ToList();
            files.Items.Clear();
            var folders=new Dictionary<string,TreeViewItem>();
            foreach(var f in group.Skip(page*1000).Take(1000)){
                string tag=f.Size<1024?f.Size+" B":(f.Size/1024d).ToString("N1")+" KB";
                if(f.Key!=null)tag+="    "+f.State+(f.Entry==null?"":"   →   "+f.Decision);
                var node=AddNode(files,folders,f.Path,tag,f.Entry?.Merged==true&&!f.Entry.Partial?Green:f.Entry?.Different==true?Yellow:Dim,f,group.Count<=100);
                node.ToolTip=f.File.Origin+"\n"+f.Key+"\n"+Tip(f.State)+"\n"+(f.Entry==null?Tip(f.Decision):snapshot.Explain(f.Entry));
            }
            count.Text=$"{group.Count:N0}   ·   {page+1} / {Math.Max(1,(group.Count+999)/1000)}";
            prev.IsEnabled=page>0;next.IsEnabled=group.Count>(page+1)*1000;
            detail.Text=T("文件大小  ·  原生覆盖 → 最终处理  ·  双击查看脚本","Size  ·  Native priority → Final result  ·  Double-click a script to inspect");
        }
        prev.Click+=(s,e)=>{page--;Render();};next.Click+=(s,e)=>{page++;Render();};
        mode.SelectionChanged+=(s,e)=>{page=0;Render();};filter.TextChanged+=(s,e)=>{page=0;Render();};
        files.SelectedItemChanged+=(s,e)=>{if((files.SelectedItem as TreeViewItem)?.Tag is FileRow f)detail.Text=f.Path+(f.Entry!=null?"\n"+snapshot.Chain(f.Entry)+"\n"+snapshot.Explain(f.Entry):"");};
        files.MouseDoubleClick+=(s,e)=>{
            if(!(Parent<TreeViewItem>(e.OriginalSource as DependencyObject)?.Tag is FileRow f))return;
            e.Handled=true;
            if(f.Entry!=null)ScriptDialog(dlg,snapshot,f.Entry,index);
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
                rows=raw;
                foreach(var f in rows.Where(f=>f.Key!=null)){
                    f.State=index<0?T("未启用","Disabled"):T("未审查","Not reviewed");
                    if(result!=null&&result.Paths.TryGetValue(f.Key,out var entry)&&entry.Providers.Contains(index)){
                        if(result.Layers[index][f.Key].Origin==f.File.Origin){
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
