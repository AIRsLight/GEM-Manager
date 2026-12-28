// Read/list a single immutable script overlay. Raw native inputs are always
// supplied by the owner of the corresponding native generation.
namespace {
bool scriptPath(SV name) {
    return allowed(name) || (name.rfind("gem_extensions/",0) == 0 &&
        name.size() > 4 && name.substr(name.size()-4) == ".inc");
}

int resolveScript(GemResolve resolve, void* context, const char* path, GemBytes& out) {
    GemBytes data{};
    const int rc = resolve(context,path,&data);
    if (rc != GEM_OK) return rc <= GEM_UNSUPPORTED ? rc : GEM_FAILED;
    if (data.size > maxFile) return GEM_LIMIT;
    if (data.size && !data.data) return GEM_FAILED;
    out = data;
    return GEM_OK;
}
} // namespace

int gem_read_script(const GemView* view, const char* path, GemResolve native_read,
                    void* context, GemBytes* out) {
    if (!out) return GEM_INVALID;
    *out = {};
    if (!view || !native_read) return GEM_INVALID;
    try {
        auto name = canonicalPath(path);
        if (!scriptPath(name)) return GEM_UNSUPPORTED;
        auto it = view->data->files.find(name);
        if (it != view->data->files.end()) {
            *out = asBytes(it->second);
            return GEM_OK;
        }
        return resolveScript(native_read,context,name.c_str(),*out);
    } catch (GemStatus code) { return code; }
    catch (...) { return GEM_FAILED; }
}

int gem_list_scripts(const GemView* view, const char* directory, const GemLayer* native_files,
                     GemListScript emit, void* context) {
    if (!view || !directory || !native_files || !emit ||
        (native_files->count && !native_files->paths)) return GEM_INVALID;
    try {
        if (native_files->count > 500000) return GEM_LIMIT;
        string prefix = canonicalPath(directory) + "/";
        if (prefix.rfind("set/",0) && prefix.rfind("interface/",0) &&
            prefix.rfind("properties/",0) && prefix.rfind("sound/",0) && prefix.rfind("texture/",0) &&
            prefix.rfind("entity/",0) && prefix.rfind("gem_extensions/",0)) return GEM_UNSUPPORTED;
        const auto& files = view->data->files;
        std::set<string> seen;
        std::vector<const string*> order;
        size_t length = 0;
        // Validate all native names before the first callback, including aliases.
        for (uint32_t i=0; i<native_files->count; ++i) {
            string name = canonicalPath(native_files->paths[i]);
            length += name.size();
            if (length > maxTotal) return GEM_LIMIT;
            if (name.rfind(prefix,0) || name.find('/',prefix.size()) != string::npos)
                return GEM_INVALID;
            if (!scriptPath(name)) return GEM_UNSUPPORTED;
            auto [it,added] = seen.insert(std::move(name));
            if (!added) return GEM_DUPLICATE;
            order.push_back(&*it);
        }
        for (auto* name : order) {
            int rc = emit(context,name->c_str(),files.count(*name) ? 1u : 0u);
            if (rc != GEM_OK) return rc;
        }
        for (auto it=files.lower_bound(prefix); it!=files.end(); ++it) {
            const auto& name = it->first;
            if (name.rfind(prefix,0)) break;
            if (name.find('/',prefix.size()) != string::npos || seen.count(name)) continue;
            int rc = emit(context,name.c_str(),1u);
            if (rc != GEM_OK) return rc;
        }
        return GEM_OK;
    } catch (GemStatus code) { return code; }
    catch (...) { return GEM_FAILED; }
}

int gem_verify_scripts(const GemView* view, GemResolve final_read, void* context,
                       GemReadback* result) {
    if (!result) return GEM_INVALID;
    *result = {};
    if (!view || !final_read) return GEM_INVALID;
    try {
        GemReadback stats{};
        for (const auto& [name,expected] : view->data->files) {
            GemBytes actual{};
            int rc = resolveScript(final_read,context,name.c_str(),actual);
            if (rc == GEM_PASS) ++stats.missing;
            else if (rc != GEM_OK) return rc;
            else if (actual.size != expected.size() ||
                     SV(actual.data,actual.size) != expected) ++stats.different;
            else ++stats.matched;
        }
        *result = stats;
        return stats.missing || stats.different ? GEM_UNSUPPORTED : GEM_OK;
    } catch (...) { return GEM_FAILED; }
}
