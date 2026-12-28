using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Shell;
using System.Windows.Interop;
using Microsoft.Win32;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
static class View {
    public static string InlineText(TextBlock block)=>string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text));
    public const string Green="#63DEBC",Blue="#80B9FF",Yellow="#FFC277",Red="#FF908B",Dim="#A0B3C7";
    public static Brush ColorBrush(string hex)=> (Brush)new BrushConverter().ConvertFromString(hex);
    public static string Pref(string key)=>Registry.GetValue(@"HKEY_CURRENT_USER\Software\GEMManager\Preferences",key,null) as string;
    public static void Remember(string key,string value)=>Registry.SetValue(@"HKEY_CURRENT_USER\Software\GEMManager\Preferences",key,value);
    public static string Tip(string value){
        if(value==T("完全被覆盖","Fully overridden"))return T("全部已审查脚本都被后面的不同版本替换，其他资源仍可能生效。","Later mods replace all reviewed scripts. Other assets may still work.");
        if(value==T("部分被覆盖","Partial loss"))return T("部分已审查脚本被后面的模组替换。","Later mods replace some reviewed scripts.");
        if(value==T("无冲突","No conflicts"))return T("已审查的脚本没有内容不同的同名文件，其他资源未检查。","No conflicting script contents found. Other assets are not checked.");
        if(value==T("资源包","Packed"))return T("直接读取资源包内脚本，原包不变。","Read scripts directly from packages without changing them.");
        if(value==T("原生优先","Native priority"))return T("没有生成合并文件，按顺序使用最后一个版本。","No patch for this path. The last provider wins.");
        if(value==T("生成合并","Merged"))return T("应用时写入排在最后的本地补丁，不改源模组。","Applying writes a local patch loaded last. Originals are unchanged.");
        if(value==T("覆盖其他","Overrides"))return T("当前方案仍采用此模组的整份文件，替换前面模组的不同版本。","The current plan uses this file instead of earlier versions.");
        if(value==T("参与合并","Merged paths"))return T("这些路径将写入补丁，不再计入整文件覆盖。单个字段仍按规则选择。","Patched paths no longer count as whole-file overrides. Individual fields may still differ.");
        if(value==T("相同副本","Identical"))return T("文件内容与最后的提供者一致。","Identical to the last provider.");
        if(value==T("差异文件","Differences"))return T("显示存在内容冲突或生成补丁的路径。","Show conflicts and patched scripts.");
        if(value==T("全部脚本","All scripts"))return T("包括只有一个提供者的散装脚本。","Include unique loose scripts.");
        return value;
    }
    public static void Choices(ComboBox b,string[] names,int selected){
        b.Items.Clear();
        foreach(var name in names)b.Items.Add(new ComboBoxItem{Content=name,ToolTip=Tip(name)});
        b.SelectedIndex=Math.Max(0,selected);
    }
    public static TNode Parent<TNode>(DependencyObject node) where TNode:DependencyObject {
        while(node!=null&&!(node is TNode))
            node=node is FrameworkContentElement inline?inline.Parent:VisualTreeHelper.GetParent(node);
        return node as TNode;
    }
    public static TNode Child<TNode>(DependencyObject node) where TNode:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
            var child=VisualTreeHelper.GetChild(node,i);
            var found=child as TNode??Child<TNode>(child);
            if(found!=null)return found;
        }
        return null;
    }
}
class Row : System.ComponentModel.INotifyPropertyChanged {
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    public bool Ordered{get;set;}
    public Mod Item{get;set;}
    public System.Windows.Media.Imaging.BitmapSource Cover=>Item.Cover;
    public string CoverText=>Cover==null?ModDisplay.Initials(Name):"";
    public string CoverBackground=>ModDisplay.Tint(Id);
    public string Date=>Item.Updated?.ToString("yyyy-MM-dd")??"";
    public string TimeTip=>Item.Updated.HasValue?T("工坊更新（本地时间）：","Workshop update (local time): ")+Item.Updated.Value.ToString("yyyy-MM-dd HH:mm"):"";
    public string DateLabel=>Item.Updated.HasValue?(Ordered?"":T("更新 ","Updated "))+Date:"";
    public double Height=>Ordered?82:78;
    public Visibility LibraryVisible=>Ordered?Visibility.Collapsed:Visibility.Visible;
    public Visibility IssueVisible=>Ordered?Visibility.Visible:Visibility.Collapsed;
    public TextBlock IssueLabel{get;private set;}
    public string Issues=>IssueLabel==null?"":InlineText(IssueLabel);
    public void Diagnostics(TextBlock label,string tooltip){
        label.Cursor=Cursors.Hand;
        label.ToolTip=tooltip;
        label.Tag="diagnostics";
        label.FontSize=12;
        IssueLabel=label;
        PropertyChanged?.Invoke(this,new System.ComponentModel.PropertyChangedEventArgs(nameof(IssueLabel)));
    }
    public string Id{get;set;}
    public string Name{get;set;}
    public string Number{get;set;}
    public string Detail{get;set;}
    public string Badge{get;set;}
    public string Tone{get;set;}
    public string Tint=>Badge==""?"Transparent":"#22"+Tone.Substring(1);
    public VersionCheck Version{get;set;}
    public string Range=>Ordered||Version==null?"":(Version.Warn?"⚠ ":"")+Version.Range;
    public string RangeTone=>Version?.Warn==true?Yellow:Dim;
    public string VersionTip=>Version?.Tooltip;
    public string Tip=>Name+"\n"+Id+(Badge==""?"":"\n"+View.Tip(Badge))+(Version==null?"":"\n"+VersionTip)+(TimeTip==""?"":"\n"+TimeTip);
}
partial class Main {
    public Window Win;
    public string game,profile;
    public Profile config;
    public ModCatalog mods=new ModCatalog(new GameBuild());
    public List<string> ids=new List<string>();
    List<string> saved=new List<string>();
    string plan="";
    public Review result;
    bool locked,busy,starting=true;
    int serial;
    readonly DispatcherTimer queryDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
    readonly System.Threading.SemaphoreSlim gate=new System.Threading.SemaphoreSlim(1,1);
    public W Get<W>(string key) where W:FrameworkElement=>(W)Win.FindName(key);
    Button B(string k)=>Get<Button>(k);
    TextBlock L(string k)=>Get<TextBlock>(k);
    TextBox X(string k)=>Get<TextBox>(k);
    ComboBox C(string k)=>Get<ComboBox>(k);
    CheckBox K(string k)=>Get<CheckBox>(k);
    ListBox left,order;
    TreeView tree;
    string Selected(ListBox box)=>(box.SelectedItem as Row)?.Id;
    void Bind(string k,Action action)=>B(k).Click+=(s,e)=>action();
    void Tell(string msg){L("Status").Text=msg;L("Status").ToolTip=msg;}
    void Error(Exception e){Tell(e.Message);MessageBox.Show(Win,e.Message,"GEM Manager",MessageBoxButton.OK,MessageBoxImage.Warning);}
    bool Confirm(string message)=>MessageBox.Show(Win,message,"GEM Manager",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    bool Discard()=>ids.SequenceEqual(saved)||Confirm(T("放弃尚未应用的改动？","Discard pending changes?"));
    public Main(){
        using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Win=(Window)XamlReader.Load(src);
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width-18);
        Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height-24);
        WindowChrome.SetWindowChrome(Win,new WindowChrome{CaptionHeight=56,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        foreach(string key in new[]{"Toolbar","WindowButtons","VersionBadge"})
            WindowChrome.SetIsHitTestVisibleInChrome(Get<FrameworkElement>(key),true);
        Win.SourceInitialized+=(s,e)=>{
            var source=(HwndSource)PresentationSource.FromVisual(Win);
            source.CompositionTarget.BackgroundColor=((SolidColorBrush)Win.Background).Color;
        };
        Bind("MinWindow",()=>SystemCommands.MinimizeWindow(Win));
        Bind("MaxWindow",()=>{if(Win.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(Win);else SystemCommands.MaximizeWindow(Win);});
        Bind("CloseWindow",()=>Win.Close());
        Win.StateChanged+=(s,e)=>WindowLabels();
        var progress=new TranslateTransform();
        Get<Border>("LoadingBar").RenderTransform=progress;
        progress.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-40,252,TimeSpan.FromSeconds(1.1)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut},AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
        left=Get<ListBox>("Library");order=Get<ListBox>("Order");tree=Get<TreeView>("Tree");
        Bind("Lang",()=>{English=!English;Remember("language",English?"en":"zh");Translate();Changed(Selected(order));});
        Bind("Load",()=>ListDialog(false));Bind("Save",()=>ListDialog(true));
        Bind("Reload",()=>{if(Discard())Scan();});Bind("Settings",Setup);
        Bind("LibInspect",()=>Inspect(left));Bind("Inspect",()=>Inspect(order));
        Bind("Clear",()=>{if(ids.Count!=0&&Confirm(T("清空草稿？不会删除文件。","Clear draft? Files will not be deleted."))){ids.Clear();Changed();}});
        Bind("Remove",()=>Drop(Selected(order),-1));Bind("Toggle",Toggle);
        Bind("Up",()=>Move(-1));Bind("Down",()=>Move(1));
        Bind("Rescan",()=>Scan(keepDraft:true));
        Bind("Checks",()=>ShowFindings(false));
        Bind("BackToFiles",()=>C("Kind").SelectedIndex=previousKind);
        Bind("FixOrder",FixOrder);
        Bind("Details",()=>{if(ShowingIssues)OpenFinding();else ShowScript(tree.SelectedItem as TreeViewItem);});
        Findings.SelectionChanged+=(s,e)=>{if(ShowingIssues)FindingSelection();};
        Findings.MouseDoubleClick+=(s,e)=>{if(Parent<ListBoxItem>(e.OriginalSource as DependencyObject)!=null)OpenFinding();};
        Findings.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)OpenFinding();};
        Bind("Expand",()=>Expand(tree,true));Bind("Collapse",()=>Expand(tree,false));
        Bind("Apply",()=>Apply(false));Bind("Play",()=>Apply(true));
        K("Merge").Click+=(s,e)=>Changed(Selected(order));
        K("Linked").Click+=(s,e)=>{if(!ShowingIssues&&K("Linked").IsChecked==true)C("Kind").SelectedIndex=1;Tree();};
        C("Source").SelectionChanged+=(s,e)=>{if(!locked)Library();};
        C("Kind").SelectionChanged+=(s,e)=>{if(!locked)Tree();};
        X("Find").TextChanged+=(s,e)=>{L("FindHint").Visibility=X("Find").Text.Length==0?Visibility.Visible:Visibility.Hidden;Library();};
        queryDelay.Tick+=(s,e)=>{queryDelay.Stop();Tree();};
        X("Query").TextChanged+=(s,e)=>{L("QueryHint").Visibility=X("Query").Text.Length==0?Visibility.Visible:Visibility.Hidden;queryDelay.Stop();queryDelay.Start();};
        order.SelectionChanged+=(s,e)=>{if(!locked){Selection();if(K("Linked").IsChecked==true)Tree();}};
        left.SelectionChanged+=(s,e)=>{if(!locked)LibSelection();};
        tree.SelectedItemChanged+=(s,e)=>FileSelection();
        tree.MouseDoubleClick+=(s,e)=>{var node=Parent<TreeViewItem>(e.OriginalSource as DependencyObject);if(node?.Tag is Entry){e.Handled=true;ShowScript(node);}};
        Win.PreviewKeyDown+=Keys;
        Win.Closing+=(s,e)=>{if(busy&&!starting||!Discard())e.Cancel=true;else{serial++;CancelChecks();}};
        AttachDrag(left);AttachDrag(order);
        Translate();
    }
    void WindowLabels(){
        bool maximized=Win.WindowState==WindowState.Maximized;
        Get<System.Windows.Shapes.Path>("MaxIcon").Data=Geometry.Parse(maximized?
            "M3.5,3.5 V1.5 H11.5 V9.5 H9.5 M1.5,3.5 H9.5 V11.5 H1.5 Z":"M1.5,1.5 H11.5 V11.5 H1.5 Z");
        void Label(string k,string text){
            B(k).ToolTip=text;
            System.Windows.Automation.AutomationProperties.SetName(B(k),text);
        }
        Label("MinWindow",T("最小化","Minimize"));
        Label("MaxWindow",maximized?T("向下还原","Restore"):T("最大化","Maximize"));
        Label("CloseWindow",T("关闭","Close"));
    }
    void Translate(){
        locked=true;
        WindowLabels();
        L("StartupPhase").Text=T("正在定位游戏与配置…","Locating the game and profile…");
        void Caption(string k,string zh,string en){B(k).Content=T(zh,en);}
        Caption("Load","读取列表","Load list");Caption("Save","保存列表","Save list");Caption("Reload","重新读取","Reload");
        Caption("FixOrder","调整本地前置顺序","Fix prerequisite order");
        Caption("BackToFiles","返回文件","Back to files");
        Caption("Lang","English","简体中文");Caption("Settings","设置","Settings");
        Caption("LibInspect","检查文件","Inspect files");Caption("Inspect","检查文件","Inspect");
        Caption("Up","↑  上移","↑  Up");Caption("Down","↓  下移","↓  Down");Caption("Remove","停用","Disable");
        Caption("Clear","清空","Clear");Caption("Rescan","重新审查","Rescan");Caption("Details","查看脚本详情","Inspect script");
        Caption("Expand","展开","Expand");Caption("Collapse","折叠","Collapse");Caption("Apply","应用到游戏","Apply to game");Caption("Play","▶   启动游戏","▶   Launch game");
        Choices(C("Source"),new[]{T("全部来源","All sources"),T("创意工坊","Workshop"),T("本地模组","Local"),T("未启用","Disabled"),T("已启用","Enabled"),T("版本异常","Version alerts")},C("Source").SelectedIndex);
        Choices(C("Kind"),new[]{T("差异文件","Differences"),T("全部脚本","All scripts"),T("生成合并","Merged"),T("原生优先","Native priority"),T("相同副本","Identical"),T("检查结果","Diagnostics"),T("本地前置","Prerequisites"),T("错误","Errors"),T("警告","Warnings"),T("提示","Hints"),T("游戏版本","Game versions")},C("Kind").SelectedIndex);
        K("Linked").Content=T("仅选中的模组","Selected only");
        K("Merge").Content=T("生成合并补丁","Build merge patch");
        K("Merge").ToolTip=Tip(T("生成合并","Merged"));
        L("LibraryHint").Text=T("拖入中栏启用，拖回停用  ·  双击检查","Drag across to toggle · Double-click to inspect");
        L("Priority").Text=T("越靠下优先级越高  ·  拖动排序，Esc 取消","Lower rows win  ·  Drag to sort, Esc to cancel");
        L("Priority").ToolTip=T("同一文件有不同版本时，最后加载的模组优先。","For conflicting files, the last mod wins.");
        L("DisableText").Text=T("松开以停用模组\n不会删除文件","Drop to disable\nMod files will be kept");
        L("Counts").ToolTip=T("原生数字未计算合并补丁。列表行显示应用当前方案后仍整份替换的文件数。","Native counts ignore the patch. List rows count whole-file overrides after applying this plan.");
        L("Summary").ToolTip=T("支持散装、PAK 和编号 PAT 内的脚本。回退时采用原生优先级。","Loose, PAK and numbered PAT scripts. Fallback uses native priority.");
        X("Find").ToolTip=L("FindHint").Text=T("搜索模组名或工坊 ID","Search name or Workshop ID");
        X("Query").ToolTip=L("QueryHint").Text=T("筛选脚本路径","Filter script paths");
        locked=false;
    }
    void Keys(object s,KeyEventArgs e){
        if(e.Key==Key.Escape&&source!=null){CancelDrag();e.Handled=true;return;}
        if(starting||busy||source!=null)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.F5){if(Discard())Scan();}
        else if(Keyboard.Modifiers==ModifierKeys.Control&&key==Key.O)ListDialog(false);
        else if(Keyboard.Modifiers==ModifierKeys.Control&&key==Key.S)ListDialog(true);
        else if(order.IsKeyboardFocusWithin&&key==Key.Delete)Drop(Selected(order),-1);
        else if(order.IsKeyboardFocusWithin&&Keyboard.Modifiers==ModifierKeys.Alt&&(key==Key.Up||key==Key.Down))Move(key==Key.Up?-1:1);
        else if(left.IsKeyboardFocusWithin&&key==Key.Space)Toggle();
        else if(key==Key.Enter&&(left.IsKeyboardFocusWithin||order.IsKeyboardFocusWithin))Inspect(left.IsKeyboardFocusWithin?left:order);
        else return;
        e.Handled=true;
    }
    public async void Start(){
        try{
            var paths=await Task.Run(()=>{
                var root=Pref("Game");
                if(!Files.IsGame(root))root=Files.Discover();
                var options=Pref("Profile");
                if(!File.Exists(options)){var ps=Files.Profiles();options=ps.Length==1?ps[0]:null;}
                return (root,options);
            });
            if(!Win.IsLoaded)return;
            game=paths.root;profile=paths.options;
            if(game==null){Changed();Setup();}else Scan();
        }catch(Exception ex){Changed();Error(ex);}
    }
    void Ready(){
        if(!starting)return;
        starting=false;
        foreach(string k in new[]{"Toolbar","Workspace","Footer"})Get<FrameworkElement>(k).Visibility=Visibility.Visible;
        var loading=Get<Grid>("Startup");
        Get<Border>("LoadingBar").RenderTransform.BeginAnimation(TranslateTransform.XProperty,null);
        loading.Visibility=Visibility.Collapsed;
        Get<Grid>("Root").Children.Remove(loading);
    }
    void Setup(){
        var dlg=new Window{Title=T("游戏与配置","Game and profile"),Owner=Win,Width=650,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Win.Background,Foreground=Win.Foreground,Resources=Win.Resources};
        var box=new StackPanel{Margin=new Thickness(18)};dlg.Content=box;
        TextBox Field(string title,string path,bool gameDir){
            box.Children.Add(new TextBlock{Text=title,Margin=new Thickness(4,8,0,6)});
            var line=new DockPanel();box.Children.Add(line);
            var pick=new Button{Content=T("浏览","Browse")};DockPanel.SetDock(pick,Dock.Right);line.Children.Add(pick);
            var value=new TextBox{Text=path??""};line.Children.Add(value);
            pick.Click+=(s,e)=>{
                var open=new OpenFileDialog{Filter=gameDir?"Gates of Hell|call_to_arms.exe":"Profile|options.set",InitialDirectory=gameDir?game:Path.GetDirectoryName(profile??Files.Profiles().FirstOrDefault()??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"options.set"))};
                if(open.ShowDialog(dlg)==true)value.Text=gameDir?Path.GetFullPath(Path.Combine(Path.GetDirectoryName(open.FileName),@"..\..")):open.FileName;
            };return value;
        }
        var dir=Field(T("游戏根目录 / 选择 call_to_arms.exe","Game root / select call_to_arms.exe"),game,true);
        var cfg=Field(T("用户配置 options.set（留空只读）","Profile options.set (blank for read only)"),profile,false);
        var ok=new Button{Content=T("读取配置","Load profile"),Margin=new Thickness(2,18,2,0)};box.Children.Add(ok);
        ok.Click+=(s,e)=>dlg.DialogResult=true;
        if(dlg.ShowDialog()!=true||!Discard())return;
        try{
            string folder=Path.GetFullPath(dir.Text.Trim()),path=cfg.Text.Trim()==""?null:Path.GetFullPath(cfg.Text.Trim());
            if(!Files.IsGame(folder))throw new InvalidDataException("resource/gamelogic.pak");
            if(path!=null)Profile.Open(path);
            Scan(folder,path);
        }catch(Exception e){Error(e);}
    }
    void Busy(bool on){
        busy=on;
        foreach(string k in new[]{"Toolbar","Workspace","Footer"})Get<FrameworkElement>(k).IsEnabled=!on;
    }
    public async void Scan(string newGame=null,string newProfile=null,bool keepDraft=false){
        if(busy)return;
        if(newGame==null&&!Files.IsGame(game)){if(starting)Changed();Setup();return;}
        Busy(true);Tell(T("正在读取模组…","Reading mods…"));
        if(starting)L("StartupPhase").Text=T("正在读取模组与版本声明…","Reading mods and version ranges…");
        string folder=newGame??game,path=newGame==null?profile:newProfile;
        try{
            var cfg=keepDraft?config:path==null?null:await Task.Run(()=>Profile.Open(path));
            var found=await Task.Run(()=>Files.Catalog(folder));
            if(!Win.IsLoaded)return;
            game=folder;profile=path;config=cfg;mods=found;
            if(keepDraft){ids=Resolve(ids);Changed(Selected(order));return;}
            if(newGame!=null){Remember("Game",game);Remember("Profile",profile??"");}
            saved=Resolve((cfg?.Order??new List<string>()).Where(id=>!found.TryGetValue(id,out var mod)||!mod.Patch));
            ids=saved.ToList();plan="";Changed();
        }catch(Exception e){if(starting)Changed();Error(e);}finally{Busy(false);}
    }
    List<string> Resolve(IEnumerable<string> keys){
        return keys.Select(id=>{
            if(!mods.TryGetValue(id,out var m))mods[id]=m=new Mod{Id=id,Name=id.Split('/')[1],Issue="missing"};
            return m.Id;
        }).ToList();
    }
    void ListDialog(bool save){
        try{
            FileDialog dlg=save?(FileDialog)new SaveFileDialog{FileName=plan==""?"GEM":plan,AddExtension=true,DefaultExt=".json"}:new OpenFileDialog();
            dlg.Filter="GEM list|*.json";
            if(dlg.ShowDialog(Win)!=true)return;
            if(save)Files.SaveList(dlg.FileName,ids);
            else{var keys=Files.LoadList(dlg.FileName);if(!Discard())return;ids=Resolve(keys);}
            plan=Path.GetFileNameWithoutExtension(dlg.FileName);
            if(save)Header();else Changed();
        }catch(Exception e){Error(e);}
    }
    void Header(){
        var build=mods.Build;
        var badge=Get<Border>("VersionBadge");
        badge.Visibility=game==null?Visibility.Collapsed:Visibility.Visible;
        badge.ToolTip=build.Tip;
        L("GameVersion").Text="GoH  "+build.Label;
        L("GameVersion").Foreground=ColorBrush(build.Number==null?Yellow:Green);
        L("Unsaved").Text=T("●  未应用","●  Not applied");
        L("Unsaved").Visibility=ids.SequenceEqual(saved)?Visibility.Collapsed:Visibility.Visible;
        L("Profile").Text=(plan==""?T("游戏配置","Game profile"):plan)+"   /   "+(config==null?T("只读 · 设置","Read only · Settings"):new DirectoryInfo(Path.GetDirectoryName(profile)).Name);
        L("Profile").ToolTip=profile;
        L("Patch").Text=T("已启用补丁   ","Active patch   ")+(config?.Order.LastOrDefault(id=>Files.PatchId.IsMatch(id))??T("无","None"));
        L("Location").Text=game??T("请在设置中选择游戏。","Select game in Settings.");
        L("Location").ToolTip=game;
    }
    void Library(string focus=null){
        locked=true;
        focus=focus??Selected(left);
        int filter=C("Source").SelectedIndex;
        var items=new List<Row>();
        foreach(var m in mods.Values.OrderBy(m=>m.Name)){
            bool active=ids.Contains(m.Id),local=m.Id.StartsWith("local/");
            if(filter==5&&m.Compatibility?.Warn!=true)continue;
            if(m.Patch||(!active&&m.Root==null)||filter==1&&local||filter==2&&!local||filter==3&&active||filter==4&&!active||(m.Name+" "+m.Id).IndexOf(X("Find").Text.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
            items.Add(new Row{Item=m,Id=m.Id,Name=m.Name,Version=m.Compatibility,Number=active?"✓":"+",Detail=(local?T("本地","Local"):T("工坊","Workshop"))+"  /  "+m.Id.Split('/')[1],
                Tone=m.Issue!=""?Yellow:active?Green:Dim,Badge=m.Issue!=""?new Review().Reason(m):active?T("已启用","Enabled"):m.Packed?T("资源包","Packed"):""});
        }
        var scroll=Child<ScrollViewer>(left);double y=scroll?.VerticalOffset??0;
        left.ItemsSource=items;left.SelectedIndex=Math.Max(0,items.FindIndex(x=>x.Id==focus));
        scroll?.ScrollToVerticalOffset(y);
        L("LibraryTitle").Text=T("全部模组","All mods")+"   "+items.Count;
        locked=false;LibSelection();
    }
    void LibSelection(){
        var id=Selected(left);
        B("Toggle").IsEnabled=id!=null;
        B("LibInspect").IsEnabled=id!=null&&mods[id].Root!=null;
        B("Toggle").Content=ids.Contains(id)?T("停用模组","Disable mod"):T("加入当前排序","Enable mod");
    }
    void Toggle(){
        string key=Selected(left);Drop(key,ids.Contains(key)?-1:ids.Count);
    }
    void Move(int d){
        int i=order.SelectedIndex;
        if(i>=0&&i+d>=0&&i+d<ids.Count)Drop(ids[i],i+d+(d>0?1:0));
    }
    public void Drop(string key,int gap){
        if(key==null||busy||!mods.ContainsKey(key))return;
        int i=ids.IndexOf(key);
        if(gap<0){
            if(i<0)return;
            ids.RemoveAt(i);Changed(ids.Count==0?null:ids[Math.Min(i,ids.Count-1)],key);
        }else{
            if(i>=0){ids.RemoveAt(i);if(gap>i)gap--;}
            ids.Insert(Math.Min(gap,ids.Count),key);Changed(key,key);
        }
    }
    void Ranking(string focus){
        locked=true;
        var items=new List<Row>();
        for(int i=0;i<ids.Count;i++){
            Mod m=mods[ids[i]];
            var row=new Row{Item=m,Ordered=true,Id=m.Id,Name=m.Name,Version=m.Compatibility,Number=(i+1).ToString("00"),Detail=m.Id,Tone=Dim,Badge=T("待审查","Pending")};
            if(m.Issue!=""){row.Tone=Red;row.Badge=new Review().Reason(m);}
            else if(result?.Unchecked.Contains(i)==true){row.Tone=Red;row.Badge=T("未完整分析","Incomplete");}
            else if(result!=null){
                int l=result.FinalLost[i],w=result.FinalWon[i],n=result.Total[i],merged=result.Combined[i];
                row.Tone=n==0?Dim:l==n?Red:l>0?Yellow:w>0?Blue:Green;
                row.Badge=n==0?T("无脚本","No scripts"):l==n?T("完全被覆盖","Fully overridden"):l>0?T("部分被覆盖","Partial loss"):w>0?T("覆盖其他","Overrides"):merged>0?T("参与合并","Merged paths"):T("无冲突","No conflicts");
                row.Detail=T("被覆盖 ","Lost ")+l+T("  ·  覆盖 ","  ·  Won ")+w+T("  ·  合并 ","  ·  Merged ")+merged;
            }
            UpdateRow(row);
            items.Add(row);
        }
        order.ItemsSource=items;
        order.SelectedIndex=Math.Max(0,ids.IndexOf(focus));
        if(order.SelectedItem!=null)order.ScrollIntoView(order.SelectedItem);
        L("OrderTitle").Text=T("当前排序","Load order")+"   "+ids.Count;
        locked=false;Selection();
    }
    void Selection(){
        int i=order.SelectedIndex;
        string key=Selected(order);
        B("Remove").IsEnabled=i>=0;B("Inspect").IsEnabled=i>=0&&mods[key].Root!=null;
        B("Up").IsEnabled=i>0;B("Down").IsEnabled=i>=0&&i<ids.Count-1;
        L("ModName").Text=i<0?T("从左栏拖入模组","Drag a mod here"):mods[key].Name;
        L("Counts").Text=key??"";L("Relations").Text="";
        if(i<0||result==null)return;
        var list=new List<string>();
        if(mods[key].Issue==""&&!result.Unchecked.Contains(i))L("Counts").Text=T("原生：被覆盖 ","Native: Lost ")+result.Lost[i]+"/"+result.Total[i]+T("  ·  覆盖 ","  ·  Won ")+result.Won[i];
        foreach(var g in result.Paths.Values.Where(e=>!e.Merged&&e.Lost.Contains(i)).GroupBy(e=>e.Last))list.Add(T("被覆盖  ","Overridden by  ")+result.Mods[g.Key].Name+" ("+g.Count()+")");
        foreach(var g in result.Paths.Values.Where(e=>!e.Merged&&e.Different&&e.Last==i).SelectMany(e=>e.Lost).GroupBy(v=>v))list.Add(T("覆盖  ","Overrides  ")+result.Mods[g.Key].Name+" ("+g.Count()+")");
        L("Relations").Text=string.Join("\n",list);L("Relations").ToolTip=L("Relations").Text;
    }

    public async void Changed(string focus=null,string lib=null){
        int request=++serial;
        BeginChecks();
        using var job=new System.Threading.CancellationTokenSource();
        comparing=job;
        var token=job.Token;
        result=null;Header();Library(lib);Ranking(focus);Tree();
        Ready();
        B("Apply").IsEnabled=B("Play").IsEnabled=false;
        L("Summary").Text="";
        bool merge=K("Merge").IsChecked==true;
        Tell(T("正在审查兼容性…","Reviewing compatibility…"));
        var active=ids.Select(k=>mods[k]).ToArray();
        try{
            await Task.Delay(120,token);
            if(request!=serial)return;
            var catalog=mods.Values.ToArray();
            var requirements=await Task.Run(()=>Dependencies.Check(active,catalog));
            if(request!=serial)return;
            deps=requirements;
            PublishChecks();
            await gate.WaitAsync(token);
            Review r;
            try{
                if(request!=serial)return;
                string folder=game;
                r=await Task.Run(()=>Review.Run(folder,active,merge,requirements,token),token);
            }finally{gate.Release();}
            while(source!=null&&serial==request)await Task.Delay(70);
            if(serial!=request)return;
            result=r;
            CheckCompatibility(r,request);
            Ranking(Selected(order));
            Tree();
            int packed=r.Layers.Sum(l=>l.Values.Count(f=>f.Member!=null));
            string summary=(r.Native?T("原生模式","Native mode"):T("合并 ","Merged ")+r.Patch.Count+T("  ·  回退 ","  ·  Fallback ")+r.Fallback)+T("  ·  包内脚本 ","  ·  Packed scripts ")+packed;
            L("Summary").Text=summary+(r.Warnings.Length==0?"":"\n"+r.Warnings[0]);
            L("Summary").ToolTip=string.Join("\n",r.Warnings.Concat(new[]{T("支持散装、PAK 和编号 PAT 内的脚本。回退时采用原生优先级。","Loose, PAK and numbered PAT scripts. Fallback uses native priority.")}));
            Tell(r.Warnings.Length>0?string.Join("\n",r.Warnings):T("文件比对完成   /   ","Comparison ready   /   ")+summary);
            B("Apply").IsEnabled=B("Play").IsEnabled=config!=null&&!active.Any(m=>m.Root==null);
            StartChecks(r,active,request);
        }catch(Exception e){
            if(serial!=request)return;
            Tell(T("审查失败：","Review failed: ")+e.Message);
            Review fallback=null;
            try{fallback=await Task.Run(()=>Review.Run(game,active,false,requirements:null,token:token),token);}
            catch(Exception ex){if(request!=serial)return;Tell(e.Message+"\n"+ex.Message);}
            if(request!=serial)return;
            CheckCompatibility(fallback,request);
            StartChecks(fallback,active,request,true);
        }finally{if(comparing==job)comparing=null;}
    }
    async void Apply(bool launch){
        if(config==null||result==null||busy)return;
        var r=result;
        var notes=r.Warnings.Concat(new[]{InlineText((TextBlock)B("Checks").Content),T("启用模组：","Enabled mods: ")+ids.Count,T("合并脚本：","Merged scripts: ")+r.Patch.Count,
            T("当前补丁将替换或停用。修改配置前自动备份。","Replace or disable the current patch. Back up the profile before changes."),
            launch?T("应用后通过 Steam 启动？","Apply and launch via Steam?"):T("应用到游戏？","Apply to game?")});
        if(!Confirm(string.Join("\n",notes)))return;
        Busy(true);
        try{
            Tell(T("正在校验并应用…","Verifying and applying…"));
            config=await Task.Run(()=>r.Apply(game,config));
            saved=ids.ToList();Header();Tell(T("已应用","Applied"));
            if(launch){
                Profile.EnsureClosed();
                if(!Files.IsGame(game)||!Files.Read(profile).SequenceEqual(config.Raw))throw new IOException("options.set");
                Process.Start(new ProcessStartInfo("steam://rungameid/400750"){UseShellExecute=true});
            }
        }catch(Exception e){Error(e);}finally{Busy(false);}
    }
}
}
