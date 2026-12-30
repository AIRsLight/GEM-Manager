using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static GEM.Texts;

namespace GEM {
// Callers supply only validated, resource-relative keys from the appropriate index.
static class PathPattern {
    // Wildcards inside a segment never cross a slash. Only a complete **
    // segment can consume directories; try the suffix from the end of the key.
    static bool Segment(string glob,string value){
        int i=0,j=0,star=-1,retry=0;
        while(j<value.Length){
            if(i<glob.Length&&(glob[i]=='?'||glob[i]==value[j])){i++;j++;}
            else if(i<glob.Length&&glob[i]=='*'){star=i++;retry=j;}
            else if(star>=0){i=star+1;j=++retry;}
            else return false;
        }
        return i==glob.Length||i+1==glob.Length&&glob[i]=='*';
    }
    static bool Match(string[] pattern,int gap,string key){
        var path=key.Split('/');
        int skip=path.Length-pattern.Length;
        if(gap<0?skip!=0:skip< -1)return false;
        for(int i=0;i<pattern.Length;i++){
            var part=pattern[i];
            if(part=="**")continue;
            var value=path[i+(gap>=0&&i>gap?skip:0)];
            if(!Segment(part,value))return false;
        }
        return true;
    }
    internal static Predicate<string> Compile(string pattern,string source,bool mission){
        if(pattern.StartsWith("regex:",StringComparison.Ordinal)){
            Regex re;
            try{
                re=new Regex(@"\A(?:"+pattern.Substring(6)+@")\z",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,
                    TimeSpan.FromMilliseconds(50));
            }catch(ArgumentException){
                throw Failure(msg=>new InvalidDataException(msg),"无效路径正则：","Invalid path regex: ",pattern,prefix:source);
            }
            return key=>{
                try{
                    string input=mission?key:"/"+key;
                    var hit=re.Match(input);
                    return hit.Success&&hit.Index==0&&hit.Length==input.Length;
                }catch(RegexMatchTimeoutException){
                    throw Failure(msg=>new InvalidDataException(msg),"路径正则匹配超时：","Path regex timed out: ",pattern,prefix:source);
                }
            };
        }
        if(!mission&&pattern.StartsWith("/",StringComparison.Ordinal))pattern=pattern.Substring(1);
        else if(!mission)throw Failure(msg=>new InvalidDataException(msg),"脚本通配路径应以 / 开头：","Script glob must start with /: ",pattern,prefix:source);
        pattern=pattern.ToLowerInvariant();
        var parts=pattern.Split('/');
        var probe=pattern.Replace('*','x').Replace('?','x');
        if(!mission&&probe.StartsWith("set/stuff/",StringComparison.Ordinal)&&probe.EndsWith("/.presets",StringComparison.Ordinal))probe=probe.Substring(0,probe.Length-8)+"presets";
        if(mission&&!pattern.StartsWith("map/",StringComparison.Ordinal)||!Files.Safe(probe)||
            parts.Count(p=>p=="**")>1||parts.Any(p=>p!="**"&&p.Contains("**")))
            throw Failure(msg=>new InvalidDataException(msg),"无效路径匹配：","Invalid path pattern: ",pattern,prefix:source);
        int gap=Array.IndexOf(parts,"**");
        return key=>Match(parts,gap,key);
    }
}
}
