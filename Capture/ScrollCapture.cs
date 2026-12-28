using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScreenWatchAI.Capture;

// Exact row matches are intentionally conservative. Moving content, sticky headers, animation
// or ambiguous/repeated rows are left as individual frames rather than guessing a seam.
public static class ScrollStitcher
{
    public const int MaxFrames=8;
    public const long MaxPixels=40_000_000;
    public sealed record Match(int Offset,bool Identical);
    static ulong[] Rows(Bitmap bitmap)
    {
        var rect=new Rectangle(0,0,bitmap.Width,bitmap.Height);
        var data=bitmap.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            var rows=new ulong[bitmap.Height];var bytes=new byte[bitmap.Width*4];
            for(int y=0;y<bitmap.Height;y++){
                Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),bytes,0,bytes.Length);
                ulong h=14695981039346656037UL;
                for(int i=0;i<bytes.Length;i+=4){
                    // Ignore alpha (desktop capture alpha can vary).
                    h=unchecked((h^bytes[i])*1099511628211UL);
                    h=unchecked((h^bytes[i+1])*1099511628211UL);
                    h=unchecked((h^bytes[i+2])*1099511628211UL);
                }
                rows[y]=h;
            }
            return rows;
        }finally{bitmap.UnlockBits(data);}
    }
    public static Match FindMatch(ulong[] first,ulong[] next)
    {
        if(first.Length!=next.Length||first.Length==0)return new(-1,false);
        if(first.SequenceEqual(next))return new(0,true);
        int minOverlap=Math.Max(40,first.Length/5);
        int found=-1;
        for(int offset=1;offset<=first.Length-minOverlap;offset++){
            int overlap=first.Length-offset;
            if(first[offset]!=next[0]||first[^1]!=next[overlap-1])continue;
            if(!first.AsSpan(offset,overlap).SequenceEqual(next.AsSpan(0,overlap)))continue;
            // A blank/repeated strip cannot establish a unique overlap.
            if(next.Take(overlap).Distinct().Take(8).Count()<8)continue;
            if(found>=0)return new(-1,false);
            found=offset;
        }
        return new(found,false);
    }
    public static Match Compare(Bitmap first,Bitmap next)=>
        first.Size==next.Size?FindMatch(Rows(first),Rows(next)):new(-1,false);
    public static Bitmap? TryMerge(IReadOnlyList<Bitmap> frames)
    {
        if(frames.Count==0)return null;
        int width=frames[0].Width,height=frames[0].Height;
        var offsets=new List<int>{0};
        long total=height;
        for(int i=1;i<frames.Count;i++){
            var match=Compare(frames[i-1],frames[i]);
            if(match.Identical){offsets.Add(0);continue;}
            if(match.Offset<1)return null;
            offsets.Add(match.Offset);total+=match.Offset;
            if(total>int.MaxValue||total*width>MaxPixels)return null;
        }
        var result=new Bitmap(width,(int)total,PixelFormat.Format32bppArgb);
        try{
            using var g=Graphics.FromImage(result);
            g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImageUnscaled(frames[0],0,0);
            int pos=height;
            for(int i=1;i<frames.Count;i++){
                int extra=offsets[i];if(extra==0)continue;
                g.DrawImage(frames[i],new Rectangle(0,pos,width,extra),new Rectangle(0,height-extra,width,extra),GraphicsUnit.Pixel);
                pos+=extra;
            }
            return result;
        }catch{result.Dispose();throw;}
    }
}

// Modeless control strip: the user can operate the underlying application normally.
public sealed class ScrollCapturePanel : Form
{
    readonly Rectangle area;
    readonly List<Bitmap> frames;
    readonly Label status=new(){AutoSize=false,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    readonly Button add=new(){Text="현재 화면 추가",AutoSize=true};
    readonly Button finish=new(){Text="완료",AutoSize=true};
    readonly Button cancel=new(){Text="취소",AutoSize=true};
    bool capturing,accepted,disposedFrames;
    public ScrollCapturePanel(Rectangle area,Bitmap initial)
    {
        this.area=area;frames=[initial];
        Text="스크롤 캡처";StartPosition=FormStartPosition.Manual;TopMost=true;ShowInTaskbar=false;
        FormBorderStyle=FormBorderStyle.FixedToolWindow;ClientSize=new Size(350,91);KeyPreview=true;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(5)};
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=false};
        buttons.Controls.Add(add);buttons.Controls.Add(finish);buttons.Controls.Add(cancel);layout.Controls.Add(status);layout.Controls.Add(buttons);Controls.Add(layout);
        status.Text="1/8 · 대상 창에서 아래로 스크롤한 후 현재 화면 추가";
        var work=Screen.FromRectangle(area).WorkingArea;
        Location=new Point(Math.Clamp(area.Right+5,work.Left,Math.Max(work.Left,work.Right-Width)),
            Math.Clamp(area.Top,work.Top,Math.Max(work.Top,work.Bottom-Height)));
        // Prefer a position outside the selected region when space permits.
        if(Bounds.IntersectsWith(area)&&area.Left-Width-5>=work.Left)Left=area.Left-Width-5;
        if(Bounds.IntersectsWith(area)&&area.Bottom+Height+5<=work.Bottom)Top=area.Bottom+5;
        if(Bounds.IntersectsWith(area)&&area.Top-Height-5>=work.Top)Top=area.Top-Height-5;
        add.Click+=async(_,_)=>await AddFrame();
        finish.Click+=(_,_)=>{if(!capturing){accepted=true;Close();}};
        cancel.Click+=(_,_)=>{if(!capturing)Close();};
        KeyDown+=(_,e)=>{if(!capturing&&e.KeyCode==Keys.Enter){accepted=true;Close();e.Handled=true;}else if(!capturing&&e.KeyCode==Keys.Escape){Close();e.Handled=true;}};
    }
    async Task AddFrame()
    {
        if(capturing||frames.Count>=ScrollStitcher.MaxFrames)return;
        if((long)area.Width*area.Height*(frames.Count+1)>ScrollStitcher.MaxPixels){status.Text="캡처 용량 한도에 도달했습니다. 완료를 누르세요.";add.Enabled=false;return;}
        capturing=true;add.Enabled=finish.Enabled=cancel.Enabled=false;
        try{
            Hide();await Task.Delay(180);if(IsDisposed)return;
            var frame=CaptureService.Capture(area);
            try{
                if(ScrollStitcher.Compare(frames[^1],frame).Identical)status.Text=$"{frames.Count}/8 · 화면 변화 없음. 아래로 스크롤하세요.";
                else{frames.Add(frame);frame=null!;status.Text=$"{frames.Count}/8 · 필요한 만큼 스크롤 후 추가";}
            }finally{frame?.Dispose();}
        }catch(Exception){status.Text="추가 캡처 실패 · 이미 확보한 화면은 유지됩니다.";}
        finally{
            capturing=false;
            if(!IsDisposed){Show();finish.Enabled=cancel.Enabled=true;add.Enabled=frames.Count<ScrollStitcher.MaxFrames;}
        }
    }
    protected override void OnFormClosing(FormClosingEventArgs e){if(capturing&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;base.OnFormClosing(e);}
    // Ownership moves to caller only on explicit completion.
    public List<Bitmap>? TakeFrames()
    {
        if(!accepted)return null;
        var output=frames.ToList();frames.Clear();return output;
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!disposedFrames){disposedFrames=true;foreach(var b in frames)b.Dispose();frames.Clear();}
        base.Dispose(disposing);
    }
}
