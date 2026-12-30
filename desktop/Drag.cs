using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static GEM.View;
using static GEM.Texts;

namespace GEM {
partial class Main {
    ListBox source;
    ListBoxItem held;
    Row row;
    Point origin;
    Point lastPoint;
    int gap;
    bool moving,diagnosticClick;
    readonly DispatcherTimer scroll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
    int direction;
    void AttachDrag(ListBox list){
        if(list==left)scroll.Tick+=(s,e)=>{
            if(!moving)return;
            var sv=Child<ScrollViewer>(order);
            if(sv==null)return;
            sv.ScrollToVerticalOffset(sv.VerticalOffset+direction*16);
            sv.UpdateLayout();
            UpdateDrag(lastPoint);
        };
        list.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(busy||source!=null)return;
            if(Parent<Button>(e.OriginalSource as DependencyObject)?.Name=="ModOptions")return;
            var item=Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            if(item==null)return;
            diagnosticClick=list==order&&(Parent<TextBlock>(e.OriginalSource as DependencyObject)?.Tag as string)=="diagnostics";
            list.SelectedItem=item.DataContext;
            item.Focus();
            e.Handled=true;
            if(e.ClickCount>=2){if(diagnosticClick)ShowFindings(true);else Inspect(list);return;}
            if(item.DataContext is Row selected&&selected.IsPatch){
                if(diagnosticClick)ShowFindings(true);
                return;
            }
            source=list;held=item;row=(Row)item.DataContext;
            origin=e.GetPosition(Get<Grid>("Root"));
            if(!list.CaptureMouse())CancelDrag();
        };
        list.PreviewMouseMove+=(s,e)=>{
            if(list!=source)return;
            if(e.LeftButton!=MouseButtonState.Pressed){CancelDrag();return;}
            var point=e.GetPosition(Get<Grid>("Root"));
            if(!moving&&(point-origin).Length<Math.Max(6,SystemParameters.MinimumHorizontalDragDistance))return;
            UpdateDrag(point);e.Handled=true;
        };
        list.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(list!=source)return;
            e.Handled=true;
            if(moving)UpdateDrag(e.GetPosition(Get<Grid>("Root")));
            var key=row.Id;
            int target=moving?gap:-2;
            bool inspect=!moving&&diagnosticClick;
            CancelDrag();
            if(inspect){ShowFindings(true);return;}
            if(target!=-2){
                Drop(key,target);
                if(target>=0&&order.SelectedItem!=null){
                    order.UpdateLayout();
                    if(order.ItemContainerGenerator.ContainerFromItem(order.SelectedItem) is ListBoxItem landed)
                        landed.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(220)){FillBehavior=FillBehavior.Stop});
                }
            }
        };
        list.LostMouseCapture+=(s,e)=>{if(source==list&&!list.IsMouseCaptured)CancelDrag();};
        if(list==left)Win.Deactivated+=(s,e)=>CancelDrag();
    }
    static bool Inside(FrameworkElement el,Point pos)=>new Rect(el.RenderSize).Contains(pos);
    void UpdateDrag(Point pos){
        lastPoint=pos;
        Grid root=Get<Grid>("Root");
        Border ghost=Get<Border>("Ghost"),marker=Get<Border>("Insert");
        var p=root.TranslatePoint(pos,order);
        var back=source==order&&Inside(left,root.TranslatePoint(pos,left));
        bool over=Inside(order,p);
        if(!moving){
            moving=true;held.Opacity=.38;
            ghost.Visibility=Visibility.Visible;L("GhostName").Text=row.Name;
            ghost.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.25,.96,TimeSpan.FromMilliseconds(115)));
            var scale=new ScaleTransform(1,1);ghost.RenderTransform=scale;
            foreach(var prop in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})
                scale.BeginAnimation(prop,new DoubleAnimation(.93,1,TimeSpan.FromMilliseconds(145)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
        }
        Get<Border>("DisableHint").Visibility=back?Visibility.Visible:Visibility.Collapsed;
        marker.Visibility=over?Visibility.Visible:Visibility.Collapsed;
        direction=!over?0:p.Y<22?-1:p.Y>order.ActualHeight-22?1:0;
        if(direction==0||Child<ScrollViewer>(order)?.ScrollableHeight==0)scroll.Stop();
        else if(!scroll.IsEnabled)scroll.Start();
        gap=back?-1:-2;
        if(over){
            gap=ids.Count;double y=0;
            for(int i=0;i<ids.Count;i++){
                var node=order.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
                if(node==null)continue;
                double top=node.TranslatePoint(new Point(),order).Y;
                if(p.Y<top+node.ActualHeight/2){gap=i;y=top;break;}
                y=top+node.ActualHeight;
            }
            marker.Margin=new Thickness(0,Math.Max(0,Math.Min(order.ActualHeight-3,y-1)),0,0);
        }
        bool already=ids.Contains(row.Id);
        int place=gap-(already&&ids.IndexOf(row.Id)<gap?1:0)+1;
        L("GhostAction").Text=back?T("松开停用","Release to disable"):over?
            (already?T("移动至 ","Move to "):T("启用并插入 ","Enable at "))+"#"+place.ToString("00"):T("拖到目标列表  ·  Esc 取消","Drag to a list  ·  Esc cancels");
        L("GhostAction").Foreground=ghost.BorderBrush=ColorBrush(back?Yellow:over?Green:Dim);
        ghost.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double width=ghost.DesiredSize.Width,height=ghost.DesiredSize.Height;
        Canvas.SetLeft(ghost,Math.Max(0,Math.Min(root.ActualWidth-width-4,pos.X+14)));
        Canvas.SetTop(ghost,Math.Max(0,pos.Y+height+22>root.ActualHeight?pos.Y-height-15:pos.Y+16));
        Mouse.OverrideCursor=over||back?Cursors.Hand:Cursors.No;
    }
    void CancelDrag(){
        if(source==null)return;
        var src=source;source=null;
        scroll.Stop();
        if(held!=null)held.Opacity=1;
        foreach(string name in new[]{"Ghost","DisableHint","Insert"})Get<Border>(name).Visibility=Visibility.Collapsed;
        held=null;row=null;moving=false;gap=-2;Mouse.OverrideCursor=null;
        if(src.IsMouseCaptured)src.ReleaseMouseCapture();
    }
}
}
