namespace ScreenWatchAI.Services;

public static class AnalysisGuides
{
    public static Dictionary<string,string> Defaults()=>new(StringComparer.Ordinal){
        ["정리"]="주요 내용을 정리하고 필요한 대응 방안을 설명해 줘.",
        ["요약"]="주요 내용을 핵심 위주로 간결하게 요약해 줘.",
        ["설명"]="화면의 내용을 이해하기 쉽게 설명하고 중요한 항목의 의미를 알려 줘.",
        ["검토"]="내용의 오류, 누락, 불일치 및 개선이 필요한 사항을 검토해 줘.",
        ["사용자 지침"]="화면의 내용을 사용자가 지정한 목적에 맞게 분석해 줘."
    };
    public static bool IsTask(string task)=>Defaults().ContainsKey(task);
    public static Dictionary<string,string> Migrate(string? legacy)
    {
        var result=Defaults();
        if(!string.IsNullOrWhiteSpace(legacy)){
            result["정리"]=legacy;
            if(legacy!=Defaults()["정리"])result["사용자 지침"]=legacy;
        }
        return result;
    }
    public static Dictionary<string,string> Normalize(Dictionary<string,string>? current)
    {
        var result=Defaults();
        if(current!=null)foreach(var k in result.Keys.ToArray())if(current.TryGetValue(k,out var value)&&value!=null)result[k]=value;
        return result;
    }
    public static string Get(Dictionary<string,string>? current,string task)
    {
        if(!IsTask(task))task="정리";
        if(current!=null&&current.TryGetValue(task,out var value)&&!string.IsNullOrWhiteSpace(value))return value;
        return Defaults()[task];
    }
}
