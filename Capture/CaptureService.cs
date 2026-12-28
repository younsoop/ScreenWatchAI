using System.Drawing.Imaging;
namespace ScreenWatchAI.Capture;
public static class CaptureService
{
    public static Bitmap Capture(Rectangle r)
    {
        if(r.Width<1||r.Height<1||(long)r.Width*r.Height>40_000_000)throw new InvalidOperationException("캡처 영역이 너무 크거나 비어 있습니다.");
        var b=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppArgb);
        try {using var g=Graphics.FromImage(b);g.CopyFromScreen(r.Location,Point.Empty,r.Size);return b;}
        catch{b.Dispose();throw;}
    }
    public static string Png(Bitmap b){using var m=new MemoryStream();b.Save(m,ImageFormat.Png);return Convert.ToBase64String(m.ToArray());}
    public static Bitmap Load(string path)
    {
        using var image=Image.FromFile(path);
        if((long)image.Width*image.Height>40_000_000)throw new InvalidOperationException("이미지가 너무 큽니다.");
        return new Bitmap(image);
    }
}
