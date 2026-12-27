using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal static class WindowReveal {
    internal static void Prepare(Form form,bool slide) {
        if(form is PairWindow) {WorkspaceLaunchMotion.Prepare(form);return;}
        var tween=new MotionTween();
        form.Load+=(s,e)=>{if(form.TopLevel) form.Opacity=MotionTween.Enabled?0:1;};
        form.Shown+=(s,e)=>{
            if(!form.TopLevel||form.IsDisposed) return;
            form.PerformLayout();
            form.Invalidate(true);
            form.Update();
            var final=form.Location;
            int distance=slide?Math.Max(1,8*form.DeviceDpi/96):0;
            tween.Run(0,1,slide?250:180,value=>{
                if(form.IsDisposed) return;
                if(distance!=0) form.Location=new Point(final.X,final.Y+(int)Math.Round(distance*(1-value)));
                form.Opacity=value;
            });
        };
        form.Disposed+=(s,e)=>tween.Dispose();
    }
}

internal static class WorkspaceLaunchMotion {
    internal static Rectangle Centered(Rectangle work,Size size) {
        return new Rectangle(work.X+(work.Width-size.Width)/2,work.Y+(work.Height-size.Height)/2,size.Width,size.Height);
    }
    internal static Rectangle Frame(Rectangle target,float progress) {
        if(progress>=1) return target;
        float remaining=1-progress;
        float zoom=1-.78f*remaining*remaining*remaining;
        int width=Math.Max(1,(int)Math.Round(target.Width*zoom));
        int height=Math.Max(1,(int)Math.Round(target.Height*zoom));
        return Centered(target,new Size(width,height));
    }
    internal static void Prepare(Form owner) {
        System.Threading.Timer motion=null;
        int pending=0;
        LaunchSurface surface=null;
        bool animate=false;
        Rectangle target=Rectangle.Empty;
        Action finish=()=>{
            if(motion!=null) {motion.Dispose();motion=null;}
            if(!owner.IsDisposed&&!owner.Disposing) owner.Opacity=1;
            if(surface!=null) {surface.Dispose();surface=null;}
        };
        owner.Load+=(s,e)=>{
            if(!owner.TopLevel) return;
            var screen=Screen.PrimaryScreen;
            if(screen==null) return;
            var work=screen.WorkingArea;
            var size=new Size(Math.Min(owner.Width,Math.Max(owner.MinimumSize.Width,work.Width)),
                Math.Min(owner.Height,Math.Max(owner.MinimumSize.Height,work.Height)));
            owner.StartPosition=FormStartPosition.Manual;
            var bounds=Centered(screen.Bounds,size);
            bounds.X=Math.Max(work.Left,Math.Min(bounds.X,work.Right-bounds.Width));
            bounds.Y=Math.Max(work.Top,Math.Min(bounds.Y,work.Bottom-bounds.Height));
            owner.Bounds=bounds;
            animate=MotionTween.Enabled;
            if(animate) owner.Opacity=0;
        };
        owner.Shown+=(s,e)=>owner.BeginInvoke(new Action(()=>{
            if(!animate||owner.IsDisposed) return;
            if(owner.WindowState!=FormWindowState.Normal) {finish();return;}
            target=owner.Bounds;
            Bitmap snapshot=null;
            try {
                snapshot=new Bitmap(target.Width,target.Height);
                owner.DrawToBitmap(snapshot,new Rectangle(Point.Empty,snapshot.Size));
                surface=new LaunchSurface(snapshot);
                surface.Present(Frame(target,0));
                surface.Show(owner);
                var time=Stopwatch.StartNew();
                motion=new System.Threading.Timer(_=>{
                    if(System.Threading.Interlocked.Exchange(ref pending,1)!=0)return;
                    try {owner.BeginInvoke(new Action(()=>{
                        System.Threading.Interlocked.Exchange(ref pending,0);
                        if(surface==null)return;
                        float value=(float)(time.Elapsed.TotalMilliseconds/310);
                        if(value>=1||owner.WindowState!=FormWindowState.Normal||owner.Bounds!=target) {finish();return;}
                        try {surface.Present(Frame(target,value));}
                        catch(ExternalException) {finish();}
                    }));}
                    catch(InvalidOperationException) {System.Threading.Interlocked.Exchange(ref pending,0);}
                },null,0,8);
            } catch(ExternalException) {finish();}
            catch(InvalidOperationException) {finish();}
            catch(ArgumentException) {finish();}
            catch(OutOfMemoryException) {finish();}
            finally {if(snapshot!=null) snapshot.Dispose();}
        }));
        owner.FormClosed+=(s,e)=>finish();
        owner.Disposed+=(s,e)=>finish();
    }
    sealed class LaunchSurface : Form {
        [StructLayout(LayoutKind.Sequential)] struct NativePoint {
            internal int X,Y;
            internal NativePoint(int x,int y) {X=x;Y=y;}
        }
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,
            IntPtr src,int fromX,int fromY,int fromW,int fromH,uint operation);
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,
            ref NativePoint position,ref NativePoint size,IntPtr source,ref NativePoint from,int color,IntPtr blend,int mode);
        IntPtr source,destination,sourceBitmap,workBitmap,oldSource,oldDestination;
        readonly Size snapshotSize;
        Rectangle painted;
        internal LaunchSurface(Bitmap snapshot) {
            snapshotSize=snapshot.Size;
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;
            try {
                source=CreateCompatibleDC(IntPtr.Zero);
                destination=CreateCompatibleDC(IntPtr.Zero);
                sourceBitmap=snapshot.GetHbitmap();
                using(var target=new Bitmap(snapshot.Width,snapshot.Height)) workBitmap=target.GetHbitmap();
                if(source==IntPtr.Zero||destination==IntPtr.Zero) throw new ExternalException("Could not create launch surface.");
                oldSource=SelectObject(source,sourceBitmap);oldDestination=SelectObject(destination,workBitmap);
                SetStretchBltMode(destination,3);
            } catch {Dispose();throw;}
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {
                var flags=base.CreateParams;
                flags.ExStyle|=0x08000000|0x80000|0x80|0x20;
                return flags;
            }
        }
        internal void Present(Rectangle frame) {
            if(frame==painted)return;
            if(!StretchBlt(destination,0,0,frame.Width,frame.Height,source,0,0,snapshotSize.Width,snapshotSize.Height,0x00CC0020))
                throw new ExternalException("Could not draw launch frame.");
            var position=new NativePoint(frame.X,frame.Y);
            var size=new NativePoint(frame.Width,frame.Height);
            var from=new NativePoint();
            if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref position,ref size,destination,ref from,0,IntPtr.Zero,4))
                throw new ExternalException("Could not present launch frame.");
            painted=frame;
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                if(source!=IntPtr.Zero) {if(oldSource!=IntPtr.Zero) SelectObject(source,oldSource);DeleteDC(source);source=IntPtr.Zero;}
                if(destination!=IntPtr.Zero) {if(oldDestination!=IntPtr.Zero) SelectObject(destination,oldDestination);DeleteDC(destination);destination=IntPtr.Zero;}
                if(sourceBitmap!=IntPtr.Zero) {DeleteObject(sourceBitmap);sourceBitmap=IntPtr.Zero;}
                if(workBitmap!=IntPtr.Zero) {DeleteObject(workBitmap);workBitmap=IntPtr.Zero;}
            }
            base.Dispose(disposing);
        }
    }
}
internal sealed class PaintLayout : TableLayoutPanel {
    internal PaintLayout() {DoubleBuffered=true;ResizeRedraw=true;}
}
internal sealed class EditorSplit : Panel {
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window,IntPtr rectangle,IntPtr region,uint flags);
    const int ClipChildren=0x02000000,Composited=0x02000000;
    const uint PaintChildrenNow=0x0001|0x0004|0x0080|0x0100;
    internal EditorSplit() {ResizeRedraw=true;}
    protected override CreateParams CreateParams {
        get {
            var parameters=base.CreateParams;
            parameters.Style|=ClipChildren;
            parameters.ExStyle|=Composited;
            return parameters;
        }
    }
    internal Rectangle PaneBounds(int side,bool stacked,float share) {
        var size=ClientSize;
        if(stacked) {
            int split=(int)Math.Round(size.Height*share/100);
            return side==0?new Rectangle(0,2,size.Width,Math.Max(0,split-4)):
                new Rectangle(0,split+2,size.Width,Math.Max(0,size.Height-split-2));
        }
        int x=(int)Math.Round(size.Width*share/100);
        return side==0?new Rectangle(0,6,Math.Max(0,x-5),Math.Max(0,size.Height-6)):
            new Rectangle(x+5,6,Math.Max(0,size.Width-x-5),Math.Max(0,size.Height-6));
    }
    internal void Apply(Control first,Control second,bool stacked,float share) {
        var a=PaneBounds(0,stacked,share);
        var b=PaneBounds(1,stacked,share);
        if(first.Bounds==a&&second.Bounds==b)return;
        // Keep the native text boxes live. Let WinForms finish both child layouts
        // before presenting the buffered editor tree, including exposed old bounds.
        SuspendLayout();
        try {
            if(a.IntersectsWith(second.Bounds)) {
                second.Bounds=b;
                first.Bounds=a;
            } else {
                first.Bounds=a;
                second.Bounds=b;
            }
        } finally {
            ResumeLayout(false);
        }
        if(!Visible||!IsHandleCreated||!RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,PaintChildrenNow)) Invalidate(true);
    }
}
internal sealed class TranslationLayout : TableLayoutPanel {
    bool arranging;
    internal TranslationLayout() {DoubleBuffered=true;ResizeRedraw=true;}
    protected override void OnLayout(LayoutEventArgs args) {
        if(arranging||RowStyles.Count!=5) return;
        arranging=true;
        try {
            int remaining=Math.Max(0,ClientSize.Height-Padding.Vertical);
            float weight=0;
            foreach(RowStyle row in RowStyles) {
                if(row.SizeType==SizeType.Absolute) remaining-=(int)row.Height;
                else weight+=row.Height;
            }
            int y=Padding.Top;
            for(int i=0;i<RowStyles.Count;i++) {
                var row=RowStyles[i];
                int height=row.SizeType==SizeType.Absolute?(int)row.Height:
                    weight<=0?0:(int)(Math.Max(0,remaining)*row.Height/weight);
                foreach(Control child in Controls) if(height>0&&GetRow(child)==i) {
                    var margin=child.Margin;
                    child.Bounds=new Rectangle(Padding.Left+margin.Left,y+margin.Top,
                        Math.Max(0,ClientSize.Width-Padding.Horizontal-margin.Horizontal),Math.Max(0,height-margin.Vertical));
                }
                y+=height;
            }
            Invalidate();
        } finally {arranging=false;}
    }
}
internal sealed class MotionTween : IDisposable {
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint size,out int value,uint flags);
    readonly Timer clock=new Timer { Interval=15 };
    System.Threading.Timer postedClock;
    int postedGeneration;
    readonly Stopwatch elapsed=new Stopwatch();
    Action<float> render;
    Func<float,float> easing;
    float from,to;
    int duration;

    public MotionTween() { clock.Tick+=(s,e)=>Advance(); }
    internal static bool Enabled {
        get {
            int value;
            return !SystemParametersInfo(0x1042,0,out value,0)||value!=0; // SPI_GETCLIENTAREAANIMATION
        }
    }
    public void Run(float start,float end,int milliseconds,Action<float> draw,bool? animate=null,Func<float,float> curve=null,Control frameHost=null) {
        Stop();
        if(start==end||!(animate??Enabled)) {draw(end);return;}
        from=start;to=end;duration=milliseconds;render=draw;easing=curve;
        elapsed.Restart();
        draw(start);
        if(frameHost==null||!frameHost.IsHandleCreated) clock.Start();
        else {
            int pending=0,ticket=postedGeneration;
            postedClock=new System.Threading.Timer(_=>{
                if(System.Threading.Volatile.Read(ref postedGeneration)!=ticket||
                    System.Threading.Interlocked.Exchange(ref pending,1)!=0)return;
                try {frameHost.BeginInvoke(new Action(()=>{
                    System.Threading.Interlocked.Exchange(ref pending,0);
                    if(postedGeneration==ticket)Advance();
                }));}
                catch(InvalidOperationException){System.Threading.Interlocked.Exchange(ref pending,0);}
            },null,8,8);
        }
    }
    void Advance() {
        float fraction=(float)Math.Min(1,elapsed.Elapsed.TotalMilliseconds/duration);
        float rest=1-fraction;
        var draw=render;
        if(draw==null) return;
        if(fraction>=1) {
            float final=to;
            Stop();
            draw(final);
        } else draw(from+(to-from)*(easing==null?1-rest*rest*rest:easing(fraction)));
    }
    public void Dispose() {Stop();clock.Dispose();}
    public void Stop() {
        clock.Stop();render=null;
        System.Threading.Interlocked.Increment(ref postedGeneration);
        if(postedClock!=null) {postedClock.Dispose();postedClock=null;}
    }
}

