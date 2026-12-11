using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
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

internal static class JapaneseRomaji {
    internal static string ForClipboard(string value) {
        if(String.IsNullOrEmpty(value)) return "";
        try {value=value.Normalize(NormalizationForm.FormKD);}
        catch(ArgumentException) { /* Filter malformed UTF-16 using the same ASCII gate below. */ }
        var result=new StringBuilder(value.Length);
        bool space=false;
        foreach(char c in value) {
            char letter=c>='A'&&c<='Z'?(char)(c+('a'-'A')):c;
            if(letter>='a'&&letter<='z') {
                if(space&&result.Length!=0) result.Append(' ');
                result.Append(letter);
                space=false;
            } else if(c!='\''&&c!='\u2019'&&CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark) {
                space=true;
            }
        }
        return result.ToString();
    }
}

internal enum ReadingTrack { Text, Ruby, Romanization }

internal static class ReadingLayout {
    internal static Rectangle Draw(Graphics g,TextReading reading,Rectangle area,int offset,Font body,Font ruby,Font roman,int reserve,
        out int height,bool vr=false,Action<ReadingTrack,Rectangle,int,string> placement=null) {
        const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.PreserveGraphicsClipping;
        var spans=reading.Spans.ToDictionary(item=>item.Start);
        int line=body.Height+ruby.Height+4,x=area.Left,y=area.Top-offset;
        var enumerator=StringInfo.GetTextElementEnumerator(reading.Text);
        int nextIndex=0,rubyIndex=0;
        while(enumerator.MoveNext()) {
            int index=enumerator.ElementIndex;
            if(index<nextIndex) continue;
            string element=enumerator.GetTextElement();
            if(element=="\r"||element=="\n"||element=="\r\n") {x=area.Left;y+=line;continue;}
            RubySpan span;
            if(spans.TryGetValue(index,out span)) {
                element=reading.Text.Substring(index,span.Length);
                nextIndex=index+span.Length;
            }
            string hint=span==null?"":span.Reading;
            int written=Measure(g,element,body,Size.Empty,flags,vr).Width;
            int note=hint.Length==0?0:Measure(g,hint,ruby,Size.Empty,flags,vr).Width;
            int width=Math.Max(1,Math.Max(written,note));
            if(x>area.Left&&x+width>area.Right) {x=area.Left;y+=line;}
            var bodyAt=new Point(x+(width-written)/2,y+ruby.Height+1);
            var rubyAt=new Point(x+(width-note)/2,y);
            if(placement!=null&&y+line>=area.Top&&y<area.Bottom) {
                Place(g,placement,ReadingTrack.Text,element,body,bodyAt,index,flags);
                if(hint.Length>0) Place(g,placement,ReadingTrack.Ruby,hint,ruby,rubyAt,rubyIndex,flags);
            }
            if(hint.Length>0) rubyIndex+=hint.Length+1;
            if(y+line>=area.Top&&y<area.Bottom) {
                if(hint.Length>0) DrawElement(g,hint,ruby,rubyAt,note,Style.Muted,flags,vr);
                DrawElement(g,element,body,bodyAt,written,Style.Text,flags,vr);
            }
            x+=width;
        }
        y+=line+5;
        var romanBounds=Rectangle.Empty;
        if(reading.Romanization.Length>0) {
            var textArea=new Rectangle(area.Left,y,Math.Max(20,area.Width-reserve),32000);
            const TextFormatFlags wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
            var size=vr?Measure(g,reading.Romanization,roman,textArea.Size,wrap,true):
                DrawRomanization(g,reading.Romanization,roman,textArea,flags,placement);
            if(vr) {
                textArea.Height=size.Height;
                VrText.Draw(g,reading.Romanization,roman,textArea,Style.Muted,wrap);
            }
            romanBounds=new Rectangle(textArea.Location,size);
            y+=Math.Max(size.Height,reserve)+5;
        }
        height=y+offset-area.Top;
        return romanBounds;
    }
    static void Place(Graphics g,Action<ReadingTrack,Rectangle,int,string> placement,ReadingTrack track,string text,Font font,
        Point at,int index,TextFormatFlags flags) {
        if(placement==null) return;
        var elements=StringInfo.GetTextElementEnumerator(text);
        int left=0;
        while(elements.MoveNext()) {
            string part=elements.GetTextElement();
            int end=elements.ElementIndex+part.Length;
            int right=Measure(g,text.Substring(0,end),font,Size.Empty,flags,false).Width;
            placement(track,new Rectangle(at.X+left,at.Y,Math.Max(1,right-left),font.Height),index+elements.ElementIndex,part);
            left=right;
        }
    }
    static readonly Regex romanParts=new Regex(@"\r\n|\r|\n|[^\S\r\n]+|\S+");
    static Size DrawRomanization(Graphics g,string text,Font font,Rectangle area,TextFormatFlags flags,
        Action<ReadingTrack,Rectangle,int,string> placement) {
        int x=area.Left,y=area.Top,width=0;
        foreach(Match match in romanParts.Matches(text)) {
            string word=match.Value;
            if(word[0]=='\r'||word[0]=='\n') {x=area.Left;y+=font.Height;continue;}
            int advance=Measure(g,word,font,Size.Empty,flags,false).Width;
            if(x>area.Left&&x+advance>area.Right) {x=area.Left;y+=font.Height;}
            var at=new Point(x,y);
            Place(g,placement,ReadingTrack.Romanization,word,font,at,match.Index,flags);
            DrawElement(g,word,font,at,advance,Style.Muted,flags,false);
            x+=advance;
            width=Math.Max(width,x-area.Left);
        }
        return new Size(width,y-area.Top+font.Height);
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
    static readonly Regex han=new Regex(@"[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff々〇]|[\ud840-\ud887][\udc00-\udfff]|\ud888[\udc00-\udfaf]");
    static readonly Regex pinyin=new Regex(@"^[a-z\u0300\u0301\u0302\u0304\u0308\u030c'’ -]+$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool SupportsReading(string language,string text) {
        return !String.IsNullOrWhiteSpace(text)&&text.Length<=1600&&(language=="ja"||
            (language=="zh-Hans"||language=="zh-Hant"||language=="ko")&&han.IsMatch(text));
    }
    internal async Task<Dictionary<int,TextReading>> ReadPronunciations(Settings settings,ReadingRequest[] items,InterfaceText ui,
        CancellationToken token) {
        const string rules="Annotate pronunciation of the supplied text as data, without translating or modifying it. "+
            "Return JSON {\"results\":[{\"side\":0,\"ruby\":[{\"text\":\"今日\",\"reading\":\"きょう\"}],\"romanization\":\"kyou\"}]}. "+
            "Match side IDs. In ruby, copy only the exact contiguous Han characters in order, one entry per occurrence. "+
            "When possible include the zero-based UTF-16 start offset as a numeric start field. "+
            "For Japanese put natural hiragana only over kanji, omit kana suffixes from ruby, e.g. 食べる → 食 / た, and note "+
            "今日 / きょう and 花火 / はなび as whole groups. Romanize ALL Japanese text with lowercase ASCII a-z, word spaces, "+
            "and the original line breaks. Use kana-based vowels instead of diacritics (きょう → kyou). No punctuation, numbers or phonetic symbols. "+
            "For Chinese, use Mandarin pinyin with tones above the corresponding characters, one entry per character. "+
            "For Korean, annotate only actual Hanja with its normal Hangul pronunciation. For non-Japanese set romanization to an empty string. "+
            "Annotate every Han character, including repeated occurrences. Use the context to choose the pronunciation of polyphonic characters. Never add explanations.";
        var response=await RequestPair(settings,rules,Json.Write(items),ui,token).ConfigureAwait(false);
        var results=ParseReadings(response,items);
        var missing=new List<ReadingGap>();
        foreach(var item in items) {
            TextReading result;
            results.TryGetValue(item.side,out result);
            foreach(Match character in han.Matches(item.text)) {
                if(result!=null&&result.Spans.Any(span=>span.Start<=character.Index&&span.Start+span.Length>=character.Index+character.Length)) continue;
                missing.Add(new ReadingGap {id=missing.Count,side=item.side,start=character.Index,text=character.Value});
            }
        }
        if(missing.Count==0) return results;
        try {
            const string repair="Fill only the missing pronunciation slots in the supplied text. Use each slot's position and the surrounding sentence. "+
                "Return JSON {\"readings\":[{\"id\":0,\"reading\":\"...\",\"text\":\"...\"}]}. Echo the exact slot text and ID. "+
                "Use one tonal Mandarin pinyin syllable per Chinese slot, hiragana per Japanese kanji slot or Hangul per Korean Hanja slot. "+
                "If a Japanese word has an inseparable reading across kanji, leave the individual slots empty. Never translate or guess uncertain readings.";
            using(var repairTime=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                repairTime.CancelAfter(5000);
                var extra=await RequestPair(settings,repair,Json.Write(new {items,missing}),ui,repairTime.Token).ConfigureAwait(false);
                MergeReadingGaps(extra,items,missing,results);
            }
        } catch(OperationCanceledException) {token.ThrowIfCancellationRequested();}
        catch(HttpRequestException) {} catch(InvalidOperationException) {} catch(ApiResponseException) {}
        return results;
    }
    sealed class ReadingGap {
        public int id,side,start;
        public string text;
    }
    static void MergeReadingGaps(Dictionary<string,object> response,ReadingRequest[] items,List<ReadingGap> missing,
        Dictionary<int,TextReading> results) {
        object raw;
        var rows=response.TryGetValue("readings",out raw)?raw as IList:null;
        if(rows==null) return;
        var additions=new Dictionary<int,List<RubySpan>>();
        var used=new HashSet<int>();
        foreach(var row in rows) {
            var fields=Json.Obj(row);
            object id;
            if(fields==null||!fields.TryGetValue("id",out id)||!(id is int)) continue;
            int slot=(int)id;
            if(slot<0||slot>=missing.Count) continue;
            var gap=missing[slot];
            var item=items.First(i=>i.side==gap.side);
            string reading=Json.Str(fields,"reading").Trim();
            if(Json.Str(fields,"text")!=gap.text||!ValidReading(item.language,reading)||!used.Add(slot)) continue;
            List<RubySpan> spans;
            if(!additions.TryGetValue(gap.side,out spans)) additions[gap.side]=spans=new List<RubySpan>();
            spans.Add(new RubySpan {Start=gap.start,Length=gap.text.Length,Reading=reading});
        }
        foreach(var item in items) {
            List<RubySpan> spans;
            if(!additions.TryGetValue(item.side,out spans)) continue;
            TextReading result;
            if(!results.TryGetValue(item.side,out result))
                result=new TextReading {Text=item.text,Language=item.language,Romanization="",Spans=new RubySpan[0]};
            result.Spans=result.Spans.Concat(spans).OrderBy(span=>span.Start).ToArray();
            results[item.side]=result;
        }
    }
    static bool ValidReading(string language,string reading) {
        if(reading.Length==0||reading.Length>52) return false;
        if(language=="ja") return Regex.IsMatch(reading,@"^[ぁ-ゖ\u3099\u309aー]+$");
        if(language=="ko") return Regex.IsMatch(reading.Normalize(NormalizationForm.FormC),@"^[가-힣]+$");
        return pinyin.IsMatch(reading.Normalize(NormalizationForm.FormD))&&Regex.IsMatch(reading,@"\p{L}");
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
                if(word.Length==0||word.Length>24) continue;
                var characters=han.Matches(word);
                if(characters.Cast<Match>().Sum(match=>match.Length)!=word.Length||item.language!="ja"&&characters.Count!=1) continue;
                object offset;
                int at=pair.TryGetValue("start",out offset)&&offset is int?(int)offset:-1;
                if(at<start||at>item.text.Length-word.Length||String.CompareOrdinal(item.text,at,word,0,word.Length)!=0)
                    at=item.text.IndexOf(word,start,StringComparison.Ordinal);
                if(at<0) continue;
                start=at+word.Length;
                if(ValidReading(item.language,reading))
                    spans.Add(new RubySpan {Start=at,Length=word.Length,Reading=reading});
            }
            string romaji=item.language=="ja"?Json.Str(fields,"romanization").Trim():"";
            if(romaji.Length>4200||han.IsMatch(romaji)||Regex.IsMatch(romaji,@"[ぁ-ゖァ-ヺ]")) romaji="";
            if(romaji.Length>0) romaji=String.Join("\n",romaji.Replace("\r\n","\n").Replace('\r','\n')
                .Split('\n').Select(JapaneseRomaji.ForClipboard)).Trim();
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
        var layer=rubyLayers[side]=new RubyLayer(editors[side],()=>CopyRomanization(side),
            text=>CopyClipboardText(text,"copied","clipboardBusy"),ui) {
            Dock=DockStyle.Fill,Visible=false
        };
        layer.Enter+=(s,e)=>FocusEditor(side);
        layer.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left) FocusEditor(side);};
        scroll.Controls.Add(layer);
        layer.BringToFront();
    }
    TextReading CurrentReading(int side) {
        var item=readings[side];
        return currentResult&&item!=null&&item.Language==EditorLanguage(side).Code&&item.Text==editors[side].Text?item:null;
    }
    static bool HasRomaji(TextReading item) {return item!=null&&!String.IsNullOrEmpty(item.Romanization);}
    void CopyRomanization(int side) {
        var item=CurrentReading(side);
        if(!HasRomaji(item)) return;
        romajiCopyTicket=-1;
        CopyClipboardText(JapaneseRomaji.ForClipboard(item.Romanization),"copied","clipboardBusy");
    }
    void FinishAutomaticRomajiCopy() {
        if(romajiCopyTicket!=revision) return;
        romajiCopyTicket=-1;
        if(!CanCopyResultAutomatically()||!settings.AutoCopyJapaneseRomaji||languages[translatedSide].Code!="ja") return;
        var item=CurrentReading(translatedSide);
        if(HasRomaji(item)) CopyClipboardText(JapaneseRomaji.ForClipboard(item.Romanization),"romajiAutoCopied","autoCopyBusy");
        else status.Text=ui.Get("romajiCopyUnavailable");
    }
    void ShowReadings() {
        if(resourcesDisposed) return;
        for(int i=0;i<2;i++) {
            var view=rubyLayers[i];
            if(view==null) continue;
            var reading=CurrentReading(i);
            // Keep the native editor focused under the unchanged preview. A real
            // edit invalidates the old pronunciation; IME pre-edit must be visible.
            bool visible=reading!=null&&!editors[i].Composing;
            view.BackColor=editors[i].BackColor;
            view.SetReading(reading,ui);
            foreach(Control child in view.Parent.Controls)
                if(child is TextScrollRail&&child.Visible==visible) child.Visible=!visible;
            if(view.Visible!=visible) view.Visible=visible;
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
        var request=Enumerable.Range(0,2).Select(i=>
            new ReadingRequest {side=i,language=EditorLanguage(i).Code,text=editors[i].Text})
            .Where(item=>Api.SupportsReading(item.language,item.text)).ToArray();
        string key=Json.Write(request);
        if(requestedReadings==key) return;
        requestedReadings=key;
        if(readingWork!=null) {readingWork.Cancel();readingWork=null;}
        if(request.Length!=0) ResolveReadings(key,request);
    }
    async void ResolveReadings(string key,ReadingRequest[] request) {
        var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        readingWork=cancellation;
        try {
            var values=await api.ReadPronunciations(settings,request,ui,cancellation.Token);
            if(resourcesDisposed||requestedReadings!=key||cancellation.IsCancellationRequested) return;
            Array.Clear(readings,0,readings.Length);
            foreach(var value in values) {
                readings[value.Key]=value.Value;
                CacheHistoryReading(value.Value);
            }
            if(historyWindow!=null&&!historyWindow.IsDisposed) historyWindow.ScheduleReadingRefresh();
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
        readonly InputBox editor;
        readonly Action copy;
        readonly Action<string> copySelection;
        readonly ContextMenuStrip menu=new ContextMenuStrip {ShowImageMargin=false};
        readonly ToolStripMenuItem copyItem=new ToolStripMenuItem(),editItem=new ToolStripMenuItem();
        readonly ToolTip tip=new ToolTip();
        readonly Font body;
        readonly Font ruby=new Font("Microsoft YaHei UI",8);
        readonly Font roman=new Font("Microsoft YaHei UI",11);
        string copyName;
        InterfaceText strings;
        TextReading reading;
        string rubyText="";
        Rectangle copyBox;
        int offset,overflow;
        ReadingTrack track;
        int anchor,caret;
        bool dragging;
        readonly List<SelectableGlyph> glyphs=new List<SelectableGlyph>();
        struct SelectableGlyph {
            internal ReadingTrack Track;
            internal Rectangle Bounds;
            internal int Start,Length;
        }
        internal RubyLayer(InputBox editor,Action copy,Action<string> copySelection,InterfaceText ui) {
            body=(Font)editor.Font.Clone();
            this.editor=editor;this.copy=copy;this.copySelection=copySelection;
            DoubleBuffered=true;TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            editor.ViewChanged+=RefreshSelection;
            editor.GotFocus+=EditorFocusChanged;
            editor.LostFocus+=EditorFocusChanged;
            editor.KeyUp+=EditorFocusChanged;
            ContextMenuStrip=menu;
            copyItem.Click+=(s,e)=>CopySelected();
            editItem.Click+=(s,e)=>ActivateEditor();
            editItem.ShortcutKeyDisplayString="F2";
            menu.Items.AddRange(new ToolStripItem[]{copyItem,editItem});
            menu.Opening+=(s,e)=>{
                menu.BackColor=DesktopTheme.Current.Panel;menu.ForeColor=Style.Text;
                copyItem.Enabled=SelectedText.Length!=0;
            };
            SetReading(null,ui);
        }
        void RefreshSelection() {if(Visible) Invalidate();}
        void EditorFocusChanged(object sender,EventArgs e) {RefreshSelection();}
        internal void SetReading(TextReading next,InterfaceText ui) {
            if(strings!=ui) {
                strings=ui;
                copyName=ui.Get("pronunciationCopy");
                copyItem.Text=ui.Get("pronunciationSelectionCopy");
                editItem.Text=ui.Get("pronunciationEdit");
            }
            if(ReferenceEquals(next,reading)) return;
            reading=next;offset=0;
            track=ReadingTrack.Text;
            anchor=caret=0;
            rubyText=next==null?"":String.Join(" ",next.Spans.Select(span=>span.Reading));
            glyphs.Clear();
            AccessibleName=next==null?"":next.Text;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            if(reading==null) return;
            glyphs.Clear();
            bool bodyFocused=editor.Focused;
            var selectedTrack=bodyFocused?ReadingTrack.Text:track;
            int selectionStart=bodyFocused?editor.SelectionStart:Math.Min(anchor,caret);
            int selectionEnd=bodyFocused?selectionStart+editor.SelectionLength:Math.Max(anchor,caret);
            Point? insertion=null;
            int height;
            using(var selected=new SolidBrush(DesktopTheme.Current.Highlight)) {
                var bounds=new Rectangle(7,8,Math.Max(20,Width-22),Math.Max(10,Height-8));
                copyBox=ReadingLayout.Draw(g,reading,bounds,offset,body,ruby,roman,31,out height,
                    placement:(part,box,index,text)=>{
                        glyphs.Add(new SelectableGlyph {Track=part,Bounds=box,Start=index,Length=text.Length});
                        if(part==selectedTrack&&selectionStart!=selectionEnd&&index<selectionEnd&&index+text.Length>selectionStart)
                            g.FillRectangle(selected,box);
                        if(bodyFocused&&part==ReadingTrack.Text&&index<=selectionStart&&selectionStart<=index+text.Length)
                            insertion=new Point(index==selectionStart?box.Left:box.Right,box.Top);
                    });
            }
            if(insertion.HasValue&&selectionStart==selectionEnd) {
                var point=insertion.Value;
                using(var pen=new Pen(Style.Text)) g.DrawLine(pen,point.X,point.Y,point.X,point.Y+body.Height);
            }
            var romanBounds=copyBox;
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
        string TrackText {
            get {return track==ReadingTrack.Ruby?rubyText:track==ReadingTrack.Romanization?reading.Romanization:reading.Text;}
        }
        internal string SelectedText {
            get {return reading==null?"":editor.Focused?editor.SelectedText:
                TrackText.Substring(Math.Min(anchor,caret),Math.Abs(caret-anchor));}
        }
        void CopySelected() {
            string text=SelectedText;
            if(!editor.Focused&&track==ReadingTrack.Romanization) text=JapaneseRomaji.ForClipboard(text);
            if(text.Length!=0) copySelection(text);
        }
        void ActivateEditor() {
            if(reading==null) return;
            bool body=track==ReadingTrack.Text;
            editor.Focus();
            editor.Select(body?Math.Min(anchor,caret):reading.Text.Length,body?Math.Abs(anchor-caret):0);
            RefreshSelection();
        }
        protected override bool IsInputKey(Keys key) {
            switch(key&Keys.KeyCode) {
                case Keys.Left: case Keys.Right: case Keys.Home: case Keys.End: return true;
                default:return base.IsInputKey(key);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if(reading==null) return;
            if(e.Control&&e.KeyCode==Keys.C) CopySelected();
            else if(e.Control&&e.KeyCode==Keys.A) {anchor=0;caret=TrackText.Length;}
            else if(e.KeyCode==Keys.F2) ActivateEditor();
            else if((e.KeyCode==Keys.Left||e.KeyCode==Keys.Right||e.KeyCode==Keys.Home||e.KeyCode==Keys.End)&&!e.Control) {
                int[] stops=StringInfo.ParseCombiningCharacters(TrackText).Concat(new[]{TrackText.Length}).ToArray();
                if(e.KeyCode==Keys.Home) caret=0;
                else if(e.KeyCode==Keys.End) caret=TrackText.Length;
                else if(e.KeyCode==Keys.Left) caret=stops.LastOrDefault(stop=>stop<caret);
                else caret=stops.FirstOrDefault(stop=>stop>caret||stop==TrackText.Length);
                if(!e.Shift) anchor=caret;
            } else return;
            e.SuppressKeyPress=true;
            Invalidate();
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
            if(dragging) SelectAt(e.Location,true);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left||reading==null) return;
            if(copyBox.Contains(e.Location)) {copy();return;}
            SelectAt(e.Location,false);
            if(track==ReadingTrack.Text) ActivateEditor();
            else if(CanFocus&&!Focused) Focus();
            dragging=true;
            Capture=true;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(e.Button==MouseButtons.Left) {dragging=false;Capture=false;}
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture) dragging=false;
        }
        void SelectAt(Point point,bool extend) {
            if(!extend) {
                track=ReadingTrack.Text;
                // A reading is selectable only where one is actually drawn.
                // Blank space and gaps between readings belong to the editor.
                foreach(var glyph in glyphs) {
                    if(glyph.Track==ReadingTrack.Text||!glyph.Bounds.Contains(point)) continue;
                    track=glyph.Track;
                    break;
                }
            }
            SelectableGlyph? nearest=null;
            int distance=Int32.MaxValue;
            foreach(var glyph in glyphs) {
                if(glyph.Track!=track) continue;
                var b=glyph.Bounds;
                int dx=Math.Max(0,Math.Max(b.Left-point.X,point.X-b.Right+1));
                int dy=Math.Max(0,Math.Max(b.Top-point.Y,point.Y-b.Bottom+1));
                int cost=dx+dy*5;
                if(cost>=distance) continue;
                nearest=glyph;distance=cost;
            }
            if(nearest.HasValue) {
                var hit=nearest.Value;
                caret=hit.Start+(point.X>=hit.Bounds.Left+hit.Bounds.Width/2?hit.Length:0);
            } else {track=ReadingTrack.Text;caret=reading.Text.Length;}
            if(!extend) anchor=caret;
            else if(track==ReadingTrack.Text) editor.Select(Math.Min(anchor,caret),Math.Abs(anchor-caret));
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            offset=Math.Max(0,Math.Min(overflow,offset-e.Delta/2));Invalidate();
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                editor.ViewChanged-=RefreshSelection;
                editor.GotFocus-=EditorFocusChanged;
                editor.LostFocus-=EditorFocusChanged;
                editor.KeyUp-=EditorFocusChanged;
                menu.Dispose();tip.Dispose();body.Dispose();ruby.Dispose();roman.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
}
