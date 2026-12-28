using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenWatchAI.AI;

// Only read-only Google Cloud lookups are performed before the generation request.
// No billing creation/enablement, credit purchase or automatic retry; paid requests require explicit permission.
public sealed class GeminiClient : IDisposable
{
    public const string DefaultModel = "gemini-3.1-flash-lite";
    public static readonly string[] FreeModels = [DefaultModel, "gemini-3-flash-preview"];
    readonly HttpClient http;
    readonly Func<CancellationToken,Task<string>> tokenProvider;
    public record Check(string ProjectNumber,string Model,string Status);
    public sealed class Blocked(string reason) : Exception(reason);
    public GeminiClient() : this(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, UseProxy=false }, GetGcloudToken) {}
    // Injectable transport/token for offline tests. Production uses only official HTTPS endpoints.
    public GeminiClient(HttpMessageHandler handler, Func<CancellationToken,Task<string>> tokenProvider)
    {
        this.tokenProvider=tokenProvider;
        http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(90)};
    }
    static string Text(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString()??"":"";
    public static string ProjectNumber(JsonElement key)
    {
        var match=Regex.Match(Text(key,"parent"),@"^projects/([0-9]+)/locations/global$");
        if(!match.Success||!Text(key,"name").StartsWith(match.Value+"/keys/",StringComparison.Ordinal)||Text(key,"name").Length<=match.Value.Length+6)
            throw new Blocked("API 키의 실제 Google Cloud 프로젝트 확인 실패");
        return match.Groups[1].Value;
    }
    public static void RequireNoBilling(JsonElement e)
    {
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty("billingEnabled",out var enabled)||enabled.ValueKind!=JsonValueKind.False)
            throw new Blocked("결제 활성화 또는 결제 상태 확인 불가 · Gemini 차단");
        if(e.TryGetProperty("billingAccountName",out var account)&&(account.ValueKind!=JsonValueKind.String||!string.IsNullOrWhiteSpace(account.GetString())))
            throw new Blocked("결제 계정이 연결된 프로젝트 · Gemini 차단");
        if(!Regex.IsMatch(Text(e,"name"),@"^projects/[^/]+/billingInfo$")||string.IsNullOrWhiteSpace(Text(e,"projectId")))
            throw new Blocked("결제 정보 응답이 불완전합니다 · Gemini 차단");
    }
    public static void RequireModel(string model)
    {
        if(!FreeModels.Contains(model,StringComparer.Ordinal))throw new Blocked("검토된 무료 지원 모델이 아닙니다 · Gemini 차단");
    }
    static async Task<string> GetGcloudToken(CancellationToken ct)
    {
        // Fixed command, no key or user-provided argument on the command line.
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var proc=new Process{StartInfo=new ProcessStartInfo{
            FileName=Path.Combine(Environment.SystemDirectory,"cmd.exe"),
            Arguments="/d /c gcloud auth print-access-token --quiet --verbosity=error",
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true}};
        try{
            if(!proc.Start())throw new Blocked("Google Cloud CLI를 실행할 수 없습니다.");
            var output=proc.StandardOutput.ReadToEndAsync(timeout.Token);
            var error=proc.StandardError.ReadToEndAsync(timeout.Token);
            await proc.WaitForExitAsync(timeout.Token);
            var token=(await output).Trim();_ = await error; // Never expose CLI output or the token.
            if(proc.ExitCode!=0||token.Length<20||token.Any(char.IsWhiteSpace))
                throw new Blocked("Google Cloud CLI 로그인 또는 설치 확인 필요 (gcloud auth login)");
            return token;
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Blocked){throw;}
        catch{throw new Blocked("Google Cloud CLI 인증 확인 실패. 설치·로그인 상태를 확인하세요.");}
        finally{try{if(!proc.HasExited)proc.Kill(true);}catch{}}
    }
    async Task<JsonDocument> Request(HttpMethod method,string url,string stage,CancellationToken ct,string? bearer=null,string? key=null,object? body=null)
    {
        using var req=new HttpRequestMessage(method,url);
        if(bearer!=null)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",bearer);
        if(key!=null)req.Headers.TryAddWithoutValidation("x-goog-api-key",key);
        if(body!=null)req.Content=JsonContent.Create(body);
        try{
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(90));
            using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            if(!response.IsSuccessStatusCode)
                throw new Blocked(response.StatusCode switch {
                    HttpStatusCode.TooManyRequests=>stage+" · 사용량/요청 제한(429)",
                    HttpStatusCode.Unauthorized=>stage+" · 인증 오류(401)",
                    HttpStatusCode.Forbidden=>stage+" · 권한 또는 무료 이용 조건 확인 실패(403)",
                    HttpStatusCode.NotFound=>stage+" · 키/모델/프로젝트 확인 실패(404)",
                    HttpStatusCode.BadRequest=>stage+" · 요청 또는 API 키 오류(400)",
                    _=>stage+" · HTTP "+(int)response.StatusCode
                });
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(deadline.Token));
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Blocked){throw;}
        catch{throw new Blocked(stage+" · 연결 또는 응답 확인 실패");} // Never expose request URLs or key strings.
    }
    async Task<string> VerifyBilling(string key,string token,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(key))throw new Blocked("Gemini API 키를 먼저 등록하세요.");
        using var lookup=await Request(HttpMethod.Get,"https://apikeys.googleapis.com/v2/keys:lookupKey?keyString="+Uri.EscapeDataString(key),"API 키 소유 프로젝트 조회",ct,bearer:token);
        string project=ProjectNumber(lookup.RootElement);
        using var billing=await Request(HttpMethod.Get,"https://cloudbilling.googleapis.com/v1/projects/"+project+"/billingInfo","결제 연결 조회",ct,bearer:token);
        RequireNoBilling(billing.RootElement);
        return project;
    }
    async Task VerifyModel(string key,string model,CancellationToken ct)
    {
        RequireModel(model);
        using var info=await Request(HttpMethod.Get,"https://generativelanguage.googleapis.com/v1beta/models/"+model,"Gemini 모델 연결 확인",ct,key:key);
        var root=info.RootElement;
        if(Text(root,"name")!="models/"+model||!root.TryGetProperty("supportedGenerationMethods",out var methods)||methods.ValueKind!=JsonValueKind.Array||!methods.EnumerateArray().Any(m=>m.ValueKind==JsonValueKind.String&&m.GetString()=="generateContent"))
            throw new Blocked("선택한 Gemini 모델의 생성 기능을 확인할 수 없습니다.");
    }
    public async Task<Check> Test(string key,string model,CancellationToken ct)
    {
        RequireModel(model);
        if(string.IsNullOrWhiteSpace(key))throw new Blocked("Gemini API 키를 먼저 등록하세요.");
        string token=await tokenProvider(ct);
        string project=await VerifyBilling(key,token,ct);
        await VerifyModel(key,model,ct);
        return new(project,model,"결제 미연결 및 모델 확인 · 실제 무료 한도는 분석 요청 때 확인");
    }
    public async Task<string> Analyze(string key,string model,string prompt,string[] images,CancellationToken ct,bool paidApproved=false)
    {
        RequireModel(model);
        if(string.IsNullOrWhiteSpace(key))throw new Blocked("Gemini API 키를 먼저 등록하세요.");
        // Prepare the image payload before the final billing check to minimize the time-of-check/use gap.
        if(images.Length==0||images.Sum(i=>(long)i.Length)>18_000_000)
            throw new Blocked("Gemini 전송 이미지 용량 제한 · 로컬 분석 필요");
        var parts=new List<object>{new{text=prompt}};
        parts.AddRange(images.Select(image=>(object)new{inline_data=new{mime_type="image/png",data=image}}));
        var body=new{contents=new[]{new{role="user",parts}},generationConfig=new{temperature=0,maxOutputTokens=4096}};
        if(paidApproved){
            // Caller must have obtained a fresh explicit paid and external-transfer approval.
            await VerifyModel(key,model,ct);
        }else{
            string token=await tokenProvider(ct);
            await VerifyBilling(key,token,ct);
            await VerifyModel(key,model,ct);
            // Re-read billing immediately before generation: never trust yesterday's test.
            await VerifyBilling(key,token,ct);
        }
        ct.ThrowIfCancellationRequested();
        using var result=await Request(HttpMethod.Post,"https://generativelanguage.googleapis.com/v1beta/models/"+model+":generateContent","Gemini 분석",ct,key:key,body:body);
        var root=result.RootElement;
        if(!root.TryGetProperty("candidates",out var candidates)||candidates.ValueKind!=JsonValueKind.Array||candidates.GetArrayLength()==0)
            throw new Blocked("Gemini 분석 결과 없음");
        var candidate=candidates[0];
        if(!candidate.TryGetProperty("content",out var content)||!content.TryGetProperty("parts",out var responseParts)||responseParts.ValueKind!=JsonValueKind.Array)throw new Blocked("Gemini 분석 응답 확인 불가");
        string answer=string.Concat(responseParts.EnumerateArray().Where(p=>!p.TryGetProperty("thought",out var thought)||thought.ValueKind!=JsonValueKind.True).Select(p=>Text(p,"text")));
        if(string.IsNullOrWhiteSpace(answer))throw new Blocked("Gemini 분석 결과가 비어 있습니다.");
        return answer;
    }
    public void Dispose()=>http.Dispose();
}
