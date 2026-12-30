using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using static GEM.Texts;

namespace GEM {
[DataContract]
sealed class OptionChoice {
    [DataMember(Name="value",IsRequired=true)] public string Value {get;set;}
    [DataMember(Name="label")] public string Label {get;set;}
    [DataMember(Name="labelEn")] public string LabelEn {get;set;}
    public override string ToString()=>English&&!string.IsNullOrEmpty(LabelEn)?LabelEn:Label??Value;
}

[DataContract]
sealed class ModOption {
    [DataMember(Name="id",IsRequired=true)] public string Id {get;set;}
    [DataMember(Name="type",IsRequired=true)] public string Kind {get;set;}
    [DataMember(Name="label")] public string Label {get;set;}
    [DataMember(Name="labelEn")] public string LabelEn {get;set;}
    [DataMember(Name="description")] public string Help {get;set;}
    [DataMember(Name="descriptionEn")] public string HelpEn {get;set;}
    [DataMember(Name="default",IsRequired=true)] public object Initial {get;set;}
    [DataMember(Name="choices")] public OptionChoice[] Choices {get;set;}
    [DataMember(Name="min")] public decimal? Minimum {get;set;}
    [DataMember(Name="max")] public decimal? Maximum {get;set;}
    [DataMember(Name="step")] public decimal? StepSize {get;set;}
    [DataMember(Name="maxLength")] public int? TextLimit {get;set;}
    public string Title=>English&&!string.IsNullOrEmpty(LabelEn)?LabelEn:Label??Id;
    public string Description=>English&&!string.IsNullOrEmpty(HelpEn)?HelpEn:Help;
    public bool Numeric=>Kind=="number"||Kind=="slider";
    public decimal Min=>Minimum??0;
    public decimal Max=>Maximum??100;
    public decimal Step=>StepSize??1;
    public int Limit=>TextLimit??128;
    public string Default {get;private set;}
    public string Value {get;set;}
    public static string Format(decimal n)=>n.ToString("0.######",CultureInfo.InvariantCulture);
    public static bool Parse(string input,out decimal n)=>decimal.TryParse(input,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n);
    public string Normalize(string input){
        if(input==null)return null;
        if(Numeric){
            if(!Parse(input,out decimal v)||v<Min||v>Max||(v-Min)%Step!=0)return null;
            return Format(v);
        }
        if(Kind=="toggle")return input=="true"||input=="false"?input:null;
        if(Kind=="dropdown")return Choices.Any(c=>c.Value==input)?input:null;
        return SafeText(input,Limit)?input:null;
    }
    static bool SafeText(string s,int limit)=>s!=null&&s.Length<=limit&&!s.Any(char.IsControl)&&s.IndexOfAny(new[]{'"','\\'})<0;
    public void Validate(){
        if(!Regex.IsMatch(Id??"",@"\A[A-Za-z_][a-zA-Z0-9_]{0,63}\z"))throw new InvalidDataException("Invalid option ID: "+Id);
        if(Numeric){
            if(Min< -1000000000m||Max>1000000000m||Min>=Max||Step<0.000001m||Step>Max-Min||
               (Max-Min)%Step!=0||new[]{Min,Max,Step}.Any(v=>decimal.Round(v,6)!=v)||Kind=="slider"&&(Max-Min)/Step>1000000)
                throw new InvalidDataException("Invalid range or step: "+Id);
        }else if(Kind=="dropdown"){
            if(Choices==null||Choices.Length<1||Choices.Length>256||
                Choices.Any(c=>c==null||string.IsNullOrEmpty(c.Value)||!SafeText(c.Value,128))||
                Choices.Select(c=>c.Value).Distinct().Count()!=Choices.Length)
                throw new InvalidDataException("Invalid dropdown choices: "+Id);
        }else if(Kind=="text"){
            if(Limit<1||Limit>256)throw new InvalidDataException("Invalid text limit: "+Id);
        }else if(Kind!="toggle")throw new InvalidDataException("Unknown option type: "+Id);
        string raw=Initial is bool b?(b?"true":"false"):Convert.ToString(Initial,CultureInfo.InvariantCulture);
        Default=Initial==null?null:Normalize(raw);
        if(Default==null)throw new InvalidDataException("Invalid default: "+Id);
        Value=Default;
    }
    public bool Compare(string op,string expected){
        if(Numeric){
            if(!Parse(expected,out var n)||!Parse(Value,out var v))throw new InvalidDataException("Expected number: "+Id);
            switch(op){
                case "eq":return v==n;case "ne":return v!=n;
                case "gt":return v>n;case "ge":return v>=n;
                case "lt":return v<n;case "le":return v<=n;
            }
        }
        if((op!="eq"&&op!="ne")||Normalize(expected)==null)throw new InvalidDataException("Invalid comparison: "+Id);
        return (op=="eq")==(Value==expected);
    }
    public string Literal=>Numeric||Kind=="toggle"?Value:"\""+Value+"\"";
}

[DataContract]
sealed class ModSettings {
    [DataMember(Name="options",IsRequired=true)] public ModOption[] Options {get;set;}
    public static string SettingsRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GEMManager","Options");
    public const string SchemaPath="extensions/config.json";
    public string ModId {get;private set;}
    public bool Recovered {get;private set;}
    Dictionary<string,ModOption> byId;
    string schemaFile,schemaHash;
    byte[] previous;
    string FileName=>Path.Combine(SettingsRoot,Files.Hash(Files.Bytes(ModId.ToLowerInvariant()))+".json");
    static byte[] ReadSmall(string file){
        Files.Check(file);
        if(new FileInfo(file).Length>262144)throw new InvalidDataException("Options exceed 256 KiB");
        return Files.Read(file);
    }
    static TDoc Decode<TDoc>(byte[] data){
        var text=Files.Utf.GetString(data).TrimStart('\uFEFF');
        using var stream=new MemoryStream(Files.Bytes(text));
        var reader=new DataContractJsonSerializer(typeof(TDoc),new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true,MaxItemsInObjectGraph=12000});
        return (TDoc)reader.ReadObject(stream);
    }
    public static ModSettings Load(Mod mod){
        Files.Check(mod.Root);
        Files.Check(Path.Combine(mod.Root,"extensions"));
        string path=Path.Combine(mod.Root,SchemaPath);
        try{
            var schema=ReadSmall(path);
            var s=Decode<ModSettings>(schema);
            if(s?.Options==null||s.Options.Length==0||s.Options.Length>128)throw new InvalidDataException("Expected 1–128 options");
            s.ModId=mod.Id;s.schemaFile=path;s.schemaHash=Files.Hash(schema);
            s.byId=new Dictionary<string,ModOption>(StringComparer.Ordinal);
            foreach(var option in s.Options){
                if(option==null)throw new InvalidDataException("Null option");
                option.Validate();
                if(s.byId.ContainsKey(option.Id))throw new InvalidDataException("Duplicate option: "+option.Id);
                s.byId.Add(option.Id,option);
            }
            if(File.Exists(s.FileName)){
                s.previous=ReadSmall(s.FileName);
                try{
                    var saved=Decode<Dictionary<string,string>>(s.previous);
                    if(saved==null)throw new InvalidDataException();
                    foreach(var p in saved){
                        if(s.byId.TryGetValue(p.Key,out var opt)&&opt.Normalize(p.Value) is string value)opt.Value=value;
                        else s.Recovered=true;
                    }
                }catch(Exception e) when(e is SerializationException||e is InvalidDataException||e is FormatException||e is ArgumentException){
                    s.Recovered=true;
                }
            }
            return s;
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            throw new InvalidDataException(mod.Id+" / "+SchemaPath+": "+ex.Message,ex);
        }
    }
    public void Save(){
        var values=new Dictionary<string,string>();
        foreach(var opt in Options){
            string value=opt.Normalize(opt.Value)??throw new InvalidDataException("Invalid value: "+opt.Id);
            if(value!=opt.Default)values.Add(opt.Id,value);
        }
        if(Files.Hash(ReadSmall(schemaFile))!=schemaHash||File.Exists(FileName)!=(previous!=null))
            throw Failure(msg=>new IOException(msg),"配置已变化，请重新打开。","Settings changed. Reopen the dialog.");
        var bytes=Files.Bytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(values));
        Directory.CreateDirectory(SettingsRoot);
        Files.Check(SettingsRoot);
        Files.Replace(FileName,bytes,null,previous);
        previous=bytes;Recovered=false;
    }
    ModOption Find(string id)=>byId.TryGetValue(id,out var setting)?setting:throw new InvalidDataException(ModId+": unknown config option: "+id);
    public bool Match(string query){
        var parts=query.Split('\n');
        if(parts.Length!=3)throw new InvalidDataException("Invalid config query");
        return Find(parts[0]).Compare(parts[1],parts[2]);
    }

    // Replace only standalone data atoms, never quoted strings or comments.
    // A value is emitted as one validated token. There is no recursive substitution.
    static readonly Regex Atom=new Regex(@";[^\r\n]*|""(?:\\.|[^""\\])*""|[^\s;""{}()]+",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public static byte[] Expand(byte[] input,ModSettings options){
        if(Array.IndexOf(input,(byte)'$')<0)return input;
        var text=Files.Utf.GetString(input);
        if(!text.Contains("$config."))return input;
        int copied=0;
        var output=new StringBuilder();
        for(var match=Atom.Match(text);match.Success;match=match.NextMatch()){
            if(!match.Value.StartsWith("$config.",StringComparison.Ordinal))continue;
            output.Append(text,copied,match.Index-copied);
            if(options==null)throw new InvalidDataException("Missing "+SchemaPath+" for "+match.Value);
            output.Append(options.Find(match.Value.Substring(8)).Literal);
            copied=match.Index+match.Length;
            if(output.Length>8388608)throw new InvalidDataException("Expanded script exceeds 8 MiB");
        }
        output.Append(text,copied,text.Length-copied);
        var result=Files.Bytes(output.ToString());
        if(result.Length>8388608)throw new InvalidDataException("Expanded script exceeds 8 MiB");
        return result;
    }
}
}
