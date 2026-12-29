"use strict";
const $=id=>document.getElementById(id), all=s=>[...document.querySelectorAll(s)];
const bridge=window.chrome?.webview;
let prefsLoaded=false;
const TASKS=["정리","요약","설명","검토","사용자 지침"];
const DEFAULT_GUIDES={"정리":"주요 내용을 정리하고 필요한 대응 방안을 설명해 줘.","요약":"주요 내용을 핵심 위주로 간결하게 요약해 줘.","설명":"화면의 내용을 이해하기 쉽게 설명하고 중요한 항목의 의미를 알려 줘.","검토":"내용의 오류, 누락, 불일치 및 개선이 필요한 사항을 검토해 줘.","사용자 지침":"화면의 내용을 사용자가 지정한 목적에 맞게 분석해 줘."};
let guides={...DEFAULT_GUIDES}, settingsTab="guides";
const guideInputs=new Map();
function guideFor(name){return guides[name]?.trim()?guides[name]:DEFAULT_GUIDES[name]||DEFAULT_GUIDES["정리"];}
function showTaskGuide(){ $("taskSelect").title=guideFor(task);for(const opt of $("taskSelect").options)opt.title=guideFor(opt.value); }
function updateGuide(name,value){
 guides[name]=value;showTaskGuide();
 send("saveGuide",{task:name,guide:value});
}
for(const name of TASKS){
 const row=document.createElement("div");row.className="guideRow";
 const label=document.createElement("label");label.textContent=name;label.htmlFor="guide-"+TASKS.indexOf(name);
 const input=document.createElement("textarea");input.id=label.htmlFor;input.rows=2;input.maxLength=4000;input.placeholder=DEFAULT_GUIDES[name];input.value=guides[name];input.setAttribute("aria-label",name+" 분석 지침");guideInputs.set(name,input);
 input.addEventListener("input",()=>updateGuide(name,input.value));
 const reset=document.createElement("button");reset.className="small";reset.textContent="기본값";reset.title=name+" 지침 기본값 복원";
 reset.onclick=()=>{input.value=DEFAULT_GUIDES[name];updateGuide(name,input.value);};
 row.append(label,input,reset);$("guideRows").append(row);
}
function switchSettingsTab(next){
 settingsTab=next;all("[data-settings-panel]").forEach(e=>e.hidden=e.dataset.settingsPanel!==next);
 all("[data-settings-tab]").forEach(e=>{const selected=e.dataset.settingsTab===next;e.classList.toggle("chosen",selected);e.setAttribute("aria-pressed",String(selected));});
 document.querySelector(".settingsContent").scrollTop=0;
 if(next==="ai"&&!modelsLoaded&&!busy){modelsLoaded=true;send("models");}
}
all("[data-settings-tab]").forEach(e=>e.onclick=()=>switchSettingsTab(e.dataset.settingsTab));

