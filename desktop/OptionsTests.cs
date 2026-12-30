using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    public async Task SettingsTests(string folder,Action<string> log,Action<bool,string> check){
        string root=Directory.CreateDirectory(Path.Combine(folder,"settings-game")).FullName;
        Directory.CreateDirectory(Path.Combine(root,"resource"));
        string path=Directory.CreateDirectory(Path.Combine(root,"mods","radar","extensions")).FullName;
        File.WriteAllText(Path.Combine(path,"..","mod.info"),"{mod {name \"Freya Radar\"}}");
        string schema=Path.Combine(path,"config.json");
        string manifest=Path.Combine(path,"manifest.gem");
        const string key="set/vision/settings_example.inc";
        const string json="""
{
  "options": [
    {
      "id": "enabled", "type": "toggle", "default": true,
      "label": "启用雷达", "labelEn": "Enable radar",
      "description": "关闭时不生成雷达配置片段。", "descriptionEn": "Skip the radar fragment when off."
    },
    {
      "id": "mode", "type": "dropdown", "default": "sweep",
      "label": "侦察模式", "labelEn": "Scan mode",
      "choices": [
        {"value":"sweep", "label":"旋转扫描", "labelEn":"Sweep"},
        {"value":"fixed", "label":"固定方向", "labelEn":"Fixed"}
      ]
    },
    {
      "id": "title", "type": "text", "default": "Freya", "maxLength": 32,
      "label": "呼号", "labelEn": "Call sign",
      "description":"最多 32 个字符。", "descriptionEn":"Up to 32 characters."
    },
    {
      "id": "seconds", "type": "number", "default": 25, "min": 10, "max": 60, "step": 0.5,
      "label": "旋转周期（秒）", "labelEn": "Rotation period (s)"
    },
    {
      "id": "range", "type": "slider", "default": 400, "min": 100, "max": 600, "step": 10,
      "label": "侦察范围（米）", "labelEn": "Detection range (m)"
    }
  ]
}
""";
        const string rules="""
{extension
    {when {config "enabled"}
        {create "/set/vision/settings_example.inc" {file "extensions/radar.inc"}}
        {patch "/set/vision/settings_example.inc"
            {when {all {config "mode" "fixed"} {exists "radar/rotation"}}
                {modify "radar/rotation" {value 0}}
            }
            {when {config "range" ge 500}
                {append "radar" {long_range true}}
            }
        }
    }
}
""";
        File.WriteAllText(schema,json);
        File.WriteAllText(manifest,rules);
        File.WriteAllText(Path.Combine(path,"radar.inc"),"""
{radar
    {name $config.title}
    {mode $config.mode}
    {rotation $config.seconds}
    {range $config.range}
}
""");
        game=root;config=null;profile=null;appliedPatch=null;pendingUninstall=false;
        English=false;language="zh";Translate();K("Merge").IsChecked=true;
        mods=Files.Catalog(root);var mod=mods["local/radar"];
        ids=saved=new System.Collections.Generic.List<string>{mod.Id};
        X("Find").Clear();C("Source").SelectedIndex=0;
        async Task Reviewed(){
            for(int i=0;i<150&&result==null;i++)await Task.Delay(60);
            check(result!=null,"settings review: "+L("Status").Text);
            Win.UpdateLayout();
        }
        Changed();await Reviewed();
        string Output()=>Files.Utf.GetString(result.Patch[key]);
        check(Output().Contains("rotation 25")&&Output().Contains("range 400")&&Output().Contains("\"Freya\"")&&result.Conditions[0]==(1,2),"settings defaults");
        check(((Row)left.Items[0]).OptionsVisible==Visibility.Collapsed&&((Row)order.Items[0]).OptionsVisible==Visibility.Visible,"enabled list only");
        Snapshot(Path.Combine(folder,"settings-order.png"));
        static T Named<T>(DependencyObject root,string name) where T:FrameworkElement{
            if(root is T t&&t.Name==name)return t;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
                var hit=Named<T>(VisualTreeHelper.GetChild(root,i),name);
                if(hit!=null)return hit;
            }
            return null;
        }
        void Edit(Action<Window,Button> visit){
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
            Exception failed=null;bool done=false;
            var button=Named<Button>(order,"ModOptions");
            check(button!=null&&button.IsVisible,"config button");
            timer.Tick+=(s,e)=>{
                timer.Stop();
                var dlg=Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                try{
                    check(dlg!=null&&Named<Button>(dlg,"SaveOptions")!=null,"config dialog");
                    visit(dlg,Named<Button>(dlg,"SaveOptions"));done=true;
                }catch(Exception ex){failed=ex;}
                finally{if(dlg?.IsVisible==true)dlg.Close();}
            };
            timer.Start();button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));timer.Stop();
            if(failed!=null)throw failed;
            check(done,"visited options dialog");
        }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Edit((w,save)=>{
            check(!save.IsEnabled,"initial values unchanged");
            var speed=Named<TextBox>(w,"Option_seconds");
            speed.Text="26.1";check(!save.IsEnabled,"step");
            speed.Text="25,5";check(save.IsEnabled,"localized decimal input");
            speed.Text="25.5";
            Named<TextBox>(w,"Option_title").Text="\"} {inject";
            check(!save.IsEnabled,"invalid text");
            Named<TextBox>(w,"Option_title").Text="观察站 A";
            Named<ComboBox>(w,"Option_mode").SelectedIndex=1;
            Named<Slider>(w,"Option_range").Value=42;
            check(save.IsEnabled,"can save");
            w.UpdateLayout();
            var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(w);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using(var f=File.Create(Path.Combine(folder,"mod-options.png")))png.Save(f);
            Click(save);
        });
        await Reviewed();
        check(Output().Contains("rotation 0")&&Output().Contains("range 520")&&Output().Contains("\"观察站 A\"")&&
            Output().Contains("long_range true")&&result.Conditions[0]==(3,0),"config nested when");
        var fresh=ModSettings.Load(mod);
        check(fresh.Options[3].Value=="25.5"&&fresh.Match("seconds\nge\n25.5")&&fresh.Match("mode\nne\nsweep"),"settings persisted");
        check(Files.Utf.GetString(ModSettings.Expand(Files.Bytes("; $config.invalid\n\"$config.title\" $config.seconds"),fresh))==
            "; $config.invalid\n\"$config.title\" 25.5","comments and string literals");
        Edit((w,save)=>{Click(Named<Button>(w,"ResetOptions"));check(save.IsEnabled,"reset pending");});
        check(ModSettings.Load(mod).Options[3].Value=="25.5","cancel reset");
        bool canInstall=Probe()==null;
        if(canInstall){
            profile=Path.Combine(root,"options.set");
            File.WriteAllText(profile,"{options {mods}}");
            config=result.Apply(root,Profile.Open(profile));
            appliedPatch=config.Order.Last();
            check(appliedPatch=="local/"+result.PatchName&&File.ReadAllText(Path.Combine(root,"mods",result.PatchName,"resource",key))==Output(),"settings applied to disk");
            optionsChanged=false;
            Ranking(mod.Id);order.UpdateLayout();
        }
        Edit((w,save)=>{Named<ToggleButton>(w,"Option_enabled").IsChecked=false;Click(save);});
        await Reviewed();
        if(canInstall){
            for(int i=0;i<180&&(busy||pendingUninstall);i++)await Task.Delay(50);
            check(!busy&&optionsChanged&&appliedPatch==null&&config.Order.SequenceEqual(ids),"settings invalidate installed patch");
        }
        check(result.Patch.Count==0&&result.Conditions[0]==(0,1),"disabled config branch has no output");
        Edit((w,save)=>{Click(Named<Button>(w,"ResetOptions"));Click(save);});
        await Reviewed();
        check(Output().Contains("rotation 25")&&!Output().Contains("long_range"),"restore defaults");
        check(File.ReadAllText(schema)==json&&File.ReadAllText(manifest)==rules,"author sources unchanged");
        var native=Review.Run(game,new[]{mod},false);
        check(native.Patch.Count==0&&native.Conditions.Count==0,"native ignores settings");
        File.WriteAllText(manifest,rules.Replace("\"enabled\"","\"unknown_id\""));
        bool rejected=false;
        try{Review.Run(game,new[]{mod},true);}catch(InvalidDataException e){rejected=e.Message.Contains("unknown_id");}
        check(rejected,"unknown setting rejected");
        File.WriteAllText(manifest,rules);
        File.WriteAllText(schema,json.Replace("\"range\"","\"seconds\""));
        rejected=false;
        try{ModSettings.Load(mod);}catch(InvalidDataException e){rejected=e.Message.Contains("Duplicate option");}
        check(rejected,"duplicate IDs rejected");
        File.WriteAllText(schema,json);
        var other=Directory.CreateDirectory(Path.Combine(root,"mods","second","extensions")).FullName;
        File.WriteAllText(Path.Combine(other,"..","mod.info"),"{mod {name \"Second\"}}");
        File.WriteAllText(Path.Combine(other,"config.json"),json);
        Directory.CreateDirectory(Path.Combine(other,"set","vision"));
        File.WriteAllText(Path.Combine(other,"set","vision","second.inc.gem"),"""
{when {config "enabled"}
    {create {file "extensions/radar.inc"}}
    {patch
        {when {config "mode" "fixed"} {modify "radar/rotation" {value 0}}}
        {append "radar" {echo $config.range}}
    }
}
""");
        File.Copy(Path.Combine(path,"radar.inc"),Path.Combine(other,"radar.inc"));
        var second=Files.Catalog(root)["local/second"];
        check(second.HasManifest&&second.HasOptions&&second.Issue=="","extension-only mod with no manifest");
        var alternate=ModSettings.Load(second);
        alternate.Options[0].Value="false";alternate.Save();
        foreach(var ordered in new[]{new[]{mod,second},new[]{second,mod}}){
            var pair=Review.Run(root,ordered,true);
            check(pair.Patch.Count==1&&pair.Patch.ContainsKey(key),"mod ID isolation across reorder");
        }
        alternate.Options[0].Value="true";alternate.Options[1].Value="fixed";alternate.Save();
        var linked=Review.Run(root,new[]{second},true);
        var linkedText=Files.Utf.GetString(linked.Patch["set/vision/second.inc"]);
        check(linkedText.Contains("rotation 0")&&linkedText.Contains("echo 400"),"sidecar configuration and both when scopes");
        File.WriteAllText(Path.Combine(other,"config.json"),json.Replace("\"fixed\"","\"still\""));
        var refreshed=ModSettings.Load(second);
        check(refreshed.Recovered&&refreshed.Options[1].Value=="sweep","invalid old choice recovered");
        bool missing=false;
        try{ModSettings.Expand(Files.Bytes("{range $config.range}"),null);}catch(InvalidDataException){missing=true;}
        check(missing,"missing schema rejected");
        log("Patch apply and invalidation: "+(canInstall?"OK":"skipped: game running")+"; cross-mod isolation and stale values OK");
        log("Enabled-only settings, five controls, validation, persistence, reset, conditions, literal expansion, native mode OK");
    }
}
}
