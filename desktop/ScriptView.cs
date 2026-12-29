using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
sealed class ScriptView : Grid {
    readonly ScriptPane left=new ScriptPane(),right=new ScriptPane();
    readonly Grid bar=new Grid();
    readonly TextBlock source=Label("#DDE7F4"),final=Label("#DDE7F4"),removed=Label("#FF9894"),added=Label("#67DEAB"),count=Label("#BDCDDF");
    readonly Button prev=new Button(),next=new Button();
    readonly ColumnDefinition other=new ColumnDefinition();
    readonly Border separator=new Border{Background=ColorBrush("#38495E"),Width=1};
    readonly StackPanel pager=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
    readonly Button back=new Button(),forward=new Button();
    readonly TextBlock pageInfo=Label("#BDCDDF");
    readonly List<int> pages=new List<int>();
    string[] original;
    internal int Page{get;private set;}
    internal int PageCount=>Math.Max(1,pages.Count-1);
    internal int PageStart=>pages[Page];
    public FlowDocument Document=>left.Editor.Document;
    internal RichTextBox SourceEditor=>left.Editor;
    internal RichTextBox FinalEditor=>right.Editor;
    internal ScriptDiff Diff{get;private set;}
    int current;
    double target;
    static TextBlock Label(string color)=>new TextBlock{Foreground=ColorBrush(color),VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(6,0,6,0),TextTrimming=TextTrimming.CharacterEllipsis};
    public ScriptView(){
        Background=ColorBrush("#101721");ClipToBounds=true;
        ColumnDefinitions.Add(new ColumnDefinition());ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});ColumnDefinitions.Add(other);
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        SetRow(pager,2);SetColumnSpan(pager,3);Children.Add(pager);
        pager.Visibility=Visibility.Collapsed;pager.Margin=new Thickness(0,4,0,0);
        back.Content=T("上一页","Previous page");forward.Content=T("下一页","Next page");
        back.Click+=(s,e)=>ShowPage(Page-1);forward.Click+=(s,e)=>ShowPage(Page+1);
        pager.Children.Add(back);pager.Children.Add(pageInfo);pager.Children.Add(forward);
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
        Header(source,removed,0);Header(final,added,2);
        Sync(left.Editor,right.Editor);Sync(right.Editor,left.Editor);
        Split(false);
    }
    void Sync(RichTextBox a,RichTextBox b){
        a.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(Diff==null)return;
            // FlowDocument formats long scripts in batches. Never feed a temporary
            // end-of-document clamp back to the other side as a user scroll.
            if(e.ExtentHeightChange!=0||e.ViewportHeightChange!=0)Align(a);
            else if(e.VerticalChange!=0&&Math.Abs(a.VerticalOffset-Destination(a))>.1){
                target=a.VerticalOffset;
                Align(b);
            }
        }));
    }
    double Destination(RichTextBox box)=>Math.Min(target,Math.Max(0,box.ExtentHeight-box.ViewportHeight));
    void Align(RichTextBox box){
        double offset=Destination(box);
        if(Math.Abs(box.VerticalOffset-offset)>.1)box.ScrollToVerticalOffset(offset);
    }
    void Split(bool enabled){
        other.Width=enabled?new GridLength(1,GridUnitType.Star):new GridLength(0);
        bar.Visibility=right.Visibility=separator.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    public void Display(string text,int mode,int first=1,int marked=0){
        pages.Clear();Page=0;original=null;pager.Visibility=Visibility.Collapsed;
        if(Diff!=null){
            Diff=null;Split(false);
            right.ShowLines("",true);
        }
        if(mode!=3&&first==1&&marked==0&&(text.Length>100000||text.Count(ch=>ch=='\n')>=1600)){
            original=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            BuildPages(original.Length,i=>original[i].Length,true);
            ShowPage(0);
            return;
        }
        left.ShowLines(text,mode==3,first,marked);
    }
    public void Compare(byte[] before,byte[] after,string provider,string targetName=null){
        Compare(new ScriptDiff(before,after),provider,targetName);
    }
    public void Compare(ScriptDiff diff,string provider,string targetName=null){
        original=null;
        Split(true);
        source.Text=provider;source.ToolTip=source.Text;
        final.Text=targetName??T("最终结果","Final result");final.ToolTip=final.Text;
        removed.Text="− "+diff.Removed;added.Text="+ "+diff.Added;
        prev.IsEnabled=next.IsEnabled=diff.Changes.Count>0;
        Diff=diff;current=0;target=0;
        count.Text=diff.Changes.Count==0?T("内容一致","Identical"):"";
        count.ToolTip=diff.Grouped?T("部分改写密集的区段按整块显示，增删数按显示行统计。","Some dense rewrites are grouped. Counts reflect the displayed rows."):null;
        BuildPages(diff.Source.Count,i=>Math.Max(diff.Source[i].Code.Length,diff.Final[i].Code.Length));
        if(diff.Changes.Count==0)ShowPage(0);
        else Move(0);
    }
    // Only materialize the current pair of WPF documents, even for a change
    // near EOF. Both columns use the same aligned row boundaries.
    void BuildPages(int rows,Func<int,int> width,bool large=false){
        pages.Clear();pages.Add(0);Page=-1;
        int chars=0;
        if(!large&&rows<=1600){
            for(int i=0;i<rows&&chars<=100000;i++)chars+=width(i);
            large=chars>100000;
        }
        if(large||rows>1600){
            chars=0;
            for(int i=0;i<rows;i++){
                int n=width(i)+1;
                if(chars>0&&(i-pages[pages.Count-1]>=384||chars+n>32000)){
                    pages.Add(i);chars=0;
                }
                chars+=n;
            }
        }
        pages.Add(rows);
        pager.Visibility=PageCount>1?Visibility.Visible:Visibility.Collapsed;
    }
    internal void ShowPage(int page){
        if(page<0||page>=pages.Count-1||page==Page)return;
        Page=page;target=0;
        int start=PageStart,length=pages[page+1]-start;
        pageInfo.Text=T($"第 {page+1} / {PageCount} 页",$"Page {page+1} / {PageCount}");
        back.IsEnabled=page>0;forward.IsEnabled=page+1<PageCount;
        if(Diff==null){
            left.ShowLines(string.Join("\n",original,start,length),first:start+1);
            return;
        }
        void Fill(ScriptPane pane,List<ScriptDiff.Line> lines,bool isFinal){
            var rows=PageCount==1?lines:lines.GetRange(start,length);
            pane.ShowLines(string.Join("\n",rows.Select(x=>x.Code)),first:start+1,rows:rows,final:isFinal);
        }
        Fill(left,Diff.Source,false);
        Fill(right,Diff.Final,true);
    }
    internal void Move(int delta){
        if(Diff==null||Diff.Changes.Count==0)return;
        int total=Diff.Changes.Count;
        current=(current+delta+total)%total;
        count.Text=(current+1)+" / "+total+(Diff.Grouped?"  ·  "+T("分块","Grouped"):"");
        int row=Diff.Changes[current];
        int page=pages.BinarySearch(row);
        ShowPage(page>=0?page:~page-1);
        target=Math.Max(0,row-PageStart-4)*LineGutter.Pitch;
        Align(left.Editor);Align(right.Editor);
    }
    public void Navigate(object sender,KeyEventArgs e){
        if(e.Key==Key.F7&&Diff!=null){
            Move((Keyboard.Modifiers&ModifierKeys.Shift)!=0?-1:1);
            e.Handled=true;
        }
    }
}
}