let mode="mini", page="write", recent=[], recentIndex=-1, autoPending=false, autoTimer=0, modelsLoaded=false;
let state={templates:[],history:[],provider:"auto",selection:"recommend"}, images=[], imageIndex=0, busy=false, task="정리", selectedTemplate="", resultTemplate="", fields=[], masking=false, start=null, currentImage=null, drawVersion=0;
function providerLabel(p){return {gemini:"Gemini",chatgpt:"ChatGPT",claude:"Claude",ollama:"Ollama"}[p]||p;}
function status(text,error=false){$("status").textContent=text;$("status").title=text;document.querySelector("footer").classList.toggle("error",error);}
function send(action,data={}){if(!bridge){status("Windows 프로그램에서 실행할 수 있는 기능입니다.",true);return;}bridge.postMessage({action,...data});}
function setView(next,showMenu=false){
 mode=next;document.body.className=next;$("workArea").hidden=next==="mini";$("quickMenu").hidden=!showMenu;
 $("toggle").setAttribute("aria-expanded",String(next!=="mini"));$("toggleText").textContent=next==="mini"?"펼치기":"접기";
 send("view",{mode:next});
 if(next!=="mini"&&page==="write")requestAnimationFrame(drawCanvas);
}
function changePage(next){page=next;all(".page").forEach(e=>e.hidden=e.id!==next);setView(next==="write"?"expanded":"manage");
 if(next==="settings")switchSettingsTab(settingsTab);
}
$("toggle").onclick=()=>{if(mode==="mini")changePage("write");else{page="write";all(".page").forEach(e=>e.hidden=e.id!=="write");setView("mini");}};
function openMenu(){const show=$("quickMenu").hidden;if(mode==="mini"){page="write";all(".page").forEach(e=>e.hidden=e.id!=="write");setView("expanded",true);}else $("quickMenu").hidden=!show;}
$("captureMore").onclick=openMenu;$("menuToggle").onclick=openMenu;
$("taskSelect").onchange=()=>{task=$("taskSelect").value;state.lastTask=task;showTaskGuide();send("lastTask",{task});};
function renderWindowPrefs(p){
 state.positionLocked=!!p.positionLocked;state.opacityPercent=Math.max(40,Math.min(100,p.opacityPercent??100));
 $("lockQuick").setAttribute("aria-pressed",String(state.positionLocked));$("lockQuick").classList.toggle("chosen",state.positionLocked);
 $("lockText").textContent=state.positionLocked?"고정됨":"고정";
 $("positionLocked").checked=state.positionLocked;$("opacityRange").value=state.opacityPercent;
 $("opacityText").textContent=$("opacityValue").textContent=state.opacityPercent+"%";
}
$("lockQuick").onclick=()=>send("windowLock",{locked:!state.positionLocked});
$("positionLocked").onchange=()=>send("windowLock",{locked:$("positionLocked").checked});
$("opacityQuick").onclick=()=>send("opacity",{percent:100});
$("opacityRange").oninput=()=>send("opacity",{percent:Number($("opacityRange").value)});
function adjustOpacity(e){
 if(e.target.closest("select")||!e.deltaY)return;
 e.preventDefault();send("opacityWheel",{direction:e.deltaY<0?1:-1});
}
document.querySelector(".minibar").addEventListener("wheel",adjustOpacity,{passive:false});
$("opacityQuick").addEventListener("wheel",adjustOpacity,{passive:false});

for(const key of [..."ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789",...Array.from({length:11},(_,i)=>"F"+(i+1))])$("hkKey").append(option(key,key));
document.addEventListener("keydown",e=>{if(e.key==="Escape"){e.preventDefault();send(busy?"cancel":"hide");}else if(e.key==="F2"&&!busy){e.preventDefault();send("capture");}else if(e.ctrlKey&&e.key==="Enter"&&!busy){e.preventDefault();$("analyze").click();}});

all("[data-page]").forEach(e=>e.addEventListener("click",()=>changePage(e.dataset.page)));
all("[data-action]").forEach(e=>e.addEventListener("click",()=>{if(e.dataset.action==="clearHistory"&&!confirm("작업 이력을 삭제할까요?"))return;$("quickMenu").hidden=true;send(e.dataset.action);}));

