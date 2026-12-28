namespace ScreenWatchAI;
internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, "Local\\ScreenWatchAI", out bool first);
        if (!first) { MessageBox.Show("ScreenWatch AI가 이미 실행 중입니다."); return; }
        Application.Run(new MainForm());
    }
}
