using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class MotionTween : IDisposable {
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint size,out int value,uint flags);
    readonly Timer clock=new Timer { Interval=15 };
    readonly Stopwatch elapsed=new Stopwatch();
    Action<float> render;
    float from,to;
    int duration;

    public MotionTween() { clock.Tick+=(s,e)=>Advance(); }
    internal static bool Enabled {
        get {
            int value;
            return !SystemParametersInfo(0x1042,0,out value,0)||value!=0; // SPI_GETCLIENTAREAANIMATION
        }
    }
    public void Run(float start,float end,int milliseconds,Action<float> draw,bool? animate=null) {
        Stop();
        if(start==end||!(animate??Enabled)) {draw(end);return;}
        from=start;to=end;duration=milliseconds;render=draw;
        elapsed.Restart();
        draw(start);
        clock.Start();
    }
    void Advance() {
        float fraction=(float)Math.Min(1,elapsed.Elapsed.TotalMilliseconds/duration);
        float rest=1-fraction;
        var draw=render;
        if(draw==null) return;
        if(fraction>=1) {clock.Stop();render=null;}
        draw(from+(to-from)*(1-rest*rest*rest));
    }
    public void Dispose() { clock.Dispose();render=null; }
    public void Stop() { clock.Stop();render=null; }
}

internal class MotionButton : Button {
    readonly MotionTween motion=new MotionTween();
    float tint;
    bool hovered;
    public int CornerRadius { get; set; }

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
        TextRenderer.DrawText(graphics,Text,Font,content,Enabled?ForeColor:DesktopTheme.Current.Disabled,alignment|
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing) {if(disposing) motion.Dispose();base.Dispose(disposing);}
}

internal sealed class MotionCard : Panel {
    readonly MotionTween motion=new MotionTween();
    float accent;
    public MotionCard() {DoubleBuffered=true;}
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