const templateDrop=$("templateDrop");
document.addEventListener("dragover",e=>{if(e.dataTransfer?.types.includes("Files")){e.preventDefault();e.dataTransfer.dropEffect=page==="templates"&&!busy&&templateDrop.contains(e.target)?"copy":"none";}});
document.addEventListener("drop",e=>{if(e.dataTransfer?.files.length)e.preventDefault();});
templateDrop.addEventListener("dragover",e=>{e.preventDefault();if(!busy&&e.dataTransfer?.types.includes("Files")){templateDrop.classList.add("dropActive");e.dataTransfer.dropEffect="copy";}});
templateDrop.addEventListener("dragleave",e=>{if(!templateDrop.contains(e.relatedTarget))templateDrop.classList.remove("dropActive");});
templateDrop.addEventListener("drop",e=>{
 e.preventDefault();e.stopPropagation();templateDrop.classList.remove("dropActive");
 if(busy||page!=="templates")return;
 const files=Array.from(e.dataTransfer?.files||[]);
 if(!files.length)return;
 if(!bridge||typeof bridge.postMessageWithAdditionalObjects!=="function"){$("registrationStatus").textContent="파일 끌어놓기를 지원하지 않는 WebView2입니다. 찾아보기를 사용하세요.";return;}
 try{bridge.postMessageWithAdditionalObjects({action:"registerDropped"},files);$("registrationStatus").textContent="등록 파일 확인 중…";}
 catch{$("registrationStatus").textContent="파일 끌어놓기 실패 · 찾아보기를 사용하세요.";}
});
let elapsedTimer=0;
function setBusy(value){busy=value;if(value)$("analysisFailure").hidden=true;all("button,input,textarea,select").forEach(e=>{if(!["analyze","cancel","toggle","lockQuick","opacityQuick"].includes(e.id))e.disabled=value;});$("cancel").hidden=!value;$("analyzeLabel").textContent=value?"중지":"분석";$("analyze").classList.toggle("stopButton",value);clearInterval(elapsedTimer);$("elapsed").hidden=!value; if(value){const start=Date.now();const tick=()=>{$("elapsed").textContent=Math.floor((Date.now()-start)/1000)+"초";};tick();elapsedTimer=setInterval(tick,1000);}if(!value&&autoPending)scheduleAuto();}
function row(table,values,click){const tr=document.createElement("tr");values.forEach(v=>{const td=document.createElement("td");td.textContent=v??"";tr.append(td);});if(click){tr.className="selectable";tr.addEventListener("click",click);}table.append(tr);return tr;}
function option(value,label){const o=document.createElement("option");o.value=value;o.textContent=label;return o;}
function isDirect(t){return typeof t?.directText==="string";}
function ext(t){return isDirect(t)?"직접 입력":t.path.split(".").pop().toUpperCase();}
function supported(t){return isDirect(t)||["HWPX","XLSX","XLSM","DOCX"].includes(ext(t));}
function renderState(p){const prev=state;state=p.settings;renderWindowPrefs(state);$("autoUpdate").checked=state.checkUpdatesOnStart!==false;$("appVersion").textContent="v"+(p.version||"");$("updateStatus").textContent=p.updateStatus||"업데이트 확인 대기";
 $("lawKeyStatus").textContent=p.lawKeyRegistered?"OC 암호화 등록됨":"OC 미등록";
 $("korDocStatus").textContent=p.korDocAvailable?"KorDoc 패키지 설치 확인됨":"KorDoc 미설치";
 if(!prefsLoaded){task=["정리","요약","설명","검토","사용자 지침"].includes(state.lastTask)?state.lastTask:"정리";$("taskSelect").value=task;}
$("geminiModel").value=state.geminiModel||"gemini-3.1-flash-lite";$("geminiStatus").textContent=p.geminiStatus||"무료 이용 조건 미확인";const modelBefore=$("model").value;if(![...$("model").options].some(x=>x.value===state.model))$("model").append(option(state.model,state.model||"자동 선택 (설치된 로컬 이미지 모델)"));$("model").value=state.model;
 $("provider").value=state.provider;$("startInTray").checked=state.startInTray!==false;$("topmost").checked=state.topmost;const hk=(state.hotkey||"Ctrl+Shift+S").split("+");$("hkCtrl").checked=hk.includes("Ctrl");$("hkShift").checked=hk.includes("Shift");$("hkAlt").checked=hk.includes("Alt");$("hkKey").value=hk.at(-1);$("autoAnalysis").checked=!!state.autoAnalysis;$("hotkeyStatus").textContent=p.registered?"단축키 등록됨":"단축키 미등록";
 guides={...DEFAULT_GUIDES,...(state.taskGuides||{})};for(const [name,input] of guideInputs)if(input.value!==guides[name])input.value=guides[name];showTaskGuide();
 all("[name=selection]").forEach(x=>x.checked=x.value===state.selection);
 $("keyStatus").textContent=p.keyRegistered?"암호화 키 등록됨":"API 키 미등록";
 if(!recent.length)$("providerStatus").textContent=state.provider==="auto"?"자동 연계 · Gemini 우선":providerLabel(state.provider);
 $("geminiPaid").value=String(!!state.geminiPaid);$("chatGptPaid").value=String(!!state.chatGptPaid);$("claudePaid").value=String(!!state.claudePaid);
 $("chatGptModel").value=state.chatGptModel||"gpt-5.4-mini";$("claudeModel").value=state.claudeModel||"claude-haiku-4-5-20251001";
 $("analysisTimeout").value=String(state.analysisTimeoutSeconds||180);$("autoCloudFree").checked=!!state.autoCloudFree;
 $("chatGptKeyStatus").textContent=p.chatGptKeyRegistered?"암호화 키 등록됨":"키 미등록";$("claudeKeyStatus").textContent=p.claudeKeyRegistered?"암호화 키 등록됨":"키 미등록";
 $("geminiRouteMode").textContent=state.geminiPaid?"유료 허용 · 수동 승인":"무료 조건 확인 후 분석";$("chatGptRouteMode").textContent=state.chatGptPaid?"유료 허용 · 수동 승인":"무료 확인 불가 · 건너뜀";$("claudeRouteMode").textContent=state.claudePaid?"유료 허용 · 수동 승인":"무료 확인 불가 · 건너뜀";
 $("templateRows").replaceChildren();const select=$("templateSelect"), old=prefsLoaded?select.value:state.lastTemplateId;select.replaceChildren(option("","기본 보고서 (TXT / DOCX)"));state.templates.forEach(t=>{row($("templateRows"),[t.name,ext(t),supported(t)?"항목 지정 가능":"등록 전용"],()=>showDetail(t.id));select.append(option(t.id,t.name+" · "+ext(t)));});if(!state.templates.length)row($("templateRows"),["등록된 서식 없음","",""]);select.value=state.templates.some(t=>t.id===old)?old:"";
 $("historyRows").replaceChildren();state.history.forEach(h=>row($("historyRows"),[new Date(h.at).toLocaleString("ko-KR"),h.task,h.provider,state.templates.find(t=>t.id===h.templateId)?.name||"기본 / 등록 해제"]));if(!state.history.length)row($("historyRows"),["작업 이력 없음","","",""]);
 if(selectedTemplate&&!state.templates.some(t=>t.id===selectedTemplate)){selectedTemplate="";$("detailActions").hidden=true;$("detail").textContent="서식을 선택하세요.";}
 prefsLoaded=true;
}
function showDetail(id){const t=state.templates.find(x=>x.id===id);if(!t)return;selectedTemplate=id;$("detail").textContent=t.name+" · "+ext(t)+(isDirect(t)?"\n"+t.directText:"\n"+t.path);$("keywords").value=t.keywords;$("detailActions").hidden=false;$("directEdit").hidden=!isDirect(t);$("scanResult").textContent="";}
let editingDirect="";
function templateMode(direct){
 $("templateDrop").hidden=direct;$("directTemplateEditor").hidden=!direct;
 for(const [id,on] of [["fileTemplateMode",!direct],["directTemplateMode",direct]]){$(id).classList.toggle("chosen",on);$(id).setAttribute("aria-pressed",String(on));}
}
function editDirect(t=null){
 editingDirect=t?.id||"";$("directName").value=t?.name||"";$("directKeywords").value=t?.keywords||"";$("directGuide").value=t?.directGuide||"";$("directText").value=t?.directText||"";
 $("directEditorTitle").textContent=editingDirect?"직접 입력 서식 수정":"직접 입력 서식 등록";$("directSave").textContent=editingDirect?"수정 저장":"서식 등록";
 templateMode(true);$("directName").focus();
}
$("fileTemplateMode").onclick=()=>templateMode(false);
$("directTemplateMode").onclick=()=>{templateMode(true);$("directName").focus();};
$("directNew").onclick=()=>{if(confirm("입력 중인 내용을 지우고 새 서식을 작성할까요?"))editDirect();};
$("directCancel").onclick=()=>templateMode(false);
$("directEdit").onclick=()=>{const t=state.templates.find(x=>x.id===selectedTemplate);if(isDirect(t))editDirect(t);};
$("directSave").onclick=()=>{const name=$("directName").value.trim(),text=$("directText").value;if(!name||!text.trim()){status("서식명과 출력 형식을 입력하세요.",true);return;}
 send("saveDirectTemplate",{id:editingDirect,name,text,keywords:$("directKeywords").value,guide:$("directGuide").value});};
