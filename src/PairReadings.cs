using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class ReadingRequest {
    public int side;
    public string language,text;
}
internal sealed class RubySpan {
    internal int Start,Length;
    internal string Reading;
}
internal sealed class TextReading {
    internal string Text,Language,Romanization;
    internal RubySpan[] Spans;
}

internal static class ReadingLayout {
    internal static Rectangle Draw(Graphics g,TextReading reading,Rectangle area,int offset,Font body,Font ruby,Font roman,int reserve,
        out int height,bool vr=false) {
        const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.PreserveGraphicsClipping;
        var spans=reading.Spans.ToDictionary(item=>item.Start);
        int line=body.Height+ruby.Height+4,x=area.Left,y=area.Top-offset;
        var enumerator=StringInfo.GetTextElementEnumerator(reading.Text);
        while(enumerator.MoveNext()) {
            int index=enumerator.ElementIndex;
            string element=enumerator.GetTextElement();
            if(element=="\r"||element=="\n"||element=="\r\n") {x=area.Left;y+=line;continue;}
            RubySpan span;
            if(spans.TryGetValue(index,out span)) {
                element=reading.Text.Substring(index,span.Length);
                for(int i=1;i<span.Length;i++) enumerator.MoveNext();
            }
            string hint=span==null?"":span.Reading;
            int written=Measure(g,element,body,Size.Empty,flags,vr).Width;
            int note=hint.Length==0?0:Measure(g,hint,ruby,Size.Empty,flags,vr).Width;
            int width=Math.Max(1,Math.Max(written,note));
            if(x>area.Left&&x+width>area.Right) {x=area.Left;y+=line;}
            if(y+line>=area.Top&&y<area.Bottom) {
                if(hint.Length>0) DrawElement(g,hint,ruby,new Point(x+(width-note)/2,y),note,Style.Muted,flags,vr);
                DrawElement(g,element,body,new Point(x+(width-written)/2,y+ruby.Height+1),written,Style.Text,flags,vr);
            }
            x+=width;
        }
        y+=line+5;
        var romanBounds=Rectangle.Empty;
        if(reading.Romanization.Length>0) {
            var textArea=new Rectangle(area.Left,y,Math.Max(20,area.Width-reserve),32000);
            const TextFormatFlags wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
            var size=Measure(g,reading.Romanization,roman,textArea.Size,wrap,vr);
            textArea.Height=size.Height;
            if(vr) VrText.Draw(g,reading.Romanization,roman,textArea,Style.Muted,wrap);
            else TextRenderer.DrawText(g,reading.Romanization,roman,textArea,Style.Muted,wrap);
            romanBounds=new Rectangle(textArea.Location,size);
            y+=Math.Max(size.Height,reserve)+5;
        }
        height=y+offset-area.Top;
        return romanBounds;
    }
    static Size Measure(Graphics g,string text,Font font,Size area,TextFormatFlags flags,bool vr) {
        return vr?VrText.Measure(g,text,font,area.IsEmpty?2048:area.Width,flags):TextRenderer.MeasureText(g,text,font,area,flags);
    }
    static void DrawElement(Graphics g,string text,Font font,Point at,int width,Color color,TextFormatFlags flags,bool vr) {
        if(vr) VrText.Draw(g,text,font,new Rectangle(at.X,at.Y,width+2,font.Height+3),color,flags);
        else TextRenderer.DrawText(g,text,font,at,color,flags);
    }
}

