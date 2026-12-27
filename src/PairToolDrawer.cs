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
        menu.Items[0].Select();
        menu.Update();
        toolsReveal.Run(0,1,210,value=>{
            if(toolsDrawer!=menu||!menu.Visible) return;
            menu.Opacity=value;
            menu.Location=new Point(x+(int)Math.Round(offset*(1-value)),y);
        },animate);
    }

    internal ToolStripDropDown BuildToolsDrawer(Size max) {
        var names=new[]{ui.Get("pcRules"),ui.Get("glossaryTitle")};
        int scale=Math.Max(96,toolsButton.DeviceDpi);
        int width=Math.Min(max.Width,Math.Max(242*scale/96,Math.Max(InterfaceCaption.Width(names[0],toolsButton.Font),
            InterfaceCaption.Width(names[1],toolsButton.Font))+122*scale/96));
        int row=Math.Max(49*scale/96,toolsButton.Font.Height+15);
        var menu=new ToolStripDropDown {AutoSize=false,CanOverflow=false,LayoutStyle=ToolStripLayoutStyle.VerticalStackWithOverflow,
            Font=toolsButton.Font,Padding=new Padding(7),Size=new Size(width,14+row*2),Renderer=new ToolsDrawerRenderer(),
            AccessibleName=ui.Get("toolsDrawer"),ShowItemToolTips=true};
        AddTool(menu,names[0],"conditions","hubAddRule",OpenPairConditions,width-14,row);
        AddTool(menu,names[1],"glossary","hubAddTerm",OpenGlossary,width-14,row);
        return menu;
    }

    void AddTool(ToolStripDropDown menu,string label,string icon,string addKey,Action<bool> open,int width,int height) {
        var row=new Panel {Name=icon,Size=new Size(width,height),BackColor=Style.Panel,Margin=Padding.Empty,
            Padding=new Padding(1,3,1,3)};
        var manage=new IconButton(icon){Name=icon+"-manage",AccessibleName=label,Margin=Padding.Empty,Font=toolsButton.Font};
        manage.SetCaption(label,"");
        var create=new IconButton("plus"){Name=icon+"-add",AccessibleName=ui.Get(addKey),Dock=DockStyle.Right,
            Width=height-6,Margin=Padding.Empty};
        manage.Click+=(s,e)=>{CloseToolsDrawer();open(false);};
        create.Click+=(s,e)=>{CloseToolsDrawer();open(true);};
        var tip=new ToolTip();tip.SetToolTip(create,create.AccessibleName);row.Disposed+=(s,e)=>tip.Dispose();
        row.Controls.Add(manage);row.Controls.Add(create);
        var host=new ToolStripControlHost(row){AutoSize=false,Size=row.Size,AccessibleName=label,Margin=Padding.Empty,Padding=Padding.Empty};
        menu.Items.Add(host);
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
    }
}
}
