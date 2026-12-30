using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;
using static GEM.Texts;
namespace GEM {
static class Program {
    [STAThread] static int Main(string[] args){
        var app=new Application();
        bool test=args.Length==2&&(args[0]=="--self-test"||args[0]=="--audit-test"||args[0]=="--perf-test"||args[0]=="--mission-test"||args[0]=="--export-test"||args[0]=="--diff-test"||args[0]=="--shell-test"||args[0]=="--settings-test");
        try{
            var pref=test?"zh":View.Pref("language");
            English=UseEnglish(pref,CultureInfo.CurrentUICulture);
            var manager=new GEM.Main(pref,test?null:value=>View.Remember("language",value));
            void OnFirstFrame(Action action){
                void Rendered(object sender,EventArgs e){
                    manager.Win.ContentRendered-=Rendered;
                    action();
                }
                manager.Win.ContentRendered+=Rendered;
            }
            if(test){
                string folder=args[1];
                if(!Directory.Exists(folder)||Directory.EnumerateFileSystemEntries(folder).Any())return 3;
                ModSettings.SettingsRoot=Path.Combine(folder,"test-settings");
                manager.Win.ShowInTaskbar=false;manager.Win.ShowActivated=false;
                manager.Win.WindowStartupLocation=WindowStartupLocation.Manual;manager.Win.Left=-16000;manager.Win.Top=-16000;
                manager.Win.Width=1340;manager.Win.Height=780;
                OnFirstFrame(async()=>{
                    try{
                        if(args[0]=="--perf-test")await Task.Run(()=>Benchmark.Run(folder));
                        else if(args[0]=="--settings-test")await manager.SettingsTests(folder,
                            line=>File.AppendAllText(Path.Combine(folder,"test.log"),line+"\n"),(ok,note)=>{if(!ok)throw new InvalidOperationException(note);});
                        else if(args[0]=="--shell-test")await manager.ShellTests(folder);
                        else if(args[0]=="--diff-test")await manager.DiffTests(folder);
                        else if(args[0]=="--export-test")await Task.Run(()=>ExportTests.Run(folder));
                        else if(args[0]=="--mission-test")await Task.Run(()=>MissionTests.Run(folder));
                        else if(args[0]=="--audit-test")await manager.AuditTest(folder);
                        else await manager.Smoke(folder);
                        app.Shutdown(0);
                    }
                    catch(Exception ex){File.WriteAllText(Path.Combine(folder,"failed.txt"),ex.ToString());manager.ResetTest();app.Shutdown(1);}
                });
            }else OnFirstFrame(manager.Start);
            return app.Run(manager.Win);
        }catch(Exception e){
            if(test)Console.Error.WriteLine(e.ToString());
            else GEM.Main.StartupError(e.Message);
            return 2;
        }
    }
}
partial class Main {
    public void ResetTest(){saved=ids.ToList();savedOverrides=new System.Collections.Generic.HashSet<string>(overrides);CancelDrag();}
    public async Task AuditTest(string folder){
        game=Files.Discover();
        mods=await Task.Run(()=>Files.Catalog(game));
        void Log(string s)=>File.AppendAllText(Path.Combine(folder,"test.log"),s+"\n");
        void Check(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
        var build=new GameBuild{Number=GameBuild.Parse("1.0.6.9")};
        VersionCheck Range(string fields)=>VersionCheck.Parse("{mod\n"+fields+"\n}",build);
        Check(build.Label=="v1.069.0"&&GameBuild.Parse("1.0.7.0")>build.Number&&GameBuild.Parse("0.0.0.0")==null,"PE format");
        Check(!Range("{MinGameVersion \"1.069\"} {MAXGAMEVERSION 1.069.0}").Warn,"inclusive bounds");
        Check(!Range("{minGameVersion Any} {maxGameVersion \"any\"}").Warn,"unrestricted");
        Check(Range("{minGameVersion 1.070}").Outside&&Range("{maxGameVersion 1.068.9}").Outside,"upper/lower");
        Check(Range("{minGameVersion 1.069.1}").Outside,"patch version");
        Check(Range("{minGameVersion 1.070}{maxGameVersion 1.060}").Invalid&&Range("{maxGameVersion xx}").Invalid,"bad declaration");
        Check(!Range(";{minGameVersion 9.0}\n{desc \"{minGameVersion 9.0}\"}{other {minGameVersion 9.0}}").Declared,"skip comments, strings and nested fields");
        Check(!VersionCheck.Parse("{mod {minGameVersion 1.069}}",new GameBuild()).Warn,"unknown PE");
        Log(mods.Build.Tip);
        Log("Covers: "+mods.Values.Count(m=>m.Cover!=null)+"; installed dates: "+mods.Values.Count(m=>m.Updated!=null));
        Check(mods.Values.Where(m=>m.Cover!=null).All(m=>m.Cover.IsFrozen&&Math.Max(m.Cover.PixelWidth,m.Cover.PixelHeight)<=192),"cover thumbnails");
        Check(!mods.Values.Any(m=>m.Id.StartsWith("local/")&&m.Updated.HasValue),"no synthetic local timestamps");
        foreach(var m in mods.Values.Where(m=>m.Compatibility?.Warn==true||m.Compatibility?.Declared!=true))Log(m.Id+" "+m.Compatibility?.Description);
        var a=new Mod{Id="local/a",Name="A",Requires=new[]{"B","C","absent"}};
        var b=new Mod{Id="local/b",Name="B"};var c=new Mod{Id="local/c",Name="C"};
        var d=Dependencies.Check(new[]{a,b},new[]{a,b,c});
        Check(d.Sorted.SequenceEqual(new[]{b.Id,a.Id})&&d.Items.Count==3,"dependency order");
        b.Requires=new[]{"A"};
        d=Dependencies.Check(new[]{a,b},new[]{a,b,c});
        Check(d.Sorted==null&&d.Items.Count(x=>x.Short=="循环依赖")==2,"cycle");
        Check(Audit.Parse("set/a.inc","; (\n{a \")\"}\n{b )").Line==3&&Audit.Parse("set/b.inc","{a \"bad").Line==1,"syntax");
        var sample=new Mod{Id="local/test_macros",Name="Macro checks",Root=Path.Combine(folder,"test_macros")};
        var lib=Directory.CreateDirectory(Path.Combine(sample.Root,"resource","set","test_macros")).FullName;
        File.WriteAllText(Path.Combine(lib,"library.inc"),"(include \"left.inc\")\n(include \"right.inc\")");
        File.WriteAllText(Path.Combine(lib,"left.inc"),"(define \"sample\" {x 1})\n(define \"other\" {y 3})");
        File.WriteAllText(Path.Combine(lib,"right.inc"),"(define \"sample\" {x 2})\n{on spawn (define \"other\" {y 4})}");
        File.WriteAllText(Path.Combine(lib,"separate.inc"),"(define \"other\" {y 2})");
        var scope=new Audit();
        await Task.Run(()=>scope.Run(game,Review.Run(game,new[]{sample},false),default,_=>{}));
        var collision=scope.Items.Single(f=>f.Group=="宏重名");
        Check(collision.Path.EndsWith("right.inc")&&collision.Line==1&&collision.Message.Contains("left.inc:1")&&
            collision.Message.Contains("sample")&&collision.HasSource,"macro include scopes");
        Check(collision.Sites?.Count==2&&collision.Sites[1].Path.EndsWith("left.inc")&&collision.Sites[1].Line==1,"duplicate macro both sites");
        void TestSites(Finding issue,string file,bool selected){
            int stage=0,turns=0;
            string error=null;
            var tick=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            tick.Tick+=(s,e)=>{
                var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                if(window==null)return;
                try{
                    if(++turns>60)throw new InvalidOperationException("location timeout");
                    var view=View.Child<ScriptView>(window);
                    var combo=View.Child<ComboBox>(window);
                    if(view==null||view.MarkedLine==0)return;
                    var site=issue.Sites[stage==1?1:0];
                    Check(combo?.SelectedItem==site&&view.MarkedLine==site.Line&&view.CurrentEditor.FirstVisible<site.Line,"wrong definition selected");
                    var code=view.CurrentEditor.Code(site.Line-1);
                    Check(code.Contains(file=="macro"?"speed":site.Name),"definition line: "+code+" · "+site);
                    var panel=(DockPanel)window.Content;
                    if(stage==0){
                        var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bmp.Render(panel);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
                        using var image=File.Create(Path.Combine(folder,file+"-sites.png"));enc.Save(image);
                    }
                    if(stage==2){stage++;tick.Stop();window.Close();return;}
                    var name=stage++==0?"NextSite":"PreviousSite";
                    panel.Children.OfType<DockPanel>().First().Children.OfType<Button>().Single(b=>b.Name==name)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }catch(Exception ex){error=ex.ToString();tick.Stop();window.Close();}
            };
            tick.Start();if(selected)OpenFinding();else OpenSites(issue);tick.Stop();
            Check(stage==3&&error==null,file+" navigation: "+error);
            Log(file+" definition navigation OK: "+issue.Sites.Count);
        }
        string[] pair={"workshop/2981349449","workshop/3628274513"};
        var fixture=Path.Combine(folder,"fixture");
        var local=Path.Combine(fixture,"mods","a");
        Directory.CreateDirectory(Path.Combine(local,"resource","set"));
        File.WriteAllText(Path.Combine(local,"mod.info"),"{mod\n{name \"Test · Local requirements\"}\n;{require \"ignored\"}\n{require \"mod_2981349449\"} ;{require \"ignored\"}\n{maxGameVersion 1.068}\n}");
        a=Files.Catalog(fixture)["local/a"];
        a.Compatibility=VersionCheck.Parse(File.ReadAllText(Path.Combine(local,"mod.info")),build);
        Check(a.Compatibility.Report(a).Line==5,"mod.info line");
        Check(a.Requires.SequenceEqual(new[]{"mod_2981349449"}),"local require parser");
        File.WriteAllText(Path.Combine(a.Root,"resource","set","audit_test.inc"),"(include \"dependency.inc\")\n(\"unit_test_macro\")\n(include \"audit_test.inc\")\n{broken");
        mods[a.Id]=a;
        ids=pair.Reverse().ToList();saved=ids.ToList();Changed();
        for(int i=0;i<300&&pending==null;i++)await Task.Delay(100);
        Check(pending!=null,"first job");var obsolete=pending.Token;
        await Task.Delay(720);
        Drop(pair[0],0);Drop(a.Id,0);
        Check(obsolete.IsCancellationRequested,"cancel obsolete job");
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        Check(result!=null&&scanning&&deps.Sorted!=null&&B("FixOrder").IsVisible,"fast dependencies");
        saved=ids.ToList();Header();Snapshot(Path.Combine(folder,"pending.png"));
        var first=(Row)order.Items[0];
        ShowFindings(true);
        for(int i=0;i<650&&(scanning||checkingRules!=null);i++)await Task.Delay(100);
        Check(!scanning&&failure==""&&pending==null,"scan: "+progressText);
        Check(first==order.Items[0]&&Findings.IsVisible&&Findings.Items.Count==6,"inline results "+Findings.Items.Count);
        Check(first.Issues.Contains("前置顺序错误")&&first.Issues.Contains("3 错误"),first.Issues);
        var items=Findings.Items.Cast<Finding>().ToList();
        Check(items.Any(f=>f.Line==4&&f.Group=="语法")&&items.Any(f=>f.Line==3&&f.Group=="include")&&items.Any(f=>f.Line==1&&f.Group=="引用"),"line checks");
        Check(items.Count(f=>f.Short!=null&&!f.IsVersion)==1,"declared dependencies only");
        Check(first.Issues.Contains("版本不符")&&result.Warnings.Any(w=>w.Contains("版本不符")),"version warning");
        Findings.SelectedItem=items.Single(f=>f.Line==4);
        Check(B("Details").IsEnabled,"source available");
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        int ticks=0;bool viewed=false;
        timer.Tick+=(s,e)=>{
            var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
            if(window==null)return;
            var view=View.Child<ScriptView>(window);
            if(view!=null){view.CurrentEditor.SelectAll();viewed=view.CurrentEditor.SelectedText().Contains("{broken");}
            if(viewed||++ticks>50){timer.Stop();window.Close();}
        };
        timer.Start();OpenFinding();timer.Stop();Check(viewed,"source preview");
        Log(progressText);
        foreach(var row in order.Items.Cast<Row>())Log(row.Name+" "+row.Issues);
        Snapshot(Path.Combine(folder,"diagnostics.png"));
        order.SelectedIndex=1;
        var linked=Findings.Items.Cast<Finding>().ToList();
        Check(linked.Count>0&&linked.All(f=>Owners(f).Contains(pair[0]))&&linked.All(f=>f.ModId!=a.Id),"linked results");
        var conflict=linked.Single(f=>f.Group=="宏冲突"&&f.Path.EndsWith("/specialties.inc"));
        Check(conflict.Message.Contains("medic")&&conflict.Message.Contains("speed")&&
            conflict.RelatedMods.SequenceEqual(pair),"field-level macro diagnostics");
        Findings.SelectedItem=conflict;
        Check(B("Details").IsEnabled&&B("Details").Content.ToString().StartsWith("跳转到定义")&&conflict.Sites.Count>=2,"open macro conflict");
        TestSites(conflict,"macro",true);
        TestSites(collision,"duplicate",false);
        order.SelectedIndex=0;
        C("Kind").SelectedIndex=6;
        Check(Findings.Items.Count==1,"dependency filter");
        C("Kind").SelectedIndex=10;C("Source").SelectedIndex=5;
        Check(left.Items.Cast<Row>().Any(r=>r.Id==a.Id)&&left.Items.Cast<Row>().All(r=>r.Version.Warn),"library filter");
        Check(Findings.Items.Count==1&&((Finding)Findings.SelectedItem).IsVersion&&B("Details").IsEnabled,"versions filter");
        K("Linked").IsChecked=false;Tree();
        Check(Findings.Items.Count==3,"all active versions");
        Snapshot(Path.Combine(folder,"versions.png"));
        C("Source").SelectedIndex=0;
        B("BackToFiles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(tree.IsVisible&&!Findings.IsVisible,"back to files");
        ids=pair.ToList();saved=ids.ToList();K("Linked").IsChecked=false;Changed();
        for(int i=0;i<650&&(scanning||checkingRules!=null);i++)await Task.Delay(100);
        Check(!scanning&&failure==""&&!checks.Any(f=>f.ModId==a.Id)&&result.Patch.Count==3,"pair only");
        Snapshot(Path.Combine(folder,"pair-ready.png"));
        Log(progressText+" · "+Counts(checks));
        foreach(var f in ruleFindings)Log(f.Title+" · "+f.Message.Split('\n')[0]);
        var risk=ruleFindings.Single(f=>f.Message.Contains("naval_45mm_21k_fortification")&&f.Message.Contains("airs_freya_radar"));
        Check(risk.Owner.Contains("第 3 行第 3 列")&&risk.HasSource&&byMod[pair[1]].Contains(risk)&&!byMod[pair[0]].Contains(risk),"panel risk source");
        Check(!scriptFindings.Contains(risk)&&checks.Count(x=>x==risk)==1,"independent rule stream");
        C("Kind").SelectedIndex=8;X("Query").Text="按钮占位";Tree();
        Check(Findings.Items.Contains(risk),"normal warning filter");
        Findings.SelectedItem=risk;Findings.ScrollIntoView(risk);
        Snapshot(Path.Combine(folder,"slots.png"));
        Check(risk.Sites.Count>=2&&risk.Message.Split('\n').Length==2&&
            risk.Message.StartsWith("按钮优先级（高 → 低）：naval_45mm_21k_fortification → airs_freya_radar → fin_bunker"),
            "button warning shows priority from high to low, then mods");
        TestSites(risk,"buttons",true);
        X("Query").Clear();C("Kind").SelectedIndex=0;
        ruleFindings.Clear();
        var samples=new[]{28,137,222}.SelectMany((n,i)=>Enumerable.Range(0,n).Select(j=>new Finding{
            Owner=mods[ids[0]].Name,ModId=ids[0],Group="Test",Level=(Severity)i,Path="sample.set",Message="Sample "+j})).ToList();
        PublishChecks(samples);
        var label=((Row)order.Items[0]).IssueLabel;
        Check(View.InlineText(label)=="28 错误  ·  137 警告  ·  222 提示","severity summary: "+View.InlineText(label));
        foreach(var block in new[]{label,(TextBlock)B("Checks").Content}){
            var runs=block.Inlines.OfType<System.Windows.Documents.Run>().Where(r=>char.IsDigit(r.Text[0])).ToArray();
            Check(runs.Length==3&&runs.Select(r=>r.Foreground.ToString()).SequenceEqual(new[]{View.Red,View.Yellow,View.Blue}.Select(t=>View.ColorBrush(t).ToString())),"severity colors");
            Check(View.Parent<TextBlock>(runs[0])==block,"inline click");
        }
        Snapshot(Path.Combine(folder,"colors.png"));
        Log("OK");
    }
    void Snapshot(string path){
        Win.UpdateLayout();
        var grid=Get<Grid>("Root");
        var bmp=new RenderTargetBitmap((int)grid.ActualWidth,(int)grid.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(grid);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(path))enc.Save(f);
    }
    public async Task Smoke(string folder){
        void Check(bool value,string msg){if(!value)throw new InvalidOperationException(msg);}
        string log=Path.Combine(folder,"test.log");
        void Log(string msg)=>File.AppendAllText(log,msg+"\n");
        CheckDiff(Check);
        await Task.Delay(150);
        Snapshot(Path.Combine(folder,"startup.png"));
        Check(starting&&Get<Grid>("Startup").IsVisible&&!left.IsVisible,"startup cover");
        game=Files.Discover();Check(game!=null,"Steam");
        Scan();
        for(int i=0;i<300&&busy;i++)await Task.Delay(100);
        Check(!starting&&left.IsVisible&&mods.Build.Number!=null&&L("GameVersion").Text.Contains(mods.Build.Label),"startup complete");
        Log("Mods "+mods.Count+" "+mods.Build.Tip);
        foreach(var path in Files.Profiles()){
            var cfg=Profile.Open(path);Check(cfg.Raw.SequenceEqual(cfg.Render(cfg.Order)),"profile roundtrip");
        }
        string[] keys={"workshop/3628274513","workshop/3854804859","workshop/3861122726"};
        string pathName=Path.Combine(folder,"options.set");
        File.WriteAllText(pathName,"{options\r\n\t{video {mode 1}}\r\n\t{mods}\r\n}");
        profile=pathName;config=Profile.Open(pathName);
        var list=Path.Combine(folder,"list.json");Files.SaveList(list,keys.ToList());Check(Files.LoadList(list).SequenceEqual(keys),"list");
        ids=keys.ToList();
        var oldCatalog=mods;
        B("Rescan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<300&&busy;i++)await Task.Delay(100);
        Check(!busy&&mods!=oldCatalog&&ids.SequenceEqual(keys),"rescan preserves draft");
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        Check(result!=null,L("Status").Text);
        Log(result.Marker);Log("fallback "+result.Fallback);
        Check(result.Patch.Count==5,"patch count");
        await Task.Run(()=>PackageTests(folder,Log,Check));
        Directory.CreateDirectory(Path.Combine(folder,"mods"));
        string id=result.Install(folder);Check(id==result.Install(folder),"reuse");
        string infoPath=Path.Combine(folder,"mods",id.Substring(6),"mod.info");
        string chinese=File.ReadAllText(infoPath);
        Check(chinese.Contains("minGameVersion \""+mods.Build.Branch+"\"")&&chinese.Contains("脚本合并补丁"),"patch release and Chinese description");
        English=true;
        try{
            Check(result.Install(folder)==id&&File.ReadAllText(infoPath).Contains("GEM Manager - generated script patch. Load last."),"English patch description");
        }finally{English=false;}
        Check(result.Install(folder)==id&&File.ReadAllText(infoPath)==chinese,"reuse previous English patch in Chinese");
        string custom=chinese.Replace("脚本合并补丁","自定义说明");
        File.WriteAllText(infoPath,custom);
        bool refused=false;
        try{result.Install(folder);}catch(IOException){refused=true;}
        Check(refused&&File.ReadAllText(infoPath)==custom,"preserve custom description");
        File.WriteAllText(infoPath,chinese);
        Log("Patch description: zh -> en -> zh, stable ID, custom metadata preserved OK");
        var requested=ids.Concat(new[]{id}).ToList();
        bool closed=true;
        try{Profile.EnsureClosed();}catch(IOException){closed=false;}
        if(closed){
            var after=config.Save(requested);
            Check(after.Order.Count==4&&File.ReadAllText(pathName).Contains("{video {mode 1}}"),"apply");
        }else{
            Check(Files.Utf.GetString(config.Render(requested)).Contains(id.Substring(6)+":0")&&
                config.Raw.SequenceEqual(Files.Read(pathName)),"render only");
            Log("Profile write test skipped: game or editor running. Render checked in memory.");
        }
        await Task.Delay(100);Snapshot(Path.Combine(folder,"review.png"));
        var watch=System.Diagnostics.Stopwatch.StartNew();
        C("Kind").SelectedIndex=1;Win.UpdateLayout();
        Log("All scripts: "+result.Paths.Count+"; root nodes: "+tree.Items.Count+"; UI "+watch.ElapsedMilliseconds+" ms");
        Check(tree.Items.Count>0&&tree.Items.Count<result.Paths.Count,"lazy tree");
        var sample=result.Paths.Values.First(e=>e.Key.EndsWith("unit.reg"));
        ItemsControl node=tree;
        foreach(string part in sample.Key.Split('/')){
            if(node is Folder folderNode){folderNode.IsExpanded=true;folderNode.Materialize();}
            node=node.Items.Cast<TreeViewItem>().Single(item=>item.Header as string==part||item.Tag==sample);
        }
        Check(node.Tag==sample,"expanded path");
        C("Kind").SelectedIndex=0;
        C("Source").SelectedIndex=1;
        Snapshot(Path.Combine(folder,"workshop.png"));
        C("Source").SelectedIndex=0;
        X("Find").Text=keys[1];Win.UpdateLayout();
        source=left;row=(Row)left.SelectedItem;held=(ListBoxItem)left.ItemContainerGenerator.ContainerFromItem(row);
        UpdateDrag(order.TranslatePoint(new Point(62,218),Get<Grid>("Root")));
        await Task.Delay(180);Snapshot(Path.Combine(folder,"drag.png"));
        Check(gap==3,"drop gap");CancelDrag();
        source=order;row=(Row)order.SelectedItem;held=(ListBoxItem)order.ItemContainerGenerator.ContainerFromItem(row);
        UpdateDrag(left.TranslatePoint(new Point(40,120),Get<Grid>("Root")));
        Check(gap==-1&&Get<Border>("DisableHint").IsVisible,"disable target");
        CancelDrag();Check(!moving&&ids.SequenceEqual(keys),"cancel");
        int inspected=0;
        var watcher=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        int ticks=0;
        watcher.Tick+=(s,e)=>{
            var modal=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
            if(modal==null)return;
            var contents=View.Child<TreeView>(modal);
            inspected=contents?.Items.Count??0;
            if(inspected>0||++ticks>50){watcher.Stop();modal.Close();}
        };
        watcher.Start();Inspect(left);watcher.Stop();
        Check(inspected>0&&ids.SequenceEqual(keys),"inspect without removal");
        Log("Inspected "+inspected+" root entries");
        if(mods.TryGetValue("workshop/3113216568",out var cheats)&&cheats.Packed){
            X("Find").Text=cheats.Id;Win.UpdateLayout();
            inspected=0;ticks=0;watcher.Start();Inspect(left);watcher.Stop();
            Check(inspected>0&&ids.SequenceEqual(keys),"inspect PAK contents");
            Log("Inspected packed mod OK");
        }
        Drop(keys[1],0);Check(ids.Count==3&&ids[0]==keys[1],"reorder");
        Drop(keys[1],-1);Check(ids.Count==2,"disable");
        Drop(keys[1],1);Check(ids.SequenceEqual(keys),"enable");
        var reverse=await Task.Run(()=>Review.Run(game,keys.Reverse().Select(k=>mods[k]).ToArray(),true));
        Log("reverse "+reverse.Marker);
        Check(reverse.Patch.Count==1,"reverse");
        if(mods.ContainsKey("workshop/2981349449")){
            ids=new[]{"workshop/2981349449",keys[0]}.ToList();X("Find").Clear();Changed();
            for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
            Check(result!=null&&result.FinalLost[0]==0&&result.FinalWon[1]==0&&result.Combined[0]==3,"pair counts");
            Snapshot(Path.Combine(folder,"pair.png"));
            foreach(string key in new[]{"set/breed/presets/perks/specialties.inc","set/registry/unit.reg"}){
                var entry=result.Paths[key];
                Log(result.Explain(entry));
                Check(entry.Merged,"merged "+key);
                int step=0,scrollStage=0,retries=0;Exception error=null;
                var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
                timer.Tick+=(s,e)=>{
                    var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                    if(window==null)return;
                    try{
                        var panel=(DockPanel)window.Content;
                        var mode=panel.Children.OfType<DockPanel>().First().Children.OfType<Grid>().Single().Children.OfType<ComboBox>().Single();
                        var code=panel.Children.OfType<ScriptView>().First();
                        if(step==0&&mode.SelectedIndex<0){
                            var stock=mode.Items.Cast<ScriptSource>().FirstOrDefault(x=>x.Number=="◆"||x.Number=="∅");
                            if(stock==null&&++retries<80)return;
                            Check(stock!=null,"stock loaded");
                            mode.SelectedItem=stock;retries=0;return;
                        }
                        if(step==0&&code.Diff==null&&++retries<80)return;
                        window.UpdateLayout();
                        Check(code.CurrentEditor.Highlighted,"highlight "+step);
                        if(step==0){
                            Check(code.Diff!=null&&code.ReferenceEditor.IsVisible&&code.Diff.Changes.Count>1,"split diff");
                            var a=code.CurrentEditor;var b=code.ReferenceEditor;
                            double destination=scrollStage==1?Math.Min((code.Diff.Changes.Last()-4)*LineGutter.Pitch,a.ExtentHeight-a.ViewportHeight):
                                scrollStage==2?240:scrollStage==3?600:0;
                            bool aligned=Math.Abs(a.VerticalOffset-b.VerticalOffset)<.1&&Math.Abs(a.VerticalOffset-destination)<.1;
                            if(!aligned&&++retries<15)return;
                            Check(aligned,$"linked scroll stage {scrollStage}: {a.VerticalOffset} / {b.VerticalOffset}, expected {destination}");
                            retries=0;
                            if(scrollStage==2){scrollStage++;b.ScrollToVerticalOffset(600);return;}
                            if(scrollStage==3){step++;mode.SelectedIndex=-1;return;}
                        }
                        var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bmp.Render(panel);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
                        using(var f=File.Create(Path.Combine(folder,Path.GetFileName(key)+"-"+(step==0&&scrollStage==1?"last":step.ToString())+".png")))enc.Save(f);
                        if(step==0){
                            if(scrollStage++==0)code.Move(-1);
                            else code.CurrentEditor.ScrollToVerticalOffset(240);
                            return;
                        }
                        Check(code.Diff==null&&!code.ReferenceEditor.IsVisible,"full width restored");
                        step++;
                    }catch(Exception ex){error=ex;}
                    timer.Stop();window.Close();
                };
                timer.Start();ScriptDialog(Win,result,entry);timer.Stop();
                if(error!=null)throw error;
                Check(step==2,"script modes");
            }
            ids=keys.ToList();
        }
        await TestComparisons(folder,Check,Log);
        English=true;language="en";Translate();X("Find").Clear();Changed();
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        Check(result!=null&&result.Patch.Count==5,"English");
        await Task.Delay(80);Snapshot(Path.Combine(folder,"english.png"));
        Win.Width=Win.MinWidth;Win.Height=Win.MinHeight;
        await Task.Delay(100);Snapshot(Path.Combine(folder,"compact.png"));
        await ExtensionTests(folder,Log,Check);
        await OverrideTests(folder,Log,Check);
        await SettingsTests(folder,Log,Check);
        await ApplyTests(folder,Log,Check);
        Log("OK");saved=ids.ToList();
    }
    async Task ApplyTests(string folder,Action<string> log,Action<bool,string> check){
        try{Profile.EnsureClosed();}catch(IOException){log("Apply fixture skipped: game running");return;}
        game=Directory.CreateDirectory(Path.Combine(folder,"apply-fixture")).FullName;
        var root=Directory.CreateDirectory(Path.Combine(game,"mods")).FullName;
        void Put(string relative,string code){
            var path=Path.Combine(root,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,code);
        }
        Put("sample/mod.info","{mod {name \"Example mod\"}}");
        Put("sample/resource/set/test.inc","{example {price 1}}");
        Directory.CreateDirectory(Path.Combine(game,"resource","set"));
        File.WriteAllText(Path.Combine(game,"resource","set","stock.inc"),"{example {price 2}}");
        Put("extra/mod.info","{mod {name \"Additional script\"}}");
        Put("extra/extensions/manifest.gem",@"{extension
            {create ""/set/test_extra.inc"" {file ""extensions/extra.inc""}}
            {patch ""/set/test.inc"" {modify ""example/price"" {value 3}}}
            {patch ""/set/stock.inc"" {modify ""example/price"" {value 4}}}
        }");
        Put("extra/extensions/extra.inc","{extra 2}");
        profile=Path.Combine(game,"options.set");
        File.WriteAllText(profile,"{options {mods}}");
        config=Profile.Open(profile);mods=Files.Catalog(game);
        RestoreOrder();
        English=false;language="zh";Translate();K("Merge").IsChecked=true;
        Win.Width=1340;Win.Height=780;X("Find").Clear();
        ids=new[]{"local/sample","local/extra"}.ToList();
        async Task WaitReview(){
            for(int i=0;i<200&&result==null;i++)await Task.Delay(50);
            check(result!=null,"fixture review "+L("Status").Text);
        }
        Changed();await WaitReview();
        Row PatchItem()=>order.Items.Cast<Row>().SingleOrDefault(r=>r.IsPatch);
        check(result.Patch.Count==3&&PatchItem()==null,"no premature patch row");
        check(!result.Paths["set/stock.inc"].NewInPatch&&!result.Paths["set/test.inc"].NewInPatch&&result.Paths["set/test_extra.inc"].NewInPatch,"stock and mod overrides vs new file");
        void Click(string key)=>B(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("Apply");
        check(busy&&CanDismissApply&&Get<Grid>("Workspace").IsEnabled,"dark apply prompt");
        Snapshot(Path.Combine(folder,"apply-confirm.png"));
        Click("ApplyCancel");
        check(!busy&&config.Order.Count==0&&!Get<Grid>("ApplyLayer").IsVisible,"cancel apply");
        async Task ApplyNow(bool fail=false){
            Click("Apply");Click("ApplyConfirm");
            check(busy&&!CanDismissApply&&Get<Border>("ApplyTrack").IsVisible,"apply progress");
            Snapshot(Path.Combine(folder,"apply-progress.png"));
            for(int i=0;i<300&&busy&&!CanDismissApply;i++)await Task.Delay(50);
            if(fail){
                check(busy&&CanDismissApply&&applying==null,"apply error");
                Click("ApplyCancel");
            }else check(!busy&&!Get<Grid>("ApplyLayer").IsVisible,"apply completed "+L("Status").Text);
        }
        const string testPath="set/test.inc";
        var target=result.Paths[testPath];
        check(CanSetRule(target)&&!CanSetRule(result.Paths["set/test_extra.inc"]),"native providers only");
        SetRule(target,true,null);await WaitReview();
        check(DraftDirty&&result.Patch.Count==2&&result.Paths[testPath].Forced&&result.Final(result.Paths[testPath]).SequenceEqual(Files.Bytes("{example {price 1}}")),
              "force override skips manifest patch");
        await ApplyNow();
        check(!File.Exists(Path.Combine(root,appliedPatch.Substring(6),"resource",testPath))&&!DraftDirty,"forced path absent from actual patch");
        config=Profile.Open(profile);mods=Files.Catalog(game);RestoreOrder();Changed();await WaitReview();
        check(result.Paths[testPath].Forced&&result.Patch.Count==2&&!DraftDirty,"restore applied file rules");
        SetRule(result.Paths[testPath],false,null);
        await WaitRemoval();await WaitReview();
        check(appliedPatch==null&&result.Patch.Count==3&&DraftDirty,"return to automatic invalidates installed patch");
        log("File policy: installation, reload and automatic removal OK");
        File.AppendAllText(profile,"\n");
        await ApplyNow(true);
        check(appliedPatch==null&&!busy&&Get<Grid>("Workspace").IsHitTestVisible,"failed apply restores workspace");
        config=Profile.Open(profile);
        await ApplyNow();
        string patch="local/"+result.PatchName;
        check(appliedPatch==patch&&config.Order.SequenceEqual(ids.Concat(new[]{patch}))&&PatchItem()?.Id==patch,"patch listed after apply");
        check(B("Apply").Content.Equals("卸载补丁")&&B("Apply").IsEnabled,"apply became uninstall");
        check(PatchItem().Number=="03"&&order.Items.Count==3&&!ids.Contains(patch),"output row, not an input");
        check(PrepareModMenu(order,PatchItem())&&((MenuItem)order.ContextMenu.Items[0]).IsEnabled&&
            !((MenuItem)order.ContextMenu.Items[1]).IsEnabled,"patch menu: folder only");
        check(order.SelectedItem==PatchItem()&&B("Inspect").IsEnabled&&!B("Up").IsEnabled&&!B("Down").IsEnabled,"inspectable output");
        Move(-1);Drop(patch,0);
        check(order.SelectedIndex==2&&ids.SequenceEqual(saved),"cannot reorder patch");
        X("Query").Clear();C("Kind").SelectedIndex=1;K("Linked").IsChecked=true;Tree();
        check(tree.Items.Count!=0&&L("ReviewTitle").Text.EndsWith("  3"),"linked patch files");
        C("Kind").SelectedIndex=2;
        check(L("ReviewTitle").Text.EndsWith("  2"),"only direct overrides");
        C("Kind").SelectedIndex=3;
        check(L("ReviewTitle").Text.EndsWith("  1"),"only new files");
        C("Kind").SelectedIndex=1;
        check(PatchItem().PatchLockVisible==Visibility.Visible&&((Row)order.Items[0]).PatchLockVisible==Visibility.Collapsed,"patch lock");
        check(L("Summary").Text.StartsWith("补丁：直接覆盖 2  ·  新增文件 1"),"patch summary");
        Snapshot(Path.Combine(folder,"applied.png"));
        TestPatchInspection(check);
        order.SelectedIndex=0;
        check(L("Summary").Text.StartsWith("合并 3")&&((ComboBoxItem)C("Kind").Items[2]).Content.ToString()=="生成合并","restore input review");
        config=Profile.Open(profile);mods=Files.Catalog(game);RestoreOrder();Changed();await WaitReview();
        check(appliedPatch==patch&&PatchItem()?.Id==patch&&result.Mods.Length==2,"restored patch row");
        order.SelectedItem=PatchItem();Drop(patch,0);check(ids.Count==2&&B("Inspect").IsEnabled,"restored selection");
        var dir=Path.Combine(root,patch.Substring(6));
        var original=ids.ToArray();
        void Removed(string label){
            check(appliedPatch==null&&PatchItem()==null&&B("Apply").Content.Equals("应用到游戏")&&
                Profile.Open(profile).Order.SequenceEqual(original)&&config.Order.SequenceEqual(original)&&
                !Directory.Exists(dir)&&!mods.ContainsKey(patch)&&File.Exists(Path.Combine(root,"sample/resource/set/test.inc")),label);
        }
        async Task WaitRemoval(){
            for(int i=0;i<300&&busy&&!CanDismissApply;i++)await Task.Delay(50);
            check(!busy&&!pendingUninstall,"remove completed: "+L("ApplyNotes").Text);
        }
        Click("Apply");
        check(busy&&CanDismissApply&&B("ApplyConfirm").Content.Equals("卸载"),"uninstall prompt");
        Snapshot(Path.Combine(folder,"uninstall.png"));
        Click("ApplyCancel");
        check(!busy&&PatchItem()!=null&&Directory.Exists(dir)&&Profile.Open(profile).Order.Last()==patch,"cancel uninstall");
        Click("Apply");Click("ApplyConfirm");await WaitRemoval();Removed("manual uninstall");
        Click("Play");
        check(CanDismissApply&&B("ApplyConfirm").Content.Equals("安装补丁并启动"),"explicit install before launch");
        Click("ApplyCancel");Removed("cancel launch keeps patch uninstalled");
        await ApplyNow();
        Drop(ids[0],1);await WaitReview();
        check(PatchItem()?.Id==patch&&Directory.Exists(dir),"no-op drop keeps patch");
        Drop(ids[1],0);
        await WaitRemoval();Removed("reorder removes patch but preserves applied order");
        // The reversed extension precedes its target. Removal doesn't require a successful review.
        for(int i=0;i<200&&comparing!=null;i++)await Task.Delay(50);
        check(comparing==null&&L("Status").Text!="合并补丁已卸载","automatic removal preserves review status");
        log("Reordered draft: "+L("Status").Text);
        check(events.Any(e=>e.Level==Severity.Error&&e.Summary.Contains("local/extra")&&
            e.Details.Contains("extensions/manifest.gem")&&e.Details.Contains("target not found")),"real merge error in session report");
        check(ids.SequenceEqual(original.Reverse())&&L("Unsaved").IsVisible,"reorder preserved as draft");
        Drop(ids[1],0);await WaitReview();await ApplyNow();
        // Simulate editing while Steam is starting: undo cancels the pending removal.
        launchGrace.Restart();UpdateLaunch();
        Drop(ids[1],-1);
        check(pendingUninstall&&!busy&&!B("Apply").IsEnabled&&Profile.Open(profile).Order.Last()==patch,"running guard");
        Drop(original[1],1);
        check(!pendingUninstall&&PatchItem()?.Id==patch,"undo cancels pending uninstall");
        Drop(original[1],-1);
        launchGrace.Reset();UpdateLaunch();TryPendingUninstall();
        await WaitRemoval();Removed("deferred uninstall");
        Drop(original[1],1);await WaitReview();await ApplyNow();
        K("Merge").IsChecked=false;K("Merge").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitRemoval();await WaitReview();Removed("merge off removes patch");
        await ApplyNow();
        check(config.Order.SequenceEqual(ids)&&appliedPatch==null&&PatchItem()==null,"no patch in native mode");
        check(B("Apply").Content.Equals("应用到游戏"),"no uninstall without generated patch");
        K("Merge").IsChecked=true;Changed();await WaitReview();await ApplyNow();
        var other=Path.Combine(Directory.CreateDirectory(Path.Combine(game,"another")).FullName,"options.set");
        File.Copy(profile,other);
        var shared=Review.Uninstall(game,config,patch,new[]{other});
        check(shared.notice!=null&&Directory.Exists(dir)&&Profile.Open(other).Order.Last()==patch&&shared.updated.Order.SequenceEqual(original),"keep shared patch");
        File.AppendAllText(other,"\n");
        var stale=Profile.Open(other);
        File.AppendAllText(other,"\n");
        bool refused=false;
        try{Review.Uninstall(game,stale,patch,new[]{profile});}catch(IOException){refused=true;}
        check(refused&&Directory.Exists(dir)&&Profile.Open(other).Order.Last()==patch,"external edit blocks removal");
        var edited=Path.Combine(dir,"resource/set/stock.inc");
        File.AppendAllText(edited,"; custom change");
        var custom=Review.Uninstall(game,Profile.Open(other),patch,new[]{profile});
        check(custom.notice!=null&&File.ReadAllText(edited).EndsWith("; custom change")&&custom.updated.Order.SequenceEqual(original),"keep edited patch");
        log("Deferred uninstall, shared patch, changed profile and edited patch safety OK");
        log("Apply, inspect, reload, cancel/manual uninstall, reinstall, automatic uninstall, native OK");
    }
    void TestPatchInspection(Action<bool,string> check){
        const string key="set/test_extra.inc";
        var selected=(Row)order.SelectedItem;
        void InspectWindow(Action open,Func<DockPanel,bool> verify){
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            int tries=0;Exception error=null;bool passed=false;
            timer.Tick+=(s,args)=>{
                var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                if(window==null)return;
                try{if(!(passed=verify((DockPanel)window.Content))&&++tries<80)return;}
                catch(Exception ex){error=ex;}
                timer.Stop();window.Close();
            };
            timer.Start();open();timer.Stop();
            if(error!=null)throw error;
            check(passed,"applied patch inspection timeout");
        }
        FileRow file=null;
        InspectWindow(()=>B("Inspect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),panel=>{
            var files=panel.Children.OfType<TreeView>().Single();
            if(files.Items.Count==0)return false;
            var mode=panel.Children.OfType<DockPanel>().First().Children.OfType<ComboBox>().Single();
            mode.SelectedIndex=2;
            var overrides=files.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().Select(n=>(FileRow)n.Tag).ToList();
            check(overrides.Count==2&&overrides.All(f=>f.State=="直接覆盖"&&f.Decision==null),"patch overrides");
            mode.SelectedIndex=3;
            ItemsControl node=files;
            while(node.Items.Count>0)node=node.Items.Cast<TreeViewItem>().Single();
            file=node.Tag as FileRow;
            check(file?.Entry==result.Paths[key]&&file.State=="新增文件"&&file.Decision==null&&file.File.Read().SequenceEqual(result.Patch[key]),"patch file and review link");
            return true;
        });
        bool VerifyComparison(DockPanel panel){
            var tools=panel.Children.OfType<DockPanel>().First();
            var picks=tools.Children.OfType<Grid>().Single();
            var target=picks.Children.OfType<ContentControl>().Select(c=>c.Content).OfType<ScriptSource>().Single();
            check(target?.Number=="03"&&target.Tip.Contains(selected.Id)&&target.Read().SequenceEqual(result.Patch[key]),"compare against installed file");
            var picker=picks.Children.OfType<ComboBox>().Single();
            check(picker.SelectedIndex==-1&&picker.Items.Cast<ScriptSource>().Any(x=>x.Number=="Σ"),"merge preview available");
            return true;
        }
        InspectWindow(()=>InspectScript(Win,selected.Item,file,ids.Count,result),VerifyComparison);
        InspectWindow(()=>ReviewScript(file.Entry),VerifyComparison);
    }
    async Task TestComparisons(string folder,Action<bool,string> check,Action<string> log){
        if(!mods.TryGetValue("workshop/2978877382",out var fixedMod))return;
        if(mods.TryGetValue("local/airs_sn40_armor",out var armor))
            await ComparePair(armor,fixedMod,"entity/-vehicle/generic/special/inf_crate_eng/inf_crate_eng.def","crate",folder,check,log);
        if(mods.TryGetValue("local/airs_freya_radar",out var radar)){
            await ComparePair(fixedMod,radar,"set/panel_control/right_emplacement.set","radar",folder,check,log);
            await ComparePair(fixedMod,radar,"set/registry/unit.reg","radar-unit",folder,check,log);
        }
    }
    async Task ComparePair(Mod first,Mod second,string key,string name,string folder,Action<bool,string> check,Action<string> log){
        var pair=await Task.Run(()=>Review.Run(game,new[]{first,second},true));
        if(!pair.Paths.TryGetValue(key,out var entry)||entry.Providers.Count!=2)return;
        var file=pair.Layers[1][key];
        var stock=ScriptSource.Stock(StockIndex.Get(game),key);
        check(stock!=null&&stock.Read().Length>0,"stock "+name);
        void Capture(FrameworkElement element,string name){
            element.UpdateLayout();
            var image=new RenderTargetBitmap((int)element.ActualWidth+40,(int)element.ActualHeight+40,96,96,PixelFormats.Pbgra32);
            image.Render(element);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
            using var f=File.Create(Path.Combine(folder,name+".png"));enc.Save(f);
        }
        foreach(int selected in new[]{-1,0,1,2}){
            bool single=selected<0;
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            int tries=0;Exception error=null;bool popup=false;
            timer.Tick+=async(s,args)=>{
                var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                if(window==null)return;
                try{
                    var panel=(DockPanel)window.Content;
                    var tools=panel.Children.OfType<DockPanel>().First();
                    var picks=tools.Children.OfType<Grid>().Single();
                    var pinned=picks.Children.OfType<ContentControl>().Select(c=>c.Content).OfType<ScriptSource>().Single();
                    var b=picks.Children.OfType<ComboBox>().Single();
                    if(!b.Items.Cast<ScriptSource>().Any(x=>x.Number=="◆")&&++tries<80)return;
                    var code=panel.Children.OfType<ScriptView>().Single();
                    void Verify(byte[] x,byte[] y){
                        string Normalize(byte[] bytes)=>Files.Utf.GetString(bytes).TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n');
                        check(code.Diff!=null&&string.Join("\n",code.Diff.Current.Where(r=>r.Number!=0).Select(r=>r.Code))==Normalize(x),"left bytes");
                        check(string.Join("\n",code.Diff.Reference.Where(r=>r.Number!=0).Select(r=>r.Code))==Normalize(y),"right bytes");
                    }
                    bool output=selected==2;
                    var left=single?file.Read():output?pair.Final(entry):pair.Source(entry,selected);
                    var choices=b.Items.Cast<ScriptSource>().ToArray();
                    var expected=entry.ActiveProviders.Where(i=>i!=selected).Select(i=>(i+1).ToString("00"));
                    check(b.SelectedIndex==-1&&pinned.Read().SequenceEqual(left)&&
                        (single?choices.Length==1:pinned.Number==(output?"Σ":(selected+1).ToString("00"))&&
                         choices.Select(x=>x.Number).SequenceEqual(new[]{"◆"}.Concat(expected).Concat(output?Array.Empty<string>():new[]{"Σ"}))),
                         "effective scope and defaults "+name+" "+selected);
                    check(code.Diff==null&&!code.ReferenceEditor.IsVisible,"full width initially");
                    if(!popup){
                        Capture(panel,name+(single?"-single":selected==2?"-review":"-inspect-"+selected));
                        if(!single){b.IsDropDownOpen=true;popup=true;return;}
                    }
                    if(!single){
                        var drop=(System.Windows.Controls.Primitives.Popup)b.Template.FindName("PART_Popup",b);
                        Capture((FrameworkElement)drop.Child,name+"-menu-"+selected);
                        b.IsDropDownOpen=false;
                    }
                    timer.Stop();
                    foreach(var choice in choices){
                        check(choice!=pinned,"pinned source excluded");
                        b.SelectedItem=choice;
                        for(int t=0;t<200&&code.Diff==null;t++)await Task.Delay(20);
                        check(code.Diff!=null,"comparison did not finish: "+name+" / "+selected+" / "+choice.Number);
                        Verify(left,choice.Read());
                        if(choice.Number=="◆")Capture(panel,name+"-stock-"+selected);
                        if(choice.Number=="Σ"){
                            check(choice.Read().SequenceEqual(pair.Final(entry)),"review output "+name);
                            if(entry.NativeCopies.Contains(selected))Capture(panel,name+"-file-vs-final");
                        }
                    }
                    picks.Children.OfType<Button>().Single(x=>x.Name=="ClearComparison").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    check(code.Diff==null&&b.SelectedIndex<0&&!code.ReferenceEditor.IsVisible,"clear comparison");
                }catch(Exception ex){error=ex;}
                timer.Stop();window.Close();
            };
            timer.Start();
            if(single)InspectScript(Win,second,new FileRow{File=file},-1,null);
            else if(selected<2)InspectScript(Win,pair.Mods[selected],new FileRow{File=pair.Layers[selected][key],Entry=entry},selected,pair);
            else ScriptDialog(Win,pair,entry);
            timer.Stop();
            if(error!=null)throw error;
        }
        log(name+": pinned source, inactive, both active inspectors, stock and clear OK; effective inputs: "+string.Join(", ",entry.ActiveProviders));
    }
    static void CheckDiff(Action<bool,string> check){
        byte[] Bytes(string s)=>System.Text.Encoding.UTF8.GetBytes(s);
        var view=new ScriptView();
        void Verify(string current,string reference,int added,int removed){
            view.Compare(Bytes(current),Bytes(reference),"Mod","Base game");
            var diff=view.Diff;
            check(diff.Removed==removed&&diff.Added==added&&diff.Current.Count==diff.Reference.Count,"diff alignment");
            check(View.Child<LineGutter>(view.CurrentEditor).IsCurrent&&!View.Child<LineGutter>(view.ReferenceEditor).IsCurrent,"diff gutter signs");
            void Side(ScriptPane editor,string original){
                editor.SelectAll();
                string copied=editor.SelectedText();
                check(copied.Replace("\r\n","\n")==original.Replace("\r\n","\n"),"copy exact script without diff decorations");
            }
            Side(view.CurrentEditor,current);
            Side(view.ReferenceEditor,reference);
        }
        const string prefix="(define \"tag\" {})\n";
        const string mod=prefix+"\n; Standalone emergency repair only.\n(include \"mod_vehicle_internal_repair.inc\")\n\n";
        Verify(mod,prefix,4,0);
        Verify(prefix,mod,0,4);
        Verify("{speed 1.0}\n\nend","{speed 2.0}\n\t; added\n\nend",1,2);
        check(view.Diff.Current[0].HighlightStart==7&&view.Diff.Reference[0].HighlightEnd==8&&view.Diff.Current[1].Number==0,"changed span");
        Verify("a\r\nb\r\nc\r\n","a\nc\n",1,0);
        Verify("","中文\n\n",0,3);
        Verify("a\n","a\r\n",0,0);
        Verify("-x\n+y\n@@","",3,0);
        Verify("\n; comment\n\n(include x)\n","(include x)\n",3,0);
        var shared=new string('\n',3600);
        var longDiff=new ScriptDiff(Bytes(shared+"1"),Bytes(shared+"2"));
        check(longDiff.Changes.Single()==3600,"large common prefix");
    }
    async Task ExtensionTests(string folder,Action<string> log,Action<bool,string> check){
        string fixture=Path.Combine(folder,"advanced-test");
        void Put(string file,string text){
            var dest=Path.Combine(fixture,"mods",file);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.WriteAllText(dest,text);
        }
        const string entry="set/vision/vision.set",created="set/vision/gem_probe.inc";
        Put("probe_a/mod.info","{mod {name \"GEM Probe A\"}}");
        Put("probe_a/extensions/manifest.gem",@"{extension
            {when {mod ""local/probe_b""}
            {create ""/set/vision/gem_probe.inc"" {file ""extensions/probe.inc""}}
            {patch ""/set/vision/vision.set"" {append ""visions"" (include ""/set/vision/gem_probe.inc"")}}
            }
            {when {before ""local/probe_b""} {merge ""skills"" {file ""extensions/not_loaded.inc""}}}
        }");
        Put("probe_a/extensions/probe.inc","{\"gem_probe\" {h_fov 60}}");
        Put("probe_b/mod.info","{mod {name \"GEM Probe B\"}}");
        Put("probe_b/resource/set/vision/gem_plain.inc","{\"gem_plain\" {h_fov 45}}");
        Put("probe_b/resource/extensions/manifest.gem","{not_an_extension}");
        var catalog=Files.Catalog(fixture);
        var advanced=catalog["local/probe_a"];var plain=catalog["local/probe_b"];
        check(advanced.Issue==""&&advanced.HasManifest&&!plain.HasManifest,"manifest detection");
        mods[advanced.Id]=advanced;mods[plain.Id]=plain;
        ids=new[]{advanced.Id,plain.Id}.ToList();saved=ids.ToList();
        English=false;language="zh";Translate();C("Source").SelectedIndex=0;X("Find").Text="GEM Probe";Changed();
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        check(result!=null&&result.Patch.Count==2&&result.Combined.SequenceEqual(new[]{2,0}),"compiled outputs");
        check(order.Items.Cast<Row>().First().ExtensionTip.Contains("命中 1，跳过 1"),"condition summary");
        check(result.Paths[entry].Extensions.SequenceEqual(new[]{0})&&result.Chain(result.Paths[created]).Contains("[扩展]"),"advanced attribution");
        foreach(var box in new[]{left,order}){
            var rows=box.Items.Cast<Row>().ToList();
            check(rows.Count==2&&rows[0].ExtensionVisible==Visibility.Visible&&rows[0].ExtensionLabel=="扩展"&&
                rows[1].ExtensionVisible==Visibility.Collapsed,"advanced badge "+box.Name);
        }
        await Task.Delay(100);Snapshot(Path.Combine(folder,"advanced.png"));
        foreach(var list in new[]{left,order}){
            var open=(MenuItem)list.ContextMenu.Items[0];
            var export=(MenuItem)list.ContextMenu.Items[1];
            check(!PrepareModMenu(list,null),"ignore empty space");
            check(PrepareModMenu(list,(Row)list.Items[0])&&open.IsEnabled&&!export.IsEnabled,"no recursive export");
            check(PrepareModMenu(list,(Row)list.Items[1])&&open.IsEnabled&&export.IsEnabled&&list.SelectedIndex==1,"export from "+list.Name);
            check(((Row)list.ContextMenu.DataContext).Item==plain&&open.ToolTip.ToString().Contains(plain.Root),"context targets right-clicked mod");
        }
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
        bool opened=false;
        timer.Tick+=(s,e)=>{
            timer.Stop();
            var child=Win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.Title=="导出扩展包");
            if(child==null)return;
            var controls=((StackPanel)child.Content).Children;
            opened=controls.OfType<CheckBox>().Single().IsChecked==false&&controls.OfType<StackPanel>().Single().Children.OfType<Button>()
                .Select(b=>b.Content.ToString()).SequenceEqual(new[]{"保存为文件夹…","保存 ZIP…","取消"});
            child.Close();
        };
        order.SelectedIndex=0;
        timer.Start();((MenuItem)order.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));timer.Stop();
        check(opened,"export dialog");
        left.SelectedIndex=order.SelectedIndex=0;
        var patch=Path.Combine(fixture,"mods",result.Install(fixture).Substring(6));
        check(File.ReadAllText(Path.Combine(patch,"resource",entry)).Contains("/"+created)&&
            File.ReadAllText(Path.Combine(patch,"resource",created)).Contains("gem_probe")&&
            !Directory.Exists(Path.Combine(patch,"extensions")),"compiled scripts only");
        English=true;Translate();K("Merge").IsChecked=false;Changed();
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        check(result!=null&&result.Native&&result.Patch.Count==0&&result.Warnings.Any(w=>w.Contains("inactive"))&&
            result.Paths.ContainsKey("set/vision/gem_plain.inc")&&!result.Paths.ContainsKey(created),"native fallback");
        foreach(var box in new[]{left,order}){
            var row=(Row)box.Items[0];
            check(row.ExtensionLabel=="EXT"&&!row.MergeEnabled&&row.ExtensionTip.Contains("disabled"),"native badge "+box.Name);
        }
        log("Extension and native lists, include append and output OK");
    }
    void PanelTests(string folder,Action<string> log,Action<bool,string> check){
        const string path="set/panel_control/right_special.set";
        string primary=Path.Combine(folder,"panel-test","primary");
        var a=new Mod{Id="local/panel_a",Root=primary,Name="Panel A"};
        var b=new Mod{Id="local/panel_b",Root=Path.Combine(folder,"panel-test","secondary"),Name="Panel B"};
        void Put(Mod mod,string key,string text){
            var file=Path.Combine(mod.Root,"resource",key);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,text);
        }
        const string open="{panel_control\n";
        const string alpha="{alpha {position 1 0} {condition \"human single disabled\"}}\n";
        const string beta="{beta {condition \"human\"} {position 1 0}}\n";
        const string include="(include \"nested/extra.inc\")\n";
        var stock=StockIndex.Get(game);
        check(stock.Find(path,out var baseFile),"stock panel");
        Put(a,path,Files.Utf.GetString(baseFile.Read()));
        var original=Review.Run(game,new[]{a},false);
        check(Compatibility.Check(game,original,default).Count==0,"stock slots");
        Put(a,path,open+alpha+include+"}");
        Put(b,"set/panel_control/nested/extra.inc","; "+beta+
            "{vehicle_action {position 1 0}{condition \"vehicle single\"}}\n"+
            "{other {position 1 0}{condition \"human multiple\"}}\n(include \"../right_special.set\")");
        var first=Review.Run(game,new[]{a,b},false);
        check(Compatibility.Check(game,first,default).Count==0,"separate actors and selection, cyclic include");
        Put(b,"set/panel_control/nested/extra.inc",beta);
        var second=Review.Run(game,new[]{a,b},false);
        var warning=Compatibility.Check(game,second,default).Single();
        check(warning.Message.Contains("alpha → beta")&&warning.RelatedMods.SequenceEqual(new[]{a.Id,b.Id})&&warning.Line==2,"included actions");
        check(warning.Sites.Count==2&&warning.Sites[1].Path.EndsWith("extra.inc")&&warning.Sites[1].Line==1&&
            warning.Sites[1].Owner==b.Name&&Files.Utf.GetString(warning.Sites[1].Source.Read()).Contains("beta"),"nested button links");
        Put(b,path,open+beta+"}");
        var last=Review.Run(game,new[]{a,b},false);
        check(Compatibility.Check(game,last,default).Count==0,"overridden action is not live");
        last.Patch[path]=Files.Bytes(open+alpha+beta+"}");
        last.Paths[path].Merged=true;
        var merged=Compatibility.Check(game,last,default).Single();
        check(merged.Patch==last.Patch[path]&&merged.Level==Severity.Warning&&merged.RelatedMods.Length==2,"merged button rows");
        log("Panel rules: stock, selection, unit type, includes, override, merge OK");
    }
    void PackageTests(string folder,Action<string> log,Action<bool,string> check){
        PanelTests(folder,log,check);
        var stock=StockIndex.Get(game);
        check(stock.Find("properties/airborne.ext",out var aircraft)&&aircraft.Read().Length>0,"base properties");
        check(stock.Find("entity/-vehicle/generic/special/inf_crate_ger/inf_crate_ger.def",out var crate)&&
            crate.Read().Length>0&&stock.Names.Any(p=>p.StartsWith("localizations/default/")),"base archives");
        check(ReferenceEquals(StockIndex.Get(game),stock),"index reuse");
        check(Files.Script("set/stuff/gun/.presets")&&Files.Script("properties/human.ext")&&
            !Files.Script("shader/const.inc")&&!Files.Script("texture/light.inc")&&
            !Files.Script("entity/../bad.def")&&!Files.Script("set/stuff/gun/../.presets"),"GEM paths");
        log("Stock metadata: "+stock.PackagesIndexed+" PAKs, "+stock.Count+" paths");
        if(mods.TryGetValue("workshop/2981349449",out var last)){
            var pair=Review.Run(game,new[]{last,result.Mods[0]},true);
            log("1946 -> AAA: "+pair.Lost[0]+" native, "+pair.Fallback+" fallback, "+pair.Patch.Count+" merged");
            foreach(var e in pair.Paths.Values.Where(e=>e.Different)){
                log(e.Key+" "+e.Decision);
                if(e.Merged)log("merged "+Files.Hash(pair.Final(e))+" size "+pair.Final(e).Length);
            }
            foreach(bool reversed in new[]{false,true}){
                var review=reversed?Review.Run(game,new[]{result.Mods[0],last},true):pair;
                check(review.Fallback==0,"unexpected fallback");
                string FinalText(string key)=>System.Text.Encoding.UTF8.GetString(review.Final(review.Paths[key]));
                var units=FinalText("set/registry/unit.reg");
                var perks=FinalText("set/breed/presets/perks/specialties.inc");
                foreach(string id in new[]{"hummel","wespe","pz8","h39_turret_fortification_live","100mm_nbw35","m4a2_76w_late_rus"}){
                    int n=units.Split(new[]{"{\""+id+"\""},StringSplitOptions.None).Length-1;
                    check(n==(id=="100mm_nbw35"||id=="m4a2_76w_late_rus"?2:1),"registration "+id+": "+n);
                }
                check(units.Contains("cannon_100mm_nbw35")&&units.Contains("mortar_ger"),"stock views");
                check(perks.Contains("(define \"spetsnaz\"")&&perks.Contains("(define \"sniper_rus\"")&&perks.Contains("{\"medic\" 0.7}"),"merged presets");
                var medic=perks.Split(new[]{"(define \"medic\""},StringSplitOptions.None)[1].Split(new[]{"(define "},StringSplitOptions.None)[0];
                check(medic.Contains(reversed?"{\"speed\" 1.20}":"{\"speed\" 2.0}")&&!medic.Contains("auto_medic_place_flag"),"priority and removal");
                log((reversed?"AAA -> 1946":"1946 -> AAA")+" units and perks OK, "+review.Patch.Count+" outputs");
            }
        }
        var packed=mods.Values.Where(m=>m.Packed&&new[]{"local/template","workshop/2981349449","workshop/3113216568"}.Contains(m.Id)).ToArray();
        foreach(var mod in packed){
            var review=Review.Run(game,new[]{mod},true);
            log(mod.Id+" package scripts: "+review.Total[0]+" "+string.Join("; ",review.Warnings));
            check(!review.Native,mod.Id+" unexpected native mode");
            if(mod.Id=="workshop/3113216568"){
                const string nested="entity/service/ammo_cheatsmod/ammo_cheatsmod.def";
                check(review.Total[0]>=4&&review.Layers[0][nested].Read().Length>0&&
                    review.Layers[0][nested].Member!=null,"nested PAK");
            }
            if(mod.Id=="workshop/2981349449")check(review.Total[0]>2000,"large PAK");
        }
        var mixed=Review.Run(game,result.Mods.Concat(packed).ToArray(),true);
        log("mixed: "+mixed.Patch.Count+" outputs; "+mixed.Paths.Count+" paths");
        check(!mixed.Native&&mixed.Patch.ContainsKey("interface/action/fortify.set"),"mixed mods");
        foreach(var e in mixed.Paths.Values.Where(x=>x.Providers.Count>1&&x.Providers.Any(i=>mixed.Layers[i][x.Key].Member!=null)))
            log(e.Key+" => "+e.Decision+" : "+mixed.Chain(e));
        if(packed.Any(m=>m.Id=="workshop/2981349449")){
            Entry e=mixed.Paths["set/registry/unit.reg"];
            check(e.Providers.Count==3&&mixed.Mods[e.Last].Id=="workshop/2981349449"&&mixed.Source(e,e.Last).Length>0,"packed conflict");
        }
        var copy=new Mod{Id="local/radar_test",Name="Packed radar",Root=Path.Combine(folder,"radar")};
        var resource=Path.Combine(copy.Root,"resource");
        Directory.CreateDirectory(resource);
        string disk=Path.Combine(resource,"test.pak");
        void Write(string path,System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string,byte[]>> input){
            using var zip=new System.IO.Compression.ZipArchive(File.Create(path),System.IO.Compression.ZipArchiveMode.Create);
            foreach(var p in input){
                using var stream=zip.CreateEntry(p.Key).Open();
                stream.Write(p.Value,0,p.Value.Length);
            }
        }
        var radar=result.Layers[1].ToDictionary(p=>p.Key,p=>p.Value.Read());
        Write(disk,new System.Collections.Generic.Dictionary<string,byte[]>{
            ["ui/preview.DDS"]=Files.Bytes("asset"),["danger.cmd"]=Files.Bytes("text only")});
        using(var session=new PackageSession()){
            var assets=Packages.Inventory(copy,session,true).ToList();
            foreach(var f in assets){
                string ext=PreviewExtension(f);
                var executable=f.Member=="danger.cmd";
                check(executable?ext==".txt":ext==".dds"&&FileKind(f).name=="贴图","safe external file kind");
                string tmp=ExternalPath(f,ext);
                try{
                    check(Path.GetFileName(tmp).StartsWith("GEM-preview-")&&Path.GetExtension(tmp)==ext&&
                        File.ReadAllText(tmp)==(executable?"text only":"asset"),"isolated preview");
                }finally{File.Delete(tmp);}
            }
            check(assets.Count==2,"packed preview fixtures");
        }
        Write(disk,radar);
        using(var session=new PackageSession()){
            var cached=ModInventory.Get(copy,session,default);
            check(ReferenceEquals(cached,ModInventory.Get(copy,session,default)),"mod cache reuse");
        }
        var previous=copy.Inventory;
        File.SetLastWriteTimeUtc(disk,File.GetLastWriteTimeUtc(disk).AddSeconds(-10));
        using(var session=new PackageSession()){
            check(!ReferenceEquals(previous,ModInventory.Get(copy,session,default)),"pak stamp invalidation");
        }
        var firstIndex=StockIndex.Get(copy.Root);
        check(firstIndex.Find(radar.Keys.First(),out var packedSource)&&
              packedSource.Read().SequenceEqual(radar[radar.Keys.First()]),"index virtual path");
        string newFile=Path.Combine(resource,"index-test.ext");
        File.WriteAllText(newFile,"actor {a 1}");
        using(var session=new PackageSession()){
            var before=copy.Inventory;
            var added=ModInventory.Get(copy,session,default);
            check(!ReferenceEquals(before,added)&&added.Assets.Any(f=>f.Disk==newFile),"loose addition");
            File.WriteAllText(newFile,"actor {a 2}");
            File.SetLastWriteTimeUtc(newFile,File.GetLastWriteTimeUtc(newFile).AddSeconds(-10));
            var changed=ModInventory.Get(copy,session,default);
            check(!ReferenceEquals(added,changed),"loose stamp invalidation");
            File.WriteAllText(newFile,"actor {a 1}");
        }
        var secondIndex=StockIndex.Get(copy.Root);
        check(firstIndex!=secondIndex&&secondIndex.Find("index-test.ext",out var loose)&&
              Files.Utf.GetString(loose.Read())=="actor {a 1}","index invalidation");
        Directory.CreateDirectory(Path.Combine(folder,"index-fixture","resource","properties"));
        var testRoot=Path.Combine(folder,"index-fixture");
        var members=new System.Collections.Generic.Dictionary<string,byte[]>{["unit.ext"]=Files.Bytes("actor {a 2}")};
        Write(Path.Combine(testRoot,"resource","properties","a.pak"),members);
        var one=StockIndex.Get(testRoot);
        check(one.Find("properties/unit.ext",out var scoped)&&scoped.Member=="unit.ext","nested stock prefix");
        check(ScriptSource.Stock(one,"properties/new.ext").Read().Length==0,"new file uses empty baseline");
        Write(Path.Combine(testRoot,"resource","properties","b.pak"),members);
        check(StockIndex.Get(testRoot).Ambiguous("properties/unit.ext"),"ambiguous stock");
        check(ScriptSource.Stock(StockIndex.Get(testRoot),"properties/unit.ext")==null,"ambiguous baseline is not a new file");
        log("Stock cache, invalidation, nested paths and duplicates OK");
        var substitute=Review.Run(game,new[]{result.Mods[0],copy,result.Mods[2]},true);
        check(!substitute.Native&&substitute.Marker==result.Marker,"packed / loose parity");
        foreach(var pair in radar)check(substitute.Layers[1][pair.Key].Read().SequenceEqual(pair.Value),"member read");
        log("packed radar byte parity OK");
        var patch=new Mod{Id="local/pat_test",Name="PAT",Root=Path.Combine(folder,"pat")};
        Directory.CreateDirectory(patch.Root);
        foreach(var n in new[]{10,2})
            Write(Path.Combine(patch.Root,n+".pat"),new System.Collections.Generic.Dictionary<string,byte[]>{
                [".patch"]=Files.Bytes("{Patch {id "+n+"}}"),["set/test.set"]=Files.Bytes("{root {x "+n+"}}")
            });
        var numbered=Review.Run(game,new[]{patch},true);
        check(Files.Utf.GetString(numbered.Layers[0]["set/test.set"].Read()).Contains("10"),"numeric order");
        Write(Path.Combine(resource,"duplicate.pak"),new System.Collections.Generic.Dictionary<string,byte[]>{[radar.Keys.First()]=Files.Bytes("conflicting")});
        check(Review.Run(game,new[]{copy},true).Unchecked.Contains(0),"ambiguous");
        Write(Path.Combine(patch.Root,"12.pat"),new System.Collections.Generic.Dictionary<string,byte[]>{["../outside.set"]=Files.Bytes("unsafe")});
        check(Review.Run(game,new[]{patch},true).Unchecked.Contains(0),"unsafe path");
        log("PAT, ambiguous and unsafe cases OK");
    }
}
}
