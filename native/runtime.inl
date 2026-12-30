// Synchronous rebuild from one raw mount inventory. No file watching or host locks
// during reads: another Apply can supersede an in-flight rebuild.
namespace {
GemBytes asBytes(const string& value) {
    return {value.data(), static_cast<uint32_t>(value.size())};
}

string mergeAlias(SV name) {
    if (name == "interaction_entity") return string(entityEntry);
    if (name == "terrain_effects") return "set/interaction_terrain/effects.set";
    if (name == "vision") return "set/vision/vision.set";
    if (name == "unit_registry") return "set/registry/unit.reg";
    if (name == "right_emplacement") return "set/panel_control/right_emplacement.set";
    throw GEM_INVALID;
}

using Providers = std::vector<uint32_t>;
struct Copies {
    string base;
    std::vector<string> sources;
    std::vector<GemBytes> slices;
    GemBytes stock{};
};

// Inventory fields form a second keyed level even when the item is new.
GemStatus mergeItem(GemBatch& batch, const string& path, const Copies& docs) {
    unsigned remaining = 100000;
    auto parse = [&](SV raw) {
        Node item = document(raw,remaining);
        if (item.head != "item") throw GEM_UNSUPPORTED;
        auto inventory = std::find_if(item.children.begin(),item.children.end(),
            [](auto& field) {return field.name() == "inventory";});
        if (inventory == item.children.end() || inventory->head != "inventory" ||
            inventory->children.empty()) throw GEM_UNSUPPORTED;
        for (auto& child : item.children) {
            if (child.name() != "inventory" && !child.children.empty()) throw GEM_UNSUPPORTED;
            for (auto& field : child.children)
                if (!field.children.empty()) throw GEM_UNSUPPORTED;
        }
        return item;
    };
    Node base = docs.stock.data ? parse(docs.base) : Node{"item", {Node{"inventory",{}}}};
    std::vector<Node> nodes;
    for (auto doc : docs.slices) nodes.push_back(parse(text(doc)));
    Row versions;
    for (auto& node : nodes) versions.push_back(&node);
    Node result = combine(base,versions);
    if (result == nodes.back()) return GEM_PASS;
    string out;
    result.write(out);
    out += '\n';
    if (!(parse(out) == result)) throw GEM_UNSUPPORTED;
    add(batch,path,out);
    return GEM_OK;
}

} // namespace
#include "building.inl"
#include "extensions.inl"
#include "append_includes.inl"
namespace {
struct Mounts {
    GemReadLayer read;
    void* context;
    GemReport& report;
    std::map<string, Providers> files;
    std::map<string,delta::Imports> imports;
    size_t total = 0;
    Mounts(GemReadLayer reader,void* ctx,GemReport& stats):read(reader),context(ctx),report(stats){}

