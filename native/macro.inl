// Macro calls are argument lists, not child statements. Preserve raw argument
// payloads (including nested GEM, %parameters and empty lists) for the game.
struct Decisions {
    bool partial=false;
    string notes;
    void conflict(SV site={}) {
        partial=true;
        if(site.empty() || notes.size()>=2048)return;
        string line(site.substr(0,180));
        for(auto& c:line)if(static_cast<unsigned char>(c)<32)c=' ';
        if(site.size()>180){
            // Don't truncate a UTF-8 identifier in the middle of a codepoint.
            while(!line.empty() && (static_cast<unsigned char>(site[line.size()])&192)==128)line.pop_back();
            line+="...";
        }
        if(!notes.empty())notes+='\n';
        notes+=line;
    }
    void absorb(const Decisions& other){
        partial|=other.partial;
        size_t start=0;
        while(start<other.notes.size()){
            auto end=std::min(other.notes.find('\n',start),other.notes.size());
            conflict(SV(other.notes).substr(start,end-start));
            start=end+1;
        }
    }
    void commit(GemBatch& batch,const string& path) const {
        if(partial)batch.next->partial.insert(path);
        if(!notes.empty())batch.next->macroNotes[path]=notes;
    }
};

static bool isCall(const Block& b){
    return b.open=='(' && !b.head().empty() && b.head().front()=='"';
}
static string macroSite(const Block& b){
    if(isCall(b))return string(b.head());
    if(b.open=='(' && b.head()=="define")return "define "+b.atoms[1];
    return {};
}

struct Argument {
    SV raw;
    string signature;
};
struct Call {
    SV head;
    bool positional=false;
    Keys order;
    std::map<string,Argument> fields;
    string label() const {
        auto name=fields.find("name");
        string result=head.size()<=100?string(head):"\"...\"";
        if(name!=fields.end())result+=" name"+(name->second.raw.size()<=80?string(name->second.raw):"(...)");
        return result;
    }
};
static Call readCall(SV raw) {
    Lexer in(raw);
    Call c;
    if(in.next()!="(")throw GEM_UNSUPPORTED;
    c.head=in.next();
    if(c.head.size()<3 || c.head.front()!='"' || c.head.find('%')!=SV::npos)throw GEM_UNSUPPORTED;
    auto k=in.next();
    c.positional=k=="args";
    if(c.positional)k=in.next();
    for(;k!=")";k=in.next()){
        if(k.empty() || c.order.size()>=256)throw GEM_UNSUPPORTED;
        string id;
        Argument arg;
        if(c.positional){
            if(k=="(" || k=="{" || k=="}")throw GEM_UNSUPPORTED;
            id="%"+std::to_string(c.order.size());
            arg={k,string(k)};
        }else{
            if(k.size()>128 || k.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ_0123456789-")!=SV::npos ||
               in.next()!="(")throw GEM_UNSUPPORTED;
            id=string(k);
            size_t start=in.p-1;
            unsigned depth=1;
            while(depth){
                auto t=in.next();
                if(t.empty())throw GEM_UNSUPPORTED;
                if(t=="(")++depth;
                if(t==")")--depth;
                arg.signature+=t;
                arg.signature+='\0';
            }
            arg.raw=raw.substr(start,in.p-start);
        }
        if(!c.fields.emplace(id,std::move(arg)).second)throw GEM_UNSUPPORTED;
        c.order.push_back(std::move(id));
    }
    if(!in.next().empty())throw GEM_UNSUPPORTED;
    return c;
}

static string mergeCalls(const Block& base,const Versions& changes,Decisions& flags) {
    string site;
    try{
        auto stock=readCall(base.raw);
        site=stock.label();
        std::vector<Call> rows;
        Keys order=stock.order;
        for(auto b:changes){
            auto& c=rows.emplace_back(readCall(b->raw));
            if(c.head!=stock.head || c.positional!=stock.positional ||
                (c.positional && c.order.size()!=stock.order.size()))throw GEM_UNSUPPORTED;
            order=insert_missing(c.order,order);
        }
        string out="("+string(stock.head);
        if(stock.positional)out+=" args";
        for(auto& key:order){
            auto value=[&](const Call& c)->const Argument*{
                auto it=c.fields.find(key);
                return it==c.fields.end()?nullptr:&it->second;
            };
            auto equal=[](const Argument* a,const Argument* b){
                return a==b || (a && b && a->signature==b->signature);
            };
            auto original=value(stock),selected=original;
            bool collision=false;
            for(auto& row:rows){
                auto arg=value(row);
                if(equal(arg,original))continue;
                if(key=="name")throw GEM_UNSUPPORTED;
                if(selected!=original && !equal(selected,arg))collision=true;
                selected=arg;
            }
            if(collision)flags.conflict(site+" / "+key);
            if(!selected)continue;
            append(out," ");
            if(!stock.positional)append(out,key);
            append(out,selected->raw);
        }
        append(out,")");
        readCall(out);
        return out;
    }catch(GemStatus e){
        if(e!=GEM_UNSUPPORTED)throw;
        flags.conflict(site.empty()?base.head():SV(site));
        return string(changes.back()->raw);
    }
}
