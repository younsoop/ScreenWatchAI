using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace ScreenWatchAI.AI;
public sealed class OllamaClient : IDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { BaseAddress = new Uri("http://127.0.0.1:11434/"), Timeout = TimeSpan.FromMinutes(5) };
    public record Model(string Name, string Status, bool Allowed, string Size = "");
    public record ModelList(string Version, Model[] Models, bool Complete);
    static string Text(JsonElement e,string name) => e.ValueKind==JsonValueKind.Object && e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    static JsonElement Obj(JsonElement e,string name) => e.ValueKind==JsonValueKind.Object && e.TryGetProperty(name,out var v)?v:default;
    static bool RemoteName(string s) => s.Contains(":cloud",StringComparison.OrdinalIgnoreCase)||s.EndsWith("-cloud",StringComparison.OrdinalIgnoreCase)||s.Contains("://")||s.Contains('@');
    static bool Remote(JsonElement e) => !string.IsNullOrWhiteSpace(Text(e,"remote_host"))||!string.IsNullOrWhiteSpace(Text(e,"remote_model"))||!string.IsNullOrWhiteSpace(Text(e,"remote_url"));
    public static void GuardProvider(string provider)
    {
        if (provider != "ollama") throw new InvalidOperationException("외부 AI 무료 이용 및 무과금 보장 미확인 — 호출 차단. Ollama를 선택하세요.");
    }
    private async Task<JsonDocument> Get(string uri, CancellationToken ct)
    {
        using var r = await http.GetAsync(uri, ct); r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
    }
    private async Task<JsonDocument> Post(string uri, object value, CancellationToken ct)
    {
        using var r = await http.PostAsJsonAsync(uri, value, ct); r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
    }
    static CancellationTokenSource Deadline(CancellationToken ct,int seconds)
    {
        var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);linked.CancelAfter(TimeSpan.FromSeconds(seconds));return linked;
    }
    static bool HasLocalManifest(string name,JsonElement tag)
    {
        string digest=Text(tag,"digest").Replace("sha256:","");
        if(!Regex.IsMatch(digest,"^[0-9a-fA-F]{64}$"))return false;
        var split=name.Split(':');if(split.Length>2)return false;
        var parts=split[0].Split('/');var modelTag=split.Length==2?split[1]:"latest";
        if(parts.Length is <1 or >2 || parts.Append(modelTag).Any(x=>!Regex.IsMatch(x,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]*$")))return false;
        var ns=parts.Length==1?"library":parts[0];var model=parts[^1];
        var roots=new[]{Environment.GetEnvironmentVariable("OLLAMA_MODELS"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ollama","models")};
        foreach(var root in roots.Where(x=>!string.IsNullOrWhiteSpace(x))){
            try{
                var file=Path.Combine(root!,"manifests","registry.ollama.ai",ns,model,modelTag);
                if(!File.Exists(file)||new FileInfo(file).Length>2_000_000)continue;
                var bytes=File.ReadAllBytes(file);
                if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(digest,StringComparison.OrdinalIgnoreCase))continue;
                using var info=JsonDocument.Parse(bytes);
                foreach(var layer in info.RootElement.GetProperty("layers").EnumerateArray()){
                    if(Text(layer,"mediaType")!="application/vnd.ollama.image.model")continue;
                    var blob=Text(layer,"digest");
                    if(!Regex.IsMatch(blob,@"^sha256:[0-9a-fA-F]{64}$"))continue;
                    var path=Path.Combine(root!,"blobs",blob.Replace(':','-'));
                    if(File.Exists(path)&&new FileInfo(path).Length>0)return true;
                }
            }catch{}
        }
        return false;
    }
    public static Model Classify(JsonElement tag,JsonElement info)
    {
        var name=Text(tag,"name");if(name.Length==0)name=Text(tag,"model");
        var size=Text(Obj(tag,"details"),"parameter_size");
        if(RemoteName(name)||Remote(tag)||Remote(info))return new(name,"클라우드 · 차단",false,size);
        var from=Text(info,"modelfile").Split('\n').Select(l=>l.Trim()).FirstOrDefault(l=>l.StartsWith("FROM ",StringComparison.OrdinalIgnoreCase))??"";
        // A local SHA256 blob path is concrete evidence of a locally referenced model.
        // The word 'cloud' in a user's local folder is not proof of remote hosting.
        bool local=Regex.IsMatch(from,@"(?:sha256[-:])[0-9a-fA-F]{64}(?:[""']?\s*)$")&&!from.Contains("://");
        if(!local&&!from.Contains("://"))local=HasLocalManifest(name,tag);
        var caps=Obj(info,"capabilities");
        bool known=caps.ValueKind==JsonValueKind.Array && caps.GetArrayLength()>0;
        bool vision=known&&caps.EnumerateArray().Any(c=>c.ValueKind==JsonValueKind.String&&string.Equals(c.GetString(),"vision",StringComparison.OrdinalIgnoreCase));
        // Older Ollama releases omit capabilities. Only use positively identified vision architectures.
        var arch=Text(Obj(info,"model_info"),"general.architecture");
        var family=Text(Obj(info,"details"),"family");
        if(family.Length==0)family=Text(Obj(tag,"details"),"family");
        if(!known)vision=new[]{"qwen25vl","qwen2vl","qwen3vl","llava","mllama","minicpmv","gemma3","pixtral"}.Any(a=>string.Equals(a,arch,StringComparison.OrdinalIgnoreCase)||string.Equals(a,family,StringComparison.OrdinalIgnoreCase));
        // gemma3 has text-only variants, so require projector metadata when capabilities are absent.
        if(!known&&(arch=="gemma3"||family=="gemma3"))vision=Obj(info,"projector_info").ValueKind==JsonValueKind.Object;
        if(!local)return new(name,"로컬 파일 확인 불가 · 차단",false,size);
        if(!vision)return new(name,known?"글자 전용 · 분석 불가":"이미지 지원 미확인 · 차단",false,size);
        return new(name,known?"이미지 가능":"이미지 모델(구버전 정보)",true,size);
    }
    async Task<JsonDocument> Show(string name,CancellationToken ct)
    {
        try{using var time=Deadline(ct,5);return await Post("api/show",new{model=name},time.Token);}
        catch(HttpRequestException e) when(e.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound)
        {using var time=Deadline(ct,5);return await Post("api/show",new{name},time.Token);}
    }
    async Task<JsonElement[]> Tags(CancellationToken ct)
    {
        try{using var time=Deadline(ct,5);using var list=await Get("api/tags",time.Token);
            return list.RootElement.GetProperty("models").EnumerateArray().Select(x=>x.Clone()).ToArray();}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new InvalidOperationException("Ollama 응답 시간 초과 (127.0.0.1:11434). Ollama 실행 상태를 확인하세요.");}
        catch(HttpRequestException e){throw new InvalidOperationException("Ollama 연결 실패 (127.0.0.1:11434). Ollama를 실행하고 ollama list를 확인하세요. "+e.Message);}
    }
    static string Name(JsonElement tag)=>Text(tag,"name") is {Length:>0} n?n:Text(tag,"model");
    async Task<Model> Inspect(JsonElement tag,CancellationToken ct)
    {
        var name=Name(tag);var size=Text(Obj(tag,"details"),"parameter_size");
        if(RemoteName(name)||Remote(tag))return new(name,"클라우드 · 차단",false,size);
        try{using var info=await Show(name,ct);return Classify(tag,info.RootElement);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception e){return new(name,"상세 조회 실패 · "+(e is HttpRequestException h?h.StatusCode?.ToString()??"연결 오류":e is OperationCanceledException?"시간 초과":"응답 확인 불가"),false,size);}
    }
    public async Task<Model[]> Models(CancellationToken ct,Action<ModelList>? progress=null)
    {
        var tags=(await Tags(ct)).Where(t=>Name(t).Length>0).ToArray();
        string version="확인 불가";
        var models=tags.Select(t=>new Model(Name(t),"확인 중…",false,Text(Obj(t,"details"),"parameter_size"))).ToArray();
        progress?.Invoke(new(version,models.ToArray(),false));
        try{using var time=Deadline(ct,2);using var doc=await Get("api/version",time.Token);version=Text(doc.RootElement,"version");}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}catch{}
        for(int i=0;i<tags.Length;i++){
            models[i]=await Inspect(tags[i],ct);
            progress?.Invoke(new(version,models.ToArray(),i==tags.Length-1));
        }
        if(tags.Length==0)progress?.Invoke(new(version,models,true));
        return models;
    }
    public async Task<string> ResolveModel(string preferred,CancellationToken ct,string? exclude=null)
    {
        var tags=(await Tags(ct)).Where(t=>Name(t).Length>0&&Name(t)!=exclude)
            .OrderBy(t=>Name(t)==preferred?0:Name(t).Equals("qwen2.5vl:7b",StringComparison.OrdinalIgnoreCase)?1:2)
            .ThenBy(t=>Name(t),StringComparer.OrdinalIgnoreCase);
        foreach(var tag in tags){
            ct.ThrowIfCancellationRequested();
            var model=await Inspect(tag,ct);
            if(model.Allowed)return model.Name;
        }
        throw new InvalidOperationException("사용 가능한 로컬 이미지 모델이 없습니다. Ollama 실행 및 qwen2.5vl:7b 등 설치 상태를 확인하세요.");
    }
    public async Task<string> Analyze(string provider,string model,string prompt,string[] images,CancellationToken ct)
    {
        GuardProvider(provider);
        var tag=(await Tags(ct)).FirstOrDefault(t=>Name(t)==model);
        if(tag.ValueKind==JsonValueKind.Undefined)throw new InvalidOperationException("선택 모델이 설치되어 있지 않습니다. 모델 목록을 새로고침하세요.");
        var check=await Inspect(tag,ct);
        if(!check.Allowed)throw new InvalidOperationException(model+" — "+check.Status+". 모델 목록에서 확인하세요.");
        using var response = await Post("api/chat", new { model, stream=false, options=new { temperature=0 }, messages=new[] {
            new { role="user", content=prompt, images }
        }},ct);
        var text=response.RootElement.GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("분석 결과가 비어 있습니다.");
        return text;
    }
    public void Dispose()=>http.Dispose();
}
