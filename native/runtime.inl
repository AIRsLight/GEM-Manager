// Synchronous rebuild from one raw mount inventory. No file watching or host locks
// during reads: another Apply can supersede an in-flight rebuild.
namespace {
GemBytes asBytes(const string& value) {
    return {value.data(), static_cast<uint32_t>(value.size())};
}

string autoEntry(SV name) {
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
namespace {
struct Mounts {
    GemReadLayer read;
    void* context;
    GemReport& report;
    std::map<string, Providers> files;
    std::map<string, Keys> entries;
    size_t total = 0;

    void request(SV scope, const string& path) {
        if (++report.registrations > 4096) throw GEM_LIMIT;
        entries[autoEntry(scope)].push_back(path);
    }

    void manifest(uint32_t layer, const string& name) {
        GemBytes bytes{};
        int rc = fetch(layer,name.c_str(),&bytes);
        if (rc != GEM_OK) throw static_cast<GemStatus>(rc);
        Lexer lex(text(bytes));
        requireToken(lex,"{");
        requireToken(lex,"extension");
        for (auto token = lex.next(); token != "}"; token = lex.next()) {
            if (token != "{") throw GEM_INVALID;
            requireToken(lex,"register");
            auto scope = quoted(lex.next());
            requireToken(lex,"{");
            requireToken(lex,"file");
            auto raw = quoted(lex.next());
            if (raw.front() != '/') throw GEM_INVALID;
            auto path = includeName(raw,{});
            auto found = files.find(path);
            if (found == files.end() || found->second.back() != layer) throw GEM_INVALID;
            requireToken(lex,"}");
            requireToken(lex,"}");
            request(scope,path);
        }
        if (!lex.next().empty()) throw GEM_INVALID;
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
            std::set<string> automatic, manifests;
            for (uint32_t j = 0; j < layer.count; ++j) {
                string path = canonicalPath(layer.paths[j]);
                length += path.size();
                if (length > maxTotal) throw GEM_LIMIT;
                if (path == "gem_extensions/manifest.gem" || path == "extensions/manifest.gem") {
                    if (!manifests.insert(path).second) throw GEM_DUPLICATE;
                    continue;
                }
                if (path.rfind("gem_extensions/", 0) == 0) {
                    if (path.substr(path.size()-4) != ".inc") continue;
                    auto slash = path.find('/', 15);
                    if (slash != string::npos && slash == path.rfind('/')) automatic.insert(path);
                } else if (!allowed(path)) continue;
                auto& ids = files[path];
                if (!ids.empty() && ids.back() == i+1) throw GEM_DUPLICATE;
                ids.push_back(i+1);
            }
            for (auto& name : manifests) manifest(i+1,name);
            for (auto& path : automatic) {
                auto scope = SV(path).substr(15, path.find('/', 15)-15);
                request(scope,path);
            }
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
        return self.fetch(it == self.files.end() ? 0 : it->second.back(), path, out);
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

    void rebuild(GemBatch& batch) {
        Copies placementDocs;
        GemPlacement legacy{};
        Rules rules;
        for (auto& [path, ids] : files) {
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
                entries.try_emplace(string(entityEntry));
                continue;
            }
            int rc = gem_merge(&batch, path.c_str(), docs.stock.data ? &docs.stock : nullptr,
                               docs.slices.data(), n);
            if (rc < 0) throw static_cast<GemStatus>(rc);
            if (rc == GEM_UNSUPPORTED) {++report.fallback;batch.next->fallback.insert(path);}
        }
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
                if(e!=GEM_INVALID && e!=GEM_UNSUPPORTED && e!=GEM_LIMIT)throw;
                snapshot.bytes-=it->second.size();
                snapshot.files.erase(it);
                snapshot.fallback.insert(string(name));
                ++report.fallback;
            }
        }
        for (auto& [entry, names] : entries) {
            std::vector<const char*> refs;
            for (auto& name : names) refs.push_back(name.c_str());
            auto* extra = entry == entityEntry && legacy.count ? &legacy : nullptr;
            int rc = gem_register(&batch, entry.c_str(), refs.data(),
                                  static_cast<uint32_t>(refs.size()), extra, effective, this);
            if (rc == GEM_UNSUPPORTED && refs.empty()) {++report.fallback;batch.next->fallback.insert(string(placementPath));}
            else if (rc == GEM_UNSUPPORTED) throw GEM_INVALID;
            else if (rc < 0) throw static_cast<GemStatus>(rc);
        }
    }
};
}

int gem_reapply(GemStore* store, uint64_t revision, uint32_t mode,
                const GemLayer* layers, uint32_t count, GemReadLayer read,
                void* context, GemReport* report) {
    if (report) *report = {};
    if (!store || !revision) return GEM_INVALID;
    try {
        {
            std::lock_guard<std::mutex> guard(store->lock);
            if (revision <= store->requested) return GEM_SUPERSEDED;
            store->requested = revision;
        }
        GemBatch batch;
        GemReport stats{};
        if (mode == GEM_OFFLINE_SHARED_VIEW) {
            Mounts mounts{read, context, stats, {}, {}};
            mounts.index(layers, count);
            mounts.rebuild(batch);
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
        if (mounted->count > 1024) return GEM_LIMIT;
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
