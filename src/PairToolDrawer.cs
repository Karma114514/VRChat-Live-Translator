using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly MotionTween toolsReveal=new MotionTween();
    ToolStripDropDown toolsDrawer;
    int lastToolsAnchorClose;
    bool toolsAnchorClosed;

    void ToggleToolsDrawer() {
        if(toolsDrawer!=null) {CloseToolsDrawer();return;}
        if(toolsAnchorClosed&&unchecked(Environment.TickCount-lastToolsAnchorClose)<230) {
            toolsAnchorClosed=false;
            return;
        }
        toolsAnchorClosed=false;
        var anchor=toolsButton.RectangleToScreen(toolsButton.ClientRectangle);
        var work=Screen.FromRectangle(anchor).WorkingArea;
        var menu=BuildToolsDrawer(work.Size);
        int right=anchor.Right+7,left=anchor.Left-menu.Width-7;
        bool opensRight=right+menu.Width<=work.Right||left<work.Left;
        int x=Math.Max(work.Left,Math.Min(opensRight?right:left,work.Right-menu.Width));
        int y=Math.Max(work.Top,Math.Min(anchor.Bottom-menu.Height,work.Bottom-menu.Height));
        int offset=opensRight?-9:9;
        toolsDrawer=menu;
        menu.Closing+=(sender,e)=>{
            if(e.CloseReason==ToolStripDropDownCloseReason.AppClicked&&anchor.Contains(Control.MousePosition)) {
                lastToolsAnchorClose=Environment.TickCount;
                toolsAnchorClosed=true;
            }
        };
        menu.Closed+=(sender,e)=>{
            if(toolsDrawer==menu) {
                toolsDrawer=null;
                toolsReveal.Stop();
                toolsButton.SetIcon("drawer");
                toolsButton.AccessibleDescription="";
            }
            if(e.CloseReason==ToolStripDropDownCloseReason.Keyboard&&toolsButton.CanFocus) toolsButton.Focus();
            if(IsHandleCreated&&!IsDisposed&&!Disposing) BeginInvoke((Action)menu.Dispose);
            else menu.Dispose();
        };
        toolsButton.SetIcon("drawerOpen");
        toolsButton.AccessibleDescription=ui.Get("toolsDrawerOpened");
        bool animate=MotionTween.Enabled;
        menu.Opacity=0;
        using(var shape=MotionCard.Rounded(new Rectangle(Point.Empty,menu.Size),11))
            menu.Region=new Region(shape);
        menu.Show(toolsButton,toolsButton.PointToClient(new Point(x+(animate?offset:0),y)),ToolStripDropDownDirection.BelowRight);
        if(toolsDrawer!=menu||!menu.Visible) return;
        menu.Items[1].Select();
        menu.Update();
        toolsReveal.Run(0,1,210,value=>{
            if(toolsDrawer!=menu||!menu.Visible) return;
            menu.Opacity=value;
            menu.Location=new Point(x+(int)Math.Round(offset*(1-value)),y);
        },animate);
    }

    internal ToolStripDropDown BuildToolsDrawer(Size max) {
        int width=Math.Min(max.Width,Math.Max(260,TextRenderer.MeasureText(ui.Get("toolsShortcuts"),toolsButton.Font).Width+76));
        string[] labels={ui.Get("conditionTitle"),ui.Get("glossaryTitle"),ui.Get("voiceSendTitle"),ui.Get("toolsVr"),
            ui.Get("desktopShortcuts"),ui.Get("ovrShortcutTitle"),ui.Get("appearance")};
        foreach(string label in labels)
            width=Math.Min(max.Width,Math.Max(width,TextRenderer.MeasureText(label,toolsButton.Font).Width+67));
        int height=Math.Min(max.Height,374);
        var menu=new ToolStripDropDown {AutoSize=false,CanOverflow=false,LayoutStyle=ToolStripLayoutStyle.VerticalStackWithOverflow,
            Font=toolsButton.Font,Padding=new Padding(7),Size=new Size(width,height),Renderer=new ToolsDrawerRenderer(),
            AccessibleName=ui.Get("toolsDrawer")};
        int usable=width-14;
        int row=Math.Min(36,(height-14)*7/10/7),heading=Math.Min(26,(height-14-7*row)/4);
        AddToolsHeading(menu,"toolsTranslation",usable,heading);
        AddTool(menu,labels[0],"conditions",OpenPairConditions,usable,row);
        AddTool(menu,labels[1],"glossary",OpenGlossary,usable,row);
        AddToolsHeading(menu,"toolsDevices",usable,heading);
        AddTool(menu,labels[2],"voiceSend",OpenVoiceOutput,usable,row);
        AddTool(menu,labels[3],"vr",OpenVrOptions,usable,row);
        AddToolsHeading(menu,"toolsShortcuts",usable,heading);
        AddTool(menu,labels[4],"keyboard",OpenDesktopShortcuts,usable,row);
        AddTool(menu,labels[5],"controller",OpenControllerShortcuts,usable,row);
        AddToolsHeading(menu,"toolsInterface",usable,heading);
        AddTool(menu,labels[6],"appearance",OpenAppearance,usable,row);
        return menu;
    }

    void AddToolsHeading(ToolStripDropDown menu,string key,int width,int height) {
        menu.Items.Add(new ToolStripLabel(ui.Get(key)) {AutoSize=false,Size=new Size(width,height),Margin=Padding.Empty});
    }
    void AddTool(ToolStripDropDown menu,string label,string icon,Action action,int width,int height) {
        var item=new ToolStripMenuItem(label) {AutoSize=false,Size=new Size(width,height),Margin=Padding.Empty,
            Tag=icon,AccessibleName=label};
        item.Click+=(sender,e)=>{CloseToolsDrawer();action();};
        menu.Items.Add(item);
    }
    void CloseToolsDrawer() {
        if(toolsDrawer!=null) toolsDrawer.Close();
    }

    sealed class ToolsDrawerRenderer : ToolStripRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            e.Graphics.Clear(DesktopTheme.Current.Panel);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=MotionCard.Rounded(new Rectangle(0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1),11))
            using(var pen=new Pen(DesktopTheme.Current.Border)) e.Graphics.DrawPath(pen,shape);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            if(!e.Item.Selected) return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=MotionCard.Rounded(Rectangle.Inflate(new Rectangle(Point.Empty,e.Item.Size),-2,-2),7))
            using(var brush=new SolidBrush(DesktopTheme.Current.Highlight)) e.Graphics.FillPath(brush,shape);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            bool heading=e.Item is ToolStripLabel;
            int x=heading?11:42;
            if(!heading) {
                var state=e.Graphics.Save();
                try {
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    e.Graphics.TranslateTransform(21,e.Item.Height/2f);
                    using(var pen=new Pen(DesktopTheme.Current.Text,1.5f)) UiGlyph.Draw(e.Graphics,pen,(string)e.Item.Tag);
                } finally {e.Graphics.Restore(state);}
            }
            TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,new Rectangle(x,0,e.Item.Width-x-8,e.Item.Height),
                heading?DesktopTheme.Current.Muted:DesktopTheme.Current.Text,
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        }
    }
}
}
