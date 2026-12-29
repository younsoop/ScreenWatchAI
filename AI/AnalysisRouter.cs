namespace ScreenWatchAI.AI;

// Ordered routing with fail-closed free mode and explicitly approved manual paid mode.
public static class AnalysisRouter
{
    public const string Auto="auto", Local="ollama";
    public const string ChatGptBlocked="ChatGPT: 무과금 API 확인 불가 · 호출 건너뜀";
    public const string ClaudeBlocked="Claude: 무과금 API 확인 불가 · 호출 건너뜀";
    public record Result(string Text,string Provider,string Model,string Fallback);
    public static async Task<Result> Run(
        string mode,string geminiModel,Func<CancellationToken,Task> verifyGemini,
        Func<bool> consent,Func<CancellationToken,Task<string>> generateGemini,
        Func<CancellationToken,Task<(string Text,string Model)>> local,
        Action<string> status,CancellationToken ct)
    {
        if(mode is not (Auto or Local))throw new InvalidOperationException("지원하지 않는 AI 연계 방식입니다.");
        var reasons=new List<string>();
        ct.ThrowIfCancellationRequested();
        if(mode==Auto){
            status("1/4 Gemini · 무료 조건 및 연결 확인 중");
            string reason;
            try{
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                    deadline.CancelAfter(TimeSpan.FromSeconds(30));
                    await verifyGemini(deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                }
                ct.ThrowIfCancellationRequested();
                if(consent()){
                    ct.ThrowIfCancellationRequested();
                    status("1/4 Gemini · 무료 조건 재확인 및 분석 중");
                    var text=await generateGemini(ct);
                    ct.ThrowIfCancellationRequested();
                    if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("빈 응답");
                    return new(text,"gemini",geminiModel,"");
                }
                reason="외부 전송 미승인";
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(OperationCanceledException){reason="무료 조건 확인 또는 요청 시간 초과";}
            catch(GeminiClient.Blocked e){reason=e.Message;}
            catch{reason="무료 조건 확인 또는 연결 실패";}
            ct.ThrowIfCancellationRequested();
            reasons.Add("Gemini: "+reason);
            status("2/4 "+ChatGptBlocked);
            reasons.Add(ChatGptBlocked);
            ct.ThrowIfCancellationRequested();
            status("3/4 "+ClaudeBlocked);
            reasons.Add(ClaudeBlocked);
        }
        ct.ThrowIfCancellationRequested();
        status((mode==Auto?"4/4 ":"")+"Ollama · 로컬 이미지 모델 확인 및 분석 중");
        var fallback=string.Join(" → ",reasons);
        try{
            var result=await local(ct);
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(result.Text))throw new InvalidOperationException("빈 응답");
            return new(result.Text,"ollama",result.Model,fallback);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(OperationCanceledException){throw new InvalidOperationException((fallback.Length>0?fallback+" → ":"")+"Ollama 응답 시간 초과");}
        catch(Exception e){throw new InvalidOperationException((fallback.Length>0?fallback+" → ":"")+"Ollama 분석 실패: "+e.Message);}
    }
    public static bool ValidMode(string value)=>value is "auto" or "ollama" or "gemini" or "chatgpt" or "claude";
    public static int NormalizeTimeout(int value)=>value is 60 or 120 or 180 or 300 or 600?value:180;
    public static string Label(string provider)=>provider switch{"gemini"=>"Gemini","chatgpt"=>"ChatGPT","claude"=>"Claude",_=>"Ollama"};
    // Automatic captures never enter a paid route, even when paid use is enabled for manual analysis.
    public static string AutomaticMode(string selected,bool allowFreeCloud)=>allowFreeCloud&&(selected is "auto" or "gemini")?"auto":"ollama";
    public static async Task<Result> RunConfigured(string mode,bool automatic,bool allowFreeCloud,
        Func<string,bool> paid,Func<string,bool,bool> consent,Func<string,bool,CancellationToken,Task<(string Text,string Model)>> remote,
        Func<CancellationToken,Task<(string Text,string Model)>> local,Action<string> status,CancellationToken ct)
    {
        if(!ValidMode(mode))throw new InvalidOperationException("지원하지 않는 AI 연계 방식");
        if(automatic)mode=AutomaticMode(mode,allowFreeCloud);
        var reasons=new List<string>();
        string[] order=mode switch{"auto"=>["gemini","chatgpt","claude"],"ollama"=>[],_=>[mode]};
        foreach(var provider in order){
            ct.ThrowIfCancellationRequested();
            bool usePaid=!automatic&&paid(provider);
            if(provider!="gemini"&&!usePaid){var msg=provider=="chatgpt"?ChatGptBlocked:ClaudeBlocked;reasons.Add(msg);status(msg);continue;}
            if(!automatic&&!consent(provider,usePaid)){
                reasons.Add(Label(provider)+": 전송/과금 미승인");break;
            }
            ct.ThrowIfCancellationRequested();
            try{
                status(Label(provider)+(usePaid?" · 유료 허용 승인 · 분석 중":" · 무료 조건 확인 및 분석 중"));
                var result=await remote(provider,usePaid,ct);
                ct.ThrowIfCancellationRequested();
                if(string.IsNullOrWhiteSpace(result.Text)){reasons.Add(Label(provider)+": 빈 응답");if(usePaid)break;continue;}
                return new(result.Text,provider,result.Model,string.Join(" → ",reasons));
            }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(GeminiClient.Blocked e){reasons.Add(Label(provider)+": "+e.Message);}
            catch(OperationCanceledException){reasons.Add(Label(provider)+": 응답 시간 초과");}
            catch{reasons.Add(Label(provider)+": 연결/분석 실패");}
            // Avoid a second potentially billable external request after an attempted paid call.
            if(usePaid)break;
        }
        ct.ThrowIfCancellationRequested();
        status("Ollama · 로컬 분석 중");
        var localResult=await local(ct);
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(localResult.Text))throw new InvalidOperationException("Ollama 빈 응답");
        return new(localResult.Text,"ollama",localResult.Model,string.Join(" → ",reasons));
    }
}
