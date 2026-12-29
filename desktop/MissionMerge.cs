using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GEM {
// Mission records are much larger than normal scripts. Scan once, keeping only
// record boundaries, not every coordinate, inventory cell and trigger action.
sealed partial class MissionMerge {
    const string Root="mission";
    internal static bool IsMi(string path)=>path!=null&&path.EndsWith(".mi",StringComparison.Ordinal);
    internal static bool Target(string path)=>IsMi(path)&&(path.StartsWith("map/single/",StringComparison.Ordinal)||
        path.StartsWith("map/multi/",StringComparison.Ordinal))&&Files.Safe(path);
    static string Resolve(string path,string file){
        file=file.ToLowerInvariant().Replace('\\','/');
        var parts=new List<string>();
        if(!file.StartsWith("/",StringComparison.Ordinal)&&path.Contains("/"))parts.AddRange(path.Substring(0,path.LastIndexOf('/')).Split('/'));
        foreach(var p in file.Split('/')){
            if(p==""||p==".")continue;
            if(p==".."){if(parts.Count==0)return null;parts.RemoveAt(parts.Count-1);}
            else parts.Add(p);
        }
        var key=string.Join("/",parts);
        return Files.Safe(key)?key:null;
    }

    sealed class Block {
        public string Doc,Head,Id,Include;
        public int Start,End,Body;
        public List<Block> Rows;
        public string Text=>Doc.Substring(Start,End-Start);
        public bool Same(Block other)=>other!=null&&End-Start==other.End-other.Start&&
            string.CompareOrdinal(Doc,Start,other.Doc,other.Start,End-Start)==0;
    }
    sealed class Parser {
        readonly string doc,path;
        int pos,count;
        public Parser(string key,string text){path=key;doc=text;}
        char Next(){
            while(pos<doc.Length){
                char c=doc[pos];
                if(c==';'){while(pos<doc.Length&&doc[pos]!='\n'&&doc[pos]!='\r')pos++;}
                else if(c<=' '||c=='\uFEFF')pos++;
                else return c;
            }
            return '\0';
        }
        string Atom(){
            int begin=pos;
            if(doc[pos]=='"'){
                pos++;
                while(pos<doc.Length){
                    char ch=doc[pos++];
                    if(ch=='"')return doc.Substring(begin+1,pos-begin-2);
                    if(ch=='\\'&&pos<doc.Length)pos++;
                }
                throw new InvalidDataException("unterminated string");
            }
            while(pos<doc.Length&&doc[pos]>' '&&"{}();\"".IndexOf(doc[pos])<0)pos++;
            if(begin==pos)throw new InvalidDataException("invalid token");
            return doc.Substring(begin,pos-begin);
        }
        void Skip(){
            int depth=0;
            while(pos<doc.Length){
                char ch=doc[pos++];
                if(ch=='"'){
                    for(;;){
                        if(pos>=doc.Length)throw new InvalidDataException("unterminated string");
                        char c=doc[pos++];
                        if(c=='"')break;
                        if(c=='\\'&&pos<doc.Length)pos++;
                    }
                }else if(ch==';'){
                    while(pos<doc.Length&&doc[pos]!='\n'&&doc[pos]!='\r')pos++;
                }else if(ch=='{'||ch=='('){
                    if(depth>=stack.Length)throw new InvalidDataException("nesting limit");
                    stack[depth++]=ch=='{'?'}':')';
                }else if(ch=='}'||ch==')'){
                    if(depth==0){pos--;return;}
                    if(stack[--depth]!=ch)throw new InvalidDataException("delimiter");
                }
            }
            throw new InvalidDataException("unclosed record");
        }
        readonly char[] stack=new char[256];
        Block Read(string parent){
            if(++count>100000)throw new InvalidDataException("mission record limit");
            var b=new Block{Doc=doc,Start=pos};
            char open=doc[pos++],end=open=='{'?'}':')';
            var head=Next();
            if(head=='\0'||"{}()".IndexOf(head)>=0)throw new InvalidDataException("empty record");
            bool quoted=head=='"';
            b.Head=Atom();
            b.Body=pos;
            string type=b.Head.ToLowerInvariant();
            bool container=!quoted&&open=='{'&&(parent==""&&type==Root||parent==Root&&type=="helpers"||
                parent=="helpers"&&(type=="triggers"||type=="reinforcements"));
            if(container){
                b.Id=type;b.Rows=new List<Block>();
                for(char c=Next();c!=end;c=Next()){
                    if(c!='{'&&c!='(')throw new InvalidDataException("unexpected "+type+" field");
                    b.Rows.Add(Read(type));
                }
            }else{
                string Arg(){
                    char c=Next();
                    return c=='\0'||"{}()".IndexOf(c)>=0?null:Atom();
                }
                if(open=='('&&type=="include"){
                    bool literal=Next()=='"';
                    string arg=Arg();
                    if(literal&&arg!=null&&Next()==end){
                        b.Include=Resolve(path,arg);
                        if(b.Include!=null)b.Id="include:"+b.Include;
                    }
                }else if(open=='{'){
                    if(parent==Root){
                        if(type=="entity"||type=="human"||type=="actor"||type=="vehicle"){
                            Arg();b.Id=EntityId("entity",Arg());
                        }else if(type=="brain"||type=="inventory"||type=="link")b.Id=EntityId(type,Arg());
                        else if(type=="tags"){
                            string arg,last=null;
                            while((arg=Arg())!=null)last=arg;
                            b.Id=EntityId(type,last);
                        }
                    }else if(parent=="helpers"&&type=="event"){
                        var arg=Arg();if(!string.IsNullOrEmpty(arg))b.Id="event:"+arg;
                    }else if((parent=="triggers"||parent=="reinforcements")&&quoted&&b.Head!="")
                        b.Id=parent+":"+b.Head;
                }
                Skip();
            }
            if(pos>=doc.Length||doc[pos]!=end)throw new InvalidDataException("unbalanced "+type);
            b.End=++pos;
            return b;
        }
        static string EntityId(string type,string arg){
            if(arg==null||!arg.StartsWith("0x",StringComparison.OrdinalIgnoreCase)||
               !ulong.TryParse(arg.Substring(2),System.Globalization.NumberStyles.AllowHexSpecifier,
                   System.Globalization.CultureInfo.InvariantCulture,out var value))return null;
            return type+":0x"+value.ToString("x");
        }
        public Block Mission(){
            if(Next()!='{')throw new InvalidDataException("expected {mission}");
            var root=Read("");
            if(root.Id!=Root||Next()!='\0')throw new InvalidDataException("expected one mission");
            return root;
        }
        public List<Block> Fragment(string scope){
            var rows=new List<Block>();
            while(Next()!='\0'){
                if(doc[pos]!='{'&&doc[pos]!='(')throw new InvalidDataException("invalid mission fragment");
                rows.Add(Read(scope));
            }
            return rows;
        }
    }
}
}