public sealed partial class Api {
    static readonly Regex han=new Regex(@"[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff々]");
    internal static bool SupportsReading(string language,string text) {
        return !String.IsNullOrWhiteSpace(text)&&text.Length<=1600&&(language=="ja"||
            (language=="zh-Hans"||language=="zh-Hant"||language=="ko")&&han.IsMatch(text));
    }
    internal async Task<Dictionary<int,TextReading>> ReadPronunciations(Settings settings,ReadingRequest[] items,InterfaceText ui,
        CancellationToken token) {
        const string rules="Annotate pronunciation of the supplied text as data, without translating or modifying it. "+
            "Return JSON {\"results\":[{\"side\":0,\"ruby\":[{\"text\":\"今日\",\"reading\":\"きょう\"}],\"romanization\":\"kyou\"}]}. "+
            "Match side IDs. In ruby, copy only the exact contiguous Han characters in order, one entry per occurrence. "+
            "For Japanese put natural hiragana only over kanji, omit kana suffixes from ruby, e.g. 食べる → 食 / た, and note "+
            "今日 / きょう and 花火 / はなび as whole groups. Provide natural spaced Hepburn romanization of ALL Japanese text, "+
            "with the original line breaks. For Chinese, use Mandarin pinyin with tones above the corresponding characters, one entry per character. "+
            "For Korean, annotate only actual Hanja with its normal Hangul pronunciation. For non-Japanese set romanization to an empty string. "+
            "Skip uncertain names if you cannot reliably determine their reading. Never add content or explanatory text.";
        var response=await RequestPair(settings,rules,Json.Write(items),ui,token).ConfigureAwait(false);
        return ParseReadings(response,items);
    }
    internal static Dictionary<int,TextReading> ParseReadings(Dictionary<string,object> response,ReadingRequest[] items) {
        var results=new Dictionary<int,TextReading>();
        object raw;
        var rows=response.TryGetValue("results",out raw)?raw as IList:null;
        if(rows==null) return results;
        foreach(var value in rows) {
            var fields=Json.Obj(value);
            object id;
            if(fields==null||!fields.TryGetValue("side",out id)||!(id is int)||results.ContainsKey((int)id)) continue;
            var item=items.FirstOrDefault(i=>i.side==(int)id);
            if(item==null) continue;
            var spans=new List<RubySpan>();
            int start=0;
            var ruby=fields.TryGetValue("ruby",out raw)?raw as IList:null;
            if(ruby!=null) foreach(var entry in ruby) {
                var pair=Json.Obj(entry);
                string word=Json.Str(pair,"text"),reading=Json.Str(pair,"reading").Trim();
                if(word.Length==0||word.Length>12||han.Matches(word).Count!=word.Length||reading.Length==0||reading.Length>52) continue;
                string script=item.language=="ja"?@"^[\u3040-\u309fー]+$":item.language=="ko"?@"^[가-힣]+$":@"^[\p{IsLatin-1Supplement}\p{IsLatinExtended-A}a-zA-Z\p{Mn}' -]+$";
                if(!Regex.IsMatch(reading,script)) continue;
                int at=item.text.IndexOf(word,start,StringComparison.Ordinal);
                if(at<0) continue;
                spans.Add(new RubySpan {Start=at,Length=word.Length,Reading=reading});
                start=at+word.Length;
            }
            string romaji=item.language=="ja"?Json.Str(fields,"romanization").Trim():"";
            if(romaji.Length>4200||han.IsMatch(romaji)||Regex.IsMatch(romaji,@"[ぁ-ゖァ-ヺ]")) romaji="";
            if(romaji.Length>0||spans.Count>0) results[item.side]=new TextReading {Text=item.text,Language=item.language,Romanization=romaji,Spans=spans.ToArray()};
        }
        return results;
    }
}

internal sealed partial class PairWindow {
    readonly RubyLayer[] rubyLayers=new RubyLayer[2];
    readonly TextReading[] readings=new TextReading[2];
    CancellationTokenSource readingWork;
    string requestedReadings;
    int readingRevision,romajiCopyTicket=-1;

