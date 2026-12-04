using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal static class WindowReveal {
    internal static void Prepare(Form form,bool slide) {
        var tween=new MotionTween();
        form.Load+=(s,e)=>{if(form.TopLevel) form.Opacity=0;};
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
internal sealed class PaintLayout : TableLayoutPanel {
    internal PaintLayout() {DoubleBuffered=true;ResizeRedraw=true;}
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
    readonly Stopwatch elapsed=new Stopwatch();
    Action<float> render;
    float from,to;
    int duration;

    public MotionTween() { clock.Tick+=(s,e)=>Advance(); }
    internal static bool Reduced;
    internal static bool Enabled {
        get {
            if(Reduced) return false;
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
    readonly CaptionTip fullCaption=new CaptionTip();
    float tint;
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
