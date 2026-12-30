using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
sealed class ScriptView : Grid {
    readonly ScriptPane left=new ScriptPane(),right=new ScriptPane();
    readonly Grid bar=new Grid();
    readonly TextBlock currentFile=Label("#DDE7F4"),referenceFile=Label("#DDE7F4"),removed=Label("#FF9894"),added=Label("#67DEAB"),count=Label("#BDCDDF");
    readonly Button prev=new Button(),next=new Button();
    readonly ColumnDefinition other=new ColumnDefinition();
    readonly Border separator=new Border{Background=ColorBrush("#38495E"),Width=1};
    internal int MarkedLine{get;private set;}
    internal ScriptPane CurrentEditor=>left;
    internal ScriptPane ReferenceEditor=>right;
    internal ScriptDiff Diff{get;private set;}
    int current;
    static TextBlock Label(string color)=>new TextBlock{Foreground=ColorBrush(color),VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(6,0,6,0),TextTrimming=TextTrimming.CharacterEllipsis};
    public ScriptView(){
        Background=ColorBrush("#101721");ClipToBounds=true;
        ColumnDefinitions.Add(new ColumnDefinition());ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});ColumnDefinitions.Add(other);
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});RowDefinitions.Add(new RowDefinition());
        SetRow(left,1);SetRow(right,1);SetColumn(right,2);
        SetColumn(separator,1);SetRow(separator,1);
        Children.Add(left);Children.Add(right);Children.Add(separator);
        bar.Background=ColorBrush("#1D2938");bar.Height=36;
        SetColumnSpan(bar,3);Children.Add(bar);
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        var controls=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        SetColumn(controls,1);bar.Children.Add(controls);
        void ButtonSetup(Button button,string glyph,string tip,int delta){
            button.Content=glyph;button.ToolTip=tip;button.Padding=new Thickness(8,1,8,3);
            button.Click+=(s,e)=>Move(delta);
        }
        ButtonSetup(prev,"↑",T("上一处差异","Previous change")+"  (Shift+F7)",-1);
        ButtonSetup(next,"↓",T("下一处差异","Next change")+"  (F7)",1);
        controls.Children.Add(prev);controls.Children.Add(count);controls.Children.Add(next);
        void Header(TextBlock name,TextBlock total,int column){
            var header=new DockPanel{Margin=new Thickness(5,0,5,0)};
            SetColumn(header,column);bar.Children.Add(header);
            DockPanel.SetDock(total,Dock.Right);header.Children.Add(total);header.Children.Add(name);
        }
        Header(currentFile,added,0);Header(referenceFile,removed,2);
        left.Scrolled+=offset=>{if(Diff!=null)right.ScrollToVerticalOffset(offset);};
        right.Scrolled+=offset=>{if(Diff!=null)left.ScrollToVerticalOffset(offset);};
        Split(false);
    }
    void Split(bool enabled){
        other.Width=enabled?new GridLength(1,GridUnitType.Star):new GridLength(0);
        bar.Visibility=right.Visibility=separator.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    public void Display(string text,int mode,int first=1,int marked=0){
        if(Diff!=null){
            Diff=null;Split(false);
            right.ShowLines("",true);
        }
        left.ShowLines(text,mode==3,first,marked);
        MarkedLine=left.Marked;
    }
    public void Compare(byte[] currentBytes,byte[] referenceBytes,string currentName,string referenceName){
        Compare(new ScriptDiff(currentBytes,referenceBytes),currentName,referenceName);
    }
    public void Compare(ScriptDiff diff,string currentName,string referenceName){
        MarkedLine=0;
        Split(true);
        currentFile.Text=currentName;currentFile.ToolTip=currentName;
        referenceFile.Text=referenceName;referenceFile.ToolTip=referenceName;
        removed.Text="− "+diff.Removed;added.Text="+ "+diff.Added;
        prev.IsEnabled=next.IsEnabled=diff.Changes.Count>0;
        Diff=diff;current=0;
        count.Text=diff.Changes.Count==0?T("内容一致","Identical"):"";
        count.ToolTip=diff.Grouped?T("部分改写密集的区段按整块显示，增删数按显示行统计。","Some dense rewrites are grouped. Counts reflect the displayed rows."):null;
        left.ShowDiff(diff.Current,isCurrent:true);
        right.ShowDiff(diff.Reference,isCurrent:false);
        Move(0);
    }
    internal void Move(int delta){
        if(Diff==null||Diff.Changes.Count==0)return;
        int total=Diff.Changes.Count;
        current=(current+delta+total)%total;
        count.Text=(current+1)+" / "+total+(Diff.Grouped?"  ·  "+T("分块","Grouped"):"");
        double offset=Math.Max(0,Diff.Changes[current]-4)*LineGutter.Pitch;
        left.ScrollToVerticalOffset(offset);
        right.ScrollToVerticalOffset(offset);
    }
    public void Navigate(object sender,KeyEventArgs e){
        if(e.Key==Key.F7&&Diff!=null){
            Move((Keyboard.Modifiers&ModifierKeys.Shift)!=0?-1:1);
            e.Handled=true;
        }
    }
}
}
