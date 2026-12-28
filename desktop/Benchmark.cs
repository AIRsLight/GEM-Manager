using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
namespace GEM {
static class Benchmark {
    public static void Run(string folder){
        var timer=Stopwatch.StartNew();
        void Log(string msg)=>File.AppendAllText(Path.Combine(folder,"test.log"),msg+"\n");
        var game=Files.Discover();
        var catalog=Files.Catalog(game);
        Log("catalog "+timer.ElapsedMilliseconds+" ms, "+catalog.Count+" mods");
        var pair=new[]{"2981349449","3628274513"}.Select(id=>catalog["workshop/"+id]).ToArray();
        string digest=null;
        foreach(var name in new[]{"cold","reverse","repeat","warm"}){
            var list=name=="reverse"?pair.Reverse().ToArray():pair;
            timer.Restart();
            var review=Review.Run(game,list,true,Dependencies.Check(list,catalog.Values.ToArray()));
            long reviewMs=timer.ElapsedMilliseconds;
            var audit=new Audit();
            var phases=new List<string>();
            string prev=""; long started=reviewMs;
            void Progress(string p){
                string phase=p.Split('·')[0].Trim();
                if(prev==phase)return;
                long now=timer.ElapsedMilliseconds;
                if(prev!="")phases.Add(prev+"="+(now-started));
                prev=phase;started=now;
            }
            audit.Run(game,review,default,Progress);
            long total=timer.ElapsedMilliseconds;
            Progress("done");
            var fingerprint=Files.Hash(Files.Bytes(review.Marker+"\n"+string.Join("\n",review.Warnings)+"\n"+
                string.Join("\n",audit.Items.Select(f=>f.ModId+" "+f.Summary))+"\n"+audit.Scanned+" "+audit.Inherited));
            Log(name+" review="+reviewMs+" audit="+(total-reviewMs)+" total="+total+" ms "+string.Join(" ",phases)+
                " docs="+audit.Scanned+" hints="+audit.Inherited+" issues="+audit.Items.Count+" patch="+review.Patch.Count+" digest="+fingerprint+
                " reused="+audit.Reused+" privateMB="+(Process.GetCurrentProcess().PrivateMemorySize64>>20));
            if(name=="cold")digest=fingerprint;
            if(name!="reverse"&&digest!=fingerprint)throw new InvalidDataException("inconsistent findings");
        }
        Log("OK");
    }
}
}
