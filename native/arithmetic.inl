// Fixed point, matching the desktop option editor. Avoid floating point
// artifacts and locale-dependent parsing in the generated game resources.
namespace arithmetic {
constexpr int64_t scale=1000000,limit=1000000000LL*scale;
static int64_t number(SV s){
    bool negative=!s.empty()&&s.front()=='-';
    if(negative||(!s.empty()&&s.front()=='+'))s.remove_prefix(1);
    bool point=false,digits=false;
    int64_t value=0,place=scale;
    for(char c:s){
        if(c=='.'&&!point){point=true;continue;}
        if(c<'0'||c>'9')fail("expected a numeric literal");
        digits=true;
        if(point){
            place/=10;
            if(!place&&c!='0')fail("more than six decimal places");
            value+=(c-'0')*place;
        }else value=value*10+(c-'0')*scale;
        if(value>limit)fail("number outside +/- 1000000000");
    }
    if(!digits)fail("expected a numeric literal");
    return negative?-value:value;
}
static string format(int64_t value){
    if(value < -limit||value>limit)fail("arithmetic result outside +/- 1000000000");
    auto magnitude=value<0?-value:value;
    auto result=std::to_string(magnitude/scale);
    if(magnitude%scale){
        result+="."+std::to_string(scale+magnitude%scale).substr(1);
        while(result.back()=='0')result.pop_back();
    }
    return value<0?"-"+result:result;
}
// MSVC x64: form a full-width product before dividing. Round ties away from zero.
static int64_t ratio(uint64_t a,uint64_t b,uint64_t divisor){
    if(!divisor)fail("division by zero");
    uint64_t high=0,remainder=0;
    auto low=_umul128(a,b,&high);
    if(high>=divisor)fail("arithmetic overflow");
    auto result=_udiv128(high,low,divisor,&remainder);
    if(result>uint64_t(limit))fail("arithmetic overflow");
    return static_cast<int64_t>(result+(remainder*2>=divisor?1:0));
}
static bool operation(SV name){
    return name=="add"||name=="sub"||name=="mul"||name=="div";
}
struct Calculation {
    SV kind;
    int64_t operand;
    explicit Calculation(const Block& b):kind(b.head()),operand(0){
        if(b.open!='{'||!operation(kind)||b.atoms.size()!=2||!b.children.empty())
            fail("expected {add|sub|mul|div number}");
        operand=number(b.atoms[1]);
        if(kind=="div"&&!operand)fail("division by zero");
    }
    string operator()(SV token) const {
        auto value=number(token);
        if(kind=="add")return format(value+operand);
        if(kind=="sub")return format(value-operand);
        auto a=uint64_t(value<0?-value:value),b=uint64_t(operand<0?-operand:operand);
        auto result=kind=="mul"?ratio(a,b,scale):ratio(a,scale,b);
        return format((value<0)!=(operand<0)?-result:result);
    }
};
static void field(string& doc,const Block& node,const Calculation& calc){
    if(node.open!='{'||node.atoms.size()!=2||!node.children.empty())
        fail("arithmetic requires a single numeric field");
    Lexer in(node.raw);
    in.next();in.next();
    auto original=in.next();
    auto result=calc(original);
    if(number(result)!=number(original))replace(doc,original,result);
}
// Keep raw GEM spelling, comments, other parameters, and argument order.
static SV argument(const Block& node,const string& key,bool optional){
    if(!sdl::isCall(node))fail("arg requires a macro call");
    sdl::Call call;
    try{call=sdl::readCall(node.raw);}
    catch(GemStatus){fail("unsupported or duplicate macro arguments: "+string(node.head()));}
    auto found=call.fields.find(key);
    if(found==call.fields.end()){
        if(optional)return {};
        fail("missing macro argument: "+key);
    }
    auto raw=found->second.raw;
    if(call.positional)return raw;
    Lexer in(raw);
    in.next();
    auto atom=in.next();
    if(atom.empty()||atom==")"||in.next()!=")")fail("expected a single numeric argument: "+key);
    return atom;
}
static bool arguments(string& doc,const Block& node,const Block& edit){
    bool all=edit.head()=="each_arg";
    if(edit.open!='{'||edit.atoms.size()!=(all?3u:2u)||edit.children.size()!=1||edit.interleaved)
        fail("expected {arg \"key\" {operation number}} or {each_arg \"macro\" \"key\" {operation number}}");
    auto key=literal(edit.atoms.back());
    auto macro=all?literal(edit.atoms[1]):string{};
    Calculation calc(edit.children.front());
    // Build forward from the immutable source; never shift offsets between hits.
    size_t pos=0;
    string output;
    bool matched=false;
    auto walk=[&](auto&& self,const Block& b)->void{
        if(!all||(sdl::isCall(b)&&token(b.head())==macro)){
            auto original=argument(b,key,all);
            if(!original.empty()){
                matched=true;
                auto result=calc(original);
                if(number(result)!=number(original)){
                    size_t start=offset(doc,original);
                    if(start<pos)fail("overlapping macro arguments");
                    sdl::append(output,SV(doc).substr(pos,start-pos));
                    sdl::append(output,result);
                    pos=start+original.size();
                }
            }
        }
        if(all)for(auto& child:b.children)self(self,child);
    };
    walk(walk,node);
    if(pos){
        sdl::append(output,SV(doc).substr(pos));
        doc.swap(output);
    }
    return matched;
}
}
