using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using ScreenWatchAI.AI;
using ScreenWatchAI.Capture;
using ScreenWatchAI.Services;
using ScreenWatchAI.Templates;

namespace ScreenWatchAI;
public sealed class MainForm : Form
{
    readonly WebView2 web=new(){Dock=DockStyle.Fill};
    readonly Store store=new();
    readonly OllamaClient ai=new();
    readonly GeminiClient gemini=new();
    readonly ExternalVisionClient externalAi=new();
    readonly UpdateClient updater=new();
    readonly CancellationTokenSource updateLifetime=new();
    bool checkingUpdate;
    string updateStatus="업데이트 확인 대기";
    string geminiStatus="무료 이용 조건 미확인";
    readonly List<Bitmap> images=[];
    readonly NotifyIcon tray=new(){Icon=SystemIcons.Application,Text="ScreenWatch AI",Visible=true};
    readonly JsonSerializerOptions json=new(JsonSerializerDefaults.Web);
    CancellationTokenSource? pending;
    bool analysisCancelledManually;
    bool active,closing,registered,uiReady,openWhenReady,captureWhenReady,capturingRegion;
    string viewMode="mini";
    Point anchor;
    bool placementReady, internalPlacement;
    readonly System.Windows.Forms.Timer placementTimer=new(){Interval=350};
    WindowCapture.Window? lastWindow;
    const int HOTKEY=1, WM_HOTKEY=0x0312;
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint vk);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    public MainForm()
    {
        Text="ScreenWatch AI";ClientSize=new Size(520,86);MinimumSize=new Size(460,105);StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;KeyPreview=true;
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape){if(pending!=null)CancelPending();else{SavePlacement();Hide();}e.Handled=true;}else if(e.KeyCode==Keys.F2&&!active){RequestCapture();e.Handled=true;}};
        TopMost=store.Data.Topmost;Controls.Add(web);
        Opacity=Math.Clamp(store.Data.OpacityPercent,40,100)/100.0;
        var screenArea=(Screen.PrimaryScreen??Screen.FromPoint(Point.Empty)).WorkingArea;
        Location=new Point(screenArea.Left+Math.Max(0,(screenArea.Width-Width)/2),screenArea.Top+Math.Max(0,(screenArea.Height-Height)/2));
        if(store.Data.WindowX is int x&&store.Data.WindowY is int y){
            var saved=new Point(x,y);
            if(Screen.AllScreens.Any(screen=>screen.WorkingArea.Contains(saved)))Location=saved;
        }
        placementTimer.Tick+=(_,_)=>{placementTimer.Stop();SavePlacement();};
        LocationChanged+=(_,_)=>{
            if(!placementReady||internalPlacement||WindowState!=FormWindowState.Normal)return;
            anchor=Location;placementTimer.Stop();placementTimer.Start();
        };
        try{Icon=new Icon(Path.Combine(AppContext.BaseDirectory,"Web","screenwatch.ico"));tray.Icon=Icon;}catch{}
        var menu=new ContextMenuStrip();menu.Items.Add("열기",null,(_,_)=>OpenFromTray());menu.Items.Add("영역 캡처",null,(_,_)=>RequestCapture());menu.Items.Add("스크롤 캡처",null,(_,_)=>_=Safe(CaptureScroll));var stopItem=new ToolStripMenuItem("분석 / 작업 중지");stopItem.Click+=(_,_)=>CancelPending();menu.Items.Add(stopItem);menu.Opening+=(_,_)=>stopItem.Enabled=pending!=null;menu.Items.Add("창 숨기기",null,(_,_)=>{openWhenReady=false;SavePlacement();Hide();});var lockItem=new ToolStripMenuItem("창 위치 고정"){Checked=store.Data.PositionLocked};
        lockItem.Click+=(_,_)=>{SetWindowLock(!store.Data.PositionLocked);};
        menu.Items.Add(lockItem);menu.Opening+=(_,_)=>lockItem.Checked=store.Data.PositionLocked;
        menu.Items.Add("불투명도 100%",null,(_,_)=>SetWindowOpacity(100));
        var startItem=new ToolStripMenuItem("실행 시 트레이에서 시작"){Checked=store.Data.StartInTray};
        startItem.Click+=(_,_)=>{if(closing)return;_=Safe(()=>{SetStartInTray(!store.Data.StartInTray);return Task.CompletedTask;});};
        menu.Items.Add(startItem);menu.Opening+=(_,_)=>startItem.Checked=store.Data.StartInTray;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("업데이트 확인",null,(_,_)=>_=Safe(()=>CheckUpdates(true)));
        var autoUpdate=new ToolStripMenuItem("시작 시 업데이트 확인"){Checked=store.Data.CheckUpdatesOnStart};
        autoUpdate.Click+=(_,_)=>_=Safe(()=>{SetAutoUpdate(!store.Data.CheckUpdatesOnStart);return Task.CompletedTask;});
        menu.Items.Add(autoUpdate);menu.Opening+=(_,_)=>autoUpdate.Checked=store.Data.CheckUpdatesOnStart;
        menu.Items.Add("프로그램 정보",null,(_,_)=>MessageBox.Show("ScreenWatch AI v"+UpdateClient.CurrentVersion,"프로그램 정보"));
        tray.BalloonTipClicked+=(_,_)=>{if(updateStatus.StartsWith("새 버전"))_=Safe(()=>CheckUpdates(true));};
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료",null,(_,_)=>{closing=true;Close();});tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>OpenFromTray();
        
        FormClosing+=(_,e)=>{placementTimer.Stop();SavePlacement();if(!closing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}else{pending?.Cancel();updateLifetime.Cancel();tray.Visible=false;}};
    }
    public async Task StartAsync()
    {
        if(closing||IsDisposed)return;
        // Create child HWND while hidden; normal tray startup must never call Show().
        anchor=Location;placementReady=true;
        openWhenReady=!store.Data.StartInTray||openWhenReady;
        try{
            _=web.Handle;
            registered=SetHotkey(store.Data.Hotkey);
            await Initialize();
        }catch(Exception e){
            if(closing||IsDisposed)return;
            MessageBox.Show("초기화 실패: "+e.Message);
            closing=true;Close();
        }
    }
    public void RequestInstallerShutdown()
    {
        if(closing||IsDisposed)return;
        if(active||capturingRegion){tray.ShowBalloonTip(4000,"ScreenWatch AI","작업을 완료하거나 취소한 후 설치를 다시 진행하세요.",ToolTipIcon.Warning);return;}
        if(images.Count>0&&MessageBox.Show("설치 프로그램이 종료를 요청했습니다. 저장하지 않은 분석 결과는 사라집니다. 종료할까요?",
            "ScreenWatch AI 업데이트",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        closing=true;Close();
    }
    void OpenFromTray()
    {
        if(closing||IsDisposed||capturingRegion)return;
        if(!uiReady)openWhenReady=true;
        // Explicitly opening from the tray is allowed while the UI is loading.
        Restore();
    }
    void RequestCapture()
    {
        if(closing||IsDisposed)return;
        if(!uiReady){captureWhenReady=true;return;}
        if(active){tray.ShowBalloonTip(1200,"ScreenWatch AI","현재 작업이 진행 중입니다.",ToolTipIcon.Info);return;}
        _=Safe(CaptureRegion);
    }
    void SetAutoUpdate(bool value)
    {
        store.Data.CheckUpdatesOnStart=value;store.Save();Send("autoUpdate",value);
    }
    void UpdateStatus(string value){updateStatus=value;Send("updateStatus",value);}
    async Task CheckUpdates(bool manual)
    {
        if(closing||IsDisposed)return;
        if(checkingUpdate){if(manual)MessageBox.Show("업데이트 확인이 진행 중입니다. 잠시 후 다시 확인하세요.","업데이트");return;}
        if(manual&&active){MessageBox.Show("분석 또는 캡처 완료 후 업데이트하세요.","업데이트");return;}
        checkingUpdate=true;
        using var operation=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        // Background checks do not obstruct captures. Manual download can be cancelled.
        if(manual){active=true;pending=operation;Send("busy",true);}
        string? installer=null;bool launched=false;
        try{
            UpdateStatus("최신 버전 확인 중");
            UpdateClient.Release? release;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)){
                timeout.CancelAfter(TimeSpan.FromSeconds(40));release=await updater.CheckAsync(timeout.Token,UpdateStatus);
            }
            if(closing||IsDisposed)return;
            if(release==null){
                UpdateStatus("현재 최신 버전: v"+UpdateClient.CurrentVersion);
                if(manual)MessageBox.Show(updateStatus,"업데이트");
                return;
            }
            UpdateStatus("새 버전 v"+release.Version+" 사용 가능");
            if(!manual){
                tray.ShowBalloonTip(5000,"ScreenWatch AI",updateStatus+" · 트레이 메뉴에서 업데이트 확인",ToolTipIcon.Info);
                return;
            }
            if(MessageBox.Show("현재 v"+UpdateClient.CurrentVersion+" → 최신 v"+release.Version+"\n다운로드·설치하시겠습니까?\n설치 직전에 프로그램을 종료합니다. 아직 저장하지 않은 분석 결과는 사라집니다.\n환경설정과 API 키는 유지됩니다. 설치 취소·실패 시 기존 프로그램을 직접 다시 실행하세요.",
                "ScreenWatch AI 업데이트",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            UpdateStatus("설치파일 다운로드 중");
            using(var downloadTimeout=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)){
                downloadTimeout.CancelAfter(TimeSpan.FromMinutes(10));
                installer=await updater.DownloadAsync(release,downloadTimeout.Token,percent=>{UpdateStatus("다운로드 "+percent+"%");Send("status",updateStatus);});
            }
            operation.Token.ThrowIfCancellationRequested();
            if(closing||IsDisposed)return;
            SavePlacement();store.Save();
            using var setup=Process.Start(new ProcessStartInfo(installer){UseShellExecute=true,Arguments="/SCREENWATCHUPDATE=1 /NORESTART"});
            if(setup==null)throw new InvalidOperationException("설치 프로그램 실행 실패");
            launched=true;closing=true;Close();
        }catch(OperationCanceledException){
            if(!closing){UpdateStatus(operation.IsCancellationRequested?"업데이트 취소":"업데이트 시간 초과 · 기존 버전 유지");if(manual&&!operation.IsCancellationRequested)ShowUpdateFailure(updateStatus);}
        }catch(Exception e){
            if(!closing){
                UpdateStatus(UpdateClient.ErrorDetail(e)+" · 기존 버전 유지");
                if(manual)ShowUpdateFailure(updateStatus);
            }
        }finally{
            if(!launched&&installer!=null){try{Directory.Delete(Path.GetDirectoryName(installer)!,true);}catch{}}
            checkingUpdate=false;
            if(manual){pending=null;active=false;Send("busy",false);}
        }
    }
    void ShowUpdateFailure(string message)
    {
        using var dialog=new Form{Text="업데이트 실패",ClientSize=new Size(470,195),StartPosition=FormStartPosition.CenterScreen,
            MaximizeBox=false,MinimizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.Dpi};
        var panel=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Padding=new Padding(12)};
        panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var detail=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=message+"\r\n공식 GitHub 릴리스에서 설치파일 및 SHA-256 파일을 확인할 수 있습니다."};
        var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill};
        var close=new Button{Text="닫기",DialogResult=DialogResult.Cancel,AutoSize=true};
        var download=new Button{Text="GitHub 다운로드",DialogResult=DialogResult.OK,AutoSize=true};
        buttons.Controls.Add(close);buttons.Controls.Add(download);panel.Controls.Add(detail);panel.Controls.Add(buttons);dialog.Controls.Add(panel);dialog.CancelButton=close;
        if(dialog.ShowDialog()==DialogResult.OK)Process.Start(new ProcessStartInfo(UpdateClient.ReleasesPage){UseShellExecute=true});
    }
    void SetStartInTray(bool value)
    {
        store.Data.StartInTray=value;store.Save();
        Send("startInTray",value);
        Send("status",value?"다음 실행부터 트레이에서 시작합니다.":"다음 실행부터 창을 표시합니다.");
    }
    void SavePlacement()
    {
        if(!placementReady)return;
        store.Data.WindowX=anchor.X;store.Data.WindowY=anchor.Y;
        try{store.Save();}catch{Send("status","창 위치 저장 실패 · 저장 경로를 확인하세요.");}
    }
    void SetWindowLock(bool value)
    {
        store.Data.PositionLocked=value;SavePlacement();
        Send("windowPrefs",new{positionLocked=value,opacityPercent=store.Data.OpacityPercent});
        Send("status",value?"창 위치 고정됨":"창 위치 고정 해제");
    }
    void SetWindowOpacity(int value)
    {
        store.Data.OpacityPercent=Math.Clamp(value,40,100);
        Opacity=store.Data.OpacityPercent/100.0;
        store.Save();
        Send("windowPrefs",new{positionLocked=store.Data.PositionLocked,opacityPercent=store.Data.OpacityPercent});
    }
    void Restore(){internalPlacement=true;try{Show();WindowState=FormWindowState.Normal;}finally{internalPlacement=false;}ResizeView(viewMode,false);Activate();}
    void ResizeView(string mode,bool remember=true)
    {
        if(mode is not ("mini" or "expanded" or "manage"))return;
        viewMode=mode;
        var desired=mode switch{"mini"=>new Size(520,86),"expanded"=>new Size(570,590),_=>new Size(720,660)};
        var target=placementReady?anchor:Location;
        var screen=Screen.AllScreens.FirstOrDefault(s=>s.WorkingArea.Contains(target))??Screen.PrimaryScreen??Screen.FromControl(this);
        var area=screen.WorkingArea;float dpi=DeviceDpi/96f;
        internalPlacement=true;
        try{
            if(!area.Contains(target)){target=new Point(area.Left,area.Top);anchor=target;}
            var available=new Size(Math.Max(300,area.Width-(Width-ClientSize.Width)),Math.Max(60,area.Height-(Height-ClientSize.Height)));
            ClientSize=new Size(Math.Min(available.Width,(int)(desired.Width*dpi)),Math.Min(available.Height,(int)(desired.Height*dpi)));
            Location=WindowPreferences.ClampPosition(target,Size,area);
        }finally{internalPlacement=false;}
        if(remember&&mode!="manage"){store.Data.LastView=mode;SavePlacement();}
    }
    async Task Initialize()
    {
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Store.Root,"WebView2"));
        if(closing||IsDisposed)return;
        await web.EnsureCoreWebView2Async(env);
        if(closing||IsDisposed)return;
        var core=web.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping("screenwatch.local",Path.Combine(AppContext.BaseDirectory,"Web"),CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
        core.NavigationStarting+=(_,e)=>{if(e.Uri!="https://screenwatch.local/index.html")e.Cancel=true;};
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        core.WebMessageReceived+=async (_,e)=>{
            if(e.Source!="https://screenwatch.local/index.html")return;
            await Safe(async ()=>{
                using var message=JsonDocument.Parse(e.WebMessageAsJson);
                if(Str(message.RootElement,"action")=="registerDropped"){
                    EnsureIdle();
                    // Paths are obtained from native File objects supplied by the user's drop, never arbitrary JS strings.
                    var paths=e.AdditionalObjects.OfType<CoreWebView2File>().Select(f=>f.Path).ToArray();
                    RegisterTemplates(paths);
                }else await Dispatch(e.WebMessageAsJson);
            });
        };
        core.NavigationCompleted+=(_,e)=>{
            if(e.IsSuccess||closing||IsDisposed)return;
            MessageBox.Show("프로그램 화면 로딩 실패: "+e.WebErrorStatus);
            closing=true;Close();
        };
        core.Navigate("https://screenwatch.local/index.html");
    }
    bool SetHotkey(string value)
    {
        var parts=value.Split('+');var key=parts[^1];if(key.Length==1&&char.IsAsciiDigit(key[0]))key="D"+key;if(!Enum.TryParse<Keys>(key,true,out var k))return false;
        bool valid=((int)k>=(int)Keys.A&&(int)k<=(int)Keys.Z)||((int)k>=(int)Keys.D0&&(int)k<=(int)Keys.D9)||((int)k>=(int)Keys.F1&&(int)k<=(int)Keys.F11);
        if(!valid)return false;
        uint mods=0x4000;
        foreach(var p in parts[..^1]){uint m=p switch{"Ctrl"=>2u,"Alt"=>1u,"Shift"=>4u,_=>0u};if(m==0)return false;mods|=m;}
        if((mods&3)==0&&!((int)k>=(int)Keys.F1&&(int)k<=(int)Keys.F12))return false;
        if(registered)UnregisterHotKey(Handle,HOTKEY);
        registered=RegisterHotKey(Handle,HOTKEY,mods,(uint)k);return registered;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos { public IntPtr Hwnd, HwndInsertAfter; public int X,Y,Cx,Cy; public uint Flags; }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x0112 && (m.WParam.ToInt64() & 0xFFF0)==0xF010 && store?.Data.PositionLocked==true)return;
        if(m.Msg==0x0046&&placementReady&&!internalPlacement&&store?.Data.PositionLocked==true&&WindowState==FormWindowState.Normal&&m.LParam!=IntPtr.Zero){
            var pos=Marshal.PtrToStructure<WindowPos>(m.LParam);pos.Flags|=0x0002; // SWP_NOMOVE
            Marshal.StructureToPtr(pos,m.LParam,false);
        }
