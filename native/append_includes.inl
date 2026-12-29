// Final, read-only dependency walk over compiled scripts and native winners.
// Do not hold a host-owned slice across another resolver call.
namespace delta {
struct IncludeCheck {
    struct Edge {string file,id;bool top,plain;};
    Snapshot& snapshot;
    GemResolve resolve;
    void* context;
    std::map<string,std::vector<Edge>> cache;
    std::set<string> active,done;
    unsigned budget=4000000;
    size_t bytes=0,edges=0;

    string load(const string& path){
        auto it=snapshot.files.find(path);
        if(it!=snapshot.files.end())return it->second;
        GemBytes value{};
        if(resolve(context,path.c_str(),&value)!=GEM_OK)
            fail("missing or unreadable include: /"+path);
        return value.size?string(text(value)):string{};
    }
    const std::vector<Edge>& refs(const string& file){
        auto it=cache.find(file);
        if(it!=cache.end())return it->second;
        if(cache.size()>=1024)throw GEM_LIMIT;
        auto raw=load(file);
        if((bytes+=raw.size())>maxTotal)throw GEM_LIMIT;
        auto& out=cache[file];
        Lexer scan(raw);
        string stack;
        for(auto token=scan.next();!token.empty();token=scan.next()){
            if(token=="("){
                auto ahead=scan;
                if(ahead.next()=="include"){
                    auto b=sdl::read(scan,'(',0,budget);
                    if(++edges>16384)throw GEM_LIMIT;
                    out.push_back({importPath(file,b.atoms.at(1)),sdl::identity(b,file),stack.empty(),
                                   b.atoms.size()==2&&b.children.empty()});
                    continue;
                }
            }
            if(token=="{"||token=="("){
                if(stack.size()>=128)throw GEM_LIMIT;
                stack+=token=="{"?'}':')';
            }else if(token=="}"||token==")"){
                if(stack.empty()||stack.back()!=token.front())fail("unbalanced include: /"+file);
                stack.pop_back();
            }
        }
        if(!stack.empty())fail("unbalanced include: /"+file);
        return out;
    }
    void validate(const string& path){
        if(done.count(path))return;
        if(active.size()>=100)throw GEM_LIMIT;
        if(!active.insert(path).second)fail("cyclic include: /"+path);
        for(auto& e:refs(path))validate(e.file);
        active.erase(path);
        done.insert(path);
    }
    void reachable(const string& path,std::set<string>& indirect,std::set<string>& visited,unsigned depth=0){
        if(depth>=100)throw GEM_LIMIT;
        if(!visited.insert(path).second)return;
        for(auto& edge:refs(path))if(edge.top){
            indirect.insert(edge.id);
            if(edge.plain)reachable(edge.file,indirect,visited,depth+1);
        }
    }
    void finish(GemBatch& batch,const string& path,const Imports& tracked){
        if(tracked.targets.empty())return;
        auto doc=load(path);
        auto root=sdl::parse(doc,budget);
        // Only follow imports still present after later edits. Validation walks
        // nested references too. Deduplication never crosses a scope boundary.
        std::set<string> alive;
        auto find=[&](auto&& self,const Block& b)->void{
            if(isImport(b)){
                auto key=sdl::includeKey(path,b.atoms[1]);
                if(!key.empty()&&key.front()=='/'&&tracked.targets.count(key.substr(1)))alive.insert(key.substr(1));
            }else for(auto& c:b.children)self(self,c);
        };
        find(find,root);
        if(alive.empty())return;
        active.insert(path);
        for(auto& target:alive)validate(target);
        active.erase(path);
        std::map<size_t,size_t> remove;
        for(auto& [selector,ids]:tracked.scopes){
            auto parent=parentOf(root,selector,true);
            if(!parent)continue;
            std::set<string> indirect,visited,seen;
            for(auto& b:parent->children)if(isImport(b)&&b.children.empty()&&b.atoms.size()==2){
                auto first=importPath(path,b.atoms[1]);
                validate(first);
                reachable(first,indirect,visited);
            }
            for(auto& b:parent->children)if(isImport(b)){
                auto id=sdl::identity(b,path);
                if(!ids.count(id))continue;
                auto pos=tracked.positioned.find(selector);
                if(indirect.count(id)&&pos!=tracked.positioned.end()&&pos->second.count(id))
                    fail("cannot reposition an indirect include; patch its source: "+b.atoms[1]);
                if(indirect.count(id)||!seen.insert(id).second)remove.emplace(offset(doc,b.raw),b.raw.size());
            }
        }
        if(remove.empty())return;
        for(auto it=remove.rbegin();it!=remove.rend();++it)doc.erase(it->first,it->second);
        sdl::parse(doc,budget);
        auto it=snapshot.files.find(path);
        if(it!=snapshot.files.end()){
            snapshot.bytes-=it->second.size();
            snapshot.files.erase(it);
        }
        add(batch,path,doc);
    }
};
} // namespace delta
