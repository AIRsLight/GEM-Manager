using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using static GEM.Texts;

namespace GEM {
partial class Main {
    readonly Stopwatch launchGrace=new Stopwatch();
    readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    bool reviewReady,probing;
    string running="checking";
    int processRevision;

    static string Probe(){
        try{return Profile.RunningProcess();}
        catch(Exception ex) when(ex is InvalidOperationException||ex is System.ComponentModel.Win32Exception||
            ex is UnauthorizedAccessException||ex is NotSupportedException){return "unknown";}
    }
    void WatchProcesses(){
        foreach(string key in new[]{"Play","Apply","ApplyConfirm"})ToolTipService.SetShowOnDisabled(B(key),true);
        poll.Tick+=(s,e)=>RefreshProcesses();
        Win.Loaded+=(s,e)=>{poll.Start();RefreshProcesses();};
        Win.Activated+=(s,e)=>RefreshProcesses();
        Win.Closed+=(s,e)=>{poll.Stop();processRevision++;};
    }
    async void RefreshProcesses(){
        if(probing||!Win.IsLoaded)return;
        int id=processRevision;
        probing=true;
        try{
            string state=await Task.Run(Probe);
            if(id==processRevision&&(running!=state||launchGrace.IsRunning)){
                running=state;
                UpdateLaunch();
            }
            TryPendingUninstall();
        }finally{probing=false;}
    }
    // Recheck synchronously before a profile operation.
    // Profile.Save and Review.Apply also check immediately before writing.
    bool CheckLaunch(){
        processRevision++;
        running=Probe();
        UpdateLaunch();
        return running==null&&!launchGrace.IsRunning;
    }
    void UpdateLaunch(){
        if(running!=null||launchGrace.Elapsed>=TimeSpan.FromSeconds(30))launchGrace.Reset();
        string status=null;
        switch(running){
            case "checking":status=T("检测中…","Checking…");break;
            case "unknown":status=T("无法检测进程","Status unavailable");break;
            case "call_to_arms":status=T("游戏运行中","Game running");break;
            case "call_to_arms_ed":status=T("编辑器运行中","Editor running");break;
            case "call_to_arms_server":status=T("服务器运行中","Server running");break;
        }
        if(launchGrace.IsRunning)status=T("正在启动…","Launching…");
        string tip=status==null?null:running==null||running=="checking"||running=="unknown"?status:
            T("请关闭游戏、编辑器和服务器，管理器将自动重新检测。","Close the game, editor and server. The manager will recheck automatically.")+"\n"+running+".exe";
        B("Play").Content=status??T("▶   启动游戏","▶   Launch game");
        B("Apply").Content=pendingUninstall?T("待卸载补丁","Uninstall pending"):
            appliedPatch!=null?T("卸载补丁","Uninstall patch"):T("应用到游戏","Apply to game");
        B("Apply").IsEnabled=(appliedPatch!=null||reviewReady)&&!pendingUninstall&&status==null;
        B("Play").IsEnabled=reviewReady&&!StalePatch&&status==null;
        B("ApplyConfirm").IsEnabled=status==null;
        B("Play").ToolTip=B("Apply").ToolTip=B("ApplyConfirm").ToolTip=tip;
        if(pendingUninstall)B("Apply").ToolTip=T("等待游戏、编辑器和服务器退出后自动卸载。","The patch will be uninstalled when the game, editor and server exit.");
    }
}
}