$("keywordSave").onclick=()=>send("templateKeywords",{id:selectedTemplate,keywords:$("keywords").value});
$("scan").onclick=()=>send("fields",{id:selectedTemplate});
$("deleteTemplate").onclick=()=>{if(confirm("서식 등록만 해제합니다. 원본 파일은 유지됩니다."))send("removeTemplate",{id:selectedTemplate});};
$("useTemplate").onclick=()=>{$("templateSelect").value=selectedTemplate;selectTemplate();changePage("write");};
function selectTemplate(){if(prefsLoaded)send("lastTemplate",{id:$("templateSelect").value});const t=state.templates.find(x=>x.id===$("templateSelect").value);$("templateReason").textContent=t?(supported(t)?"사용자가 지정한 서식입니다.":"등록 전용 형식: 기본 보고서로 작성됩니다."):"기본 보고서로 작성합니다.";$("fieldInfo").textContent="";if(t&&supported(t))send("fields",{id:t.id});}
$("templateSelect").onchange=selectTemplate;
$("recommend").onclick=()=>{if(state.selection==="manual"){status("환경설정 → 분석 지침에서 AI 추천 모드를 선택하세요.");return;}requestAnalysis();};
function renderImages(){imageIndex=Math.max(0,Math.min(imageIndex,images.length-1));$("imageList").replaceChildren();images.forEach((im,i)=>{const box=document.createElement("div");box.className="thumb"+(i===imageIndex?" active":"");const img=document.createElement("img");img.src="data:image/png;base64,"+im.png;img.alt="캡처 "+(i+1);img.onclick=()=>{imageIndex=i;renderImages();};const b=document.createElement("button");b.textContent="×";b.title="이미지 제거";b.onclick=()=>send("removeImage",{index:i});box.append(img,b);$("imageList").append(box);});$("imageCount").textContent=images.length?images.length+"개 이미지":"선택한 이미지 없음";drawCanvas();}
function drawCanvas(){let v=++drawVersion;const c=$("canvas"),im=images[imageIndex];$("emptyPreview").hidden=!!im;c.hidden=!im;if(!im){currentImage=null;return;}const img=new Image();img.onload=()=>{if(v!==drawVersion)return;currentImage=img;const scale=Math.min(1,($("canvasWrap").clientWidth-4)/img.width,Math.max(1,$("canvasWrap").clientHeight-4)/img.height);c.width=Math.max(1,Math.round(img.width*scale));c.height=Math.max(1,Math.round(img.height*scale));c.getContext("2d").drawImage(img,0,0,c.width,c.height);};img.src="data:image/png;base64,"+im.png;}
$("mask").onclick=()=>{if(!images.length)return;masking=!masking;$("mask").classList.toggle("chosen",masking);$("canvas").style.cursor=masking?"crosshair":"default";$("maskHelp").textContent=masking?"가릴 영역을 드래그하세요. 원본 캡처에서 복구할 수 없습니다.":"가리기 완료 후 미리보기를 확인하세요.";};
function point(e){const r=$("canvas").getBoundingClientRect();return [Math.max(0,Math.min(1,(e.clientX-r.left)/r.width)),Math.max(0,Math.min(1,(e.clientY-r.top)/r.height))];}
$("canvas").onpointerdown=e=>{if(!masking||busy||!currentImage)return;start=point(e);$("canvas").setPointerCapture(e.pointerId);};
$("canvas").onpointermove=e=>{if(!start||!currentImage)return;const c=$("canvas"),ctx=c.getContext("2d"),p=point(e);ctx.drawImage(currentImage,0,0,c.width,c.height);ctx.fillStyle="#000";ctx.fillRect(start[0]*c.width,start[1]*c.height,(p[0]-start[0])*c.width,(p[1]-start[1])*c.height);};
$("canvas").onpointerup=e=>{if(!start)return;const p=point(e);send("mask",{index:imageIndex,x1:Math.min(start[0],p[0]),y1:Math.min(start[1],p[1]),x2:Math.max(start[0],p[0]),y2:Math.max(start[1],p[1])});start=null;};
$("canvas").onpointercancel=()=>{start=null;drawCanvas();};
function savePreferences(action="savePreferences"){
 if(!prefsLoaded)return;
 const values={provider:$("provider").value,model:$("model").value,geminiModel:$("geminiModel").value,hotkey:[...["Ctrl","Shift","Alt"].filter(k=>$("hk"+k).checked),$("hkKey").value].join("+"),autoAnalysis:$("autoAnalysis").checked,selection:document.querySelector("[name=selection]:checked").value,topmost:$("topmost").checked};
 Object.assign(state,{provider:values.provider,model:values.model,geminiModel:values.geminiModel,autoAnalysis:values.autoAnalysis,selection:values.selection,topmost:values.topmost});
 send(action,values);
}
$("autoUpdate").onchange=()=>send("autoUpdate",{enabled:$("autoUpdate").checked});
$("startInTray").onchange=()=>{state.startInTray=$("startInTray").checked;send("startInTray",{enabled:state.startInTray});};
$("saveSettings").onclick=()=>savePreferences("saveSettings");
for(const id of ["provider","model","geminiModel","autoAnalysis","topmost"])$(id).addEventListener("change",()=>savePreferences());
all("[name=selection]").forEach(e=>e.addEventListener("change",()=>savePreferences()));

