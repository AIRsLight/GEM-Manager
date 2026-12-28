#include "gem_core.h"
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#include <map>
#include <string>
#include <vector>

using std::string;
using Files = std::map<string,string>;
using Names = std::vector<std::pair<string,uint32_t>>;
static GemBytes bytes(const string& data) {
    return {data.data(),static_cast<uint32_t>(data.size())};
}
static int resolve(void* context, const char* name, GemBytes* data) {
    const auto& files = *static_cast<Files*>(context);
    auto it = files.find(name);
    if (it==files.end()) return GEM_PASS;
    *data = bytes(it->second);
    return GEM_OK;
}
static int emit(void* ctx, const char* path, uint32_t changed) {
    static_cast<Names*>(ctx)->emplace_back(path,changed);
    return GEM_OK;
}
int main() {
    auto* s = gem_create();
    auto* b = gem_begin();
    Files raw{{"interface/action/z.set","{z}"},{"interface/action/b.set","{old}"},
              {"gem_extensions/vision/one.inc","{one}"}};
    Files extra{{"interface/action/b.set","{new}"},{"interface/action/a.set","{a}"},
                {"interface/action/sub/c.set","{c}"}};
    for (auto& [key,data] : extra)
        assert(gem_put(b,key.c_str(),bytes(data))==GEM_OK);
    assert(gem_publish(s,b)==GEM_OK);
    auto* v = gem_acquire(s);
    const char* items[]{"interface/action/z.set","/INTERFACE\\action/B.set"};
    GemLayer list{items,2};
    Names names;
    assert(gem_list_scripts(v,"/interface\\ACTION",&list,emit,&names)==GEM_OK);
    Names expected{{items[0],0},{"interface/action/b.set",1},{"interface/action/a.set",1}};
    assert(names==expected);
    GemBytes data{};
    auto read = [&](const char* name) {return gem_read_script(v,name,resolve,&raw,&data);};
    assert(read(items[1])==GEM_OK && string(data.data,data.size)=="{new}");
    auto held=data;
    assert(read(items[0])==GEM_OK && string(data.data,data.size)=="{z}");
    assert(read("GEM_EXTENSIONS/vision/one.INC")==GEM_OK && data.size==5);
    assert(read("set/absent.inc")==GEM_PASS && !data.data && !data.size);
    assert(read("set/../a.inc")==GEM_INVALID);
    assert(read("set/inject.dll")==GEM_UNSUPPORTED);
    auto invalid=[](void*, const char*, GemBytes* out) -> int {
        *out={nullptr,10};
        return GEM_OK;
    };
    assert(gem_read_script(v,items[0],invalid,nullptr,&data)==GEM_FAILED && !data.size);
    GemReadback stats{};
    assert(gem_verify_scripts(v,resolve,&raw,&stats)==GEM_UNSUPPORTED);
    assert(!stats.matched && stats.different==1 && stats.missing==2);
    assert(gem_verify_scripts(v,resolve,&extra,&stats)==GEM_OK && stats.matched==3);
    assert(gem_verify_scripts(v,invalid,nullptr,&stats)==GEM_FAILED && !stats.matched);
    names.clear();
    items[1]="/INTERFACE/action/Z.set";
    assert(gem_list_scripts(v,"interface/action",&list,emit,&names)==GEM_DUPLICATE && names.empty());
    items[1]="interface/action/sub/c.set";
    assert(gem_list_scripts(v,"interface/action",&list,emit,&names)==GEM_INVALID && names.empty());
    items[1]="interface/action/b.set";
    assert(gem_publish(s,gem_begin())==GEM_OK);
    auto* next=gem_acquire(s);
    assert(gem_list_scripts(next,"interface/action",&list,emit,&names)==GEM_OK);
    assert(names.size()==2 && names[1].second==0);
    assert(gem_read_script(next,items[1],resolve,&raw,&data)==GEM_OK && string(data.data,data.size)=="{old}");
    assert(gem_read_script(next,"interface/action/a.set",resolve,&raw,&data)==GEM_PASS);
    assert(string(held.data,held.size)=="{new}");
    gem_release(next);
    gem_release(v);
    gem_destroy(s);
}