if(m.Msg==WM_HOTKEY&&m.WParam.ToInt32()==HOTKEY){RequestCapture();return;}base.WndProc(ref m);}
    async Task Safe(Func<Task> action){try{await action();}catch(OperationCanceledException){Send("status","취소되었습니다.");}catch(Exception e){if(closing||IsDisposed)return;Send("error",e.Message);if(!Visible)tray.ShowBalloonTip(2000,"ScreenWatch AI","작업 중 오류가 발생했습니다. 트레이에서 창을 열어 확인하세요.",ToolTipIcon.Warning);}}
    void Send(string type,object? data=null){if(!closing&&!IsDisposed&&!Disposing&&web.CoreWebView2!=null)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{type,data},json));}
    void CancelPending(){if(pending!=null&&!pending.IsCancellationRequested){analysisCancelledManually=true;pending.Cancel();Send("status","작업 중지 요청 · 정리 중");}}
    void State()=>Send("state",new{settings=store.Data,chatGptKeyRegistered=store.HasExternalKey("chatgpt"),claudeKeyRegistered=store.HasExternalKey("claude"),version=UpdateClient.CurrentVersion.ToString(),updateStatus,keyRegistered=store.HasKey,registered,geminiStatus,lawKeyRegistered=store.HasLawKey,korDocAvailable=KorDocClient.Available});
    void Preview()=>Send("images",images.Select((b,i)=>new{index=i,width=b.Width,height=b.Height,png=CaptureService.Png(b)}).ToArray());
    void AddImage(Bitmap b,bool replace=false){if(replace){foreach(var old in images)old.Dispose();images.Clear();}if(images.Count>=8){b.Dispose();throw new InvalidOperationException("최대 8개 이미지까지 분석할 수 있습니다.");}images.Add(b);Preview();Send("captured");}
    void EnsureIdle(){if(active)throw new InvalidOperationException("분석 또는 캡처가 진행 중입니다.");}
    async Task CaptureRegion()
    {
        EnsureIdle();bool showAfter=Visible;active=true;capturingRegion=true;Send("busy",true);Hide();
        try{await Task.Delay(300);if(closing||IsDisposed)return;var r=SystemInformation.VirtualScreen;using var b=CaptureService.Capture(r);using var overlay=new RegionOverlay(b,r,store.Data.AutoAnalysis);
            if(overlay.ShowDialog()==DialogResult.OK&&overlay.Result is Bitmap result){
                if(closing||IsDisposed){result.Dispose();return;}
                AddImage(result,true);showAfter=true;
            }
        }finally{active=false;capturingRegion=false;if(!closing&&!IsDisposed){if(showAfter)Restore();Send("busy",false);}}
    }
    async Task CaptureScroll()
    {
        EnsureIdle();if(!uiReady)return;
        bool showAfter=Visible;active=true;capturingRegion=true;Send("busy",true);Hide();
        List<Bitmap>? frames=null;
        try{
            await Task.Delay(300);if(closing||IsDisposed)return;
            var bounds=SystemInformation.VirtualScreen;
            using var screen=CaptureService.Capture(bounds);
            Rectangle area;Bitmap initial;
            using(var overlay=new RegionOverlay(screen,bounds,store.Data.AutoAnalysis)){
                if(overlay.ShowDialog()!=DialogResult.OK||overlay.Result is not Bitmap selected)return;
                initial=selected;area=overlay.SelectedScreenArea;
            }
            if(closing||IsDisposed){initial.Dispose();return;}
            using var panel=new ScrollCapturePanel(area,initial);
            var finished=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            panel.FormClosed+=(_,_)=>{frames=panel.TakeFrames();finished.TrySetResult(true);};
            panel.Show();await finished.Task;
            if(closing||IsDisposed||frames==null||frames.Count==0)return;
            // The modeless strip may be disposed by Close, so ownership is transferred before disposal.
            Bitmap? merged=await Task.Run(()=>ScrollStitcher.TryMerge(frames));
            if(closing||IsDisposed){merged?.Dispose();return;}
            foreach(var b in images)b.Dispose();images.Clear();
            if(merged!=null){images.Add(merged);}
            else{images.AddRange(frames);frames.Clear();}
            Preview();Send("captured");showAfter=true;
            Send("status",merged!=null?"스크롤 이미지 병합 완료":"겹침 확인 불가 · 개별 이미지로 유지");
        }finally{
            if(frames!=null)foreach(var b in frames)b.Dispose();
            active=false;capturingRegion=false;if(!closing&&!IsDisposed){if(showAfter)Restore();Send("busy",false);}
        }
    }
    async Task CaptureMonitor()
    {
        EnsureIdle();using var dlg=new Form{Text="모니터 선택",Width=400,Height=250,StartPosition=FormStartPosition.CenterParent};
        var screens=Screen.AllScreens;var list=new ListBox{Dock=DockStyle.Fill};list.Items.AddRange(screens.Select((s,i)=>(object)$"모니터 {i+1} · {s.Bounds.Width} × {s.Bounds.Height}").ToArray());
        list.SelectedIndex=0;var ok=new Button{Text="캡처",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK};dlg.Controls.Add(list);dlg.Controls.Add(ok);
        if(dlg.ShowDialog(this)!=DialogResult.OK)return;
        active=true;Hide();try{await Task.Delay(300);AddImage(CaptureService.Capture(screens[list.SelectedIndex].Bounds),true);}finally{active=false;Restore();}
    }
    async Task CaptureWindow()
    {
        EnsureIdle();
        var candidates=WindowCapture.List().Where(w=>w.Handle!=Handle).ToArray();
        if(candidates.Length==0)throw new InvalidOperationException("캡처할 프로그램 창이 없습니다.");
        using var dlg=new Form{Text="프로그램 창 선택",Width=660,Height=420,StartPosition=FormStartPosition.CenterParent};
        var list=new ListBox{Dock=DockStyle.Fill};list.Items.AddRange(candidates.Select(w=>(object)w.Title).ToArray());list.SelectedIndex=0;
        var ok=new Button{Text="선택 창 캡처",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK};dlg.Controls.Add(list);dlg.Controls.Add(ok);
        if(dlg.ShowDialog(this)!=DialogResult.OK)return;
        var chosen=candidates[list.SelectedIndex];lastWindow=chosen;await CaptureSpecificWindow(chosen);
    }
    async Task CaptureSpecificWindow(WindowCapture.Window chosen)
    {
        active=true;Send("busy",true);
        try{var capture=Task.Run(()=>WindowCapture.Take(chosen));try{AddImage(await capture.WaitAsync(TimeSpan.FromSeconds(10)),true);}catch(TimeoutException){_=capture.ContinueWith(t=>{if(t.Status==TaskStatus.RanToCompletion)t.Result.Dispose();else _=t.Exception;},TaskScheduler.Default);throw new InvalidOperationException("선택 창이 응답하지 않습니다. 영역 캡처를 이용하세요.");}}
        finally{active=false;Send("busy",false);}
    }
    static string Str(JsonElement p,string key)=>p.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    TemplateItem? Template(string id)=>store.Data.Templates.FirstOrDefault(t=>t.Id==id);
    async Task Dispatch(string message)
    {
        using var doc=JsonDocument.Parse(message);var p=doc.RootElement;string action=Str(p,"action");
        if(action=="ready"){
            State();var initial=store.Data.LastView=="expanded"?"expanded":"mini";ResizeView(initial,false);Send("startupView",initial);
            if(!uiReady){
                uiReady=true;
                // The user may have opened the tray or pressed a hotkey during startup.
                if(openWhenReady)Restore();
                if(!registered)tray.ShowBalloonTip(3500,"ScreenWatch AI","전역 단축키 등록 실패. 트레이에서 영역 캡처를 실행하거나 환경설정에서 변경하세요.",ToolTipIcon.Warning);
                if(captureWhenReady){captureWhenReady=false;BeginInvoke(new Action(RequestCapture));}
                if(store.Data.CheckUpdatesOnStart)_=CheckUpdates(false);
            }
            return;
        }
        if(action=="autoUpdate"){SetAutoUpdate(p.GetProperty("enabled").GetBoolean());return;}
        if(action=="updateCheck"){await CheckUpdates(true);return;}
        if(action=="releasePage"){Process.Start(new ProcessStartInfo(UpdateClient.ReleasesPage){UseShellExecute=true});return;}
        if(action=="startInTray"){SetStartInTray(p.GetProperty("enabled").GetBoolean());return;}
        if(action=="windowLock"){SetWindowLock(p.GetProperty("locked").GetBoolean());return;}
        if(action=="opacity"){SetWindowOpacity(p.GetProperty("percent").GetInt32());return;}
        if(action=="opacityWheel"){var delta=p.GetProperty("direction").GetInt32();SetWindowOpacity(store.Data.OpacityPercent+Math.Sign(delta)*5);return;}
        if(action=="lastTask"){var v=Str(p,"task");if(AnalysisGuides.IsTask(v)){store.Data.LastTask=v;store.Save();}return;}
        if(action=="lastTemplate"){var v=Str(p,"id");if(v==""||Template(v)!=null){store.Data.LastTemplateId=v;store.Save();}return;}
        if(action=="view"){ResizeView(Str(p,"mode"));return;}
        if(action=="hide"){SavePlacement();Hide();return;}
        if(action=="cancel"){CancelPending();return;}
        EnsureIdle();
        switch(action)
        {
            case "capture":await CaptureRegion();break;
            case "scrollCapture":await CaptureScroll();break;
            case "monitor":await CaptureMonitor();break;
            case "window":await CaptureWindow();break;
            case "again":if(lastWindow==null)await CaptureWindow();else await CaptureSpecificWindow(lastWindow);break;
            case "attach":
                using(var d=new OpenFileDialog{Filter="이미지|*.png;*.jpg;*.jpeg;*.bmp",Multiselect=true})
                    if(d.ShowDialog(this)==DialogResult.OK)foreach(var path in d.FileNames)AddImage(CaptureService.Load(path));
                break;
            case "paste":
                if(Clipboard.ContainsImage()){using var img=Clipboard.GetImage();if(img!=null)AddImage(new Bitmap(img));}else Send("error","클립보드에 이미지가 없습니다.");break;
            case "clearImages":foreach(var b in images)b.Dispose();images.Clear();Preview();break;
            case "removeImage":
                {int i=p.GetProperty("index").GetInt32();if(i>=0&&i<images.Count){images[i].Dispose();images.RemoveAt(i);Preview();}break;}
            case "mask":
                {int i=p.GetProperty("index").GetInt32();if(i<0||i>=images.Count)break;var b=images[i];
                int X(string n,int max)=>Math.Clamp((int)Math.Round(p.GetProperty(n).GetDouble()*max),0,max);
                var r=Rectangle.FromLTRB(X("x1",b.Width),X("y1",b.Height),X("x2",b.Width),X("y2",b.Height));
                if(r.Width>0&&r.Height>0){using var g=Graphics.FromImage(b);g.FillRectangle(Brushes.Black,r);Preview();}break;}
            case "models":
                active=true;Send("busy",true);pending=new();
                try{var list=await ai.Models(pending.Token,x=>Send("models",x));Send("status",$"설치 모델 {list.Length}개 · 이미지 가능 {list.Count(x=>x.Allowed)}개");}finally{pending.Dispose();pending=null;active=false;Send("busy",false);}break;
            case "lawSaveKey":store.SaveLawKey(Str(p,"oc"));Send("lawKey",true);Send("status","법제처 OC 암호화 저장 완료");break;
            case "lawDeleteKey":store.DeleteLawKey();Send("lawKey",false);break;
            case "lawSearch":await SearchLaw(Str(p,"query"));break;
            case "lawOpen":{var mst=Str(p,"mst");if(!System.Text.RegularExpressions.Regex.IsMatch(mst,@"^\d{1,12}$"))throw new InvalidOperationException("법령 식별값 오류");Process.Start(new ProcessStartInfo("https://www.law.go.kr/LSW/lsInfoP.do?lsiSeq="+mst){UseShellExecute=true});break;}
            case "lawHelp":Process.Start(new ProcessStartInfo("https://open.law.go.kr/"){UseShellExecute=true});break;
            case "kordocCheck":Send("korDocAvailable",KorDocClient.Available);Send("status",KorDocClient.Available?"KorDoc 설치 확인":"KorDoc 미설치 · install-kordoc.bat 실행 필요");break;
            case "saveHwpx":await SaveHwpx(Str(p,"text"));break;
            case "saveGuide":{
                var taskName=Str(p,"task");var value=Str(p,"guide");
                if(!AnalysisGuides.IsTask(taskName))throw new InvalidOperationException("지원하지 않는 분석 방식입니다.");
                if(value.Length>4000)throw new InvalidOperationException("분석 지침은 4,000자 이내로 입력하세요.");
                store.Data.TaskGuides??=AnalysisGuides.Defaults();
                store.Data.TaskGuides[taskName]=value;
                if(taskName=="정리")store.Data.Guide=value;
                store.Save();Send("status","분석 지침 저장 완료");break;
            }
            case "savePreferences":
            case "saveSettings":
                {var hotkey=Str(p,"hotkey");var old=store.Data.Hotkey;if(action=="saveSettings"&&hotkey!=old){if(!SetHotkey(hotkey)){SetHotkey(old);throw new InvalidOperationException("단축키 등록 실패. 기존 설정을 유지합니다.");}store.Data.Hotkey=hotkey;}
                string provider=Str(p,"provider");if(!AnalysisRouter.ValidMode(provider))throw new InvalidOperationException("지원하지 않는 제공자");
                var geminiModel=Str(p,"geminiModel");GeminiClient.RequireModel(geminiModel);
                if(store.Data.GeminiModel!=geminiModel)geminiStatus="모델 변경 · 연결 테스트 필요";
                store.Data.GeminiModel=geminiModel;store.Data.Provider=provider;store.Data.RoutingVersion=1;store.Data.Model=Str(p,"model");store.Data.Selection=Str(p,"selection")=="manual"?"manual":"recommend";store.Data.Topmost=p.GetProperty("topmost").GetBoolean();store.Data.AutoAnalysis=p.TryGetProperty("autoAnalysis",out var auto)&&auto.GetBoolean();TopMost=store.Data.Topmost;store.Save();if(action=="saveSettings")State();Send("status","환경설정 저장 완료");break;}
            case "saveAiOptions":
                {var chatModel=Str(p,"chatGptModel");var claudeModel=Str(p,"claudeModel");
                if(!ExternalVisionClient.ValidModel(chatModel)||!ExternalVisionClient.ValidModel(claudeModel))throw new InvalidOperationException("AI 모델 ID를 확인하세요.");
                bool Paid(string name)=>p.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.True;
                bool cloud=Paid("autoCloudFree");
                if(cloud&&!store.Data.AutoCloudFree&&MessageBox.Show(this,"이 설정은 개인정보·업무상 비밀이 없는 외부 전송 허용 자료에만 사용하세요. 자동 캡처가 확인창 없이 Gemini 무료 API에 전송될 수 있습니다. 유료 호출은 하지 않습니다. 허용하시겠습니까?","자동 캡처 외부 전송 허용",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)cloud=false;
                store.Data.AutoCloudFree=cloud;store.Data.GeminiPaid=Paid("geminiPaid");store.Data.ChatGptPaid=Paid("chatGptPaid");store.Data.ClaudePaid=Paid("claudePaid");
                store.Data.ChatGptModel=chatModel;store.Data.ClaudeModel=claudeModel;
                store.Data.AnalysisTimeoutSeconds=AnalysisRouter.NormalizeTimeout(p.GetProperty("timeout").GetInt32());
                store.Save();State();Send("status","AI 비용 및 자동 분석 설정 저장 완료");break;}
            case "saveExternalKey":store.SaveExternalKey(Str(p,"provider"),Str(p,"key"));State();Send("status","API 키 암호화 저장 완료");break;
            case "deleteExternalKey":store.DeleteExternalKey(Str(p,"provider"));State();Send("status","API 키 삭제 완료");break;
            case "saveKey":store.SaveKey(Str(p,"key"));geminiStatus="키 등록됨 · 무료 조건 확인 필요";Send("keyRegistered",true);Send("geminiStatus",geminiStatus);Send("status","Gemini API 키 암호화 저장 완료 · 무료 조건을 확인하세요.");break;
            case "deleteKey":store.DeleteKey();geminiStatus="키 미등록";Send("keyRegistered",false);Send("geminiStatus",geminiStatus);break;
            case "geminiTest":await TestGemini(Str(p,"geminiModel"));break;
            case "chatgptPage":Process.Start(new ProcessStartInfo("https://chatgpt.com/"){UseShellExecute=true});break;
            case "claudePage":Process.Start(new ProcessStartInfo("https://claude.ai/"){UseShellExecute=true});break;
            case "billingPage":Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey"){UseShellExecute=true});break;
            case "cloudHelp":Process.Start(new ProcessStartInfo("https://cloud.google.com/sdk/docs/install"){UseShellExecute=true});break;
            case "keyPage":Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey"){UseShellExecute=true});break;
            case "register":
                using(var d=new OpenFileDialog{Filter="서식|*.hwpx;*.xlsx;*.xlsm;*.docx;*.hwp;*.xls;*.pdf",Multiselect=true})
                    if(d.ShowDialog(this)==DialogResult.OK)RegisterTemplates(d.FileNames);
                break;
            case "saveDirectTemplate":
                {var id=Str(p,"id");var existing=Template(id);
                if(id.Length>0&&(existing==null||!existing.IsDirect))throw new InvalidOperationException("수정할 직접 입력 서식이 없습니다.");
                var item=DirectTemplateService.Create(existing?.Id??Guid.NewGuid().ToString("N"),Str(p,"name"),Str(p,"keywords"),Str(p,"guide"),Str(p,"text"));
                if(existing==null)store.Data.Templates.Add(item);
                else store.Data.Templates[store.Data.Templates.IndexOf(existing)]=item;
                store.Save();State();Send("directTemplateSaved",new{id=item.Id});Send("status","직접 입력 서식 저장 완료");break;}
            case "removeTemplate":store.Data.Templates.RemoveAll(t=>t.Id==Str(p,"id"));if(Template(store.Data.LastTemplateId)==null)store.Data.LastTemplateId="";store.Save();State();break;
            case "templateKeywords":
                {var t=Template(Str(p,"id"));if(t!=null){store.Data.Templates[store.Data.Templates.IndexOf(t)]=t with{Keywords=Str(p,"keywords")};store.Save();State();}break;}
            case "fields":
                {var t=Template(Str(p,"id"));Send("fields",t==null?Array.Empty<string>():TemplateService.Scan(t));break;}
            case "clearHistory":store.Data.History.Clear();store.Save();State();break;
            case "copy":{var s=Str(p,"text");if(s.Length>0)Clipboard.SetText(s);Send("status","복사 완료");break;}
            case "analyze":await Analyze(p);break;
            case "save":
                {var text=Str(p,"text");if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("저장할 결과가 없습니다.");
                using var d=new SaveFileDialog{Filter="텍스트|*.txt|Word 문서|*.docx",AddExtension=true,OverwritePrompt=true,FileName="ScreenWatch_결과"};
                if(d.ShowDialog(this)!=DialogResult.OK)break;if(File.Exists(d.FileName))throw new InvalidOperationException("새 파일명을 지정하세요.");
                var suffix=Path.GetExtension(d.FileName).ToLowerInvariant();if(suffix==".docx")TemplateService.NewDocx(d.FileName,text);else if(suffix==".txt")File.WriteAllText(d.FileName,text,new System.Text.UTF8Encoding(true));else throw new InvalidOperationException("TXT 또는 DOCX를 선택하세요.");Send("status","저장 완료");break;}
            case "fill":
                {var t=Template(Str(p,"id"))??throw new InvalidOperationException("서식을 선택하세요.");var fields=p.GetProperty("values").Deserialize<Dictionary<string,string>>()??new();if(t.IsDirect)throw new InvalidOperationException("직접 입력 서식은 결과 복사 또는 파일 저장을 이용하세요.");var ext=Path.GetExtension(t.Path);
                using var d=new SaveFileDialog{Filter=$"서식 파일|*{ext}",DefaultExt=ext,FileName=t.Name+"_작성",OverwritePrompt=true};
                if(d.ShowDialog(this)==DialogResult.OK){TemplateService.Fill(t,d.FileName,fields);Send("status","서식 저장 완료");}break;}
        }
    }
    void RegisterTemplates(string[] paths)
    {
        if(paths.Length==0){Send("error","등록할 로컬 서식 파일이 없습니다. 찾아보기를 이용하세요.");return;}
        var result=TemplateRegistration.Add(store.Data.Templates,paths);
        if(result.Added>0)store.Save();
        State();Send("templateRegistration",new{result.Added,result.Duplicate,result.Invalid});
        Send("status",$"서식 등록 {result.Added}개 · 중복 {result.Duplicate}개 · 미지원/오류 {result.Invalid}개");
    }
    async Task SearchLaw(string query)
    {
        if(string.IsNullOrWhiteSpace(query)||query.Length>100)throw new InvalidOperationException("공개 법령명만 100자 이내로 검색하세요.");
        var key=store.LoadLawKey();
        if(key.Length==0)throw new InvalidOperationException("법제처 OC를 먼저 등록하세요.");
        if(MessageBox.Show(this,"입력한 공개 법령명만 법제처로 전송합니다. 개인정보나 업무 비밀이 포함되지 않았습니까?","법령 검색",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        active=true;pending=new();Send("busy",true);Send("status","법제처 법령 목록 조회 중");
        try{
            var result=await LawSearchClient.Search(key,query,pending.Token);
            Send("lawResults",result);Send("status",$"법령 검색 결과 {result.Length}건 (최대 20건)");
        }finally{pending.Dispose();pending=null;active=false;Send("busy",false);}
    }
    async Task SaveHwpx(string text)
    {
        if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("저장할 결과가 없습니다.");
        if(!KorDocClient.Available)throw new InvalidOperationException("KorDoc 미설치 · install-kordoc.bat 실행 후 연결 확인하세요.");
        using var d=new SaveFileDialog{Filter="한글 문서|*.hwpx",DefaultExt="hwpx",AddExtension=true,FileName="ScreenWatch_결과.hwpx",OverwritePrompt=true};
        if(d.ShowDialog(this)!=DialogResult.OK)return;
        if(File.Exists(d.FileName)||!Path.GetExtension(d.FileName).Equals(".hwpx",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("새 HWPX 파일명을 지정하세요.");
        active=true;pending=new();Send("busy",true);Send("status","KorDoc · 로컬 HWPX 문서 생성 및 검증 중");
        try{await KorDocClient.Generate(text,d.FileName,pending.Token);Send("status","HWPX 저장 완료 · 한글에서 결과를 확인하세요.");}
        finally{pending.Dispose();pending=null;active=false;Send("busy",false);}
    }
    async Task TestGemini(string model)
    {
        active=true;pending=new();Send("busy",true);
        try{
            geminiStatus="API 키 소유 프로젝트 및 결제 미연결 확인 중...";Send("geminiStatus",geminiStatus);
            var result=await gemini.Test(store.LoadKey(),model,pending.Token);
            geminiStatus=result.Status+" ("+result.Model+")";Send("geminiStatus",geminiStatus);Send("status","Gemini 연결 확인 완료 · 실제 생성 요청 없음");
        }catch(OperationCanceledException){geminiStatus="검증 취소 · 호출 미확인";Send("geminiStatus",geminiStatus);throw;}
        catch(Exception e){geminiStatus=e is GeminiClient.Blocked?e.Message:"Gemini 무료 조건 확인 실패";Send("geminiStatus",geminiStatus);Send("status",geminiStatus);}
        finally{pending.Dispose();pending=null;active=false;Send("busy",false);}
    }
    sealed record TemplateChoice(string Id,string Title)
    {
        public override string ToString()=>Title;
    }
    // Returns null on cancellation; empty id is the explicitly selected basic report.
    string? ConfirmTemplate(TemplateRecommendation.Catalog catalog,TemplateRecommendation.Suggestion suggestion,CancellationToken ct)
    {
        var recommended=catalog.Candidates.FirstOrDefault(c=>c.Id==suggestion.Id);
        using var dialog=new Form{Text="AI 서식 추천 · 최종 확인",StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(490,285),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.Dpi};
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(14)};
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,70));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title=new Label{Text=recommended==null?"AI 추천 없음 · 직접 선택":"AI 추천: "+recommended.Name,AutoSize=true,MaximumSize=new Size(450,0),Font=new Font(SystemFonts.MessageBoxFont,FontStyle.Bold)};
        var reason=new TextBox{Text=suggestion.Reason,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill};
        var hint=new Label{Text="사용할 서식을 선택한 뒤 확인하세요. 원본은 수정하지 않습니다.",AutoSize=true,MaximumSize=new Size(450,0)};
        var list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};
        list.Items.Add(new TemplateChoice("","기본 보고서 (서식 적용 안 함)"));
        foreach(var c in catalog.Candidates)list.Items.Add(new TemplateChoice(c.Id,c.Name+" · "+c.Kind+(c.Id==suggestion.Id?" (AI 추천)":"")));
        list.SelectedIndex=0;
        for(int i=1;i<list.Items.Count;i++)if(((TemplateChoice)list.Items[i]!).Id==suggestion.Id){list.SelectedIndex=i;break;}
        var fields=new Label{AutoSize=true,MaximumSize=new Size(450,0)};
        void RefreshFields(){
            var id=(list.SelectedItem as TemplateChoice)?.Id??"";
            var item=catalog.Candidates.FirstOrDefault(c=>c.Id==id);
            fields.Text=item==null?"기본 보고서로 작성합니다.":$"입력 항목 {item.Fields.Length}개: "+string.Join(", ",item.Fields.Take(6))+(item.Fields.Length>6?" 외":"");
            if(catalog.Excluded>0)fields.Text+=$"\n추천 제외: {catalog.Excluded}개 (등록 전용/입력 항목 없음/변경 또는 읽기 실패)";
        }
        list.SelectedIndexChanged+=(_,_)=>RefreshFields();RefreshFields();
        var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,WrapContents=false};
        var ok=new Button{Text="선택 서식 확인",AutoSize=true,DialogResult=DialogResult.OK};
        var cancel=new Button{Text="취소",AutoSize=true,DialogResult=DialogResult.Cancel};
        buttons.Controls.Add(ok);buttons.Controls.Add(cancel);
        layout.Controls.Add(title);layout.Controls.Add(reason);layout.Controls.Add(hint);layout.Controls.Add(list);layout.Controls.Add(fields);layout.Controls.Add(buttons);
        dialog.Controls.Add(layout);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
        using var timer=new System.Windows.Forms.Timer{Interval=200};
        timer.Tick+=(_,_)=>{if(ct.IsCancellationRequested){dialog.DialogResult=DialogResult.Cancel;dialog.Close();}};
        timer.Start();
        return dialog.ShowDialog(this)==DialogResult.OK?(list.SelectedItem as TemplateChoice)?.Id??"":null;
    }
    async Task<string?> RecommendTemplate(string task,string guide,string[] png,CancellationToken ct,bool automatic,string preferred)
    {
        Send("status","등록 서식의 입력 항목 확인 중");
        var catalog=await Task.Run(()=>TemplateRecommendation.Collect(store.Data.Templates.ToArray()),ct);
        ct.ThrowIfCancellationRequested();
        if(catalog.Candidates.Length==0){
            if(store.Data.Templates.Count==0||automatic)return "";
            return ConfirmTemplate(catalog,new("","자동 입력 가능한 등록 서식이 없습니다. 기본 보고서로 작성하거나 취소할 수 있습니다."),ct);
        }
        TemplateRecommendation.Suggestion recommendation;
        try{
            // Never send the catalog or identifiers of other registered templates to an external AI.
            Send("status","Ollama · 캡처 내용과 등록 서식 비교 중");
            var chosen=await ai.ResolveModel(store.Data.Model,ct);
            var raw=await ai.Analyze("ollama",chosen,TemplateRecommendation.Prompt(catalog.Candidates,task,guide),png,ct);
            recommendation=TemplateRecommendation.Parse(raw,catalog.Candidates);
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){recommendation=new("","로컬 이미지 AI로 추천할 수 없습니다. 사용자가 서식을 직접 선택할 수 있습니다.");}
        ct.ThrowIfCancellationRequested();
        if(automatic){
            var choice=TemplateRecommendation.AutomaticChoice(catalog,recommendation,preferred);
            Send("status",choice.Length>0?"추천/기존 서식 자동 적용":"일치하는 서식 없음 · 기본 보고서");
            return choice;
        }
        return ConfirmTemplate(catalog,recommendation,ct);
    }
    async Task Analyze(JsonElement p)
    {
        if(images.Count==0)throw new InvalidOperationException("이미지를 먼저 캡처하거나 첨부하세요.");
        var provider=store.Data.Provider;
        bool automatic=p.TryGetProperty("automatic",out var auto)&&auto.ValueKind==JsonValueKind.True;
        if(automatic&&!store.Data.AutoAnalysis)return;
        var model=store.Data.Model;var task=Str(p,"task");
        if(!AnalysisGuides.IsTask(task))task="정리";
        // Resolve from the stored per-task setting, not a shared UI prompt.
        var guide=store.Data.GuideFor(task);
        var clock=Stopwatch.StartNew();string stage="capture";
        void Stage(string code,string label){stage=code;AnalysisDiagnostics.Write(Store.Root,stage,"start",clock.ElapsedMilliseconds);Send("status",label);}
        void Failure(string reason){Send("analysisFailure",reason+" · "+clock.Elapsed.TotalSeconds.ToString("0")+"초 · 캡처 및 이전 결과 유지");Send("status",reason);}
        active=true;analysisCancelledManually=false;pending=new();pending.CancelAfter(TimeSpan.FromSeconds(store.Data.AnalysisTimeoutSeconds));Send("busy",true);
        try{
            var ct=pending.Token;var gemModel=store.Data.GeminiModel;
            Stage("capture","캡처 이미지 준비 중");
            var png=await Task.Run(()=>images.Select(im=>{ct.ThrowIfCancellationRequested();return CaptureService.Png(im);}).ToArray(),ct);
            ct.ThrowIfCancellationRequested();
            string id=Str(p,"id");
            bool recommended=store.Data.Selection=="recommend";
            // Local recommendation and extraction are one image request on the default route.
            bool localOnly=automatic?AnalysisRouter.AutomaticMode(provider,store.Data.AutoCloudFree)=="ollama":provider=="ollama";
            async Task<(string Text,string Model)> Local(string request,CancellationToken token){
                var chosen=await ai.ResolveModel(model,token);
                Send("status","Ollama · "+chosen+" 분석 중");
                try{return(await ai.Analyze("ollama",chosen,request,png,token),chosen);}
                catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
                catch{
                    token.ThrowIfCancellationRequested();
                    AnalysisDiagnostics.Write(Store.Root,"analysis","retry",clock.ElapsedMilliseconds);
                    var alternate=await ai.ResolveModel("",token,chosen);
                    Send("status","Ollama · 대체 로컬 모델 "+alternate+" 분석 중");
                    return(await ai.Analyze("ollama",alternate,request,png,token),alternate);
                }
            }
            AnalysisRouter.Result? combinedResult=null;
            DirectTemplateService.Parsed? combinedValues=null;
            if(recommended&&localOnly){
                Stage("catalog","등록 서식의 입력 항목 확인 중");
                var catalog=await Task.Run(()=>TemplateRecommendation.Collect(store.Data.Templates.ToArray()),ct);
                if(catalog.Candidates.Length>0){
                    var guides=store.Data.Templates.Where(t=>t.IsDirect&&catalog.Candidates.Any(c=>c.Id==t.Id))
                        .ToDictionary(t=>t.Id,t=>t.DirectGuide??"");
                    Stage("analysis","Ollama · 서식 추천 및 항목 동시 분석 중");
                    (string Text,string Model) answer;
                    try{answer=await Local(TemplateRecommendation.CombinedPrompt(catalog.Candidates,task,guide,guides),ct);}
                    catch(OperationCanceledException){throw;}
                    catch{
                        // A failed combined prompt may still allow a simpler basic extraction.
                        AnalysisDiagnostics.Write(Store.Root,"analysis","retry",clock.ElapsedMilliseconds);
                        answer=await Local(AnalysisGuides.BuildPrompt(guide,[]),ct);
                        combinedResult=new(answer.Text,"ollama",answer.Model,"통합 분석 실패 · 기본 보고서 대체");
                    }
                    var combined=TemplateRecommendation.ParseCombined(answer.Text,catalog.Candidates);
                    var choice=combinedResult!=null?"":automatic?combined.Suggestion.Id:ConfirmTemplate(catalog,combined.Suggestion,ct);
                    if(choice==null){ct.ThrowIfCancellationRequested();Failure("서식 선택 취소");return;}
                    id=choice;
                    if(id==combined.Suggestion.Id&&id.Length>0&&combined.Fields.Values.Values.Any(v=>!string.IsNullOrWhiteSpace(v))){
                        combinedResult=new(answer.Text,"ollama",answer.Model,"");
                        combinedValues=combined.Fields;
                    }else if(id.Length==0&&!string.IsNullOrWhiteSpace(combined.Report))
                        combinedResult=new(combined.Report,"ollama",answer.Model,"");
                    // A manual override or malformed envelope may require one additional local call.
                }else id="";
            }else if(recommended){
                Stage("catalog","등록 서식 추천 중");
                var choice=await RecommendTemplate(task,guide,png,ct,automatic,id);
                if(choice==null){ct.ThrowIfCancellationRequested();Send("status","서식 선택 취소 · 분석하지 않았습니다.");return;}
                ct.ThrowIfCancellationRequested();id=choice;
            }
            if(automatic&&!recommended&&id.Length>0){
                var selected=Template(id);
                if(selected==null||TemplateRecommendation.Collect([selected]).Candidates.Length==0){id="";Send("status","지정 서식 사용 불가 · 기본 보고서");}
            }
            var t=Template(id);
            if(id.Length>0&&t==null)throw new InvalidOperationException("선택한 서식을 다시 등록하세요.");
            string[] fields=t==null?[]:TemplateService.Scan(t);
            if(recommended&&t!=null&&((!t.IsDirect&&Store.HashFile(t.Path)!=t.Hash)||fields.Length==0))
                throw new InvalidOperationException("선택한 서식이 변경되었거나 입력 항목이 없습니다. 다시 등록하세요.");
            if(recommended||automatic){
                store.Data.LastTemplateId=id;store.Save();
                Send("templateConfirmed",new{id,fields});
            }
            if(t?.IsDirect==true&&fields.Length==0)throw new InvalidOperationException("직접 입력 서식에 입력 항목이 없습니다.");
            if(t?.IsDirect==true&&!string.IsNullOrWhiteSpace(t.DirectGuide))guide+="\n[선택 서식의 분석 지침]\n"+t.DirectGuide;
            var prompt=AnalysisGuides.BuildPrompt(guide,fields);
            bool Paid(string name)=>name switch{"gemini"=>store.Data.GeminiPaid,"chatgpt"=>store.Data.ChatGptPaid,"claude"=>store.Data.ClaudePaid,_=>false};
            bool Consent(string name,bool paid){
                var message=AnalysisRouter.Label(name)+"로 캡처 화면 및 분석 지침·서식 항목명을 전송합니다.\n"+
                    (paid?"이 요청에는 API 사용료가 발생할 수 있습니다. 중지하더라도 이미 이용한 비용은 청구될 수 있습니다.\n":"무료 조건 확인 후에만 호출합니다.\n")+
                    "개인정보·업무상 비밀이 없고 외부 전송이 허용된 자료입니까?\n아니오: 로컬 Ollama로 분석합니다.";
                return MessageBox.Show(this,message,paid?"유료 API 호출 및 외부 전송 승인":"외부 전송 확인",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
            }
            async Task<(string Text,string Model)> Remote(string name,bool paid,CancellationToken token){
                token.ThrowIfCancellationRequested();
                if(name=="gemini"){
                    string key=store.LoadKey();
                    if(string.IsNullOrWhiteSpace(key))throw new GeminiClient.Blocked("API 키 미등록");
                    string answer=await gemini.Analyze(key,gemModel,prompt,png,token,paid);
                    geminiStatus=paid?"유료 허용 요청 완료":"무료 조건 확인 후 분석 성공";
                    Send("geminiStatus",geminiStatus);
                    return(answer,gemModel);
                }
                var externalModel=name=="chatgpt"?store.Data.ChatGptModel:store.Data.ClaudeModel;
                return(await externalAi.Analyze(name,store.LoadExternalKey(name),externalModel,prompt,png,paid,token),externalModel);
            }
            Stage("analysis","AI 분석 중");
            var routed=combinedResult??await AnalysisRouter.RunConfigured(provider,automatic,store.Data.AutoCloudFree,Paid,Consent,Remote,
                token=>Local(prompt,token),message=>Send("status",message),ct);
            ct.ThrowIfCancellationRequested();
            if(routed.Fallback.Length>0&&routed.Fallback.StartsWith("Gemini:")){geminiStatus=routed.Fallback.Split(" → ")[0];Send("geminiStatus",geminiStatus);}
            Stage("format","분석 결과와 서식 항목 확인 중");
            bool review=false;
            if(t?.IsDirect==true){
                var parts=DirectTemplateService.Parts(t.DirectText!);
                var parsed=combinedValues??DirectTemplateService.Parse(routed.Text,fields);
                review=parsed.NeedsReview;
                var output=DirectTemplateService.Render(parts,parsed.Values);
                Send("result",new{text=output,templateId=t.Id,fields,values=parsed.Values,directParts=parts,needsReview=parsed.NeedsReview,rawReview=review&&combinedValues==null?routed.Text:"",provider=routed.Provider,model=routed.Model,fallback=routed.Fallback});
            }else{
                var parsed=fields.Length>0?(combinedValues??DirectTemplateService.Parse(routed.Text,fields)):null;
                review=parsed?.NeedsReview??false;
                var output=parsed==null?IncomeAssetReport.Format(routed.Text):string.Join(Environment.NewLine,fields.Select(f=>f+": "+(string.IsNullOrWhiteSpace(parsed.Values[f])?"[확인 필요]":parsed.Values[f])));
                if(string.IsNullOrWhiteSpace(output))throw new InvalidOperationException("빈 결과");
                Send("result",new{text=output,templateId=t?.Id,fields,values=parsed?.Values,needsReview=review,rawReview=review&&combinedValues==null?routed.Text:"",provider=routed.Provider,model=routed.Model,fallback=routed.Fallback});
            }
            AnalysisDiagnostics.Write(Store.Root,"done",review?"review":"ok",clock.ElapsedMilliseconds);
            store.Log(task,routed.Provider,t?.Id);State();
        }catch(OperationCanceledException) when(pending.IsCancellationRequested){
            AnalysisDiagnostics.Write(Store.Root,stage,analysisCancelledManually?"cancelled":"timeout",clock.ElapsedMilliseconds);
            Failure(analysisCancelledManually?"분석 중지 완료":"분석 제한 시간 초과 ("+(stage switch{"capture"=>"이미지 준비","catalog"=>"서식 추천","format"=>"결과 변환",_=>"AI 분석"})+")");
        }catch(Exception e){
            AnalysisDiagnostics.Write(Store.Root,stage,"failed",clock.ElapsedMilliseconds);
            Failure(stage switch{
                "capture"=>"캡처 이미지 준비 실패",
                "catalog"=>"등록 서식 확인 실패 · 서식 파일 및 입력 항목 확인",
                "format"=>"결과 서식 변환 실패",
                _=>e is HttpRequestException?"AI 연결 실패 · Ollama 실행 및 연결 확인":"AI 분석 실패 · 모델 설치, 응답 또는 연결 상태 확인"
            });
        }finally{pending.Dispose();pending=null;active=false;Send("busy",false);}
    }
    protected override void Dispose(bool disposing){if(disposing&&!IsDisposed){closing=true;if(registered&&IsHandleCreated)UnregisterHotKey(Handle,HOTKEY);registered=false;pending?.Cancel();placementTimer.Dispose();foreach(var b in images)b.Dispose();tray.Dispose();ai.Dispose();gemini.Dispose();externalAi.Dispose();updateLifetime.Cancel();updater.Dispose();updateLifetime.Dispose();}base.Dispose(disposing);}
}