    delta::Plans plans;
    GemExpand expand=nullptr;
    std::set<string> created;
    unsigned expansions=0;
    std::set<string> nativeOnly;
    std::map<string,std::set<uint32_t>> nativeFallbacks;
    std::set<string> shadowed;
    static bool missionSelector(SV name){
        return name.substr(0,4)=="map/"||name.substr(0,6)=="regex:";
    }
    // The host matches only indexed mission paths. Preserve regex escapes such
    // as \D; glob paths, like exact resource keys, are case-normalized here.
    static string missionPattern(const string& name){
        if(name.rfind("regex:",0)==0){
            if(name.size()==6||std::any_of(name.begin(),name.end(),[](unsigned char c){return c<32||c>126;}))
                delta::fail("invalid mission regex");
            return name;
        }
        auto pattern=lower(name);
        if(pattern.rfind("map/",0)!=0||pattern.find_first_not_of("abcdefghijklmnopqrstuvwxyz0123456789_./-!()[]+ *?")!=string::npos)
            delta::fail("invalid mission pattern");
        return pattern;
    }
    static bool isPattern(const string& name){
        return name.rfind("regex:",0)==0||name.find_first_of("*?")!=string::npos;
    }
    std::vector<string> scriptTargets(uint32_t layer,const string& name,bool copiesOnly){
        if(!expand)delta::fail("script patterns require host expansion");
        if(++expansions>512)delta::fail("too many script patterns");
        if(std::any_of(name.begin(),name.end(),[](unsigned char c){return c<32||c>126;}))
            delta::fail("invalid script pattern");
        std::vector<const char*> extra;
        if(!copiesOnly)for(auto& path:created)extra.push_back(path.c_str());
        GemLayer matches{};
        if(expand(context,layer,name.c_str(),copiesOnly?1:0,
                  {extra.data(),static_cast<uint32_t>(extra.size())},&matches)!=GEM_OK)
            delta::fail("script pattern expansion failed");
        if(matches.count>maxScripts||(matches.count&&!matches.paths))delta::fail("script match limit");
        if(!copiesOnly&&!matches.count)delta::fail("no matching scripts: "+name);
        std::vector<string> paths;
        for(uint32_t i=0;i<matches.count;++i){
            auto path=key(matches.paths[i]);
            if(path==placementPath||(!paths.empty()&&path<=paths.back()))delta::fail("invalid script match: "+path);
            paths.push_back(std::move(path));
        }
        return paths;
    }
    // Project the author's compatibility copies out of THIS layer only. Walk
    // conditional declarations too: an inactive edit must not leak via resource/.
    void preferExtension(uint32_t layer,const sdl::Block& root,const std::vector<string>& linked){
        bool automatic=false;
        std::set<string> targets;
        auto exact=[](const string& raw){
            if(raw.empty()||raw.front()!='/'||raw.find('\\')!=string::npos)
                delta::fail("expected absolute fallback path");
            auto path=canonicalPath(raw.c_str());
            if(!allowed(path)&&!((path.rfind("map/single/",0)==0||path.rfind("map/multi/",0)==0)
                &&path.size()>3&&path.substr(path.size()-3)==".mi"))delta::fail("unsupported fallback path: "+path);
            return path;
        };
        for(auto& row:root.children)if(row.head()=="prefer_extension"){
            if(row.open!='{'||row.atoms.size()>2||!row.children.empty())delta::fail("invalid prefer_extension");
            if(row.atoms.size()==1)automatic=true;
            else targets.insert(exact(delta::literal(row.atoms[1])));
        }
        if(automatic){
            targets.insert(linked.begin(),linked.end());
            auto collectTargets=[&](auto&& self,const sdl::Block& row)->void{
                if(row.head()=="when"){
                    for(size_t i=1;i<row.children.size();++i)self(self,row.children[i]);
                    return;
                }
                if(row.head()=="prefer_extension")return;
                if(row.atoms.size()!=2)delta::fail("invalid extension target");
                auto name=delta::literal(row.atoms[1]);
                if(row.head()=="mission")targets.insert(missionPattern(name));
                else if((row.head()=="patch"||row.head()=="merge")&&isPattern(name)){
                    auto paths=scriptTargets(layer,name,true);
                    targets.insert(paths.begin(),paths.end());
                }
                else if(row.head()=="merge")targets.insert(delta::scopePath(name));
                else if(row.head()=="patch"||row.head()=="create")targets.insert(delta::target(name));
                else delta::fail("unknown declaration");
            };
            for(auto& row:root.children)collectTargets(collectTargets,row);
        }
        for(auto& path:targets){
            if(nativeOnly.count(path))continue;
            if(missionSelector(path)){
                nativeFallbacks[path].insert(layer);
                continue;
            }
            auto it=files.find(path);
            if(it==files.end()||it->second.empty()||it->second.back()!=layer)continue;
            it->second.pop_back();
            if(it->second.empty())files.erase(it);
            nativeFallbacks[path].insert(layer);
            shadowed.insert(path);
        }
    }
    GemQuery query=nullptr;
    std::map<uint32_t,std::pair<uint32_t,uint32_t>> conditions;
    bool record(uint32_t id,bool hit){
        auto& n=conditions[id];
        ++(hit?n.first:n.second);
        return hit;
    }
    std::vector<MissionRule> missions;
    std::map<string,std::set<uint32_t>> contributors;
    string location;
    unsigned steps=0;
    size_t payloadBytes=0;
    // All declarations in a sidecar are bound to the filename, including
    // inside inactive guards. Never infer a target from a payload or an include.
    static void bindFile(sdl::Block& row,const string& path){
        if(row.head()=="when"){
            for(size_t i=1;i<row.children.size();++i)bindFile(row.children[i],path);
            return;
        }
        bool mission=path.rfind("map/",0)==0;
        if(row.open!='{'||row.atoms.size()!=1||row.children.empty()||
            (mission?row.head()!="mission":row.head()!="patch"&&row.head()!="merge"&&row.head()!="create"))
            delta::fail("expected a declaration without a target; the file targets /"+path);
        row.atoms.push_back("\""+string(mission?"":"/")+path+"\"");
    }
    void manifest(uint32_t layer,const std::set<string>& inputs,const std::vector<string>& linked,const string& pathKey){
        bool global=pathKey.empty();
        string fileKey=global?"extensions/manifest.gem":"extensions/"+pathKey+".gem";
        location="#"+std::to_string(layer)+" "+fileKey;
        GemBytes bytes{};
        if(fetch(layer,fileKey.c_str(),&bytes)!=GEM_OK)throw GEM_INVALID;
        // Resolver buffers expire on the next read. Own this text while reading fragments.
        string raw(text(bytes));
        unsigned budget=100000;
        auto doc=sdl::parse(raw,budget);
        if(!doc.atoms.empty()||(global&&doc.children.size()!=1))delta::fail("invalid extension document");
        auto& root=global?doc.children.front():doc;
        if(global&&(root.open!='{'||root.head()!="extension"||root.atoms.size()!=1||root.interleaved))
            delta::fail("expected {extension ...}");
        auto prefix=location;
        // Catch obsolete declarations even inside inactive conditional branches.
        auto rejectLegacy=[&](auto&& self,const sdl::Block& row)->void{
            if(row.head()=="register")delta::fail("register removed: use patch + append (include ...) instead");
            if(row.head()=="create"&&row.atoms.size()==2&&isPattern(delta::literal(row.atoms[1])))
                delta::fail("create requires an exact path");
            if(row.head()=="when")for(size_t i=1;i<row.children.size();++i)self(self,row.children[i]);
        };
        for(auto& row:root.children)rejectLegacy(rejectLegacy,row);
        if(global)preferExtension(layer,root,linked);
        else for(auto& row:root.children)bindFile(row,pathKey);
        auto fragment=[&](const sdl::Block& row){
            if(row.children.size()!=1)delta::fail("expected {file \"...\"}");
            auto& f=row.children.front();
            if(f.open!='{'||f.head()!="file"||f.atoms.size()!=2||!f.children.empty())
                delta::fail("expected {file \"...\"}");
            return delta::literal(f.atoms[1]);
        };
        auto queue=[&](std::vector<delta::Op>& dest,string op,string selector,string payload){
            if(++steps>16384)delta::fail("expanded script operation limit (16384)");
            if((payloadBytes+=payload.size())>maxTotal)throw GEM_LIMIT;
            dest.push_back({layer,std::move(op),std::move(selector),std::move(payload),location});
        };
        auto lookup=[&](const sdl::Block& b,string arg){
            if(b.head()=="config")return delta::configured(b,arg,layer,query,context);
            if(b.atoms.size()!=2||(b.head()!="mod"&&b.head()!="before"&&b.head()!="file"))
                delta::fail("expected mod, before, file or config at extension level");
            if(b.head()=="file"){
                if(arg.front()!='/'||arg.find('\\')!=string::npos||arg.find("//")!=string::npos)
                    delta::fail("expected /resource-relative/file");
                arg=canonicalPath(arg.c_str());
                auto p=plans.find(arg);
                if(p!=plans.end())for(auto& op:p->second)if(op.kind=="create")return true;
            }
            if(!query)delta::fail("condition requires host query");
            bool masked=b.head()=="file"&&shadowed.count(arg);
            if(masked&&files.count(arg)&&!files.at(arg).empty())return true;
            int result=query(context,layer,masked?"stock":b.atoms.front().c_str(),asBytes(arg));
            if(result!=0&&result!=1)delta::fail("invalid condition argument: "+arg);
            return result==1;
        };
        auto guard=[](const sdl::Block& row){
            if(row.open!='{'||row.atoms.size()!=1||row.interleaved||row.children.size()<2)
                delta::fail("expected {when {condition ...} {operation ...} ...}");
        };
        auto actions=[&](auto&& self,const sdl::Block& row,size_t first,std::vector<delta::Op>& dest)->void{
            auto parent=location;
            for(size_t i=first;i<row.children.size();++i){
                auto& action=row.children[i];
                location=parent+" / "+string(action.head());
                if(action.head()=="when"){
                    guard(action);
                    queue(dest,"when","",string(action.children.front().raw));
                    self(self,action,1,dest.back().branch);
                    continue;
                }
                bool append=action.head()=="append",remove=action.head()=="remove";
                if(action.open!='{'||(!append&&!remove&&action.head()!="modify")||
                   (!append&&action.atoms.size()!=2)||
                   (remove&&!action.children.empty()))delta::fail("invalid patch operation");
                bool named=action.atoms.size()>1&&action.atoms[1].front()=='"';
                if(!append&&!named)delta::fail("expected quoted selector");
                string selector=named?delta::literal(action.atoms[1]):"";
                location+=" "+selector;
                queue(dest,action.atoms[0],selector,remove?string{}:delta::body(action));
                if(append)delta::position(action,dest.back(),named?2:1);
            }
        };
        unsigned number=0;
        auto declare=[&](auto&& self,const sdl::Block& row)->void{
            location=prefix+" #"+std::to_string(++number);
            if(row.head()=="when"){
                location+=" when";
                guard(row);
                if(record(layer,delta::condition(row.children.front(),lookup)))
                    for(size_t i=1;i<row.children.size();++i)self(self,row.children[i]);
                return;
            }
            if(row.open!='{'||row.atoms.size()!=2||row.interleaved||row.children.empty())
                delta::fail("invalid declaration");
            auto name=delta::literal(row.atoms[1]);
            location+=" "+row.atoms[0]+" "+name;
            if(row.head()=="mission"){
                auto& ref=row.children.front();
                if(row.children.size()!=1||ref.open!='{'||ref.head()!="include"||
                    ref.atoms.size()!=2||!ref.children.empty())delta::fail("expected {include \"/map/...mi\"}");
                auto include=delta::literal(ref.atoms[1]);
                if(include.front()!='/'||include.find('\\')!=string::npos)
                    delta::fail("invalid mission path");
                if(missions.size()>=2048)throw GEM_LIMIT;
                missions.push_back({layer,missionPattern(name),canonicalPath(include.c_str())});
            }else if(row.head()=="patch"||row.head()=="create"||row.head()=="merge"){
                const bool bulk=isPattern(name);
                if(bulk&&(!global||row.head()=="create"))delta::fail("expected an exact path");
                auto paths=bulk?scriptTargets(layer,name,false):std::vector<string>{
                    row.head()=="merge"?delta::scopePath(name):delta::target(name)};
                auto rule=location;
                string payload;
                for(auto& path:paths){
                    if(nativeOnly.count(path))continue;
                    location=bulk?rule+" -> /"+path:rule;
                    if(row.head()=="patch"){
                        actions(actions,row,0,plans[path]);
                        continue;
                    }
                    if(payload.empty()){
                        auto ref=fragment(row);
                        auto file=canonicalPath(ref.c_str());
                        if(file.size()<5 || file.substr(file.size()-4)!=".inc" || !inputs.count(file))
                            delta::fail("missing local extensions/ fragment: "+ref);
                        GemBytes data{};
                        if(fetch(layer,file.c_str(),&data)!=GEM_OK)throw GEM_INVALID;
                        payload=string(text(data));
                    }
                    if(row.head()=="create")created.insert(path);
                    queue(plans[path],row.atoms[0],"/",payload);
                }
            }else delta::fail("unknown declaration");
        };
        for(auto& row:root.children)if(row.head()!="prefer_extension")declare(declare,row);
    }

