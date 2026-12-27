using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
// The normal WinForms controls also serve as the fallback if a remote desktop
// or display driver cannot create a per-pixel-alpha surface.
internal sealed class CaptureTool : PairWindow.IconButton {
    internal readonly string Glyph;
    internal CaptureTool(string icon) : base(icon) {Glyph=icon;}
    internal void InvokeTool() {if(Enabled&&!IsDisposed)OnClick(EventArgs.Empty);}
}

internal sealed class CaptureToolbar : Form {
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader {
        internal int Size,Width,Height;
        internal short Planes,Depth;
        internal int Compression,Bytes,Xppm,Yppm,Colors,Important;
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend {internal byte Op,Flags,Opacity,Alpha;}
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr device,ref BitmapHeader header,uint usage,
        out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr device,IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr device);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr destination,ref Point position,
        ref Size extent,IntPtr source,ref Point from,uint key,ref Blend blend,uint flags);

    readonly Panel strip;
    readonly float scale;
    readonly Action unavailable;
    readonly ToolTip hints=new ToolTip();
    CaptureTool hover,down,selected;
    internal CaptureToolbar(Form owner,Panel strip,float scale,Action unavailable) {
        this.strip=strip;this.scale=scale;this.unavailable=unavailable;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;TopMost=true;Owner=owner;
        Bounds=new Rectangle(owner.PointToScreen(strip.Location),strip.Size);
        Cursor=Cursors.Hand;
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {
        get {
            var p=base.CreateParams;
            // WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW. Zero alpha
            // naturally passes through to the desktop. Never make icons click-through.
            p.ExStyle|=0x80000|0x08000000|0x80;
            return p;
        }
    }
    internal static void PaintTools(Graphics g,Panel strip,float scale,CaptureTool hover,CaptureTool down,CaptureTool selected) {
        var theme=DesktopTheme.Current;
        g.Clear(Color.Transparent);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        foreach(CaptureTool tool in strip.Controls) {
            var state=g.Save();
            var bounds=tool.Bounds;
            float stroke=Math.Max(1,scale);
            g.TranslateTransform(bounds.X+stroke/2,bounds.Y+stroke/2);
            var rect=new Rectangle(0,0,bounds.Width-(int)Math.Ceiling(stroke),bounds.Height-(int)Math.Ceiling(stroke));
            Color ink=tool.Enabled?theme.Text:theme.Disabled;
            using(var outline=MotionCard.Rounded(rect,(int)Math.Round(8*scale)))
            using(var fill=new SolidBrush(tool==hover?theme.Highlight:theme.Panel))
            using(var line=new Pen(tool==selected||tool==down?theme.Accent:theme.Border,stroke)) {
                g.FillPath(fill,outline);
                if(tool==down&&tool==hover)using(var wash=new SolidBrush(Color.FromArgb(44,theme.Accent)))g.FillPath(wash,outline);
                g.DrawPath(line,outline);
            }
            if(tool.TextOnly) {
                using(var font=new Font(tool.Font.FontFamily,tool.Font.SizeInPoints*scale*96/72,tool.Font.Style,GraphicsUnit.Pixel))
                using(var brush=new SolidBrush(ink))
                using(var align=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                    g.DrawString(tool.Text,font,brush,rect,align);
            } else {
                g.TranslateTransform(rect.Width/2f,rect.Height/2f);
                g.ScaleTransform(scale,scale);
                using(var pen=new Pen(ink,1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
                    UiGlyph.Draw(g,pen,tool.Glyph);
            }
            g.Restore(state);
        }
    }
    // Paint only on a state transition. The captured image never has to be copied.
    internal bool Present() {
        if(IsDisposed||strip.IsDisposed)return false;
        var dc=CreateCompatibleDC(IntPtr.Zero);
        if(dc==IntPtr.Zero)return false;
        IntPtr bitmap=IntPtr.Zero,previous=IntPtr.Zero,bits;
        try {
            var header=new BitmapHeader {Size=Marshal.SizeOf(typeof(BitmapHeader)),Width=Width,Height=-Height,Planes=1,Depth=32};
            bitmap=CreateDIBSection(dc,ref header,0,out bits,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero||bits==IntPtr.Zero)return false;
            previous=SelectObject(dc,bitmap);
            if(previous==IntPtr.Zero||previous==new IntPtr(-1))return false;
            using(var surface=new Bitmap(Width,Height,Width*4,PixelFormat.Format32bppPArgb,bits))
            using(var g=Graphics.FromImage(surface)) PaintTools(g,strip,scale,hover,down,selected);
            var position=Location;var extent=Size;var from=Point.Empty;
            var blend=new Blend {Opacity=255,Alpha=1};
            return UpdateLayeredWindow(Handle,IntPtr.Zero,ref position,ref extent,dc,ref from,0,ref blend,2);
        } catch(ExternalException) {return false;}
        finally {
            if(previous!=IntPtr.Zero&&previous!=new IntPtr(-1)) SelectObject(dc,previous);
            DeleteDC(dc);
            if(bitmap!=IntPtr.Zero) DeleteObject(bitmap);
        }
    }
    void RefreshTools() {
        if(!IsDisposed&&!Disposing&&!Present())unavailable();
    }
    CaptureTool Hit(Point point) {
        foreach(CaptureTool tool in strip.Controls)if(tool.Enabled&&tool.Bounds.Contains(point))return tool;
        return null;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        var next=Hit(e.Location);
        if(hover==next)return;
        hover=next;selected=null;
        hints.SetToolTip(this,hover==null?"":hover.AccessibleName);
        RefreshTools();
    }
    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if(hover!=null){hover=null;RefreshTools();}
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left)return;
        selected=null;
        down=hover=Hit(e.Location);
        if(down!=null){Capture=true;RefreshTools();}
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if(e.Button!=MouseButtons.Left)return;
        var invoke=down;
        down=null;Capture=false;hover=Hit(e.Location);
        if(invoke!=null&&invoke==hover)invoke.InvokeTool();
        RefreshTools();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(down!=null&&!Capture){down=null;RefreshTools();}
    }
    internal bool Navigate(Keys key) {
        if(key==Keys.Tab||key==(Keys.Tab|Keys.Shift)) {
            int n=strip.Controls.Count,dir=key==Keys.Tab?1:-1;
            int i=selected==null?(dir==1?-1:0):strip.Controls.IndexOf(selected);
            selected=(CaptureTool)strip.Controls[(n+i+dir)%n];
            RefreshTools();return true;
        }
        if(selected==null||key!=Keys.Enter&&key!=Keys.Space)return false;
        selected.InvokeTool();RefreshTools();return true;
    }
    internal void Notify(CaptureTool tool,string message) {
        if(Visible&&!IsDisposed&&!String.IsNullOrWhiteSpace(message))hints.Show(message,this,tool.Left,tool.Bottom,1700);
    }
    protected override void Dispose(bool disposing) {
        if(disposing)hints.Dispose();
        base.Dispose(disposing);
    }
}
}
