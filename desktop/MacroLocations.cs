using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using static GEM.Texts;

namespace GEM {
// Resolve the merge core's short site names against each document separately.
// A generated script can reorder blocks, and a deleted field may exist only in an input.
static class MacroLocations {
    sealed class Frame {
        public int Line;
        public string Head,Arg,CallName,Last;
        public bool Call;
        public readonly Dictionary<string,int> Fields=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    }
    static string Clean(string token)=>token?.Trim('"');
    static Dictionary<string,int> Locate(byte[] bytes,string[] notes,CancellationToken cancel){
        var found=new Dictionary<string,int>();
        var stack=new Stack<Frame>();
        int line=1,count=0;
        string text=Encoding.UTF8.GetString(bytes).Replace("\r\n","\n").Replace('\r','\n').TrimStart('\uFEFF');
        for(var m=Profile.Lex.Match(text);m.Success;m=m.NextMatch()){
            if((++count&1023)==0)cancel.ThrowIfCancellationRequested();
            if(count>500000||stack.Count>256)break;
            string token=m.Value;
            int start=line;
            foreach(char c in token)if(c=='\n')line++;
            if(token[0]==';'||char.IsWhiteSpace(token[0]))continue;
            if(token=="("||token=="{"){
                stack.Push(new Frame{Call=token=="(",Line=start});
                continue;
            }
            if(stack.Count==0)continue;
            var node=stack.Peek();
            if(token!=")"&&token!="}"){
                if(node.Head==null)node.Head=token;
                else if(node.Arg==null)node.Arg=token;
                node.Last=token;
                continue;
            }
            stack.Pop();
            if(node.Head==null)continue;
            if(stack.Count>0){
                var parent=stack.Peek();
                string field=parent.Head=="define"&&node.Call?"call:"+Clean(node.Head):Clean(node.Head);
                if(!parent.Fields.ContainsKey(field))parent.Fields.Add(field,node.Line);
                if(node.Call&&parent.Last!=null){
                    if(parent.Last=="name")parent.CallName=node.Head;
                    if(!parent.Fields.ContainsKey(parent.Last))parent.Fields.Add(parent.Last,node.Line);
                }
                parent.Last=null;
            }
            if(!node.Call)continue;
            foreach(var note in notes){
                if(found.ContainsKey(note))continue;
                var parts=note.Split(new[]{" / "},StringSplitOptions.None);
                string root=parts[0];
                if(root.StartsWith("define ",StringComparison.Ordinal)){
                    if(node.Head!="define"||!string.Equals(Clean(root.Substring(7)),Clean(node.Arg),StringComparison.OrdinalIgnoreCase))continue;
                }else if(root.StartsWith("action ",StringComparison.Ordinal)){
                    if(Clean(root.Substring(7))!=Clean(node.CallName))continue;
                }else if(root!=node.Head&&root!=node.Head+" name("+node.CallName+")")continue;
                found[note]=parts.Length>1&&node.Fields.TryGetValue(Clean(parts[1]),out int fieldLine)?fieldLine:node.Line;
            }
            if(found.Count==notes.Length)break;
        }
        return found;
    }
    public static void Link(Finding finding,Review review,Entry entry,CancellationToken cancel){
        var notes=entry.MacroNotes.Split('\n').Distinct().Take(64).ToArray();
        var locations=new List<FindingSite>();
        using var files=new PackageSession();
        int budget=32*1024*1024;
        void Read(string owner,Resource source,byte[] patch){
            cancel.ThrowIfCancellationRequested();
            if((source?.Size??patch.Length)>budget)return;
            try{
                byte[] data=patch??files.Read(source);
                budget-=data.Length;
                var lines=Locate(data,notes,cancel);
                foreach(string note in notes)
                    if(lines.TryGetValue(note,out int line))
                        locations.Add(new FindingSite{Name=note,Path=entry.Key,Owner=owner,Line=line,Source=source,Patch=patch});
            }catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException){
                // Keep the conflict and any other available locations.
            }
        }
        if(review.Patch.TryGetValue(entry.Key,out var output))Read(T("合并补丁","Merge patch"),null,output);
        foreach(int i in entry.ActiveProviders.Reverse())Read(review.Mods[i].Name,review.Layers[i][entry.Key],null);
        foreach(var note in notes)foreach(var site in locations.Where(s=>s.Name==note))finding.Link(site);
    }
}
}
