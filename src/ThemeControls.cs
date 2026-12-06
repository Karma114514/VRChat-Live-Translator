using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VrLanguage {
internal static class InterfaceCaption {
    const TextFormatFlags Line=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
    const TextFormatFlags Wrap=TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl;

    internal static int Width(string text,Font font) {
        return TextRenderer.MeasureText(text,font,new Size(32767,32767),Line).Width;
    }
    internal static int WrappedHeight(string text,Font font,int width) {
        return TextRenderer.MeasureText(text,font,new Size(Math.Max(1,width),32767),Wrap).Height;
    }
    internal static bool Draw(Graphics g,string text,Font font,Rectangle bounds,Color color,TextFormatFlags align=TextFormatFlags.Left) {
        if(String.IsNullOrEmpty(text)) return true;
        if(bounds.Width<=0||bounds.Height<=0) return false;
        if(TryDraw(g,text,font,bounds,color,align)) return true;
        float compact=Math.Max(9, font.SizeInPoints*.88f);
        if(compact<font.SizeInPoints) {
            using(var smaller=new Font(font.FontFamily,compact,font.Style,GraphicsUnit.Point))
                if(TryDraw(g,text,smaller,bounds,color,align)) return true;
        }
        TextRenderer.DrawText(g,text,font,bounds,color,align|Line|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        return false;
    }
    static bool TryDraw(Graphics g,string text,Font font,Rectangle bounds,Color color,TextFormatFlags align) {
        int singleHeight=TextRenderer.MeasureText(g,text,font,new Size(32767,32767),Line).Height;
        if(singleHeight>bounds.Height) return false;
        if(Width(text,font)<=bounds.Width) {
            TextRenderer.DrawText(g,text,font,bounds,color,align|Line|TextFormatFlags.VerticalCenter);
            return true;
        }
        int height=WrappedHeight(text,font,bounds.Width);
        if(height>bounds.Height) return false;
        bounds.Y+=(bounds.Height-height)/2;
        bounds.Height=height;
        TextRenderer.DrawText(g,text,font,bounds,color,align|Wrap);
        return true;
    }
}

internal sealed class CaptionTip : IDisposable {
    ToolTip tip;
    string current="";
    internal void Set(Control owner,string text) {
        if(current==text||owner.IsDisposed) return;
        current=text;
        if(tip==null) tip=new ToolTip {ShowAlways=true,AutoPopDelay=15000};
        tip.SetToolTip(owner,text);
    }
    public void Dispose() {if(tip!=null) tip.Dispose();}
}

internal sealed class ThemeLabel : Label {
    readonly CaptionTip fullCaption=new CaptionTip();
    protected override void OnPaint(PaintEventArgs e) {
        var area=Rectangle.FromLTRB(Padding.Left,Padding.Top,Width-Padding.Right,Height-Padding.Bottom);
        if(InterfaceCaption.Width(Text,Font)<=area.Width) {
            base.OnPaint(e);
            fullCaption.Set(this,"");
            return;
        }
        var align=TextAlign==ContentAlignment.MiddleCenter||TextAlign==ContentAlignment.TopCenter||TextAlign==ContentAlignment.BottomCenter?
            TextFormatFlags.HorizontalCenter:TextAlign==ContentAlignment.MiddleRight||TextAlign==ContentAlignment.TopRight||TextAlign==ContentAlignment.BottomRight?
            TextFormatFlags.Right:TextFormatFlags.Left;
        bool complete=InterfaceCaption.Draw(e.Graphics,Text,Font,area,ForeColor,align);
        fullCaption.Set(this,complete?"":Text);
    }
    protected override void Dispose(bool disposing) {if(disposing) fullCaption.Dispose();base.Dispose(disposing);}
}

internal class ThemeSwitch : CheckBox {
    readonly CaptionTip fullCaption=new CaptionTip();
    internal ThemeSwitch() {
        Appearance=Appearance.Button;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        BackColor=Style.Background;
        ForeColor=Style.Text;
        Font=new Font("Microsoft YaHei UI",11);
        AccessibleRole=AccessibleRole.CheckButton;
        Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
    }
    public override Size GetPreferredSize(Size proposed) {
        int labelWidth=InterfaceCaption.Width(Text,Font),chrome=48*DeviceDpi/96;
        int width=proposed.Width>chrome?Math.Min(labelWidth,proposed.Width-chrome):labelWidth;
        return new Size(width+chrome,Math.Max(29,InterfaceCaption.WrappedHeight(Text,Font,width)+8));
    }
    protected override void OnPaint(PaintEventArgs e) {
        var theme=DesktopTheme.Current;
        var g=e.Graphics;
        g.Clear(Parent==null?BackColor:Parent.BackColor);
        if(Width<33||Height<15) return;
        float scale=g.DpiX/96f;
        int trackWidth=(int)(28*scale),trackHeight=(int)(16*scale),thumbSize=(int)(10*scale);
        var track=new Rectangle(5,(Height-trackHeight)/2,trackWidth,trackHeight);
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        DrawTrack(g,track,theme,Checked,Enabled,Focused&&ShowFocusCues,thumbSize);
        g.Restore(state);
        bool complete=InterfaceCaption.Draw(g,Text,Font,Rectangle.FromLTRB(track.Right+9,0,Width-2,Height),Enabled?ForeColor:theme.Disabled);
        fullCaption.Set(this,complete?"":Text);
    }
    internal static void DrawTrack(Graphics g,Rectangle track,DesktopTheme theme,bool selected,bool enabled,bool focused,int thumbSize) {
        using(var shape=MotionCard.Rounded(track,track.Height/2))
        using(var fill=new SolidBrush(enabled&&selected?theme.Primary:theme.Highlight))
        using(var line=new Pen(focused?theme.Accent:theme.Border))
        using(var thumb=new SolidBrush(enabled&&selected?theme.OnPrimary:enabled?theme.Muted:theme.Disabled)) {
            g.FillPath(fill,shape);g.DrawPath(line,shape);
            int inset=(track.Height-thumbSize)/2;
            g.FillEllipse(thumb,selected?track.Right-inset-thumbSize:track.Left+inset,
                track.Top+inset,thumbSize,thumbSize);
        }
    }
    protected override void OnCheckedChanged(EventArgs e) {base.OnCheckedChanged(e);Invalidate();}
    protected override void Dispose(bool disposing) {if(disposing) fullCaption.Dispose();base.Dispose(disposing);}
}

internal sealed class ThemeTabs : TableLayoutPanel {
    readonly FlowLayoutPanel tabs=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
    readonly Panel pageHost;
    readonly List<Control> pages=new List<Control>();
    readonly List<MotionButton> buttons=new List<MotionButton>();
    readonly bool vertical;
    int selected=-1;
    internal event EventHandler SelectedIndexChanged;

    internal ThemeTabs(bool showFrame=true,bool vertical=false) {
        this.vertical=vertical;
        pageHost=showFrame?new MotionCard():new Panel();
        pageHost.Dock=DockStyle.Fill;
        pageHost.BackColor=Style.Background;
        pageHost.Padding=new Padding(2);
        pageHost.Margin=new Padding(0,3,0,0);
        Dock=DockStyle.Fill;
        ColumnCount=vertical?2:1;RowCount=vertical?1:2;
        if(vertical) {
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,155));
            tabs.FlowDirection=FlowDirection.TopDown;
        }
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        if(!vertical) RowStyles.Add(new RowStyle(SizeType.Absolute,46));
        RowStyles.Add(new RowStyle(SizeType.Percent,100));
        AccessibleRole=AccessibleRole.PageTabList;
        Controls.Add(tabs,0,0);Controls.Add(pageHost,vertical?1:0,vertical?0:1);
        tabs.SizeChanged+=(s,e)=>FitTabs();
    }
    internal void AddPages(params Control[] entries) {
        foreach(var entry in entries) {
            int index=pages.Count;
            entry.Dock=DockStyle.Fill;
            entry.BackColor=Style.Background;
            entry.Visible=false;
            var button=(MotionButton)PairUi.Action(entry.Text,()=>SelectedIndex=index);
            button.AccessibleRole=AccessibleRole.PageTab;
            button.Margin=new Padding(0,2,6,3);
            Action caption=()=>{
                button.Text=entry.Text;
                FitTabs();
            };
            entry.TextChanged+=(s,e)=>caption();
            caption();
            pages.Add(entry);buttons.Add(button);tabs.Controls.Add(button);pageHost.Controls.Add(entry);
        }
        FitTabs();
        if(selected<0&&pages.Count>0) SelectedIndex=0;
    }
    void FitTabs() {
        if(buttons.Count==0) return;
        if(vertical) {
            foreach(var button in buttons) button.Width=Math.Max(1,tabs.ClientSize.Width-button.Margin.Horizontal);
            return;
        }
        var widths=new List<int>(buttons.Count);
        int desired=0,available=Math.Max(1,tabs.ClientSize.Width-buttons.Count*6);
        foreach(var button in buttons) {
            int width=Math.Max(48,InterfaceCaption.Width(button.Text,button.Font)+22);
            widths.Add(width);
            desired+=width;
        }
        for(int i=0;i<buttons.Count;i++) buttons[i].Width=Math.Max(1,Math.Min(widths[i],available*widths[i]/desired));
    }
    internal int SelectedIndex {
        get {return selected;}
        set {
            if(value==selected||value<0||value>=pages.Count) return;
            selected=value;
            var theme=DesktopTheme.Current;
            for(int i=0;i<pages.Count;i++) {
                pages[i].Visible=i==selected;
                buttons[i].BackColor=i==selected?theme.Highlight:theme.Button;
                buttons[i].ForeColor=theme.Text;
                buttons[i].Invalidate();
            }
            pages[selected].BringToFront();
            if(SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty);
        }
    }
    internal Control SelectedTab {
        get {return selected<0?null:pages[selected];}
        set {SelectedIndex=pages.IndexOf(value);}
    }
}
}