internal class MotionButton : Button {
    readonly MotionTween motion=new MotionTween();
    readonly CaptionTip fullCaption=new CaptionTip();
    float tint;
    internal float HoverLevel {get {return tint;}}
    bool hovered;
    public int CornerRadius { get; set; }
    public MotionButton() {DoubleBuffered=true;ResizeRedraw=true;}

    void Tint(float target,int milliseconds) {
        if(IsDisposed) return;
        motion.Run(tint,target,milliseconds,value=>{tint=value;Invalidate();});
    }
    protected override void OnMouseEnter(EventArgs e) {base.OnMouseEnter(e);hovered=true;Tint(0.55f,135);}
    protected override void OnMouseLeave(EventArgs e) {base.OnMouseLeave(e);hovered=false;Tint(0,145);}
    protected override void OnMouseDown(MouseEventArgs e) {base.OnMouseDown(e);if(e.Button==MouseButtons.Left) Tint(1,75);}
    protected override void OnMouseUp(MouseEventArgs e) {Tint(hovered?0.55f:0,145);base.OnMouseUp(e);}
    protected override void OnEnabledChanged(EventArgs e) {base.OnEnabledChanged(e);if(!Enabled) Tint(0,90);}
    protected override void OnPaint(PaintEventArgs e) {
        if(CornerRadius>0&&Width>2&&Height>2) {
            PaintRounded(e.Graphics);
            return;
        }
        base.OnPaint(e);
        if(!Enabled||tint<=0) return;
        using(var glow=new SolidBrush(Color.FromArgb((int)(42*tint),Style.Accent)))
            e.Graphics.FillRectangle(glow,Rectangle.Inflate(ClientRectangle,-1,-1));
    }
    void PaintRounded(Graphics graphics) {
        var canvas=Parent==null?Style.Background:Parent.BackColor;
        var state=graphics.Save();
        using(var background=new SolidBrush(canvas)) graphics.FillRectangle(background,ClientRectangle);
        graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var shape=MotionCard.Rounded(new Rectangle(0,0,Width-1,Height-1),CornerRadius))
        using(var fill=new SolidBrush(BackColor))
        using(var border=new Pen(Focused&&ShowFocusCues?Style.Accent:FlatAppearance.BorderColor)) {
            graphics.FillPath(fill,shape);
            if(Enabled&&tint>0) {
                using(var wash=new SolidBrush(Color.FromArgb((int)(42*tint),Style.Accent))) graphics.FillPath(wash,shape);
            }
            graphics.DrawPath(border,shape);
        }
        graphics.Restore(state);
        var content=Rectangle.FromLTRB(Padding.Left,Padding.Top,Width-Padding.Right,Height-Padding.Bottom);
        var alignment=TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter;
        bool complete=InterfaceCaption.Draw(graphics,Text,Font,content,Enabled?ForeColor:DesktopTheme.Current.Disabled,alignment);
        fullCaption.Set(this,complete?"":Text);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {motion.Dispose();fullCaption.Dispose();}
        base.Dispose(disposing);
    }
}

