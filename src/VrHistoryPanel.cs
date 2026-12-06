using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;

namespace VrLanguage {
internal sealed partial class VrPanel {
    static readonly Rectangle historyButton=new Rectangle(726,12,52,54);
    static readonly Rectangle historyView=new Rectangle(20,80,804,456);
    static readonly Rectangle historyTrack=new Rectangle(842,80,18,456);
    static readonly Rectangle historyTrackHit=new Rectangle(828,80,48,456);
    const int HistoryPadding=12,HistoryHeaderHeight=33,HistoryGap=8,HistoryCopy=35,HistoryImageHeight=40;
    readonly List<HistoryRow> historyRows=new List<HistoryRow>(VrHistory.Limit);
    internal VrHistory History {get;set;}
    internal Func<VrHistoryEntry,bool> CopyHistoryClick;
    internal Func<VrHistoryEntry,HistoryCopyPart,Task<string>> CopyHistoryPartClick;
    VrHistoryEntry pressedHistoryEntry;
    HistoryCopyPart pressedHistoryPart;
    int historyCopyFeedback;
    bool historyOpen,screenshotHistory;
    int historyRevision=-1,historyHeight,historyDragGrip,historyDragY,historyLabelWidth;
    string historyLanguage="";
    float historyScroll;

    sealed class HistoryRow {
        internal readonly VrHistoryEntry Entry;
        internal readonly string Translation;
        internal readonly int Top,OriginalHeight,TranslationHeight;
        internal HistoryRow(VrHistoryEntry entry,string translation,int top,int originalHeight,int translationHeight) {
            Entry=entry;Translation=translation;Top=top;OriginalHeight=originalHeight;TranslationHeight=translationHeight;
        }
        internal int Height {get {return HistoryHeaderHeight+OriginalHeight+HistoryGap+TranslationHeight+HistoryPadding+
            (Entry.Screenshot==null?0:HistoryImageHeight);}}
    }

    void SetHistoryOpen(bool open) {SetHistoryView(open,false);}
    void SetHistoryView(bool open,bool screenshots) {
        historyOpen=open;
        screenshotHistory=open&&screenshots;
        historyScroll=0;
        historyRevision=-1;
        historyRows.Clear();
        historyHeight=0;
        // Input from the previous view must not become a click on the view that replaces it.
        pressed=0;
        pressedHistoryEntry=null;
        historyCopyFeedback++;
        hoveredAction=0;
        hint="";
        paintedChatboxTicket=-1;
        paintedReviseTicket=-1;
        lastPointer=Point.Empty;
        mousePosition.Clear();
        updateNeeded=true;
    }
    int HistoryRange {get {return Math.Max(0,historyHeight-historyView.Height);}}
    int HistoryTextWidth {get {return historyView.Width-HistoryPadding*2-historyLabelWidth-110;}}

