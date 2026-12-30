using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace GEM {
partial class Main {
    public async Task DiffTests(string folder){
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        void Log(string message)=>File.AppendAllText(Path.Combine(folder,"test.log"),message+"\n");
        CheckDiff(Check);
        var large=await Task.Run(()=>{
            byte[] Bytes(string[] rows)=>Files.Bytes(string.Join("\n",rows));
            void Validate(ScriptDiff diff,string[] x,string[] y){
                int a=0,b=0,removed=0,added=0;
                Check(diff.Current.Count==diff.Reference.Count,"different heights");
                for(int i=0;i<diff.Current.Count;i++){
                    var l=diff.Current[i];var r=diff.Reference[i];
                    if(l.Number!=0)Check(l.Number==a+1&&l.Code==x[a++],"left line");
                    if(r.Number!=0)Check(r.Number==b+1&&r.Code==y[b++],"right line");
                    Check(l.Changed==r.Changed&&(l.Changed||l.Code==r.Code),"false match");
                    if(l.Changed&&l.Number!=0)added++;
                    if(r.Changed&&r.Number!=0)removed++;
                }
                Check(a==x.Length&&b==y.Length&&removed==diff.Removed&&added==diff.Added,"lost lines");
            }
            var random=new Random(732);
            string[] Sample()=>Enumerable.Range(0,random.Next(46)).Select(_=>random.Next(6).ToString()).ToArray();
            for(int round=0;round<3000;round++){
                var x=Sample();var y=Sample();
                var diff=new ScriptDiff(Bytes(x),Bytes(y));
                Validate(diff,x,y);
                // Small independent reference for minimum insertion/deletion counts.
                var cost=new int[x.Length+1,y.Length+1];
                for(int i=0;i<=x.Length;i++)for(int j=0;j<=y.Length;j++)
                    cost[i,j]=i==0||j==0?i+j:x[i-1]==y[j-1]?cost[i-1,j-1]:1+Math.Min(cost[i-1,j],cost[i,j-1]);
                Check(!diff.Grouped&&diff.Added+diff.Removed==cost[x.Length,y.Length],"nonminimal small diff "+round);
            }
            Log("3,000 randomized pairs: minimal edits, exact lines and numbering OK");
            var left=Enumerable.Range(1,50000).Select(i=>"{item "+i+"}").ToArray();
            var right=left.ToArray();
            right[0]="{item first}";right[right.Length-1]="{item last}";
            var before=Bytes(left);var after=Bytes(right);
            long memory=GC.GetTotalMemory(true);
            var watch=Stopwatch.StartNew();
            var sparse=new ScriptDiff(before,after);
            watch.Stop();
            long live=GC.GetTotalMemory(true)-memory;
            Log($"50,000 rows, {before.Length} B/side, first + last: {watch.ElapsedMilliseconds} ms; live managed delta {live:N0} B");
            Validate(sparse,left,right);
            Check(sparse.Changes.SequenceEqual(new[]{0,49999})&&sparse.Added==2&&sparse.Removed==2&&!sparse.Grouped,"sparse diff");
            var repeated=Enumerable.Repeat("}",10000).ToArray();
            var rows=repeated.ToArray();rows[0]="a";rows[9999]="z";
            var repeats=new ScriptDiff(Bytes(repeated),Bytes(rows));
            Validate(repeats,repeated,rows);
            Check(repeats.Added==2&&!repeats.Grouped,"repeated lines");
            var rewrite=Enumerable.Range(0,9000).Select(i=>"new"+i).ToArray();
            var dense=new ScriptDiff(Bytes(repeated),Bytes(rewrite));
            Validate(dense,repeated,rewrite);
            Check(dense.Grouped&&dense.Added==10000&&dense.Removed==9000,"bounded rewrite");
            try{new ScriptDiff(before,after,new CancellationToken(true));throw new Exception("cancellation");}
            catch(OperationCanceledException){}
            Log("Repeated lines, full rewrite and cancellation OK");
            return sparse;
        });
        var view=new ScriptView();
        var dialog=Dialog("Script diff",1160,720);
        dialog.ShowInTaskbar=false;dialog.ShowActivated=false;
        dialog.Content=view;
        dialog.Show();
        try{
            var watch=Stopwatch.StartNew();
            view.Compare(large,"Mod","Base");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dialog.UpdateLayout();
            var a=view.CurrentEditor;var b=view.ReferenceEditor;
            Log($"First viewport incl. WPF layout: {watch.ElapsedMilliseconds} ms; rendered rows {a.CachedRows}");
            Check(a.CachedRows>0&&a.CachedRows<100&&a.ExtentHeight>999999,"bounded initial viewport");
            void Aligned(double offset){
                dialog.UpdateLayout();
                Check(Math.Abs(a.VerticalOffset-b.VerticalOffset)<.1&&Math.Abs(a.VerticalOffset-offset)<.1,"scroll sync "+offset);
            }
            for(int i=375;i<395;i++){
                double offset=i*LineGutter.Pitch+3;
                (i%2==0?a:b).ScrollToVerticalOffset(offset);
                Aligned(offset);
                Check(a.FirstVisible==i-1&&a.Code(i)=="{item "+(i+1)+"}","continuous scrolling across old boundary");
            }
            view.Move(1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Aligned(a.ExtentHeight-a.ViewportHeight);
            Check(a.FirstVisible>49000&&a.CachedRows<120&&b.CachedRows<120,"bounded last change");
            Check(a.Code(49999)=="{item 50000}"&&b.Code(49999)=="{item last}","end content");
            var bmp=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(view);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var f=File.Create(Path.Combine(folder,"large-diff.png")))enc.Save(f);
            view.Move(-1);
            Aligned(0);
            var script=string.Join("\n",large.Current.Select(line=>line.Code));
            a.SelectAll();
            Check(a.SelectedText().Replace("\r\n","\n")==script,"entire diff column copied");
            view.Display(script,1);
            dialog.UpdateLayout();
            a.ScrollToVerticalOffset(a.ExtentHeight);
            Check(a.FirstVisible>49000&&a.Code(49999)=="{item 50000}","untruncated raw preview");
            view.Display(script,1,marked:49000);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dialog.UpdateLayout();
            double position=48999*LineGutter.Pitch-a.VerticalOffset;
            Check(view.MarkedLine==49000&&a.Code(48999)=="{item 49000}"&&position>=0&&position<a.ViewportHeight,"definition in view");
            a.SelectAll();
            a.ScrollToVerticalOffset(0);
            Check(a.SelectedText().Replace("\r\n","\n")==script&&a.Marked==49000,"full selection and marker survive scroll");
            view.Display(new string('\t',60)+"{item 终点}",1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(a.ScrollableWidth>0&&a.Highlighted,"wide tabbed row");
            view.Display("short",1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(a.ScrollableWidth==0&&a.VerticalOffset==0&&!a.Highlighted,"short replacement resets viewport");
            Log("Continuous scrolling, sync, definition jumps and whole-file copy OK");
        }finally{dialog.Close();}
        Log("OK");
    }
}
}
