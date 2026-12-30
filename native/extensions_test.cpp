#include "gem_core.h"
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#include <map>
#include <string>
#include <vector>
using std::string;
using Files=std::map<string,string>;
const string config="extensions/manifest.gem";
const string path="set/vision/vision.set";
const string stock=R"({visions {"tank" {h_fov 45} {range 50}} {"unused"}})";
const string inc="set/vision/probe.inc";
struct Fixture {
    std::vector<Files> files;
    Files result;
    string scratch,error;
    std::vector<uint32_t> owners;
    static int read(void* ctx,uint32_t id,const char* name,GemBytes* out){
        auto& h=*static_cast<Fixture*>(ctx);
        auto& f=h.files.at(id);
        if(!f.count(name))return GEM_PASS;
        h.scratch=f.at(name);
        *out={h.scratch.data(),static_cast<uint32_t>(h.scratch.size())};
        return GEM_OK;
    }
    static int emit(void* ctx,const char* key,GemBytes b){
        static_cast<Fixture*>(ctx)->result[key]=string(b.data,b.size);
        return GEM_OK;
    }
    Fixture(std::vector<Files> input):files(std::move(input)){
        auto s=gem_create();
        std::vector<GemLayer> layers;
        std::vector<std::vector<const char*>> names(files.size());
        for(size_t i=1;i<files.size();++i){
            for(auto& file:files[i])names[i].push_back(file.first.c_str());
            layers.push_back({names[i].data(),static_cast<uint32_t>(names[i].size())});
        }
        GemReport r{};
        int status=gem_reapply(s,1,GEM_OFFLINE_SHARED_VIEW,layers.data(),
            static_cast<uint32_t>(layers.size()),read,this,&r);
        auto v=gem_acquire_for(s,1);
        if(status<0){
            assert(!v);
            char reason[4096];
            int n=gem_error_text(s,reason,sizeof reason);
            assert(n>0);
            error.assign(reason,n);
        }else{
            assert(v && gem_visit(v,emit,this)==GEM_OK && r.outputs==result.size());
            uint32_t ids[16];
            int n=gem_extension_sources(v,path.c_str(),ids,16);
            assert(n>=0);
            owners.assign(ids,ids+n);
            gem_release(v);
        }
        gem_destroy(s);
    }
};
int main(){
    Files base{{path,stock}};
    const string side="extensions/"+path+".gem";
    Files standalone{{side,R"({patch {modify "visions/tank/h_fov" {value 92}}
        {when {exists "visions/unused"} {remove "visions/unused"}} {append "visions" {"probe"}}})"}};
    Fixture perFile({base,standalone});
    assert(perFile.error.empty()&&perFile.result.at(path).find("h_fov 92")!=string::npos);
    assert(perFile.result.at(path).find("unused")==string::npos&&perFile.result.at(path).find("probe")!=string::npos);
    assert(perFile.owners==std::vector<uint32_t>{1});
    Files mixedFiles{{config,R"({extension {prefer_extension}
        {patch "/set/vision/vision.set" {append "visions" {pre 1}}}})"},
        {side,R"({patch {modify "visions/pre" {value 2}}})"},{path,"{stale}"}};
    Fixture coexist({base,mixedFiles});
    assert(coexist.error.empty()&&coexist.result.at(path).find("{pre 2}")!=string::npos);
    assert(coexist.result.at(path).find("stale")==string::npos);
    mixedFiles[config]="{extension {prefer_extension}}";
    mixedFiles[side]=R"({patch {when {exists "visions/missing"} {remove "visions"}}})";
    assert(Fixture({base,mixedFiles}).result.at(path)==stock);
    for(string bad:{"{patch", "{patch {remove \"wrong\"}}", "{patch \"/set/other.inc\" {remove \"visions\"}}",
         "{patch {append \"visions\" (include \"missing.inc\")}}"}){
        Fixture invalid({base,{{side,bad}}});
        assert(invalid.error.find(side)!=string::npos);
    }
    const string missionSide="extensions/map/single/test/0.mi.gem";
    assert(Fixture({base,{{missionSide,R"({mission {include "/map/menu/main.mi"}})"}}}).error.empty());
    for(string selector:{"map/**/*.mi",R"(regex:map/(single|multi)/.*\.mi)"}){
        string rule="{mission \""+selector+"\" {include \"/map/menu/main.mi\"}}";
        assert(Fixture({base,{{config,"{extension {prefer_extension} "+rule+"}"}}}).error.empty());
        Fixture invalid({base,{{missionSide,rule}}});
        assert(invalid.error.find(missionSide)!=string::npos);
        assert(!Fixture({base,{{config,"{extension {prefer_extension \"/"+selector+"\"}}"}}}).error.empty());
    }
    auto patch=[](string ops){return Files{{config,"{extension {patch \"/"+path+"\" "+ops+"}}"}};};
    auto math=[&](string op){return patch("{modify \"visions/tank/h_fov\" "+op+"}");};
    Fixture stacked({base,math("{add 3}"),math("{mul 1.5}"),math("{sub 2}"),math("{div 4}")});
    assert(stacked.result.at(path).find("h_fov 17.5")!=string::npos&&stacked.owners.size()==4);
    Fixture arithmeticOrder({base,{{path,"{visions {\"tank\" {h_fov 12}}}"}},math("{mul 2}"),math("{add 3}")});
    assert(arithmeticOrder.result.at(path).find("h_fov 27")!=string::npos);
    auto calc=[&](string initial,string op){
        Fixture f({{{path,"{visions {tank {h_fov "+initial+"}}}"}},math(op)});
        return f.error.empty()?f.result.at(path):"error";
    };
    assert(calc(".1","{add +0.2}")=="{visions {tank {h_fov 0.3}}}");
    assert(calc("-1","{div 3}")=="{visions {tank {h_fov -0.333333}}}");
    assert(calc("-0.000003","{mul 0.5}")=="{visions {tank {h_fov -0.000002}}}");
    assert(calc("1000000000","{mul 0.125}")=="{visions {tank {h_fov 125000000}}}");
    assert(calc("999999999.125","{div -2}")=="{visions {tank {h_fov -499999999.5625}}}");
    assert(calc("0.75 ; comment\n","{sub 1}")=="{visions {tank {h_fov -0.25 ; comment\n}}}");
    for(string bad:{"{div -0.0}","{mul 1000000000}","{add nope}","{add 2 3}","{sub 0.0000001}","{div}","{mul nan}"})
        assert(!Fixture({base,math(bad)}).error.empty());
    for(string bad:{"\"4\"","1 2","%damage","(* 1.5 2)","1.2.3","1000000000","0x30","."})
        assert(calc(bad,"{add 1}")=="error");
    assert(calc("1000000000","{div 0.000001}")=="error");
    assert(calc("1000000000","{mul 1000000000}")=="error");
    Files macros{{path,R"((define "rifle"
    ("human health" tag("A") damage( 70 ) extra(4))
    ("armor health" damage(5)) ; ("human health" damage(88))
    ("penetration" args 10 7.5 2))
{from "rifle" ("human health" damage(55)) ("human health" damage(65))})"}};
    auto all=patch(R"({modify "/" {each_arg "human health" "damage" {add 3}}})");
    Fixture calls({macros,all});
    assert(calls.result.at(path)==R"((define "rifle"
    ("human health" tag("A") damage( 73 ) extra(4))
    ("armor health" damage(5)) ; ("human health" damage(88))
    ("penetration" args 10 7.5 2))
{from "rifle" ("human health" damage(58)) ("human health" damage(68))})");
    Fixture arg({macros,patch(R"({modify "define:rifle/human health" {arg "damage" {mul 1.5}}}
        {modify "define:rifle/penetration" {arg "%1" {div 2}}})")});
    assert(arg.result.at(path).find("damage( 105 )")!=string::npos&&arg.result.at(path).find("args 10 3.75 2")!=string::npos);
    assert(Fixture({base,all}).result.empty());
    assert(!Fixture({macros,patch(R"({modify "from/human health" {arg "damage" {add 1}}})")}).error.empty());
    assert(!Fixture({macros,patch(R"({modify "define:rifle/human health" {arg "missing" {add 1}}})")}).error.empty());
    for(string bad:{"damage(1 2)","damage(%variable)","damage(1) damage(2)","damage(3) damage(x)"})
        assert(!Fixture({{{path,"(\"human health\" "+bad+")"}},all}).error.empty());
    Files inventory{{path,R"({game_entity {extender "inventory" {box {item "sandbag" 1}}}})"}};
    auto addKit=patch(R"({append "game_entity/extender:inventory/Box" {item "kit" 1}})");
    Fixture kit({inventory,addKit});
    assert(kit.error.empty()&&kit.result.at(path).find("{box")!=string::npos);
    assert(kit.result.at(path).find("\"kit\"")!=string::npos&&kit.result.at(path).find("\"sandbag\"")!=string::npos);
    assert(!Fixture({inventory,patch(R"({remove "game_entity/Extender:Inventory"})")}).error.empty());
    assert(!Fixture({base,patch(R"({remove "visions/TANK"})")}).error.empty());
    assert(!Fixture({{{path,"{visions {BOX} {box}}"}},patch(R"({remove "visions/Box"})")}).error.empty());
    Fixture exact({{{path,"{visions {BOX} {box}}"}},patch(R"({remove "visions/BOX"})")});
    assert(exact.error.empty()&&exact.result.at(path).find("{box}")!=string::npos);
    Fixture placed({inventory,patch(R"({when {exists "Game_Entity/extender:inventory/BOX"}
        {append "game_entity/Extender:inventory/Box" before "ITEM:sandbag" {item "kit" 1}}})")});
    assert(placed.error.empty()&&placed.result.at(path).find("\"kit\"")<placed.result.at(path).find("\"sandbag\""));
    Files a=patch(R"({modify "visions/tank/h_fov" {value 80}}
                      {append {"new" {range 80}}}
                      {remove "visions/unused"})");
    Files b{{path,R"({visions {"tank" {h_fov 45} {range 100}} {"unused"}})"}};
    for(auto rows:{std::vector<Files>{base,a,b},std::vector<Files>{base,b,a}}){
        Fixture f(rows);
        assert(f.error.empty()&&f.result.size()==1&&f.owners.size()==1);
        auto& v=f.result.at(path);
        assert(v.find("h_fov 80")!=string::npos && v.find("range 100")!=string::npos);
        assert(v.find("unused")==string::npos && v.find("\"new\"")!=string::npos);
    }
    auto c=patch(R"({modify "visions/tank/h_fov" {value 45}})");
    Fixture reset({base,a,c});
    assert(reset.result.at(path).find("h_fov 45")!=string::npos && reset.owners.size()==2);
    Files native{{inc,"{one}"},{path,R"({visions (include "probe.inc")})"}};
    Files higher{{inc,"{two}"},{"gem_extensions/vision/never.inc","{three}"}};
    Fixture untouched({base,native,higher});
    assert(untouched.error.empty()&&untouched.result.empty());
    Files second{{"set/vision/second.inc","{two}"},{path,R"({visions (include "second.inc")})"}};
    Fixture imports({{{path,"{visions}"}},native,second});
    assert(imports.error.empty()&&imports.result.size()==1);
    auto& includes=imports.result.at(path);
    assert(includes.find("probe.inc")!=string::npos&&includes.find("second.inc")!=string::npos);
    assert(imports.owners.empty());
    Files script{{config,R"({extension
        {create "/set/vision/probe.inc" {file "extensions/probe.inc"}}
        {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}
    })"},{"extensions/probe.inc","{one}"}};
    Fixture added({base,script});
    assert(added.error.empty() && added.result.size()==2 && added.result.at(inc)=="{one}");
    assert(added.result.at(path).find("/set/vision/probe.inc")!=string::npos);
    native[config]=R"({extension {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}})";
    Fixture already({base,native});
    assert(already.error.empty()&&already.result.empty());
    Fixture obsolete({base,{{config,R"({extension {register "vision" {file "/set/vision/probe.inc"}}})"},{inc,"{x}"}}});
    assert(obsolete.error.find("patch + append")!=string::npos);
    auto twice=patch(R"({append "visions" (include "probe.inc") {same} {same}
        (include "/SET/vision/./PROBE.inc") (include "probe.inc" scale(2))
        (include "probe.inc" scale(2)) (include "probe.inc" scale(3))})");
    Fixture parameters({base,twice,{{inc,"{ok}"}}});
    auto& many=parameters.result.at(path);
    assert(many.find("PROBE.inc")==string::npos&&many.find("{same} {same}")!=string::npos&&
        many.find("scale(2)")!=string::npos&&many.find("scale(2)")==many.rfind("scale(2)")&&many.find("scale(3)")!=string::npos);
    auto request=patch(R"({append "visions" (include "probe.inc")})");
    Fixture indirect({{{path,R"({visions (include "middle.inc")})"},{"set/vision/middle.inc",R"((include "./probe.inc"))"},{inc,"{ok}"}},request});
    assert(indirect.error.empty()&&indirect.result.at(path).find("probe.inc")==string::npos);
    Fixture noFile({base,request});
    assert(noFile.error.find("probe.inc")!=string::npos);
    Fixture cycle({base,request,{{inc,R"((include "next.inc"))"},{"set/vision/next.inc",R"((include "probe.inc"))"}}});
    assert(cycle.error.find("cyclic")!=string::npos);
    Fixture badPath({base,patch(R"({append "visions" (include "../../../bad.inc")})")});
    assert(!badPath.error.empty());
    Fixture scopes({base,patch(R"({append "visions" {a (include "probe.inc")} {b (include "probe.inc")}})"),{{inc,"{ok}"}}});
    auto& scoped=scopes.result.at(path);
    assert(scoped.find("probe.inc")!=scoped.rfind("probe.inc"));
    Files anchors{{path,R"({visions (include "a.inc") (include "probe.inc") (include "z.inc")})"},
        {"set/vision/a.inc","{a}"},{"set/vision/z.inc","{z}"},{inc,"{p}"}};
    auto order=[&](string clause,std::vector<string> expected){
        Fixture f({anchors,patch("{append \"visions\" "+clause+" (include \"/set/vision/probe.inc\")} ")});
        assert(f.error.empty());
        auto& result=f.result.at(path);
        size_t start=0;
        for(auto& name:expected){
            auto at=result.find(name,start);
            assert(at!=string::npos);
            start=at+name.size();
        }
        assert(result.find("probe.inc")==result.rfind("probe.inc"));
    };
    order("first",{"probe.inc","a.inc","z.inc"});
    order("last",{"a.inc","z.inc","probe.inc"});
    order("before \"include:/SET/VISION/A.INC\"",{"probe.inc","a.inc","z.inc"});
    order("after \"include:z.inc\"",{"a.inc","z.inc","probe.inc"});
    Fixture around({base,patch(R"({append "visions" before "unused" {one} {two}} {append "visions" after "tank" {three}})")});
    auto& assembled=around.result.at(path);
    assert(assembled.find("tank")<assembled.find("three")&&assembled.find("three")<assembled.find("one")&&
        assembled.find("one")<assembled.find("two")&&assembled.find("two")<assembled.find("unused"));
    Fixture badAnchor({base,patch(R"({append "visions" after "include:absent.inc" {x}})")});
    assert(badAnchor.error.find("missing insertion anchor")!=string::npos);
    Fixture ambiguousAnchor({{{path,"{visions {a 1}{a 2}}"}},patch(R"({append "visions" before "a" {x}})")});
    assert(ambiguousAnchor.error.find("ambiguous insertion anchor")!=string::npos);
    auto dual=native;
    dual[config]=R"({extension {prefer_extension}
        {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}})";
    Fixture prefer({base,dual});
    auto& preferred=prefer.result.at(path);
    assert(preferred.find("tank")!=string::npos&&preferred.find("probe.inc")!=string::npos&&
        preferred.find("probe.inc")==preferred.rfind("probe.inc")&&!prefer.result.count(inc));
    for(auto rows:{std::vector<Files>{base,dual,b},std::vector<Files>{base,b,dual}}){
        Fixture others(rows);
        auto& out=others.result.at(path);
        assert(out.find("range 100")!=string::npos&&out.find("probe.inc")!=string::npos);
    }
    dual[config]=R"({extension {prefer_extension}
        {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}})";
    Fixture once({base,dual});
    assert(once.result.at(path).find("tank")!=string::npos&&
        once.result.at(path).find("probe.inc")==once.result.at(path).rfind("probe.inc"));
    dual[config]=R"({extension {prefer_extension}
        {patch "/set/vision/vision.set" {when {exists "visions/not_here"} {remove "visions/unused"}}}})";
    Fixture disabled({base,dual}),reverse({base,dual,b}),after({base,b,dual});
    assert(disabled.result.at(path)==stock&&reverse.result.empty()&&after.result.at(path)==b.at(path));
    dual[config]=R"({extension {prefer_extension "/set/vision/vision.set"}})";
    Fixture explicitPath({base,dual});
    assert(explicitPath.result.at(path)==stock);
    Fixture noBase({{},dual});
    assert(noBase.error.find("no replacement")!=string::npos);
    dual[config]=R"({extension {prefer_extension}
        {create "/set/vision/probe.inc" {file "extensions/probe.inc"}}
        {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}})";
    dual["extensions/probe.inc"]="{from_extension}";
    Fixture dualCreate({base,dual});
    assert(dualCreate.result.at(inc)=="{from_extension}"&&dualCreate.result.at(path).find("tank")!=string::npos);
    Fixture overrideCreated({base,script,higher});
    assert(overrideCreated.error.empty()&&overrideCreated.result.size()==1&&overrideCreated.result.count(path));
    Fixture duplicate({base,script,script});
    assert(duplicate.error.find("already exists")!=string::npos&&duplicate.result.empty());
    Fixture replacement({base,patch(R"({modify "visions/tank" {replace {"tank" {h_fov 120}}}})")});
    assert(replacement.result.at(path).find("h_fov 120")!=string::npos&&replacement.result.at(path).find("range")==string::npos);
    Files invalid=patch(R"({remove "visions/missing"})");
    Fixture missing({base,a,invalid});
    assert(missing.error.find("visions/missing")!=string::npos && missing.result.empty());
    Fixture ambiguous({{{path,"{visions {a 1}{a 2}}"}},patch(R"({remove "visions/a"})")});
    assert(ambiguous.error.find("ambiguous")!=string::npos);
    Files optional=patch(R"({when {equals "visions/tank/h_fov" 45}
                            {modify "visions/tank/h_fov" {value 80}}
                            {remove "visions/unused"}}
                        {when {exists "visions/unused"} {remove "visions/missing"}})");
    Fixture enabled({base,optional});
    assert(enabled.error.empty()&&enabled.result.at(path).find("h_fov 80")!=string::npos);
    Fixture skipped({base,a,optional});
    assert(skipped.error.empty()&&skipped.owners==std::vector<uint32_t>{1});
    Fixture absent({{},patch(R"({when {exists "visions"} {remove "visions"}})")});
    assert(absent.error.empty()&&absent.result.empty());
    Fixture badGuard({base,patch(R"({when {expr "bad"} {remove "visions/unused"}})")});
    assert(badGuard.error.find("exists or equals")!=string::npos);
    Fixture twins({{{path,"{visions {a 1}{a 2}}"}},patch(R"({when {exists "visions/a"} {remove "visions/a"}})")});
    assert(twins.error.find("ambiguous")!=string::npos);
    auto inactive=patch(R"({when {exists "visions/missing"} {remove "visions"}})");
    Files left{{path,R"({visions {"tank" {h_fov 10} {range 50}} {"unused"}})"}};
    Fixture ordinary({base,left,b}),extra({base,left,b,inactive});
    assert(extra.error.empty()&&extra.owners.empty()&&!ordinary.result.empty()&&extra.result==ordinary.result);
    auto raw=[](const string& s){return GemBytes{s.data(),static_cast<uint32_t>(s.size())};};
    char output[2048]{};
    auto& desired=enabled.result.at(path);
    int size=gem_export_patch(path.c_str(),raw(stock),raw(desired),output,sizeof output);
    assert(size>GEM_UNSUPPORTED);
    string generated(output,size);
    assert(generated.find("{when")==string::npos);
    Fixture roundTrip({base,{{config,"{extension "+generated+"}"}}});
    assert(roundTrip.error.empty()&&gem_compare_script(raw(desired),raw(roundTrip.result.at(path)))==GEM_OK);
    assert(gem_export_patch(path.c_str(),raw(stock),raw(stock),output,sizeof output)==GEM_PASS);
    assert(gem_export_patch(path.c_str(),raw(stock),raw(desired),output,2)==GEM_UNSUPPORTED);
    string basis=R"({visions (include "a.inc") (include "z.inc")})";
    string inserted=R"({visions {first} (include "a.inc") (include "probe.inc") (include "z.inc")})";
    size=gem_export_patch(path.c_str(),raw(basis),raw(inserted),output,sizeof output);
    assert(size>GEM_UNSUPPORTED);
    auto rules=string(output,size);
    assert(rules.find(" first")!=string::npos&&rules.find("before \"include:/set/vision/z.inc\"")!=string::npos);
    anchors[path]=basis;
    Fixture exported({anchors,{{config,"{extension "+rules+"}"}}});
    assert(exported.error.empty()&&gem_compare_script(raw(inserted),raw(exported.result.at(path)))==GEM_OK);
    Fixture escaped({base,{{config,R"({extension {create "/../evil.inc" {file "extensions/a.inc"}}})"}}});
    assert(!escaped.error.empty());
    Files sparse{{config,R"({extension {merge "skills" {file "extensions/engineer.inc"}}})"},
                 {"extensions/engineer.inc",R"((define "engineer" {barricade {"fortifications" "test"}}))"}};
    const string skills="set/breed/presets/perks/skills.inc";
    Fixture grants({{{skills,R"((define "engineer" {speed 1} {barricade {"fortifications" "original"}}))"}},sparse});
    auto& out=grants.result.at(skills);
    auto linkedSparse=sparse;
    linkedSparse.erase(config);
    linkedSparse["extensions/"+skills+".gem"]=R"({merge {file "extensions/engineer.inc"}})";
    Fixture sparseFile({{{skills,R"((define "engineer" {speed 1} {barricade {"fortifications" "original"}}))"}},linkedSparse});
    assert(sparseFile.error.empty()&&sparseFile.result==grants.result);
    assert(out.find("speed 1")!=string::npos && out.find("original")!=string::npos && out.find("test")!=string::npos);
}
