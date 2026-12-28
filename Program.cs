namespace ScreenWatchAI;
internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, "Local\\ScreenWatchAI", out bool first);
        if (!first) { MessageBox.Show("ScreenWatch AI가 이미 실행 중입니다. 작업 표시줄 알림 영역의 아이콘으로 열 수 있습니다."); return; }
        // Do not pass a Form to Application.Run: it would automatically show it.
        // Keep a message loop with no visible main window until the tray or hotkey requests one.
        using var context = new ApplicationContext();
        using var form = new MainForm();
        form.FormClosed += (_,_) => context.ExitThread();
        _ = form.Handle;
        form.BeginInvoke(new Action(async () => await form.StartAsync()));
        using var shutdownRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ScreenWatchAI.InstallShutdown");
        using var shutdownTimer=new System.Windows.Forms.Timer{Interval=300};
        shutdownTimer.Tick+=(_,_)=>{if(shutdownRequest.WaitOne(0))form.RequestInstallerShutdown();};
        shutdownTimer.Start();
        Application.Run(context);
        shutdownTimer.Stop();
    }
}
