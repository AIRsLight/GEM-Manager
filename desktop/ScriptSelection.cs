using System;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GEM {
sealed partial class ScriptPane {
    static readonly Brush Selection=Ink("#AA4879AE");
    readonly DispatcherTimer drag=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
    (int Row,int Col) anchor,caret;
    bool all;
    bool Selected=>all||anchor!=caret;
    (int Row,int Col) Start=>anchor.CompareTo(caret)<=0?anchor:caret;
    (int Row,int Col) End=>anchor.CompareTo(caret)<=0?caret:anchor;

    void ClearSelection(){
        if(surface.IsMouseCaptured)surface.ReleaseMouseCapture();
        drag.Stop();anchor=caret=default;all=false;
    }
    public void SelectAll(){
        anchor=default;
        caret=gutter.Count==0?default:(gutter.Count-1,Code(gutter.Count-1).Length);
        all=true;
        surface.InvalidateVisual();
    }
    internal string SelectedText(){
        if(!Selected||gutter.Count==0)return "";
        var a=Start;var b=End;
        bool previous=false;
        var result=new StringBuilder();
        for(int i=a.Row;i<=b.Row;i++){
            if(Gap(i))continue;
            if(previous)result.Append("\r\n");
            int start=i==a.Row?a.Col:0;
            int end=i==b.Row?b.Col:Code(i).Length;
            result.Append(Code(i),start,end-start);
            previous=true;
        }
        return result.ToString();
    }
    void DrawSelection(DrawingContext dc,int i,FormattedText text){
        if(!Selected||i<Start.Row||i>End.Row)return;
        int l=i==Start.Row?Start.Col:0,r=i==End.Row?End.Col:Code(i).Length;
        if(r>l)dc.DrawGeometry(Selection,null,text.BuildHighlightGeometry(new Point(),l,r-l));
        if(i<End.Row)dc.DrawRectangle(Selection,null,new Rect(text.WidthIncludingTrailingWhitespace,0,5,LineGutter.Pitch));
    }
    double WidthTo(int i,int col){
        if(col==0)return 0;
        var text=Format(i).Text;
        if(col==Code(i).Length)return text.WidthIncludingTrailingWhitespace;
        return text.BuildHighlightGeometry(new Point(),0,col)?.Bounds.Right??0;
    }
    (int Row,int Col) Hit(Point p){
        int row=(int)Math.Floor((p.Y+VerticalOffset-LineGutter.Top)/LineGutter.Pitch);
        if(row<0)return default;
        if(row>=gutter.Count)return (gutter.Count-1,Code(gutter.Count-1).Length);
        double x=p.X-8+horizontal.Value;
        int lo=0,hi=Code(row).Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(x<(WidthTo(row,mid)+WidthTo(row,mid+1))*.5)hi=mid;
            else lo=mid+1;
        }
        return (row,lo);
    }
    void Extend(Point p){
        caret=Hit(p);all=false;surface.InvalidateVisual();
    }
    void SetupSelection(){
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SelectAll,(s,e)=>SelectAll(),(s,e)=>e.CanExecute=gutter.Count>0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy,(s,e)=>{
            var value=SelectedText();
            if(value.Length!=0)try{Clipboard.SetText(value);}catch(System.Runtime.InteropServices.ExternalException){System.Media.SystemSounds.Beep.Play();}
        },(s,e)=>e.CanExecute=Selected));
        var menu=new ContextMenu();
        menu.Items.Add(new MenuItem{Command=ApplicationCommands.Copy,CommandTarget=this});
        menu.Items.Add(new MenuItem{Command=ApplicationCommands.SelectAll,CommandTarget=this});
        surface.ContextMenu=menu;
        surface.MouseLeftButtonDown+=(s,e)=>{
            if(gutter.Count==0)return;
            Focus();all=false;
            caret=Hit(e.GetPosition(surface));
            if((Keyboard.Modifiers&ModifierKeys.Shift)==0)anchor=caret;
            if(e.ClickCount==2){
                anchor=caret;
                var line=Code(caret.Row);
                bool Word(char c)=>char.IsLetterOrDigit(c)||c=='_';
                while(anchor.Col>0&&Word(line[anchor.Col-1]))anchor.Col--;
                while(caret.Col<line.Length&&Word(line[caret.Col]))caret.Col++;
            }else if(e.ClickCount==3){
                anchor=(caret.Row,0);caret.Col=Code(caret.Row).Length;
            }
            surface.InvalidateVisual();
            if(surface.CaptureMouse())drag.Start();
            e.Handled=true;
        };
        surface.MouseMove+=(s,e)=>{if(surface.IsMouseCaptured)Extend(e.GetPosition(surface));};
        surface.MouseLeftButtonUp+=(s,e)=>{if(surface.IsMouseCaptured)surface.ReleaseMouseCapture();};
        surface.LostMouseCapture+=(s,e)=>drag.Stop();
        Unloaded+=(s,e)=>drag.Stop();
        drag.Tick+=(s,e)=>{
            if(!surface.IsMouseCaptured){drag.Stop();return;}
            var p=Mouse.GetPosition(surface);
            if(p.Y>=0&&p.Y<ViewportHeight&&p.X>=0&&p.X<surface.ActualWidth)return;
            if(p.Y<0||p.Y>=ViewportHeight)vertical.Value+=p.Y<0?-vertical.SmallChange:vertical.SmallChange;
            if(p.X<0||p.X>=surface.ActualWidth)horizontal.Value+=p.X<0?-horizontal.SmallChange:horizontal.SmallChange;
            Extend(p);
        };
    }
    protected override void OnKeyDown(KeyEventArgs e){
        var ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        switch(e.Key){
            case Key.PageUp:vertical.Value-=vertical.LargeChange;break;
            case Key.PageDown:vertical.Value+=vertical.LargeChange;break;
            case Key.Up:vertical.Value-=vertical.SmallChange;break;
            case Key.Down:vertical.Value+=vertical.SmallChange;break;
            case Key.Left:horizontal.Value-=horizontal.SmallChange;break;
            case Key.Right:horizontal.Value+=horizontal.SmallChange;break;
            case Key.Home:if(ctrl)vertical.Value=0;horizontal.Value=0;break;
            case Key.End:if(ctrl)vertical.Value=vertical.Maximum;else horizontal.Value=horizontal.Maximum;break;
            default:base.OnKeyDown(e);return;
        }
        e.Handled=true;
    }
}
}
