namespace ScreenWatchAI.AI;

// Ordered, fail-closed routing. No API client exists for unverified paid providers.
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
            return new(result.Text,"ollama",result.Model,fallback);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(OperationCanceledException){throw new InvalidOperationException((fallback.Length>0?fallback+" → ":"")+"Ollama 응답 시간 초과");}
        catch(Exception e){throw new InvalidOperationException((fallback.Length>0?fallback+" → ":"")+"Ollama 분석 실패: "+e.Message);}
    }
}
