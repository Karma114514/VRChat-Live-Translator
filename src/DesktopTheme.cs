using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class DesktopTheme {
    const int Canvas=0,Surface=1,Output=2,Sidebar=3,Field=4,Line=5,Ink=6,Subdued=7,
        AccentColor=8,Action=9,OnAction=10,Wash=11,MutedControl=12,RecordActive=13,OnRecord=14;
    static readonly DesktopTheme blue=new DesktopTheme("blue",false,
        0xf8faff,0xffffff,0xeef5ff,0xf0f5fc,0xf7faff,0xc4d1e4,0x182438,0x506478,
        0x164e9e,0x174b92,0xffffff,0xe5efff,0x647a91,0x963955,0xffffff);
    static readonly DesktopTheme midnight=new DesktopTheme("midnight",true,
        0x191b27,0x1d202e,0x232337,0x161823,0x26283a,0x424358,0xf0eff9,0xb0acc3,
        0xd6cdff,0xb9abff,0x251747,0x353053,0x85839f,0xa34b62,0xffffff);
    static readonly DesktopTheme ivory=new DesktopTheme("ivory",false,
        0xf6f5ee,0xfcfbf5,0xedf3e6,0xefefe5,0xfaf9f1,0xc5ceb7,0x272f29,0x526457,
        0x305c45,0x2c5643,0xffffff,0xe0ebd9,0x657861,0x8f4051,0xffffff);
    public static DesktopTheme Current=midnight;
    public static readonly string[] Choices={"blue","midnight","ivory"};
    public readonly string Id;
    readonly bool dark;
    readonly Color[] colors;

    DesktopTheme(string id,bool dark,params int[] colors) {
        Id=id;
        this.dark=dark;
        this.colors=Array.ConvertAll(colors,value=>Color.FromArgb(value|unchecked((int)0xff000000)));
    }
    public static DesktopTheme FromId(string id) { return id=="blue"?blue:id=="ivory"?ivory:midnight; }
    public Color Background { get { return colors[Canvas]; } }
    public Color Panel { get { return colors[Surface]; } }
    public Color Result { get { return colors[Output]; } }
    public Color Rail { get { return colors[Sidebar]; } }
    public Color Button { get { return colors[Field]; } }
    public Color Border { get { return colors[Line]; } }
    public Color Text { get { return colors[Ink]; } }
    public Color Muted { get { return colors[Subdued]; } }
    public Color Accent { get { return colors[AccentColor]; } }
    public Color Primary { get { return colors[Action]; } }
    public Color OnPrimary { get { return colors[OnAction]; } }
    public Color Highlight { get { return colors[Wash]; } }
    public Color Disabled { get { return colors[MutedControl]; } }
    public Color Recording { get { return colors[RecordActive]; } }
    public Color OnRecording { get { return colors[OnRecord]; } }

    Color Recolor(Color color,DesktopTheme next) {
        if(color.IsEmpty) return color;
        for(int i=0;i<colors.Length;i++)
            if(color.ToArgb()==colors[i].ToArgb()) return next.colors[i];
        return color;
    }
    public static void Refresh(Control root,DesktopTheme before,DesktopTheme after) {
        if(root.IsDisposed) return;
        if(root.BackColor.ToArgb()==before.Primary.ToArgb()&&root.ForeColor.ToArgb()==before.OnPrimary.ToArgb()) {
            root.BackColor=after.Primary;root.ForeColor=after.OnPrimary;
        } else if(root.BackColor.ToArgb()==before.Recording.ToArgb()) {
            root.BackColor=after.Recording;root.ForeColor=after.OnRecording;
        } else {
            root.BackColor=before.Recolor(root.BackColor,after);
            root.ForeColor=before.Recolor(root.ForeColor,after);
        }
        var button=root as Button;
        if(button!=null) {
            button.FlatAppearance.BorderColor=before.Recolor(button.FlatAppearance.BorderColor,after);
            button.FlatAppearance.MouseOverBackColor=before.Recolor(button.FlatAppearance.MouseOverBackColor,after);
            button.FlatAppearance.MouseDownBackColor=before.Recolor(button.FlatAppearance.MouseDownBackColor,after);
        }
        foreach(Control child in root.Controls) Refresh(child,before,after);
        root.Invalidate();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int size);
    public void ApplyCaption(Form form) {
        if(!form.IsHandleCreated) return;
        int value=dark?1:0;
        try {
            if(DwmSetWindowAttribute(form.Handle,20,ref value,4)!=0) DwmSetWindowAttribute(form.Handle,19,ref value,4);
        } catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
    }
}

internal sealed class ThemePickerWindow : Form {
    internal ThemePickerWindow(InterfaceText ui,string active,Func<DesktopTheme,bool> apply) {
        PairUi.StyleForm(this);
        Text=ui.Get("appearance");
        ClientSize=new Size(556,184);
        FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;
        MinimizeBox=MaximizeBox=ShowInTaskbar=false;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=3,RowCount=2};
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,23));
        var status=Style.Label("",10,Style.Muted);
        status.Dock=DockStyle.Fill;
        layout.Controls.Add(status,0,1);layout.SetColumnSpan(status,3);
        for(int i=0;i<DesktopTheme.Choices.Length;i++) {
            var theme=DesktopTheme.FromId(DesktopTheme.Choices[i]);
            var tile=new ThemeTile(theme,theme.Id==active) {Text=ui.Get("theme."+theme.Id)};
            tile.Click+=(s,e)=>{
                if(apply(theme)) DialogResult=DialogResult.OK;
                else status.Text=ui.Get("saveFailed");
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/DesktopTheme.Choices.Length));
            layout.Controls.Add(tile,i,0);
        }
        Controls.Add(layout);
    }
    protected override bool ProcessDialogKey(Keys key) {
        if(key==Keys.Escape) {Close();return true;}
        return base.ProcessDialogKey(key);
    }
    sealed class ThemeTile : Button {
        readonly DesktopTheme theme;
        readonly bool selected;
        bool hovered;
        internal ThemeTile(DesktopTheme theme,bool selected) {
            this.theme=theme;this.selected=selected;
            Dock=DockStyle.Fill;Margin=new Padding(5);
            FlatStyle=FlatStyle.Flat;Cursor=Cursors.Hand;
            UseMnemonic=false;DoubleBuffered=true;
            MouseEnter+=(s,e)=>{hovered=true;Invalidate();};
            MouseLeave+=(s,e)=>{hovered=false;Invalidate();};
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<4||Height<4) return;
            var g=e.Graphics;
            g.Clear(DesktopTheme.Current.Background);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var area=new Rectangle(2,2,Width-5,Height-5);
            using(var path=MotionCard.Rounded(area,11)) {
                using(var fill=new SolidBrush(theme.Panel)) g.FillPath(fill,path);
                var state=g.Save();
                g.SetClip(path);
                using(var wash=new SolidBrush(theme.Result)) g.FillRectangle(wash,area.Left,area.Top+area.Height*2/3,area.Width,area.Height/3+1);
                g.Restore(state);
                using(var border=new Pen(selected||hovered||Focused?theme.Accent:theme.Border,selected?2.4f:1.3f)) g.DrawPath(border,path);
            }
            TextRenderer.DrawText(g,Text,Font,Rectangle.Inflate(area,-9,0),theme.Text,TextFormatFlags.HorizontalCenter|
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(selected) {
                int x=area.Right-16,y=area.Top+14;
                using(var pen=new Pen(theme.Accent,2)) g.DrawLines(pen,new[]{new Point(x-5,y),new Point(x-1,y+4),new Point(x+5,y-3)});
            }
        }
    }
}
}
