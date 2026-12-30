#include "gem_core.h"
#include <windows.h>
#include <algorithm>
#include <intrin.h>
#include <map>
#include <memory>
#include <mutex>
#include <set>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

using std::string;
using SV = std::string_view;
constexpr uint32_t MiB = 1024 * 1024;
constexpr uint32_t maxFile = 8 * MiB;
constexpr uint32_t maxTotal = 64 * MiB;
constexpr uint32_t maxScripts = 4096;

static bool allowed(SV path) {
    auto begins = [path](SV prefix) { return path.substr(0, prefix.size()) == prefix; };
    if (!begins("set/") && !begins("entity/") && !begins("interface/") &&
        !begins("properties/") && !begins("sound/") && !begins("texture/")) return false;
    if (path == "texture/alpha.inc" || path == "texture/light.inc") return false;
    if (path == "texture/texturemap" || path == "texture/texturequality" ||
        path == "entity/service/land/land") return true;
    SV name = path.substr(path.rfind('/') + 1);
    auto dot = name.rfind('.');
    if (dot == SV::npos) return begins("set/stuff/");
    for (SV suffix : {".set", ".inc", ".reg", ".ammo", ".weapon", ".grenade", ".mine",
                      ".pattern", ".presets", ".def", ".ext", ".dl", ".fsm", ".hand",
                      ".template", ".mtl", ".ebm", ".font", ".tex", ".tpl", ".fx", ".ctm", ".etf"})
        if (name.substr(dot) == suffix) return true;
    return false;
}

static string canonicalPath(const char* path) {
    if (!path) throw GEM_INVALID;
    if (*path == '/' || *path == '\\') ++path;
    string result;
    size_t part = 0;
    for (; *path; ++path) {
        if (result.size() >= 1024) throw GEM_LIMIT;
        char c = *path;
        if (c >= 'A' && c <= 'Z') c = char(c + ('a' - 'A'));
        if (c == '\\') c = '/';
        if (c == '/') {
            if (!part || result.back() == '.' || result.back() == ' ') throw GEM_INVALID;
            part = 0;
        } else {
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') &&
                SV("_!()[]+ -").find(c) == SV::npos && !(part && c == '.') &&
                !(c == '.' && !part && ((result.rfind("set/stuff/",0) == 0 && SV(path) == ".presets") ||
                    (result.rfind("extensions/set/stuff/",0) == 0 && SV(path) == ".presets.gem"))))
                throw GEM_INVALID;
            ++part;
        }
        result += c;
    }
    if (!part || result.back() == '.' || result.back() == ' ') throw GEM_INVALID;
    return result;
}

static string key(const char* path) {
    string result = canonicalPath(path);
    if (!allowed(result)) throw GEM_INVALID;
    return result;
}

struct MissionRule {uint32_t layer; string pattern,include;};
struct Snapshot {
    std::map<string,std::set<uint32_t>> nativeFallbacks;
    std::map<uint32_t,std::pair<uint32_t,uint32_t>> conditions;
    std::vector<MissionRule> missions;
    std::map<string, string> files;
    std::map<string,std::set<uint32_t>> extensions;
    std::map<string, string> macroNotes;
    std::set<string> partial, fallback;
    uint64_t id = 0;
    size_t bytes = 0;
};
struct GemStore {
    std::mutex lock;
    string diagnostic;
    uint64_t requested = 0, ready = 0;
    std::shared_ptr<const Snapshot> active = std::make_shared<Snapshot>();
};
struct GemView { std::shared_ptr<const Snapshot> data; };
struct GemBatch {
    std::shared_ptr<Snapshot> next = std::make_shared<Snapshot>();
    int error = GEM_OK;
};

static SV text(GemBytes b) {
    if (b.size > maxFile) throw GEM_LIMIT;
    if (!b.data || !b.size || !MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS,
            b.data, static_cast<int>(b.size), nullptr, 0)) throw GEM_INVALID;
    SV s(b.data, b.size);
    if (s.find('\0') != SV::npos) throw GEM_INVALID;
    return s;
}

