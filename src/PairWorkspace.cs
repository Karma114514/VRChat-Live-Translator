using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly MotionTween resultReveal=new MotionTween();
    SidePanelMotion panels;
    SidePanelMotion sidePanels {get {return panels??(panels=new SidePanelMotion(this));}}
    void PositionSidePanels() {if(panels!=null) panels.Position();}
}

internal sealed class SidePanelMotion : IDisposable {
    readonly Form owner;
    readonly List<PanelState> states=new List<PanelState>();
    bool positioning,disposed;
    sealed class PanelState {
        internal Form Form;
        internal bool Right,Closing,AllowClose;
        internal int Width;
        internal float Exposure;
        internal readonly MotionTween Motion=new MotionTween();
    }
    internal SidePanelMotion(Form owner) {this.owner=owner;}
    internal void Attach(Form form,bool right,int logicalWidth) {
        var state=new PanelState {Form=form,Right=right,Width=logicalWidth*owner.DeviceDpi/96,Exposure=0};
        states.Add(state);
        form.StartPosition=FormStartPosition.Manual;
        form.FormClosing+=(s,e)=>{
            if(disposed||state.AllowClose||e.CloseReason!=CloseReason.UserClosing||!MotionTween.Enabled) return;
            e.Cancel=true;
            if(state.Closing) return;
            state.Closing=true;
            float start=state.Exposure;
            state.Motion.Run(0,1,155,v=>{
                if(form.IsDisposed) return;
                double t=1-Math.Pow(1-v,1.0/3);
                state.Exposure=start*(1-(float)(t*t*t));
                Position();
                if(v>=1) {state.AllowClose=true;form.Close();}
            });
        };
        form.FormClosed+=(s,e)=>{states.Remove(state);state.Motion.Dispose();};
        ReserveSpace();
        Position();
    }
    internal void Reveal(Form form) {
        var state=states.FirstOrDefault(p=>p.Form==form);
        if(state==null) return;
        form.Invalidate(true);
        form.Update();
        state.Motion.Run(0,1,245,v=>{
            if(form.IsDisposed||state.Closing) return;
            state.Exposure=v;Position();
        });
    }
    void ReserveSpace() {
        var area=Screen.FromControl(owner).WorkingArea;
        int left=states.Where(p=>!p.Right).Sum(p=>p.Width),right=states.Where(p=>p.Right).Sum(p=>p.Width);
        if(owner.WindowState==FormWindowState.Minimized) owner.WindowState=FormWindowState.Normal;
        if(owner.WindowState==FormWindowState.Maximized) owner.WindowState=FormWindowState.Normal;
        int minimum=owner.MinimumSize.Width;
        int allowance=Math.Max(0,area.Width-minimum);
        if(left+right>allowance) {
            double scale=allowance/(double)(left+right);
            foreach(var state in states) state.Width=Math.Max(1,(int)(state.Width*scale));
            left=states.Where(p=>!p.Right).Sum(p=>p.Width);right=states.Where(p=>p.Right).Sum(p=>p.Width);
        }
        int width=Math.Max(minimum,Math.Min(owner.Width,area.Width-left-right));
        int x=Math.Max(area.Left+left,Math.Min(owner.Left,area.Right-right-width));
        owner.SetBounds(x,Math.Max(area.Top,Math.Min(owner.Top,area.Bottom-owner.Height)),width,owner.Height);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Frame {internal int Left,Top,Right,Bottom;}
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out Frame frame,int size);
    static Rectangle VisibleBounds(Form form) {
        Frame f;
        if(form.IsHandleCreated&&DwmGetWindowAttribute(form.Handle,9,out f,Marshal.SizeOf(typeof(Frame)))==0&&f.Right>f.Left&&f.Bottom>f.Top)
            return Rectangle.FromLTRB(f.Left,f.Top,f.Right,f.Bottom);
        return form.Bounds;
    }
    internal void Position() {
        if(disposed||positioning||owner.IsDisposed||owner.WindowState==FormWindowState.Minimized) return;
        positioning=true;
        try {
            var bounds=VisibleBounds(owner);
            foreach(var state in states.ToArray()) {
                var form=state.Form;if(form.IsDisposed) continue;
                int inset=(int)Math.Round(8*(1-state.Exposure));
                form.Bounds=new Rectangle(state.Right?bounds.Right-inset:bounds.Left-state.Width+inset,bounds.Top,state.Width,bounds.Height);
                PaintReveal(state);
            }
        } finally {positioning=false;}
    }
    static void PaintReveal(PanelState state) {
        var form=state.Form;if(form.IsDisposed) return;
        form.Opacity=state.Exposure;
    }
    public void Dispose() {
        disposed=true;
        foreach(var state in states.ToArray()) {state.Motion.Dispose();if(!state.Form.IsDisposed) state.Form.Dispose();}
        states.Clear();
    }
}
}
