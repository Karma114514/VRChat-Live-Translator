using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class MotionPicker : MotionButton {
    readonly MotionTween reveal=new MotionTween();
    string[] choices=new string[0];
    int selected=-1;
    ToolStripDropDown popup;
    int anchorCloseTime;

    // An inline editor can handle Esc before the WinForms menu filter runs.
    // Let the topmost picker consume it, preserving the underlying draft.
    internal static bool DismissPopup(Control parent) {
        var picker=parent as MotionPicker;
        if(picker!=null&&picker.popup!=null&&picker.popup.Visible) {
            picker.popup.Close(ToolStripDropDownCloseReason.Keyboard);
            return true;
        }
        if(parent.HasChildren)foreach(Control child in parent.Controls)
            if(DismissPopup(child))return true;
        return false;
    }

    public event EventHandler SelectedIndexChanged;
    public event EventHandler SelectionChangeCommitted;
    public int ChoiceCount { get { return choices.Length; } }
    internal int CaptionColumnWidth {get {
        return InterfaceCaption.Width(Text,Font)+Padding.Horizontal+Margin.Horizontal+4;
    }}
    public int SelectedIndex {
        get { return selected; }
        set {
            if(value < -1 || value >= choices.Length) throw new ArgumentOutOfRangeException("value");
            bool changed=selected!=value;
            selected=value;
            Text=value<0?"":choices[value];
            if(changed&&SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty);
        }
    }
    public void SetChoices(string[] labels,int index) {
        if(choices!=null&&choices.Length==labels.Length&&System.Linq.Enumerable.SequenceEqual(choices,labels)){SelectedIndex=index;return;}
        if(popup!=null&&popup.Visible) popup.Close();
        choices=labels;
        SelectedIndex=index;
    }
    public MotionPicker() {
        Dock=DockStyle.Fill;
        Margin=new Padding(4,8,4,8);
        Padding=new Padding(8,0,24,0);
        BackColor=Style.Panel;
        ForeColor=Style.Text;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderColor=DesktopTheme.Current.Border;
        FlatAppearance.MouseOverBackColor=Style.Panel;
        FlatAppearance.MouseDownBackColor=Style.Panel;
        TextAlign=ContentAlignment.MiddleLeft;
        UseMnemonic=false;
        Cursor=Cursors.Hand;
    }
    protected override void OnClick(EventArgs e) {
        base.OnClick(e);
        uint since=unchecked((uint)(Environment.TickCount-anchorCloseTime));
        if(anchorCloseTime!=0&&since<120) {anchorCloseTime=0;return;}
        OpenMenu();
    }
    protected override bool ProcessCmdKey(ref Message message,Keys key) {
        if(key==Keys.Down||key==Keys.Up||key==(Keys.Alt|Keys.Down)) { OpenMenu();return true; }
        return base.ProcessCmdKey(ref message,key);
    }
    int PickerPixels(int value) {return (int)Math.Round(value*DeviceDpi/96.0);}
    int RowHeight {get {return Math.Max(PickerPixels(27),Font.Height+PickerPixels(10));}}
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        int x=Width-PickerPixels(15),y=Height/2;
        bool open=popup!=null&&popup.Visible;
        int dy=PickerPixels(open?2:-2),side=PickerPixels(4);
        var graphics=e.Graphics;
        var original=graphics.SmoothingMode;
        graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Enabled?Style.Muted:Color.Gray,1.5f*DeviceDpi/96f)) {
            pen.StartCap=pen.EndCap=LineCap.Round;
            graphics.DrawLines(pen,new[]{new Point(x-side,y+dy),new Point(x,y-dy),new Point(x+side,y+dy)});
        }
        graphics.SmoothingMode=original;
    }

    void OpenMenu(int requestedPage=-1) {
        if(!Enabled||choices.Length==0||!Visible) return;
        if(popup!=null&&popup.Visible) {popup.Close();return;}
        var anchor=RectangleToScreen(ClientRectangle);
        var work=Screen.FromRectangle(anchor).WorkingArea;
        int room=Math.Max(work.Bottom-anchor.Bottom,anchor.Top-work.Top)-PickerPixels(10);
        int padding=PickerPixels(6),gap=PickerPixels(5);
        int width=Math.Min(work.Width,Math.Max(Width,choices.Max(label=>InterfaceCaption.Width(label,Font))+PickerPixels(56)));
        int labelWidth=Math.Max(1,width-PickerPixels(52));
        int labelHeight=Math.Min(choices.Max(label=>InterfaceCaption.WrappedHeight(label,Font,labelWidth)),Font.Height*2+PickerPixels(5));
        int row=Math.Max(RowHeight,labelHeight+PickerPixels(8));
        int available=Math.Max(3,(room-padding*2)/row);
        bool paged=choices.Length>available;
        int perPage=paged?available-2:choices.Length;
        int lastPage=(choices.Length-1)/perPage;
        int page=requestedPage<0?Math.Max(0,selected)/perPage:Math.Max(0,Math.Min(lastPage,requestedPage));
        int start=page*perPage;
        int count=Math.Min(perPage,choices.Length-start);
        int height=row*(count+(paged?2:0))+padding*2;
        bool above=anchor.Bottom+height+9>work.Bottom&&anchor.Top-work.Top>work.Bottom-anchor.Bottom;
        int x=Math.Max(work.Left,Math.Min(anchor.Left,work.Right-width));
        int y=Math.Max(work.Top,Math.Min(above?anchor.Top-height-gap:anchor.Bottom+gap,work.Bottom-height));

        var menu=BuildMenu(width,height,row,start,count,padding);
        if(paged) {
            var previous=PageItem(menu,width-padding*2,row,page,-1,page>0);
            var next=PageItem(menu,width-padding*2,row,page,1,page<lastPage);
            menu.Items.Insert(0,previous);
            menu.Items.Add(next);
            menu.MouseWheel+=(s,e)=>{
                int step=e.Delta>0?-1:1;
                if(page+step>=0&&page+step<=lastPage) MovePage(menu,page+step);
            };
        }
        menu.Closing+=(s,e)=>{
            if(e.CloseReason==ToolStripDropDownCloseReason.AppClicked&&anchor.Contains(Control.MousePosition))
                anchorCloseTime=Environment.TickCount;
        };
        var dispatcher=System.Threading.SynchronizationContext.Current as WindowsFormsSynchronizationContext;
        menu.Closed+=(s,e)=>{
            if(popup==menu) {
                popup=null;
                reveal.Stop();
                Invalidate();
            }
            // Close() still reparents the dropdown after Closed. Disposing it
            // here crashes when the owning page has already lost its HWND.
            // Neither menu nor editor is a reliable dispatcher during teardown.
            Action release=()=>{
                if(!menu.IsDisposed)menu.Dispose();
                if(e.CloseReason==ToolStripDropDownCloseReason.Keyboard&&popup==null&&!IsDisposed&&CanFocus) Focus();
            };
            if(dispatcher!=null)dispatcher.Post(_=>release(),null);
            else if(IsHandleCreated&&!IsDisposed)BeginInvoke(release);
            else if(menu.IsHandleCreated&&!menu.IsDisposed)menu.BeginInvoke(release);
        };
        popup=menu;
        bool animate=requestedPage<0&&MotionTween.Enabled;
        int offset=PickerPixels(above?9:-9);
        menu.Opacity=0;
        using(var shape=MotionCard.Rounded(new Rectangle(0,0,menu.Width,menu.Height),PickerPixels(9))) menu.Region=new Region(shape);
        menu.Show(this,PointToClient(new Point(x,y+(animate?offset:0))),ToolStripDropDownDirection.BelowRight);
        if(popup!=menu||!menu.Visible) return;
        if(selected>=start&&selected<start+count) menu.Items[selected-start+(paged?1:0)].Select();
        menu.Update();
        Invalidate();
        reveal.Run(0,1,200,amount=>{
            if(popup!=menu||!menu.Visible) return;
            menu.Opacity=amount;
            menu.Location=new Point(x,y+(int)Math.Round(offset*(1-amount)));
        },animate);
    }
    ToolStripDropDown BuildMenu(int width,int height,int row,int start,int count,int padding) {
        var menu=new ToolStripDropDown {AutoSize=false,CanOverflow=false,LayoutStyle=ToolStripLayoutStyle.VerticalStackWithOverflow,
            Size=new Size(width,height),BackColor=Style.Panel,ForeColor=Style.Text,Font=Font,Padding=new Padding(padding),
            Renderer=new PickerRenderer(),ShowItemToolTips=true};
        for(int i=start;i<start+count;i++) {
            int index=i;
            var item=new ToolStripMenuItem(choices[i]) {AutoSize=false,Size=new Size(width-padding*2,row),Checked=i==selected,
                ForeColor=Style.Text,Margin=Padding.Empty,Padding=new Padding(8,0,22,0),TextAlign=ContentAlignment.MiddleLeft,
                AccessibleName=choices[i]};
            if(InterfaceCaption.WrappedHeight(item.Text,Font,width-PickerPixels(52))>row)
                item.ToolTipText=item.Text;
            item.Click+=(s,e)=>Commit(index);
            menu.Items.Add(item);
        }
        return menu;
    }
    ToolStripMenuItem PageItem(ToolStripDropDown menu,int width,int row,int page,int direction,bool active) {
        var item=new ToolStripMenuItem(direction<0?"←":"→") {AutoSize=false,Size=new Size(width,row),
            Enabled=active,Margin=Padding.Empty,Padding=new Padding(8,0,22,0),Tag=direction,
            AccessibleName=direction<0?"Previous page":"Next page"};
        item.Click+=(s,e)=>MovePage(menu,page+direction);
        return item;
    }
    void MovePage(ToolStripDropDown menu,int page) {
        menu.Close(ToolStripDropDownCloseReason.ItemClicked);
        if(IsHandleCreated&&!IsDisposed) BeginInvoke((Action)(()=>OpenMenu(page)));
    }
    void Commit(int index) {
        if(popup!=null&&popup.Visible) popup.Close(ToolStripDropDownCloseReason.ItemClicked);
        if(CanFocus) Focus();
        if(index==selected) return;
        SelectedIndex=index;
        if(SelectionChangeCommitted!=null) SelectionChangeCommitted(this,EventArgs.Empty);
    }
    protected override void OnVisibleChanged(EventArgs e) {
        if(!Visible&&popup!=null) popup.Close();
        base.OnVisibleChanged(e);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            if(popup!=null) popup.Close();
            reveal.Dispose();
        }
        base.Dispose(disposing);
    }

    sealed class PickerRenderer : ToolStripRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(DesktopTheme.Current.Button); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            var bounds=new Rectangle(0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=MotionCard.Rounded(bounds,9))
            using(var pen=new Pen(DesktopTheme.Current.Border)) e.Graphics.DrawPath(pen,outline);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            var item=(ToolStripMenuItem)e.Item;
            var rect=Rectangle.Inflate(new Rectangle(Point.Empty,item.Size),-1,-2);
            if(item.Selected||item.Checked) {
                using(var path=MotionCard.Rounded(rect,6))
                using(var fill=new SolidBrush(DesktopTheme.Current.Highlight))
                    e.Graphics.FillPath(fill,path);
            }
            if(item.Checked) {
                var previous=e.Graphics.Save();
                try {
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
                    float scale=e.Graphics.DpiX/96f;
                    e.Graphics.TranslateTransform(item.Width-18*scale,(float)Math.Round(item.Height/2f));
                    e.Graphics.ScaleTransform(scale,scale);
                    using(var pen=new Pen(DesktopTheme.Current.Accent,2.25f) {
                        StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
                    }) e.Graphics.DrawLines(pen,new[]{new Point(-6,0),new Point(-2,4),new Point(6,-5)});
                } finally {e.Graphics.Restore(previous);}
            }
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            float scale=e.Graphics.DpiX/96f;
            if(e.Item.Tag is int) {
                var state=e.Graphics.Save();
                try {
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    e.Graphics.TranslateTransform(e.Item.Width/2f,e.Item.Height/2f);
                    e.Graphics.ScaleTransform(scale,scale);
                    using(var pen=new Pen(e.Item.Enabled?Style.Text:DesktopTheme.Current.Disabled,1.7f)
                        {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
                        UiGlyph.Draw(e.Graphics,pen,(int)e.Item.Tag<0?"optionsLeft":"optionsRight");
                } finally {e.Graphics.Restore(state);}
                return;
            }
            int left=(int)Math.Ceiling(10*scale),right=(int)Math.Ceiling(28*scale);
            var bounds=new Rectangle(left,0,Math.Max(0,e.Item.Width-left-right),e.Item.Height);
            InterfaceCaption.Draw(e.Graphics,e.Text,e.TextFont,bounds,e.Item.Enabled?Style.Text:DesktopTheme.Current.Disabled);
        }
    }
}
}