// Common lexer for already-merged SDL and the native declarative subset.
struct Lexer {
    SV s;
    size_t p = 0;
    explicit Lexer(SV input) : s(input) {
        if (s.substr(0, 3) == "\xef\xbb\xbf") p = 3;
    }
    SV next() {
        while (p < s.size()) {
            char c = s[p];
            if (c == ';') {
                p = std::min(s.find_first_of("\r\n", p), s.size());
            } else if (SV(" \t\r\n\v\f").find(c) != SV::npos) ++p;
            else break;
        }
        if (p == s.size()) return {};
        size_t start = p;
        char c = s[p++];
        if (c == '"') {
            while (p < s.size()) {
                char ch = s[p++];
                if (ch == '"') return s.substr(start, p - start);
                if (ch == '\\' && p < s.size()) ++p;
            }
            throw GEM_INVALID;
        }
        if (SV("{}()").find(c) == SV::npos)
            p = std::min(s.find_first_of("{}()\"; \t\r\n\v\f", p), s.size());
        return s.substr(start, p - start);
    }
};

static void check(SV data) {
    Lexer l(data);
    string stack;
    bool found = false;
    for (SV t = l.next(); !t.empty(); t = l.next()) {
        if (t == "{" || t == "(") {
            if (stack.size() >= 128) throw GEM_LIMIT;
            stack += t == "{" ? '}' : ')';
            found = true;
        } else if (t == "}" || t == ")") {
            if (stack.empty() || stack.back() != t[0]) throw GEM_INVALID;
            stack.pop_back();
        } else if (stack.empty() && (found || (t != "actor" && t != "game_entity"))) throw GEM_INVALID;
    }
    if (!found || !stack.empty()) throw GEM_INVALID;
}

static void add(GemBatch& b, string path, SV data) {
    auto& next = *b.next;
    if (next.files.size() >= maxScripts || next.bytes + data.size() > maxTotal || data.size() > maxFile)
        throw GEM_LIMIT;
    check(data);
    if (!next.files.emplace(std::move(path), data).second) throw GEM_DUPLICATE;
    next.bytes += data.size();
}

template<class F> static int update(GemBatch* batch, F f) {
    if (!batch) return GEM_INVALID;
    if (batch->error) return batch->error;
    try { return f(); }
    catch (GemStatus code) {
        if (code < 0) batch->error = code;
        return code;
    } catch (...) { return batch->error = GEM_FAILED; }
}

uint32_t gem_abi() { return 1; }
GemStore* gem_create() { try { return new GemStore; } catch (...) { return nullptr; } }
void gem_destroy(GemStore* store) { delete store; }
GemBatch* gem_begin() { try { return new GemBatch; } catch (...) { return nullptr; } }
void gem_discard(GemBatch* batch) { delete batch; }
int gem_put(GemBatch* batch, const char* path, GemBytes script) {
    return update(batch, [&] {
        add(*batch, key(path), text(script));
        return GEM_OK;
    });
}
int gem_publish(GemStore* store, GemBatch* batch) {
    if (!store || !batch) return GEM_INVALID;
    if (batch->error) return batch->error;
    try {
        std::shared_ptr<const Snapshot> old;
        {
            std::lock_guard<std::mutex> guard(store->lock);
            if (store->requested) return GEM_INVALID;
            batch->next->id = store->active->id + 1;
            old = std::move(store->active);
            store->active = std::move(batch->next);
        }
        delete batch;
        return GEM_OK;
    } catch (...) { return GEM_FAILED; }
}
GemView* gem_acquire(GemStore* store) {
    if (!store) return nullptr;
    try {
        std::lock_guard<std::mutex> guard(store->lock);
        if (store->requested != store->ready) return nullptr;
        return new GemView{store->active};
    } catch (...) { return nullptr; }
}
uint64_t gem_generation(const GemView* view) { return view ? view->data->id : 0; }
uint32_t gem_count(const GemView* view) {
    return view ? static_cast<uint32_t>(view->data->files.size()) : 0;
}
static int findFile(const Snapshot* data, const char* path, GemBytes* out) {
    if (!out) return GEM_INVALID;
    *out = {};
    if (!data) return GEM_INVALID;
    try {
        auto it = data->files.find(key(path));
        if (it == data->files.end()) return GEM_PASS;
        *out = {it->second.data(), static_cast<uint32_t>(it->second.size())};
        return GEM_OK;
    } catch (GemStatus e) { return e; }
    catch (...) { return GEM_FAILED; }
}
int gem_lookup(const GemView* view, const char* path, GemBytes* out) {
    return findFile(view ? view->data.get() : nullptr, path, out);
}
int gem_preview(const GemBatch* batch, const char* path, GemBytes* out) {
    return findFile(batch && !batch->error ? batch->next.get() : nullptr, path, out);
}
void gem_release(GemView* view) { delete view; }
int gem_decision(const GemView* view,const char* path) {
    if(!view || !path)return GEM_INVALID;
    try {
        auto k=key(path);
        if(view->data->fallback.count(k))return GEM_UNSUPPORTED;
        return view->data->partial.count(k)?GEM_PASS:GEM_OK;
    } catch(GemStatus e){return e;}catch(...){return GEM_FAILED;}
}

