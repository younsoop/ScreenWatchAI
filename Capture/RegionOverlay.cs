using System.Drawing.Imaging;
namespace ScreenWatchAI.Capture;
public sealed class RegionOverlay : Form
{
    readonly Bitmap screen;
    Rectangle selection;
    Point start;
    bool dragging;
    readonly Panel actions = new() { Height = 48, Width = 360, BackColor = Color.White };
    public Bitmap? Result {get;private set;}
    public Rectangle SelectedScreenArea=>new(Left+selection.Left,Top+selection.Top,selection.Width,selection.Height);
    public RegionOverlay(Bitmap screen, Rectangle bounds,bool autoAccept=false)
    {
        this.screen=screen; FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual;
        Bounds=bounds; TopMost=true; ShowInTaskbar=false; DoubleBuffered=true; KeyPreview=true; Cursor=Cursors.Cross;
        actions.Visible=false; Controls.Add(actions);
        Add("이 영역 사용", 0, Accept); Add("다시 지정",120,()=>{selection=Rectangle.Empty;actions.Hide();Invalidate();}); Add("취소",240,()=>Close());
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape) Close(); else if(e.KeyCode==Keys.Enter) Accept();};
        MouseDown+=(_,e)=>{if(e.Button!=MouseButtons.Left)return;start=e.Location;dragging=true;actions.Hide();Capture=true;};
        MouseMove+=(_,e)=>{if(!dragging)return;selection=Rectangle.Intersect(ClientRectangle,Rectangle.FromLTRB(Math.Min(start.X,e.X),Math.Min(start.Y,e.Y),Math.Max(start.X,e.X),Math.Max(start.Y,e.Y)));Invalidate();};
        MouseUp+=(_,e)=>{if(!dragging)return;dragging=false;Capture=false;
            selection=Rectangle.Intersect(ClientRectangle,Rectangle.FromLTRB(Math.Min(start.X,e.X),Math.Min(start.Y,e.Y),Math.Max(start.X,e.X),Math.Max(start.Y,e.Y)));
            if(selection.Width<10||selection.Height<10){Invalidate();return;}
            if(autoAccept){Accept();return;}
            actions.Location=new Point(Math.Clamp(selection.Left,0,Math.Max(0,Width-actions.Width)),Math.Clamp(selection.Bottom+6,0,Math.Max(0,Height-actions.Height)));actions.Show();};
    }
    void Add(string label,int x,Action action){var b=new Button{Text=label,Left=x+3,Top=5,Width=114,Height=38};b.Click+=(_,_)=>action();actions.Controls.Add(b);}
    void Accept(){if(selection.Width<10||selection.Height<10)return;Result=screen.Clone(selection,PixelFormat.Format32bppArgb);DialogResult=DialogResult.OK;Close();}
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(screen,0,0);
        using var dark=new SolidBrush(Color.FromArgb(145,0,0,0));e.Graphics.FillRectangle(dark,ClientRectangle);
        if(selection.Width>0&&selection.Height>0){e.Graphics.DrawImage(screen,selection,selection,GraphicsUnit.Pixel);using var pen=new Pen(Color.DodgerBlue,3);e.Graphics.DrawRectangle(pen,selection);e.Graphics.DrawString($"{selection.Width} × {selection.Height}",Font,Brushes.White,selection.Left+4,Math.Max(0,selection.Top-18));}
        base.OnPaint(e);
    }
}
