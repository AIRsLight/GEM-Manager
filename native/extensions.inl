// Manager-only instructions. All references to source files are resolved
// against the authoring layer, never against loose paths on the host OS.
namespace delta {
using sdl::Block;
struct Error { string message; };
[[noreturn]] static void fail(const string& msg){throw Error{msg};}
struct Op {
    uint32_t layer;
    string kind,selector,payload,location;
    std::vector<Op> branch{};
    string where{},anchor{};
};
using Plans=std::map<string,std::vector<Op>>;
static string literal(SV atom){
    if(atom.size()<3 || atom.front()!='"' || atom.back()!='"' || atom.size()>1026 ||
       atom.find_first_of("\r\n\t")!=SV::npos)fail("expected a non-empty quoted path");
    return string(atom.substr(1,atom.size()-2));
}
static string target(const string& raw){
    if(raw.empty() || raw.front()!='/' || raw.find('\\')!=string::npos || raw.find("//")!=string::npos)
        fail("expected /resource-relative/script");
    auto path=key(raw.c_str());
    if(path==placementPath)fail("placement.inc has a dedicated import rule");
    return path;
}
static string scopePath(const string& scope){
    if(scope=="skills")return string(skillsFile);
    if(scope=="specialties")return string(specialtiesFile);
    if(scope=="fortify")return string(actionsFile);
    if(scope.rfind("item:/set/stuff/",0)==0)return target(scope.substr(5));
    if(scope.front()=='/')return target(scope);
    return mergeAlias(scope);
}
static SV token(SV s){
    return s.size()>=2&&s.front()=='"'&&s.back()=='"'?s.substr(1,s.size()-2):s;
}
static bool matches(const Block& b,SV step,bool folded=false){
    auto colon=step.find(':');
    auto head=step.substr(0,colon);
    if(head.empty()||b.head().empty())return false;
    if(folded){
        // SDL keyword reads normalize case. Never fold literal names or calls.
        if(b.open!='{'||b.head().front()=='"'||lower(b.head())!=lower(head))return false;
    }else if(token(b.head())!=head)return false;
    if(colon==SV::npos)return true;
    auto name=step.substr(colon+1);
    if(name.empty())return false;
    if(sdl::isCall(b)){
        auto c=sdl::readCall(b.raw);
        auto it=c.fields.find("name");
        if(it==c.fields.end())return false;
        Lexer value(it->second.raw);
        value.next();
        return token(value.next())==name&&value.next()==")";
    }
    return b.atoms.size()>1 && token(b.atoms[1])==name;
}
static const Block* selectChild(const Block& parent,SV step,const char* ambiguous){
    for(bool folded:{false,true}){
        const Block* found=nullptr;
        for(auto& child:parent.children)if(matches(child,step,folded)){
            if(found)fail(ambiguous+string(step));
            found=&child;
        }
        if(found)return found;
    }
    return nullptr;
}
static const Block* findNode(const Block& doc,SV selector,bool optional){
    auto node=&doc;
    if(selector=="/")return node;
    if(!selector.empty()&&selector.front()=='/')selector.remove_prefix(1);
    if(selector.empty()||selector.back()=='/'||selector.front()=='/'||selector.find("//")!=SV::npos)fail("empty selector");
    while(!selector.empty()){
        auto end=selector.find('/');
        auto step=selector.substr(0,end);
        const Block* found=selectChild(*node,step,"ambiguous selector: ");
        if(!found){
            if(optional)return nullptr;
            fail("missing selector: "+string(step));
        }
        node=found;
        if(end==SV::npos)break;
        selector.remove_prefix(end+1);
    }
    return node;
}
// Expressions contain only data. Validate the entire expression even when an
// earlier term determines the result. No user-defined calls or filesystem paths.
template<class Leaf>
static bool condition(const Block& b,Leaf& leaf,unsigned depth=0){
    if(depth>16)fail("condition nesting exceeds 16");
    if(b.open!='{'||b.interleaved||b.atoms.empty())fail("invalid condition");
    bool all=b.head()=="all",neg=b.head()=="not";
    if(all||neg||b.head()=="any"){
        if(b.atoms.size()!=1||b.children.empty()||(neg&&b.children.size()!=1))
            fail("expected conditions under all / any / not");
        bool matched=all;
        for(auto& child:b.children){
            bool hit=condition(child,leaf,depth+1);
            if(neg)return !hit;
            matched=all?(matched&&hit):(matched||hit);
        }
        return matched;
    }
    if(b.atoms.size()<2||!b.children.empty())fail("invalid condition arguments");
    return leaf(b,literal(b.atoms[1]));
}
// Send a typed comparison to the owning mod. The host validates the setting
// against its schema; names and values never cross from one layer to another.
static bool configured(const Block& b,const string& id,uint32_t layer,GemQuery query,void* context){
    if(!query||b.atoms.size()>4||id.find('\n')!=string::npos)fail("invalid config condition");
    string op=b.atoms.size()==4?b.atoms[2]:"eq";
    if(op!="eq"&&op!="ne"&&op!="gt"&&op!="ge"&&op!="lt"&&op!="le")fail("invalid config operator: "+op);
    auto expected=b.atoms.size()==2?SV("true"):token(b.atoms.back());
    if(expected.size()>1024||expected.find_first_of("\r\n")!=SV::npos)fail("invalid config operand: "+id);
    string arg=id+"\n"+op+"\n"+string(expected);
    int result=query(context,layer,"config",asBytes(arg));
    if(result!=0&&result!=1)fail("invalid config reference: "+id);
    return result==1;
}
static bool testScript(const string& current,const Op& op,unsigned& budget,GemQuery query,void* context){
    auto expr=sdl::parse(op.payload,budget);
    Block root;
    if(!current.empty())root=sdl::parse(current,budget);
    auto lookup=[&](const Block& b,const string& selector){
        if(b.head()=="config")return configured(b,selector,op.layer,query,context);
        bool equals=b.head()=="equals";
        if(equals?b.atoms.size()<3:(b.head()!="exists"||b.atoms.size()!=2))
            fail("expected exists or equals in patch");
        auto* node=findNode(root,selector,true);
        if(!node||current.empty())return false;
        if(!equals)return true;
        return node->children.empty()&&node->atoms.size()+1==b.atoms.size()&&
            std::equal(b.atoms.begin()+2,b.atoms.end(),node->atoms.begin()+1);
    };
    return condition(expr.children.at(0),lookup);
}
static size_t offset(SV doc,SV part){return static_cast<size_t>(part.data()-doc.data());}
static void replace(string& doc,SV raw,const string& value){
    if(value.size()>maxFile-(doc.size()-raw.size()))throw GEM_LIMIT;
    doc.replace(offset(doc,raw),raw.size(),value);
}
static string body(const Block& b){
    if(b.children.empty() || b.interleaved)fail("missing statement(s)");
    return string(b.raw.substr(offset(b.raw,b.children.front().raw),b.raw.size()-offset(b.raw,b.children.front().raw)-1));
}
// Sparse fragments never imply deletion. Tables and build actions replace
// complete rows; other records recurse only through matching containers.
static string overlay(const Block& base,const Block& part,const string& path,bool rows=false,unsigned depth=0){
    if(depth>96)throw GEM_LIMIT;
    if(base.open && (base.atoms!=part.atoms || part.children.empty() ||
       sdl::opaque(base)||sdl::opaque(part)))return string(part.raw);
    if(base.interleaved || sdl::isCall(base))fail("cannot merge interleaved fields");
    std::map<string,const Block*> incoming;
    for(auto& b:part.children)
        if(!incoming.emplace(sdl::identity(b,path),&b).second)fail("duplicate fragment key");
    std::set<string> used;
    string out(base.prefix);
    for(auto& b:base.children){
        auto id=sdl::identity(b,path);
        auto change=incoming.find(id);
        sdl::append(out,b.leading);
        if(change==incoming.end())sdl::append(out,b.raw);
        else{
            if(!used.insert(id).second)fail("ambiguous fragment key");
            auto& edit=*change->second;
            if(rows)sdl::append(out,edit.raw);
            else sdl::append(out,overlay(b,edit,path,false,depth+1));
        }
    }
    for(auto& b:part.children)if(!used.count(sdl::identity(b,path))){
        sdl::append(out,"\n");
        sdl::append(out,b.raw);
    }
    sdl::append(out,base.tail);
    return out;
}
static bool isImport(const Block& b){return b.open=='('&&b.head()=="include";}
static string importPath(const string& path,const string& literal){
    try{
        auto full=sdl::includeKey(path,literal);
        if(full.size()>1&&full.front()=='/'){
            auto id=canonicalPath(full.c_str());
            if(allowed(id)||(id.rfind("gem_extensions/",0)==0&&id.size()>4&&id.substr(id.size()-4)==".inc"))
                return id;
        }
    }catch(GemStatus){}
    fail("invalid static include: "+path+" -> "+literal);
}
// Keep only the first equivalent import in a scope. The arguments are part
// of the identity. Other statements, even repeated ones, remain byte-for-byte.
struct Imports {
    string location;
    std::map<string,std::set<string>> scopes;
    std::map<string,std::set<string>> positioned;
    std::set<string> targets;
};
static void position(const Block& action,Op& op,size_t i){
    if(i==action.atoms.size())return;
    op.where=action.atoms[i++];
    if(op.where=="before"||op.where=="after"){
        if(i>=action.atoms.size())fail("missing insertion anchor");
        op.anchor=literal(action.atoms[i++]);
    }else if(op.where!="first"&&op.where!="last")fail("expected first, last, before or after");
    if(i!=action.atoms.size())fail("unexpected insertion arguments");
}
static string appendBody(const string& path,const Block& parent,const Op& op,unsigned& budget,Imports* tracked,
                         std::set<string>& move){
    auto& fragment=op.payload;
    if(fragment.find("include")==string::npos)return fragment;
    auto payload=sdl::parse(fragment,budget);
    std::vector<SV> erase;
    auto visit=[&](auto&& self,const Block& scope,bool top)->void{
        std::set<string> seen;
        if(top&&op.where.empty())for(auto& c:parent.children)if(isImport(c))seen.insert(sdl::identity(c,path));
        for(auto& c:scope.children){
            if(isImport(c)){
                auto file=importPath(path,c.atoms.at(1));
                auto id=sdl::identity(c,path);
                if(top&&!op.where.empty()){
                    move.insert(id);
                    if(tracked)tracked->positioned[op.selector].insert(id);
                }
                if(tracked){
                    tracked->targets.insert(file);
                    if(top)tracked->scopes[op.selector].insert(id);
                }
                if(!seen.insert(id).second)erase.push_back(c.raw);
            }else if(!c.children.empty())self(self,c,false);
        }
    };
    visit(visit,payload,true);
    if(erase.empty())return fragment;
    string out;
    size_t pos=0;
    for(auto raw:erase){
        size_t begin=offset(fragment,raw);
        out.append(fragment,pos,begin-pos);
        pos=begin+raw.size();
    }
    out.append(fragment,pos);
    if(Lexer(out).next().empty())return {};
    return out;
}
static void appendAt(string& doc,const string& path,const Block& parent,const Op& op,unsigned& budget,Imports* tracked){
    std::set<string> move;
    auto fragment=appendBody(path,parent,op,budget,tracked,move);
    if(fragment.empty())return;
    size_t at=parent.open?offset(doc,parent.raw)+parent.raw.size()-1:doc.size();
    const Block* anchor=nullptr;
    if(op.where=="first"&&!parent.children.empty())at=offset(doc,parent.children.front().raw);
    if(!op.anchor.empty()){
        bool file=op.anchor.rfind("include:",0)==0;
        if(file){
            string target="/"+importPath(path,"\""+op.anchor.substr(8)+"\"");
            for(auto& b:parent.children){
                if(!isImport(b)||sdl::includeKey(path,b.atoms[1])!=target)continue;
                if(anchor)fail("ambiguous insertion anchor: "+op.anchor);
                anchor=&b;
            }
        }else anchor=selectChild(parent,op.anchor,"ambiguous insertion anchor: ");
        if(!anchor)fail("missing insertion anchor: "+op.anchor);
        at=offset(doc,anchor->raw)+(op.where=="after"?anchor->raw.size():0);
    }
    if(!move.empty()){
        std::vector<std::pair<size_t,size_t>> spans;
        for(auto& b:parent.children)if(isImport(b)&&move.count(sdl::identity(b,path))){
            if(anchor==&b)fail("cannot move an include relative to itself");
            spans.emplace_back(offset(doc,b.raw),b.raw.size());
        }
        for(auto it=spans.rbegin();it!=spans.rend();++it){
            if(it->first<at)at-=it->second;
            doc.erase(it->first,it->second);
        }
    }
    if(doc.size()+fragment.size()+2>maxFile)fail("invalid append size");
    doc.insert(at,"\n"+fragment+"\n");
}
static const Block* parentOf(const Block& root,const string& selector,bool optional){
    if(!selector.empty())return findNode(root,selector,optional);
    return root.children.size()==1&&root.children.front().open=='{'?&root.children.front():&root;
}
#include "arithmetic.inl"
static bool apply(string& doc,const string& path,const Op& op,unsigned& budget,Imports* tracked=nullptr){
    if(op.kind=="create"){
        if(!doc.empty())fail("create target already exists");
        doc=op.payload;
    }else{
        if(doc.empty())fail("target not found");
        auto root=sdl::parse(doc,budget);
        auto& node=*parentOf(root,op.selector,false);
        if(op.kind=="append")appendAt(doc,path,node,op,budget,tracked);
        else if(op.kind=="remove"){
            if(!node.open)fail("cannot remove a file");
            replace(doc,node.raw,"");
        }else if(op.kind=="modify"){
            auto edit=sdl::parse(op.payload,budget);
            if(!edit.atoms.empty()||edit.children.size()!=1)fail("modify requires exactly one operation");
            auto& value=edit.children.front();
            if(!node.open&&value.head()!="each_arg")fail("cannot modify the document root");
            if(arithmetic::operation(value.head()))arithmetic::field(doc,node,arithmetic::Calculation(value));
            else if(value.head()=="arg"||value.head()=="each_arg"){
                if(!arithmetic::arguments(doc,node,value))return false;
            }else if(value.head()=="value" && value.open=='{' && value.atoms.size()>1 &&
               value.children.empty() && node.open=='{' && !node.head().empty() && node.children.empty()){
                string out="{"+string(node.head());
                for(size_t i=1;i<value.atoms.size();++i)out+=" "+value.atoms[i];
                replace(doc,node.raw,out+"}");
            }else if(value.open=='{' && value.head()=="replace" && value.atoms.size()==1 &&
                     value.children.size()==1 && !value.interleaved)
                replace(doc,node.raw,string(value.children.front().raw));
            else fail("expected value, replace, add, sub, mul, div, arg or each_arg");
        }else if(op.kind=="merge"){
            auto part=sdl::parse(op.payload,budget);
            if(!part.atoms.empty())fail("expected a fragment");
            auto* parent=&root;
            bool table=path=="set/registry/unit.reg"||path=="set/panel_control/right_emplacement.set";
            if(table||path.rfind("set/stuff/",0)==0){
                if(root.children.size()!=1||root.children[0].open!='{')fail("expected one container");
                parent=&root.children.front();
                if(sdl::opaque(*parent)||sdl::opaque(part))fail("cannot merge opaque container");
                part.open=parent->open;
                part.atoms=parent->atoms;
            }
            auto merged=overlay(*parent,part,path,table||path==actionsFile);
            replace(doc,parent->raw,merged);
        }else fail("unknown operation");
    }
    check(doc);
    sdl::parse(doc,budget);
    return true;
}
} // namespace delta
