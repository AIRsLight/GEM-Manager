// Normalize only a proven one-for-one replacement: a unique local definition
// precedes a call in stock and in each layer, and at least one layer spells
// out its record(s) instead. Never hoist a definition across an include.
using LocalDefs=std::map<SV,const Block*>;
static LocalDefs localDefs(const Block& parent){
    LocalDefs defs;
    for(auto& b:parent.children){
        if(b.open!='(')continue;
        if(b.head()=="include" || b.head()=="mod")return {};
        if(b.head()!="define")continue;
        if(b.atoms.size()!=2 || b.interleaved || b.children.empty() ||
           !defs.emplace(b.atoms[1],&b).second)return {};
    }
    return defs;
}

static string instantiate(const Block& def,const Block& call,unsigned& budget){
    auto c=readCall(call.raw);
    string text;
    auto emit=[&](SV token){
        if(!budget || token.size()>budget)throw GEM_UNSUPPORTED;
        budget-=static_cast<unsigned>(token.size());
        append(text,token);
    };
    for(auto& field:def.children){
        if(field.open!='{' || opaque(field))throw GEM_UNSUPPORTED;
        Lexer lex(field.raw);
        for(auto t=lex.next();!t.empty();t=lex.next()){
            if(t=="(")throw GEM_UNSUPPORTED;
            emit(" ");
            if(t.find('%')==SV::npos){emit(t);continue;}
            bool quoted=t.front()=='"';
            auto slot=quoted?t.substr(1,t.size()-2):t;
            if(slot.size()<2 || slot.front()!='%')throw GEM_UNSUPPORTED;
            auto key=c.positional?slot:slot.substr(1);
            auto it=c.fields.find(string(key));
            if(it==c.fields.end())throw GEM_UNSUPPORTED;
            auto v=it->second.raw;
            if(!c.positional)v=v.substr(1,v.size()-2);
            Lexer value(v);
            auto atom=value.next();
            if(atom.empty() || !value.next().empty() || atom.find_first_of("{}()%")!=SV::npos)
                throw GEM_UNSUPPORTED;
            if(quoted){
                if(atom.find_first_of("\"\\")!=SV::npos)throw GEM_UNSUPPORTED;
                emit("\"");emit(atom);emit("\"");
            }else emit(atom);
        }
    }
    return text;
}

// Own the temporary text until all slices have been emitted and re-parsed.
struct Expanded {
    std::map<const Block*,string> text;
    std::map<const Block*,Block> blocks;
    struct Scope {
        LocalDefs defs;
        std::map<string,const Block*> children;
        std::map<SV,size_t> calls;
        Scope(const Block& parent,const string& path):defs(localDefs(parent)){
            if(defs.empty())return;
            for(auto& b:parent.children){
                if(isCall(b))++calls[b.head()];
                auto [it,ok]=children.emplace(identity(b,path),&b);
                if(!ok)it->second=nullptr;
            }
        }
    };

    void align(const Block& base,const Versions& changes,const string& path,Decisions& flags) {
        if(std::none_of(base.children.begin(),base.children.end(),isCall))return;
        Scope stock(base,path);
        if(stock.defs.empty())return;
        std::vector<Scope> mods;
        for(auto b:changes)mods.emplace_back(*b,path);
        unsigned budget=1024*1024;
        std::set<string> claimed;
        for(auto& call:base.children){
            if(!isCall(call) || stock.calls[call.head()]!=1)continue;
            auto def=stock.defs.find(call.head());
            if(def==stock.defs.end() || def->second>=&call)continue;
            auto id=identity(call,path);
            if(stock.children.at(id)!=&call)continue;
            std::vector<std::pair<const Block*,const Block*>> calls{{&call,def->second}};
            bool valid=true;
            bool changedDefinition=false;
            for(auto& mod:mods){
                auto d=mod.defs.find(call.head());
                if(d==mod.defs.end()){valid=false;break;}
                changedDefinition|=!(*d->second==*def->second);
                auto row=mod.children.find(id);
                if(row==mod.children.end()){
                    if(mod.calls.count(call.head())){valid=false;break;}
                    continue;
                }
                if(mod.calls[call.head()]!=1){valid=false;break;}
                auto b=row->second;
                if(!b || b->head()!=call.head() || d->second>=b){valid=false;break;}
                calls.emplace_back(b,d->second);
            }
            if(!valid || calls.size()==mods.size()+1)continue;
            try{
                std::map<const Block*,Block> pending;
                std::set<string> keys;
                for(auto [b,definition]:calls){
                    auto& src=text[b];
                    src=instantiate(*definition,*b,budget);
                    unsigned tokens=50000;
                    auto expansion=parse(src,tokens);
                    std::set<string> actual;
                    for(auto& field:expansion.children)
                        if(!actual.insert(identity(field,path)).second)throw GEM_UNSUPPORTED;
                    if(b==&call)keys=actual;
                    else if(keys!=actual)throw GEM_UNSUPPORTED;
                    pending.emplace(b,std::move(expansion));
                }
                bool literal=false;
                for(auto& k:keys){
                    if(stock.children.count(k)){valid=false;break;}
                    for(auto& mod:mods){
                        auto it=mod.children.find(k);
                        if(mod.children.count(id)){if(it!=mod.children.end())valid=false;}
                        else if(it==mod.children.end() || !it->second || mod.defs.at(call.head())>=it->second)
                            valid=false;
                        else literal=true;
                    }
                }
                if(!valid || !literal){
                    if(changedDefinition)flags.conflict(macroSite(call));
                    continue;
                }
                for(auto& k:keys)if(!claimed.insert(k).second)throw GEM_DUPLICATE;
                blocks.merge(pending);
            }catch(GemStatus e){
                if(e==GEM_DUPLICATE)throw GEM_UNSUPPORTED;
                if(e!=GEM_UNSUPPORTED)throw;
                if(changedDefinition)flags.conflict(macroSite(call));
                if(!budget)break;
            }
        }
    }
};
