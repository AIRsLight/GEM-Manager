using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
namespace GEM {
static class ExportTests {
    public static void Run(string folder){
        ZipArchive Open(string file)=>new ZipArchive(File.OpenRead(file),ZipArchiveMode.Read);
        void Log(string s)=>File.AppendAllText(Path.Combine(folder,"test.log"),s+"\n");
        void Check(bool test,string text){if(!test)throw new InvalidOperationException(text);}
        void Put(string key,string text){
            var path=Path.Combine(folder,key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,text);
        }
        const string path="set/test.set",source="mods/original/";
        Put("resource/"+path,"{root {cut 2} {price 1} {nested {sub 0}}}");
        Put(source+"mod.info","{mod {name \"Export fixture\"} {require \"original_parent\"}}");
        Put(source+"resource/"+path,"{root {price 3} {nested {sub 2}} {fresh 4}}");
        Put(source+"resource/set/new.inc","{new}");
        Put(source+"localizations/zh/lang.pot","fixture");
        Put(source+"external.exe","test placeholder, not executable");
        Put(source+"tools/dev.py","development only");
        Put("resource/set/keep.set","{list {x 1} {x 2}}");
        Put("resource/set/packed.set","{root {v 1}}");
        Put("resource/set/identical.inc","{stock}");
        Put(source+"resource/set/identical.inc","{stock}");
        using(var zip=new ZipArchive(File.Create(Path.Combine(folder,source,"resource","archive.pak")),ZipArchiveMode.Create)){
            void Write(string key,string value){using var to=new StreamWriter(zip.CreateEntry(key).Open());to.Write(value);}
            Write("set/keep.set","{list {x 7} {x 9}}");
            Write("set/packed.set","{root {v 2}}");
            Write("texture/example.bin","test asset");
        }
        var mod=Files.Catalog(folder)["local/original"];
        string dest=Path.Combine(folder,"mods","copy");
        var first=ExtensionExport.Run(folder,mod,dest,false);
        Log(first.Summary);
        Check(first.Converted.Count==2&&first.Unchanged==1&&first.Skipped.Count==2&&!Directory.Exists(Path.Combine(dest,"tools")),"converted/omitted/skipped counts");
        Check(!File.Exists(Path.Combine(dest,"external.exe"))&&File.Exists(Path.Combine(dest,"localizations/zh/lang.pot")),"file policy");
        var manifest=File.ReadAllText(Path.Combine(dest,"extensions/manifest.gem"));
        Check(new[]{"modify","append","remove","root/nested/sub"}.All(manifest.Contains)&&!manifest.Contains("{when"),"unconditional declarations");
        var copy=Files.Catalog(folder)["local/copy"];
        Check(copy.HasManifest&&copy.Requires.SequenceEqual(mod.Requires),"metadata");
        var review=Review.Run(folder,new[]{copy},true);
        Check(!review.Layers[0].ContainsKey(path)&&review.Layers[0].ContainsKey("set/keep.set")&&
            review.Layers[0].ContainsKey("set/new.inc")&&review.Patch.Count==2,"round trip");
        using(var pak=Open(Path.Combine(dest,"resource","archive.pak"))){
            Check(pak.GetEntry("set/packed.set")==null&&pak.GetEntry("texture/example.bin")!=null,"rebuilt archive");
        }
        void Reject(string target){
            try{ExtensionExport.Run(folder,mod,target,false);throw new Exception("accepted "+target);}catch(IOException){}
        }
        Reject(dest);Reject(Path.Combine(mod.Root,"copy"));
        var zipName=Path.Combine(folder,"fixture.zip");
        ExtensionExport.Run(folder,mod,zipName,true);
        using(var zip=Open(zipName)){
            Check(zip.GetEntry("extensions/manifest.gem")!=null&&zip.GetEntry("mod.info")!=null&&zip.GetEntry("gem-export.txt")!=null,"zip layout");
        }
        // Conditions are authored explicitly, never inferred by the exporter.
        Put("mods/guard/mod.info","{mod {name \"Guard\"}}");
        Put("mods/guard/extensions/manifest.gem",@"{extension
            {when {all {before ""local/COPY""} {file ""/texture/example.bin""} {file ""/set/test.set""}
                       {not {mod ""987654""}} {any {mod ""local/copy""} {mod ""workshop/123456""}}}
                {patch ""/set/test.set""
                    {when {equals ""root/price"" 3}
                        {modify ""root/price"" {value 7}}
                        {when {all {equals ""root/price"" 7} {not {exists ""root/cut""}}}
                            {append ""root"" {guard_ok 1}}}}
                    {when {equals ""root/price"" 3} {remove ""root/nonexistent""}}}}
            {when {mod ""987654""} {patch ""/set/test.set"" {modify ""root/price"" {value 9}}}}
            {when {not {mod ""local/copy""}} {patch ""/set/packed.set"" {modify ""root/v"" {value 8}}}}
            {when {file ""/set/not_there.inc""} {create ""/set/not_there.inc"" {file ""extensions/not_there.inc""}}}
        }");
        var guard=Files.Catalog(folder)["local/guard"];
        var hit=Review.Run(folder,new[]{copy,guard},true);
        Check(hit.Conditions[1]==(3,4)&&Files.Utf.GetString(hit.Patch[path]).Contains("guard_ok")&&
            hit.Paths[path].Extensions.SequenceEqual(new[]{0,1}),"guarded edits and counters");
        var reversed=Review.Run(folder,new[]{guard,copy},true);
        Check(reversed.Conditions[0]==(0,4)&&reversed.Patch[path].SequenceEqual(review.Patch[path])&&
            reversed.Paths[path].Extensions.SequenceEqual(new[]{1}),"no edits when reordered");
        var missing=Review.Run(folder,new[]{guard},true);
        Check(missing.Patch.Count==1&&Files.Utf.GetString(missing.Patch["set/packed.set"]).Contains("v 8"),"missing mod");
        var workshop=new Mod{Id="workshop/987654",Name="fixture",Root=copy.Root,HasManifest=true};
        var withWorkshop=Review.Run(folder,new[]{workshop,guard},true);
        Check(Files.Utf.GetString(withWorkshop.Patch[path]).Contains("price 9"),"Workshop ID");
        Check(Review.Run(folder,new[]{copy,guard},false).Conditions.Count==0,"disabled");
        Log("Handwritten conditions OK");
        const string vision="set/vision/vision.set",dual="mods/dual/";
        Put("resource/"+vision,"{visions {stock 1}}");
        Put(dual+"mod.info","{mod {name \"Dual mode\"}}");
        Put(dual+"resource/set/vision/optional.inc","{optional 2}");
        Put(dual+"resource/"+vision,"{visions {old 1} (include \"optional.inc\")}");
        Put(dual+"resource/set/unrelated.inc","{kept}");
        Put(dual+"extensions/manifest.gem",@"{extension
            {prefer_extension}
            {when {before ""local/copy""}
                {patch ""/set/vision/vision.set"" {append ""visions"" (include ""/set/vision/optional.inc"")}}}
        }");
        var both=Files.Catalog(folder)["local/dual"];
        var prefer=Review.Run(folder,new[]{copy,both},true);
        var included=Files.Utf.GetString(prefer.Patch[vision]);
        Check(included.Contains("stock 1")&&!included.Contains("old 1")&&included.Contains("optional.inc")&&
            included.IndexOf("optional.inc")==included.LastIndexOf("optional.inc")&&
            prefer.Paths[vision].NativeCopies.SetEquals(new[]{1})&&prefer.Paths[vision].Status(1)=="原生兼容副本"&&
            !prefer.Patch.ContainsKey("set/unrelated.inc"),"prefer extension");
        var inactive=Review.Run(folder,new[]{both},true);
        Check(Files.Utf.GetString(inactive.Patch[vision])=="{visions {stock 1}}"&&
            inactive.Paths[vision].Extensions.Length==0,"false condition cannot use fallback");
        var native=Review.Run(folder,new[]{both},false);
        Check(native.Patch.Count==0&&native.Paths[vision].NativeCopies.Count==0&&
            Files.Utf.GetString(native.Final(native.Paths[vision])).Contains("optional.inc"),"native compatibility");
        Log("Extension priority and native compatibility OK");
        var hybrid=Path.Combine(folder,"mods","hybrid");
        ExtensionExport.Run(folder,mod,hybrid,false,keepNative:true);
        var compat=Files.Catalog(folder)["local/hybrid"];
        var projected=Review.Run(folder,new[]{compat},true);
        var without=Review.Run(folder,new[]{compat},false);
        Check(projected.Patch.Count==2&&review.Patch.All(p=>projected.Patch[p.Key].SequenceEqual(p.Value)&&
            projected.Paths[p.Key].NativeCopies.Contains(0)&&without.Paths[p.Key].NativeCopies.Count==0&&
            without.Layers[0].ContainsKey(p.Key))&&without.Patch.Count==0,"dual export from loose and PAK");
        Log("Native fallback export OK");
        var real=Files.Discover();
        if(real!=null){
            var mods=Files.Catalog(real);
            foreach(string id in new[]{"3854804859","3113216568","3628274513"}){
                if(!mods.TryGetValue("workshop/"+id,out var current))continue;
                var output=ExtensionExport.Run(real,current,Path.Combine(folder,"export_"+id),false);
                Log(id+" "+output.Summary);
                Check(output.Converted.Count>0,"no changes "+id);
            }
        }
        Log("OK");
    }
}
}
