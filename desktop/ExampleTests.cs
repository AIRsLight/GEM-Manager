using System;
using System.IO;
using System.Linq;

namespace GEM {
static class ExampleTests {
    public static void Run(string game,string samples,Action<string> log){
        void Check(bool ok,string reason){if(!ok)throw new InvalidDataException("Example: "+reason);}
        var catalog=Files.Catalog(samples);
        var arms=catalog["local/gem_small_arms"];
        var bolt=catalog["local/gem_bolt_action"];
        var crates=catalog["local/gem_field_supplies"];
        var hook=catalog["local/gem_conquest_hook"];
        var all=new[]{arms,bolt,crates,hook};
        Check(all.All(m=>m.Issue==""&&m.HasManifest&&m.HasOptions&&!Directory.Exists(Path.Combine(m.Root,"resource"))),"pure extension layout");
        Check(Review.Run(game,all,false).Patch.Count==0,"native mode");
        Review Run(params Mod[] mods)=>Review.Run(game,mods,true);
        string Text(Review r,string key)=>Files.Utf.GetString(r.Patch[key]);
        const string preset="set/stuff/rifle/.presets";
        var weapons=Run(arms);
        Check(Text(weapons,preset).Contains("damage(73)")&&Text(weapons,preset).Contains("damage(68)"),"per-value damage");
        var rifles=Run(bolt);
        Check(rifles.Patch.Count==1&&Text(rifles,preset).Contains("range 130 130")&&Text(rifles,preset).Contains("damage(73)"),"bolt action");
        var boxes=Run(crates);
        Check(boxes.Patch.Count==5&&boxes.Patch.All(p=>p.Key.Contains("/inf_crate_")&&
            Text(boxes,p.Key).Contains("supply(500)")&&Text(boxes,p.Key).Contains("item \"medkit\" 1")),"supplies: "+boxes.Patch.Count);
        log($"Examples 01-03: {weapons.Patch.Count} weapon scripts, 1 preset, {boxes.Patch.Count} crates");
        const string script="map/gem_conquest_hook/start.mi";
        var missions=Run(hook);
        var maps=missions.Stock.Resources().Select(p=>p.Key).Where(k=>k.StartsWith("map/multi/")&&k.EndsWith("/campaign_capture_the_flag.mi")).ToArray();
        Check(maps.Length>0&&missions.Patch.Count==maps.Length+1&&maps.All(k=>{
            var text=Text(missions,k);
            string line="(include \"/"+script+"\")";
            return text.Contains(line)&&text.IndexOf(line,StringComparison.Ordinal)==text.LastIndexOf(line,StringComparison.Ordinal);
        }),"conquest coverage");
        Check(Text(missions,script).Contains("{delay 2}")&&!Text(missions,script).Contains("$config."),"default delay");
        var combined=Run(all);
        Check(combined.Marker==Run(all.Reverse().ToArray()).Marker&&combined.Patch.Count==weapons.Patch.Count+boxes.Patch.Count+missions.Patch.Count&&
            Text(combined,preset).Replace("range 130 130","range 120 120")==Text(weapons,preset)&&Text(combined,preset).Contains("range 130 130"),"stacking in both orders");
        log($"Example 04: {maps.Length} Conquest maps; one import each, one compiled fragment; reverse order identical");
        void Set(Mod mod,string id,string value){
            var options=ModSettings.Load(mod);
            options.Options.Single(o=>o.Id==id).Value=value;
            options.Save();
        }
        Set(hook,"delay","7.5");Set(arms,"scope","rifles");Set(arms,"bonus","5");Set(crates,"medkit","false");
        var custom=Run(all);
        Check(Text(custom,script).Contains("{delay 7.5}")&&maps.All(k=>custom.Patch[k].SequenceEqual(missions.Patch[k])),"recompile fragment only");
        Check(Text(custom,preset).Contains("damage(75)")&&!custom.Patch.Keys.Any(k=>k.StartsWith("set/stuff/")&&!k.StartsWith("set/stuff/rifle/")),"custom bonus and scope");
        Check(boxes.Patch.Keys.All(k=>!Text(custom,k).Contains("medkit")),"disabled medkit");
        log("Example settings: damage +5, rifles only, medkit off, delay 7.5 OK");
    }
}
}