    void index(const GemLayer* layers, uint32_t count) {
        if (count > 1024) throw GEM_LIMIT;
        if (count && (!layers || !read)) throw GEM_INVALID;
        size_t paths = 0, length = 0;
        for (uint32_t i = 0; i < count; ++i) {
            const auto& layer = layers[i];
            paths += layer.count;
            if (paths > 500000) throw GEM_LIMIT;
            if (layer.count && !layer.paths) throw GEM_INVALID;
            std::set<string> inputs;
            for (uint32_t j = 0; j < layer.count; ++j) {
                string path = canonicalPath(layer.paths[j]);
                length += path.size();
                if (length > maxTotal) throw GEM_LIMIT;
                if (path.rfind("extensions/",0)==0) {
                    if (!inputs.insert(path).second) throw GEM_DUPLICATE;
                    continue;
                }
                if (!allowed(path) && path.rfind("gem_extensions/",0)!=0) continue;
                auto& ids = files[path];
                shadowed.erase(path); // a later native file wins over the compatibility copy
                if (!ids.empty() && ids.back() == i+1) throw GEM_DUPLICATE;
                ids.push_back(i+1);
            }
            // Resolve the whole layer first: prefer_extension must hide copies
            // before any manifest conditions inspect the available files.
            std::vector<string> linked;
            for(auto& file:inputs){
                constexpr SV prefix="extensions/";
                if(file=="extensions/manifest.gem"||file.size()<=prefix.size()+4||file.substr(file.size()-4)!=".gem")continue;
                location="#"+std::to_string(i+1)+" "+file;
                auto path=file.substr(prefix.size(),file.size()-prefix.size()-4);
                bool mission=(path.rfind("map/single/",0)==0||path.rfind("map/multi/",0)==0)&&
                    path.size()>3&&path.substr(path.size()-3)==".mi";
                if(!mission&&!allowed(path))delta::fail("unsupported extension target: /"+path);
                if(linked.size()>=4096)throw GEM_LIMIT;
                linked.push_back(path);
            }
            if(inputs.count("extensions/manifest.gem"))manifest(i+1,inputs,linked,{});
            for(auto& path:linked)if(!nativeOnly.count(path))manifest(i+1,inputs,linked,path);
            location.clear();
        }
    }

