using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton historyButton=new IconButton("history");
    DesktopHistoryWindow historyWindow;
    readonly Dictionary<string,string> historyRomaji=new Dictionary<string,string>(StringComparer.Ordinal);
    CancellationTokenSource historyCopyWork;

    internal static bool MatchesHistoryFilter(VrHistoryEntry entry,int filter) {
        // Retranslating a screenshot can produce a text-only history record.
        // An attached bitmap determines whether it can be reopened, not its source.
        return filter==0||(entry.Source==VrHistorySource.Screenshot)==(filter==2);
    }

    void ToggleDesktopHistory() {
        if(historyWindow!=null) {historyWindow.Close();return;}
        OpenDesktopHistory(false);
    }
    void OpenDesktopHistory(bool shots) {
        CloseTranslationDrawer();
        var panel=new DesktopHistoryWindow(ui,vrHistory,CopyHistoryPart,HistoryReading,
            entry=>ShowDesktopScreenshot(entry.Screenshot,entry.Id),shots);
        historyWindow=panel;
        panel.FormClosed+=(s,e)=>{
            if(historyWindow!=panel) return;
            historyWindow=null;
            if(!resourcesDisposed&&!IsDisposed&&center==null&&ContainsFocus&&historyButton.CanFocus) historyButton.Focus();
        };
        sidePanels.Attach(panel,true,396);
        panel.Show(this);
        sidePanels.Reveal(panel);

    }
    void PositionDesktopHistory() {PositionSidePanels();}
    bool CopyHistoryEntry(VrHistoryEntry entry) {
        romajiCopyTicket=-1;
        return CopyClipboardText(entry.ClipboardText(),"copied","clipboardBusy");
    }
    void CancelHistoryCopy() {
        var pending=historyCopyWork;
        historyCopyWork=null;
        if(pending!=null) pending.Cancel();
    }
    string HistoryReading(string text) {
        string result;
        return historyRomaji.TryGetValue(text,out result)?result:"";
    }
    void CacheHistoryReading(TextReading reading) {
        if(!HasRomaji(reading)||reading.Language!="ja") return;
        if(historyRomaji.Count>=VrHistory.Limit*2&&!historyRomaji.ContainsKey(reading.Text)) historyRomaji.Clear();
        historyRomaji[reading.Text]=reading.Romanization;
    }
    async Task<string> CopyHistoryPart(VrHistoryEntry entry,HistoryCopyPart part) {
        CancelHistoryCopy();
        romajiCopyTicket=-1;
        string value=entry.CopyBody(part);
        if(part==HistoryCopyPart.OriginalRomaji||part==HistoryCopyPart.TranslationRomaji) {
            if(!entry.HasJapanese(part==HistoryCopyPart.OriginalRomaji)) return "romajiCopyUnavailable";
            var cached=readings.FirstOrDefault(item=>HasRomaji(item)&&item.Language=="ja"&&item.Text==value);
            string romanization=cached==null?null:cached.Romanization;
            if(romanization==null&&!historyRomaji.TryGetValue(value,out romanization)) {
                if(!settings.Translation.IsConfigured) return "romajiCopyUnavailable";
                var token=new CancellationTokenSource(TimeSpan.FromSeconds(18));
                historyCopyWork=token;
                try {
                    var result=await api.ReadPronunciations(settings,new[]{new ReadingRequest {side=0,language="ja",text=value}},ui,token.Token);
                    if(resourcesDisposed||token!=historyCopyWork) return "";
                    TextReading reading;
                    if(!result.TryGetValue(0,out reading)||!HasRomaji(reading)) return "romajiCopyUnavailable";
                    romanization=reading.Romanization;
                    CacheHistoryReading(reading);
                    if(historyWindow!=null&&!historyWindow.IsDisposed) historyWindow.ScheduleReadingRefresh();
                } catch(Exception) {
                    return resourcesDisposed||token!=historyCopyWork?"":"romajiCopyUnavailable";
                } finally {
                    if(historyCopyWork==token) historyCopyWork=null;
                    token.Dispose();
                }
            }
            value=JapaneseRomaji.ForClipboard(romanization);
            if(value.Length==0) return "romajiCopyUnavailable";
        }
        return CopyClipboardText(value,"copied","clipboardBusy")?"copied":"clipboardBusy";
    }

    sealed class DesktopHistoryWindow : Form {
        protected override bool ShowWithoutActivation {get {return true;}}
        InterfaceText ui;
        readonly VrHistory history;
        readonly Func<VrHistoryEntry,HistoryCopyPart,Task<string>> copy;
        readonly Func<string,string> reading;
        readonly Action<VrHistoryEntry> open;
        readonly Panel viewport=new Panel {Dock=DockStyle.Fill,TabStop=true,Padding=new Padding(3,2,3,2)};
        readonly FlowLayoutPanel feed=new FlowLayoutPanel {AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        readonly ThemeScrollRail scrollRail;
        readonly Label empty=Style.Label("",12,Style.Muted),feedback=Style.Label("",10,Style.Muted);
        readonly Dictionary<int,HistoryCard> cards=new Dictionary<int,HistoryCard>();
        readonly ToolTip tips=new ToolTip();
        bool fitting;
        int copyRequest;
        bool readingRefreshQueued;
        int scrollOffset;
        int ScrollRange {get {return Math.Max(0,feed.Height+viewport.Padding.Vertical-viewport.ClientSize.Height);}}

        readonly MotionButton[] filters=new MotionButton[3];
        readonly int[] positions=new int[3];
        readonly Label historyTitle;
        readonly IconButton dismiss;
        int filter;
        static readonly string[] filterKeys={"pcAll","pcConversation","hubShot"};
        internal void Localize(InterfaceText text) {
            if(ui==text)return;
            ui=text;Text=historyTitle.Text=viewport.AccessibleName=ui.Get("vrHistoryTitle");
            dismiss.AccessibleName=ui.Get("historyClose");tips.SetToolTip(dismiss,dismiss.AccessibleName);
            empty.Text=ui.Get("vrHistoryEmpty");feedback.Text="";
            foreach(var card in cards.Values)card.Dispose();
            cards.Clear();SetFilter(filter,true);
        }
        void SetFilter(int choice,bool force=false) {
            if(!force&&choice==filter)return;
            positions[filter]=scrollOffset;
            filter=choice;feedback.Text="";
            var theme=DesktopTheme.Current;
            for(int i=0;i<filters.Length;i++){
                var button=filters[i];button.Text=ui.Get(filterKeys[i]);
                button.BackColor=i==choice?theme.Highlight:theme.Button;
                button.ForeColor=i==choice?theme.Accent:theme.Text;
                button.FlatAppearance.BorderColor=i==choice?theme.Accent:theme.Border;
            }
            scrollOffset=0;RefreshCards();SetScroll(positions[choice]);
        }
        internal DesktopHistoryWindow(InterfaceText ui,VrHistory history,Func<VrHistoryEntry,HistoryCopyPart,Task<string>> copy,
            Func<string,string> reading,Action<VrHistoryEntry> open,bool shots=false) {
            filter=shots?2:0;
            this.ui=ui;this.history=history;this.copy=copy;this.reading=reading;this.open=open;
            FormBorderStyle=FormBorderStyle.None;
            PairUi.StyleForm(this);
            Text=ui.Get("vrHistoryTitle");ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12,8,9,10),ColumnCount=2,RowCount=4};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,28));
            var title=historyTitle=Style.Label(Text,14,Style.Text);title.AutoSize=false;title.Dock=DockStyle.Fill;title.TextAlign=ContentAlignment.MiddleLeft;
            root.Controls.Add(title,0,0);
            var close=dismiss=new IconButton("clear") {Borderless=true,AccessibleName=ui.Get("historyClose")};
            close.Click+=(s,e)=>Close();tips.SetToolTip(close,close.AccessibleName);
            root.Controls.Add(close,1,0);
            var strip=new PaintLayout{ColumnCount=3,RowCount=1,Margin=Padding.Empty,Dock=DockStyle.Fill};
            for(int i=0;i<filters.Length;i++){
                int n=i;strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var b=filters[i]=(MotionButton)PairUi.Action(ui.Get(filterKeys[i]),()=>SetFilter(n));
                b.Name="filter-"+n;b.Dock=DockStyle.Fill;b.Margin=new Padding(2,1,2,6);
                b.Font=feedback.Font;strip.Controls.Add(b,i,0);
            }
            root.Controls.Add(strip,0,1);root.SetColumnSpan(strip,2);
            viewport.BackColor=Style.Background;
            viewport.AccessibleName=Text;
            var reader=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            scrollRail=new ThemeScrollRail(ui.Get("verticalScrollbar"),()=>scrollOffset,()=>ScrollRange,
                ()=>viewport.ClientSize.Height,SetScroll,delta=>SetScroll(scrollOffset+ThemeScrollRail.WheelPixels(delta,viewport.ClientSize.Height)));
            reader.Controls.Add(viewport);reader.Controls.Add(scrollRail);
            viewport.Controls.Add(feed);root.Controls.Add(reader,0,2);root.SetColumnSpan(reader,2);
            empty.Text=ui.Get("vrHistoryEmpty");empty.Margin=new Padding(8,12,6,6);
            feed.Controls.Add(empty);
            feedback.AccessibleRole=AccessibleRole.StatusBar;
            feedback.Margin=new Padding(3,5,3,3);
            root.Controls.Add(feedback,0,3);root.SetColumnSpan(feedback,2);
            Controls.Add(root);
            viewport.SizeChanged+=(s,e)=>{FitCards();SetScroll(scrollOffset);};
            history.Changed+=RefreshCards;
            SetFilter(filter,true);
        }

        internal void FocusHistory() {viewport.Focus();}
        internal void FocusEntry(int id) {
            HistoryCard card;
            if(cards.TryGetValue(id,out card)) SetScroll(card.Top);
            FocusHistory();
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
            var entries=history.Entries.Where(entry=>MatchesHistoryFilter(entry,filter)).ToList();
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
                        card=new HistoryCard(ui,CopyCard,open,ShowFocusedCard,tips);cards.Add(entry.Id,card);feed.Controls.Add(card);
                    }
                    card.UpdateEntry(entry,reading);
                    if(feed.Controls.GetChildIndex(card)!=i+1) feed.Controls.SetChildIndex(card,i+1);
                }
                empty.Visible=entries.Count==0;
                FitCards();
            } finally {feed.ResumeLayout(true);}
            viewport.PerformLayout();
            if(anchor!=null&&!anchor.IsDisposed) offset=anchor.Top+within;
            SetScroll(offset);
        }
        internal void ScheduleReadingRefresh() {
            if(readingRefreshQueued||!IsHandleCreated||IsDisposed||Disposing) return;
            readingRefreshQueued=true;
            BeginInvoke((Action)(()=>{
                readingRefreshQueued=false;
                if(IsDisposed||Disposing) return;
                feed.SuspendLayout();
                try {foreach(var card in cards.Values) card.RefreshReadingLabels(reading);}
                finally {feed.ResumeLayout(true);}
                SetScroll(scrollOffset);
            }));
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
        async void CopyCard(VrHistoryEntry entry,HistoryCopyPart part) {
            int ticket=++copyRequest;
            var operation=copy(entry,part);
            if(!operation.IsCompleted) feedback.Text=ui.Get("translating");
            string result=await operation;
            if(!IsDisposed&&ticket==copyRequest) feedback.Text=result.Length==0?"":ui.Get(result);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {history.Changed-=RefreshCards;tips.Dispose();}
            base.Dispose(disposing);
        }

        sealed class HistoryCard : Panel {
            readonly InterfaceText ui;
            readonly Label title=Style.Label("",10,Style.Muted),source=Style.Label("",12,Style.Muted),translation=Style.Label("",13,Style.Text);
            readonly Label romanization=Style.Label("",10,Style.Muted);
            readonly Button screenshot,copyOriginal,copyTranslation,copyRomaji;
            HistoryCopyPart romanPart;
            VrHistoryEntry entry;
            internal HistoryCard(InterfaceText ui,Action<VrHistoryEntry,HistoryCopyPart> copy,Action<VrHistoryEntry> open,Action<HistoryCard> focus,ToolTip tips) {
                this.ui=ui;
                AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;Margin=new Padding(0,0,0,8);
                var surface=new MotionCard {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                    BackColor=Style.Panel,Padding=new Padding(10,6,8,5)};
                Controls.Add(surface);
                var grid=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                    ColumnCount=2,RowCount=7,Margin=Padding.Empty};
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
                for(int row=0;row<7;row++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var labels=new[]{title,Style.Label(ui.Get("editorSource"),9,Style.Muted),source,
                    Style.Label(ui.Get("editorTranslation"),9,Style.Muted),translation,romanization};
                for(int row=0;row<labels.Length;row++) {
                    var label=labels[row];label.UseMnemonic=false;label.Margin=new Padding(4,3,4,3);
                    grid.Controls.Add(label,0,row);
                    if(row==0) grid.SetColumnSpan(label,2);
                }
                copyOriginal=AddCopy(grid,2,ui.Get("listenCopySource"),()=>HistoryCopyPart.Original,copy,focus,tips);
                copyTranslation=AddCopy(grid,4,ui.Get("listenCopyResult"),()=>HistoryCopyPart.Translation,copy,focus,tips);
                copyRomaji=AddCopy(grid,5,ui.Get("pronunciationCopy"),()=>romanPart,copy,focus,tips);
                screenshot=PairUi.Action(ui.Get("captureImage"),()=>{if(entry!=null&&entry.Screenshot!=null) open(entry);});
                screenshot.Anchor=AnchorStyles.Right;
                screenshot.Enter+=(s,e)=>focus(this);
                grid.Controls.Add(screenshot,0,6);
                surface.Controls.Add(grid);
            }
            Button AddCopy(TableLayoutPanel grid,int row,string name,Func<HistoryCopyPart> part,
                Action<VrHistoryEntry,HistoryCopyPart> copy,Action<HistoryCard> focus,ToolTip tips) {
                var button=new IconButton("copy") {AccessibleName=name,MinimumSize=new Size(34,32)};
                tips.SetToolTip(button,name);
                button.Click+=(s,e)=>{if(entry!=null) copy(entry,part());};
                button.Enter+=(s,e)=>focus(this);
                grid.Controls.Add(button,1,row);
                return button;
            }
            internal void UpdateEntry(VrHistoryEntry current,Func<string,string> reading) {
                if(ReferenceEquals(entry,current)) return;
                entry=current;
                title.Text=(entry.Favorite?"★  ":"")+entry.Caption(ui);
                screenshot.Visible=entry.Screenshot!=null;
                source.Text=entry.Original;
                translation.Text=entry.TranslationText(ui);
                copyOriginal.Visible=!String.IsNullOrWhiteSpace(entry.Original);
                copyTranslation.Visible=!String.IsNullOrWhiteSpace(entry.CopyBody(HistoryCopyPart.Translation));
                RefreshReadingLabels(reading);
            }
            internal void RefreshReadingLabels(Func<string,string> reading) {
                if(entry==null) return;
                var part=entry.RomajiPart;
                romanization.Visible=copyRomaji.Visible=part.HasValue;
                if(!part.HasValue) return;
                romanPart=part.Value;
                string label=ui.Get("vrRomaji")+" · "+ui.Get(romanPart==HistoryCopyPart.OriginalRomaji?"editorSource":"editorTranslation");
                string value=reading(entry.CopyBody(romanPart));
                romanization.Text=value.Length==0?label:label+Environment.NewLine+value;
            }
            internal void Fit(int width) {
                if(MinimumSize.Width==width) return;
                MinimumSize=new Size(width,0);MaximumSize=new Size(width,0);
                var limit=new Size(Math.Max(70,width-73),0);
                source.MaximumSize=translation.MaximumSize=romanization.MaximumSize=limit;
            }
        }
    }
}
}
