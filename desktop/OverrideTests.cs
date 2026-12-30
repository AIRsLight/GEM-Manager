using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static GEM.Texts;

namespace GEM {
partial class Main {
    async Task OverrideTests(string folder,Action<string> log,Action<bool,string> check){
        game=Path.Combine(folder,"file-rules");
        void Put(string key,string value){
            var path=Path.Combine(game,key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,value);
        }
        const string key="set/override.inc";
        const string other="set/second.inc";
        const string same="set/identical.inc";
        const string single="set/solo.inc";
        Put("mods/low/resource/"+same,"{example {a 3}}");
        Put("mods/high/resource/"+same,"{example {a 3}}");
        Put("mods/low/resource/"+single,"{example {a 1}}");
        foreach(string name in new[]{"low","high"})Put("mods/"+name+"/mod.info","{mod {name \""+name+"\"}}");
        foreach(string path in new[]{key,other}){
            Put("resource/"+path,"{example {a 1} {b 2}}");
            Put("mods/low/resource/"+path,"{example {a 3} {b 2}}");
            Put("mods/high/resource/"+path,"{example {a 1} {b 4}}");
        }
        mods=Files.Catalog(game);config=null;profile=null;RestoreOrder();
        ids=new[]{"local/low","local/high"}.ToList();
        English=false;language="zh";Translate();K("Merge").IsChecked=true;K("Linked").IsChecked=false;
        X("Query").Clear();C("Kind").SelectedIndex=0;
        Win.Width=1340;Win.Height=780;X("Find").Clear();C("Source").SelectedIndex=0;
        async Task ReadyForTest(){
            for(int i=0;i<200&&result==null;i++)await Task.Delay(50);
            check(result!=null&&result.Patch.ContainsKey(other),"override sibling: "+L("Status").Text);
        }
        TreeViewItem Select(){
            var parent=(Folder)tree.Items[0];parent.IsExpanded=true;parent.Materialize();
            var node=parent.Items.Cast<TreeViewItem>().Single(n=>n.Tag==result.Paths[key]);
            node.IsSelected=true;Win.UpdateLayout();
            check(PrepareRuleMenu(tree,node)&&B("FileRule").IsVisible,"file policy menu");
            return node;
        }
        Changed();await ReadyForTest();Select();
        void CheckTags(TreeViewItem node,string first,string second,bool identical=false,string mergeTip="已合并对相同文件的更改",bool added=false){
            var layout=(StackPanel)node.Header;
            var tags=layout.Children.OfType<Border>().ToArray();
            var marker=layout.Children.OfType<TextBlock>().SingleOrDefault(t=>t.Name=="NewFileMarker");
            check(added?marker?.Text=="新增"&&(string)marker.ToolTip=="模组添加的新文件":marker==null,"independent new file marker: "+first+" / "+second);
            check(layout.Children.Count==(added?4:3)&&tags.Length==2&&((TextBlock)tags[0].Child).Text==first&&
                ((TextBlock)tags[1].Child).Text==second,"two file badges: "+first+" / "+second);
            if(first=="无冲突")check((string)tags[0].ToolTip=="该文件在最终结果中唯一","brief single-source tooltip");
            if(second=="合并")check((string)tags[1].ToolTip==mergeTip,"brief merge tooltip: "+tags[1].ToolTip);
            if(!identical)return;
            var sources=(string)tags[0].ToolTip;
            check(sources.Contains("local/low")&&sources.IndexOf("local/low",StringComparison.Ordinal)<sources.IndexOf("local/high",StringComparison.Ordinal)&&
                tags[1].ToolTip.ToString().Contains("内容一致"),"conflict source order and keep reason");
        }
        CheckTags(((Folder)tree.Items[0]).Items.Cast<TreeViewItem>().Single(t=>t.Tag==result.Paths[same]),"2冲突","保留",true,added:true);
        foreach(int i in new[]{0,1}){
            var roots=new TreeView();
            var row=new FileRow{Path=same,File=result.Layers[i][same],Entry=result.Paths[same]};
            CheckTags(AddNode(roots,new System.Collections.Generic.Dictionary<string,TreeViewItem>(),row,result,false,true),"2冲突","保留",true,added:true);
        }
        CheckTags(Leaf("solo.inc",result.Paths[single],result.Paths[single],result,false),"无冲突","保留",added:true);
        check(!result.Stock.AddedByMod("RESOURCE/SET/OVERRIDE.INC")&&!result.Stock.AddedByMod("mod.info")&&
            !result.Stock.AddedByMod("extensions/manifest.gem")&&result.Stock.AddedByMod("resource/texture/new.dds"),"stock paths and mod metadata");
        var dual=new Entry{Key=single,Merged=true,Providers={0},Extensions=new[]{0},NativeCopies={0}};
        CheckTags(Leaf("solo.inc",dual,dual,result,false),"无冲突","合并",mergeTip:"已合并扩展修改",added:true);
        CheckTags(Select(),"2冲突","合并");
        log("Conflict and resolution badges: identical on both sides, sorted sources, single file and merge OK");
        check(result.Patch.Count==2&&((MenuItem)tree.ContextMenu.Items[0]).IsChecked,"automatic policy");
        ((MenuItem)tree.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await ReadyForTest();
        check((tree.SelectedItem as TreeViewItem)?.Tag==result.Paths[key],"restore file selection after review");
        Select();
        var e=result.Paths[key];
        check(result.Patch.Count==1&&e.Forced&&!e.Merged&&!e.Fallback&&!e.MergeFailed&&result.FinalLost[0]==1&&result.FinalWon[1]==1&&
              result.Final(e).SequenceEqual(result.Source(e,1))&&result.Explain(e).Contains("high")&&
              ((MenuItem)tree.ContextMenu.Items[1]).IsChecked,"forced provider, counts, explanation and selection");
        C("Kind").SelectedIndex=1;Select();
        Snapshot(Path.Combine(folder,"forced-file.png"));
        string list=Path.Combine(game,"order.json");
        Files.SaveList(list,ids,overrides);
        check(Files.LoadList(list,out var read).SequenceEqual(ids)&&read.SetEquals(new[]{key}),"save rules");
        Files.SaveList(list,ids);
        check(Files.LoadList(list,out var old).SequenceEqual(ids)&&old.Count==0,"old list resets rules");
        var inputs=result.Mods;
        var reverse=Review.Run(game,inputs.Reverse().ToArray(),true,overrides:new[]{key,other});
        check(reverse.Patch.Count==0&&reverse.Final(reverse.Paths[key]).SequenceEqual(result.Source(e,0)),"reorder and no empty patch");
        ((MenuItem)tree.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await ReadyForTest();
        check(result.Patch.Count==2&&!overrides.Any(),"restore automatic");
        Put("mods/edit/mod.info","{mod {name \"edit\"}}");
        Put("mods/edit/extensions/manifest.gem","{extension {patch \"/set/override.inc\" {append \"example\" {c 5}}}}");
        var edit=Files.Catalog(game)["local/edit"];
        var mixed=Review.Run(game,inputs.Concat(new[]{edit}).ToArray(),true);
        var combined=mixed.Paths[key];
        check(combined.Extensions.SequenceEqual(new[]{2})&&combined.Different&&
              new[]{"{a 3}","{b 4}","{c 5}"}.All(Files.Utf.GetString(mixed.Final(combined)).Contains),"mixed merge output");
        CheckTags(Leaf("override.inc",combined,combined,mixed,false),"3冲突","合并",mergeTip:"已合并对相同文件的更改\n已合并扩展修改");
        var extOnly=Review.Run(game,new[]{inputs[0],edit},true);
        CheckTags(Leaf("override.inc",extOnly.Paths[key],extOnly.Paths[key],extOnly,false),"2冲突","合并",mergeTip:"已合并扩展修改");
        log("File merge, extension-only and mixed merge tooltips OK");
        const string fresh="set/no-base.inc",pass="set/already-combined.inc";
        Put("mods/low/resource/"+fresh,"{one}");
        Put("mods/high/resource/"+fresh,"{two}");
        Put("resource/"+pass,"{example {a 1} {b 2}}");
        Put("mods/low/resource/"+pass,"{example {a 3} {b 2}}");
        Put("mods/high/resource/"+pass,"{example {a 3} {b 4}}");
        mods=Files.Catalog(game);Changed();await ReadyForTest();
        var failed=result.Paths[fresh];
        const string failure="无法合并冲突文件，保留优先级最高版本";
        check(failed.MergeFailed&&failed.Decision=="合并失败"&&result.Explain(failed)==failure&&
              ResolutionTip(failed,false)==failure&&Files.Utf.GetString(result.Final(failed))=="{two}","fallback label and winner");
        check(!result.Paths[pass].MergeFailed&&!result.Paths[pass].Merged,"already merged is not a failure");
        C("Kind").SelectedIndex=3;
        check(L("Summary").Text.Contains("合并失败 1")&&C("Kind").Text=="合并失败"&&(string)C("Kind").ToolTip==failure&&
              ((Folder)tree.Items[0]).Items.Cast<TreeViewItem>().Single().Tag==failed,"merge failure filter");
        C("Kind").SelectedIndex=1;
        log("Merge failure filter, label, explanation and no-op merge OK");
        Put("mods/high/extensions/manifest.gem","{extension {prefer_extension} {patch \"/set/override.inc\" {modify \"example/missing\" {value 5}}}}");
        mods=Files.Catalog(game);Changed();
        for(int i=0;i<200&&comparing!=null;i++)await Task.Delay(50);
        check(!reviewReady&&result!=null&&result.Native,"failed merge exposes native files only");
        Select();SetRule(result.Paths[key],true,null);await ReadyForTest();
        check(!result.Native&&result.Paths[key].NativeCopies.Count==0&&result.Patch.Count==1,"skip failed selector and keep native fallback");
        overrides.Clear();
        log("File policy: GUI, load order, list, priority, recovery OK");
    }
}
}
