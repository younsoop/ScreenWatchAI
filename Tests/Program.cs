using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using ScreenWatchAI.AI;
using ScreenWatchAI.Capture;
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
 TemplateService.NewDocx(src,"회의 결과\n{제목}\n{{내용}}");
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
// Common income/assets table rule survives custom task guides and structured template output.
foreach(var taskName in defaults.Keys){
    var taskGuide=AnalysisGuides.Get(new(){{taskName,"사용자 지정 지침"}},taskName);
    var prompt=AnalysisGuides.BuildPrompt(taskGuide,[]);
    Assert(prompt.Contains(taskGuide)&&prompt.Contains(AnalysisGuides.IncomeAssetRule),"income table common rule "+taskName);
    Assert(prompt.Contains("이 유형이 아닌 이미지에는 이 열 선택 규칙을 적용하지")&&prompt.Contains("실제 0은 0"),"conditional rule and actual zero "+taskName);
}
var fieldPrompt=AnalysisGuides.BuildPrompt("사용자 지정 지침",["금융재산","근로소득"]);
Assert(fieldPrompt.Contains("반영금액이 빈칸이면 다른 열의 값이나 0으로 대체하지 말고")&&fieldPrompt.Contains("미기재 또는 확인 불가인 항목의 JSON 값은 빈 문자열")&&fieldPrompt.Contains(JsonSerializer.Serialize(new[]{"금융재산","근로소득"})),"income template prompt retains field keys and blank handling");
// Synthetic extraction output: test the actual formatter, not just the prompt.
var syntheticReport="""
{"type":"income_asset_report","tables":[{"groups":[
{"kind":"assets","total":"3000","complete":true,"items":[{"name":"일반재산","amount":"2000"},{"name":"금융재산","amount":"1000"}]},
{"kind":"income","total":null,"complete":true,"items":[{"name":"근로소득","amount":"미기재"},{"name":"재산소득","amount":"100"},{"name":"기타소득","amount":"200"}]},
{"kind":"deductions","total":"450","complete":true,"items":[{"name":"소득공제","amount":"50"},{"name":"일반재산공제","amount":"400"}]}]}],"otherText":""}
""";
var incomeReport=IncomeAssetReport.Format(syntheticReport);
Assert(incomeReport.StartsWith("1. 소득 내역 : 300원")&&incomeReport.Contains("2. 재산 내역 : 3,000원")&&incomeReport.Contains("3. 공제 내역 : 450원"),"report headings show grouped totals in requested order");
Assert(incomeReport.Contains("- 근로소득: 미기재")&&incomeReport.Contains("확인된 금액의 소계")&&!incomeReport.Contains("- 재산 합계")&&!incomeReport.Contains("- 공제 합계"),"report blank remains blank, no duplicate total rows");
Assert(IncomeAssetReport.Format(syntheticReport.Replace("\"total\":\"3000\"","\"total\":\"3500\"")).Contains("2. 재산 내역 : 3,500원")&&IncomeAssetReport.Format(syntheticReport.Replace("\"total\":\"3000\"","\"total\":\"3500\"")).Contains("일치하지 않습니다"),"source total takes priority and discrepancy reported");
Assert(IncomeAssetReport.Format(syntheticReport.Replace("\"total\":\"450\"","\"total\":\"미기재\"")).Contains("3. 공제 내역 : 미기재"),"blank source total not replaced by child sum");
Assert(IncomeAssetReport.Format(syntheticReport.Replace("\"amount\":\"미기재\"","\"amount\":\"0\"")).Contains("- 근로소득: 0원"),"actual zero remains zero");
Assert(IncomeAssetReport.Format(syntheticReport.Replace("\"name\":\"금융재산\"","\"name\":\"일반재산\"")).StartsWith("소득·재산 표 구조를 확인하지 못했습니다"),"duplicate children rejected");
Assert(IncomeAssetReport.Format(syntheticReport.Replace("\"name\":\"금융재산\"","\"name\":\"재산 합계\"")).StartsWith("소득·재산 표 구조를 확인하지 못했습니다"),"group total as item rejected");
Assert(IncomeAssetReport.Format("```json\n"+syntheticReport+"\n```")==incomeReport,"fenced table response");
Assert(IncomeAssetReport.Format("일반 이미지 분석 결과")=="일반 이미지 분석 결과"&&IncomeAssetReport.Format("{\"결과\":\"일반\"}")=="{\"결과\":\"일반\"}","other analysis unchanged");
Assert(AnalysisGuides.BuildPrompt("요약",[]).Contains(IncomeAssetReport.Marker)&&!fieldPrompt.Contains(IncomeAssetReport.Marker),"structured extraction only without mapped template fields");
// Direct template: single braces and backward-compatible double braces, fixed literals, no recursion.
var direct=DirectTemplateService.Create("direct","소득 내역","금액","반영금액만","1. 소득 내역 : {합계}원\n- {항목} / {{항목}} / {누락}");
var directFields=TemplateService.Scan(direct);
Assert(directFields.SequenceEqual(new[]{"합계","항목","누락"}),"direct fields distinct and legacy braces");
var directParsed=DirectTemplateService.Parse("""{"합계":"0","항목":"{합계}","누락":""}""",directFields);
Assert(directParsed.NeedsReview&&DirectTemplateService.Render(DirectTemplateService.Parts(direct.DirectText!),directParsed.Values)=="1. 소득 내역 : 0원\n- {합계} / {합계} / [확인 필요]","fixed format, zero, repeated fields, no recursive replacement");
Assert(DirectTemplateService.Parse("invalid",directFields).NeedsReview&&DirectTemplateService.Parse("""{"합계":12}""",directFields).Values["합계"]=="","invalid or non-string values need review");
Assert(!DirectTemplateService.Parse("""{"합계":"1","항목":"2","누락":"3"}""",directFields).NeedsReview,"complete direct response");
// Synthetic fixture only: not a real medical document or patient.
var synthetic=DirectTemplateService.Create("fixture","합성 서식","합성 진단","", "질환명: {질병명} ({질병코드})\n제출: {기관}/{발행일}\n기간: {부터} ~ {까지}");
var syntheticFields=TemplateService.Scan(synthetic);
var fixtureCatalog=TemplateRecommendation.Collect([synthetic]);
var fixtureResponse="""{"id":"fixture","reason":"합성 항목 일치","values":{"질병명":"테스트질환 A / 테스트질환 B","질병코드":"TEST-A / TEST-B","기관":"합성의료기관","발행일":"2099-01-01","부터":"","까지":""},"report":"합성 보고서"}""";
var fixtureCombined=TemplateRecommendation.ParseCombined(fixtureResponse,fixtureCatalog.Candidates);
Assert(fixtureCombined.Suggestion.Id=="fixture"&&fixtureCombined.Fields.Values["질병코드"]=="TEST-A / TEST-B"&&fixtureCombined.Fields.NeedsReview,"synthetic combined recommendation and multiple codes");
Assert(DirectTemplateService.Render(DirectTemplateService.Parts(synthetic.DirectText!),fixtureCombined.Fields.Values).Contains("[확인 필요] ~ [확인 필요]"),"unknown dates never invented");
var broken=DirectTemplateService.Parse("AI 결과: \n"+"""{"질병명":"테스트질환 A","기관":"합성의료기관","발행일":"2099""",syntheticFields);
Assert(broken.NeedsReview&&broken.Values["기관"]=="합성의료기관"&&broken.Values["발행일"]=="","truncated JSON retains only complete fields");
Assert(DirectTemplateService.Parse("""{"질병명":"A","질병명":"B"}""",syntheticFields).Values["질병명"]=="","duplicate fields rejected");
Assert(TemplateRecommendation.ParseCombined(fixtureResponse.Replace("fixture","unknown"),fixtureCatalog.Candidates).Suggestion.Id=="","unknown candidate rejected");
var logRoot=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
try{
 AnalysisDiagnostics.Write(logRoot,"analysis","retry",123);
 AnalysisDiagnostics.Write(logRoot,"synthetic secret","failed",456);
 var logs=File.ReadAllLines(Path.Combine(logRoot,"analysis-diagnostics.jsonl"));
 Assert(logs.Length==1&&logs[0].Contains("123")&&!logs[0].Contains("secret"),"diagnostics fixed metadata only");
}finally{Directory.Delete(logRoot,true);}
Throws(()=>DirectTemplateService.Create("bad","빈 서식","","","{}"),"empty placeholder rejected");
Throws(()=>DirectTemplateService.Create("bad","빈 서식","","","{{{항목}}}"),"triple braces rejected");
Throws(()=>DirectTemplateService.Create("bad","","","","{항목}"),"empty name rejected");
var restoredDirect=JsonSerializer.Deserialize<TemplateItem>(JsonSerializer.Serialize(direct))!;
Assert(restoredDirect.IsDirect&&restoredDirect.DirectText==direct.DirectText&&restoredDirect.DirectGuide=="반영금액만","direct settings roundtrip");
var oldTemplate=JsonSerializer.Deserialize<TemplateItem>("""{"Id":"old","Name":"old","Path":"x.docx","Hash":"h","Keywords":""}""")!;
Assert(!oldTemplate.IsDirect,"legacy template JSON migration");
var directCatalog=TemplateRecommendation.Collect([direct]);
Assert(directCatalog.Candidates.Length==1&&directCatalog.Candidates[0].Kind=="직접 입력"&&directCatalog.Candidates[0].Fields.SequenceEqual(directFields),"direct template recommended without file");
Assert(!TemplateRecommendation.Prompt(directCatalog.Candidates,"정리","").Contains(direct.DirectText!),"direct recommendation uses metadata only");

