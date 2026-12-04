using System;
using System.Collections.Generic;
using System.Drawing;

namespace VrLanguage {
internal sealed partial class VrPanel {
    static readonly Rectangle historyButton=new Rectangle(726,12,52,54);
    static readonly Rectangle historyView=new Rectangle(20,80,804,456);
    static readonly Rectangle historyTrack=new Rectangle(842,80,18,456);
    static readonly Rectangle historyTrackHit=new Rectangle(828,80,48,456);
    const int HistoryPadding=12,HistoryHeaderHeight=33,HistoryGap=8,HistoryCopy=35,HistoryCopyHeight=40;
    readonly List<HistoryRow> historyRows=new List<HistoryRow>(VrHistory.Limit);
    internal VrHistory History {get;set;}
    internal Func<VrHistoryEntry,bool> CopyHistoryClick;
    VrHistoryEntry pressedHistoryEntry;
    bool historyOpen;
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
        internal int Height {get {return HistoryHeaderHeight+OriginalHeight+HistoryGap+TranslationHeight+HistoryCopyHeight+HistoryPadding;}}
    }

    void SetHistoryOpen(bool open) {
        historyOpen=open;
        historyScroll=0;
        historyRevision=-1;
        historyRows.Clear();
        historyHeight=0;
        // Input from the previous view must not become a click on the view that replaces it.
        pressed=0;
        pressedHistoryEntry=null;
        hoveredAction=0;
        hint="";
        paintedChatboxTicket=-1;
        paintedReviseTicket=-1;
        lastPointer=Point.Empty;
        mousePosition.Clear();
        updateNeeded=true;
    }
    int HistoryRange {get {return Math.Max(0,historyHeight-historyView.Height);}}
    int HistoryTextWidth {get {return historyView.Width-HistoryPadding*2-historyLabelWidth;}}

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
        return Math.Max(buttonFont.Height,VrText.Measure(g,text,buttonFont,HistoryTextWidth).Height);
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
        if(HistoryEntryAtCopy(point)!=null) return HistoryCopy;
        if(HistoryEntryAtImage(point)!=null) return HistoryImage;
        if(HistoryRange<=0) return 0;
        if(historyTrackHit.Contains(point)) return HistoryTrack;
        return historyView.Contains(point)?HistoryContent:0;
    }
    static Rectangle HistoryCopyArea(HistoryRow row,int y) {
        return new Rectangle(historyView.Right-HistoryPadding-54,y+row.Height-HistoryCopyHeight-6,54,HistoryCopyHeight);
    }
    static Rectangle HistoryImageArea(HistoryRow row,int y) {
        var copy=HistoryCopyArea(row,y);
        return new Rectangle(copy.Left-150,copy.Top,140,copy.Height);
    }
    VrHistoryEntry HistoryEntryAtImage(Point point) {
        if(!historyView.Contains(point)) return null;
        foreach(var row in historyRows) {
            int y=historyView.Top+row.Top-(int)historyScroll;
            if(row.Entry.Screenshot!=null&&HistoryImageArea(row,y).Contains(point)) return row.Entry;
        }
        return null;
    }
    VrHistoryEntry HistoryEntryAtCopy(Point point) {
        if(CopyHistoryClick==null||!historyView.Contains(point)) return null;
        foreach(var row in historyRows) {
            int y=historyView.Top+row.Top-(int)historyScroll;
            if(HistoryCopyArea(row,y).Contains(point)) return row.Entry;
        }
        return null;
    }
    void DrawHistory(Graphics g,DesktopTheme theme) {
        var ui=locale();
        PrepareHistory(ui);
        Label(g,ui.Get("vrHistoryTitle"),titleFont,theme.Text,new Rectangle(20,12,407,54),false);
        Icon(g,hideButton,"clear",theme,borderless:true);
        string feedback=hint.Length>0?hint:hoveredAction==HistoryCopy?ui.Get("historyCopy"):"";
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
            Label(g,(entry.Favorite?"★  ":"")+entry.Caption(ui),labelFont,theme.Text,
                new Rectangle(left,y+4,area.Width-HistoryPadding*2,26),false);
            DrawHistoryText(g,ui.Get("editorSource"),entry.Original,left,y+HistoryHeaderHeight,row.OriginalHeight,theme,theme.Muted);
            bool translated=entry.Source!=VrHistorySource.Listening||entry.ListenState==ListenSession.LineState.Translated;
            DrawHistoryText(g,ui.Get("editorTranslation"),row.Translation,left,y+HistoryHeaderHeight+row.OriginalHeight+HistoryGap,
                row.TranslationHeight,theme,translated?theme.Text:theme.Muted);
            if(CopyHistoryClick!=null) Icon(g,HistoryCopyArea(row,y),"copy",theme);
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
