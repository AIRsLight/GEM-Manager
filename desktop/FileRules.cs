using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static GEM.Texts;
using static GEM.View;

namespace GEM {
partial class Main {
    HashSet<string> overrides=new HashSet<string>(),savedOverrides=new HashSet<string>();

    // Never store manager directives in options.set or inside a mod. Match the
    // applied order as well, so a list changed outside the manager starts clean.
    string RulePath=>Path.Combine(ModSettings.SettingsRoot,"FileRules",
        Files.Hash(Files.Bytes((game+"\n"+profile).ToLowerInvariant()))+".json");
    void RestoreOverrides(){
        savedOverrides.Clear();
        try{
            if(config!=null&&File.Exists(RulePath)){
                var orderKeys=Files.LoadList(RulePath,out var rules);
                if(orderKeys.SequenceEqual(saved,StringComparer.OrdinalIgnoreCase))savedOverrides=rules;
            }
        }catch(Exception ex){LogFailure("Read file rules",ex);}
        overrides=new HashSet<string>(savedOverrides);
    }
    void SaveOverrides(){
        savedOverrides=new HashSet<string>(overrides);
        try{
            if(overrides.Count==0&&!File.Exists(RulePath))return;
            string dir=Path.GetDirectoryName(RulePath);
            Directory.CreateDirectory(dir);
            Files.Check(dir);
            Files.SaveList(RulePath,saved,overrides);
        }catch(Exception ex){
            LogFailure("Save file rules",ex);
            Prompt(Win,T("已应用，但未保存文件规则","Applied, but file rules could not be saved"),
                T("请另存模组列表以保留规则。","Save a separate mod list to keep these rules.")+"\n"+ex.Message,false);
        }
    }

    bool CanSetRule(Entry file)=>file!=null&&file.Providers.Count!=0&&result!=null&&
        result.Paths.TryGetValue(file.Key,out var current)&&current==file&&K("Merge").IsChecked==true;
    void SetRule(Entry file,bool force,Window dialog){
        if(busy||source!=null||!CanSetRule(file)||overrides.Contains(file.Key)==force)return;
        if(force){
            if(overrides.Count>=4096){
                Prompt(dialog??Win,T("文件规则","File rules"),T("最多支持 4096 条规则。","Up to 4096 rules are supported."),false);
                return;
            }
            overrides.Add(file.Key);
        }else overrides.Remove(file.Key);
        Record("File rule",force?"Force override":"Automatic",details:file.Key);
        dialog?.Close();
        if(dialog==null)pendingRuleFocus=file.Key;
        DraftChanged(Selected(order));
    }
    string pendingRuleFocus;
    void FocusRule(string key){
        if(key==null||ShowingIssues)return;
        ItemsControl parent=tree;
        foreach(var part in key.Split('/')){
            var node=parent.Items.OfType<TreeViewItem>().FirstOrDefault(item=>item is Folder
                ?(string)item.Header==part:(item.Tag as Entry)?.Key==key);
            if(node==null)return; // current filter no longer matches
            if(node is Folder folder){
                folder.Materialize();folder.IsExpanded=true;parent=folder;
            }else{
                node.IsSelected=true;node.BringIntoView();
                return;
            }
        }
    }
    static Entry RuleEntry(TreeViewItem item)=>item?.Tag as Entry??(item?.Tag as FileRow)?.Entry;
    static string RuleHint=>T("右键设置处理方式：自动 / 强制覆盖","Right-click to choose Automatic or Force override");
    void OpenRuleMenu(){
        if(!PrepareRuleMenu(tree,tree.SelectedItem as TreeViewItem))return;
        var menu=tree.ContextMenu;
        menu.PlacementTarget=B("FileRule");
        menu.Placement=PlacementMode.Top;
        menu.IsOpen=true;
    }
    void AttachRuleMenu(TreeView files,Window dialog){
        var menu=new ContextMenu{Template=(ControlTemplate)Win.Resources["ModMenu"],FontFamily=Win.FontFamily,FontSize=Win.FontSize};
        foreach(bool force in new[]{false,true}){
            var choice=new MenuItem{Template=(ControlTemplate)Win.Resources["ModMenuItem"]};
            choice.Click+=(s,e)=>SetRule(menu.DataContext as Entry,force,dialog);
            menu.Items.Add(choice);
        }
        files.ContextMenu=menu;
        files.ContextMenuOpening+=(s,e)=>{
            var item=e.CursorLeft<0?files.SelectedItem as TreeViewItem:Parent<TreeViewItem>(e.OriginalSource as DependencyObject);
            if(!PrepareRuleMenu(files,item)){e.Handled=true;return;}
            item.IsSelected=true;
            menu.PlacementTarget=files;
            menu.Placement=PlacementMode.MousePoint;
        };
    }
    bool PrepareRuleMenu(TreeView files,TreeViewItem item){
        var file=RuleEntry(item);
        if(busy||source!=null||!CanSetRule(file)||files==tree&&(order.SelectedItem as Row)?.IsPatch==true)return false;
        var menu=files.ContextMenu;
        menu.DataContext=file;
        string winner=result.Mods[file.Last].Name;
        foreach(MenuItem choice in menu.Items){
            bool force=choice==menu.Items[1];
            bool current=force==overrides.Contains(file.Key);
            choice.Icon=new TextBlock{Text=current?"✓":"",Width=16,Foreground=System.Windows.Media.Brushes.Turquoise};
            choice.IsChecked=current;
            choice.Header=force?T("强制覆盖","Force override"):T("自动处理","Automatic");
            choice.ToolTip=force?T("忽略此路径的合并和扩展，使用当前排序中最后一份完整文件：","Bypass merging and extensions for this path. Use the last complete file: ")+winner:
                T("恢复默认合并与回退规则。","Restore default merge and fallback rules.");
        }
        return true;
    }
}
}