    int fetch(uint32_t id, const char* path, GemBytes* out) {
        *out = {};
        int rc = read(context, id, path, out);
        if ((rc == GEM_PASS || rc == GEM_UNSUPPORTED) && !id) return rc;
        if (rc != GEM_OK || (out->size && !out->data)) return GEM_FAILED;
        total += out->size;
        if (out->size > maxFile || total > 4ull * maxTotal) return GEM_LIMIT;
        return GEM_OK;
    }

    static int effective(void* ctx, const char* path, GemBytes* out) {
        auto& self = *static_cast<Mounts*>(ctx);
        auto it = self.files.find(path);
        return self.fetch(it == self.files.end() || it->second.empty() ? 0 : it->second.back(), path, out);
    }

    bool collect(const string& path, const Providers& ids, Copies& docs, bool linked) {
        if (ids.size() > 64) throw GEM_LIMIT;
        GemBytes value{};
        bool different = false;
        docs.sources.reserve(ids.size());
        for (auto id : ids) {
            int rc = fetch(id, path.c_str(), &value);
            if (rc != GEM_OK) throw static_cast<GemStatus>(rc);
            docs.sources.emplace_back(value.data ? value.data : "", value.size);
            different |= docs.sources.front() != docs.sources.back();
            docs.slices.push_back(asBytes(docs.sources.back()));
        }
        if (!different && !linked) return false;
        if (different) ++report.conflicts;
        int rc = fetch(0, path.c_str(), &value);
        if (rc < 0) throw static_cast<GemStatus>(rc);
        if (rc == GEM_PASS) return false;
        if (rc == GEM_UNSUPPORTED) { ++report.fallback; return false; }
        if (rc == GEM_OK) {
            docs.base.assign(value.data ? value.data : "", value.size);
            docs.stock = asBytes(docs.base);
        }
        // One legacy encoding, binary or malformed script must not poison unrelated paths.
        try {
            if (docs.stock.data) check(text(docs.stock));
            for (auto layer : docs.slices) check(text(layer));
        } catch (GemStatus e) {
            if (e != GEM_INVALID && e != GEM_LIMIT) throw;
            ++report.fallback;
            return false;
        }
        return true;
    }

