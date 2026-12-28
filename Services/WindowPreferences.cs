using System.Drawing;
namespace ScreenWatchAI.Services;
public static class WindowPreferences
{
    public static Point ClampPosition(Point anchor,Size window,Rectangle area)=>
        new(Math.Clamp(anchor.X,area.Left,Math.Max(area.Left,area.Right-window.Width)),
            Math.Clamp(anchor.Y,area.Top,Math.Max(area.Top,area.Bottom-window.Height)));
}
