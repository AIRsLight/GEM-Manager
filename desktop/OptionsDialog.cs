using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    void ConfigureMod(Mod mod){
        try{
            var schema=ModSettings.Load(mod);
            if(!EditSettings(mod,schema))return;
            Record("Mod settings",mod.Id+" · "+schema.Options.Count(o=>o.Value!=o.Default)+" overrides");
            if(K("Merge").IsChecked==true){
                optionsChanged=true;
                DraftChanged(mod.Id);
            }
            else Tell(T("配置已保存，开启合并并应用后生效。","Settings saved. Enable merging and apply to use them."));
        }catch(Exception ex){
            LogFailure("Mod settings",ex,mod.Id);
            Prompt(Win,T("无法读取模组配置","Cannot read mod settings"),ex.Message,false);
        }
    }
    bool EditSettings(Mod mod,ModSettings schema){
        var dlg=Dialog(T("模组配置","Mod settings"),760,Math.Min(800,244+schema.Options.Length*82));
        var panel=new DockPanel{Margin=new Thickness(20,13,20,18)};
        dlg.Content=panel;
        var title=Caption(mod.Name);
        title.FontSize=18;title.FontWeight=FontWeights.SemiBold;title.MaxHeight=50;
        Docked(panel,title);
        var sub=Caption(K("Merge").IsChecked==true?
            appliedPatch!=null?T("保存会卸载旧补丁并重新审查，请重新应用到游戏。","Saving uninstalls the old patch and refreshes the review. Apply again to update the game."):
            T("保存在本机。保存后重新审查，应用到游戏后生效。","Saved locally. Saving refreshes the review. Apply to update the game."):
            T("合并已关闭。可先保存配置，开启合并并应用后生效。","Merging is off. Save now, then enable merging and apply."));
        sub.Foreground=ColorBrush(K("Merge").IsChecked==true&&appliedPatch==null?Dim:Yellow);
        sub.Margin=new Thickness(4,0,4,14);Docked(panel,sub);
        var actions=new DockPanel{Margin=new Thickness(0,12,0,0),LastChildFill=false};
        Docked(panel,actions,Dock.Bottom);
        var save=Primary(T("保存配置","Save settings"));save.Name="SaveOptions";save.IsDefault=true;
        var cancel=new Button{Content=T("取消","Cancel"),IsCancel=true,MinWidth=72,Margin=new Thickness(0,0,8,0)};
        var reset=new Button{Name="ResetOptions",Content=T("恢复默认","Reset defaults")};
        Docked(actions,save,Dock.Right);Docked(actions,cancel,Dock.Right);Docked(actions,reset,Dock.Left);
        var status=Caption("");status.Margin=new Thickness(3,10,0,0);status.MaxHeight=56;
        Docked(panel,status,Dock.Bottom);
        var body=new StackPanel();
        panel.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var original=schema.Options.ToDictionary(o=>o.Id,o=>o.Value);
        var resetters=new List<Action>();
        void Refresh(){
            var invalid=schema.Options.FirstOrDefault(o=>o.Normalize(o.Value)==null);
            bool changed=schema.Options.Any(o=>o.Normalize(o.Value)!=original[o.Id]);
            save.IsEnabled=invalid==null&&(changed||schema.Recovered);
            reset.IsEnabled=schema.Options.Any(o=>o.Normalize(o.Value)!=o.Default);
            status.Foreground=ColorBrush(invalid!=null?Red:schema.Recovered?Yellow:Dim);
            status.Text=invalid!=null?invalid.Title+" · "+(invalid.Numeric?
                T("请按范围和步长输入数值。","Check the range and step."):
                T("请输入单行文本，不含双引号、反斜杠或控制字符。","Use single-line text without quotes, backslashes or control characters.")):
                schema.Recovered?T("部分旧设置已失效，已回退到默认值。保存后更新本地记录。","Invalid saved options reverted to defaults. Save to update local settings."):
                schema.Options.Count(o=>o.Normalize(o.Value)!=o.Default)+T(" 项使用自定义值"," customized options");
        }
        foreach(var opt in schema.Options){
            var line=new Grid{Margin=new Thickness(14,11,14,11)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.1,GridUnitType.Star)});
            line.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(new Border{Background=ColorBrush("#192330"),CornerRadius=new CornerRadius(7),
                Margin=new Thickness(0,0,5,6),Child=line});
            var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,16,0)};
            line.Children.Add(label);
            label.Children.Add(new TextBlock{Text=opt.Title,FontSize=14,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,ToolTip=opt.Id});
            string help=opt.Description??"";
            if(opt.Numeric)help+=(help.Length>0?"\n":"")+ModOption.Format(opt.Min)+" – "+ModOption.Format(opt.Max)+
                T("    步长 ","    Step ")+ModOption.Format(opt.Step);
            if(help!="")label.Children.Add(new TextBlock{Text=help,FontSize=12,Foreground=ColorBrush(Dim),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});
            var cell=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(cell,1);line.Children.Add(cell);
            void Set(string value){opt.Value=value;Refresh();}
            void Identify(Control c){
                c.Name="Option_"+opt.Id;
                AutomationProperties.SetName(c,opt.Title);
                c.ToolTip=opt.Id+" · "+T("默认：","Default: ")+opt.Default;
            }
            if(opt.Kind=="toggle"){
                var toggle=new ToggleButton{Template=(ControlTemplate)Win.Resources["OptionSwitch"],HorizontalAlignment=HorizontalAlignment.Right,
                    IsChecked=opt.Value=="true",Cursor=Cursors.Hand};
                Identify(toggle);cell.Children.Add(toggle);
                toggle.Checked+=(s,e)=>Set("true");toggle.Unchecked+=(s,e)=>Set("false");
                resetters.Add(()=>toggle.IsChecked=opt.Default=="true");
            }else if(opt.Kind=="dropdown"){
                var combo=new ComboBox{ItemsSource=opt.Choices,SelectedItem=opt.Choices.Single(o=>o.Value==opt.Value)};
                Identify(combo);cell.Children.Add(combo);
                combo.SelectionChanged+=(s,e)=>Set((combo.SelectedItem as OptionChoice)?.Value);
                resetters.Add(()=>combo.SelectedItem=opt.Choices.Single(o=>o.Value==opt.Default));
            }else{
                var field=new TextBox{MaxLength=opt.Numeric?24:opt.Limit,Text=opt.Value,MinHeight=32};
                field.TextChanged+=(s,e)=>{
                    var value=opt.Numeric?field.Text.Replace(',','.'):field.Text;
                    field.BorderBrush=ColorBrush(opt.Normalize(value)==null?Red:"#354459");
                    Set(value);
                };
                resetters.Add(()=>field.Text=opt.Default);
                if(opt.Kind=="slider"){
                    field.Width=88;field.Margin=new Thickness(12,0,0,0);field.TextAlignment=TextAlignment.Center;
                    Docked(cell,field,Dock.Right);
                    var slider=new Slider{Minimum=0,Maximum=(double)((opt.Max-opt.Min)/opt.Step),SmallChange=1,LargeChange=1,TickFrequency=1,
                        IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
                    Identify(slider);cell.Children.Add(slider);
                    bool syncing=false;
                    void UpdateSlider(){
                        if(opt.Normalize(opt.Value)==null||!ModOption.Parse(opt.Value,out var v))return;
                        syncing=true;slider.Value=(double)((v-opt.Min)/opt.Step);syncing=false;
                    }
                    UpdateSlider();
                    field.TextChanged+=(s,e)=>UpdateSlider();
                    slider.ValueChanged+=(s,e)=>{
                        if(!syncing)field.Text=ModOption.Format(opt.Min+(decimal)Math.Round(slider.Value)*opt.Step);
                    };
                }else{
                    Identify(field);
                    if(opt.Numeric){
                        void Nudge(int delta){
                            if(!ModOption.Parse(opt.Normalize(opt.Value)??opt.Default,out var v))return;
                            field.Text=ModOption.Format(Math.Min(opt.Max,Math.Max(opt.Min,v+delta*opt.Step)));
                        }
                        foreach(int delta in new[]{1,-1}){
                            var btn=new Button{Content=delta==1?"+":"−",Width=32,Padding=new Thickness(0),FontSize=17,Margin=new Thickness(5,0,0,0)};
                            Docked(cell,btn,Dock.Right);btn.Click+=(s,e)=>Nudge(delta);
                        }
                        field.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Up||e.Key==Key.Down){Nudge(e.Key==Key.Up?1:-1);e.Handled=true;}};
                    }
                    cell.Children.Add(field);
                }
            }
        }
        Refresh();
        reset.Click+=(s,e)=>{foreach(var resetValue in resetters)resetValue();Refresh();};
        save.Click+=(s,e)=>{
            try{
                schema.Save();
                dlg.DialogResult=true;
            }catch(Exception ex){LogFailure("Save mod settings",ex,mod.Id);status.Foreground=ColorBrush(Red);status.Text=ex.Message;}
        };
        return dlg.ShowDialog()==true;
    }
}
}