internal sealed class MotionCard : Panel {
    readonly MotionTween motion=new MotionTween();
    float accent;
    public MotionCard() {DoubleBuffered=true;ResizeRedraw=true;}
    bool openEdge;
    internal bool OpenEdge {
        get {return openEdge;}
        set {if(value==openEdge) return;openEdge=value;Invalidate();}
    }
    public void Pulse() {
        if(!Visible||!MotionTween.Enabled) return;
        motion.Run(1,0,365,amount=>{accent=amount;Invalidate();});
    }
    public static GraphicsPath Rounded(Rectangle rect,int radius) {
        var path=new GraphicsPath();
        int d=Math.Min(radius*2,Math.Min(rect.Width,rect.Height));
        path.AddArc(rect.Left,rect.Top,d,d,180,90);
        path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);
        path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        if(Width<2||Height<2) return;
        var g=e.Graphics;
        if(OpenEdge) {g.Clear(BackColor);return;}
        var state=g.Save();
        using(var background=new SolidBrush(Parent==null?Style.Background:Parent.BackColor)) g.FillRectangle(background,ClientRectangle);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Rounded(new Rectangle(0,0,Width-1,Height-1),11))
        using(var fill=new SolidBrush(BackColor)) g.FillPath(fill,path);
        g.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(Width<2||Height<2) return;
        var g=e.Graphics;
        if(OpenEdge) {
            using(var rule=new Pen(accent<=0?DesktopTheme.Current.Border:Color.FromArgb(80+(int)(155*accent),Style.Accent)))
                g.DrawLine(rule,0,0,Width-1,0);
            return;
        }
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var outline=Rounded(new Rectangle(0,0,Width-1,Height-1),11))
        using(var edge=new Pen(accent<=0?DesktopTheme.Current.Border:Color.FromArgb(80+(int)(155*accent),Style.Accent)))
            g.DrawPath(edge,outline);
        g.Restore(state);
    }
    protected override void Dispose(bool disposing) {if(disposing) motion.Dispose();base.Dispose(disposing);}
}
}
