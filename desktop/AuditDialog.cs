
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    readonly SemaphoreSlim scanGate=new SemaphoreSlim(1,1);
    CancellationTokenSource pending;
    CancellationTokenSource comparing;
    CancellationTokenSource checkingRules;
    List<Finding> ruleFindings=new List<Finding>(),scriptFindings=new List<Finding>();
    Dependencies deps=new Dependencies();
    List<Finding> checks=new List<Finding>();
    ILookup<string,Finding> byMod=Enumerable.Empty<Finding>().ToLookup(x=>x.ModId);
    bool scanning;
    string progressText="",failure="";
    int previousKind;
    ListBox Findings=>Get<ListBox>("Findings");
    bool ShowingIssues=>C("Kind").SelectedIndex>=5;

    void CancelChecks(){
        checkingRules?.Cancel();
        checkingRules=null;
        comparing?.Cancel();
        comparing=null;
        pending?.Cancel();
        pending=null;
    }
    void BeginChecks(){
        CancelChecks();
        scanning=ids.Count>0;
        failure="";
        progressText=scanning?T("正在检查本地前置…","Checking local requirements…"):T("未启用模组","No enabled mods");
        checks.Clear();ruleFindings.Clear();scriptFindings.Clear();
        byMod=checks.ToLookup(x=>x.ModId);deps=new Dependencies();
        B("FixOrder").Visibility=Visibility.Collapsed;
        B("Checks").IsEnabled=scanning;
        SetCheckStatus();
    }
    async void CheckCompatibility(Review snapshot,int request){
        if(request!=serial||snapshot==null)return;
        string folder=game;
        using var job=new CancellationTokenSource();
        checkingRules=job;
        try{
            var items=await Task.Run(()=>Compatibility.Check(folder,snapshot,job.Token),job.Token);
            if(request!=serial||job.IsCancellationRequested)return;
            ruleFindings=items;
        }catch(OperationCanceledException) when(job.IsCancellationRequested){}
        catch(Exception ex){
            if(request!=serial||job.IsCancellationRequested)return;
            LogFailure("Rule checks",ex);
            ruleFindings=new List<Finding>{new Finding{Group="GEM",Level=Severity.Warning,Message=ex.Message}};
        }
        finally{
            if(checkingRules==job){
                checkingRules=null;
                if(request==serial&&(ruleFindings.Count>0||!scanning))PublishChecks();
            }
        }
    }
    async void StartChecks(Review snapshot,Mod[] active,int request,bool fallback=false){
        if(request!=serial||active.Length==0)return;
        string folder=game;
        var job=new CancellationTokenSource();
        pending=job;
        var token=job.Token;
        progressText=T("等待后台检查…","Queued for background scan…");
        SetCheckStatus();
        var progress=new Progress<string>(s=>{
            if(request!=serial||pending!=job||!scanning)return;
            progressText=s;SetCheckStatus();
        });
        try{
            await Task.Delay(150,token);
            await scanGate.WaitAsync(token);
            (List<Finding> items,int count,int inherited) report;
            try{
                report=await Task.Run(()=>{
                    token.ThrowIfCancellationRequested();
                    var scan=new Audit();
                    if(snapshot==null)throw Failure(msg=>new InvalidOperationException(msg),"没有可审查的文件列表。","No reviewable file list.");
                    if(fallback)scan.Items.Add(new Finding{Level=Severity.Error,Group="GEM",Message=T("合并审查失败，仅检查原生顺序。","Merge review failed. Checked native order only.")});
                    var throttle=System.Diagnostics.Stopwatch.StartNew();
                    scan.Run(folder,snapshot,token,s=>{
                        if(throttle.ElapsedMilliseconds<150)return;
                        throttle.Restart();
                        ((IProgress<string>)progress).Report(s);
                    });
                    return (scan.Items,scan.Scanned,scan.Inherited);
                },token);
            }finally{scanGate.Release();}
            token.ThrowIfCancellationRequested();
            if(request!=serial)return;
            progressText=T("已检查 ","Checked ")+report.count+T(" 份最终文件，已过滤原版提示 "," final files. Base hints suppressed: ")+report.inherited;
            scanning=false;
            PublishChecks(report.items);
            Record("Static checks",$"Checked {report.count} final files · Suppressed {report.inherited} base hints · "+
                string.Join(", ",checks.GroupBy(f=>f.Level).Select(g=>g.Key+": "+g.Count())),
                checks.Any(f=>f.Level==Severity.Error)?Severity.Warning:Severity.Hint,
                string.Join("\n",checks.Where(f=>f.Level==Severity.Error).Take(12).Select(f=>$"{f.ModId} {f.Path}:{f.Line}")));
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){
            if(request!=serial||token.IsCancellationRequested)return;
            scanning=false;
            failure=T("静态检查未完成","Incomplete scan");
            LogFailure("Static checks",ex);
            progressText=ex.Message;
            PublishChecks(new List<Finding>{new Finding{Group="GEM",Level=Severity.Warning,Message=failure+" · "+ex.Message}});
        }finally{
            if(pending==job)pending=null;
            job.Dispose();
        }
    }
    IEnumerable<string> Owners(Finding f){
        if(f.RelatedMods!=null){foreach(string id in f.RelatedMods)yield return id;yield break;}
        if(f.ModId!=null){yield return f.ModId;yield break;}
        if(f.Origin!=null&&result!=null&&result.Paths.TryGetValue(f.Origin,out var file)&&file.Merged)
            foreach(var i in file.AllSources)yield return result.Mods[i].Id;
    }
    void PublishChecks(List<Finding> items=null){
        if(items!=null)scriptFindings=items;
        checks=deps.Items.Concat(ruleFindings).Concat(scriptFindings).OrderBy(f=>f.Level)
            .ThenBy(f=>f.Short==null?1:0).ThenBy(f=>f.Path,StringComparer.Ordinal).ThenBy(f=>f.Line).ToList();
        byMod=checks.SelectMany(f=>Owners(f).Select(id=>(id,f))).ToLookup(p=>p.id,p=>p.f);
        B("FixOrder").Visibility=deps.Sorted==null?Visibility.Collapsed:Visibility.Visible;
        foreach(Row entry in order.Items)UpdateRow(entry);
        SetCheckStatus();
        if(ShowingIssues)ShowReport();
    }
    sealed class CheckLabel : TextBlock {
        public CheckLabel(){TextTrimming=TextTrimming.CharacterEllipsis;Foreground=ColorBrush(Dim);}
        public void Add(string text,string tone){
            if(Inlines.Count>0)Inlines.Add(new System.Windows.Documents.Run("  ·  "){Foreground=ColorBrush(Dim)});
            Inlines.Add(new System.Windows.Documents.Run(text){Foreground=ColorBrush(tone)});
        }
        public void AddCounts(IEnumerable<Finding> results){
            foreach(var part in CountParts(results))Add(part.text,part.tone);
        }
    }
    static IEnumerable<(string text,string tone)> CountParts(IEnumerable<Finding> results){
        var counts=new int[4];
        foreach(var f in results)counts[(int)f.Level]++;
        if(counts[0]>0)yield return (counts[0]+" "+T("错误","errors"),Red);
        if(counts[1]>0)yield return (counts[1]+" "+T("警告","warnings"),Yellow);
        if(counts[2]>0)yield return (counts[2]+" "+T("提示","hints"),Blue);
    }
    static string Counts(IEnumerable<Finding> results)=>string.Join("  ·  ",CountParts(results).Select(p=>p.text));
    IEnumerable<Finding> IssuesFor(string id){
        if(id==null||id!=appliedPatch)return byMod[id??""];
        return checks.Where(f=>f.Patch!=null||f.Origin!=null&&result?.Patch.ContainsKey(f.Origin)==true);
    }
    void UpdateRow(Row entry){
        var issues=IssuesFor(entry.Id);
        var label=new CheckLabel();
        var version=issues.FirstOrDefault(f=>f.IsVersion);
        if(version!=null)label.Add(version.Short+" "+entry.Item.Compatibility.Range,version.Tone);
        var req=issues.FirstOrDefault(f=>f.Short!=null&&!f.IsVersion);
        if(req!=null)label.Add(req.Short,req.Tone);
        label.AddCounts(issues.Where(f=>f.Short==null));
        if(scanning||checkingRules!=null)label.Add(T("检查中…","Scanning…"),Dim);
        else if(failure!="")label.Add(failure,Yellow);
        else if(entry.Item.Issue!=""||result==null||!entry.IsPatch&&result.Unchecked.Contains(ids.IndexOf(entry.Id)))label.Add(T("未完整检查","Incomplete"),Yellow);
        else if(label.Inlines.Count==0)label.Add(T("未发现问题","No issues found"),Green);
        string tip=InlineText(label)+"\n"+T("点击查看此模组的检查结果","Click to view this mod’s diagnostics");
        foreach(var f in issues.Take(3))tip+="\n"+f.Location+"  "+f.Message;
        entry.Diagnostics(label,tip);
    }
    void SetCheckStatus(){
        var button=B("Checks");
        var label=new CheckLabel();
        if(scanning&&ruleFindings.Count!=0){
            label.AddCounts(checks);
            label.Add(T("检查中…","Scanning…"),Dim);
        }
        else if(scanning||ids.Count==0)label.Add(progressText,Dim);
        else if(checkingRules!=null)label.Add(T("检查兼容性…","Checking compatibility…"),Dim);
        else if(failure!="")label.Add(failure,Yellow);
        else label.AddCounts(checks);
        if(label.Inlines.Count==0)label.Add(T("未发现问题","No issues found"),Green);
        label.Inlines.InsertBefore(label.Inlines.FirstInline,new System.Windows.Documents.Run(T("检查结果   ›   ","Diagnostics   ›   ")){Foreground=ColorBrush(Dim)});
        button.Content=label;
        button.ToolTip=InlineText(label)+"\n"+progressText+"\n"+T("版本和前置仅按本地声明检查。静态引用提示不代表实际故障。","Version and dependency checks use local declarations only. Static findings may be false positives.");
    }
    void FixOrder(){
        var sorted=deps.Sorted;
        if(sorted==null||busy)return;
        var summary=string.Join("\n",sorted.Select((id,i)=>(i+1)+". "+mods[id].Name).Take(22));
        if(sorted.Count>22)summary+="\n…";
        if(!Confirm(T("根据本地声明调整排序草稿？不会启用其他模组。","Reorder the draft by local declarations? No other mods will be enabled.")+"\n\n"+summary))return;
        ids=sorted.ToList();DraftChanged(Selected(order));
    }
    void ShowFindings(bool selected){
        queryDelay.Stop();locked=true;
        K("Linked").IsChecked=selected;
        X("Query").Clear();queryDelay.Stop();
        C("Kind").SelectedIndex=5;
        locked=false;Tree();
    }
    void ShowReport(){
        var previous=Findings.SelectedItem as Finding;
        var candidates=K("Linked").IsChecked==true?IssuesFor(Selected(order)):checks.AsEnumerable();
        int kind=C("Kind").SelectedIndex;
        if(kind==10)candidates=ids.Where(id=>K("Linked").IsChecked!=true||id==Selected(order)).Select(id=>mods[id])
            .Where(m=>m.Compatibility!=null).Select(m=>m.Compatibility.Report(m)).OrderBy(f=>f.Level);
        C("Kind").ToolTip=T("版本范围、前置、语法和最终资源引用。选择记录查看明细。","Game versions, prerequisites, syntax and references. Select a row for details.");
        string q=X("Query").Text.Trim();
        var visible=candidates.Where(f=>(kind==5||kind==10||kind==6&&f.Short!=null&&!f.IsVersion||kind>=7&&kind<=9&&(int)f.Level==kind-7)
            &&(q.Length==0||f.Summary.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
        L("ReviewTitle").Text=T("检查结果","Diagnostics")+"   "+visible.Count;
        Findings.ItemsSource=visible;
        Findings.SelectedIndex=visible.Count==0?-1:previous!=null&&visible.Contains(previous)?visible.IndexOf(previous):0;
        FindingSelection();
    }
    void FindingSelection(){
        var f=Findings.SelectedItem as Finding;
        var sourceLine=f?.HasSource==true;
        bool macro=f!=null&&(f.Group==T("宏冲突","Macro conflict")||MissionMerge.IsMi(f.Path));
        B("Details").Content=f?.Sites!=null?T($"跳转到定义（{f.Sites.Count}）",$"Go to definition ({f.Sites.Count})"):
            macro?T("查看脚本","View script"):T("查看对应行","View line");
        B("Details").IsEnabled=sourceLine||macro;
        L("FileName").Text=f?.Location??(scanning?T("后台检查中…","Scanning…"):T("没有匹配的记录","No matching results"));
        var detail=f?.Message??(failure!=""?failure:T("仅按本地 mod.info 声明检查依赖。","Only local mod.info requirements are used."));
        L("Providers").Text=detail;
        L("Providers").ToolTip=f?.Summary??detail;
    }
    void OpenFinding(){
        if(!(Findings.SelectedItem is Finding f))return;
        if(f.Sites!=null){OpenSites(f);return;}
        if((f.Group==T("宏冲突","Macro conflict")||MissionMerge.IsMi(f.Path))&&result!=null&&result.Paths.TryGetValue(f.Path,out var entry)){
            ReviewScript(entry);return;
        }
        if(!f.HasSource)return;
        var dlg=Dialog(f.Location,940,660);
        var panel=new DockPanel{Margin=new Thickness(16),Background=Win.Background};dlg.Content=panel;
        var head=Caption(f.Summary);head.Foreground=ColorBrush(f.Tone);Docked(panel,head);
        var preview=new ScriptView();panel.Children.Add(preview);
        dlg.Loaded+=async(s,e)=>{
            try{
                int from=Math.Max(0,f.Line-9);
                var src=await Task.Run(()=>{
                    var lines=Encoding.UTF8.GetString(f.Patch??f.Source.Read()).Replace("\r\n","\n").Replace('\r','\n').Split('\n');
                    return string.Join("\n",lines.Skip(from).Take(45).Select(line=>line.Length>1500?line.Substring(0,1500)+"…":line));
                });
                if(dlg.IsVisible)preview.Display(src,1,from+1,f.Line);
            }catch(Exception ex){if(dlg.IsVisible)preview.Display(ex.Message,3);}
        };
        dlg.ShowDialog();
    }
    void OpenSites(Finding f){
        var sites=f.Sites;
        var snapshot=result;
        var dlg=Dialog(f.Title,1120,760);
        var panel=new DockPanel{Margin=new Thickness(16),Background=Win.Background};dlg.Content=panel;
        var head=Caption(f.Message);head.Foreground=ColorBrush(f.Tone);head.MaxHeight=66;head.ToolTip=f.Summary;Docked(panel,head);
        var nav=new DockPanel{Margin=new Thickness(0,4,0,10)};Docked(panel,nav);
        var compare=new Button{Content=T("对比文件","Compare files"),Margin=new Thickness(8,0,0,0)};
        Docked(nav,compare,Dock.Right);
        var next=new Button{Name="NextSite",Content=T("下一处","Next"),Margin=new Thickness(6,0,0,0)};
        var prev=new Button{Name="PreviousSite",Content=T("上一处","Previous"),Margin=new Thickness(8,0,0,0)};
        Docked(nav,next,Dock.Right);Docked(nav,prev,Dock.Right);
        var count=Caption("");Docked(nav,count,Dock.Left);
        var select=new ComboBox{Name="DefinitionSites",ItemsSource=sites,MinWidth=0};
        nav.Children.Add(select);
        var preview=new ScriptView();panel.Children.Add(preview);
        int request=0;
        next.IsEnabled=prev.IsEnabled=sites.Count>1;
        next.Click+=(s,e)=>select.SelectedIndex=(select.SelectedIndex+1)%sites.Count;
        prev.Click+=(s,e)=>select.SelectedIndex=(select.SelectedIndex+sites.Count-1)%sites.Count;
        compare.Click+=(s,e)=>{
            if(select.SelectedItem is FindingSite site&&snapshot!=null&&snapshot.Paths.TryGetValue(site.Path,out var entry)){
                int index=entry.Providers.Where(i=>snapshot.Layers[i][site.Path]==site.Source).DefaultIfEmpty(-1).First();
                ScriptDialog(dlg,snapshot,entry,index);
            }
        };
        select.SelectionChanged+=async(s,e)=>{
            if(!(select.SelectedItem is FindingSite site))return;
            int id=++request;
            count.Text=(select.SelectedIndex+1)+" / "+sites.Count;
            select.ToolTip=site.ToString();
            dlg.Title=site.Path+":"+site.Line+"  ·  "+f.Group;
            compare.IsEnabled=snapshot!=null&&snapshot.Paths.ContainsKey(site.Path);
            preview.Display(T("正在定位…","Locating…"),3);
            try{
                var text=await Task.Run(()=>Preview(site.Patch??site.Source.Read()));
                if(dlg.IsVisible&&id==request)preview.Display(text,1,marked:site.Line);
            }catch(Exception ex){if(dlg.IsVisible&&id==request)preview.Display(ex.Message,3);}
        };
        dlg.Loaded+=(s,e)=>select.SelectedIndex=0;
        dlg.ShowDialog();
    }
}
}