$("lawSaveKey").onclick=()=>{const oc=$("lawOc").value.trim();if(oc){send("lawSaveKey",{oc});$("lawOc").value="";}};
$("lawSearch").onclick=()=>{$("lawResults").replaceChildren();send("lawSearch",{query:$("lawQuery").value.trim()});};
$("saveHwpx").onclick=()=>send("saveHwpx",{text:$("result").value});
function showLaws(rows){
 $("lawResults").replaceChildren();
 for(const entry of rows){
  const item=document.createElement("div");item.className="lawRow";
  const name=document.createElement("strong");name.textContent=entry.name;
  const detail=document.createElement("p");detail.className="sub";detail.textContent="시행일 "+(entry.effectiveDate||"확인 필요")+" · 상태 "+(entry.status||"확인 필요");
  const open=document.createElement("button");open.className="small";open.textContent="공식 원문";open.onclick=()=>send("lawOpen",{mst:entry.mst});
  item.append(name,detail,open);$("lawResults").append(item);
 }
 if(!rows.length)$("lawResults").textContent="검색 결과 없음";
}

$("geminiTest").onclick=()=>send("geminiTest",{geminiModel:$("geminiModel").value});
$("saveAiOptions").onclick=()=>send("saveAiOptions",{geminiPaid:$("geminiPaid").value==="true",chatGptPaid:$("chatGptPaid").value==="true",claudePaid:$("claudePaid").value==="true",chatGptModel:$("chatGptModel").value.trim(),claudeModel:$("claudeModel").value.trim(),timeout:Number($("analysisTimeout").value),autoCloudFree:$("autoCloudFree").checked});
for(const [id,provider] of [["chatGpt","chatgpt"],["claude","claude"]]){
 $(id+"SaveKey").onclick=()=>{const key=$(id+"Key").value.trim();if(key){send("saveExternalKey",{provider,key});$(id+"Key").value="";}};
 $(id+"DeleteKey").onclick=()=>send("deleteExternalKey",{provider});
}
$("saveKey").onclick=()=>{const key=$("key").value;if(key.trim()){send("saveKey",{key});$("key").value="";}};
function requestAnalysis(automatic=false){if(busy)return;if(!images.length){status("이미지를 먼저 첨부하세요.",true);return;}if(page!=="write"||mode==="mini")changePage("write");if(!["ollama","auto","gemini","chatgpt","claude"].includes(state.provider)){status("환경설정에서 AI 분석 방식을 선택하세요.",true);return;}autoPending=false;clearTimeout(autoTimer);send("analyze",{id:$("templateSelect").value,task:task,automatic:automatic===true});}
$("analyze").onclick=()=>{if(busy)send("cancel");else requestAnalysis();};
function scheduleAuto(){clearTimeout(autoTimer);autoTimer=setTimeout(()=>{if(busy)return;if(autoPending){autoPending=false;requestAnalysis(true);}},350);}
$("cancel").onclick=()=>{autoPending=false;clearTimeout(autoTimer);send("cancel");};
$("copy").onclick=()=>send("copy",{text:$("result").value});
$("save").onclick=()=>send("save",{text:$("result").value});
$("fill").onclick=()=>{if(!resultTemplate||!fields.length)return;const values=Object.fromEntries([...$("mappedFields").querySelectorAll("textarea")].map(x=>[x.dataset.field,x.value]));if(confirm("확인한 항목값을 새 서식 파일로 저장할까요?"))send("fill",{id:resultTemplate,values});};
function displayResult(p){$("rawReview").hidden=!p.rawReview;$("rawReview").open=false;$("rawReviewText").textContent=p.rawReview||"";$("routeDetails").hidden=!p.fallback;$("routeTrace").textContent=p.fallback?p.fallback+" → "+providerLabel(p.provider)+" ("+p.model+")":"";if(p.provider)$("providerStatus").textContent=providerLabel(p.provider)+" · "+(p.model||"");$("result").value=p.text;resultTemplate=p.templateId;fields=p.fields||[];$("mappedFields").replaceChildren();$("fill").hidden=!(resultTemplate&&fields.length&&!p.directParts);$("result").readOnly=!!p.directParts;let result={};try{if(!p.directParts&&!p.values)result=JSON.parse(p.text.replace(/^\s*```(?:json)?\s*|\s*```\s*$/g,""));}catch{if(fields.length)status("AI의 항목 JSON을 읽지 못했습니다. 아래 항목값을 직접 확인·입력하세요.",true);}
 fields.forEach(f=>{const l=document.createElement("label");l.textContent=f;const text=document.createElement("textarea");text.rows=2;text.dataset.field=f;text.value=p.values?.[f]??(typeof result?.[f]==="string"?result[f]:"");if(p.directParts)text.addEventListener("input",()=>renderDirectResult(p.directParts));l.append(text);$("mappedFields").append(l);});}
