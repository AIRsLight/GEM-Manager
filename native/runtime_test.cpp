#include "gem_core.h"
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#include <map>
#include <string>
#include <vector>
#include <future>
using std::string;
using Files = std::map<string,string>;
const char* path = "set/sample.set";
const char* ext = "gem_extensions/vision/one.inc";
const char* root = "set/vision/vision.set";
struct Host {
    std::vector<Files> data;
    std::promise<void> started, resume;
    bool block = false;
    size_t reads = 0;
    string scratch;
};
static int readLayer(void* ptr, uint32_t id, const char* name, GemBytes* out) {
    auto& h = *static_cast<Host*>(ptr);
    ++h.reads;
    if (h.block) {
        h.block = false;
        h.started.set_value();
        h.resume.get_future().wait();
    }
    const auto& f = h.data.at(id);
    if (!f.count(name)) return GEM_PASS;
    h.scratch = f.at(name);
    *out = {h.scratch.data(), static_cast<uint32_t>(h.scratch.size())};
    return GEM_OK;
}
static string get(GemView* v, const char* name) {
    GemBytes bytes{};
    assert(gem_lookup(v, name, &bytes) == GEM_OK);
    return string(bytes.data, bytes.size);
}
int main() {
    auto* s = gem_create();
    Host h;
    h.data = {{{path,"{root {a 0} {b 0} {c 0}}"}, {root,"{visions}"}},
              {{path,"{root {a 4} {b 1} {c 0}}"}, {ext,"{one}"}},
              {{path,"{root {a 7} {b 0} {c 2}}"}}};
    h.data[1]["extensions/manifest.gem"]=R"({extension {patch "/set/vision/vision.set" {append "visions" (include "/gem_extensions/vision/one.inc")}}})";
    const char* first[]{"/SET\\sample.set",ext,"extensions/manifest.gem"};
    const char* second[]{path};
    GemLayer mods[]{{first,3},{second,1}};
    GemReport r{};
    auto apply = [&](uint64_t rev) {
        return gem_reapply(s,rev,GEM_OFFLINE_SHARED_VIEW,mods,2,readLayer,&h,&r);
    };
    assert(apply(1) == GEM_OK && r.outputs == 2 && r.includes == 1 && r.conflicts == 1);
    auto* held = gem_acquire_for(s,1);
    const char* outputs[]{root,"/SET\\sample.set"};
    GemLayer mounted{outputs,2};
    GemCoverage coverage{};
    assert(gem_check_mount(held,&mounted,&coverage) == GEM_OK && !coverage.missing && !coverage.stale);
    mounted.count = 1;
    assert(gem_check_mount(held,&mounted,&coverage) == GEM_UNSUPPORTED);
    assert(coverage.missing == 1 && !coverage.stale);
    mounted.count = 2;
    outputs[1] = "interface/action/previous.set";
    assert(gem_check_mount(held,&mounted,&coverage) == GEM_UNSUPPORTED);
    assert(coverage.missing == 1 && coverage.stale == 1);
    outputs[1] = "/SET/VISION/vision.set";
    assert(gem_check_mount(held,&mounted,&coverage) == GEM_DUPLICATE);
    assert(!coverage.missing && !coverage.stale);
    outputs[1] = "other/never.dll";
    assert(gem_check_mount(held,&mounted,&coverage) == GEM_INVALID);
    outputs[1] = path;
    string original = get(held,path);
    assert(original.find("{a 7}") != string::npos && original.find("{b 1}") != string::npos);
    assert(get(held,root).find(ext) != string::npos);
    Files enumerated;
    assert(gem_visit(held, [](void* ctx,const char* name,GemBytes bytes) -> int {
        static_cast<Files*>(ctx)->emplace(name,string(bytes.data,bytes.size));
        return GEM_OK;
    }, &enumerated) == GEM_OK);
    assert(enumerated.size() == 2 && enumerated.at(path) == original && enumerated.at(root) == get(held,root));
    std::swap(mods[0],mods[1]);
    h.data[1].swap(h.data[2]);
    assert(apply(2) == GEM_OK && !gem_acquire_for(s,1));
    auto* next = gem_acquire_for(s,2);
    assert(get(next,path).find("{a 4}") != string::npos);
    gem_release(next);
    h.data[2][path] = "{root {a 9} {b 2} {c 0}}";
    assert(apply(3) == GEM_OK);
    next = gem_acquire_for(s,3);
    assert(get(next,path).find("{a 9}") != string::npos);
    assert(gem_check_mount(next,&mounted,&coverage) == GEM_OK);
    gem_release(next);
    h.data[2][ext] = "(include \"one.inc\")";
    assert(apply(4) < 0 && !gem_acquire(s) && !gem_acquire_for(s,4));
    h.data[2][ext] = "{one}";
    assert(apply(5) == GEM_OK);
    auto reads = h.reads;
    assert(gem_reapply(s,6,99,mods,2,readLayer,&h,&r) == GEM_PASS && h.reads == reads);
    next = gem_acquire_for(s,6);
    assert(next && !gem_count(next));
    assert(gem_check_mount(next,&mounted,&coverage) == GEM_UNSUPPORTED);
    assert(!coverage.missing && coverage.stale == 2);
    GemLayer empty{};
    assert(gem_check_mount(next,&empty,&coverage) == GEM_OK);
    gem_release(next);
    h.block = true;
    auto slow = std::async(std::launch::async,[&] {return apply(7);});
    h.started.get_future().wait();
    assert(!gem_acquire(s));
    assert(gem_reapply(s,8,GEM_OFFLINE_SHARED_VIEW,nullptr,0,nullptr,nullptr,nullptr) == GEM_PASS);
    h.resume.set_value();
    assert(slow.get() == GEM_SUPERSEDED && apply(8) == GEM_SUPERSEDED);
    next = gem_acquire_for(s,8);
    assert(next && gem_count(next) == 0 && get(held,path) == original);
    gem_release(next);
    gem_release(held);
    first[0] = "set/../escape.set";
    assert(apply(9) == GEM_INVALID && !gem_acquire(s));
    const char* item = "set/stuff/body/test";
    mods[1].count=1;
    h.data[0][item]="{item {inventory {size 1 1}}}";
    first[0] = second[0] = item;
    h.data[1][item] = "{item {tag 2} {inventory {size 4 5} {weight 1}}}";
    h.data[2][item] = "{item {mass 9} {inventory {size 2 2}}}";
    assert(apply(10) == GEM_OK);
    next = gem_acquire_for(s,10);
    auto merged = get(next,item);
    for (auto field : {"{weight 1}","{size 2 2}","{tag 2}","{mass 9}"})
        assert(merged.find(field) != string::npos);
    gem_release(next);
    first[1] = "extensions/manifest.gem";
    first[2] = "set/custom.inc";
    mods[1].count=3;
    h.data[2][first[1]] = R"({extension {patch "/set/vision/vision.set" {append "visions" (include "/set/custom.inc")}}})";
    h.data[2][first[2]] = "{new_vision}";
    assert(apply(11) == GEM_OK && r.includes == 1);
    next = gem_acquire_for(s,11);
    assert(get(next,root).find("/set/custom.inc") != string::npos);
    gem_release(next);
    h.data[2].erase(first[2]);
    assert(apply(12) < 0 && !gem_acquire(s));
    const char* units = "set/registry/unit.reg";
    const char* perks = "set/breed/presets/perks/specialties.inc";
    mods[1].count = 1;
    first[0] = second[0] = units;
    h.data[0][units] = R"({units {"x"{v 0}} {"y"{v 1}} {"y"{v 2}} {"gone"}})";
    h.data[1][units] = R"({units {"x"{v 7}} {"y"{v 1}} {"y"{v 2}} {"a"} {"a"} {"new"{v 3}}})";
    h.data[2][units] = R"({units {"x"{v 0}} {"y"{v 1}} {"y"{v 2}} {"gone"} {"x" {v 0}} {"new"{v 4}}})";
    assert(apply(13) == GEM_OK && !r.fallback && r.outputs == 1);
    next = gem_acquire_for(s,13);
    merged = get(next,units);
    for (auto field : {R"("x"{v 7})",R"("y"{v 1})",R"("y"{v 2})",R"("a")",R"("new"{v 4})"})
        assert(merged.find(field) != string::npos && merged.find(field) == merged.rfind(field));
    assert(merged.find("gone") == string::npos && merged.find("{v 0}") == string::npos);
    gem_release(next);
    h.data[1][units] = R"({units {"x"{v 0}} {"x"{v 1}}})";
    assert(apply(14) == GEM_PASS && r.fallback == 1 && !r.outputs);
    h.data[1][units] = R"({units {"y"{v 1}}})";
    assert(apply(15) == GEM_PASS && r.fallback == 1 && !r.outputs);
    first[0] = second[0] = perks;
    h.data[0][perks] = R"((include "skills.inc")(define "medic" {"speed" 1}))";
    h.data[1][perks] = R"((include "skills.inc")(define "medic" {"speed" 2} {"a" 1})(define "extra" {"b" 1}))";
    h.data[2][perks] = R"((include "skills.inc")(define "medic" {"speed" 3}))";
    assert(apply(16) == GEM_OK && !r.fallback && r.outputs == 1);
    next = gem_acquire_for(s,16);
    merged = get(next,perks);
    for (auto field : {"include","\"extra\"","\"speed\" 3","\"a\" 1"})
        assert(merged.find(field) != string::npos && merged.find(field) == merged.rfind(field));
    gem_release(next);
    const char* entry="set/interaction_entity/entity.set";
    const char* actor="entity/cannon/test.def";
    const char* fragment="properties/test.ext";
    const char* preset="set/stuff/test/.presets";
    const char* graph="set/test.inc";
    const char* malformed="set/broken.set";
    const char* calls="interface/action/custom.set";
    const char* bare="properties/selection/test.inc";
    const char* multiple="set/registry/camera.reg";
    const char* rows[]{entry,actor,fragment,preset,graph,malformed,calls,bare,multiple,units};
    mods[0]=mods[1]={rows,10};
    for(auto name:{"a","b","c","d"})h.data[0][string("set/interaction_entity/")+name+".inc"]="{dummy}";
    h.data[0][entry]=R"({entities (include "a.inc")(include "b.inc")})";
    h.data[1][entry]=R"({entities (include "a.inc")(include "c.inc")(include "b.inc")})";
    h.data[2][entry]=R"({entities (include "a.inc")(include "d.inc")(include "b.inc")})";
    h.data[0][actor]=R"({actor {props "tank" "obsolete"} {extender "inventory"{Box}}})";
    h.data[1][actor]=R"({actor {props "tank" "anim"} {extender "inventory"{Box {item "kit" 5}{item "ammo" 4}}}})";
    h.data[2][actor]=R"({actor {props "tank" "radio" "radio"} {extender "inventory"{Box {item "kit" 10}{item "tool" 8}}}})";
    h.data[0][fragment]="actor {a 0} {b 0}";
    h.data[1][fragment]="actor {a 2} {b 0}";
    h.data[2][fragment]="actor {a 0} {b 3}";
    h.data[0][preset]=R"((define "medic"{speed 1}{health 1}))";
    h.data[1][preset]=R"((define "medic"{speed 2}{health 1}))";
    h.data[2][preset]=R"((define "medic"{speed 1}{health 3}))";
    h.data[0][graph]="{root {on spawn {a 0}} {b 0}}";
    h.data[1][graph]="{root {on spawn {a 1}} {b 4}}";
    h.data[2][graph]="{root {on spawn {a 2}} {b 0}}";
    h.data[0][malformed]="{x}";
    h.data[1][malformed]="{x";
    h.data[2][malformed]="{x {y}}";
    h.data[0][calls]=R"(("build" name(a) time(1)))";
    h.data[1][calls]=R"(("build" name(a) time(1)) ("build" name(b) time(2)))";
    h.data[2][calls]=R"(("build" name(a) time(1)) ("build" name(c) time(3)))";
    h.data[0][bare]=R"((include "a.inc" scale(1)))";
    h.data[1][bare]=R"((include "a.inc" scale(1))(include "a.inc" scale(2)))";
    h.data[2][bare]=R"((include "a.inc" scale(1))(include "a.inc" scale(3)))";
    h.data[0][multiple]="{a {zoom 1}} {b {fov 2}}";
    h.data[1][multiple]="{a {zoom 8}} {b {fov 2}}";
    h.data[2][multiple]="{a {zoom 1}} {b {fov 5}}";
    h.data[0][units]=R"({units {"x"{v 0}}})";
    h.data[1][units]=R"({units {"x"{v 0}} {"x"{v 7}} (include "extra.inc")})";
    h.data[2][units]=R"({units {"x"{v 0}} {"y"{v 3}}})";
    assert(apply(17)==GEM_OK && r.fallback==1 && r.outputs==9);
    next=gem_acquire_for(s,17);
    auto has=[&](const char* p,const char* word){return get(next,p).find(word)!=string::npos;};
    auto refs=get(next,entry);
    assert(refs.find("a.inc")<refs.find("c.inc") && refs.find("c.inc")<refs.find("d.inc") &&
           refs.find("d.inc")<refs.find("b.inc") && has(entry,"b.inc"));
    for(auto word:{"anim","radio","\"kit\" 10","\"ammo\" 4","\"tool\" 8"})assert(has(actor,word));
    assert(!has(actor,"obsolete") && !has(actor,"\"kit\" 5"));
    assert(has(fragment,"actor") && has(fragment,"a 2") && has(fragment,"b 3"));
    assert(has(preset,"speed 2") && has(preset,"health 3"));
    assert(has(graph,"a 2") && has(graph,"b 4") && !has(graph,"a 1"));
    assert(gem_decision(next,graph)==1 && gem_decision(next,malformed)==2);
    assert(has(calls,"name(a)") && has(calls,"name(b)") && has(calls,"name(c)"));
    assert(has(bare,"scale(1)") && has(bare,"scale(2)") && has(bare,"scale(3)"));
    assert(has(multiple,"zoom 8") && has(multiple,"fov 5"));
    assert(has(units,"extra.inc") && has(units,"v 7") && has(units,"v 3"));
    gem_release(next);
    h.data[0]["set/interaction_entity/d.inc"]=R"((include "d.inc"))";
    assert(apply(18)==GEM_OK && r.fallback==2 && r.outputs==8);
    next=gem_acquire_for(s,18);
    assert(gem_decision(next,entry)==2);
    gem_release(next);
    gem_destroy(s);
}
