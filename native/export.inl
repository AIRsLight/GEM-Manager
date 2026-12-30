// Convert a full script against the installed game. Never infer a selector by
// ordinal: unrelated mods may insert statements before the target.
namespace exporter {
using sdl::Block;
static bool clean(SV s){
    return !s.empty() && s.size()<=512 && s.find_first_of(":/\\\"\r\n\t")==SV::npos;
}
static string selector(const Block& b,size_t count){
    auto head=delta::token(b.head());
    if(!clean(head))throw GEM_UNSUPPORTED;
    string step(head);
    if(sdl::isCall(b)){
        auto c=sdl::readCall(b.raw);
        auto name=c.fields.find("name");
        if(name!=c.fields.end()){
            Lexer arg(name->second.raw);
            arg.next();
            auto value=delta::token(arg.next());
            if(!clean(value)||arg.next()!=")")throw GEM_UNSUPPORTED;
            return step+":"+string(value);
        }
    }else if(b.atoms.size()>=2 && (count>1||b.head()=="define"||
          sdl::identity(b,"").find('\0')!=string::npos)){
        auto name=delta::token(b.atoms[1]);
        if(!clean(name))throw GEM_UNSUPPORTED;
        return step+":"+string(name);
    }
    if(count>1)throw GEM_UNSUPPORTED;
    return step;
}
struct Generator {
    string key;
    std::vector<delta::Op> edits;
    unsigned budget=200000;
    void add(string kind,string path,string value={}){
        if(edits.size()>=128||path.size()>1024)throw GEM_UNSUPPORTED;
        edits.push_back({1,std::move(kind),std::move(path),std::move(value),{}});
    }
    void compare(const Block& a,const Block& b,const string& path){
        if(a==b)return;
        if(a.open!=b.open||a.atoms!=b.atoms||a.interleaved||b.interleaved||sdl::isCall(a)||
           (a.open=='('&&a.head()!="define")){
            if(path.empty())throw GEM_UNSUPPORTED;
            if(a.open=='{'&&b.open=='{'&&a.head()==b.head()&&a.children.empty()&&
               b.children.empty()&&b.atoms.size()>=2){
                string v="{value";
                for(size_t i=1;i<b.atoms.size();++i)v+=" "+b.atoms[i];
                add("modify",path,v+"}");
            }else add("modify",path,"{replace "+string(b.raw)+"}");
            return;
        }
        std::map<string,size_t> counts;
        std::map<string,std::vector<const Block*>> old,next;
        for(auto& child:a.children){
            ++counts[string(delta::token(child.head()))];
            old[sdl::identity(child,key)].push_back(&child);
        }
        for(auto& child:b.children)next[sdl::identity(child,key)].push_back(&child);
        for(auto& pair:old){
            auto& left=pair.second;
            auto& right=next[pair.first];
            if(sdl::same(left,right))continue;
            if(left.size()!=1||right.size()>1)throw GEM_UNSUPPORTED;
            auto& child=*left.front();
            auto step=selector(child,counts.at(string(delta::token(child.head()))));
            string target=path.empty()?step:path+"/"+step;
            if(right.empty())add("remove",target);
            else compare(child,*right.front(),target);
        }
        string extra;
        bool hasEarlierSibling=false;
        auto flush=[&](const Block* before){
            if(extra.empty())return;
            add("append",path.empty()?"/":path,std::move(extra));
            extra.clear();
            auto& op=edits.back();
            if(!before)return;
            if(!hasEarlierSibling){op.where="first";return;}
            op.where="before";
            if(delta::isImport(*before)){
                auto name=delta::importPath(key,before->atoms[1]);
                op.anchor="include:/"+name;
            }else op.anchor=selector(*before,counts.at(string(delta::token(before->head()))));
            if(op.anchor.size()>1024)throw GEM_UNSUPPORTED;
        };
        for(auto& child:b.children){
            if(old.count(sdl::identity(child,key))){
                flush(&child);
                hasEarlierSibling=true;
                continue;
            }
            sdl::append(extra,"\n            ");
            sdl::append(extra,child.raw);
        }
        flush(nullptr);
    }
    string run(SV original,SV mod,bool linked){
        auto base=sdl::parse(original,budget);
        auto desired=sdl::parse(mod,budget);
        if(base==desired)return {};
        compare(base,desired,"");
        if(edits.empty())throw GEM_UNSUPPORTED;
        string result=linked?"{patch\n":"    {patch \"/"+key+"\"\n";
        string current(original);
        budget=4000000;
        for(auto& op:edits){
            delta::apply(current,key,op,budget);
            sdl::append(result,(linked?"    {":"        {")+op.kind+" \""+op.selector+"\"");
            if(!op.where.empty())sdl::append(result," "+op.where);
            if(!op.anchor.empty())sdl::append(result," \""+op.anchor+"\"");
            if(!op.payload.empty())sdl::append(result," "+op.payload);
            sdl::append(result,"}\n");
        }
        if(!(sdl::parse(current,budget)==desired))throw GEM_UNSUPPORTED;
        sdl::append(result,linked?"}\n":"    }\n");
        return result;
    }
};
}
static int exportPatch(const char* path,GemBytes original,GemBytes mod,char* out,uint32_t capacity,bool linked){
    if(!path||!out||!capacity)return GEM_INVALID;
    try{
        exporter::Generator g;
        g.key=delta::target("/"+string(path));
        string result=g.run(text(original),text(mod),linked);
        if(result.empty())return GEM_PASS;
        if(result.size()>capacity)return GEM_UNSUPPORTED;
        std::copy(result.begin(),result.end(),out);
        return static_cast<int>(result.size());
    }catch(...){return GEM_UNSUPPORTED;}
}
int gem_export_patch(const char* path,GemBytes original,GemBytes mod,char* out,uint32_t capacity){
    return exportPatch(path,original,mod,out,capacity,false);
}
int gem_export_rule(const char* path,GemBytes original,GemBytes mod,char* out,uint32_t capacity){
    return exportPatch(path,original,mod,out,capacity,true);
}
int gem_compare_script(GemBytes a,GemBytes b){
    try{
        unsigned budget=600000;
        return sdl::parse(text(a),budget)==sdl::parse(text(b),budget)?GEM_OK:GEM_UNSUPPORTED;
    }catch(...){return GEM_UNSUPPORTED;}
}
