using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenWatchAI.AI;

// Official API endpoints only. No requests unless the caller explicitly approves paid use.
public sealed class ExternalVisionClient : IDisposable
{
    readonly HttpClient http;
    public ExternalVisionClient():this(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false}){}
    public ExternalVisionClient(HttpMessageHandler handler)=>http=new(handler){Timeout=TimeSpan.FromMinutes(5)};
    public static bool ValidModel(string model)=>Regex.IsMatch(model??"",@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$");
    public async Task<string> Analyze(string provider,string key,string model,string prompt,string[] images,bool paidApproved,CancellationToken ct)
    {
        if(!paidApproved)throw new InvalidOperationException("무료 API 보장 미확인 · 호출 차단");
        if(provider is not ("chatgpt" or "claude")||!ValidModel(model)||string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("API 키 또는 이미지 모델 설정 확인 필요");
        if(images.Length==0||images.Sum(x=>(long)x.Length)>18_000_000||(provider=="claude"&&images.Any(x=>x.Length>6_500_000)))
            throw new InvalidOperationException("외부 API 이미지 용량 제한 · 로컬 모델을 사용하세요.");
        var blocks=new List<object>();
        string url;
        object body;
        if(provider=="chatgpt"){
            url="https://api.openai.com/v1/chat/completions";
            blocks.Add(new{type="text",text=prompt});
            foreach(var im in images)blocks.Add(new{type="image_url",image_url=new{url="data:image/png;base64,"+im}});
            body=new{model,messages=new[]{new{role="user",content=blocks}},max_completion_tokens=4096,store=false};
        }else{
            url="https://api.anthropic.com/v1/messages";
            foreach(var im in images)blocks.Add(new{type="image",source=new{type="base64",media_type="image/png",data=im}});
            blocks.Add(new{type="text",text=prompt});
            body=new{model,max_tokens=4096,messages=new[]{new{role="user",content=blocks}}};
        }
        ct.ThrowIfCancellationRequested();
        using var request=new HttpRequestMessage(HttpMethod.Post,url){Content=JsonContent.Create(body)};
        if(provider=="chatgpt")request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        else{request.Headers.TryAddWithoutValidation("x-api-key",key);request.Headers.TryAddWithoutValidation("anthropic-version","2023-06-01");}
        try{
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException("AI API 요청 실패 · HTTP "+(int)response.StatusCode);
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root=doc.RootElement;
            var answer=provider=="chatgpt"?root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString():
                string.Concat(root.GetProperty("content").EnumerateArray().Where(x=>x.GetProperty("type").GetString()=="text").Select(x=>x.GetProperty("text").GetString()));
            if(string.IsNullOrWhiteSpace(answer))throw new InvalidOperationException("AI 응답이 비어 있습니다.");
            return answer;
        }catch(OperationCanceledException){throw;}
        catch(InvalidOperationException ex) when(ex.Message.StartsWith("AI API 요청 실패",StringComparison.Ordinal)||ex.Message=="AI 응답이 비어 있습니다."){throw;}
        catch{throw new InvalidOperationException("AI API 연결 또는 응답 확인 실패");}
    }
    public void Dispose()=>http.Dispose();
}
