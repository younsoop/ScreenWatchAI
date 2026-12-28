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
    public static Parsed Parse(string raw,string[] fields)
    {
        var values=fields.ToDictionary(x=>x,_=>"",StringComparer.Ordinal);
        bool review=false;var s=raw.Trim();
        if(s.StartsWith("```",StringComparison.Ordinal)&&s.EndsWith("```",StringComparison.Ordinal)){
            int line=s.IndexOf('\n');if(line>=0&&line<s.Length-3)s=s[(line+1)..^3].Trim();
        }
        try{
            using var doc=JsonDocument.Parse(s);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return new(values,true);
            foreach(var f in fields){
                if(doc.RootElement.TryGetProperty(f,out var v)&&v.ValueKind==JsonValueKind.String)values[f]=v.GetString()??"";
                if(string.IsNullOrWhiteSpace(values[f]))review=true;
            }
        }catch(JsonException){review=true;}
        return new(values,review);
    }
    public static string Render(IEnumerable<Part> parts,IReadOnlyDictionary<string,string> values)=>
        string.Concat(parts.Select(p=>p.Field is null?p.Text:values.TryGetValue(p.Field,out var value)&&!string.IsNullOrWhiteSpace(value)?value:"[확인 필요]"));
}
