using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    // The main XAML itself may have failed to load. Keep this fallback independent of its resources.
    internal static void StartupError(string message){
        var window=new Window{Title="GEM Manager",WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterScreen,
            ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,Width=480,Background=ColorBrush("#181F29"),Foreground=ColorBrush("#E7EEF4")};
        var panel=new StackPanel{Margin=new Thickness(20)};
        window.Content=panel;
        var title=Caption("GEM Manager");title.FontSize=17;title.FontWeight=FontWeights.SemiBold;
        title.MouseLeftButtonDown+=(s,e)=>window.DragMove();
        panel.Children.Add(title);
        panel.Children.Add(new ScrollViewer{Content=Caption(message),MaxHeight=260,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var close=Primary(T("关闭","Close"));close.Margin=new Thickness(0,12,0,0);
        close.HorizontalAlignment=HorizontalAlignment.Right;close.Padding=new Thickness(12,7,12,7);
        close.Click+=(s,e)=>window.Close();close.IsCancel=true;panel.Children.Add(close);
        window.ShowDialog();
    }
    Window Dialog(string title,double width=975,double height=710,Window owner=null){
        bool resize=height>0;
        var dlg=new Window{
            Title=title,Icon=Win.Icon,Owner=owner??Win,ShowInTaskbar=false,ShowActivated=Win.ShowActivated,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Resources=Win.Resources,FontFamily=Win.FontFamily,FontSize=Win.FontSize,UseLayoutRounding=true,
            Background=Win.Background,Foreground=Win.Foreground,Template=(ControlTemplate)Win.Resources["DialogFrame"],
            ResizeMode=resize?ResizeMode.CanResize:ResizeMode.NoResize,
            Width=Math.Min(width,Win.ActualWidth-30),MinWidth=resize?640:0,MinHeight=resize?420:0
        };
        if(resize)dlg.Height=Math.Min(height,Win.ActualHeight-30);
        else dlg.SizeToContent=SizeToContent.Height;
        WindowChrome.SetWindowChrome(dlg,new WindowChrome{CaptionHeight=resize?44:50,ResizeBorderThickness=new Thickness(resize?6:0),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        dlg.SourceInitialized+=(s,e)=>{
            var handle=(HwndSource)PresentationSource.FromVisual(dlg);
            handle.CompositionTarget.BackgroundColor=((SolidColorBrush)dlg.Background).Color;
            dlg.ApplyTemplate();
            object Part(string key)=>dlg.Template.FindName(key,dlg);
            WindowChrome.SetIsHitTestVisibleInChrome((FrameworkElement)Part("FrameActions"),true);
            var close=(Button)Part("FrameClose");var max=(Button)Part("FrameMax");
            void Label(Button button,string text){button.ToolTip=text;AutomationProperties.SetName(button,text);}
            void MaxLabel()=>Label(max,dlg.WindowState==WindowState.Maximized?T("还原","Restore"):T("最大化","Maximize"));
            Label(close,T("关闭","Close"));MaxLabel();
            dlg.StateChanged+=(sender,args)=>MaxLabel();
            close.Click+=(sender,args)=>dlg.Close();
            max.Click+=(sender,args)=>{
                if(dlg.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(dlg);
                else SystemCommands.MaximizeWindow(dlg);
            };
        };
        dlg.KeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;dlg.Close();}};
        return dlg;
    }
    static Button Primary(string name)=>new Button{Content=name,MinWidth=94,Background=ColorBrush(Green),
        Foreground=ColorBrush("#132B28"),FontWeight=FontWeights.SemiBold};
    bool Prompt(Window owner,string title,string message,bool question){
        var dlg=Dialog(title,480,0,owner);
        var panel=new StackPanel{Margin=new Thickness(20)};dlg.Content=panel;
        var text=Caption(message);text.LineHeight=22;text.TextTrimming=TextTrimming.None;
        panel.Children.Add(new ScrollViewer{Content=text,MaxHeight=280,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
        var cancel=new Button{Content=T("取消","Cancel"),MinWidth=88};
        var ok=Primary(question?T("确认","Confirm"):T("关闭","Close"));
        if(question){actions.Children.Add(cancel);cancel.Click+=(s,e)=>dlg.DialogResult=false;}
        actions.Children.Add(ok);panel.Children.Add(actions);
        ok.Click+=(s,e)=>dlg.DialogResult=true;
        dlg.Loaded+=(s,e)=>(question?cancel:ok).Focus();
        return dlg.ShowDialog()==true;
    }
}
}
