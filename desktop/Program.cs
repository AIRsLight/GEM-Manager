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
        bool test=args.Length==2&&(args[0]=="--self-test"||args[0]=="--audit-test"||args[0]=="--perf-test");
        try{
            var pref=View.Pref("language");
            English=pref==null?CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="zh":pref=="en";
            if(test)English=false;
            var manager=new GEM.Main();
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
                manager.Win.ShowInTaskbar=false;manager.Win.ShowActivated=false;
                manager.Win.WindowStartupLocation=WindowStartupLocation.Manual;manager.Win.Left=-16000;manager.Win.Top=-16000;
                manager.Win.Width=1340;manager.Win.Height=780;
                OnFirstFrame(async()=>{
                    try{
                        if(args[0]=="--perf-test")await Task.Run(()=>Benchmark.Run(folder));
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
            else MessageBox.Show(e.Message,"GEM Manager");
            return 2;
        }
    }
}
partial class Main {
    public void ResetTest(){saved=ids.ToList();CancelDrag();}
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
            if(view!=null)viewed=new System.Windows.Documents.TextRange(view.Document.ContentStart,view.Document.ContentEnd).Text.Contains("{broken");
            if(viewed||++ticks>50){timer.Stop();window.Close();}
        };
        timer.Start();OpenFinding();timer.Stop();Check(viewed,"source preview");
        Log(progressText);
        foreach(var row in order.Items.Cast<Row>())Log(row.Name+" "+row.Issues);
        Snapshot(Path.Combine(folder,"diagnostics.png"));
        order.SelectedIndex=1;
        Check(Findings.Items.Cast<Finding>().All(f=>f.ModId==pair[0]),"linked results");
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
        var after=config.Save(ids.Concat(new[]{id}).ToList());
        Check(after.Order.Count==4&&File.ReadAllText(pathName).Contains("{video {mode 1}}"),"apply");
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
                int step=0;Exception error=null;
                var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
                timer.Tick+=(s,e)=>{
                    var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                    if(window==null)return;
                    try{
                        var panel=(DockPanel)window.Content;
                        var mode=panel.Children.OfType<DockPanel>().First().Children.OfType<ComboBox>().First();
                        var code=panel.Children.OfType<ScriptView>().First();
                        window.UpdateLayout();
                        var para=(System.Windows.Documents.Paragraph)code.Document.Blocks.FirstBlock;
                        Check(para.Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Foreground).Distinct().Count()>=2,"highlight "+step);
                        var bmp=new RenderTargetBitmap((int)panel.ActualWidth,(int)panel.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bmp.Render(panel);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
                        using(var f=File.Create(Path.Combine(folder,Path.GetFileName(key)+"-"+step+".png")))enc.Save(f);
                        if(++step<3){mode.SelectedIndex=step;return;}
                    }catch(Exception ex){error=ex;}
                    timer.Stop();window.Close();
                };
                timer.Start();ScriptDialog(Win,result,entry,0);timer.Stop();
                if(error!=null)throw error;
                Check(step==3,"script modes");
            }
            ids=keys.ToList();
        }
        English=true;Translate();X("Find").Clear();Changed();
        for(int i=0;i<300&&result==null;i++)await Task.Delay(100);
        Check(result!=null&&result.Patch.Count==5,"English");
        await Task.Delay(80);Snapshot(Path.Combine(folder,"english.png"));
        Win.Width=Win.MinWidth;Win.Height=Win.MinHeight;
        await Task.Delay(100);Snapshot(Path.Combine(folder,"compact.png"));
        Log("OK");saved=ids.ToList();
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
        Write(Path.Combine(testRoot,"resource","properties","b.pak"),members);
        check(StockIndex.Get(testRoot).Ambiguous("properties/unit.ext"),"ambiguous stock");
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
