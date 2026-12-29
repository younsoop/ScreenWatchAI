using System.Text.Json;
using System.Text.RegularExpressions;
using ScreenWatchAI.Services;

namespace ScreenWatchAI.Templates;

public static class DirectTemplateService
{
    public sealed record Part(string Text,string? Field);
    public sealed record Parsed(Dictionary<string,string> Values,bool NeedsReview);
    public static string[] Fields(string text)=>TemplateService.Tokens().Matches(text).Cast<Match>()
        .Select(m=>m.Groups["field"].Value).Distinct(StringComparer.Ordinal).ToArray();
    public static TemplateItem Create(string id,string name,string keywords,string guide,string text)
    {
        name=name.Trim();keywords=keywords.Trim();guide=guide.Trim();
        if(name.Length is 0 or >160||keywords.Length>500||guide.Length>4000||text.Length>20000)
            throw new InvalidOperationException("서식명(160자), 키워드(500자), 지침(4000자), 출력 형식(20000자) 범위를 확인하세요.");
        var fields=Fields(text);
        if(fields.Length is 0 or >100||fields.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("출력 형식에 {항목명}을 1~100개 지정하세요.");
        return new(id,name,"","",keywords){DirectText=text,DirectGuide=guide};
    }
    public static Part[] Parts(string text)
    {
        var parts=new List<Part>();int start=0;
        foreach(Match m in TemplateService.Tokens().Matches(text)){
            if(m.Index>start)parts.Add(new(text[start..m.Index],null));
            parts.Add(new(m.Value,m.Groups["field"].Value));start=m.Index+m.Length;
        }
        if(start<text.Length)parts.Add(new(text[start..],null));
        return parts.ToArray();
    }
    // Recover only complete string tokens at the requested object level. Never infer missing data.
    public static Parsed Parse(string raw,string[] fields,string? objectName=null)
    {
        var values=fields.ToDictionary(x=>x,_=>"",StringComparer.Ordinal);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var invalid=new HashSet<string>(StringComparer.Ordinal);
        int start=raw.IndexOf('{');
        if(start<0)return new(values,true);
        bool review=false,closed=false;
        try{
            var reader=new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(raw[start..]),true,
                new JsonReaderState(new JsonReaderOptions{AllowTrailingCommas=true}));
            int target=objectName==null?0:-1;string? key=null;bool expectObject=false;
            while(reader.Read()){
                if(reader.TokenType==JsonTokenType.PropertyName&&reader.CurrentDepth==1&&objectName!=null)
                    expectObject=reader.GetString()==objectName;
                if(expectObject&&reader.TokenType==JsonTokenType.StartObject&&reader.CurrentDepth==1){target=1;expectObject=false;}
                if(target<0)continue;
                if(reader.TokenType==JsonTokenType.EndObject&&reader.CurrentDepth==target){closed=true;break;}
                if(reader.TokenType==JsonTokenType.PropertyName&&reader.CurrentDepth==target+1){key=reader.GetString();continue;}
                if(key!=null&&reader.CurrentDepth==target+1){
                    if(values.ContainsKey(key)){
                        if(!seen.Add(key)){invalid.Add(key);review=true;}
                        else if(reader.TokenType==JsonTokenType.String)values[key]=reader.GetString()??"";
                        else review=true;
                    }
                    key=null;
                }
            }
        }catch(JsonException){review=true;}
        foreach(var key in invalid)values[key]="";
        return new(values,review||!closed||values.Values.Any(string.IsNullOrWhiteSpace));
    }
    public static string Render(IEnumerable<Part> parts,IReadOnlyDictionary<string,string> values)=>
        string.Concat(parts.Select(p=>p.Field is null?p.Text:values.TryGetValue(p.Field,out var value)&&!string.IsNullOrWhiteSpace(value)?value:"[확인 필요]"));
}
