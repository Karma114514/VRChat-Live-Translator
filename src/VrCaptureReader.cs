using System;
using System.Collections.Generic;
using System.Drawing;

namespace VrLanguage {
internal sealed class VrCaptureReader {
    internal static readonly Rectangle Toggle=new Rectangle(532,12,214,54);
    internal static readonly Rectangle TextArea=new Rectangle(37,119,786,383);
    internal static readonly Rectangle TrackHit=new Rectangle(826,110,37,401);
    static readonly Rectangle track=new Rectangle(839,119,12,383);
    static readonly Rectangle card=new Rectangle(16,79,848,465);
    readonly List<Row> rows=new List<Row>();
    readonly Font bodyFont,labelFont;
    readonly string language;
    int height,thumbGrip;
    float scroll;
    bool hover,hoverTarget;
    long changedAt;
    internal float ScrollOffset {get {return scroll;}}
    internal int ScrollRange {get {return Math.Max(0,height-TextArea.Height);}}
    internal bool ShowsTranslation(bool pinned) {return pinned||hover;}

    sealed class Row {
        internal readonly string Original,Translation;
        internal readonly int Top,Height;
        internal readonly bool Caption;
        internal Row(string original,string translation,int top,int height,bool caption) {
            Original=original;Translation=translation;Top=top;Height=height;Caption=caption;
        }
    }

    internal VrCaptureReader(VrCaptureResult result,Font bodyFont,Font labelFont,string other) {
        this.bodyFont=bodyFont;this.labelFont=labelFont;language=result.Language;
        using(var g=VrText.MeasurementGraphics())
            foreach(var block in result.Blocks) {
                if(block.StartsOther) {height+=14;Add(g,other,other,labelFont,true);}
                else if(block.StartsGroup) height+=14;
                Add(g,block.Original,block.Translation,bodyFont,false);
            }
    }
    void Add(Graphics g,string original,string translated,Font font,bool caption) {
        int lineHeight=Math.Max(font.Height,Math.Max(VrText.Measure(g,original,font,TextArea.Width).Height,
            VrText.Measure(g,translated,font,TextArea.Width).Height));
        rows.Add(new Row(original,translated,height,lineHeight,caption));
        height+=lineHeight+5;
    }

    internal void Aim(bool inside,long now) {
        if(inside==hoverTarget) return;
        hoverTarget=inside;changedAt=now;
    }
    internal bool UpdateHover(long now) {
        if(hover==hoverTarget||now-changedAt<(hoverTarget?125:165)) return false;
        hover=hoverTarget;
        return true;
    }
    internal bool Scroll(float delta) {return SetScroll(scroll+delta);}
    bool SetScroll(float next) {
        if(Single.IsNaN(next)) return false;
        next=Math.Max(0,Math.Min(ScrollRange,next));
        if(Math.Abs(next-scroll)<.01f) return false;
        scroll=next;
        return true;
    }
    Rectangle Thumb() {
        int thumbHeight=Math.Max(42,track.Height*TextArea.Height/Math.Max(height,TextArea.Height));
        int y=track.Top+(ScrollRange==0?0:(int)(scroll*(track.Height-thumbHeight)/ScrollRange));
        return new Rectangle(track.Left,y,track.Width,thumbHeight);
    }
    internal bool BeginTrack(Point point) {
        var thumb=Thumb();
        thumbGrip=point.Y>=thumb.Top&&point.Y<thumb.Bottom?point.Y-thumb.Top:thumb.Height/2;
        return DragTrack(point.Y);
    }
    internal bool DragTrack(int y) {
        int travel=track.Height-Thumb().Height;
        return travel>0&&SetScroll((y-track.Top-thumbGrip)*(float)ScrollRange/travel);
    }

    internal void Draw(Graphics g,DesktopTheme theme,bool pinned,InterfaceText ui,int headerRight) {
        bool translated=ShowsTranslation(pinned);
        VrPanel.Surface(g,card,theme.Panel,theme.Border,12);
        VrPanel.Label(g,translated?ui.Get("editorTranslation")+" · "+language:ui.Get("editorSource"),labelFont,theme.Muted,
            new Rectangle(TextArea.Left,83,headerRight-TextArea.Left,31),false);
        var clip=g.Save();
        g.SetClip(TextArea);
        foreach(var row in rows) {
            int y=TextArea.Top+row.Top-(int)scroll;
            if(y>=TextArea.Bottom) break;
            if(y+row.Height<=TextArea.Top) continue;
            VrText.Draw(g,translated?row.Translation:row.Original,row.Caption?labelFont:bodyFont,
                new Rectangle(TextArea.Left,y,TextArea.Width,row.Height),row.Caption?theme.Muted:theme.Text,VrText.Wrapped);
        }
        g.Restore(clip);
        if(ScrollRange>0) ThemeScrollRail.Draw(g,track,Thumb(),theme,false);
    }
}
}
