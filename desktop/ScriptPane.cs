using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static GEM.View;

namespace GEM {
sealed class ScriptPane : Grid {
    static readonly Regex Token=new Regex(
        @"(?<comment>;[^\r\n]*)|(?<str>""(?:\\.|[^""\\\r\n])*"")|(?<brace>[{}()])|(?<word>[\w./%+!-]+)",
        RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex Numeric=new Regex(@"^[+-]?(?:\d+\.?\d*|\.\d+)%?$");
    static Brush Ink(string hex){var b=ColorBrush(hex);b.Freeze();return b;}
    static readonly Brush Normal=Ink("#DDE7F4"), Comment=Ink("#8498AB"), Keyword=Ink("#87C9FF"),
        StringToken=Ink("#EABC85"), Number=Ink("#B6D89B"), Braces=Ink("#AE9BED"), Directive=Ink("#F29FCA"),
        MinusBg=Ink("#6A313D"),PlusBg=Ink("#185C46");
    readonly LineGutter gutter=new LineGutter();
    public readonly RichTextBox Editor=new RichTextBox{
        IsReadOnly=true,IsUndoEnabled=false,IsDocumentEnabled=false,
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=14,
        Background=Brushes.Transparent,Foreground=Normal,BorderThickness=new Thickness(0),Padding=new Thickness(6,7,6,7),
        SelectionBrush=Ink("#4879AE"),SelectionOpacity=.65,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto
    };
    public ScriptPane(){
        Background=Ink("#101721");
        Children.Add(gutter);Children.Add(Editor);
        Editor.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            gutter.Offset=Editor.VerticalOffset;
            gutter.InvalidateVisual();
        }));
        DataObject.AddSettingDataHandler(Editor,(s,e)=>{
            if(gutter.Rows!=null&&e.Format!=DataFormats.Text&&e.Format!=DataFormats.UnicodeText)e.CancelCommand();
        });
        DataObject.AddCopyingHandler(Editor,(s,e)=>{
            if(gutter.Rows==null)return;
            var selection=Editor.Selection;
            int start=new TextRange(Editor.Document.ContentStart,selection.Start).Text.Count(c=>c=='\n');
            string code=FilterCopy(selection.Text,start,gutter.Rows);
            if(code.Length==0){e.CancelCommand();return;}
            e.DataObject.SetData(DataFormats.UnicodeText,code);
            e.DataObject.SetData(DataFormats.Text,code);
        });
    }
    internal static string FilterCopy(string selected,int start,List<ScriptDiff.Line> rows){
        var lines=selected.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        return string.Join("\r\n",lines.Where((line,i)=>start+i<rows.Count&&rows[start+i].Number!=0));
    }
    public void ShowLines(string text,bool log=false,int first=1,int marked=0,List<ScriptDiff.Line> rows=null,bool final=false){
        text=text.Replace("\r\n","\n").Replace('\r','\n');
        var lines=text.Split('\n');
        gutter.First=first;gutter.Marked=marked;gutter.Rows=rows;gutter.Count=rows?.Count??lines.Length;
        gutter.IsFinal=final;gutter.Offset=0;
        gutter.WidthOfNumbers=log?0:Math.Max(2,(first+gutter.Count-1).ToString().Length)*8+(rows!=null||marked>0?34:22);
        gutter.InvalidateVisual();
        Editor.Margin=new Thickness(gutter.WidthOfNumbers,0,0,0);
        Editor.VerticalScrollBarVisibility=rows!=null&&!final?ScrollBarVisibility.Hidden:ScrollBarVisibility.Auto;
        Editor.HorizontalScrollBarVisibility=rows!=null?ScrollBarVisibility.Visible:ScrollBarVisibility.Auto;
        var p=new Paragraph{Margin=new Thickness(0),LineHeight=LineGutter.Pitch,LineStackingStrategy=LineStackingStrategy.BlockLineHeight};
        var highlights=new Queue<(int Start,int End)>();
        if(rows!=null){
            int index=0;
            foreach(var line in rows){
                if(line.HighlightEnd>line.HighlightStart)highlights.Enqueue((index+line.HighlightStart,index+line.HighlightEnd));
                index+=line.Code.Length+1;
            }
        }
        int spans=0,pos=0;
        void AddTo(int end,Brush color){
            while(pos<end){
                int next=end;Brush bg=null;
                if(highlights.Count>0){
                    var range=highlights.Peek();
                    if(pos<range.Start)next=Math.Min(next,range.Start);
                    else{
                        next=Math.Min(next,range.End);bg=final?PlusBg:MinusBg;
                        if(next==range.End)highlights.Dequeue();
                    }
                }
                p.Inlines.Add(new Run(text.Substring(pos,next-pos)){Foreground=color,Background=bg});
                spans++;pos=next;
            }
        }
        if(!log){
            bool head=false;
            foreach(Match m in Token.Matches(text)){
                if(spans>=20000)break;
                string v=m.Value;
                Brush color;
                if(m.Groups["comment"].Success)color=Comment;
                else if(m.Groups["brace"].Success){color=Braces;head=v=="{"||v=="(";}
                else{
                    color=m.Groups["str"].Success?StringToken:
                        v=="define"||v=="include"?Directive:Numeric.IsMatch(v)?Number:head?Keyword:Normal;
                    head=false;
                }
                if(color==Normal)continue;
                AddTo(m.Index,Normal);
                AddTo(m.Index+m.Length,color);
            }
        }
        AddTo(text.Length,Normal);
        var doc=new FlowDocument(p){PagePadding=new Thickness(8,LineGutter.Top,8,LineGutter.Top),
            FontFamily=Editor.FontFamily,FontSize=Editor.FontSize,Foreground=Normal};
        doc.PageWidth=Math.Min(1000000,Math.Max(320,lines.Max(LineWidth)+32));
        Editor.Document=doc;
        Editor.ScrollToHome();
    }
    static double LineWidth(string line){
        double width=0;
        foreach(char c in line)width+=c=='\t'?64:c>127?16:8;
        return width;
    }
}
}