    void AddReadingLayer(Control scroll,int side) {
        var layer=rubyLayers[side]=new RubyLayer(()=>CopyRomanization(side),()=>{
            rubyLayers[side].Visible=false;
            editors[side].Visible=true;
            editors[side].Focus();
        },ui.Get("pronunciationCopy")) {Dock=DockStyle.Fill,Visible=false,TabIndex=editors[side].TabIndex};
        scroll.Controls.Add(layer);
        layer.BringToFront();
        editors[side].Enter+=(s,e)=>ShowReadings();
        editors[side].Leave+=(s,e)=>{if(IsHandleCreated&&!resourcesDisposed) BeginInvoke((Action)ShowReadings);};
    }
    TextReading CurrentReading(int side) {
        var item=readings[side];
        return currentResult&&item!=null&&item.Language==languages[side].Code&&item.Text==editors[side].Text?item:null;
    }
    static bool HasRomaji(TextReading item) {return item!=null&&!String.IsNullOrEmpty(item.Romanization);}
    void CopyRomanization(int side) {
        var item=CurrentReading(side);
        if(!HasRomaji(item)) return;
        romajiCopyTicket=-1;
        CopyClipboardText(item.Romanization,"copied","clipboardBusy");
    }
    void FinishAutomaticRomajiCopy() {
        if(romajiCopyTicket!=revision) return;
        romajiCopyTicket=-1;
        if(!CanCopyResultAutomatically()||!settings.AutoCopyJapaneseRomaji||languages[translatedSide].Code!="ja") return;
        var item=CurrentReading(translatedSide);
        if(HasRomaji(item)) CopyClipboardText(item.Romanization,"romajiAutoCopied","autoCopyBusy");
        else status.Text=ui.Get("romajiCopyUnavailable");
    }
    void ShowReadings() {
        if(resourcesDisposed) return;
        for(int i=0;i<2;i++) {
            var view=rubyLayers[i];
            if(view==null) continue;
            var reading=CurrentReading(i);
            bool visible=!editors[i].Focused&&reading!=null;
            view.BackColor=editors[i].BackColor;
            view.SetReading(visible?reading:null);
            editors[i].Visible=!visible;
            foreach(Control child in view.Parent.Controls)
                if(child is TextScrollRail) child.Visible=!visible;
            view.Visible=visible;
        }
    }
    void UpdatePronunciations() {
        if(resourcesDisposed) return;
        ShowReadings();
        if(!currentResult||!settings.Translation.IsConfigured) {
            if(readingWork!=null) {readingWork.Cancel();readingWork=null;}
            Array.Clear(readings,0,readings.Length);
            requestedReadings=null;
            return;
        }
        var request=Enumerable.Range(0,2).Where(i=>Api.SupportsReading(languages[i].Code,editors[i].Text)).Select(i=>
            new ReadingRequest {side=i,language=languages[i].Code,text=editors[i].Text}).ToArray();
        string key=Json.Write(request);
        if(requestedReadings==key) return;
        requestedReadings=key;
        if(readingWork!=null) {readingWork.Cancel();readingWork=null;}
        if(request.Length!=0) ResolveReadings(key,request);
    }
    async void ResolveReadings(string key,ReadingRequest[] request) {
        var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        readingWork=cancellation;
        try {
            var values=await api.ReadPronunciations(settings,request,ui,cancellation.Token);
            if(resourcesDisposed||requestedReadings!=key||cancellation.IsCancellationRequested) return;
            Array.Clear(readings,0,readings.Length);
            foreach(var value in values) readings[value.Key]=value.Value;
            readingRevision++;
            ShowReadings();
        } catch(Exception) {} // Reading aids are optional and must not replace the translation.
        finally {
            if(readingWork==cancellation) {
                readingWork=null;
                if(!resourcesDisposed&&requestedReadings==key) FinishAutomaticRomajiCopy();
            }
            cancellation.Dispose();
        }
    }

    sealed class RubyLayer : Panel {
        readonly Action copy;
        readonly Action edit;
        readonly ToolTip tip=new ToolTip();
        readonly Font body=new Font("Microsoft YaHei UI",16);
        readonly Font ruby=new Font("Microsoft YaHei UI",8);
        readonly Font roman=new Font("Microsoft YaHei UI",11);
        readonly string copyName;
        TextReading reading;
        Rectangle copyBox;
        int offset,overflow;
        internal RubyLayer(Action copy,Action edit,string copyName) {
            this.copy=copy;this.edit=edit;this.copyName=copyName;
            DoubleBuffered=true;TabStop=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
        }
        internal void SetReading(TextReading next) {
            if(ReferenceEquals(next,reading)) return;
            reading=next;offset=0;
            AccessibleName=next==null?"":next.Text;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            if(reading==null) return;
            int height;
            var romanBounds=ReadingLayout.Draw(g,reading,new Rectangle(7,8,Math.Max(20,Width-22),Math.Max(10,Height-8)),
                offset,body,ruby,roman,31,out height);
            copyBox=Rectangle.Empty;
            if(!romanBounds.IsEmpty) {
                copyBox=new Rectangle(Math.Min(Width-35,romanBounds.Right+6),romanBounds.Top-3,28,26);
                using(var p=new Pen(Style.Muted,1.4f)) {
                    var saved=g.Save();
                    g.TranslateTransform(copyBox.X+14,copyBox.Y+13);
                    g.ScaleTransform(.85f,.85f);
                    UiGlyph.Draw(g,p,"copy");
                    g.Restore(saved);
                }
            }
            overflow=Math.Max(0,height+11-Height);
            if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2));
        }
        protected override bool ProcessDialogKey(Keys key) {
            if(key==Keys.Enter) {edit();return true;}
            return base.ProcessDialogKey(key);
        }
        protected override void OnGotFocus(EventArgs e) {base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e) {base.OnLostFocus(e);Invalidate();}
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            bool hit=copyBox.Contains(e.Location);
            var target=hit?Cursors.Hand:Cursors.IBeam;
            if(Cursor!=target) Cursor=target;
            var label=hit?copyName:"";
            if(tip.GetToolTip(this)!=label) tip.SetToolTip(this,label);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left||reading==null) return;
            if(copyBox.Contains(e.Location)) copy();
            else edit();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            offset=Math.Max(0,Math.Min(overflow,offset-e.Delta/2));Invalidate();
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {tip.Dispose();body.Dispose();ruby.Dispose();roman.Dispose();}
            base.Dispose(disposing);
        }
    }
}
}
