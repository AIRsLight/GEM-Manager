using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static GEM.View;

namespace GEM {
// The gutter and row tint sit behind the editor, outside the selectable document.
sealed class LineGutter : FrameworkElement {
    static readonly Typeface Face=new Typeface("Consolas");
    static readonly Brush Muted=ColorBrush("#7D91A9"),Gutter=ColorBrush("#151F2B"),Divider=ColorBrush("#2C3A4D"),
        Removed=ColorBrush("#FF9894"),Added=ColorBrush("#67DEAB"),TargetInk=ColorBrush("#F8C269"),
        Red=ColorBrush("#342128"),Green=ColorBrush("#12302A"),Amber=ColorBrush("#3B3124"),Gap=ColorBrush("#1B2430");
    public const double Pitch=20,Top=8;
    public double Offset,WidthOfNumbers;
    public int First,Count,Marked;
    public bool IsCurrent;
    public List<ScriptDiff.Line> Rows;
    public LineGutter(){ClipToBounds=true;IsHitTestVisible=false;}
    protected override void OnRender(DrawingContext dc){
        double w=WidthOfNumbers;
        if(w<=0)return;
        dc.DrawRectangle(Gutter,null,new Rect(0,0,w,ActualHeight));
        dc.DrawRectangle(Divider,null,new Rect(w-1,0,1,ActualHeight));
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Draw(string label,double right,double y,Brush brush){
            var text=new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Face,13,brush,dpi);
            dc.DrawText(text,new Point(right-text.Width,y+(Pitch-text.Height)/2));
        }
        for(int i=Math.Max(0,(int)((Offset-Top)/Pitch));i<Count;i++){
            double y=Top+i*Pitch-Offset;
            if(y>=ActualHeight)break;
            int n=Rows==null?First+i:Rows[i].Number;
            bool changed=Rows==null?n==Marked:Rows[i].Changed;
            Brush ink=Muted;
            if(changed){
                ink=Rows==null?TargetInk:IsCurrent?Added:Removed;
                dc.DrawRectangle(n==0?Gap:Rows==null?Amber:IsCurrent?Green:Red,null,new Rect(0,y,ActualWidth,Pitch));
                if(n==0)continue;
                dc.DrawRectangle(ink,null,new Rect(0,y,2,Pitch));
                Draw(Rows==null?"›":IsCurrent?"+":"−",w-7,y,ink);
            }
            Draw(n.ToString(),w-(Rows!=null||Marked>0?23:10),y,ink);
        }
    }
}
}
