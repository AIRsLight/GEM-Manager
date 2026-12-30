using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    enum Pick { Game,Profile,LoadList,SaveList,Folder,Zip,Log }
    string lastListDir,lastExportDir,lastLogDir;
    sealed class Choice {
        public string Name{get;set;}
        public string Path;
        public bool Folder;
        public string Description=>Folder?T("文件夹","Folder"):System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
        public string Ink=>Folder?"#DBB375":Blue;
        public string Icon=>Folder?"M1,4 V2 H7 L9,4 H17 V15 H1 Z M1,6 H17":"M3,1 H10 L15,6 V16 H3 Z M10,1 V6 H15 M6,9 H12 M6,12 H11";
    }
    string PickPath(Window owner,Pick kind,string initial=null){
        bool gameDir=kind==Pick.Game,configFile=kind==Pick.Profile,export=kind==Pick.Zip||kind==Pick.Folder;
        bool save=export||kind==Pick.SaveList||kind==Pick.Log;
        string required=gameDir?"call_to_arms.exe":configFile?"options.set":null;
        string extension=kind==Pick.Folder||required!=null?"":kind==Pick.Zip?".zip":kind==Pick.Log?".log":".json";
        string title=gameDir?T("选择游戏目录","Choose game folder"):configFile?T("选择玩家配置","Select game profile"):
            kind==Pick.Zip?T("保存扩展包","Save extension ZIP"):kind==Pick.Folder?T("保存为新文件夹","Save to a new folder"):
            kind==Pick.Log?T("保存诊断日志","Save diagnostic log"):save?T("保存列表","Save list"):T("读取列表","Load list");
        string docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dlg=Dialog(title,780,570,owner);
        var panel=new DockPanel{Margin=new Thickness(16)};dlg.Content=panel;
        var nav=new DockPanel{Margin=new Thickness(0,0,0,10)};Docked(panel,nav);
        var up=new Button{Content="↑",ToolTip=T("上级目录","Parent folder"),Margin=new Thickness(0,0,7,0)};
        Docked(nav,up,Dock.Left);
        var go=new Button{Content=T("前往","Go"),Margin=new Thickness(7,0,0,0)};Docked(nav,go,Dock.Right);
        var address=new TextBox{Name="Address",ToolTip=T("输入路径后按 Enter","Enter a path and press Enter")};nav.Children.Add(address);
        var footer=new StackPanel();Docked(panel,footer,Dock.Bottom);
        var hint=Caption("");hint.MaxHeight=52;hint.Foreground=ColorBrush(Dim);footer.Children.Add(hint);
        var actions=new DockPanel();footer.Children.Add(actions);
        var accept=Primary(gameDir?T("选择","Select"):save?T("保存","Save"):T("打开","Open"));
        accept.Name="Accept";
        var cancel=new Button{Content=T("取消","Cancel"),MinWidth=78};
        Docked(actions,accept,Dock.Right);Docked(actions,cancel,Dock.Right);
        var name=new TextBox{Name="FileName",Text=save?initial??"":required??"",Margin=new Thickness(0,0,8,0)};
        actions.Children.Add(name);
        var places=new StackPanel{Width=146,Margin=new Thickness(0,0,12,0)};
        Docked(panel,new ScrollViewer{Content=places,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Dock.Left);
        var items=new ListBox{ItemTemplate=(DataTemplate)Win.Resources["FileChoice"],HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Background=ColorBrush("#171F29"),BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#344354")};
        ScrollViewer.SetCanContentScroll(items,true);
        panel.Children.Add(items);
        string current=null,chosen=null;
        CancellationTokenSource loading=null;
        bool Include(string path)=>required!=null?Path.GetFileName(path).Equals(required,StringComparison.OrdinalIgnoreCase):
            extension!=""&&path.EndsWith(extension,StringComparison.OrdinalIgnoreCase);
        void Note(string msg,bool error=false){
            hint.Text=msg;hint.ToolTip=msg;hint.Foreground=ColorBrush(error?Yellow:Dim);
        }
        string ResolvePath(string input){
            string path=Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
            if(path.Length==0)throw Failure(msg=>new IOException(msg),"请输入路径或名称。","Enter a path or name.");
            return Path.GetFullPath(Path.Combine(current??docs,path));
        }
        async void Browse(string input){
            loading?.Cancel();
            using var job=new CancellationTokenSource();
            loading=job;
            accept.IsEnabled=items.IsEnabled=false;
            try{
                string path=ResolvePath(input);
                Note(T("正在读取目录…","Reading folder…"));
                var entries=await Task.Run(()=>{
                    var dir=new DirectoryInfo(path);
                    var list=dir.EnumerateFileSystemInfos().Where(f=>{
                        job.Token.ThrowIfCancellationRequested();
                        return (f.Attributes&FileAttributes.Directory)!=0||Include(f.Name);
                    }).Select(f=>new Choice{Path=f.FullName,Name=f.Name,Folder=f is DirectoryInfo})
                      .OrderByDescending(f=>f.Folder).ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
                    return list;
                },job.Token);
                if(job.IsCancellationRequested||!dlg.IsVisible)return;
                address.Text=current=path;
                up.IsEnabled=Directory.GetParent(path)!=null;
                items.ItemsSource=entries;
                if(!save)name.Text=required??"";
                if(entries.Length!=0)items.ScrollIntoView(entries[0]);
                Note(gameDir?T("进入游戏根目录后点击选择，或打开 binaries\\x64\\call_to_arms.exe。","Select the game root or open binaries\\x64\\call_to_arms.exe."):
                    kind==Pick.Folder?T("进入上级目录，输入新文件夹名。","Choose the parent folder and enter a new folder name."):
                    T("文件类型：","File type: ")+(required??"*"+extension));
            }catch(Exception e){
                if(!job.IsCancellationRequested){
                    if(current!=null)address.Text=current;
                    Note(e.Message,true);
                }
            }
            finally{
                if(loading==job){
                    loading=null;items.IsEnabled=true;
                    accept.IsEnabled=current!=null;
                }
            }
        }
        void Submit(string input,bool navigate=false){
            if(loading!=null&&!navigate)return;
            try{
                string path=ResolvePath(input);
                if(Directory.Exists(path)){
                    if(!gameDir||navigate){Browse(path);return;}
                }else if(navigate&&!File.Exists(path)){
                    Browse(path);return;
                }else if(gameDir||configFile){
                    if(!Include(path)||!File.Exists(path))throw Failure(msg=>new IOException(msg),"请选择 ","Select ",required);
                    if(gameDir)path=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path),@"..\.."));
                }else{
                    if(extension!=""&&!Include(path)){
                        if(!save||Path.HasExtension(path))throw Failure(msg=>new IOException(msg),"需要的扩展名：","Expected extension: ",extension);
                        path+=extension;
                    }
                    if(!Directory.Exists(Path.GetDirectoryName(path)))throw new DirectoryNotFoundException(Path.GetDirectoryName(path));
                    if(!save&&!File.Exists(path))throw Failure(msg=>new FileNotFoundException(msg),"找不到文件。","File not found.");
                    if(save&&(File.Exists(path)||Directory.Exists(path))){
                        if(export||Directory.Exists(path))throw Failure(msg=>new IOException(msg),"目标已存在，请选择新名称。","Destination exists. Choose a new name.");
                        if(!Prompt(dlg,kind==Pick.Log?T("替换现有日志？","Replace existing log?"):T("替换现有列表？","Replace existing list?"),path,true))return;
                    }
                }
                if(gameDir&&!Files.IsGame(path))throw Failure(msg=>new IOException(msg),"未找到游戏，请选择包含 binaries 和 resource 的目录。","Select the game folder containing binaries and resource.");
                chosen=path;
                if(export)lastExportDir=Path.GetDirectoryName(path);
                else if(kind==Pick.Log)lastLogDir=Path.GetDirectoryName(path);
                else if(!gameDir&&!configFile)lastListDir=Path.GetDirectoryName(path);
                dlg.DialogResult=true;
            }catch(Exception ex){Note(ex.Message,true);}
        }
        void OpenSelected(){
            if(!(items.SelectedItem is Choice item))return;
            if(item.Folder)Browse(item.Path);
            else Submit(item.Path);
        }
        void Place(string label,string path){
            if(string.IsNullOrEmpty(path))return;
            var button=new Button{Content=label,ToolTip=path,Margin=new Thickness(0,0,3,6),Padding=new Thickness(6,7,6,7)};
            button.Click+=(s,e)=>Browse(path);places.Children.Add(button);
        }
        Place(T("桌面","Desktop"),Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Place(T("文档","Documents"),docs);
        Place(T("游戏目录","Game folder"),game);
        string profiles=Path.Combine(docs,@"My Games\gates of hell\profiles");
        if(configFile)Place(T("玩家配置","Profiles"),profiles);
        foreach(string drive in Environment.GetLogicalDrives())Place(drive,drive);
        up.Click+=(s,e)=>{if(current!=null)Browse(Directory.GetParent(current)?.FullName??current);};
        go.Click+=(s,e)=>Submit(address.Text,true);
        address.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Submit(address.Text,true);}};
        name.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Submit(name.Text);}};
        items.SelectionChanged+=(s,e)=>{if(items.SelectedItem is Choice entry&&!entry.Folder)name.Text=entry.Name;};
        items.MouseDoubleClick+=(s,e)=>{if(Parent<ListBoxItem>(e.OriginalSource as DependencyObject)!=null)OpenSelected();};
        items.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;OpenSelected();}};
        cancel.Click+=(s,e)=>dlg.DialogResult=false;
        accept.Click+=(s,e)=>{
            if(!string.Equals(address.Text,current,StringComparison.OrdinalIgnoreCase)){Submit(address.Text,true);return;}
            if(gameDir&&name.Text==required&&!File.Exists(Path.Combine(current,required)))
                Submit(items.SelectedItem is Choice folder&&folder.Folder?folder.Path:current);
            else if(items.SelectedItem is Choice dir&&dir.Folder&&!save&&name.Text=="")Browse(dir.Path);
            else Submit(name.Text);
        };
        dlg.Closed+=(s,e)=>loading?.Cancel();
        dlg.Loaded+=(s,e)=>{
            var start=export?lastExportDir:kind==Pick.Log?lastLogDir:lastListDir;
            if(gameDir)start=initial;
            if(configFile)start=File.Exists(initial)?Path.GetDirectoryName(initial):profiles;
            address.Text=Directory.Exists(start)?start:Directory.Exists(docs)?docs:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Browse(address.Text);
            if(save&&dlg.ShowActivated){name.Focus();name.SelectAll();}
        };
        return dlg.ShowDialog()==true?chosen:null;
    }
}
}