int gem_macro_notes(const GemView* view,const char* path,GemBytes* out) {
    if(!out)return GEM_INVALID;
    *out={};
    if(!view || !path)return GEM_INVALID;
    try {
        const auto& notes=view->data->macroNotes;
        auto it=notes.find(key(path));
        if(it==notes.end())return GEM_PASS;
        *out={it->second.data(),static_cast<uint32_t>(it->second.size())};
        return GEM_OK;
    } catch(GemStatus e){return e;}catch(...){return GEM_FAILED;}
}

// Only unambiguous brace records are handled directly. The host owns macro,
// include, named table, binding and extension-specific rules.
struct Node {
    string head;
    std::vector<Node> children;
    unsigned arguments = 0;
    bool operator==(const Node& other) const {
        return head == other.head && children == other.children;
    }
    SV name() const { return SV(head).substr(0, head.find(' ')); }
    void write(string& out) const {
        if (out.size() + head.size() + 2 > maxFile) throw GEM_LIMIT;
        out += '{';
        out += head;
        for (auto& child : children) {
            out += '\n';
            child.write(out);
        }
        out += '}';
    }
};

static string lower(SV word) {
    string result(word);
    for (char& c : result)
        if (c >= 'A' && c <= 'Z') c = char(c + 'a' - 'A');
    return result;
}

