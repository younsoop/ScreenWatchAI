using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenWatchAI.Services;

// The vision model extracts the visible cells. The app, not the model, performs arithmetic
// and formats headings. No additional AI request or image/result persistence is required.
public static class IncomeAssetReport
{
    public const string Marker="income_asset_report";
    public const string ExtractionPrompt="""
        [해당 소득·재산 표의 일반 분석 결과 구조]
        이 유형의 표인 경우에만 아래 JSON 구조를 정확히 사용하세요. 표에서 읽은 값만 반환하며 금액 합산이나 한국어 제목 작성은 프로그램이 수행합니다.
        {"type":"income_asset_report","tables":[{"groups":[{"kind":"income","total":null,"complete":true,"items":[{"name":"근로소득","amount":"미기재"}]}]}],"otherText":""}
        kind는 income(소득), assets(재산), deductions(공제) 중 하나입니다. 화면에 실제 있는 그룹만 각각 1회 반환하세요. 표가 여러 개면 tables 배열에 표마다 별도로 넣으세요.
        total은 해당 그룹 자체의 원본 합계 행(예: 재산, 공제)의 반영금액 셀을 읽은 문자열입니다. 그룹 합계 행이 아예 없으면 null, 합계 행은 있는데 셀이 비어 있으면 "미기재", 판독이 안 되면 "확인 필요"를 사용합니다. 합계가 보이는데 생략하거나 계산값으로 바꾸지 마세요.
        items에는 그룹의 직접 하위 항목만 각각 한 번씩 넣으세요(예: 소득의 근로소득/재산소득/기타소득, 재산의 일반재산/금융재산, 공제의 소득공제/일반재산공제). 그룹 자체의 합계 및 기타소득·일반재산 등의 하위 상세 행을 items에 중복 포함하지 마세요. 접힌 하위 상세 행을 추정하지 마세요.
        amount는 해당 행 반영금액의 정수 문자열(실제 0은 "0"), 빈칸은 "미기재", 판독 불가는 "확인 필요"입니다. 이전금액 또는 최신금액을 참조해 빈칸을 채우지 마세요.
        complete는 그룹의 직접 하위 항목 전체가 화면에서 확인된 경우에만 true, 잘림이나 숨김으로 전체인지 알 수 없으면 false입니다. otherText는 혼합 이미지의 다른 내용이나 별도 요청에 필요한 설명만 넣고 합계 및 항목을 반복하지 마세요.
        해당 표가 없으면 JSON 구조를 사용하지 말고 기존 사용자 지침대로 일반 한국어 결과를 작성하세요.
        """;

    static readonly (string Kind,string Label,int Number)[] Categories=
        [("income","소득",1),("assets","재산",2),("deductions","공제",3)];
    readonly record struct Amount(decimal? Value,string Text)
    {
        public string Display=>Value is decimal n?n.ToString("#,0",CultureInfo.InvariantCulture)+"원":Text;
    }
    sealed record Entry(string Name,Amount Amount);
    sealed record Group(string Kind,Amount? Total,bool Complete,Entry[] Items);

