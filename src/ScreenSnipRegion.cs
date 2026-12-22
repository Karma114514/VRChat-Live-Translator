// Region capture adapted from ScreenSnip, copyright (c) 2019 1polygon.
// See THIRD-PARTY-NOTICES.txt for the upstream revision and MIT license.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class ScreenSnipRegion : Form {
    const long MaxDesktopPixels=32000000;
    readonly Bitmap screenshot;
    readonly string instructions;
    readonly Timer expiry=new Timer { Interval=30000 };
    readonly Timer keepCursorFree=new Timer { Interval=60 };
    readonly MotionTween reveal=new MotionTween();
    Point? start;
    Rectangle selection;
    int shade=132;

    public Rectangle Selection { get; private set; }
    public ScreenSnipRegion(Rectangle desktop,Bitmap screenshot,string instructions) {
        this.screenshot=screenshot;
        this.instructions=instructions;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;
        TopMost=true;
        KeyPreview=true;
        Cursor=Cursors.Cross;
        Bounds=desktop;
        expiry.Tick+=(s,e)=>Close();
        keepCursorFree.Tick+=(s,e)=>ReleaseCursorIfForeground();
        Shown+=(s,e)=>{
            expiry.Start();
            reveal.Run(0,1,120,amount=>{shade=92+(int)(40*amount);Invalidate();});
        };
        Deactivate+=(s,e)=>{if(Visible&&DialogResult!=DialogResult.OK) Close();};
    }
    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        SetForegroundWindow(Handle);
        ReleaseCursorIfForeground();
        keepCursorFree.Start();
    }
    protected override void OnActivated(EventArgs e) {
        base.OnActivated(e);
        ReleaseCursorIfForeground();
    }
    void ReleaseCursorIfForeground() {
        // Some fullscreen apps leave a ClipCursor rectangle active after losing focus.
        // Release it only while this temporary window owns the foreground.
        if(Visible&&IsHandleCreated&&GetForegroundWindow()==Handle&&
            IsCursorRestricted(Cursor.Clip,SystemInformation.VirtualScreen)) ClipCursor(IntPtr.Zero);
    }
    internal static bool IsCursorRestricted(Rectangle clip,Rectangle desktop) {
        return !clip.IsEmpty&&!clip.Contains(desktop);
    }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ClipCursor(IntPtr rectangle);
    internal static Rectangle GetCaptureBounds() {
        var desktop=SystemInformation.VirtualScreen;
        return (long)desktop.Width*desktop.Height<=MaxDesktopPixels?desktop:Screen.FromPoint(Cursor.Position).Bounds;
    }
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    internal static Bitmap CaptureAfterHide(Rectangle desktop,System.Threading.CancellationToken token) {
        int hr=DwmFlush();
        if(hr<0)System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        token.ThrowIfCancellationRequested();
        return CaptureDesktop(desktop);
    }
    internal static Bitmap CaptureDesktop(Rectangle desktop) {
        var image=new Bitmap(desktop.Width,desktop.Height,PixelFormat.Format24bppRgb);
        try {
            using(var graphics=Graphics.FromImage(image))
                graphics.CopyFromScreen(desktop.Location,Point.Empty,desktop.Size,CopyPixelOperation.SourceCopy);
            return image;
        } catch {image.Dispose();throw;}
    }
    internal static Rectangle DragRegion(Point first,Point second,Size bounds) {
        int x=Math.Min(first.X,second.X),y=Math.Min(first.Y,second.Y);
        int width=Math.Max(first.X,second.X)-x,height=Math.Max(first.Y,second.Y)-y;
        return Rectangle.Intersect(new Rectangle(x,y,width,height),new Rectangle(Point.Empty,bounds));
    }
    internal static byte[] EncodeRegion(Bitmap image,Rectangle region) {
        if(region.Width<8||region.Height<8||(long)region.Width*region.Height>8388608)
            throw new ArgumentOutOfRangeException("region");
        using(var crop=image.Clone(region,PixelFormat.Format24bppRgb)) return VrCaptureInput.Freeze(crop);
    }
    protected override bool ProcessCmdKey(ref Message message,Keys keyData) {
        if(keyData==Keys.Escape||keyData==Keys.F8) {Close();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Right) {Close();return;}
        if(e.Button!=MouseButtons.Left) return;
        start=e.Location;
        selection=Rectangle.Empty;
        Capture=true;
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(start.HasValue) {
            var previous=selection;
            selection=DragRegion(start.Value,e.Location,screenshot.Size);
            if(previous.IsEmpty||selection.IsEmpty) Invalidate();
            else Invalidate(Rectangle.Inflate(Rectangle.Union(previous,selection),3,3));
        }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if(e.Button!=MouseButtons.Left||!start.HasValue) return;
        var region=DragRegion(start.Value,e.Location,screenshot.Size);
        start=null;
        Capture=false;
        if(region.Width<8||region.Height<8) {selection=Rectangle.Empty;Invalidate();return;}
        Selection=region;
        DialogResult=DialogResult.OK;
        Close();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!start.HasValue||Capture) return;
        start=null;
        selection=Rectangle.Empty;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e) {
        var graphics=e.Graphics;
        graphics.DrawImageUnscaled(screenshot,0,0);
        using(var dim=new SolidBrush(Color.FromArgb(shade,12,18,29)))
        using(var exterior=new Region(new Rectangle(Point.Empty,screenshot.Size))) {
            exterior.Exclude(selection);
            graphics.FillRegion(dim,exterior);
        }
        if(!selection.IsEmpty) {
            using(var pen=new Pen(Color.FromArgb(135,222,245),2))
                graphics.DrawRectangle(pen,selection.X+1,selection.Y+1,selection.Width-2,selection.Height-2);
        } else {
            var center=Screen.FromPoint(Cursor.Position).Bounds;
            var size=TextRenderer.MeasureText(instructions,Font);
            var tip=new Rectangle(center.Left-Left+(center.Width-size.Width-36)/2,center.Top-Top+24,size.Width+36,38);
            using(var brush=new SolidBrush(Style.Background)) graphics.FillRectangle(brush,tip);
            TextRenderer.DrawText(graphics,instructions,Font,tip,Style.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {keepCursorFree.Dispose();expiry.Dispose();reveal.Dispose();}
        base.Dispose(disposing);
    }
}
}
