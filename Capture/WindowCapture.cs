using System.Runtime.InteropServices;
using System.Text;
using System.Drawing.Imaging;
namespace ScreenWatchAI.Capture;
public static class WindowCapture
{
    public record Window(IntPtr Handle,string Title,uint Pid);
    delegate bool EnumProc(IntPtr h,IntPtr l);
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr l);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder s,int max);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    static string Title(IntPtr h){var b=new StringBuilder(1024);GetWindowText(h,b,b.Capacity);return b.ToString();}
    public static Window[] List()
    {
        var found=new List<Window>();EnumWindows((h,_)=>{if(IsWindowVisible(h)&&!IsIconic(h)){var title=Title(h);GetWindowThreadProcessId(h,out var pid);if(title.Length>0&&pid!=(uint)Environment.ProcessId)found.Add(new(h,title,pid));}return true;},IntPtr.Zero);
        return found.ToArray();
    }
    public static Bitmap Take(Window w)
    {
        GetWindowThreadProcessId(w.Handle,out var pid);
        if(!IsWindow(w.Handle)||IsIconic(w.Handle)||pid!=w.Pid||Title(w.Handle)!=w.Title||!GetWindowRect(w.Handle,out var r))throw new InvalidOperationException("대상 창이 변경되었습니다. 다시 지정하세요.");
        int width=r.Right-r.Left,height=r.Bottom-r.Top;
        if(width<1||height<1||(long)width*height>40_000_000)throw new InvalidOperationException("대상 창 크기가 지원 범위를 벗어났습니다.");
        var bmp=new Bitmap(width,height,PixelFormat.Format24bppRgb);
        try{
            using(var g=Graphics.FromImage(bmp)){var dc=g.GetHdc();bool ok;try{ok=PrintWindow(w.Handle,dc,2);}finally{g.ReleaseHdc(dc);}if(!ok)throw new InvalidOperationException("이 프로그램은 창 직접 캡처를 지원하지 않습니다. 영역 캡처를 사용하세요.");}
            bool varied=false;var first=bmp.GetPixel(0,0);for(int y=0;y<height&&!varied;y+=Math.Max(1,height/16))for(int x=0;x<width;x+=Math.Max(1,width/16))if(bmp.GetPixel(x,y).ToArgb()!=first.ToArgb()){varied=true;break;}
            if(!varied)throw new InvalidOperationException("창 캡처가 비어 있습니다. 영역 캡처를 사용하세요.");
            return bmp;
        }catch{bmp.Dispose();throw;}
    }
}
