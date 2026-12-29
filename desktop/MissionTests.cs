using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using static GEM.Texts;

namespace GEM {
static class MissionTests {
    public static void Run(string folder){
        void Log(string s)=>File.AppendAllText(Path.Combine(folder,"test.log"),s+"\n");
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        string game=Files.Discover();
        var mods=Files.Catalog(game);
        var ids=new[]{"workshop/3031757185","workshop/3222438492","workshop/3113216568"};
        if(ids.All(mods.ContainsKey)){
            var watch=Stopwatch.StartNew();
            var result=Review.Run(game,ids.Select(id=>mods[id]).ToArray(),true);
            var shared=result.Paths.Values.Where(e=>MissionMerge.IsMi(e.Key)&&e.Providers.Count==3).ToList();
            Log("Review elapsed ms: "+watch.ElapsedMilliseconds);
            using var packages=new PackageSession();
            foreach(var e in shared.Where(m=>m.Merged)){
                string text=Files.Utf.GetString(result.Final(e));
                int prev=-1;
                foreach(var mod in e.Providers){
                    var line=Files.Utf.GetString(packages.Read(result.Layers[mod][e.Key])).Split(new[]{'\n'},3)[1].Trim().ToLowerInvariant();
                    Check(line.StartsWith("(include "),e.Key+" expected leading menu include");
                    int pos=text.IndexOf(line,StringComparison.OrdinalIgnoreCase);
                    Check(pos>prev&&text.LastIndexOf(line,StringComparison.OrdinalIgnoreCase)==pos,e.Key+" import order");
                    prev=pos;
                }
            }
            Log($"shared {shared.Count} merged {shared.Count(m=>m.Merged)} partial {shared.Count(m=>m.Partial)} fallback {shared.Count(m=>m.Fallback)}; {watch.ElapsedMilliseconds} ms");
            foreach(var f in result.MissionFindings)Log(f.Summary);
            foreach(var row in shared.GroupBy(m=>m.MissionNote).Take(12))Log(row.Count()+" "+row.Key+" / "+row.First().Key);
            const string cologne="map/single/04-usa/1945_03_cologne/0.mi";
            if(shared.Any(e=>e.Key==cologne)){
                Check(result.Patch.ContainsKey(cologne),"Cologne mission not merged");
                string data=Files.Utf.GetString(result.Patch[cologne]);
                Check(new[]{"cheat/cheatmenu.mi","cheatmod/cheats.mi","cheatsmod/cheats.mi"}.All(data.Contains),"Cologne menu includes");
                Check(result.MissionFindings.Any(f=>f.Message.Contains("event:")||f.Message.Contains("event ×")),"shared event warning");
            }
        }
        const string key="map/single/test/stage/0.mi";
        const string sample="{mission\n{Human \"m\" 0x1 {a 1}}\n{Entity \"truck\" 0x2 {b 2}}\n{Helpers {event \"test\"} {triggers {\"one\" {actions {a}}} {\"two\" {actions {b}}}} {reinforcements {\"alpha\" {count 2}}}}\n}";
        void Put(string path,string value){
            string dest=Path.Combine(folder,path);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.WriteAllText(dest,value);
        }
        Put("resource/"+key,sample);
        Put("resource/map/single/0.mi",sample);
        Put("resource/map/multi/test/0.mi",sample);
        Put("resource/map/single/test/stage/1.mi",sample);
        foreach(string mod in new[]{"a","b","c"})Put("mods/"+mod+"/mod.info","{mod {name \""+mod+"\"}}");
        Put("mods/a/resource/"+key,sample.Replace("{a 1}","{a 8}").Replace("{actions {a}}","{actions {z}}"));
        Put("mods/b/resource/"+key,sample.Replace("{b 2}","{b 7}").Replace("{count 2}","{count 6}").Replace("{actions {b}}","{actions {c}}"));
        const string manifest="mods/c/extensions/manifest.gem";
        const string rule="{mission \"map/single/**/0.mi\" {include \"/map/mymenu/show.mi\"}}";
        Put(manifest,"{extension "+rule+" "+rule+"}");
        Put("mods/c/resource/map/mymenu/show.mi","{Helpers {event \"add\"}}");
        var campaign=Review.Run(game,new[]{Files.Catalog(folder)["local/c"]},true);
        Check(campaign.Patch.Count>0&&campaign.Patch.All(p=>p.Key.StartsWith("map/single/")&&p.Key.EndsWith("/0.mi")&&
            Files.Utf.GetString(p.Value).Contains("/map/mymenu/show.mi")),"installed campaign pattern");
        Log("Installed single-player mission expansion: "+campaign.Patch.Count);
        Review Run(bool enabled=true){
            var local=Files.Catalog(folder);
            return Review.Run(folder,new[]{local["local/a"],local["local/b"],local["local/c"]},enabled);
        }
        var r=Run();
        string preview=Files.Utf.GetString(r.Patch[key]);
        Check(r.Patch.Count==2&&r.Patch.ContainsKey("map/single/0.mi")&&r.Combined[2]==2,"mission patterns");
        Check(new[]{"{a 8}","{b 7}","{count 6}","{actions {z}}","{actions {c}}"}.All(preview.Contains),"independent mission rows");
        Check(preview.IndexOf("show.mi")==preview.LastIndexOf("show.mi")&&preview.Contains("show.mi"),"include deduplication");
        Check(!r.Paths[key].Partial&&r.MissionFindings.Count==0,"unexpected partial");
        Check(Run(false).Patch.Count==0,"native ignores mission rules");
        Put("mods/dual/mod.info","{mod {name \"dual\"}}");
        Put("mods/dual/resource/"+key,"{mission (include \"/map/mymenu/show.mi\") {old 1}}");
        Put("mods/dual/resource/map/mymenu/show.mi","{Helpers {event \"add\"}}");
        Put("mods/dual/extensions/manifest.gem","{extension {prefer_extension} "+rule+"}");
        var options=Files.Catalog(folder);
        var preferred=Review.Run(folder,new[]{options["local/a"],options["local/b"],options["local/dual"]},true);
        Check(preferred.Paths[key].NativeCopies.SetEquals(new[]{2})&&Files.Utf.GetString(preferred.Patch[key])==preview,
            "native mission compatibility copy affected merged mission");
        Put("mods/dual/extensions/manifest.gem","{extension {prefer_extension} {when {mod \"local/missing\"} "+rule+"}}");
        var disabled=Review.Run(folder,new[]{Files.Catalog(folder)["local/dual"]},true);
        Check(Files.Utf.GetString(disabled.Patch[key])==sample,"native mission leaked past inactive condition");
        string name=r.Install(folder).Substring(6);
        Check(File.ReadAllText(Path.Combine(folder,"mods",name,"resource",key))==preview,"installed mission");
        Put("mods/b/resource/"+key,sample.Replace("{a 1}","{a 9}"));
        r=Run();
        Check(r.Paths[key].Partial&&Files.Utf.GetString(r.Patch[key]).Contains("{a 9}")&&r.MissionFindings.Count!=0,"competing record");
        Put("mods/c/resource/map/mymenu/show.mi","(include \"cycle.mi\")");
        Put("mods/c/resource/map/mymenu/cycle.mi","(include \"show.mi\")");
        try{Run();throw new Exception("accepted cyclic menu");}catch(InvalidDataException ex){Check(ex.Message.Contains("recursive include"),ex.Message);}
        Put("mods/c/resource/map/mymenu/show.mi","{Helpers {event \"add\"}}");
        foreach(var bad in new[]{rule.Replace("show.mi","missing.mi"),rule.Replace("**","../escape"),rule.Replace("0.mi","missing.mi")}){
            Put(manifest,"{extension "+bad+"}");
            try{Run();throw new Exception("accepted invalid mission rule");}catch(InvalidDataException){}
        }
        Put(manifest,"{extension}");
        Put("resource/"+key,"{mission {Fog 0}}");
        Put("mods/a/resource/"+key,"{mission {Helpers {triggers {\"one\" {actions {a}}}}} {Fog 0}}");
        Put("mods/b/resource/"+key,"{mission {Helpers {triggers {\"two\" {actions {b}}}}} {Fog 0}}");
        r=Run();
        preview=Files.Utf.GetString(r.Patch[key]);
        Check(preview.Contains("\"one\"")&&preview.Contains("\"two\"")&&!r.Paths[key].Partial,"new helpers");
        Put("mods/a/resource/"+key,"{mission {Helpers");
        r=Run();
        Check(r.Paths[key].Fallback&&!r.Patch.ContainsKey(key)&&r.MissionFindings.Count>0,"malformed mission");
        Put("mods/a/resource/"+key,"{mission\n(include \"/map/a/show.mi\")\n{Fog 0}}");
        Put("mods/b/resource/"+key,"{mission\n(include \"/map/b/show.mi\")\n{Fog 0}}");
        foreach(string id in new[]{"a","b"})
            Put("mods/"+id+"/resource/map/"+id+"/show.mi","{Helpers {triggers {\"menu_action\" {actions {b}}}} {reinforcements {\"menu\"}}}");
        r=Run();
        Check(r.MissionFindings.Any(f=>f.Message.Contains("triggers")&&f.Message.Contains("reinforcements")),"menu name checks");
        var sources=Files.Catalog(folder);
        var reverse=Review.Run(folder,new[]{sources["local/b"],sources["local/a"]},true);
        preview=Files.Utf.GetString(reverse.Patch[key]);
        Check(preview.IndexOf("/map/b/")<preview.IndexOf("/map/a/"),"reversed menu order");
        Put("mods/b/resource/"+key,"{mission\n(include \"/map/a/show.mi\")\n{Fog 0}}");
        Check(!Run().Patch.ContainsKey(key),"identical missions passed through");
        Put("mods/a/resource/map/single/new/0.mi","{mission {Foo 1}}");
        Put("mods/b/resource/map/single/new/0.mi","{mission {Foo 2}}");
        r=Run();
        Check(!r.Patch.ContainsKey("map/single/new/0.mi")&&r.Paths["map/single/new/0.mi"].Different,"custom mission override");
        Log("OK");
    }
}
}
