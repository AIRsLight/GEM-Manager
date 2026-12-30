using System;
using System.Collections.Generic;
using System.Linq;
using static GEM.Texts;
namespace GEM {
enum Severity { Error, Warning, Hint, Ok }
sealed class FindingSite {
    public string Name,Owner,Path;
    public int Line;
    public Resource Source;
    public byte[] Patch;
    public override string ToString()=>Name+"  ·  "+Owner+"  ·  "+Path+":"+Line;
}
class Finding {
    public string Tone=>new[]{View.Red,View.Yellow,View.Blue,View.Green}[(int)Level];
    public Severity Level;
    public string Group,Owner,ModId,Path,Message,Short;
    public string[] RelatedMods;
    public bool IsVersion;
    public string Origin;
    public Resource Source;
    public byte[] Patch;
    public bool HasSource=>Source!=null||Patch!=null;
    public List<FindingSite> Sites;
    public void Link(FindingSite site){
        if(site.Line<=0||site.Source==null&&site.Patch==null)return;
        if(Sites==null){
            Sites=new List<FindingSite>();
            Path=site.Path;Line=site.Line;Source=site.Source;Patch=site.Patch;
        }
        Sites.Add(site);
    }
    public string Title=>Label+" · "+Group+" · "+Owner;
    public string Preview=>Short==null&&RelatedMods==null?Location:Message;
    public string Detail=>RelatedMods!=null?Location:Short==null?Message:"mod.info · "+Short;
    public int Line;
    public string Label=>new[]{T("错误","Error"),T("警告","Warning"),T("提示","Hint"),T("满足","OK")}[(int)Level];
    public string Location=>Path+(Line>0?":"+Line:"");
    public string Summary=>Label+" · "+Group+" · "+Owner+"   "+Location+"\n"+Message;
}
class Dependencies {
    public readonly List<Finding> Items=new List<Finding>();
    public List<string> Sorted;
    public static Dependencies Check(Mod[] active,Mod[] catalog){
        var report=new Dependencies();
        var edges=active.Select(m=>new List<int>()).ToArray();
        var group=T("前置","Prerequisite");
        void Note(Mod m,Severity level,string title,string message)=>report.Items.Add(new Finding{Level=level,Owner=m.Name,ModId=m.Id,Group=group,Path="mod.info",Message=message,Short=title});
        var aliases=new Dictionary<string,List<Mod>>(StringComparer.OrdinalIgnoreCase);
        foreach(var m in catalog.Where(m=>!m.Patch&&m.Issue!="missing")){
            foreach(string key in new[]{m.Id,m.Name,m.Id.Split('/')[1],m.Id.Replace("workshop/","mod_")}.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!aliases.TryGetValue(key,out var bucket))aliases.Add(key,bucket=new List<Mod>());
                bucket.Add(m);
            }
        }
        for(int i=0;i<active.Length;i++){
            var m=active[i];
            if(m.Compatibility?.Warn==true)report.Items.Add(m.Compatibility.Report(m));
            foreach(string key in m.Requires.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!aliases.TryGetValue(key,out var matches)){
                    Note(m,Severity.Error,T("缺少前置","Missing dependency"),T("未安装或未找到：","Not installed or not found: ")+key);
                    continue;
                }
                var enabled=matches.Where(x=>active.Any(a=>a.Id==x.Id)).ToArray();
                if(enabled.Length>1||enabled.Length==0&&matches.Count>1){
                    Note(m,Severity.Warning,T("前置重名","Ambiguous"),T("存在同名候选，请确认：","Ambiguous: ")+string.Join(", ",matches.Select(x=>x.Id)));
                    continue;
                }
                var other=enabled.FirstOrDefault()??matches.First();
                string target=other.Name+"  ·  "+other.Id;
                int j=Array.FindIndex(active,a=>a.Id==other.Id);
                if(other.Issue!="")Note(m,Severity.Error,T("前置不可用","Unavailable"),T("前置不可用：","Unavailable: ")+target);
                else if(j<0)Note(m,Severity.Warning,T("前置未启用","Disabled prerequisite"),T("已安装，未启用：","Installed but disabled: ")+target);
                else{
                    if(!edges[i].Contains(j))edges[i].Add(j);
                    Note(m,j>=i?Severity.Warning:Severity.Ok,j>=i?T("前置顺序错误","Wrong order"):T("前置已满足","Dependencies OK"),
                        (j>=i?T("须排在本模组之前：","Must load earlier: "):T("已启用：","Enabled: "))+target);
                }
            }
        }
        var state=new byte[active.Length];var stack=new List<int>();var sorted=new List<string>();bool loop=false;
        void Visit(int i){
            if(state[i]==2)return;
            if(state[i]==1){
                loop=true;
                var cycle=stack.SkipWhile(j=>j!=i).ToArray();
                var message=string.Join(" → ",cycle.Concat(new[]{i}).Select(j=>active[j].Name));
                foreach(int j in cycle)Note(active[j],Severity.Error,T("循环依赖","Dependency cycle"),message);return;
            }
            state[i]=1;stack.Add(i);
            foreach(int j in edges[i].OrderBy(k=>k))Visit(j);
            stack.RemoveAt(stack.Count-1);state[i]=2;sorted.Add(active[i].Id);
        }
        for(int i=0;i<active.Length;i++)Visit(i);
        if(!loop&&!sorted.SequenceEqual(active.Select(m=>m.Id)))report.Sorted=sorted;
        return report;
    }
}
}
