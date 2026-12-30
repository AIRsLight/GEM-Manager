using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Globalization;
using System.Windows.Media;
using static GEM.View;

namespace GEM {
sealed partial class ScriptPane : Grid {
    static readonly Regex Token=new Regex(
        @"(?<comment>;[^\r\n]*)|(?<str>""(?:\\.|[^""\\\r\n])*"")|(?<brace>[{}()])|(?<word>[\w./%+!-]+)",
        RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex Numeric=new Regex(@"^[+-]?(?:\d+\.?\d*|\.\d+)%?$");
    static Brush Ink(string hex){var b=ColorBrush(hex);b.Freeze();return b;}
    static readonly Brush Normal=Ink("#DDE7F4"), Comment=Ink("#8498AB"), Keyword=Ink("#87C9FF"),
        StringToken=Ink("#EABC85"), Number=Ink("#B6D89B"), Braces=Ink("#AE9BED"), Directive=Ink("#F29FCA"),
        MinusBg=Ink("#6A313D"),PlusBg=Ink("#185C46");
    readonly LineGutter gutter=new LineGutter();
    readonly ScrollBar vertical=new ScrollBar(),horizontal=new ScrollBar{Orientation=Orientation.Horizontal};
    readonly Surface surface;
    string[] plain=Array.Empty<string>();
    bool log;
    double widest;
    public event Action<double> Scrolled;
    public double VerticalOffset=>vertical.Value;
    public double ExtentHeight=>gutter.Count*LineGutter.Pitch+2*LineGutter.Top;
    public double ViewportHeight=>surface.ActualHeight;
    public int Marked=>gutter.Marked;
    public int FirstVisible=>Math.Max(0,(int)((VerticalOffset-LineGutter.Top)/LineGutter.Pitch));
    int EndVisible=>Math.Min(gutter.Count,(int)Math.Ceiling((VerticalOffset+ViewportHeight)/LineGutter.Pitch));
    internal int CachedRows=>cache.Count;
    internal double ScrollableWidth=>horizontal.Maximum;
    internal bool Highlighted=>cache.Values.Any(l=>l.Highlighted);
    internal string Code(int i)=>gutter.Rows==null?plain[i]:gutter.Rows[i].Code;
    bool Gap(int i)=>gutter.Rows!=null&&gutter.Rows[i].Number==0;

    // Native scroll thumbs span the whole file, but the drawing surface never
    // exceeds the viewport. The line numbers stay fixed when panning sideways.
    sealed class Surface : FrameworkElement {
        readonly ScriptPane pane;
        public Surface(ScriptPane owner){pane=owner;ClipToBounds=true;Cursor=Cursors.IBeam;}
        protected override void OnRender(DrawingContext dc){
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            pane.Draw(dc);
        }
    }
    public ScriptPane(){
        Background=Ink("#101721");Focusable=true;ClipToBounds=true;
        surface=new Surface(this);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        SetColumn(vertical,1);SetRow(horizontal,1);
        Children.Add(gutter);Children.Add(surface);Children.Add(vertical);Children.Add(horizontal);
        vertical.SmallChange=LineGutter.Pitch;horizontal.SmallChange=24;
        vertical.ValueChanged+=(s,e)=>{
            gutter.Offset=e.NewValue;gutter.InvalidateVisual();surface.InvalidateVisual();
            Scrolled?.Invoke(e.NewValue);
        };
        horizontal.ValueChanged+=(s,e)=>surface.InvalidateVisual();
        surface.SizeChanged+=(s,e)=>UpdateRange();
        SetupSelection();
    }
    void UpdateRange(){
        vertical.ViewportSize=vertical.LargeChange=ViewportHeight;
        vertical.Maximum=Math.Max(0,ExtentHeight-ViewportHeight);
        horizontal.ViewportSize=horizontal.LargeChange=surface.ActualWidth;
        horizontal.Maximum=Math.Max(0,widest+16-surface.ActualWidth);
        horizontal.IsEnabled=horizontal.Maximum>0;
        // Reserve equal height in both columns, including when only one needs a thumb.
        horizontal.Visibility=gutter.Rows!=null||horizontal.Maximum>0?Visibility.Visible:Visibility.Collapsed;
    }
    public void ScrollToVerticalOffset(double offset){
        vertical.Value=Math.Max(0,Math.Min(vertical.Maximum,offset));
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e){
        double lines=SystemParameters.WheelScrollLines;
        var bar=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?horizontal:vertical;
        bar.Value-=e.Delta/120d*(lines<0?bar.LargeChange:lines*bar.SmallChange);
        e.Handled=true;
    }
    public void ShowLines(string text,bool log=false,int first=1,int marked=0){
        plain=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        this.log=log;
        gutter.Rows=null;gutter.Count=plain.Length;gutter.First=first;
        gutter.Marked=marked>=first&&marked-first<plain.Length?marked:0;
        Reset();
        if(gutter.Marked>0)ScrollToVerticalOffset((marked-first-6)*LineGutter.Pitch);
    }
    public void ShowDiff(List<ScriptDiff.Line> rows,bool isCurrent){
        plain=null;log=false;
        gutter.Rows=rows;gutter.Count=rows.Count;gutter.First=1;gutter.Marked=0;
        gutter.IsCurrent=isCurrent;
        Reset();
    }
    void Reset(){
        ClearSelection();cache.Clear();
        gutter.WidthOfNumbers=log?0:Math.Max(2,(gutter.First+gutter.Count-1).ToString().Length)*8+(gutter.Rows!=null||Marked>0?34:22);
        surface.Margin=new Thickness(gutter.WidthOfNumbers,0,0,0);
        vertical.Visibility=gutter.Rows!=null&&gutter.IsCurrent?Visibility.Collapsed:Visibility.Visible;
        widest=0;
        for(int i=0;i<gutter.Count;i++)widest=Math.Max(widest,LineWidth(Code(i)));
        vertical.Value=horizontal.Value=0;UpdateRange();
        gutter.InvalidateVisual();surface.InvalidateVisual();
    }
    static double LineWidth(string line){
        double width=0;
        foreach(char c in line)width+=c=='\t'?32:c>127?16:8;
        return width;
    }
    static readonly Typeface Face=new Typeface(new FontFamily("Consolas, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    sealed class Layout {
        public FormattedText Text;
        public bool Highlighted;
        public Geometry Change;
    }
    readonly Dictionary<int,Layout> cache=new Dictionary<int,Layout>();
    double dpi;
    Layout Format(int i){
        if(cache.TryGetValue(i,out var line))return line;
        var code=Code(i);
        var text=new FormattedText(code,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Face,14,Normal,dpi);
        line=new Layout{Text=text};
        // Keep unusually long, densely tokenized lines readable without
        // constructing an unbounded number of formatting spans.
        if(!log&&code.Length<=32768){
            bool head=false;
            foreach(Match m in Token.Matches(code)){
                string v=m.Value;
                Brush color;
                if(m.Groups["comment"].Success)color=Comment;
                else if(m.Groups["brace"].Success){color=Braces;head=v=="{"||v=="(";}
                else{
                    color=m.Groups["str"].Success?StringToken:v=="define"||v=="include"?Directive:
                        Numeric.IsMatch(v)?Number:head?Keyword:Normal;
                    head=false;
                }
                if(color==Normal)continue;
                text.SetForegroundBrush(color,m.Index,m.Length);
                line.Highlighted=true;
            }
        }
        if(gutter.Rows!=null){
            var row=gutter.Rows[i];
            if(row.HighlightEnd>row.HighlightStart)
                line.Change=text.BuildHighlightGeometry(new Point(),row.HighlightStart,row.HighlightEnd-row.HighlightStart);
        }
        return cache[i]=line;
    }
    void Draw(DrawingContext dc){
        double scale=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if(dpi!=scale){dpi=scale;cache.Clear();}
        int start=FirstVisible,end=EndVisible;
        const int buffer=12;
        if(cache.Count>end-start+buffer*2)
            foreach(int i in cache.Keys.Where(i=>i<start-buffer||i>=end+buffer).ToArray())cache.Remove(i);
        double x=8-horizontal.Value,measured=widest;
        for(int i=start;i<end;i++){
            if(Gap(i))continue;
            var line=Format(i);
            measured=Math.Max(measured,line.Text.WidthIncludingTrailingWhitespace);
            double y=LineGutter.Top+i*LineGutter.Pitch-VerticalOffset;
            dc.PushTransform(new TranslateTransform(x,y+(LineGutter.Pitch-line.Text.Height)*.5));
            if(line.Change!=null)dc.DrawGeometry(gutter.IsCurrent?PlusBg:MinusBg,null,line.Change);
            DrawSelection(dc,i,line.Text);
            dc.DrawText(line.Text,new Point());
            dc.Pop();
        }
        // Tab stops and fallback fonts can exceed the cheap initial estimate.
        if(measured>widest){
            widest=measured;
            Dispatcher.BeginInvoke(new Action(UpdateRange));
        }
    }
}
}
