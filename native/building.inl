// Align action calls by name, and individual skill grants by action name.
namespace {
constexpr SV actionsFile = "interface/action/fortify.set";
constexpr SV skillsFile = "set/breed/presets/perks/skills.inc";
constexpr SV specialtiesFile = "set/breed/presets/perks/specialties.inc";
using Rules = std::map<string, std::map<uint32_t, string>>;
using Fields = std::map<Keys, TableRow>;
struct Building {
    Fields rows;
    std::vector<Keys> order;
    void addRow(Keys id, SV raw) {
        Lexer tokens(raw);
        string signature;
        for (auto t = tokens.next(); !t.empty(); t = tokens.next()) {
            signature += t;
            signature += '\0';
        }
        if (!rows.emplace(id, TableRow{raw,std::move(signature)}).second) throw GEM_UNSUPPORTED;
        order.push_back(std::move(id));
        if (order.size() > 50000) throw GEM_LIMIT;
    }
};
void requireToken(Lexer& l, SV expected) {
    if (l.next() != expected) throw GEM_UNSUPPORTED;
}
string quoted(SV value) {
    if (value.size() < 3 || value.front() != '"' || value.back() != '"') throw GEM_UNSUPPORTED;
    return string(value.substr(1,value.size()-2));
}
// Called only on balanced input, with the opening delimiter consumed.
void finishBlock(Lexer& l, bool flat = false) {
    int depth = 1;
    while (depth) {
        auto t = l.next();
        if (t.empty()) throw GEM_UNSUPPORTED;
        if (t == "{" || t == "(") {
            if (flat) throw GEM_UNSUPPORTED;
            ++depth;
        } else if (t == "}" || t == ")") --depth;
    }
}

Building buildingRows(SV data, SV file) {
    const bool skills = file != actionsFile;
    check(data);
    Lexer l(data);
    Building result;
    std::set<string> definitions;
    for (SV t = l.next(); !t.empty(); t = l.next()) {
        if (t != "(") throw GEM_UNSUPPORTED;
        size_t start = l.p - 1;
        auto op = l.next();
        if (skills && op == "include") {
            auto path = readInclude(l, file);
            result.addRow({"@include",path}, data.substr(start,l.p-start));
        } else if (op == "define") {
            auto name = quoted(l.next());
            if (!definitions.insert(name).second || name == "@include") throw GEM_UNSUPPORTED;
            auto before = result.order.size();
            if (!skills) {
                finishBlock(l);
                result.addRow({"define",name}, data.substr(start,l.p-start));
            } else for (auto field = l.next(); field != ")"; field = l.next()) {
                auto mark = l.p-1;
                auto label = l.next();
                if (field == "(") {
                    auto call = quoted(label);
                    requireToken(l,")");
                    result.addRow({name,"call:"+call}, data.substr(mark,l.p-mark));
                } else if (field != "{" || label.empty() || label == "}") throw GEM_UNSUPPORTED;
                else if (label == "barricade") {
                    for (auto g = l.next(); g != "}"; g = l.next()) {
                        if (g != "{") throw GEM_UNSUPPORTED;
                        auto offset = l.p-1;
                        requireToken(l,"\"fortifications\"");
                        auto id = quoted(l.next());
                        requireToken(l,"}");
                        result.addRow({name,"barricade",id}, data.substr(offset,l.p-offset));
                    }
                } else {
                    finishBlock(l,true);
                    result.addRow({name,string(label)}, data.substr(mark,l.p-mark));
                }
            }
            if (before == result.order.size()) throw GEM_UNSUPPORTED;
        } else if (!skills) {
            quoted(op);
            string name;
            std::set<SV> params;
            for (auto arg = l.next(); arg != ")"; arg = l.next()) {
                if (arg.empty() || !params.insert(arg).second) throw GEM_UNSUPPORTED;
                requireToken(l,"(");
                if (arg == "name") {
                    name = l.next();
                    requireToken(l,")");
                } else finishBlock(l);
            }
            if (name.empty()) throw GEM_UNSUPPORTED;
            result.addRow({"action",name}, data.substr(start,l.p-start));
        } else throw GEM_UNSUPPORTED;
    }
    return result;
}

bool sameFields(const Fields& a, const Fields& b) {
    return a.size() == b.size() && std::equal(a.begin(),a.end(),b.begin(),[](auto& i,auto& j) {
        return i.first == j.first && i.second.signature == j.second.signature;
    });
}

string emitBuilding(const Building& merged, SV file, SV base) {
    const bool skills = file != actionsFile;
    string out;
    if (!skills) {
        out = "; Restart the game after changing this file.\n\n";
        for (SV kind : {"define","action"}) for (auto& id : merged.order) {
            if (id[0] != kind || !merged.rows.count(id)) continue;
            auto raw = merged.rows.at(id).raw;
            if (kind == "action") {
                Lexer l(raw);
                requireToken(l,"(");
                if (!merged.rows.count({"define",quoted(l.next())})) throw GEM_UNSUPPORTED;
            }
            out += raw;
            out += "\n\n";
        }
    } else {
        std::map<string,Keys> fields;
        Keys names;
        std::map<Keys,Keys> grouped;
        for (auto& id : merged.order) {
            if (!merged.rows.count(id)) continue;
            auto& row = merged.rows.at(id);
            if (id[0] == "@include") {
                out += row.raw;
                out += "\n\n";
                continue;
            }
            auto& list = fields[id[0]];
            if (list.empty()) names.push_back(id[0]);
            auto& values = grouped[{id[0],id[1]}];
            if (values.empty()) list.push_back(id[1]);
            values.emplace_back(row.raw);
        }
        for (auto& name : names) {
            out += "(define \"" + name + "\"\n";
            for (auto& field : fields.at(name)) {
                auto& values = grouped.at({name,field});
                if (field == "barricade") {
                    out += "\t{barricade\n";
                    for (auto& value : values) out += "\t\t" + value + "\n";
                    out += "\t}\n";
                } else out += "\t" + values.front() + "\n";
            }
            out += ")\n\n";
        }
    }
    if (out.empty()) throw GEM_UNSUPPORTED;
    out.pop_back();
    string result = base.substr(0,3) == "\xef\xbb\xbf" ? "\xef\xbb\xbf" : "";
    bool crlf = base.find("\r\n") != SV::npos;
    for (char c : normalized(out)) {
        if (c == '\n' && crlf) result += '\r';
        result += c;
    }
    if (result.size() > maxFile) throw GEM_LIMIT;
    if (!sameFields(merged.rows,buildingRows(result,file).rows)) throw GEM_UNSUPPORTED;
    return result;
}

GemStatus mergeBuilding(GemBatch& batch, const string& path, const Providers& ids,
                        const Copies& docs, Rules& rules) {
    if (!docs.stock.data) return GEM_UNSUPPORTED;
    bool skills = path != actionsFile;
    auto original = buildingRows(docs.base,path);
    Building merged = original, winner;
    std::set<Keys> seen(original.order.begin(),original.order.end());
    Rules actions;
    sdl::Decisions flags;
    std::map<Keys,std::vector<SV>> edits;
    std::map<Keys,string> compiled;
    auto site=[&](const Keys& key){
        return skills ? "define "+key[0]+" / "+key[1] : key[0]+" "+key[1];
    };
    for (size_t i = 0; i < ids.size(); ++i) {
        winner = buildingRows(text(docs.slices[i]),path);
        for (auto& key : original.order)if (!winner.rows.count(key)){
            if(edits.erase(key))flags.conflict(site(key));
            merged.rows.erase(key);
        }
        for (auto& key : winner.order) {
            auto& row = winner.rows.at(key);
            auto stock = original.rows.find(key);
            if (stock != original.rows.end() && stock->second.signature == row.signature) continue;
            if (skills && key.size() == 3 && rules.count(key[2])) {
                auto& variants = rules.at(key[2]);
                auto variant = variants.find(ids[i]);
                if (variant != variants.end() && variant->second != variants.rbegin()->second){
                    flags.conflict(site(key)+" / "+key[2]);
                    continue;
                }
            }
            if (!skills && key[0] == "action" && stock == original.rows.end())
                actions[key[1]][ids[i]] = row.signature;
            auto prev=merged.rows.find(key);
            if(stock!=original.rows.end() && prev==merged.rows.end())flags.conflict(site(key));
            if((skills || stock==original.rows.end()) && prev!=merged.rows.end() &&
                (stock==original.rows.end() || prev->second.signature!=stock->second.signature) &&
                prev->second.signature!=row.signature)flags.conflict(site(key));
            if(stock!=original.rows.end())edits[key].push_back(row.raw);
            if (seen.insert(key).second) merged.order.push_back(key);
            merged.rows[key] = row;
        }
    }
    // Borrow inputs only from the immutable documents, never from the previous
    // merged row: a later mod may revert just one argument to the stock value.
    unsigned budget=600000;
    if(!skills)for(auto& [key,variants]:edits){
        if(variants.size()<2)continue;
        auto base=sdl::parse(original.rows.at(key).raw,budget);
        std::vector<sdl::Block> bodies;
        for(auto raw:variants)bodies.push_back(sdl::parse(raw,budget));
        sdl::Versions versions;
        for(auto& body:bodies)versions.push_back(&body.children.at(0));
        sdl::Decisions local;
        auto& output=compiled[key];
        output=sdl::merge(base.children.at(0),versions,path,1,local);
        if(local.partial && local.notes.empty())flags.conflict(site(key));
        else flags.absorb(local);
        Building verified;
        verified.addRow(key,output);
        merged.rows[key]=std::move(verified.rows.at(key));
    }
    bool rewrite = !sameFields(merged.rows,winner.rows);
    if (rewrite) add(batch,path,emitBuilding(merged,path,docs.base));
    if (!skills) rules.swap(actions);
    flags.commit(batch,path);
    return rewrite ? GEM_OK : GEM_PASS;
}
}