// Local template recommendation: catalogue validation and strict model-id matching.
var recDir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(recDir);
try{
    var valid=Path.Combine(recDir,"valid.docx");TemplateService.NewDocx(valid,"{{금액}}");
    var empty=Path.Combine(recDir,"empty.docx");TemplateService.NewDocx(empty,"빈 서식");
    var catalog=TemplateRecommendation.Collect([
        new("good","예제 서식",valid,Store.HashFile(valid),"금액"),
        new("stale","변경 서식",valid,"wrong",""),
        new("empty","빈 서식",empty,Store.HashFile(empty),""),
        new("unsupported","등록 전용",Path.Combine(recDir,"old.hwp"),"","")]);
    Assert(catalog.Candidates.Length==1&&catalog.Candidates[0].Id=="good"&&catalog.Excluded==3&&catalog.Candidates[0].Fields.SequenceEqual(new[]{"금액"}),"catalog excludes changed/empty/unsupported templates");
    var recommendationPrompt=TemplateRecommendation.Prompt(catalog.Candidates,"정리","분석 지침");
    Assert(recommendationPrompt.Contains("\"good\"")&&!recommendationPrompt.Contains(recDir),"recommendation uses metadata not paths");
    Assert(TemplateRecommendation.Parse("""{"id":"good","reason":"금액 항목 일치"}""",catalog.Candidates).Id=="good","valid recommendation");
    Assert(TemplateRecommendation.Parse("""{"id":"invented","reason":"추천"}""",catalog.Candidates).Id=="","reject invented template id");
    Assert(TemplateRecommendation.Parse("""{"id":"","reason":"일치 항목 없음"}""",catalog.Candidates).Id=="","no match");
    Assert(TemplateRecommendation.Parse("""{"id":"good","reason":""}""",catalog.Candidates).Id=="","reason required");
    Assert(TemplateRecommendation.Parse("not json",catalog.Candidates).Id=="","malformed recommendation");
    Assert(TemplateRecommendation.Parse("```json\n{\"id\":\"good\",\"reason\":\"일치\"}\n```",catalog.Candidates).Id=="good","fenced response");
}finally{Directory.Delete(recDir,true);}
// Tray-first startup preferences migrate naturally from earlier JSON.
var oldTraySettings=JsonSerializer.Deserialize<Settings>("{}")!;
Assert(oldTraySettings.StartInTray,"older settings default to tray startup");
var traySettings=new Settings{StartInTray=false,LastView="expanded",Hotkey="Ctrl+Shift+S"};
var trayRoundtrip=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(traySettings))!;
Assert(!trayRoundtrip.StartInTray&&trayRoundtrip.LastView=="expanded"&&trayRoundtrip.Hotkey=="Ctrl+Shift+S","tray startup preference and previous view persist");
// Public release metadata parsing and integrity tests; no network traffic.
string ReleaseJson(string tag,bool draft=false,bool prerelease=false,bool checksum=true,bool badUrl=false)
{
    var name="ScreenWatchAI_"+tag+"_Setup.exe";
    var assets=new List<object>{new{name,state="uploaded",size=123L,browser_download_url=badUrl?"https://example.invalid/"+name:UpdateClient.ReleasesPage+"/download/"+tag+"/"+name}};
    if(checksum)assets.Add(new{name=name+".sha256",state="uploaded",size=100L,browser_download_url=UpdateClient.ReleasesPage+"/download/"+tag+"/"+name+".sha256"});
    return JsonSerializer.Serialize(new{tag_name=tag,draft,prerelease,assets});
}
var current=new Version(0,8,1,0);
Assert(UpdateClient.ParseRelease(ReleaseJson("v0.10.0"),current)?.Version==new Version(0,10,0),"update numeric version ordering");
Assert(UpdateClient.ParseRelease(ReleaseJson("v0.8.1"),current)==null&&UpdateClient.ParseRelease(ReleaseJson("v0.6.0"),current)==null,"no same version or downgrade");
Assert(UpdateClient.ParseRelease(ReleaseJson("v0.9.0",draft:true),current)==null&&UpdateClient.ParseRelease(ReleaseJson("v0.9.0",prerelease:true),current)==null,"ignore draft and prerelease");
Throws(()=>UpdateClient.ParseRelease(ReleaseJson("v0.9.0",checksum:false),current),"missing checksum rejects update");
Throws(()=>UpdateClient.ParseRelease(ReleaseJson("v0.9.0",badUrl:true),current),"foreign download URL rejected");
Throws(()=>UpdateClient.ParseRelease(ReleaseJson("v0.9.0-beta"),current),"invalid stable tag rejected");
var digest=new string('a',64);
Assert(UpdateClient.ParseChecksum(digest+"  ScreenWatchAI_v0.9.0_Setup.exe","ScreenWatchAI_v0.9.0_Setup.exe")==digest.ToUpperInvariant(),"checksum format accepted");
Throws(()=>UpdateClient.ParseChecksum(digest+"  other.exe","ScreenWatchAI_v0.9.0_Setup.exe"),"wrong checksum filename rejected");
var tempUpdate=Path.GetTempFileName();
try{
    File.WriteAllText(tempUpdate,"synthetic installer");
    Assert(UpdateClient.VerifyFile(tempUpdate,Store.HashFile(tempUpdate))&&!UpdateClient.VerifyFile(tempUpdate,digest),"file hash match and mismatch");
}finally{File.Delete(tempUpdate);}
Assert(JsonSerializer.Deserialize<Settings>("{}")!.CheckUpdatesOnStart,"legacy update preference default");
Assert(!JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(new Settings{CheckUpdatesOnStart=false}))!.CheckUpdatesOnStart,"update preference persists");
// Update fallback manifest, bounded retry and diagnostic detail (fake HTTP, no real network).
string UpdateManifest(string tag="v0.9.0",string repo=UpdateClient.Repository,string? checksum=null,string? hash=null)
{
    string name="ScreenWatchAI_"+tag+"_Setup.exe";
    return JsonSerializer.Serialize(new{schema=1,repository=repo,tag,installer=name,checksum=checksum??name+".sha256",size=1024,sha256=hash??new string('b',64)});
}
Assert(UpdateClient.ParseManifest(UpdateManifest(),new Version(0,8,3))?.ExpectedHash==new string('B',64),"manifest validated version hash");
Assert(UpdateClient.ParseManifest(UpdateManifest("v0.8.3"),new Version(0,8,3))==null,"manifest same version not updated");
Throws(()=>UpdateClient.ParseManifest(UpdateManifest(repo:"other/repo"),current),"foreign manifest repository rejected");
Throws(()=>UpdateClient.ParseManifest(UpdateManifest(checksum:"other.exe.sha256"),current),"wrong manifest checksum name rejected");
Throws(()=>UpdateClient.ParseManifest(UpdateManifest(hash:"invalid"),current),"wrong manifest digest rejected");
using(var handler=new FakeUpdateHandler("fallback",UpdateManifest())){
    using var updater=new UpdateClient(handler);
    var release=await updater.CheckAsync(CancellationToken.None);
    Assert(release?.Tag=="v0.9.0"&&handler.ApiCalls==1&&handler.ManifestCalls==1,"API blocked falls back to manifest");
}
using(var handler=new FakeUpdateHandler("retry",UpdateManifest(),ReleaseJson("v0.9.0"))){
    using var updater=new UpdateClient(handler);
    var release=await updater.CheckAsync(CancellationToken.None);
    Assert(release?.Tag=="v0.9.0"&&handler.ApiCalls==2&&handler.ManifestCalls==0,"transient API error retries then succeeds");
}
using(var handler=new FakeUpdateHandler("failure",UpdateManifest())){
    using var updater=new UpdateClient(handler);
    try{await updater.CheckAsync(CancellationToken.None);throw new Exception("FAIL update error detail");}
    catch(UpdateClient.UpdateFailure ex){Assert(ex.Message.Contains("403")&&ex.Message.Contains("404"),"both update failure stages reported");}
}
// Scroll overlap: unique seam only, unchanged and ambiguous frames are not guessed.
var scrollRows=Enumerable.Range(1,120).Select(x=>(ulong)x).ToArray();
var shifted=Enumerable.Range(31,120).Select(x=>(ulong)x).ToArray();
Assert(ScrollStitcher.FindMatch(scrollRows,shifted).Offset==30,"scroll exact overlap");
Assert(ScrollStitcher.FindMatch(scrollRows,scrollRows).Identical,"scroll no change");
Assert(ScrollStitcher.FindMatch(scrollRows,Enumerable.Range(200,120).Select(x=>(ulong)x).ToArray()).Offset<0,"scroll no overlap retains frames");
var repeating=Enumerable.Range(0,120).Select(x=>(ulong)(x%10)).ToArray();
var repeatingShift=Enumerable.Range(1,120).Select(x=>(ulong)(x%10)).ToArray();
Assert(ScrollStitcher.FindMatch(repeating,repeatingShift).Offset<0,"ambiguous repeated patterns rejected");
using(var firstFrame=new System.Drawing.Bitmap(12,120,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
using(var nextFrame=new System.Drawing.Bitmap(12,120,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
    for(int y=0;y<120;y++)for(int x=0;x<12;x++){
        firstFrame.SetPixel(x,y,System.Drawing.Color.FromArgb(255,y,0,0));
        nextFrame.SetPixel(x,y,System.Drawing.Color.FromArgb(255,y+30,0,0));
    }
    using var merged=ScrollStitcher.TryMerge([firstFrame,nextFrame]);
    Assert(merged!=null&&merged.Height==150&&merged.GetPixel(0,149).R==149,"bitmap stitch appends new content only");
}
var regDir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(regDir);
try{
    var docx=Path.Combine(regDir,"registered.docx");TemplateService.NewDocx(docx,"{{항목}}");
    var invalid=Path.Combine(regDir,"invalid.exe");File.WriteAllText(invalid,"synthetic");
    var list=new List<TemplateItem>();
    var result=TemplateRegistration.Add(list,[docx,docx,invalid,Path.Combine(regDir,"missing.pdf"),"relative.docx"]);
    Assert(result.Added==1&&result.Duplicate==1&&result.Invalid==3&&list.Count==1,"picker/drop registration rejects duplicates and invalid paths");
    Assert(list[0].Hash==Store.HashFile(docx)&&list[0].Path==docx,"registration retains original path and hash");
}finally{Directory.Delete(regDir,true);}
// Automation and paid-mode tests: every endpoint is a synthetic in-memory handler.
var defaultPolicy=new Settings();
Assert(defaultPolicy.AutoAnalysis&&!defaultPolicy.AutoCloudFree&&!defaultPolicy.GeminiPaid&&!defaultPolicy.ChatGptPaid&&!defaultPolicy.ClaudePaid&&defaultPolicy.AnalysisTimeoutSeconds==180,"automatic local and all-free defaults");
Assert(AnalysisRouter.AutomaticMode("auto",false)=="ollama"&&AnalysisRouter.AutomaticMode("gemini",true)=="auto"&&AnalysisRouter.AutomaticMode("chatgpt",true)=="ollama","automatic routing remains free");
int approvalCount=0,remoteCount=0,localCount=0;
async Task<AnalysisRouter.Result> Configured(string mode,bool automatic,bool cloud,bool allowPaid,bool accept,bool fail=false)
{
    approvalCount=remoteCount=localCount=0;
    return await AnalysisRouter.RunConfigured(mode,automatic,cloud,_=>allowPaid,
        (_,_)=>{approvalCount++;return accept;},
        (name,paid,_)=>{
            remoteCount++;Assert(paid==(!automatic&&allowPaid),"paid route explicit flag");
            if(fail)throw new InvalidOperationException("synthetic failure");
            return Task.FromResult(("remote",name+"-model"));
        },_=>{localCount++;return Task.FromResult(("local","local-model"));},_=>{},CancellationToken.None);
}
Assert((await Configured("auto",true,false,true,true)).Provider=="ollama"&&remoteCount==0&&approvalCount==0,"auto capture no popup and no external or paid call");
Assert((await Configured("auto",true,true,true,true)).Provider=="gemini"&&remoteCount==1&&approvalCount==0,"auto approved non-sensitive free cloud never paid");
Assert((await Configured("chatgpt",false,false,false,true)).Provider=="ollama"&&remoteCount==0&&approvalCount==0,"ChatGPT free-only no API");
Assert((await Configured("claude",false,false,true,false)).Provider=="ollama"&&remoteCount==0&&approvalCount==1,"denied paid request stays local");
Assert((await Configured("chatgpt",false,false,true,true)).Provider=="chatgpt"&&remoteCount==1&&approvalCount==1,"explicit ChatGPT paid approval");
Assert((await Configured("auto",false,false,true,true,true)).Provider=="ollama"&&remoteCount==1&&approvalCount==1,"failed paid request never makes second billable call");
var emptyFallback=await AnalysisRouter.RunConfigured("auto",true,true,_=>false,(_,_)=>false,
    (_,_,_)=>Task.FromResult(("  ","fake")), _=>Task.FromResult(("합성 대체 결과","local")), _=>{},CancellationToken.None);
Assert(emptyFallback.Provider=="ollama"&&emptyFallback.Fallback.Contains("빈 응답"),"blank remote response falls back locally");
using(var stop=new CancellationTokenSource()){
    bool ranLocal=false;
    try{
        await AnalysisRouter.RunConfigured("auto",false,false,_=>true,(_,_)=>true,
            (_,_,_)=>{stop.Cancel();return Task.FromResult(("late","model"));},
            _=>{ranLocal=true;return Task.FromResult(("local","model"));},_=>{},stop.Token);
        throw new Exception("FAIL stopped analysis");
    }catch(OperationCanceledException){Assert(!ranLocal,"cancel discards late response and no fallback");}
}
Assert(TemplateRecommendation.AutomaticChoice(directCatalog,new("direct","일치"),"")=="direct"&&TemplateRecommendation.AutomaticChoice(directCatalog,new("unknown","불명"),"direct")=="direct"&&TemplateRecommendation.AutomaticChoice(directCatalog,new("unknown","불명"),"unknown")=="","automatic template selection validates IDs");
using(var paidHandler=new FakeGemini("paid")){
    using var api=new GeminiClient(paidHandler,_=>throw new Exception("no gcloud needed for explicitly paid request"));
    var answer=await api.Analyze("fake-key",GeminiClient.DefaultModel,"test",["dGVzdA=="],CancellationToken.None,true);
    Assert(answer=="예시 결과"&&paidHandler.Posts==1&&paidHandler.BillingReads==0,"Gemini paid mode explicit approval only");
}
foreach(var name in new[]{"chatgpt","claude"}){
    using var handler=new FakeExternalHandler();
    using var api=new ExternalVisionClient(handler);
    try{await api.Analyze(name,"fake-key","example-model","test",["dGVzdA=="],false,CancellationToken.None);throw new Exception("FAIL external free gate");}
    catch(InvalidOperationException e){Assert(e.Message.Contains("차단")&&handler.Posts==0,"unapproved external paid blocked "+name);}
    Assert(await api.Analyze(name,"fake-key","example-model","test",["dGVzdA=="],true,CancellationToken.None)=="test result"&&handler.Posts==1,"approved external vision response "+name);
}
sealed class FakeExternalHandler:HttpMessageHandler
{
    public int Posts;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        Posts++;
        var body=await req.Content!.ReadAsStringAsync(ct);
        using var json=JsonDocument.Parse(body);
        if(req.Method!=HttpMethod.Post||!body.Contains("dGVzdA==")||!body.Contains("example-model"))throw new Exception("invalid image payload");
        var result=req.RequestUri!.Host switch{
            "api.openai.com" when req.Headers.Authorization?.Scheme=="Bearer"=>"""{"choices":[{"message":{"content":"test result"}}]}""",
            "api.anthropic.com" when req.Headers.Contains("x-api-key")&&req.Headers.Contains("anthropic-version")=>"""{"content":[{"type":"text","text":"test result"}]}""",
            _=>throw new Exception("unexpected provider")};
        return new(HttpStatusCode.OK){Content=new StringContent(result,Encoding.UTF8,"application/json")};
    }
}
sealed class FakeUpdateHandler(string mode,string manifest,string apiJson=""):HttpMessageHandler
{
    public int ApiCalls,ManifestCalls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(request.RequestUri!.Host=="api.github.com"){
            ApiCalls++;
            var status=mode=="retry"?(ApiCalls==1?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK):HttpStatusCode.Forbidden;
            return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(apiJson,Encoding.UTF8,"application/json")});
        }
        ManifestCalls++;
        return Task.FromResult(new HttpResponseMessage(mode=="failure"?HttpStatusCode.NotFound:HttpStatusCode.OK){Content=new StringContent(manifest,Encoding.UTF8,"application/json")});
    }
}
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