function renderDirectResult(parts){
 const values=new Map([...$("mappedFields").querySelectorAll("textarea")].map(x=>[x.dataset.field,x.value]));
 $("result").value=parts.map(p=>p.field==null?p.text:(values.get(p.field)?.trim()?values.get(p.field):"[확인 필요]")).join("");
}
function snapshot(){if(recentIndex>=0&&recent[recentIndex]){recent[recentIndex].text=$("result").value;recent[recentIndex].values=Object.fromEntries([...$("mappedFields").querySelectorAll("textarea")].map(x=>[x.dataset.field,x.value]));}}
function updateCount(){$("resultCount").textContent=recent.length?(recentIndex+1)+" / "+recent.length:"0 / 0";}
function result(p){$("analysisFailure").hidden=true;snapshot();recent.push(p);if(recent.length>20)recent.shift();recentIndex=recent.length-1;displayResult(p);updateCount();changePage("write");}
function browseResult(step){const n=recentIndex+step;if(n<0||n>=recent.length)return;snapshot();recentIndex=n;displayResult(recent[n]);updateCount();}
$("prevResult").onclick=()=>browseResult(-1);$("nextResult").onclick=()=>browseResult(1);
function renderModels(payload){
 const data=payload.models||[],m=$("model"),old=state.model||m.value;
 m.replaceChildren(option("","자동 선택 (설치된 로컬 이미지 모델)"));
 data.forEach(x=>{const o=option(x.name,x.name+" · "+x.status);o.disabled=!x.allowed;m.append(o);});
 if(data.some(x=>x.allowed&&x.name===old))m.value=old;
 else m.value="";
 const count=data.filter(x=>x.allowed).length;
 $("modelInfo").textContent="Ollama "+payload.version+" · 설치 "+data.length+"개 · 이미지 가능 "+count+"개"+(payload.complete?"":" · 확인 중");
 $("modelList").replaceChildren();
 data.forEach(x=>{const row=document.createElement("div");row.className="modelRow";const title=document.createElement("strong");title.textContent=x.name+(x.size?" ("+x.size+")":"");const desc=document.createElement("small");desc.textContent=x.status;row.append(title,desc);$("modelList").append(row);});
 if(!data.length)$("modelList").textContent="설치된 모델이 없습니다. ollama list를 확인하세요.";
 if(payload.complete){modelsLoaded=true;$("modelList").closest("details").open=true;}
}
new ResizeObserver(()=>{if(page==="write"&&mode!=="mini"&&!start)requestAnimationFrame(drawCanvas);}).observe($("canvasWrap"));
if(bridge){bridge.addEventListener("message",e=>{const {type,data}=e.data;switch(type){case "state":renderState(data);break;case "startupView":setView(data);if($("templateSelect").value)selectTemplate();break;case "windowPrefs":renderWindowPrefs(data);break;case "templateRegistration":$("registrationStatus").textContent="등록 "+data.added+"개 · 중복 "+data.duplicate+"개 · 미지원/오류 "+data.invalid+"개";break;case "directTemplateSaved":editDirect(state.templates.find(x=>x.id===data.id));showDetail(data.id);break;case "templateConfirmed":$("templateSelect").value=data.id;state.lastTemplateId=data.id;$("templateReason").hidden=false;$("templateReason").textContent=data.id?"확인한 서식으로 분석합니다.":"기본 보고서로 분석합니다.";$("fieldInfo").textContent=data.fields.join(" · ");break;case "autoUpdate":state.checkUpdatesOnStart=data;$("autoUpdate").checked=data;break;case "updateStatus":$("updateStatus").textContent=data;break;case "startInTray":state.startInTray=data;$("startInTray").checked=data;break;case "lawKey":$("lawKeyStatus").textContent=data?"OC 암호화 등록됨":"OC 미등록";break;case "korDocAvailable":$("korDocStatus").textContent=data?"KorDoc 패키지 설치 확인됨":"KorDoc 미설치";break;case "lawResults":showLaws(data);break;case "images":images=data;renderImages();break;case "captured":changePage("write");imageIndex=Math.max(0,images.length-1);renderImages();if(state.autoAnalysis){autoPending=true;scheduleAuto();}break;case "busy":setBusy(data);break;case "status":status(data);break;case "analysisFailure":$("analysisFailure").textContent=data;$("analysisFailure").hidden=false;changePage("write");status(data,true);break;case "geminiStatus":$("geminiStatus").textContent=data;break;case "keyRegistered":$("keyStatus").textContent=data?"암호화 키 등록됨":"API 키 미등록";break;case "error":status(data,true);if(page==="settings")$("modelInfo").textContent=data;break;case "models":renderModels(data);break;case "fields":{const msg=data.length?data.join(" · "):"명시적으로 지정한 입력 항목 없음";$("fieldInfo").textContent=msg;$("scanResult").textContent=msg;break;}case "result":result(data);$("providerStatus").textContent=providerLabel(data.provider)+" · "+(data.model||"");status(data.needsReview?"일부 항목 확인 필요 · 아래 항목 값을 확인·수정하세요.":data.fallback?providerLabel(data.provider)+" 대체 분석 완료 · AI 연계 내역 확인":"분석 완료 · 결과를 검토하고 저장하세요.",!!data.needsReview);break;}});send("ready");status("준비");}else status("UI 미리보기 · 실제 기능은 Windows 프로그램에서 실행됩니다.");