    bool compile(GemBatch& batch,const string& path,const std::vector<delta::Op>& operations){
        location=operations.front().location;
        GemBytes raw{};
        auto result=fetch(0,path.c_str(),&raw);
        if(result==GEM_UNSUPPORTED)delta::fail("ambiguous base game file");
        bool stock=result==GEM_OK;
        string original=stock?string(text(raw)):string{};
        string current=original,winner=original;
        auto& sources=files[path];
        if(sources.size()>64)throw GEM_LIMIT;
        size_t index=0;
        unsigned budget=4000000;
        // Only explicit targets take this path. Each full copy contributes
        // changes relative to stock; operations then edit the effective text.
        auto readThrough=[&](uint32_t layer){
            while(index<sources.size()&&sources[index]<=layer){
                auto id=sources[index++];
                if(fetch(id,path.c_str(),&raw)!=GEM_OK)throw GEM_INVALID;
                winner=string(text(raw));
                if(!stock || current==original){current=winner;continue;}
                if(winner==original || winner==current)continue;
                GemBatch combined;
                GemBytes versions[]{asBytes(current),asBytes(winner)};
                auto status=sdl::run(combined,path,original,versions,2);
                if(status==GEM_OK)current=std::move(combined.next->files.at(path));
                else if(status==GEM_PASS)current=winner;
                else delta::fail("cannot align complete script with patch");
                if(combined.next->partial.count(path))batch.next->partial.insert(path);
                auto note=combined.next->macroNotes.find(path);
                if(note!=combined.next->macroNotes.end())batch.next->macroNotes[path]=note->second;
            }
        };
        bool edited=false;
        auto execute=[&](auto&& self,const delta::Op& op)->void{
            location=op.location;
            if(op.kind=="when"){
                if(record(op.layer,delta::testScript(current,op,budget,query,context)))
                    for(auto& inner:op.branch)self(self,inner);
                return;
            }
            if(op.kind=="append"){
                auto& tracked=imports[path];
                auto before=tracked.targets.size();
                delta::apply(current,path,op,budget,&tracked);
                if(before!=tracked.targets.size())tracked.location=op.location;
            }else if(!delta::apply(current,path,op,budget,nullptr))return;
            contributors[path].insert(op.layer);
            edited=true;
        };
        for(auto& op:operations){
            location=op.location;
            readThrough(op.layer);
            execute(execute,op);
        }
        if(!edited){
            batch.next->partial.erase(path);
            batch.next->macroNotes.erase(path);
            location.clear();
            return false;
        }
        readThrough(UINT32_MAX);
        if(current!=winner)add(batch,path,current);
        location.clear();
        return true;
    }