    static string ReadLabel(JsonElement value)
    {
        if(value.ValueKind!=JsonValueKind.String)throw new FormatException();
        var s=value.GetString()!.Trim();
        if(s.Length==0||s.Length>100||s.Any(char.IsControl))throw new FormatException();
        return s;
    }
    static Amount ReadAmount(JsonElement value)
    {
        var s=ReadLabel(value);
        if(s=="미기재"||s=="확인 필요")return new(null,s);
        if(!Regex.IsMatch(s,@"^-?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:원)?$"))throw new FormatException();
        if(!decimal.TryParse(s.Replace(",","").TrimEnd('원'),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var n))
            throw new FormatException();
        return new(n,"");
    }
    static Group ReadGroup(JsonElement group)
    {
        string kind=ReadLabel(group.GetProperty("kind"));
        if(!Categories.Any(x=>x.Kind==kind))throw new FormatException();
        var totalValue=group.GetProperty("total");
        Amount? total=totalValue.ValueKind==JsonValueKind.Null?null:ReadAmount(totalValue);
        bool complete=group.GetProperty("complete").GetBoolean();
        var items=group.GetProperty("items").EnumerateArray().Select(item=>
            new Entry(ReadLabel(item.GetProperty("name")),ReadAmount(item.GetProperty("amount")))).ToArray();
        if(items.Length>100||items.Select(x=>x.Name.Replace(" ","")).Distinct(StringComparer.Ordinal).Count()!=items.Length)
            throw new FormatException();
        string label=Categories.Single(x=>x.Kind==kind).Label;
        // A group total belongs in the heading only, never among the direct children.
        if(items.Any(x=>new[]{label,label+"합계",label+"내역",label+"소계","합계","소계","총계"}.Contains(x.Name.Replace(" ",""))))
            throw new FormatException();
        return new(kind,total,complete,items);
    }
    static string Render(Group group)
    {
        var cat=Categories.Single(x=>x.Kind==group.Kind);
        var known=group.Items.Where(x=>x.Amount.Value.HasValue).ToArray();
        decimal? sum=known.Length==0?null:known.Sum(x=>x.Amount.Value!.Value);
        bool allKnown=group.Complete&&known.Length==group.Items.Length&&known.Length>0;
        // An explicitly present but blank total stays blank, even if child values are available.
        var heading=group.Total?.Display??(sum is decimal n?new Amount(n,"").Display:"확인 필요");
        var lines=new List<string>{$"{cat.Number}. {cat.Label} 내역 : {heading}"};
        foreach(var item in group.Items)lines.Add($"- {item.Name}: {item.Amount.Display}");
        if(group.Total is null){
            if(sum.HasValue)lines.Add(allKnown?"※ 원본에 합계 행이 없어 세부 반영금액을 합산했습니다.":"※ 확인된 금액의 소계입니다. 미기재·판독 불가 또는 확인되지 않은 항목은 포함하지 않았습니다.");
            else lines.Add("※ 원본 합계 행과 확인된 세부 금액이 없어 합산하지 않았습니다.");
        }else if(group.Total.Value.Value is decimal original&&allKnown&&sum!=original){
            lines.Add("※ 원본 반영금액과 세부 항목 합산값이 일치하지 않습니다. 원본 확인이 필요합니다.");
        }
        return string.Join("\n",lines);
    }
    public static string Format(string raw)
    {
        var candidate=raw.Trim();
        // Ollama may wrap JSON in a Markdown fence.
        if(candidate.StartsWith("```",StringComparison.Ordinal)&&candidate.EndsWith("```",StringComparison.Ordinal)){
            int line=candidate.IndexOf('\n');
            if(line>=0&&line<candidate.Length-3)candidate=candidate[(line+1)..^3].Trim();
        }
        if(!candidate.StartsWith('{'))return raw;
        try{
            using var doc=JsonDocument.Parse(candidate);
            var root=doc.RootElement;
            if(!root.TryGetProperty("type",out var type)||type.ValueKind!=JsonValueKind.String||type.GetString()!=Marker)return raw;
            var tables=root.GetProperty("tables").EnumerateArray().ToArray();
            if(tables.Length==0||tables.Length>30)throw new FormatException();
            var output=new List<string>();
            for(int i=0;i<tables.Length;i++){
                var groups=tables[i].GetProperty("groups").EnumerateArray().Select(ReadGroup).ToArray();
                if(groups.Length==0||groups.Length>3||groups.Select(x=>x.Kind).Distinct().Count()!=groups.Length)throw new FormatException();
                var result=string.Join("\n\n",groups.OrderBy(x=>Categories.Single(c=>c.Kind==x.Kind).Number).Select(Render));
                output.Add(tables.Length>1?$"[표 {i+1}]\n{result}":result);
            }
            if(root.TryGetProperty("otherText",out var other)&&other.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(other.GetString()))
                output.Add(other.GetString()!.Trim());
            return string.Join("\n\n",output);
        }
        catch(Exception e) when(e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or OverflowException){
            // Do not pretend a failed parse produced verified totals. Keep the answer for review.
            return candidate.Contains(Marker,StringComparison.Ordinal)?
                "소득·재산 표 구조를 확인하지 못했습니다. 원본과 대조하거나 다시 분석하세요.\n\n"+raw:raw;
        }
    }
}
