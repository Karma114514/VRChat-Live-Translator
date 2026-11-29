using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton historyButton=new IconButton("history");
    DesktopHistoryWindow historyWindow;

    void ToggleDesktopHistory() {
        if(historyWindow!=null) {historyWindow.Close();return;}
        var panel=new DesktopHistoryWindow(ui,vrHistory,CopyHistoryEntry);
        historyWindow=panel;
        panel.FormClosed+=(s,e)=>{
            if(historyWindow!=panel) return;
            historyWindow=null;
            if(!resourcesDisposed&&!IsDisposed&&historyButton.CanFocus) historyButton.Focus();
        };
        PositionDesktopHistory();
        panel.Show(this);
        PositionDesktopHistory();
        panel.FocusHistory();
    }
    void PositionDesktopHistory() {
        if(historyWindow==null||WindowState==FormWindowState.Minimized) return;
        historyWindow.Bounds=DesktopHistoryWindow.Beside(VisibleWindowBounds(),Screen.FromControl(this).WorkingArea,DeviceDpi);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct WindowFrame {public int Left,Top,Right,Bottom;}
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out WindowFrame bounds,int size);
    Rectangle VisibleWindowBounds() {
        WindowFrame frame;
        // Form.Bounds also includes the invisible resize border on Windows.
        if(IsHandleCreated&&DwmGetWindowAttribute(Handle,9,out frame,Marshal.SizeOf(typeof(WindowFrame)))==0&&
            frame.Right>frame.Left&&frame.Bottom>frame.Top)
            return Rectangle.FromLTRB(frame.Left,frame.Top,frame.Right,frame.Bottom);
        return Bounds;
    }
    bool CopyHistoryEntry(VrHistoryEntry entry) {
        romajiCopyTicket=-1;
        return CopyClipboardText(entry.ClipboardText(),"copied","clipboardBusy");
    }

    sealed class DesktopHistoryWindow : Form {
        readonly InterfaceText ui;
        readonly VrHistory history;
        readonly Func<VrHistoryEntry,bool> copy;
        readonly Panel viewport=new Panel {Dock=DockStyle.Fill,TabStop=true,Padding=new Padding(3,2,3,2)};
        readonly FlowLayoutPanel feed=new FlowLayoutPanel {AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        readonly ThemeScrollRail scrollRail;
        readonly Label empty=Style.Label("",12,Style.Muted),feedback=Style.Label("",10,Style.Muted);
        readonly Dictionary<int,HistoryCard> cards=new Dictionary<int,HistoryCard>();
        readonly ToolTip tips=new ToolTip();
        bool fitting;
        int scrollOffset;
        int ScrollRange {get {return Math.Max(0,feed.Height+viewport.Padding.Vertical-viewport.ClientSize.Height);}}

        internal DesktopHistoryWindow(InterfaceText ui,VrHistory history,Func<VrHistoryEntry,bool> copy) {
            this.ui=ui;this.history=history;this.copy=copy;
            PairUi.StyleForm(this);
            Text=ui.Get("vrHistoryTitle");ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12,8,9,10),ColumnCount=2,RowCount=3};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,28));
            var title=Style.Label(Text,16,Style.Text);title.Anchor=AnchorStyles.Left;
            root.Controls.Add(title,0,0);
            var close=new IconButton("clear") {Borderless=true,AccessibleName=ui.Get("historyClose")};
            close.Click+=(s,e)=>Close();tips.SetToolTip(close,close.AccessibleName);
            root.Controls.Add(close,1,0);
            viewport.BackColor=Style.Background;
            viewport.AccessibleName=Text;
            var reader=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            scrollRail=new ThemeScrollRail(ui.Get("verticalScrollbar"),()=>scrollOffset,()=>ScrollRange,
                ()=>viewport.ClientSize.Height,SetScroll,delta=>SetScroll(scrollOffset+ThemeScrollRail.WheelPixels(delta,viewport.ClientSize.Height)));
            reader.Controls.Add(viewport);reader.Controls.Add(scrollRail);
            viewport.Controls.Add(feed);root.Controls.Add(reader,0,1);root.SetColumnSpan(reader,2);
            empty.Text=ui.Get("vrHistoryEmpty");empty.Margin=new Padding(8,12,6,6);
            feed.Controls.Add(empty);
            feedback.AccessibleRole=AccessibleRole.StatusBar;
            feedback.Margin=new Padding(3,5,3,3);
            root.Controls.Add(feedback,0,2);root.SetColumnSpan(feedback,2);
            Controls.Add(root);
            viewport.SizeChanged+=(s,e)=>{FitCards();SetScroll(scrollOffset);};
            history.Changed+=RefreshCards;
            RefreshCards();
        }

        internal void FocusHistory() {viewport.Focus();}
        internal static Rectangle Beside(Rectangle owner,Rectangle work,int dpi=96) {
            int desired=(int)Math.Round(396*dpi/96.0),minimum=(int)Math.Round(300*dpi/96.0);
            int available=work.Right-owner.Right;
            int width=Math.Min(work.Width,available>=minimum?Math.Min(available,desired):desired);
            int height=Math.Max(1,Math.Min(owner.Height,work.Height));
            int x=Math.Max(work.Left,Math.Min(owner.Right,work.Right-width));
            int y=Math.Max(work.Top,Math.Min(owner.Top,work.Bottom-height));
            return new Rectangle(x,y,width,height);
        }
        protected override bool ProcessDialogKey(Keys key) {
            if(key==Keys.Escape) {Close();return true;}
            switch(key) {
                case Keys.Up: SetScroll(scrollOffset-40);return true;
                case Keys.Down: SetScroll(scrollOffset+40);return true;
                case Keys.PageUp: SetScroll(scrollOffset-viewport.ClientSize.Height);return true;
                case Keys.PageDown: SetScroll(scrollOffset+viewport.ClientSize.Height);return true;
                case Keys.Home: SetScroll(0);return true;
                case Keys.End: SetScroll(ScrollRange);return true;
                default: return base.ProcessDialogKey(key);
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            ScrollWheel(e);
        }
        void ScrollWheel(MouseEventArgs e) {
            var handled=e as HandledMouseEventArgs;
            if(handled!=null&&handled.Handled) return;
            int lines=SystemInformation.MouseWheelScrollLines;
            if(lines==0) return;
            SetScroll(scrollOffset-e.Delta*(lines<0?viewport.ClientSize.Height:lines*30)/120);
            if(handled!=null) handled.Handled=true;
        }
        void SetScroll(int offset) {
            scrollOffset=Math.Max(0,Math.Min(ScrollRange,offset));
            feed.Location=new Point(viewport.Padding.Left,viewport.Padding.Top-scrollOffset);
            scrollRail.Invalidate();
        }
        void ShowFocusedCard(HistoryCard card) {
            int bottom=card.Bottom+viewport.Padding.Vertical;
            int top=bottom-Math.Max(47,card.Font.Height*2+12);
            if(top<scrollOffset) SetScroll(top);
            else if(bottom>scrollOffset+viewport.ClientSize.Height) SetScroll(bottom-viewport.ClientSize.Height);
        }
        void RefreshCards() {
            int offset=scrollOffset;
            var anchor=offset>0?feed.Controls.OfType<HistoryCard>().FirstOrDefault(card=>card.Bottom>offset):null;
            int within=anchor==null?0:offset-anchor.Top;
            var entries=history.Entries;
            var retained=new HashSet<int>(entries.Select(entry=>entry.Id));
            feed.SuspendLayout();
            try {
                foreach(int id in cards.Keys.Where(id=>!retained.Contains(id)).ToArray()) {
                    var old=cards[id];cards.Remove(id);old.Dispose();
                }
                for(int i=0;i<entries.Count;i++) {
                    var entry=entries[i];
                    HistoryCard card;
                    if(!cards.TryGetValue(entry.Id,out card)) {
                        card=new HistoryCard(ui,CopyCard,ShowFocusedCard,tips);cards.Add(entry.Id,card);feed.Controls.Add(card);
                    }
                    card.UpdateEntry(entry);
                    if(feed.Controls.GetChildIndex(card)!=i+1) feed.Controls.SetChildIndex(card,i+1);
                }
                empty.Visible=entries.Count==0;
                FitCards();
            } finally {feed.ResumeLayout(true);}
            viewport.PerformLayout();
            if(anchor!=null&&!anchor.IsDisposed) offset=anchor.Top+within;
            SetScroll(offset);
        }
        void FitCards() {
            if(fitting) return;
            int width=Math.Max(96,viewport.ClientSize.Width-viewport.Padding.Horizontal-2);
            fitting=true;
            feed.SuspendLayout();
            try {
                feed.MinimumSize=new Size(width,0);feed.MaximumSize=new Size(width,0);
                empty.MaximumSize=new Size(width-16,0);
                foreach(var card in cards.Values) card.Fit(width);
            }
            finally {fitting=false;feed.ResumeLayout(true);}
        }
        void CopyCard(VrHistoryEntry entry) {
            feedback.Text=ui.Get(copy(entry)?"copied":"clipboardBusy");
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {history.Changed-=RefreshCards;tips.Dispose();}
            base.Dispose(disposing);
        }

        sealed class HistoryCard : Panel {
            readonly InterfaceText ui;
            readonly Label title=Style.Label("",10,Style.Muted),source=Style.Label("",12,Style.Muted),translation=Style.Label("",13,Style.Text);
            VrHistoryEntry entry;
            internal HistoryCard(InterfaceText ui,Action<VrHistoryEntry> copy,Action<HistoryCard> focus,ToolTip tips) {
                this.ui=ui;
                AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;Margin=new Padding(0,0,0,8);
                var surface=new MotionCard {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                    BackColor=Style.Panel,Padding=new Padding(10,6,8,5)};
                Controls.Add(surface);
                var grid=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                    ColumnCount=2,RowCount=6,Margin=Padding.Empty};
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
                for(int row=0;row<5;row++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                var labels=new[]{title,Style.Label(ui.Get("editorSource"),9,Style.Muted),source,
                    Style.Label(ui.Get("editorTranslation"),9,Style.Muted),translation};
                for(int row=0;row<labels.Length;row++) {
                    var label=labels[row];label.UseMnemonic=false;label.Margin=new Padding(4,3,4,3);
                    grid.Controls.Add(label,0,row);grid.SetColumnSpan(label,2);
                }
                var button=new IconButton("copy") {AccessibleName=ui.Get("historyCopy")};
                tips.SetToolTip(button,button.AccessibleName);
                button.Click+=(s,e)=>{if(entry!=null) copy(entry);};
                button.Enter+=(s,e)=>focus(this);
                grid.Controls.Add(button,1,5);
                surface.Controls.Add(grid);
            }
            internal void UpdateEntry(VrHistoryEntry current) {
                if(ReferenceEquals(entry,current)) return;
                entry=current;
                title.Text=entry.Caption(ui);
                source.Text=entry.Original;
                translation.Text=entry.TranslationText(ui);
            }
            internal void Fit(int width) {
                if(MinimumSize.Width==width) return;
                MinimumSize=new Size(width,0);MaximumSize=new Size(width,0);
                var limit=new Size(Math.Max(70,width-30),0);
                source.MaximumSize=translation.MaximumSize=limit;
            }
        }
    }
}
}