    void rebuild(GemBatch& batch) {
        batch.next->missions=std::move(missions);
        // Inactive script guards must not disable the normal merge path.
        for(auto it=plans.begin();it!=plans.end();){
            if(!compile(batch,it->first,it->second))it=plans.erase(it);
            else ++it;
        }
        batch.next->conditions=std::move(conditions);
        Copies placementDocs;
        GemPlacement legacy{};
        Rules rules;
        for (auto& [path, ids] : files) {
            if(plans.count(path)||nativeOnly.count(path))continue;
            bool linked = path == skillsFile && !rules.empty();
            if ((!linked && ids.size() < 2) || path.rfind("gem_extensions/", 0) == 0) continue;
            Copies current;
            bool special = path == placementPath;
            auto& docs = special ? placementDocs : current;
            auto before=report.fallback;
            if (!collect(path, ids, docs, linked)) {
                if(before!=report.fallback)batch.next->fallback.insert(path);
                continue;
            }
            bool item = path.find('.') == string::npos &&
                (path.rfind("set/stuff/body/",0) == 0 || path.rfind("set/stuff/head2/",0) == 0 ||
                 path.rfind("set/stuff/special/",0) == 0);
            if (item || path == actionsFile || path == skillsFile || path == specialtiesFile) {
                auto status = update(&batch,[&] {
                    return item ? mergeItem(batch,path,docs) : mergeBuilding(batch,path,ids,docs,rules);
                });
                if (status < 0) throw static_cast<GemStatus>(status);
                if (status != GEM_UNSUPPORTED) continue;
                // If the specialized schema does not fit, try the scoped structural rules.
            }
            auto n = static_cast<uint32_t>(ids.size());
            if (special && docs.stock.data) {
                legacy = {docs.stock, docs.slices.data(), n};
                continue;
            }
            int rc = gem_merge(&batch, path.c_str(), docs.stock.data ? &docs.stock : nullptr,
                               docs.slices.data(), n);
            if (rc < 0) throw static_cast<GemStatus>(rc);
            if (rc == GEM_UNSUPPORTED) {++report.fallback;batch.next->fallback.insert(path);}
        }
        batch.next->extensions=contributors;
        // Validate the final literal include graph, not just the individually balanced roots.
        // If a combined root would introduce a missing/cyclic dependency, retain the winner.
        for(SV name:{entityEntry,SV("set/interaction_terrain/effects.set")}){
            auto& snapshot=*batch.next;
            auto it=snapshot.files.find(string(name));
            if(it==snapshot.files.end())continue;
            try {
                Graph graph{snapshot,effective,this,{},0,0,{}};
                Reach reach;
                reach.walk(graph,scan(it->second,name,entryTag(name)));
            } catch(GemStatus e){
                if(plans.count(string(name)))delta::fail(string(name)+": invalid include graph");
                if(e!=GEM_INVALID && e!=GEM_UNSUPPORTED && e!=GEM_LIMIT)throw;
                snapshot.bytes-=it->second.size();
                snapshot.files.erase(it);
                snapshot.fallback.insert(string(name));
                ++report.fallback;
            }
        }
        if(legacy.count){
            int rc=mergePlacement(batch,legacy,effective,this);
            if (rc == GEM_UNSUPPORTED) {++report.fallback;batch.next->fallback.insert(string(placementPath));}
            else if (rc < 0) throw static_cast<GemStatus>(rc);
        }
        // Ignoring an input is insufficient: the game still mounts every mod.
        // Ensure a last-position override even for no-op edits / false guards.
        for(auto& path:shadowed){
            if(batch.next->files.count(path))continue;
            location="extensions/manifest.gem: prefer_extension /"+path;
            GemBytes value{};
            if(effective(this,path.c_str(),&value)!=GEM_OK)
                delta::fail("no replacement for native compatibility copy");
            add(batch,path,string(text(value)));
        }
        delta::IncludeCheck checkIncludes{*batch.next,effective,this,{},{},{}};
        for(auto& [path,tracked]:imports){
            if(tracked.targets.empty())continue;
            location=tracked.location;
            report.includes+=static_cast<uint32_t>(tracked.targets.size());
            if(report.includes>4096)throw GEM_LIMIT;
            checkIncludes.finish(batch,path,tracked);
        }
        batch.next->nativeFallbacks=std::move(nativeFallbacks);
        location.clear();
    }
};
}

