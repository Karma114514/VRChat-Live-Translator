using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VrLanguage {
internal class ThemeSwitch : CheckBox {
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
        return new Size(TextRenderer.MeasureText(Text,Font).Width+48,Math.Max(29,Font.Height+8));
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
        TextRenderer.DrawText(g,Text,Font,Rectangle.FromLTRB(track.Right+9,0,Width-2,Height),Enabled?ForeColor:theme.Disabled,
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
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
}

internal sealed class ThemeTabs : TableLayoutPanel {
    readonly FlowLayoutPanel tabs=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
    readonly Panel pageHost;
    readonly List<Control> pages=new List<Control>();
    readonly List<MotionButton> buttons=new List<MotionButton>();
    int selected=-1;
    internal event EventHandler SelectedIndexChanged;

    internal ThemeTabs(bool showFrame=true) {
        pageHost=showFrame?new MotionCard():new Panel();
        pageHost.Dock=DockStyle.Fill;
        pageHost.BackColor=Style.Background;
        pageHost.Padding=new Padding(2);
        pageHost.Margin=new Padding(0,3,0,0);
        Dock=DockStyle.Fill;
        ColumnCount=1;RowCount=2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        RowStyles.Add(new RowStyle(SizeType.Absolute,46));
        RowStyles.Add(new RowStyle(SizeType.Percent,100));
        AccessibleRole=AccessibleRole.PageTabList;
        Controls.Add(tabs,0,0);Controls.Add(pageHost,0,1);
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
        int limit=Math.Max(30,tabs.ClientSize.Width/buttons.Count-6);
        foreach(var button in buttons)
            button.Width=Math.Min(limit,Math.Max(65,TextRenderer.MeasureText(button.Text,button.Font).Width+25));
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
