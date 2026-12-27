using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VrLanguage {
internal class ThemeScrollRail : Control {
    readonly Func<int> getOffset,getRange,getPage;
    readonly Action<int> move,forwardWheel;
    int grab;
    internal ThemeScrollRail(string name,Func<int> offset,Func<int> range,Func<int> page,
        Action<int> move,Action<int> wheel) {
        getOffset=offset;getRange=range;getPage=page;this.move=move;forwardWheel=wheel;
        Dock=DockStyle.Right;Width=15;DoubleBuffered=true;TabStop=false;
        Cursor=Cursors.Hand;AccessibleName=name;AccessibleRole=AccessibleRole.ScrollBar;
    }
    Rectangle Track {get{return new Rectangle(3,4,Math.Max(2,Width-6),Math.Max(1,Height-8));}}
    Rectangle Thumb() {
        var track=Track;
        int range=getRange(),page=getPage();
        if(range<=0||track.Height<8) return Rectangle.Empty;
        int size=Math.Min(track.Height,Math.Max(23,(int)(track.Height*(double)page/Math.Max(1,range+page))));
        int top=track.Top+(int)Math.Round((track.Height-size)*(double)Math.Max(0,Math.Min(range,getOffset()))/range);
        return new Rectangle(track.X,top,track.Width,size);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var thumb=Thumb();
        if(thumb.IsEmpty) return;
        Draw(e.Graphics,Track,thumb,DesktopTheme.Current,Capture);
    }
    internal static void Draw(Graphics graphics,Rectangle track,Rectangle thumb,DesktopTheme theme,bool dragging) {
        if(track.IsEmpty||thumb.IsEmpty) return;
        var state=graphics.Save();
        graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=MotionCard.Rounded(track,track.Width/2+1))
        using(var brush=new SolidBrush(theme.Button)) graphics.FillPath(brush,path);
        using(var path=MotionCard.Rounded(thumb,thumb.Width/2+1))
        using(var brush=new SolidBrush(dragging?theme.Accent:theme.Disabled)) graphics.FillPath(brush,path);
        graphics.Restore(state);
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        var thumb=Thumb();
        if(e.Button!=MouseButtons.Left||thumb.IsEmpty) return;
        grab=thumb.Contains(e.Location)?e.Y-thumb.Top:thumb.Height/2;
        Capture=true;DragTo(e.Y);
    }
    void DragTo(int y) {
        var thumb=Thumb();
        if(thumb.IsEmpty) return;
        var track=Track;
        int travel=track.Height-thumb.Height;
        if(travel>0) {
            double position=(y-track.Top-grab)/(double)travel;
            move((int)Math.Round(Math.Min(1,Math.Max(0,position))*getRange()));
        }
    }
    protected override void OnMouseMove(MouseEventArgs e) {if(Capture) DragTo(e.Y);}
    protected override void OnMouseUp(MouseEventArgs e) {if(e.Button==MouseButtons.Left) Capture=false;}
    protected override void OnMouseCaptureChanged(EventArgs e) {base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnMouseWheel(MouseEventArgs e) {forwardWheel(e.Delta);}
    internal static int WheelPixels(int delta,int page) {
        int lines=SystemInformation.MouseWheelScrollLines;
        return -delta*(lines<0?page:lines*30)/120;
    }
}

internal sealed class ThemeScrollView : Panel {
    readonly Panel viewport=new Panel {Dock=DockStyle.Fill,TabStop=true};
    readonly Control content;
    readonly ThemeScrollRail rail;
    int offset;
    bool layingOut;
    internal event EventHandler ViewportResized;
    internal int Range {get{return Math.Max(0,content.Height-viewport.ClientSize.Height);}}
    internal int Offset {get{return offset;}}
    internal int ViewportWidth {get{return viewport.ClientSize.Width;}}
    internal ThemeScrollView(Control content,string label) {
        this.content=content;
        Dock=DockStyle.Fill;Margin=Padding.Empty;
        rail=new ThemeScrollRail(label,()=>offset,()=>Range,()=>viewport.ClientSize.Height,SetScroll,Wheel);
        Controls.Add(viewport);Controls.Add(rail);
        content.Dock=DockStyle.None;
        content.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        viewport.Controls.Add(content);
        WatchChildren(content,true);
        viewport.SizeChanged+=(s,e)=>{if(ViewportResized!=null) ViewportResized(this,EventArgs.Empty);Reflow();};
        content.SizeChanged+=(s,e)=>Reflow();
        Reflow();
    }
    internal void Reflow() {
        if(layingOut||IsDisposed) return;
        layingOut=true;
        try {
            int width=Math.Max(1,ViewportWidth);
            if(content.MinimumSize.Width!=width||content.MaximumSize.Width!=width) {
                content.MaximumSize=new Size(width,0);
                content.MinimumSize=new Size(width,0);
                content.Width=width;
            }
            SetScroll(offset);
        } finally {layingOut=false;}
    }
    internal void SetScroll(int value) {
        offset=Math.Max(0,Math.Min(Range,value));
        content.Location=new Point(0,-offset);
        rail.Invalidate();
    }
    internal void Reveal(Control control) {
        if(!control.IsHandleCreated||!viewport.IsHandleCreated) return;
        var area=viewport.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
        if(area.Height>viewport.ClientSize.Height&&control.HasChildren)return;
        if(area.Top<0) SetScroll(offset+area.Top);
        else if(area.Bottom>viewport.ClientSize.Height) SetScroll(offset+area.Bottom-viewport.ClientSize.Height);
    }
    void WatchChildren(Control control,bool attach) {
        if(attach) {
            control.Enter+=FocusChild;
            control.ControlAdded+=ChildAdded;
            control.ControlRemoved+=ChildRemoved;
        } else {
            control.Enter-=FocusChild;
            control.ControlAdded-=ChildAdded;
            control.ControlRemoved-=ChildRemoved;
        }
        foreach(Control child in control.Controls) WatchChildren(child,attach);
    }
    void ChildAdded(object sender,ControlEventArgs e) {WatchChildren(e.Control,true);}
    void ChildRemoved(object sender,ControlEventArgs e) {WatchChildren(e.Control,false);}
    void FocusChild(object sender,EventArgs e) {if(sender!=content) Reveal((Control)sender);}
    void Wheel(int delta) {SetScroll(offset+ThemeScrollRail.WheelPixels(delta,viewport.ClientSize.Height));}
    protected override void OnMouseWheel(MouseEventArgs e) {
        var handled=e as HandledMouseEventArgs;
        if(handled!=null&&handled.Handled) return;
        if(Range>0) {Wheel(e.Delta);if(handled!=null) handled.Handled=true;}
        else base.OnMouseWheel(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key) {
        if(Range>0) {
            int page=viewport.ClientSize.Height;
            switch(key) {
                case Keys.PageUp: SetScroll(offset-page);return true;
                case Keys.PageDown: SetScroll(offset+page);return true;
                case Keys.Home: if(viewport.Focused) {SetScroll(0);return true;}break;
                case Keys.End: if(viewport.Focused) {SetScroll(Range);return true;}break;
                case Keys.Up: if(viewport.Focused) {SetScroll(offset-30);return true;}break;
                case Keys.Down: if(viewport.Focused) {SetScroll(offset+30);return true;}break;
            }
        }
        return base.ProcessCmdKey(ref msg,key);
    }
}
}