int gem_reapply(GemStore* store, uint64_t revision, uint32_t mode,
                const GemLayer* layers, uint32_t count, GemReadLayer read,
                void* context, GemReport* report) {
    return gem_reapply_with_query(store,revision,mode,layers,count,read,context,report,nullptr);
}
int gem_reapply_with_query(GemStore* store, uint64_t revision, uint32_t mode,
                const GemLayer* layers, uint32_t count, GemReadLayer read,
                void* context, GemReport* report,GemQuery query) {
    return gem_reapply_with_policy(store,revision,mode,layers,count,read,context,report,query,{});
}
int gem_reapply_with_policy(GemStore* store, uint64_t revision, uint32_t mode,
                const GemLayer* layers, uint32_t count, GemReadLayer read,
                void* context, GemReport* report,GemQuery query,GemLayer overrides) {
    return gem_reapply_with_patterns(store,revision,mode,layers,count,read,context,report,query,overrides,nullptr);
}
int gem_reapply_with_patterns(GemStore* store, uint64_t revision, uint32_t mode,
                const GemLayer* layers, uint32_t count, GemReadLayer read,
                void* context, GemReport* report,GemQuery query,GemLayer overrides,GemExpand expand) {
    if (report) *report = {};
    if (!store || !revision) return GEM_INVALID;
    try {
        {
            std::lock_guard<std::mutex> guard(store->lock);
            if (revision <= store->requested) return GEM_SUPERSEDED;
            store->requested = revision;
            store->diagnostic.clear();
        }
        GemBatch batch;
        GemReport stats{};
        if (mode == GEM_OFFLINE_SHARED_VIEW) {
            Mounts mounts(read,context,stats);
            mounts.query=query;
            mounts.expand=expand;
            try{
                if(overrides.count>500000)throw GEM_LIMIT;
                if(overrides.count&&!overrides.paths)throw GEM_INVALID;
                for(uint32_t i=0;i<overrides.count;++i)
                    mounts.nativeOnly.insert(canonicalPath(overrides.paths[i]));
                mounts.index(layers,count);
                mounts.rebuild(batch);
            }catch(const delta::Error& error){
                std::lock_guard<std::mutex> guard(store->lock);
                if(store->requested==revision)store->diagnostic=mounts.location+": "+error.message;
                return GEM_INVALID;
            }catch(GemStatus){
                std::lock_guard<std::mutex> guard(store->lock);
                if(store->requested==revision)store->diagnostic=mounts.location;
                throw;
            }
        }
        stats.outputs = static_cast<uint32_t>(batch.next->files.size());
        std::shared_ptr<const Snapshot> old;
        {
            std::lock_guard<std::mutex> guard(store->lock);
            if (store->requested != revision) return GEM_SUPERSEDED;
            batch.next->id = store->active->id + 1;
            old = std::move(store->active);
            store->active = std::move(batch.next);
            store->ready = revision;
        }
        if (report) *report = stats;
        return stats.outputs ? GEM_OK : GEM_PASS;
    } catch (GemStatus code) { return code < 0 ? code : GEM_INVALID; }
    catch (...) { return GEM_FAILED; }
}

