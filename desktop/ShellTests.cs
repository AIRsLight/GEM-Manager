using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using static GEM.Texts;

namespace GEM {
partial class Main {
    public async Task ShellTests(string folder){
        void Check(bool ok,string text){if(!ok)throw new InvalidOperationException(text);}
        void Log(string text)=>File.AppendAllText(Path.Combine(folder,"test.log"),text+"\n");
        foreach(string culture in new[]{"zh-CN","zh-Hans","zh-SG","zh-Hant","zh-TW","ja-JP","en-US","de-DE","fr-FR",""}){
            var region=CultureInfo.GetCultureInfo(culture);
            bool chinese=culture=="zh-CN"||culture=="zh-Hans"||culture=="zh-SG";
            Check(UseEnglish(null,region)!=chinese&&UseEnglish("auto",region)!=chinese,"locale: "+culture);
            Check(UseEnglish("en",region)&&!UseEnglish("zh",region),"override: "+culture);
        }
        Log("Locale fallback and preferences OK");
        Check(L("ManagerVersion").Text=="v"+typeof(Main).Assembly.GetName().Version.ToString(3),"manager build label");
        var logSample=Failure(msg=>new IOException(msg),"找不到文件：","File not found: ","sample.inc");
        Check(logSample.Message=="找不到文件：sample.inc"&&DiagnosticMessage(logSample)=="File not found: sample.inc","independent log language");
        Check(!UseDefaultViewer(".exe")&&UseDefaultViewer(".png")&&PreviewExtension(new Resource{Disk="launch.lnk"})==".txt","open policy");
        for(int i=0;i<80&&(running=="checking"||probing);i++)await Task.Delay(50);
        var actual=Probe();
        Check(running==actual,"initial probe");
        Log("Observed live process: "+(actual??"none"));
        poll.Stop();processRevision++;
        reviewReady=true;
        foreach(string state in new[]{"call_to_arms","call_to_arms_ed","call_to_arms_server","unknown",null}){
            running=state;UpdateLaunch();
            Check(B("Play").IsEnabled==(state==null)&&B("Apply").IsEnabled==(state==null)&&B("ApplyConfirm").IsEnabled==(state==null),"gate: "+state);
        }
        launchGrace.Restart();UpdateLaunch();Check(!B("Play").IsEnabled,"Steam launch guard");
        launchGrace.Reset();reviewReady=false;UpdateLaunch();Check(!B("Play").IsEnabled,"incomplete review");
        reviewReady=true;running="checking";UpdateLaunch();
        RefreshProcesses();
        for(int i=0;i<80&&probing;i++)await Task.Delay(50);
        Check(running==actual&&B("Play").IsEnabled==(actual==null),"recheck live process");
        Log("Process gating, grace period and recheck OK");
        Check(Win.Icon!=null&&Win.Icon==Win.Resources["Mark"],"window icon");
        void Capture(FrameworkElement window,string id){
            window.UpdateLayout();
            if(window is Window dialog)
                Check(dialog.Icon==Win.Icon&&WindowChrome.GetWindowChrome(dialog)!=null&&dialog.Template.FindName("FrameClose",dialog)!=null,"frame "+id);
            var image=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(window);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(folder,id+".png"));png.Save(file);
        }
        void Exercise(Action open,Func<Window,bool> visit){
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
            int attempts=0;Exception error=null;bool done=false;
            timer.Tick+=(s,e)=>{
                var window=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                if(window==null)return;
                try{
                    if(++attempts>70)throw new Exception("dialog timeout "+window.Title);
                    done=visit(window);
                }catch(Exception ex){error=ex;done=true;}
                if(!done)return;
                timer.Stop();
                if(window.IsVisible)window.Close();
            };
            timer.Start();open();timer.Stop();
            if(error!=null)throw error;
            Check(done,"dialog not visited");
        }
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Exercise(Setup,w=>{Capture(w,"settings");return true;});
        Exercise(()=>Check(!Confirm("取消后保留当前排序。"),"close cancels"),w=>{
            Capture(w,"confirm");
            Click((Button)w.Template.FindName("FrameClose",w));
            return true;
        });
        string example=Directory.CreateDirectory(Path.Combine(folder,"picker")).FullName;
        Directory.CreateDirectory(Path.Combine(example,"Examples"));
        Files.SaveList(Path.Combine(example,"test.json"),new System.Collections.Generic.List<string>());
        File.WriteAllText(Path.Combine(example,"ignored.inc"),"example");
        lastLogDir=lastListDir=lastExportDir=example;
        string picked=null;
        void PickTest(Pick kind,string name,string expected){
            Exercise(()=>picked=PickPath(Win,kind,name),w=>{
                var panel=(DockPanel)w.Content;
                var controls=panel.Children.OfType<StackPanel>().Single().Children.OfType<DockPanel>().Single().Children;
                var accept=controls.OfType<Button>().Single(b=>b.Name=="Accept");
                if(!accept.IsEnabled)return false;
                var items=panel.Children.OfType<ListBox>().Single();
                if(kind==Pick.LoadList){
                    Check(items.Items.Count==2,"file filter");
                    items.SelectedItem=items.Items.Cast<Choice>().Single(x=>!x.Folder);
                    Capture(w,"picker");
                }else Check(controls.OfType<TextBox>().Single().Text==name,"initial name: "+kind);
                Click(accept);return true;
            });
            Check(picked==Path.Combine(example,expected),"path "+kind+": "+picked);
        }
        PickTest(Pick.LoadList,null,"test.json");
        PickTest(Pick.SaveList,"new","new.json");
        PickTest(Pick.Log,"report","report.log");
        PickTest(Pick.Zip,"extension","extension.zip");
        PickTest(Pick.Folder,"new folder","new folder");
        bool cancelled=false;
        Exercise(()=>picked=PickPath(Win,Pick.SaveList,"test.json"),w=>{
            var nested=w.OwnedWindows.Cast<Window>().FirstOrDefault();
            if(nested!=null){cancelled=true;nested.Close();return false;}
            if(cancelled)return true;
            var panel=(DockPanel)w.Content;
            var buttons=panel.Children.OfType<StackPanel>().Single().Children.OfType<DockPanel>().Single().Children.OfType<Button>();
            var accept=buttons.Single(b=>b.Name=="Accept");
            if(accept.IsEnabled)w.Dispatcher.BeginInvoke(new Action(()=>Click(accept)));
            return false;
        });
        Check(picked==null&&cancelled&&Files.LoadList(Path.Combine(example,"test.json")).Count==0,"cancel replace");
        Log("Dialogs, file selection, extensions and cancel overwrite OK");
        game=Files.Discover();
        if(game!=null){
            Exercise(()=>picked=PickPath(Win,Pick.Game,game),w=>{
                var actions=((DockPanel)w.Content).Children.OfType<StackPanel>().Single().Children.OfType<DockPanel>().Single();
                var accept=actions.Children.OfType<Button>().Single(b=>b.Name=="Accept");
                if(!accept.IsEnabled)return false;
                Click(accept);return true;
            });
            Check(picked==game,"game root");
        }
        var sample=new Mod{Id="local/sample",Name="Example mod",Root=example};
        var workshop=new Mod{Id="workshop/123456",Root=Directory.CreateDirectory(Path.Combine(folder,"Workshop 示例","123456")).FullName};
        foreach(var mod in new[]{sample,workshop}){
            var request=FolderRequest(mod);
            Check(request.FileName==mod.Root&&request.UseShellExecute&&request.Verb=="open"&&request.Arguments=="","Explorer directory "+mod.Id);
        }
        locked=true;
        var missing=new Mod{Id="local/missing",Issue="missing"};
        order.ItemsSource=new[]{sample,workshop,missing}.Select(m=>new Row{Ordered=true,Id=m.Id,Item=m,Name=m.Name??m.Id,Badge="",Tone=View.Dim}).ToList();
        var context=order.ContextMenu;
        var folderItem=(MenuItem)context.Items[0];
        var exportItem=(MenuItem)context.Items[1];
        Check(PrepareModMenu(order,(Row)order.Items[2])&&!folderItem.IsEnabled&&!exportItem.IsEnabled,"missing mod menu");
        Check(PrepareModMenu(order,(Row)order.Items[1])&&folderItem.IsEnabled&&folderItem.ToolTip.ToString().Contains(workshop.Root),"Workshop menu");
        context.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        context.Arrange(new Rect(context.DesiredSize));
        Capture(context,"menu");
        Check(context.ActualWidth>130&&context.ActualHeight>50,"menu layout");
        order.SelectedIndex=0;locked=false;
        Log("Folder commands, missing paths, Workshop and menu layout OK");
        var savedGame=game;
        game=example;profile=Path.Combine(example,"profiles","76561190000000001","options.set");
        var names=new[]{"Conquest Extension","Fixed Emplacement","Effective Body Armor","Buildable Freya Radar","Emergency Repair","野战维修站 / Field Workshop"};
        for(int n=0;n<names.Length;n++){
            var mod=new Mod{Id=n==5?"local/airs_field_workshop":"workshop/"+(111100+n),Name=names[n],HasManifest=n==5};
            mods[mod.Id]=mod;ids.Add(mod.Id);
        }
        Record("Scan","GoH v1.069.0  ·  32 mods");
        Record("Review","Merged 6  ·  Fallback 0");
        LogFailure("Review",new InvalidDataException("GEMCore: -1 #6 extensions/manifest.gem #12 patch /entity/-vehicle/germany/car/kettenkrad_eng/kettenkrad_eng.def / append game_entity/extender:inventory/Box: missing selector: Box"));
        ids.Clear();Record("Static checks","Checked 37 final files");
        Check(!MaskLog(profile+" "+game+" "+@"C:\Users\Test\profiles\123456\file").Contains("76561190000000001")&&
            MaskLog(profile+" "+game+" "+@"X:\profiles\123456\file").EndsWith(@"<game> X:\profiles\<id>\file"),"report privacy");
        bool savingLog=false,submittedLog=false;
        Exercise(()=>Click(B("Log")),w=>{
            if(savingLog){
                var picker=w.OwnedWindows.Cast<Window>().FirstOrDefault();
                if(picker!=null){
                    var fields=((DockPanel)picker.Content).Children.OfType<StackPanel>().Single().Children.OfType<DockPanel>().Single().Children;
                    var accept=fields.OfType<Button>().Single(b=>b.Name=="Accept");
                    if(accept.IsEnabled&&!submittedLog){
                        submittedLog=true;
                        fields.OfType<TextBox>().Single().Text="diagnostic.log";
                        accept.Dispatcher.BeginInvoke(new Action(()=>Click(accept)));
                    }
                    return false;
                }
                var path=Path.Combine(example,"diagnostic.log");
                if(!File.Exists(path))return false;
                var savedText=File.ReadAllText(path);
                Check(savedText==Report(events)&&savedText.Contains("missing selector: Box")&&savedText.Contains("Static checks")&&
                    savedText.Contains("[Error] Review")&&!savedText.Contains("静态检查"),"saved English log includes filtered events");
                return true;
            }
            var panel=(DockPanel)w.Content;
            var view=panel.Children.OfType<Grid>().Single();
            var list=view.Children.OfType<ListBox>().Single();
            var report=view.Children.OfType<TextBox>().Single().Text;
            Check(report.Contains("#6  野战维修站")&&report.Contains("missing selector: Box")&&report.Contains("Fixed Emplacement"),"error snapshot");
            Capture(w,"session-log");
            var top=panel.Children.OfType<DockPanel>().First();
            top.Children.OfType<ComboBox>().Single().SelectedIndex=2;
            Check(list.Items.Count==1,"errors only");
            var query=top.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            query.Text="no such record";Check(list.Items.Count==0,"no matches");
            query.Text="KETTENKRAD";Check(list.Items.Count==1,"path search");
            savingLog=true;
            var saveButton=panel.Children.OfType<DockPanel>().Last().Children.OfType<Button>().Single(b=>b.Name=="SaveLog");
            w.Dispatcher.BeginInvoke(new Action(()=>Click(saveButton)));
            return false;
        });
        game=savedGame;profile=null;
        Log("Diagnostic log, error context, masking, filters and file round-trip OK");
        Exercise(()=>Inspect(order),w=>{
            if(((DockPanel)w.Content).Children.OfType<TreeView>().Single().Items.Count==0)return false;
            Capture(w,"inspection");
            Check(((Button)w.Template.FindName("FrameMax",w)).IsVisible,"resizable review");
            return true;
        });
        language="zh";English=false;Translate();
        var statusRow=new Row{Item=workshop,Name=workshop.Name,Id=workshop.Id,Version=workshop.Compatibility};
        Check(statusRow.Tip==null,"no tooltip without a status");
        C("Lang").SelectedIndex=2;
        Check(English&&C("Lang").SelectedIndex==2&&B("Inspect").Content.ToString()=="Inspect","switch to English");
        statusRow.Badge="No conflicts";
        Check(statusRow.Tip=="No file conflicts found","English conflict tooltip");
        statusRow.Badge="Merged paths";
        Check(statusRow.Tip=="Some files are merged with those from other mods","English merge tooltip");
        C("Lang").SelectedIndex=1;
        Check(!English&&C("Lang").SelectedIndex==1&&B("Inspect").Content.ToString()=="检查文件","switch to Chinese");
        statusRow.Badge="无冲突";
        Check(statusRow.Tip=="未发现文件冲突","Chinese conflict tooltip");
        statusRow.Badge="参与合并";
        Check(statusRow.Tip=="部分文件与其他模组合并","Chinese merge tooltip");
        Log("Status-only mod tooltips in both languages OK");
        C("Lang").SelectedIndex=0;
        Check(English==UseEnglish("auto",CultureInfo.CurrentUICulture)&&C("Lang").SelectedIndex==0,"return to system");
        Log("Switch language and restore system selection OK");
        Log("OK");
    }
}
}
