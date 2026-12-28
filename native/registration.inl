// Registration is the last phase of a batch. Read through one host-provided
// resource view; do not access the filesystem or execute any mod code.
namespace {
constexpr SV placementPath = "set/interaction_entity/construction/placement.inc";
constexpr SV entityEntry = "set/interaction_entity/entity.set";

SV entryTag(SV path) {
    if (path == entityEntry) return "entities";
    if (path == "set/interaction_terrain/effects.set") return "effects";
    if (path == "set/vision/vision.set") return "visions";
    if (path == "set/registry/unit.reg") return "units";
    if (path == "set/panel_control/right_emplacement.set") return "panel_control";
    throw GEM_UNSUPPORTED;
}

string includeName(SV name, SV parent) {
    if (name.empty() || name.size() > 1024 ||
        name.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_./-\\") != SV::npos)
        throw GEM_UNSUPPORTED;
    string path = lower(name);
    std::replace(path.begin(), path.end(), '\\', '/');
    if (path.front() == '/') path.erase(0, 1);
    else if (!parent.empty()) path.insert(0, parent.substr(0, parent.rfind('/') + 1));
    if (path.size() > 1024 || path.size() < 5 || path.substr(path.size()-4) != ".inc" ||
        (path.rfind("set/", 0) && path.rfind("gem_extensions/", 0))) throw GEM_UNSUPPORTED;
    for (size_t i = 0; i < path.size();) {
        size_t end = std::min(path.find('/', i), path.size());
        if (end == i || path[i] == '.' || path[end-1] == '.') throw GEM_UNSUPPORTED;
        i = end + 1;
    }
    return path;
}

string readInclude(Lexer& lex, SV parent) {
    SV name = lex.next();
    if (name.size() < 3 || name.front() != '"' || name.back() != '"' || lex.next() != ")")
        throw GEM_UNSUPPORTED;
    return includeName(name.substr(1, name.size()-2), parent);
}

Keys lastOrder(const Keys& names) {
    std::set<string> seen;
    Keys ordered;
    for (auto it = names.rbegin(); it != names.rend(); ++it)
        if (seen.insert(*it).second) ordered.push_back(*it);
    std::reverse(ordered.begin(), ordered.end());
    return ordered;
}

string normalized(SV data) {
    if (data.substr(0, 3) == "\xef\xbb\xbf") data.remove_prefix(3);
    string result;
    result.reserve(data.size());
    for (size_t i = 0; i < data.size(); ++i)
        if (data[i] != '\r' || i+1 == data.size() || data[i+1] != '\n') result += data[i];
    return result;
}

string placement(const GemPlacement& p, Keys& requests) {
    if (!p.layers || p.count < 2) throw GEM_INVALID;
    if (p.count > 64) throw GEM_LIMIT;
    SV stock = text(p.stock);
    check(stock);
    string original = normalized(stock);
    original.erase(original.find_last_not_of(" \t\r\n\v\f") + 1);
    uint64_t size = stock.size();
    for (uint32_t i = 0; i < p.count; ++i) {
        size += p.layers[i].size;
        if (size > maxTotal) throw GEM_LIMIT;
        string data = normalized(text(p.layers[i]));
        if (data.compare(0, original.size(), original) != 0) throw GEM_UNSUPPORTED;
        Lexer lex(SV(data).substr(original.size()));
        for (auto t = lex.next(); !t.empty(); t = lex.next()) {
            if (t != "(" || lex.next() != "include") throw GEM_UNSUPPORTED;
            if (requests.size() >= 4096) throw GEM_LIMIT;
            requests.push_back(readInclude(lex, placementPath));
        }
    }
    if (requests.empty()) return {};
    string nl = stock.find("\r\n") == SV::npos ? "\n" : "\r\n";
    string output(stock.substr(0, stock.find_last_not_of("\r\n") + 1));
    output += nl;
    for (auto& path : lastOrder(requests)) output += "(include \"/" + path + "\")" + nl;
    if (output.size() > maxFile) throw GEM_LIMIT;
    return output;
}

struct Reference {
    string path;
    bool nested;
};

// The offset is needed only for the entry, whose outer brace is not a nested scope.
struct Document {
    std::vector<Reference> refs;
    size_t close = 0;
};

Document scan(SV data, SV path, SV tag) {
    Document doc;
    Lexer lex(data);
    if (!tag.empty() && (lex.next() != "{" || lex.next() != tag)) throw GEM_UNSUPPORTED;
    string stack;
    for (SV token = lex.next(); !token.empty(); token = lex.next()) {
        if (token == "(" || token == "{") {
            if (token == "(") {
                Lexer ahead = lex;
                if (ahead.next() == "include") {
                    if (doc.refs.size() >= 4096) throw GEM_LIMIT;
                    doc.refs.push_back({readInclude(ahead, path), !stack.empty()});
                    lex.p = ahead.p;
                    continue;
                }
            }
            if (stack.size() >= 128) throw GEM_LIMIT;
            stack += token == "(" ? ')' : '}';
        } else if (token == ")" || token == "}") {
            if (stack.empty()) {
                if (tag.empty() || token != "}") throw GEM_UNSUPPORTED;
                doc.close = lex.p - 1;
                if (!lex.next().empty()) throw GEM_UNSUPPORTED;
                return doc;
            }
            if (stack.back() != token.front()) throw GEM_UNSUPPORTED;
            stack.pop_back();
        } else if (stack.empty()) throw GEM_UNSUPPORTED;
    }
    if (!stack.empty() || !tag.empty()) throw GEM_UNSUPPORTED;
    return doc;
}

struct Graph {
    Snapshot& snapshot;
    GemResolve resolve;
    void* context;
    string proposed;
    size_t bytes = 0, edges = 0;
    std::map<string, Document> docs;

    SV read(const string& path) {
        if (path == placementPath && !proposed.empty()) return proposed;
        auto it = snapshot.files.find(path);
        if (it != snapshot.files.end()) return it->second;
        GemBytes out{};
        int rc = resolve(context, path.c_str(), &out);
        if (rc < 0) throw GEM_FAILED;
        if (rc != GEM_OK) throw GEM_UNSUPPORTED;
        if (!out.size) return {};
        return text(out);
    }

    const Document& get(const string& path) {
        auto it = docs.find(path);
        if (it != docs.end()) return it->second;
        if (docs.size() >= 1024) throw GEM_LIMIT;
        SV source = read(path);
        bytes += source.size();
        if (bytes > maxTotal) throw GEM_LIMIT;
        auto doc = scan(source, path, {});
        edges += doc.refs.size();
        if (edges > 16384) throw GEM_LIMIT;
        return docs.emplace(path, std::move(doc)).first->second;
    }
};

struct Reach {
    std::set<string> direct, nested, repeated, active;
    void walk(Graph& graph, const Document& doc, bool top = true, unsigned depth = 0) {
        if (depth > 100) throw GEM_LIMIT;
        for (auto& ref : doc.refs) {
            bool visible = top && !ref.nested;
            if (active.count(ref.path)) throw GEM_UNSUPPORTED;
            if (!(visible ? direct : nested).insert(ref.path).second) {
                if (visible) repeated.insert(ref.path);
                continue;
            }
            active.insert(ref.path);
            walk(graph, graph.get(ref.path), visible, depth+1);
            active.erase(ref.path);
        }
    }
    void validate(const Keys& tracked) const {
        for (auto& name : tracked)
            if (!direct.count(name) || nested.count(name) || repeated.count(name)) throw GEM_UNSUPPORTED;
    }
};
} // namespace

int gem_register(GemBatch* batch, const char* entry, const char* const* requests,
                 uint32_t count, const GemPlacement* legacy, GemResolve resolve, void* context) {
    return update(batch, [&] {
        if (!resolve || (count && !requests) || (!count && !legacy)) throw GEM_INVALID;
        if (count > 4096) throw GEM_LIMIT;
        const string path = key(entry);
        const SV tag = entryTag(path);
        if (batch->registered.count(path)) throw GEM_DUPLICATE;
        auto& snapshot = *batch->next;
        Graph graph{snapshot, resolve, context, {}, 0, 0, {}};
        Keys tracked, requested;
        if (legacy) {
            if (path != entityEntry || snapshot.files.count(string(placementPath))) throw GEM_INVALID;
            graph.proposed = placement(*legacy, tracked);
            tracked.push_back(string(placementPath));
        }
        for (uint32_t i = 0; i < count; ++i) {
            if (!requests[i]) throw GEM_INVALID;
            requested.push_back(includeName(requests[i], {}));
        }
        string root(graph.read(path));
        Document doc = scan(root, path, tag);
        Reach initial;
        initial.walk(graph, doc);
        initial.validate(tracked);
        string nl = root.find("\r\n") == string::npos ? "\n" : "\r\n";
        string insert;
        for (auto& name : lastOrder(requested)) {
            tracked.push_back(name);
            if (initial.direct.count(name)) continue;
            insert += "\t(include \"/" + name + "\")" + nl;
        }
        if (!insert.empty()) {
            if (!doc.close || root[doc.close-1] != '\n') insert.insert(0, nl);
            if (root.size() + insert.size() > maxFile) throw GEM_LIMIT;
            root.insert(doc.close, insert);
            Reach final;
            final.walk(graph, scan(root, path, tag));
            final.validate(tracked);
            for (auto& name : final.repeated)
                if (!initial.repeated.count(name)) throw GEM_UNSUPPORTED;
        } else initial.validate(tracked);

        // No edits before both the entry and the proposed placement graph pass.
        bool changed = false;
        if (legacy && !graph.proposed.empty() &&
            graph.proposed != text(legacy->layers[legacy->count-1])) {
            add(*batch, string(placementPath), graph.proposed);
            changed = true;
        }
        if (!insert.empty()) {
            auto existing = snapshot.files.find(path);
            if (existing != snapshot.files.end()) {
                snapshot.bytes -= existing->second.size();
                snapshot.files.erase(existing);
            }
            add(*batch, path, root);
            changed = true;
        }
        batch->registered.insert(path);
        return changed ? GEM_OK : GEM_PASS;
    });
}