int gem_native_fallbacks(const GemView* view,GemFallbackFile visit,void* context){
    if(!view||!visit)return GEM_INVALID;
    for(auto& [path,ids]:view->data->nativeFallbacks)
        for(auto id:ids)if(visit(context,id,path.c_str())!=GEM_OK)return GEM_FAILED;
    return GEM_OK;
}
int gem_when_counts(const GemView* view,uint32_t layer,uint32_t* matched,uint32_t* skipped){
    if(!view||!layer||!matched||!skipped)return GEM_INVALID;
    auto& stats=view->data->conditions;
    auto it=stats.find(layer);
    *matched=it==stats.end()?0:it->second.first;
    *skipped=it==stats.end()?0:it->second.second;
    return GEM_OK;
}
int gem_mission_rules(const GemView* view,GemMissionRule visit,void* context){
    if(!view||!visit)return GEM_INVALID;
    for(auto& rule:view->data->missions)
        if(visit(context,rule.layer,rule.pattern.c_str(),rule.include.c_str())!=GEM_OK)return GEM_FAILED;
    return GEM_OK;
}
int gem_extension_sources(const GemView* view,const char* path,uint32_t* ids,uint32_t capacity){
    if(!view||!path||!ids)return GEM_INVALID;
    try{
        auto& data=view->data->extensions;
        auto it=data.find(key(path));
        if(it==data.end())return 0;
        if(it->second.size()>capacity)return GEM_LIMIT;
        std::copy(it->second.begin(),it->second.end(),ids);
        return static_cast<int>(it->second.size());
    }catch(...){return GEM_FAILED;}
}
int gem_error_text(GemStore* store,char* out,uint32_t capacity){
    if(!store||!out)return GEM_INVALID;
    try{
        std::lock_guard<std::mutex> guard(store->lock);
        auto n=std::min(store->diagnostic.size(),static_cast<size_t>(capacity));
        std::copy_n(store->diagnostic.data(),n,out);
        return static_cast<int>(n);
    }catch(...){return GEM_FAILED;}
}

GemView* gem_acquire_for(GemStore* store, uint64_t revision) {
    if (!store || !revision) return nullptr;
    try {
        std::lock_guard<std::mutex> guard(store->lock);
        if (revision != store->requested || revision != store->ready) return nullptr;
        return new GemView{store->active};
    } catch (...) { return nullptr; }
}

int gem_check_mount(const GemView* view, const GemLayer* mounted, GemCoverage* result) {
    if (!result) return GEM_INVALID;
    *result = {};
    if (!view || !mounted || (mounted->count && !mounted->paths)) return GEM_INVALID;
    try {
        const auto& files = view->data->files;
        if (mounted->count > maxScripts) return GEM_LIMIT;
        std::set<string> seen;
        uint32_t shared = 0;
        for (uint32_t i = 0; i < mounted->count; ++i) {
            auto path = key(mounted->paths[i]);
            if (!seen.insert(path).second) return GEM_DUPLICATE;
            if (files.count(path)) ++shared;
        }
        *result = {static_cast<uint32_t>(files.size()) - shared, mounted->count - shared};
        return result->missing || result->stale ? GEM_UNSUPPORTED : GEM_OK;
    } catch (GemStatus code) { return code; }
    catch (...) { return GEM_FAILED; }
}

int gem_visit(const GemView* view, GemVisit visit, void* context) {
    if (!view || !visit) return GEM_INVALID;
    try {
        for (auto& [path, data] : view->data->files) {
            int rc = visit(context, path.c_str(), asBytes(data));
            if (rc != GEM_OK) return rc;
        }
        return GEM_OK;
    } catch (...) { return GEM_FAILED; }
}
