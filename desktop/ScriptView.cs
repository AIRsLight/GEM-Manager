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
sealed class ScriptView : RichTextBox {
    static readonly Regex Token=new Regex(
        @"(?<comment>;[^\r\n]*)|(?<str>""(?:\\.|[^""\\\r\n])*"")|(?<brace>[{}()])|(?<word>[\w./%+!-]+)",
        RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex Numeric=new Regex(@"^[+-]?(?:\d+\.?\d*|\.\d+)%?$");
    static Brush Ink(string hex){var b=ColorBrush(hex);b.Freeze();return b;}
    static readonly Brush Normal=Ink("#DDE7F4"), Comment=Ink("#8498AB"), Keyword=Ink("#87C9FF"),
        StringToken=Ink("#EABC85"), Number=Ink("#B6D89B"), Braces=Ink("#AE9BED"), Directive=Ink("#F29FCA"),
        Minus=Ink("#FFAAA3"),Plus=Ink("#77E6BC"),MinusBg=Ink("#452935"),PlusBg=Ink("#143A34"),HeaderBg=Ink("#203452");
    public ScriptView(){
        IsReadOnly=true;IsUndoEnabled=false;IsDocumentEnabled=false;
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");FontSize=14;
        Background=Ink("#101721");Foreground=Normal;BorderBrush=Ink("#354459");
        SelectionBrush=Ink("#4879AE");SelectionOpacity=.6;
        HorizontalScrollBarVisibility=VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
    }
    public void Display(string text,int mode){
        text=text.Replace("\r\n","\n").Replace('\r','\n');
        var p=new Paragraph{Margin=new Thickness(0),LineHeight=20};
        int spans=0;
        void Add(string value,Brush color,Brush bg=null){
            if(value.Length==0)return;
            var run=new Run(value){Foreground=color};
            if(bg!=null)run.Background=bg;
            p.Inlines.Add(run);spans++;
        }
        if(mode==0){
            int start=0;
            while(start<text.Length){
                int end=text.IndexOf('\n',start);
                if(end<0)end=text.Length;
                string line=text.Substring(start,end-start);
                if(line.StartsWith("+",StringComparison.Ordinal))Add(line,Plus,PlusBg);
                else if(line.StartsWith("-",StringComparison.Ordinal))Add(line,Minus,MinusBg);
                else if(line.StartsWith("@@",StringComparison.Ordinal))Add(line,Keyword,HeaderBg);
                else Add(line,Normal);
                if(end<text.Length)p.Inlines.Add(new LineBreak());
                start=end+1;
            }
        }else if(mode==3)Add(text,Normal);
        else{
            bool head=false;int pos=0;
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
                if(m.Index>pos)Add(text.Substring(pos,m.Index-pos),Normal);
                Add(v,color);
                pos=m.Index+m.Length;
            }
            if(pos<text.Length)Add(text.Substring(pos),Normal);
        }
        var doc=new FlowDocument(p){PagePadding=new Thickness(14,10,14,10),FontFamily=FontFamily,FontSize=FontSize,Foreground=Normal};
        doc.PageWidth=Math.Min(30000,Math.Max(680,text.Split('\n').Max(s=>s.Length+3*s.Count(c=>c=='\t'))*9.0+46));
        Document=doc;
        ScrollToHome();
    }
}
}