    void PrepareHistory(InterfaceText ui) {
        if(historyRevision==History.Revision&&historyLanguage==ui.Code) return;
        // Preserve the same row and position within it as newer results arrive or expand above it.
        var previous=historyScroll>0?historyRows.Find(row=>row.Top+row.Height+HistoryGap>historyScroll):null;
        float within=previous==null?0:historyScroll-previous.Top;
        historyRows.Clear();
        historyRevision=History.Revision;historyLanguage=ui.Code;
        historyHeight=0;
        using(var g=VrText.MeasurementGraphics()) {
            historyLabelWidth=Math.Max(VrText.Measure(g,ui.Get("editorSource"),labelFont,300).Width,
                VrText.Measure(g,ui.Get("editorTranslation"),labelFont,300).Width)+13;
            foreach(var entry in History.Entries) {
                if(SaveWorkspace!=null&&entry.Source!=(screenshotHistory?VrHistorySource.Screenshot:VrHistorySource.Reply)) continue;
                string translation=entry.TranslationText(ui);
                var row=new HistoryRow(entry,translation,historyHeight,HistoryTextHeight(g,entry.Original),HistoryTextHeight(g,translation));
                historyRows.Add(row);
                historyHeight+=row.Height+HistoryGap;
            }
        }
        if(historyRows.Count!=0) historyHeight-=HistoryGap;
        if(previous!=null) {
            var current=historyRows.Find(row=>row.Entry.Id==previous.Entry.Id);
            historyScroll=current==null?HistoryRange:current.Top+Math.Min(within,current.Height+HistoryGap-1);
        }
        historyScroll=Math.Max(0,Math.Min(HistoryRange,historyScroll));
    }
    int HistoryTextHeight(Graphics g,string text) {
        return Math.Max(44,VrText.Measure(g,text,buttonFont,HistoryTextWidth).Height);
    }
    void ScrollHistory(float delta) {
        if(float.IsNaN(delta)||float.IsInfinity(delta)||delta==0) return;
        PrepareHistory(locale());
        SetHistoryScroll(historyScroll+delta);
    }
    void SetHistoryScroll(float offset) {
        float next=Math.Max(0,Math.Min(HistoryRange,offset));
        if((int)next!=(int)historyScroll) updateNeeded=true;
        historyScroll=next;
    }
    Rectangle HistoryThumb() {
        int size=Math.Max(42,historyTrack.Height*historyView.Height/Math.Max(1,historyHeight));
        int travel=historyTrack.Height-size;
        int y=historyTrack.Top+(int)Math.Round(travel*historyScroll/Math.Max(1,HistoryRange));
        return new Rectangle(historyTrack.X,y,historyTrack.Width,size);
    }
    void BeginHistoryTrackDrag(Point point) {
        var thumb=HistoryThumb();
        historyDragGrip=point.Y>=thumb.Top&&point.Y<thumb.Bottom?point.Y-thumb.Top:thumb.Height/2;
        DragHistoryTrack(point.Y);
    }
    void DragHistoryTrack(int y) {
        var thumb=HistoryThumb();
        int travel=historyTrack.Height-thumb.Height;
        if(travel>0) SetHistoryScroll((y-historyTrack.Top-historyDragGrip)*(float)HistoryRange/travel);
    }
    int HitHistory(Point point) {
        if(hideButton.Contains(point)) return HistoryClose;
        HistoryCopyPart part;
        if(HistoryEntryAtCopy(point,out part)!=null) return HistoryCopy;
        if(HistoryEntryAtImage(point)!=null) return HistoryImage;
        if(HistoryRange<=0) return 0;
        if(historyTrackHit.Contains(point)) return HistoryTrack;
        return historyView.Contains(point)?HistoryContent:0;
    }
    static Rectangle HistoryImageArea(HistoryRow row,int y) {
        return new Rectangle(historyView.Right-HistoryPadding-140,y+row.Height-HistoryImageHeight-6,140,HistoryImageHeight);
    }
    VrHistoryEntry HistoryEntryAtImage(Point point) {
        if(!historyView.Contains(point)) return null;
        foreach(var row in historyRows) {
            int y=historyView.Top+row.Top-(int)historyScroll;
            if(row.Entry.Screenshot!=null&&HistoryImageArea(row,y).Contains(point)) return row.Entry;
        }
        return null;
    }
    static Rectangle HistoryPartArea(HistoryRow row,int y,HistoryCopyPart part) {
        bool original=part==HistoryCopyPart.Original||part==HistoryCopyPart.OriginalRomaji;
        bool roman=part==HistoryCopyPart.OriginalRomaji||part==HistoryCopyPart.TranslationRomaji;
        int top=y+HistoryHeaderHeight+(original?0:row.OriginalHeight+HistoryGap);
        return new Rectangle(historyView.Right-HistoryPadding-(roman?106:54),top,50,40);
    }
    static readonly HistoryCopyPart[] historyParts={HistoryCopyPart.Original,HistoryCopyPart.Translation,
        HistoryCopyPart.OriginalRomaji,HistoryCopyPart.TranslationRomaji};
    static bool ShowHistoryPart(VrHistoryEntry entry,HistoryCopyPart part) {
        if(part==HistoryCopyPart.OriginalRomaji||part==HistoryCopyPart.TranslationRomaji)
            return entry.RomajiPart==part;
        return !String.IsNullOrWhiteSpace(entry.CopyBody(part));
    }
    VrHistoryEntry HistoryEntryAtCopy(Point point,out HistoryCopyPart part) {
        part=HistoryCopyPart.Original;
        if(CopyHistoryPartClick==null||!historyView.Contains(point)) return null;
        foreach(var row in historyRows) {
            int y=historyView.Top+row.Top-(int)historyScroll;
            foreach(var type in historyParts)
                if(HistoryPartArea(row,y,type).Contains(point)&&ShowHistoryPart(row.Entry,type)) {part=type;return row.Entry;}
        }
        return null;
    }
    static string HistoryCopyLabel(HistoryCopyPart part) {
        return part==HistoryCopyPart.Original?"listenCopySource":
            part==HistoryCopyPart.Translation?"listenCopyResult":"pronunciationCopy";
    }
    async void CopyVrHistory(VrHistoryEntry entry,HistoryCopyPart part) {
        int ticket=++historyCopyFeedback;
        var operation=CopyHistoryPartClick(entry,part);
        if(!operation.IsCompleted) Hint(locale().Get("translating"));
        string result=await operation;
        if(historyOpen&&ticket==historyCopyFeedback&&result.Length>0) Hint(locale().Get(result));
    }
    void DrawHistory(Graphics g,DesktopTheme theme) {
        var ui=locale();
        PrepareHistory(ui);
        Label(g,screenshotHistory?Word("Screenshot history","截图历史"):ui.Get("vrHistoryTitle"),
            titleFont,theme.Text,new Rectangle(20,12,407,54),false);
        Icon(g,hideButton,"clear",theme,borderless:true);
        HistoryCopyPart hoveredPart;
        string feedback=hint.Length>0?hint:hoveredAction==HistoryCopy&&HistoryEntryAtCopy(lastPointer,out hoveredPart)!=null?
            ui.Get(HistoryCopyLabel(hoveredPart)):"";
        Label(g,feedback,labelFont,theme.Muted,new Rectangle(435,12,335,54),false);
        if(historyRows.Count==0) {
            Surface(g,historyView,theme.Panel,theme.Border,12);
            Label(g,ui.Get("vrHistoryEmpty"),buttonFont,theme.Muted,historyView,true);
            return;
        }
        var saved=g.Save();
        g.SetClip(historyView);
        foreach(var row in historyRows) {
            int y=historyView.Top+row.Top-(int)historyScroll;
            if(y>=historyView.Bottom) break;
            if(y+row.Height<=historyView.Top) continue;
            var area=new Rectangle(historyView.X,y,historyView.Width,row.Height);
            var entry=row.Entry;
            Surface(g,area,theme.Panel,theme.Border,12);
            int left=historyView.Left+HistoryPadding;
            string caption=entry.Caption(ui);
            if(SaveWorkspace!=null&&entry.Source==VrHistorySource.Reply)
                caption+="  ·  "+(entry.Sent?Word("Sent","已发送"):Word("Unsent","未发送"));
            Label(g,(entry.Favorite?"★  ":"")+caption,labelFont,theme.Text,
                new Rectangle(left,y+4,area.Width-HistoryPadding*2,26),false);
            DrawHistoryText(g,ui.Get("editorSource"),entry.Original,left,y+HistoryHeaderHeight,row.OriginalHeight,theme,theme.Muted);
            bool translated=entry.Source!=VrHistorySource.Listening||entry.ListenState==ListenSession.LineState.Translated;
            DrawHistoryText(g,ui.Get("editorTranslation"),row.Translation,left,y+HistoryHeaderHeight+row.OriginalHeight+HistoryGap,
                row.TranslationHeight,theme,translated?theme.Text:theme.Muted);
            if(CopyHistoryPartClick!=null)
                foreach(var part in historyParts)
                    if(ShowHistoryPart(entry,part)) Icon(g,HistoryPartArea(row,y,part),
                        part==HistoryCopyPart.OriginalRomaji||part==HistoryCopyPart.TranslationRomaji?"romaji":"copy",theme);
            if(entry.Screenshot!=null) {
                var button=HistoryImageArea(row,y);
                Surface(g,button,theme.Button,theme.Border,9);
                Label(g,ui.Get("captureImage"),labelFont,theme.Text,button,true);
            }
        }
        g.Restore(saved);
        if(HistoryRange>0) ThemeScrollRail.Draw(g,historyTrack,HistoryThumb(),theme,pressed==HistoryTrack);
    }
    void DrawHistoryText(Graphics g,string label,string text,int left,int top,int height,DesktopTheme theme,Color color) {
        Label(g,label,labelFont,theme.Muted,new Rectangle(left,top,historyLabelWidth-6,buttonFont.Height),false);
        VrText.Draw(g,text,buttonFont,new Rectangle(left+historyLabelWidth,top,HistoryTextWidth,height),color,VrText.Wrapped);
    }
}
}
