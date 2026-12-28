using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using ScreenWatchAI.AI;
using ScreenWatchAI.Services;
using ScreenWatchAI.Templates;
void Assert(bool v,string name){if(!v)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
void Throws(Action a,string name){try{a();}catch(InvalidOperationException){Assert(true,name);return;}throw new Exception("FAIL "+name);}
foreach(var provider in new[]{"gemini","chatgpt","claude","unknown"})Throws(()=>OllamaClient.GuardProvider(provider),"deny "+provider);
OllamaClient.GuardProvider("ollama");Assert(true,"allow local route");
using var tag=JsonDocument.Parse("""{"model":"qwen2.5vl:7b","details":{"family":"qwen25vl","parameter_size":"7B"}}""");
var blob=new string('a',64);
using var vision=JsonDocument.Parse(JsonSerializer.Serialize(new{modelfile="FROM C:/Users/user/.ollama/models/blobs/sha256-"+blob,capabilities=new[]{"completion","vision"},remote_host=""}));
Assert(OllamaClient.Classify(tag.RootElement,vision.RootElement).Allowed,"7b name fallback, empty remote field");
using var legacy=JsonDocument.Parse(JsonSerializer.Serialize(new{modelfile="FROM C:/Users/user/.ollama/models/blobs/sha256-"+blob,model_info=new Dictionary<string,string>{{"general.architecture","qwen25vl"}}}));
Assert(OllamaClient.Classify(tag.RootElement,legacy.RootElement).Allowed,"7b legacy capabilities");
using var text=JsonDocument.Parse(JsonSerializer.Serialize(new{modelfile="FROM C:/models/blobs/sha256-"+blob,capabilities=new[]{"completion"}}));
Assert(!OllamaClient.Classify(tag.RootElement,text.RootElement).Allowed,"text-only blocked");
using var remote=JsonDocument.Parse(JsonSerializer.Serialize(new{modelfile="FROM C:/models/blobs/sha256-"+blob,capabilities=new[]{"vision"},remote_host="https://example.invalid"}));
Assert(!OllamaClient.Classify(tag.RootElement,remote.RootElement).Allowed,"remote blocked");
var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
 var src=Path.Combine(dir,"original.docx");var dst=Path.Combine(dir,"new.docx");
 TemplateService.NewDocx(src,"회의 결과\n{{제목}}\n{{내용}}");
 var hash=Store.HashFile(src);
 var item=new TemplateItem("test","test",src,hash,"");
 Assert(TemplateService.Scan(src).SequenceEqual(new[]{"제목","내용"}),"explicit fields");
 Throws(()=>TemplateService.Fill(item,src,new(){{"제목","x"},{"내용","y"}}),"original overwrite blocked");
 TemplateService.Fill(item,dst,new(){{"제목","<검토>&"},{"내용","내용"}});
 Assert(Store.HashFile(src)==hash,"original unchanged");
 Assert(TemplateService.Scan(dst).Length==0,"tokens filled");
 using(var zip=ZipFile.OpenRead(dst)){using var reader=new StreamReader(zip.GetEntry("word/document.xml")!.Open());Assert(reader.ReadToEnd().Contains("&lt;검토&gt;&amp;"),"XML safe");}
 Throws(()=>TemplateService.Fill(item,Path.Combine(dir,"wrong.xlsx"),new(){{"제목","x"},{"내용","y"}}),"extension mismatch blocked");
 var xlsx=Path.Combine(dir,"source.xlsx");var output=Path.Combine(dir,"filled.xlsx");
 using(var zip=ZipFile.Open(xlsx,ZipArchiveMode.Create)){
  using(var sw=new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open()))sw.Write("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='inlineStr'><is><t>{{금액}}</t></is></c><c r='B1'><f>1+1</f><v>2</v></c></row></sheetData></worksheet>");
  using(var sw=new StreamWriter(zip.CreateEntry("xl/vbaProject.bin").Open()))sw.Write("unchanged");
 }
 TemplateService.Fill(new("x","x",xlsx,Store.HashFile(xlsx),""),output,new(){{"금액","=HYPERLINK(1)"}});
 using(var zip=ZipFile.OpenRead(output)){
  using var r=new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());var xml=r.ReadToEnd();
  Assert(xml.Contains("inlineStr")&&xml.Contains("=HYPERLINK(1)")&&xml.Contains("1+1"),"spreadsheet text and formula preserved");
  using var macro=new StreamReader(zip.GetEntry("xl/vbaProject.bin")!.Open());Assert(macro.ReadToEnd()=="unchanged","unmodified entry");
 }
}finally{Directory.Delete(dir,true);}

