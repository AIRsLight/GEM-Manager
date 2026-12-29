#include "gem_core.h"
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#include <string>
#include <vector>
using std::string;
struct Test {
    std::vector<string> src;
    string result,notes;
    int decision;
    bool patched;
    static int read(void* ctx,uint32_t id,const char*,GemBytes* out){
        auto& s=static_cast<Test*>(ctx)->src.at(id);
        if(!id && s.empty())return GEM_PASS;
        *out={s.data(),static_cast<uint32_t>(s.size())};
        return GEM_OK;
    }
    Test(std::vector<string> data,const char* path="set/macro_test.inc"):src(std::move(data)){
        auto store=gem_create();
        std::vector<GemLayer> layers(src.size()-1,GemLayer{&path,1});
        GemReport r{};
        auto status=gem_reapply(store,1,GEM_OFFLINE_SHARED_VIEW,layers.data(),
            static_cast<uint32_t>(layers.size()),read,this,&r);
        assert(status==GEM_OK || status==GEM_PASS);
        auto view=gem_acquire_for(store,1);
        GemBytes out{};
        decision=gem_decision(view,path);
        patched=gem_lookup(view,path,&out)==GEM_OK;
        result=patched?string(out.data,out.size):src.back();
        if(gem_macro_notes(view,path,&out)==GEM_OK)notes.assign(out.data,out.size);
        gem_release(view);
        gem_destroy(store);
    }
    bool has(const char* s)const{return result.find(s)!=string::npos;}
};
int main(){
    const string def=R"((define "build" {time %time} {cost %cost}) )";
    const string stock=def+R"(("build" name(foxhole) time(30) cost(1)))";
    const string a=def+R"(("build" name(foxhole) time(15) cost(1)))";
    const string b=def+R"(("build" name(foxhole) time(30) cost(2)))";
    const string c=def+R"(("build" name(foxhole) time(8) cost(1)))";
    for(auto path:{"set/test.inc","interface/action/fortify.set"}){
        for(auto rows:{std::vector<string>{stock,a,b},std::vector<string>{stock,b,a}}){
            Test t(rows,path);
            assert(t.patched && !t.decision && t.has("time(15)") && t.has("cost(2)"));
        }
        Test priority({stock,a,b,c},path);
        assert(priority.patched && priority.decision==1 && priority.has("time(8)") && priority.has("cost(2)"));
        assert(priority.notes.find("name(foxhole) / time")!=string::npos);
        Test winner({stock,a,c},path);
        assert(!winner.patched && winner.decision==1 && !winner.notes.empty());
    }
    Test args({R"(("p" args "a" 5))",R"(("p" args "b" 5))",R"(("p" args "a" 8))"});
    assert(args.patched && !args.decision && args.has(R"(args "b" 8)"));
    Test arity({R"(("p" args 1 2))",R"(("p" args 1 2 3))",R"(("p" args 4 2))"});
    assert(arity.decision==1 && !arity.patched);
    Test dup({R"(("p" a(1) b(2)))",R"(("p" a(1) a(2) b(3)))",R"(("p" a(2) b(2)))"});
    assert(dup.decision==1 && !dup.patched);
    Test payload({R"(("p" a(1) b(2) c()))",R"(("p" a() b(2) c()))",
                  R"(("p" a(1) b({outer ("q" x("a ) ; b"))}) c()))"});
    assert(!payload.decision && payload.has("a()") && payload.has("b({outer") && payload.has("c()"));
    Test removed({R"(("p" a(1) b(2)))",R"(("p" a(1)))",R"(("p" a(5) b(2)))"});
    assert(removed.patched && removed.has("a(5)") && !removed.has("b("));
    Test nested({R"((define "x" ("p" name(%name) a(1) b(2))))",
                 R"((define "x" ("p" name(%name) a(3) b(2))))",
                 R"((define "x" ("p" name(%name) a(1) b(4))))"});
    assert(!nested.decision && nested.has("name(%name) a(3) b(4)"));
    const string flat=def+"{time 30} {cost 5}";
    for(auto rows:{std::vector<string>{stock,a,flat},std::vector<string>{stock,flat,a}}){
        Test t(rows);
        assert(!t.decision && t.patched && !t.has("name(foxhole)") && t.has("time 15") && t.has("cost 5"));
    }
    Test changed({stock,R"((define "build" {time 9} {cost %cost}) ("build" name(foxhole) time(30) cost(1)))",flat});
    assert(changed.patched && !changed.decision && changed.has("{ time 9 }") && changed.has("cost 5"));
    Test repeat({R"(("p" a(1)) ("p" a(2)))",R"(("p" a(3)) ("p" a(2)))",R"(("p" a(1)) ("p" a(4)))"});
    assert(!repeat.patched && repeat.decision==2);
    Test library({"",R"((define "x" {a 1}))",R"((define "y" {b 3}))"});
    assert(!library.patched && !library.decision && !library.has("{a 1}") && library.has("{b 3}"));
    Test collision({"",R"((define "x" {a 1}))",R"((define "x" {b 3}))"});
    assert(!collision.patched && !collision.decision && collision.notes.empty());
    Test mixed({"",def+R"(("build" time(3)))",stock});
    assert(!mixed.patched && !mixed.decision);
    Test action({R"((define "dig" {Action "%name" {Cost %cost} %d {Spacing %gap} {Instructions {wait 1} %e}}))",
                 R"((define "dig" {Action "%name" {Cost 2} %d {Spacing %gap} {Instructions {wait 1} %e}}))",
                 R"((define "dig" {Action "%name" {Cost %cost} %d {Spacing 120} {Instructions {wait 1} %e}}))"},
                 "interface/action/fortify.set");
    assert(!action.decision && action.has("{Cost 2} %d {Spacing 120}") && action.has("{wait 1} %e"));
    Test event({R"({on spawn ("move" x(0) y(0))})",R"({on spawn ("move" x(1) y(0))})",R"({on spawn ("move" x(0) y(2))})"});
    assert(!event.decision && event.has("x(1) y(2)"));
}
