// Structural SDL merge. Slices borrow only the caller's immutable input, never a resolver buffer.
// Whitespace/comments are trivia, but keep the selected source spelling when emitting a block.
namespace sdl {
struct Block {
    SV raw, prefix, tail, leading;
    char open = 0;
    Keys atoms;
    std::vector<Block> children;
    bool interleaved = false;
    SV head() const { return atoms.empty() ? SV{} : SV(atoms[0]); }
    bool operator==(const Block& other) const {
        return open == other.open && atoms == other.atoms && children == other.children &&
            (!(interleaved || other.interleaved) || raw == other.raw);
    }
};
using Versions = std::vector<const Block*>;

static Block read(Lexer& in, char open, unsigned depth, unsigned& budget) {
    if (depth > 96 || !budget) throw GEM_UNSUPPORTED;
    --budget;
    Block b;
    b.open = open;
    size_t start = open ? in.p-1 : in.p;
    size_t last = in.p;
    for (;;) {
        SV t = in.next();
        if (t.empty() || t == "}" || t == ")") {
            if (t != (open == '{' ? "}" : open == '(' ? ")" : "")) throw GEM_UNSUPPORTED;
            b.raw = in.s.substr(start,in.p-start);
            if (b.children.empty()) b.prefix = in.s.substr(start,last-start);
            b.tail = in.s.substr(last,in.p-last);
            if (!open && (b.children.empty() || b.interleaved || b.atoms.size() > 1 ||
                (!b.atoms.empty() && b.head() != "game_entity" && b.head() != "actor"))) throw GEM_UNSUPPORTED;
            if (open == '(' && (b.head()=="include" || b.head()=="define") &&
                (b.atoms.size()<2 || b.atoms[1].size()<3 || b.atoms[1][0]!='"')) throw GEM_UNSUPPORTED;
            return b;
        }
        if (t == "{" || t == "(") {
            size_t pos = in.p-1;
            if (b.children.empty()) b.prefix = in.s.substr(start,last-start);
            auto next = read(in,t[0],depth+1,budget);
            next.leading = in.s.substr(last,pos-last);
            b.children.push_back(std::move(next));
        } else {
            if (!budget) throw GEM_UNSUPPORTED;
            --budget;
            if (!b.children.empty()) b.interleaved = true;
            b.atoms.emplace_back(t);
        }
        last = in.p;
    }
}
static Block parse(SV data, unsigned& budget) {
    Lexer in(data);
    return read(in,0,0,budget);
}

static bool opaque(const Block& b) {
    if (b.interleaved) return true;
    if (b.open == '(') return b.head()!="define";
    auto h = lower(b.head());
    for (SV verb : {"on","##on","if","else","instructions","delay","sequence","loop","switch",
                    "case","while","random","trigger","script","do","then","event","spawn","call",
                    "call_synced","for","mod","select","command","model","skeleton","bone","animation",
                    "obstacle","extension","action","condition","weapon","slot","component","state"})
        if (h==verb) return true;
    // Don't split the arguments of a call, arithmetic expression or conditional.
    return std::any_of(b.children.begin(),b.children.end(),[](const Block& c){
        auto t=c.head();
        return c.open=='(' && (t.empty() || (t.front()!='"' && t!="include" && t!="define" && t!="mod"));
    });
}

static string includeKey(const string& path, const string& literal) {
    string name=lower(SV(literal).substr(1,literal.size()-2));
    std::replace(name.begin(),name.end(),'\\','/');
    if (name.empty() || name.find_first_of("%<>*?$")!=string::npos) return literal;
    if (name[0]!='/') name=path.substr(0,path.rfind('/')+1)+name;
    Keys parts;
    for (size_t pos=0;pos<name.size();) {
        size_t end=std::min(name.find('/',pos),name.size());
        auto part=name.substr(pos,end-pos);
        if (part=="..") {
            if (parts.empty()) throw GEM_UNSUPPORTED;
            parts.pop_back();
        } else if (!part.empty() && part!=".") parts.push_back(std::move(part));
        pos=end+1;
    }
    string result;
    for (auto& p:parts) result+="/"+p;
    return result;
}

static string identity(const Block& b,const string& path) {
    string id(1,b.open);
    auto h=b.head();
    if (b.open=='(') {
        if (h=="include") {
            id+=includeKey(path,b.atoms[1]);
            // name("x"), scale(...) etc. are part of the reference identity.
            Lexer l(b.raw);
            l.next(); l.next(); l.next();
            for(auto t=l.next();!t.empty();t=l.next()){id+='\0';id+=t;}
            return id;
        }
        id+=h;
        if (h=="define"){id+='\0';id+=b.atoms[1];}
        else if(!h.empty() && h.front()=='"'){
            // Named calls with the same template are distinct declarations, not repetitions.
            Lexer l(b.raw);l.next();l.next();
            int nesting=0;
            for(auto arg=l.next();!arg.empty();arg=l.next()){
                if(nesting==0 && arg=="name"){
                    if(l.next()!="(")break;
                    auto value=l.next();
                    if(!value.empty() && value!=")" && l.next()==")"){
                        id="(name";id+='\0';id+=value;
                    }
                    break;
                }
                if(arg=="(" || arg=="{")++nesting;
                if(arg==")" || arg=="}")--nesting;
            }
        }
        return id;
    }
    if (h.empty()) return id;
    id+= h.front()=='"' ? string(h) : lower(h);
    if (b.atoms.size()>1) {
        auto k=lower(h);
        if (k=="extender" || k=="item" || k=="place" || k=="volume" || k=="bone" ||
            k=="visor" || k=="component" || k=="slot" || k=="weapon" || k=="profile" ||
            k=="state" || k=="on" || k=="##on" || k=="event" || k=="tag" || k=="animation" ||
            k=="\"fortifications\""){
            id+='\0';id+=b.atoms[1];
        }
    }
    return id;
}

static void append(string& out, SV part) {
    if (part.size()>maxFile-out.size()) throw GEM_UNSUPPORTED;
    out+=part;
}
static string tags(const Block& base,const Versions& changes) {
    auto tokens=[](const Block& src){
        Keys keys;
        std::set<string> unique;
        if(!src.children.empty())throw GEM_UNSUPPORTED;
        for(size_t i=1;i<src.atoms.size();++i){
            const auto& tag=src.atoms[i];
            if(tag.size()<3 || tag[0]!='"'|| tag.find_first_of(" \t%")!=string::npos)
                throw GEM_UNSUPPORTED;
            if(unique.insert(tag).second)keys.push_back(tag);
        }
        return keys;
    };
    Keys original=tokens(base), order=original;
    std::set<string> stock(original.begin(),original.end()), skipped;
    for(auto c:changes){
        Keys active=tokens(*c);
        std::set<string> current(active.begin(),active.end());
        for(auto& t:stock)if(!current.count(t))skipped.insert(t);
        order=insert_missing(active,order);
    }
    string out="{"+string(changes.back()->head());
    std::set<string> written;
    for(auto& t:order)if(!skipped.count(t)){
        string positive=t[1]=='-'?"\""+t.substr(2):t;
        if(!written.insert(positive).second)throw GEM_UNSUPPORTED;
        append(out," ");append(out,t);
    }
    append(out,"}");
    return out;
}

static bool same(const Versions& a,const Versions& b) {
    return a.size()==b.size() && std::equal(a.begin(),a.end(),b.begin(),
        [](auto x,auto y){return *x==*y;});
}
// Use the last provider's backbone. Insert earlier additions immediately after the
// previous shared reference, so two additions at the same anchor run low to high.
static Keys includeOrder(const Keys& previous,const Keys& higher){
    std::set<string> inHigher(higher.begin(),higher.end());
    std::map<string,Keys> after;
    string anchor;
    for(auto& k:previous){
        if(inHigher.count(k))anchor=k;
        else after[anchor].push_back(k);
    }
    Keys result=std::move(after[""]);
    for(auto& k:higher){
        result.push_back(k);
        auto found=after.find(k);
        if(found!=after.end())result.insert(result.end(),found->second.begin(),found->second.end());
    }
    return result;
}

#include "macro.inl"
#include "expand.inl"

// Keep ordered statements and interleaved %slots in place. Only replace an
// existing argument list, or a whole direct Action field inside a definition.
static string merge(const Block&,const Versions&,const string&,unsigned,Decisions&);
static string fixedLayout(const Block& base,const Versions& edits,const string& path,
                          unsigned depth,Decisions& flags){
    // Block::leading starts after the last token. Interleaved atoms such as
    // %d or "else" are part of the gap, not leading whitespace.
    auto gap=[](const Block& b,size_t i){
        auto start=i ? b.children[i-1].raw.data()+b.children[i-1].raw.size() : b.raw.data();
        auto end=i<b.children.size() ? b.children[i].raw.data() : b.raw.data()+b.raw.size();
        return SV(start,static_cast<size_t>(end-start));
    };
    auto sameLayout=[&](const Block& b){
        if(base.open!=b.open || base.atoms!=b.atoms || base.children.size()!=b.children.size())return false;
        auto sameTokens=[](SV a,SV b){
            Lexer x(a),y(b);
            for(;;){
                auto t=x.next();
                if(t!=y.next())return false;
                if(t.empty())return true;
            }
        };
        for(size_t i=0;i<b.children.size();++i){
            const auto &a=base.children[i],&c=b.children[i];
            if(!sameTokens(gap(base,i),gap(b,i))||identity(a,path)!=identity(c,path))return false;
        }
        return sameTokens(gap(base,base.children.size()),gap(b,b.children.size()));
    };
    auto winner=[&](){flags.conflict(macroSite(base));return string(edits.back()->raw);};
    if(base.open!='{' || depth>96 || base.children.empty() ||
       (lower(base.head())!="action" && std::none_of(base.children.begin(),base.children.end(),isCall)) ||
       !std::all_of(edits.begin(),edits.end(),[&](auto b){return sameLayout(*b);}))return winner();
    bool action=base.open=='{' && lower(base.head())=="action" && base.atoms.size()>=2 &&
        base.atoms[1].find('%')!=string::npos;
    std::set<string> used;
    string out;
    for(size_t i=0;i<base.children.size();++i){
        const auto& field=base.children[i];
        if(!used.insert(identity(field,path)).second)return winner();
        Versions changes;
        for(auto b:edits)if(!(b->children[i]==field))changes.push_back(&b->children[i]);
        append(out,gap(base,i));
        if(changes.empty())append(out,field.raw);
        else if(isCall(field) || (action && field.open=='{'))
            append(out,merge(field,changes,path,depth+1,flags));
        else return winner();
    }
    append(out,gap(base,base.children.size()));
    return out;
}

static string merge(const Block& base,const Versions& changes,const string& path,unsigned depth,Decisions& flags){
    auto& top=*changes.back();
    if(changes.size()==1 || std::all_of(changes.begin(),changes.end(),[&](auto p){return *p==top;}))
        return string(top.raw);
    if(base.open=='{' && lower(base.head())=="props"){
        try{return tags(base,changes);}catch(GemStatus e){if(e!=GEM_UNSUPPORTED)throw;flags.conflict();return string(top.raw);}
    }
    if(isCall(base))return mergeCalls(base,changes,flags);
    if(opaque(base))return fixedLayout(base,changes,path,depth,flags);
    for(auto v:changes) {
        if(v->open!=base.open || opaque(*v) || v->atoms!=base.atoms){flags.conflict(macroSite(base));return string(top.raw);}
    }
    // A changed root type cannot be represented as two independent additions.
    if(!base.open && base.children.size()==1 && base.children.front().open=='{'){
        auto id=identity(base.children.front(),path);
        for(auto v:changes)if(v->children.size()!=1 || identity(v->children.front(),path)!=id)
            throw GEM_UNSUPPORTED;
    }
    if(base.children.empty() && top.children.empty())return string(top.raw);
    if(depth>96)throw GEM_UNSUPPORTED;
    // Ordered, scoped identities; never erase repeated elements by putting them in a dictionary.
    using Groups=std::map<string,Versions>;
    std::vector<Groups> rows;
    std::vector<Keys> orders;
    std::map<string,size_t> maximum;
    Expanded expanded;
    expanded.align(base,changes,path,flags);
    auto index=[&](const Block& block){
        auto& row=rows.emplace_back();
        auto& order=orders.emplace_back();
        auto record=[&](const Block& c){
            auto id=identity(c,path);
            auto& group=row[id];
            group.push_back(&c);
            maximum[id]=std::max(maximum[id],group.size());
            id+='\0';id+=std::to_string(group.size());
            order.push_back(std::move(id));
        };
        for(auto& c:block.children){
            auto it=expanded.blocks.find(&c);
            if(it==expanded.blocks.end())record(c);
            else for(auto& field:it->second.children)record(field);
        }
    };
    index(base);
    for(auto v:changes)index(*v);
    std::map<string,Versions> selected;
    std::map<string,string> replacements;
    for(auto& [id,n]:maximum){
        const Versions empty;
        auto group=[&](size_t i)->const Versions&{
            auto it=rows[i].find(id);
            return it==rows[i].end()?empty:it->second;
        };
        auto& stock=group(0);
        auto chosen=&stock;
        Versions edits;
        bool deleted=false;
        for(size_t i=1;i<rows.size();++i){
            auto& g=group(i);
            if(same(stock,g))continue;
            if(g.empty()){
                if(!edits.empty())flags.conflict(macroSite(*edits.back()));
                edits.clear();
                deleted=true;
            }else if(n==1){
                if(deleted)flags.conflict(macroSite(*g.front()));
                edits.push_back(g.front());
                deleted=false;
            }
            chosen=&g;
        }
        selected.emplace(id,*chosen);
        // Repeated IDs are an indivisible sequence. Do not guess positions after insertion/removal.
        if(n>1){
            for(size_t i=1;i<rows.size();++i)if(!same(group(i),stock)&&!same(group(i),*chosen)){
                if(!depth)throw GEM_UNSUPPORTED;
                flags.conflict(macroSite(base));return string(top.raw);
            }
            continue;
        }
        if(edits.size()<2)continue;
        if(!stock.empty()){
            if(base.open=='(' && base.head()=="define" && stock.front()->open=='{'){
                Decisions field;
                replacements[id]=merge(*stock.front(),edits,path,depth+1,field);
                if(field.partial){
                    if(field.notes.empty())flags.conflict(macroSite(base)+" / "+string(stock.front()->head()));
                    else flags.absorb(field);
                }
            }else replacements[id]=merge(*stock.front(),edits,path,depth+1,flags);
        }else if(edits.front()->open=='{' && (lower(edits.front()->head())=="inventory"||
                lower(edits.front()->head())=="box" || (lower(edits.front()->head())=="extender" &&
                edits.front()->atoms.size()==2 && edits.front()->atoms[1]=="\"inventory\""))){
            Block blank;blank.open='{';blank.atoms=edits.front()->atoms;
            replacements[id]=merge(blank,edits,path,depth+1,flags);
        }else if(!std::all_of(edits.begin(),edits.end(),[&](auto p){return *p==*edits.back();})){
            flags.conflict(macroSite(*edits.back()));
        }
    }
    bool onlyIncludes=!maximum.empty()&&std::all_of(maximum.begin(),maximum.end(),
        [](const auto& p){return p.first.rfind("(/",0)==0;});
    Keys order=orders.front();
    for(size_t i=1;i<orders.size();++i){
        auto& desired=orders[i];
        if(onlyIncludes){order=includeOrder(order,desired);continue;}
        std::map<string,size_t> pos;
        for(size_t j=0;j<desired.size();++j)pos[desired[j]]=j;
        size_t last=0;bool moved=false;
        for(auto& k:order){
            auto it=pos.find(k);
            if(it==pos.end())continue;
            if(it->second<last){moved=true;break;}
            last=it->second+1;
        }
        order=moved?insert_missing(desired,order):insert_missing(order,desired);
    }
    string out(top.prefix);
    std::map<string,size_t> used;
    for(auto& token:order){
        string id=token.substr(0,token.rfind('\0'));
        auto& g=selected.at(id);
        auto& i=used[id];
        if(i>=g.size())continue;
        const Block& child=*g[i++];
        if(child.leading.empty()&&!out.empty())append(out,"\n");
        else append(out,child.leading);
        auto it=replacements.find(id);
        append(out,it==replacements.end()?child.raw:SV(it->second));
    }
    append(out,top.tail);
    return out;
}

static GemStatus run(GemBatch& batch,const string& path,SV source,const GemBytes* layers,uint32_t count){
    unsigned budget=600000;
    auto original=parse(source,budget);
    uint64_t bytes=source.size();
    std::vector<Block> docs;docs.reserve(count);
    Versions changed;
    for(uint32_t i=0;i<count;++i){
        bytes+=layers[i].size;
        if(bytes>maxTotal)throw GEM_UNSUPPORTED;
        auto& b=docs.emplace_back(parse(text(layers[i]),budget));
        if(!(b==original))changed.push_back(&b);
    }
    if(changed.empty())return GEM_PASS;
    Decisions flags;
    string result=merge(original,changed,path,0,flags);
    unsigned limit=600000;
    auto output=parse(result,limit);
    flags.commit(batch,path);
    if(output==docs.back())return GEM_PASS;
    if(text(layers[count-1]).substr(0,3)=="\xef\xbb\xbf")result.insert(0,"\xef\xbb\xbf");
    add(batch,path,result);
    return GEM_OK;
}
} // namespace sdl