// Offline tests: no real API, OAuth token or network calls.
async Task Denied(string mode,string name)
{
    using var handler=new FakeGemini(mode);
    using var api=new GeminiClient(handler,_=>Task.FromResult("test-token"));
    try{await api.Analyze("fake-key",GeminiClient.DefaultModel,"test",["dGVzdA=="],CancellationToken.None);throw new Exception("FAIL "+name);}
    catch(GeminiClient.Blocked){Assert(handler.Posts==0,name);}
}
await Denied("paid","linked billing blocks POST");
await Denied("unknown","unknown billing blocks POST");
await Denied("closed","inactive linked account blocks POST");
await Denied("invalidKey","unverified key blocks POST");
await Denied("changed","billing changed after test blocks POST");
await Denied("noModel","unavailable model blocks POST");
using(var handler=new FakeGemini("free")){
    using var api=new GeminiClient(handler,_=>Task.FromResult("test-token"));
    var check=await api.Test("fake-key",GeminiClient.DefaultModel,CancellationToken.None);
    Assert(check.ProjectNumber=="12345678"&&handler.Posts==0,"connection test only metadata");
    var answer=await api.Analyze("fake-key",GeminiClient.DefaultModel,"test",["dGVzdA=="],CancellationToken.None);
    Assert(answer=="예시 결과"&&handler.Posts==1&&handler.BillingReads==3,"free route rechecks before POST");
}
using(var handler=new FakeGemini("quota")){
    using var api=new GeminiClient(handler,_=>Task.FromResult("test-token"));
    try{await api.Analyze("fake-key",GeminiClient.DefaultModel,"test",["dGVzdA=="],CancellationToken.None);throw new Exception("FAIL quota");}
    catch(GeminiClient.Blocked e){Assert(e.Message.Contains("429")&&handler.Posts==1,"quota error no retry");}
}
using(var handler=new FakeGemini("free")){
    using var api=new GeminiClient(handler,_=>Task.FromResult("test-token"));
    try{await api.Analyze("fake-key","paid-unknown-model","test",["dGVzdA=="],CancellationToken.None);throw new Exception("FAIL model allow-list");}
    catch(GeminiClient.Blocked){Assert(handler.Posts==0&&handler.BillingReads==0,"unknown model blocked before HTTP");}
}
// Routing tests: only fake callbacks; never call a real external service.
async Task CheckRoute(string scenario)
{
    int checks=0, approvals=0, generations=0, locals=0;
    var statuses=new List<string>();
    var result=await AnalysisRouter.Run(scenario=="local"?"ollama":"auto","gemini-test",
        _=>{checks++;return scenario=="blocked"?Task.FromException(new GeminiClient.Blocked("key missing")):Task.CompletedTask;},
        ()=>{approvals++;return scenario!="refuse";},
        _=>{generations++;return scenario=="quota"?Task.FromException<string>(new GeminiClient.Blocked("429")):Task.FromResult("remote");},
        _=>{locals++;return Task.FromResult(("local","qwen2.5vl:7b"));},
        statuses.Add,CancellationToken.None);
    Assert(checks==(scenario=="local"?0:1),"routing checks "+scenario);
    Assert(approvals==(scenario is "local" or "blocked"?0:1),"routing consent "+scenario);
    Assert(generations==(scenario is "success" or "quota"?1:0),"routing generation "+scenario);
    Assert(locals==(scenario=="success"?0:1),"routing local "+scenario);
    Assert(result.Provider==(scenario=="success"?"gemini":"ollama"),"routing provider "+scenario);
    if(scenario is "blocked" or "refuse" or "quota"){
        Assert(statuses.FindIndex(x=>x.StartsWith("2/4 ChatGPT"))>=0 &&
            statuses.FindIndex(x=>x.StartsWith("2/4 ChatGPT"))<statuses.FindIndex(x=>x.StartsWith("3/4 Claude")) &&
            statuses.FindIndex(x=>x.StartsWith("3/4 Claude"))<statuses.FindIndex(x=>x.StartsWith("4/4 Ollama")),"routing skip order "+scenario);
        Assert(result.Fallback.Contains(AnalysisRouter.ChatGptBlocked)&&result.Fallback.Contains(AnalysisRouter.ClaudeBlocked),"routing recorded skips "+scenario);
    }else Assert(!statuses.Any(x=>x.Contains("ChatGPT")||x.Contains("Claude")),"no unnecessary fallback "+scenario);
}
foreach(var scenario in new[]{"success","blocked","refuse","quota","local"})await CheckRoute(scenario);
using(var cancel=new CancellationTokenSource()){
    bool fallbackCalled=false;
    try{
        await AnalysisRouter.Run("auto","gemini-test",_=>{cancel.Cancel();return Task.CompletedTask;},()=>true,
          _=>Task.FromResult("remote"),_=>{fallbackCalled=true;return Task.FromResult(("local","model"));},_=>{},cancel.Token);
        throw new Exception("FAIL cancellation suppressed");
    }catch(OperationCanceledException){Assert(!fallbackCalled,"cancel never falls back");}
}
// Window preference roundtrip and pure multi-monitor geometry tests.
var settings=new Settings{WindowX=-900,WindowY=100,PositionLocked=true,OpacityPercent=65,LastTask="검토",LastView="expanded",LastTemplateId="sample",RoutingVersion=1};
var restored=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
Assert(restored.WindowX==-900&&restored.WindowY==100&&restored.PositionLocked&&restored.OpacityPercent==65&&restored.LastTask=="검토"&&restored.LastView=="expanded"&&restored.LastTemplateId=="sample","window settings roundtrip");
Assert(WindowPreferences.ClampPosition(new System.Drawing.Point(-100,800),new System.Drawing.Size(520,80),new System.Drawing.Rectangle(-1920,0,1920,1040))==new System.Drawing.Point(-520,800),"negative monitor clamp");
Assert(WindowPreferences.ClampPosition(new System.Drawing.Point(1700,900),new System.Drawing.Size(720,660),new System.Drawing.Rectangle(0,0,1920,1040))==new System.Drawing.Point(1200,380),"expanded clamp");
var lawRows=LawSearchClient.Parse("""<LawSearch><totalCnt>1</totalCnt><law><법령명한글>시험법</법령명한글><법령일련번호>12345</법령일련번호><시행일자>20261201</시행일자><현행연혁코드>현행</현행연혁코드></law></LawSearch>""");
Assert(lawRows.Length==1&&lawRows[0].Mst=="12345"&&lawRows[0].EffectiveDate=="20261201","law official XML fields");
Assert(LawSearchClient.Parse("<LawSearch><totalCnt>0</totalCnt></LawSearch>").Length==0,"law zero results");
Throws(()=>LawSearchClient.Parse("<error>invalid OC</error>"),"law auth error not treated as zero results");
// Task-guide migration, independent edits and exact backend routing.
var defaults=AnalysisGuides.Defaults();
Assert(defaults.Count==5&&defaults.Values.Distinct().Count()==5,"five independent task defaults");
var migratedGuides=AnalysisGuides.Migrate("기존 사용자 편집 지침");
Assert(migratedGuides["정리"]=="기존 사용자 편집 지침"&&migratedGuides["사용자 지침"]=="기존 사용자 편집 지침","legacy guide preserved");
Assert(migratedGuides["요약"]==defaults["요약"],"summary default not inherited from organize");
migratedGuides["요약"]="사용자 요약 지침";
var guideSettings=new Settings{TaskGuides=migratedGuides,LastTask="요약"};
var savedGuides=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(guideSettings))!;
Assert(savedGuides.GuideFor(savedGuides.LastTask)=="사용자 요약 지침","saved selected task guide");
Assert(savedGuides.GuideFor("설명")==defaults["설명"]&&savedGuides.GuideFor("사용자 지침")=="기존 사용자 편집 지침","other tasks unchanged");
Assert(AnalysisGuides.Get(new(){{"검토"," "}},"검토")==defaults["검토"],"empty task uses its own default");
Assert(AnalysisGuides.Normalize(new(){{"요약","짧게"},{"invalid","ignored"}}).Count==5,"normalize missing/unknown task keys");
sealed class FakeGemini(string mode):HttpMessageHandler
{
    public int Posts, BillingReads;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        string host=req.RequestUri!.Host;string body;var status=HttpStatusCode.OK;
        switch(host){
            case "apikeys.googleapis.com":
                body=mode=="invalidKey"?"{}":"""{"parent":"projects/12345678/locations/global","name":"projects/12345678/locations/global/keys/fake"}""";
                break;
            case "cloudbilling.googleapis.com":
                BillingReads++;
                body=mode switch{
                    "unknown"=>"""{"name":"projects/example/billingInfo","projectId":"example"}""",
                    "closed"=>"""{"name":"projects/example/billingInfo","projectId":"example","billingEnabled":false,"billingAccountName":"billingAccounts/fake"}""",
                    "paid"=>"""{"name":"projects/example/billingInfo","projectId":"example","billingEnabled":true,"billingAccountName":"billingAccounts/fake"}""",
                    "changed" when BillingReads>=2=>"""{"name":"projects/example/billingInfo","projectId":"example","billingEnabled":true,"billingAccountName":"billingAccounts/fake"}""",
                    _=>"""{"name":"projects/example/billingInfo","projectId":"example","billingEnabled":false,"billingAccountName":""}"""
                };break;
            case "generativelanguage.googleapis.com":
                if(req.Method==HttpMethod.Post){
                    Posts++;
                    if(mode=="quota")status=HttpStatusCode.TooManyRequests;
                    body="""{"candidates":[{"content":{"parts":[{"text":"예시 결과"}]}}]}""";
                }else{
                    if(mode=="noModel")status=HttpStatusCode.NotFound;
                    body="""{"name":"models/gemini-3.1-flash-lite","supportedGenerationMethods":["generateContent"]}""";
                }break;
            default:throw new Exception("Unexpected endpoint");
        }
        return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(body,Encoding.UTF8,"application/json")});
    }
}