static Node parse_node(Lexer& lex, unsigned depth, unsigned& remaining) {
    if (depth >= 96 || remaining == 0) throw GEM_LIMIT;
    --remaining;
    auto name = lex.next();
    if (name.empty() || name.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-") != SV::npos)
        throw GEM_UNSUPPORTED;
    string word = lower(name);
    for (SV verb : {"on","if","else","instructions","delay","sequence","loop","switch","case",
                    "while","random","trigger","script","do","then","event","spawn","call",
                    "call_synced","for","mod","select","command","model","skeleton","extension",
                    "action","volume","bone","slot","component","animation","weapon","obstacle",
                    "extender","place","visor","box","include"})
        if (word == verb) throw GEM_UNSUPPORTED;
    Node n{string(name), {}};
    std::map<string, bool> seen;
    for (;;) {
        SV token = lex.next();
        if (token.empty()) throw GEM_INVALID;
        if (token == "}") return n;
        if (token == "{") {
            auto child = parse_node(lex, depth + 1, remaining);
            if (!seen.emplace(lower(child.name()), true).second) throw GEM_UNSUPPORTED;
            n.children.push_back(std::move(child));
        } else {
            if (token == "(" || token == ")" || !n.children.empty()) throw GEM_UNSUPPORTED;
            ++n.arguments;
            n.head += ' ';
            n.head += token;
        }
    }
}

static Node document(SV data, unsigned& remaining) {
    check(data);
    Lexer lex(data);
    if (lex.next() != "{") throw GEM_UNSUPPORTED;
    Node doc = parse_node(lex, 0, remaining);
    if (!lex.next().empty() || doc.head != doc.name()) throw GEM_UNSUPPORTED;
    return doc;
}

using Keys = std::vector<string>;
static Keys insert_missing(const Keys& preferred, const Keys& extras);

// If shared keys move, prefer the highest-priority sequence.
using Row = std::vector<const Node*>;
static Node combine(const Node& base, const Row& versions) {
    std::map<string, Row> rows;
    std::vector<string> order;
    auto record = [&](const Node& n, size_t i) {
        auto [it, fresh] = rows.try_emplace(lower(n.name()), versions.size()+2, nullptr);
        auto& slots = it->second;
        if (!fresh && slots.back()->name() != n.name()) throw GEM_UNSUPPORTED;
        slots[i] = &n;
        slots.back() = &n;
        return it->first;
    };
    // Entry zero is stock, followed by versions and a temporary last-seen slot.
    for (auto& child : base.children) order.push_back(record(child, 0));
    for (size_t i = 0; i < versions.size(); ++i) {
        auto& layer = *versions[i];
        if (base.head != layer.head) throw GEM_UNSUPPORTED;
        std::vector<string> incoming;
        for (auto& child : layer.children) incoming.push_back(record(child, i+1));
        std::map<string, size_t> pos;
        for (size_t j = 0; j < incoming.size(); ++j) pos[incoming[j]] = j;
        size_t cursor = 0;
        bool moved = false;
        for (auto& k : order) {
            auto it = pos.find(k);
            if (it == pos.end()) continue;
            if (it->second < cursor) { moved = true; break; }
            cursor = it->second + 1;
        }
        order = moved ? insert_missing(incoming, order) : insert_missing(order, incoming);
    }
    Node merged{base.head, {}};
    for (auto& k : order) {
        auto& slots = rows.at(k);
        const Node* old = slots[0];
        Row edits;
        bool removed = false;
        for (size_t j = 1; j <= versions.size(); ++j) {
            auto v = slots[j];
            if (!v && old) {
                removed = true;
                edits.clear();
            } else if (v && (!old || !(*old == *v))) edits.push_back(v);
        }
        if (edits.empty()) {
            if (old && !removed) merged.children.push_back(*old);
            continue;
        }
        if (old && (!old->children.empty() || std::any_of(edits.begin(), edits.end(),
                [](const Node* n) { return !n->children.empty(); }))) {
            merged.children.push_back(combine(*old, edits));
        } else {
            if (old && std::any_of(edits.begin(), edits.end(),
                    [old](const Node* n) { return n->arguments != old->arguments; }))
                throw GEM_UNSUPPORTED;
            merged.children.push_back(*edits.back());
        }
    }
    return merged;
}


// Both game tables use complete named rows. No interpretation of row bodies.
struct TableRow {
    SV raw;
    string signature;
};
struct Table {
    Keys order;
    std::map<string, TableRow> rows;
    std::map<string, size_t> counts;
    bool collapsed = false;
};

static Table table(SV data, bool units, const Table* stock = nullptr) {
    check(data);
    Lexer lex(data);
    if (lex.next() != "{" || lex.next() != (units ? "units" : "panel_control"))
        throw GEM_UNSUPPORTED;
    Table result;
    size_t parsed = 0;
    for (SV t = lex.next(); t != "}"; t = lex.next()) {
        if (t != "{" || ++parsed > 50000) throw GEM_UNSUPPORTED;
        size_t start = lex.p - 1;
        SV name = lex.next();
        if (units) {
            if (name.size() < 3 || name.front() != '"' || name.back() != '"') throw GEM_UNSUPPORTED;
            name = name.substr(1, name.size()-2);
        }
        if (name.empty() || name.find_first_of("\"{}()") != SV::npos) throw GEM_UNSUPPORTED;
        string id(name);
        auto& occurrences = result.counts[id];
        size_t occurrence = ++occurrences;
        id += '\0';
        id += std::to_string(occurrence);
        size_t depth = 0;
        bool position = false;
        string sig;
        for (;;) {
            auto token = lex.next();
            if (token.empty() || token == "(" || token == ")") throw GEM_UNSUPPORTED;
            if (token == "}" && depth == 0) break;
            if (token == "{") {
                if (!units && !depth) {
                    Lexer look = lex;
                    if (look.next() == "position") {
                        if (position) throw GEM_UNSUPPORTED;
                        position = true;
                        for (int i = 0; i < 2; ++i) {
                            auto num = look.next();
                            if (num.empty() || num.find_first_not_of("0123456789") != SV::npos)
                                throw GEM_UNSUPPORTED;
                        }
                        if (look.next() != "}") throw GEM_UNSUPPORTED;
                    }
                }
                ++depth;
            } else if (token == "}") --depth;
            else if (!depth) throw GEM_UNSUPPORTED;
            sig += token;
            sig += '\0';
        }
        if (!units && !position) throw GEM_UNSUPPORTED;
        // Only a unique stock key (or a new key) has one unambiguous slot.
        // Never coalesce stock multi-row entries, even if they look identical.
        if (units && stock && occurrence > 1) {
            string keyName(name);
            auto prior = stock->counts.find(keyName);
            if (prior == stock->counts.end() || prior->second == 1) {
                keyName += '\0';
                keyName += '1';
                if (result.rows.at(keyName).signature != sig) throw GEM_UNSUPPORTED;
                --occurrences;
                result.collapsed = true;
                continue;
            }
        }
        result.order.push_back(id);
        result.rows.emplace(id, TableRow{data.substr(start, lex.p - start), std::move(sig)});
    }
    if (!lex.next().empty()) throw GEM_UNSUPPORTED;
    return result;
}

static Keys insert_missing(const Keys& preferred, const Keys& extras) {
    std::map<string, Keys> before;
    for (auto& id : preferred) before.try_emplace(id);
    Keys pending, order;
    for (auto& id : extras) {
        auto anchor = before.find(id);
        if (anchor == before.end()) pending.push_back(id);
        else anchor->second.swap(pending);
    }
    for (auto& id : preferred) {
        auto& group = before.at(id);
        order.insert(order.end(), group.begin(), group.end());
        order.push_back(id);
    }
    order.insert(order.end(), pending.begin(), pending.end());
    return order;
}

static GemStatus merge_tables(GemBatch& batch, const string& path, const GemBytes* stock,
                              const GemBytes* layers, uint32_t count) {
    if (!stock) return GEM_UNSUPPORTED;
    bool units = path == "set/registry/unit.reg";
    SV base = text(*stock);
    auto original = table(base, units);
    auto order = original.order;
    auto rows = original.rows;
    Table winner;
    uint64_t size = stock->size;
    for (uint32_t i = 0; i < count; ++i) {
        size += layers[i].size;
        if (size > maxTotal) throw GEM_LIMIT;
        auto layer = table(text(layers[i]), units, &original);
        for (auto& [name, n] : layer.counts) {
            auto it = original.counts.find(name);
            size_t prior = it == original.counts.end() ? 0 : it->second;
            if ((prior > 1 || n > 1) && n != prior) return GEM_UNSUPPORTED;
        }
        Keys actual, expected;
        for (auto& id : original.order) {
            if (layer.rows.count(id)) expected.push_back(id);
            else rows.erase(id);
        }
        for (auto& id : layer.order) {
            auto old = original.rows.find(id);
            if (old != original.rows.end()) {
                actual.push_back(id);
                if (old->second.signature == layer.rows.at(id).signature) continue;
            }
            rows[id] = layer.rows.at(id);
        }
        order = actual != expected ? insert_missing(layer.order, order) : insert_missing(order, layer.order);
        if (order.size() > 50000) throw GEM_LIMIT;
        if (i+1 == count) winner = std::move(layer);
    }
    order.erase(std::remove_if(order.begin(), order.end(),
                              [&](auto& id) { return !rows.count(id); }), order.end());
    if (!winner.collapsed && order == winner.order && std::all_of(order.begin(), order.end(), [&](auto& id) {
            return rows.at(id).signature == winner.rows.at(id).signature;
        })) return GEM_PASS;
    string nl = base.find("\r\n") == SV::npos ? "\n" : "\r\n";
    string out = base.substr(0, 3) == "\xef\xbb\xbf" ? "\xef\xbb\xbf" : "";
    out += ";SDL" + nl + (units ? "{units" : "{panel_control") + nl;
    for (auto& id : order) {
        out += '\t';
        auto raw = rows.at(id).raw;
        for (size_t p = 0; p < raw.size(); ++p) {
            if (raw[p] == '\r' && p+1 < raw.size() && raw[p+1] == '\n') continue;
            if (raw[p] == '\n') out += nl;
            else out += raw[p];
        }
        out += nl;
        if (out.size() > maxFile) throw GEM_LIMIT;
    }
    if (order.empty()) out += nl;
    out += "}" + nl;
    add(batch, path, out);
    return GEM_OK;
}

#include "structure.inl"

int gem_merge(GemBatch* batch, const char* path, const GemBytes* stock,
              const GemBytes* layers, uint32_t count) {
    return update(batch, [&] {
        string k = key(path);
        if (!layers || count == 0) throw GEM_INVALID;
        if (count > 64) throw GEM_LIMIT;
        // New scripts have no common baseline. The game alone chooses their
        // winner unless a separate extension declaration targets them.
        if (!stock) return GEM_PASS;
        if (k == "set/registry/unit.reg" || k == "set/panel_control/right_emplacement.set") {
            bool mixed=false;
            try {
                for(uint32_t i=0;i<count && !mixed;++i){
                    Lexer tokens(text(layers[i]));
                    for(auto t=tokens.next();!t.empty();t=tokens.next())
                        if(t=="(" && tokens.next()=="include"){mixed=true;break;}
                }
                if(!mixed)return merge_tables(*batch,k,stock,layers,count);
            } catch(GemStatus e) {if(e!=GEM_UNSUPPORTED)throw;return GEM_UNSUPPORTED;}
        }
        if (stock && count > 1 && k != "set/interaction_entity/construction/placement.inc")
            return sdl::run(*batch,k,text(*stock),layers,count);
        if (k.substr(0, 4) != "set/" ||
            k.rfind("set/stuff/body/", 0) == 0 || k.rfind("set/stuff/head2/", 0) == 0 ||
            k.rfind("set/stuff/special/", 0) == 0 ||
            k == "set/breed/presets/perks/skills.inc" ||
            k == "set/interaction_entity/construction/placement.inc") throw GEM_UNSUPPORTED;
        unsigned remaining = 100000;
        uint64_t bytes = stock ? stock->size : 0;
        std::vector<Node> docs;
        docs.reserve(count);
        Row versions;
        for (uint32_t i = 0; i < count; ++i) {
            bytes += layers[i].size;
            if (bytes > maxTotal) throw GEM_LIMIT;
            docs.push_back(document(text(layers[i]), remaining));
            versions.push_back(&docs.back());
        }
        Node base = stock ? document(text(*stock), remaining) : Node{docs.back().head, {}};
        if (stock) {
            versions.erase(std::remove_if(versions.begin(), versions.end(),
                [&base](const Node* n) { return *n == base; }), versions.end());
        }
        auto merged = combine(base, versions);
        if (merged == docs.back()) return GEM_PASS;
        string output;
        if (text(layers[count-1]).substr(0, 3) == "\xef\xbb\xbf") output = "\xef\xbb\xbf";
        merged.write(output);
        output += '\n';
        add(*batch, std::move(k), output);
        return GEM_OK;
    });
}

#include "registration.inl"
#include "runtime.inl"
#include "export.inl"
#include "script_view.inl"
