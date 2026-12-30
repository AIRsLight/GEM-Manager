using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GEM {
static class PatternTests {
    public static void Run(string folder,Action<string> log){
        void Check(bool ok,string name){if(!ok)throw new InvalidOperationException("Script patterns: "+name);}
        void Put(string relative,string text){
            var file=Path.Combine(folder,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,text);
        }
        const string mod="mods/bulk/",manifest=mod+Packages.Manifest;
        const string a="set/bulk/a.set",b="set/bulk/nested/b.set",c="set/bulk/c.set",d="set/bulk/d.set";
        Put(mod+"mod.info","{mod {name \"Bulk\"}}");
        Put("resource/"+a,"{root {price 1} {kept 2}}");
        Put("resource/"+b,"{root {size 2}}");
        Put("resource/set/bulk/binary.bin","not a script");
        Put("resource/map/single/bulk/0.mi","{mission}");
        Put("mods/early/mod.info","{mod {name \"Early\"}}");
        Put("mods/early/resource/"+a,"{root {price 3} {kept 4}}");
        Put("mods/early/resource/"+c,"{root {price 4}}");
        Put("mods/late/mod.info","{mod {name \"Late\"}}");
        Put("mods/late/resource/set/bulk/new.set","{root {price 1}}");
        Put(mod+"extensions/start.inc","{root {price 2}}");
        Put(mod+"extensions/changes.inc","{root {added 7}}");
        const string glob="/set/bulk/**/*.set";
        const string patch=@"{patch ""/set/bulk/**/*.set"" {when {exists ""root/price""} {modify ""root/price"" {value 9}}}}";
        const string merge=@"{merge ""regex:/set/bulk/(?:[^/]+/)*[ab]\.set"" {file ""extensions/changes.inc""}}";
        const string create=@"{create ""/set/bulk/d.set"" {file ""extensions/start.inc""}}";
        Review ReviewOf(string body,string[] force=null,bool native=false){
            Put(manifest,"{extension "+body+"}");
            var mods=Files.Catalog(folder);
            return Review.Run(folder,new[]{mods["local/early"],mods["local/bulk"],mods["local/late"]},!native,overrides:force);
        }
        var r=ReviewOf(create+patch+merge);
        string Read(string key)=>Files.Utf.GetString(r.Patch[key]);
        Check(r.Patch.Count==4&&Read(a).Contains("kept 4")&&Read(a).Contains("price 9")&&Read(a).Contains("added 7")&&
            Read(b).Contains("added 7")&&Read(b).Contains("size 2")&&Read(c).Contains("price 9")&&Read(d).Contains("price 9")&&
            r.Conditions[1]==(3,1)&&r.Combined[1]==4,"stock, mod, prior create, conditions, later mod");
        var forced=ReviewOf(patch+merge,new[]{a});
        Check(!forced.Patch.ContainsKey(a)&&forced.Paths[a].Forced&&forced.Patch.ContainsKey(c),"forced path");
        Check(ReviewOf(patch+create).Patch[d].SequenceEqual(Files.Bytes("{root {price 2}}")),"later create");
        Check(ReviewOf(patch,native:true).Patch.Count==0,"native mode");
        Check(ReviewOf(patch.Replace(glob,@"regex:/set/bulk/\D\.set")).Patch.Count==2,"regex case and escape");
        Check(ReviewOf(patch.Replace(glob,"/SET/BULK/?.set")).Patch.Count==2,"case and single-level glob");
        Check(ReviewOf(merge.Replace(@"regex:/set/bulk/(?:[^/]+/)*[ab]\.set",glob)).Patch.Count==3,"merge glob");
        var packed=ReviewOf(@"{patch ""/set/pac*.set"" {modify ""root/v"" {value 19}}}");
        Check(Files.Utf.GetString(packed.Patch["set/packed.set"]).Contains("v 19"),"stock match");
        void Reject(string body,string reason){
            try{ReviewOf(body);throw new InvalidOperationException("Accepted "+body);}
            catch(InvalidDataException ex){Check(ex.Message.Contains(Packages.Manifest)&&ex.Message.Contains(reason),ex.Message);}
        }
        Reject(create.Replace("/set/bulk/d.set",glob),"exact path");
        Reject(patch.Replace(glob,"/set/no_match/*.set"),"no matching");
        Reject(patch.Replace(glob,"/set/../*.set"),"../");
        Reject(patch.Replace(glob,"regex:("),"regex:(");
        Reject(patch.Replace(glob,"/map/**/*.mi"),"no matching");
        Reject(patch.Replace(glob,"/set/bulk/*.bin"),"no matching");
        Reject(@"{patch ""/set/bulk/**/*.set"" {modify ""root/price"" {value 9}}}",b);
        Put(mod+"resource/"+a,"{root {price 18} {stale 1}}");
        r=ReviewOf("{prefer_extension}"+patch);
        Check(r.Paths[a].NativeCopies.SetEquals(new[]{1})&&Read(a).Contains("kept 4")&&!Read(a).Contains("stale"),"automatic prefer_extension");
        r=ReviewOf("{prefer_extension}{when {mod \"local/missing\"} "+merge+"}");
        Check(r.Paths[a].NativeCopies.SetEquals(new[]{1})&&Read(a).Contains("price 3"),"inactive regex fallback");
        Put(mod+"extensions/"+a+".gem",patch);
        try{ReviewOf("");throw new InvalidOperationException("Accepted pattern in sidecar");}
        catch(InvalidDataException ex){Check(ex.Message.Contains(a+".gem"),ex.Message);}
        log("Script patterns, conditions, source order, forced overrides and invalid rules OK");
        string real=Files.Discover();
        if(real==null)return;
        const string group="set/stuff/";
        var installed=StockIndex.Get(real);
        const string damageFolder="mods/damage/";
        const string weaponDirs=@"^set/stuff/(rifle|mgun|pistol|smg|gun|bazooka)/";
        Put(damageFolder+"mod.info","{mod {name \"Damage test\"}}");
        Put(damageFolder+ModSettings.SchemaPath,"""
            {"options":[{"id":"damage_bonus","type":"number","default":3,"min":-20,"max":20}]}
            """);
        Put(damageFolder+Packages.Manifest,"""
            {extension
                {patch "regex:/set/stuff/(rifle|mgun|pistol|smg|gun|bazooka)/.*"
                    {modify "/" {each_arg "human health" "damage" {add $config.damage_bonus}}}
                }
            }
            """);
        var damage=Review.Run(real,new[]{Files.Catalog(folder)["local/damage"]},true);
        int hits=0,editedFiles=0;
        var literal=new Regex(@"(?m)^([^;\r\n]*?\(""human health""\s+damage\()([0-9]+)(\))");
        using(var session=new PackageSession()){
            foreach(string key in installed.ScriptNames(default).Where(k=>Regex.IsMatch(k,weaponDirs))){
                if(!installed.Find(key,out var source))continue;
                string original=Files.Utf.GetString(session.Read(source));
                string expected=literal.Replace(original,m=>{
                    hits++;
                    return m.Groups[1].Value+(int.Parse(m.Groups[2].Value)+3)+m.Groups[3].Value;
                });
                if(original==expected)continue;
                editedFiles++;
                Check(damage.Patch.TryGetValue(key,out var output)&&Files.Utf.GetString(output)==expected,"damage mismatch "+key);
            }
        }
        Check(hits>0&&editedFiles==damage.Patch.Count,"damage file count");
        log($"Stock human damage +3: {hits} values in {editedFiles} files; all other bytes preserved");
        int count=installed.ScriptNames(default).Count(k=>k.StartsWith(group)&&k.EndsWith(".weapon"));
        if(count==0)return;
        Put("mods/bulk_game/mod.info","{mod {name \"Stock pattern probe\"}}");
        Put("mods/bulk_game/"+Packages.Manifest,@"{extension {patch ""/set/stuff/**/*.weapon""
            {when {exists ""from/mass""} {modify ""from/mass"" {value 17.12}}}}}");
        var probe=Review.Run(real,new[]{Files.Catalog(folder)["local/bulk_game"]},true);
        var stats=probe.Conditions[0];
        Check(stats.hit+stats.skipped==count&&probe.Patch.Count==stats.hit&&probe.Patch.All(p=>
            p.Key.StartsWith(group)&&Files.Utf.GetString(p.Value).Contains("{mass 17.12}")),"installed weapon scripts");
        log($"Installed weapon pattern: {count} files, {stats.hit} modified, {stats.skipped} skipped");
        Put("mods/bulk_game/"+Packages.Manifest,@"{extension {patch ""/entity/-vehicle/**/*.def""
            {when {exists ""game_entity""} {append ""game_entity"" {props ""gem_probe""}}}}}");
        var vehicles=Review.Run(real,new[]{Files.Catalog(folder)["local/bulk_game"]},true);
        var totals=vehicles.Conditions[0];
        Check(vehicles.Patch.Count==totals.hit&&vehicles.Patch.All(p=>p.Key.StartsWith("entity/-vehicle/")&&
            Files.Utf.GetString(p.Value).Contains("\"gem_probe\"")),"installed vehicle scripts");
        log($"Installed vehicle pattern: {totals.hit} modified, {totals.skipped} skipped");
    }
}
}
