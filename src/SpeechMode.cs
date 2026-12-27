using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal static class SpeechMode {
    internal static void Normalize(Settings s,PairLanguage first,PairLanguage second) {
        if(s.SpeechLock!=first.Code&&s.SpeechLock!=second.Code||s.SpeechLock=="auto") s.SpeechLock="";
    }
    internal static bool Matches(PairLanguage candidate,string tag) {
        if(String.IsNullOrWhiteSpace(tag))return true;
        tag=tag.Trim().Replace('_','-');
        // Providers can report an ISO 639-2/3 code, a BCP 47 tag or the base
        // language name without its writing system or region. Unknown tags stay unknown.
        switch(tag.Split('-')[0].ToLowerInvariant()){
            case "zho": case "chi": case "cmn": case "chinese": case "mandarin": case "mandarin chinese": tag="zh";break;
            case "jpn":tag="ja";break;
            case "kor":tag="ko";break;
            case "eng":tag="en";break;
            case "spa":tag="es";break;
            case "por":case "portuguese":tag="pt";break;
            case "rus":tag="ru";break;
            case "deu":case "ger":tag="de";break;
            case "fra":case "fre":tag="fr";break;
        }
        return String.Equals(candidate.NativeName,tag,StringComparison.OrdinalIgnoreCase)||
            String.Equals(candidate.Code,tag,StringComparison.OrdinalIgnoreCase)||
            String.Equals(candidate.English,tag,StringComparison.OrdinalIgnoreCase)||
            String.Equals(candidate.Code.Split('-')[0],tag.Split('-')[0],StringComparison.OrdinalIgnoreCase);
    }
    // Shared Han runs are possible names or short replies. Require independent language validation.
    internal static bool NeedsCheck(string text) {
        return Regex.IsMatch(text,@"[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d]")&&
            Regex.IsMatch(text,@"(?:^|[。！？!?，,、])\s*[\u3400-\u9fff]{3,}\s*(?:$|[。！？!?，,、])");
    }
    // Language hints can be echoed back by ASR. Shared scripts need independent evidence
    // BEFORE a verbatim reply can be used, not an optional translation after it is sent.
    internal static bool SharedScript(string text) {
        return Regex.IsMatch(text,@"[a-zA-Z\u00c0-\u024f\u1e00-\u1eff\uff21-\uff3a\uff41-\uff5a]")||
            (Regex.IsMatch(text,@"[\u3400-\u9fff]")&&
             !Regex.IsMatch(text,@"[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d\uac00-\ud7a3]"));
    }
    static readonly Regex MandarinForms=new Regex(@"[饭吗么们这让还说钱东车买]",RegexOptions.CultureInvariant);
    // Only use these closed-class Mandarin markers as negative evidence on
    // kana-free text under a Japanese lock. Shared kanji alone prove nothing.
    static readonly Regex MandarinFunctionWords=new Regex(
        @"[你妳您咱她它啊呢吧嘛呀啦]|(?:但是|可是|所以|因[为為]|而且|如果)[我他]",RegexOptions.CultureInvariant);
    static bool ConflictsWithJapanese(string text) {
        return Api.HasMandarinGrammar(text)||MandarinForms.IsMatch(text)||MandarinFunctionWords.IsMatch(text);
    }
    // A short shared-script reply has no reliable language identity. It can be
    // reviewed by its author only. Never infer a correction or auto-send it.
    internal static bool Reviewable(string text,string tag,PairLanguage required,bool direct,bool rejected) {
        if(direct||rejected||required==null||!Matches(required,NormalizeTag(tag)))return false;
        if(required.Code=="ja"&&Regex.IsMatch(text,@"^[\s.…]*[\u3400-\u9fff]{1,4}[\s？！!?。.…]*$"))
            return !ConflictsWithJapanese(text);
        return !SharedScript(text)&&!NeedsCheck(text)&&Api.CouldBeListeningLanguage(text,required);
    }
    internal static string NormalizeTag(string tag) {
        return Regex.IsMatch((tag??"").Trim(),@"^(auto|unknown|und)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)?"":(tag??"").Trim();
    }
    // Null means insufficient evidence. Scripts alone cannot identify a Latin language or distinguish shared Han.
    internal static PairLanguage Resolve(string text,string reported,PairLanguage a,PairLanguage b,string locked,out bool reject) {
        reported=NormalizeTag(reported);
        reject=true;
        if(a==null||b==null||a==b||a==PairLanguage.Auto||b==PairLanguage.Auto||String.IsNullOrWhiteSpace(text))return null;
        bool kana=Regex.IsMatch(text,@"[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d]");
        bool hangul=Regex.IsMatch(text,@"[\u1100-\u11ff\u3131-\u318e\uac00-\ud7a3]");
        bool han=Regex.IsMatch(text,@"[\u3400-\u9fff]");
        bool cyrillic=Regex.IsMatch(text,@"[\u0400-\u052f]");
        bool latin=Regex.IsMatch(text,@"[a-zA-Z\u00c0-\u024f\u1e00-\u1eff\uff21-\uff3a\uff41-\uff5a]");
        if((kana&&hangul)||(cyrillic&&(kana||hangul||han))||
           ((han||kana||hangul||cyrillic)&&Regex.IsMatch(text,@"[A-Za-z]{2,}(?:\s+[A-Za-z]+){2,}"))||
           (kana&&MandarinForms.IsMatch(text)))return null;
        if((kana||hangul)&&han&&(Api.HasMandarinGrammar(text)||hangul&&
            Regex.IsMatch(text,@"(?:^|[。！？!?，,])\s*[\u3400-\u9fff]{3,}\s*(?:$|[。！？!?，,])")))return null;
        if(han&&!kana&&!hangul&&ConflictsWithJapanese(text)&&
            (locked=="ja"||!String.IsNullOrEmpty(reported)&&Matches(PairLanguage.Get("ja"),reported)))return null;
        var possible=new[]{a,b}.Where(l=>(String.IsNullOrEmpty(locked)||l.Code==locked)&&Matches(l,reported)&&
            (kana?l.Code=="ja":hangul?l.Code=="ko":cyrillic?l.Code=="ru":han?
              l.Code.StartsWith("zh-")||l.Code=="ja":latin&&Api.CouldBeListeningLanguage(text,l))).ToArray();
        reject=possible.Length==0;
        if(possible.Length>1&&han&&Api.HasMandarinGrammar(text)&&a.Code!=b.Code&&(a.Code=="ja"||b.Code=="ja"))
            return a.Code=="ja"?b:a;
        if(possible.Length!=1)return null;
        if(kana&&NeedsCheck(text))return null;
        if(!String.IsNullOrWhiteSpace(reported)||kana||hangul||cyrillic)return possible[0];
        if(han&&a.Code.StartsWith("zh-")&&b.Code.StartsWith("zh-")&&!String.IsNullOrEmpty(locked))return possible[0];
        if(han&&possible[0].Code.StartsWith("zh-")&&a.Code!="ja"&&b.Code!="ja")return possible[0];
        if(han&&Api.HasMandarinGrammar(text)) {
            var chinese=a.Code.StartsWith("zh-")?a:b.Code.StartsWith("zh-")?b:null;
            if(chinese==null||(!String.IsNullOrEmpty(locked)&&locked!=chinese.Code)){reject=true;return null;}
            return chinese;
        }
        return null;
    }
}

internal sealed partial class PairWindow {
    readonly Panel recordHost=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
    readonly IconButton recordArrow=new IconButton("optionsDown"){Dock=DockStyle.Right,Width=32};
    int originalRevision=-1;
    void ChooseRecordingMode(bool original,string language) {
        if(original&&PairLanguage.VrMicrophoneSide(false,languages[0],languages[1])<0) {
            status.Text=ui.Get("vrMicrophoneChooseLanguages");return;
        }
        if(ApplyWorkspaceSettings(s=>{s.OriginalSpeech=original;s.SpeechLock=language;SpeechMode.Normalize(s,languages[0],languages[1]);})) {
            status.Text=ui.Get(original?"sendOriginal":"sendTranslated");
            if(original&&!String.IsNullOrEmpty(settings.SpeechLock)){
                status.Text+=" · "+PairLanguage.Get(settings.SpeechLock).Name(ui);
                if(!settings.Recognition.IsConfigured||Api.FileOnlyRecognition(settings.Recognition))
                    status.Text+=" · "+ui.Get("speechAutoOnly");
            }
            ShowVrConversationNotice(status.Text);
            UpdateActions();
        }
    }
    MotionCard modes;
    readonly MotionTween modeMotion=new MotionTween();
    DrawerDismissFilter modeFilter;
    float modeProgress;
    bool modeClosing;

    void CloseModes(bool immediate=false) {
        if(modes==null)return;
        if(!immediate&&!modeClosing){AnimateModes(false);return;}
        if(!immediate)return;
        modeMotion.Stop();
        Application.RemoveMessageFilter(modeFilter);
        var old=modes;
        modes=null;modeFilter=null;modeProgress=0;modeClosing=false;
        foreach(Control btn in old.Controls)if(btn.Name=="direction")tips.SetToolTip(btn,null);
        old.Dispose();
        if(!recordArrow.IsDisposed)recordArrow.SetIcon("optionsDown");
    }
    void AnimateModes(bool opening) {
        modeClosing=!opening;
        recordArrow.SetIcon(opening?"optionsUp":"optionsDown");
        var card=modes;
        card.Enabled=opening;
        var anchor=RectangleToClient(recordArrow.RectangleToScreen(recordArrow.ClientRectangle));
        int x=Math.Max(8,Math.Min(anchor.Right-card.Width,ClientSize.Width-card.Width-8));
        int y=Math.Max(8,anchor.Top-card.Height-8);
        modeMotion.Run(modeProgress,opening?1:0,opening?190:135,t=>{
            modeProgress=t;
            if(!opening&&t==0){CloseModes(true);return;}
            card.Location=new Point(x,y+(int)Math.Round(10*(1-t)));
        },frameHost:this);
    }
    void ShowRecordingModes() {
        if(modes!=null){AnimateModes(modeClosing);return;}
        CloseToolsDrawer();CloseTranslationDrawer();
        var drawer=new MotionCard {BackColor=Style.Panel,Visible=false};
        int own=settings.PairSwapped?1:0;
        int h=DrawerRowHeight(),y=8,width=h*8;
        Action<string,bool,Action> row=(caption,active,click)=>{
            var choice=new ThemeSwitch {Text=caption,Checked=active,AutoCheck=false,ForeColor=Style.Text,
                BackColor=Style.Panel,AutoSize=false,Font=Font};
            width=Math.Max(width,choice.GetPreferredSize(Size.Empty).Width+26+(drawer.Controls.Count==0?h+6:20));
            choice.Click+=(sender,e)=>{bool expand=!settings.OriginalSpeech;CloseModes();click();
                if(expand&&settings.OriginalSpeech){CloseModes(true);ShowRecordingModes();}};
            drawer.Controls.Add(choice);
        };
        row(ui.Get("sendTranslated")+"    "+languages[own].Name(ui)+" → "+languages[1-own].Name(ui),
            !settings.OriginalSpeech,()=>ChooseRecordingMode(false,settings.SpeechLock));
        var reverse=new IconButton("swap"){Name="direction",Dock=DockStyle.None,AccessibleName=ui.Get("pcDirection")};
        Tooltip(reverse,reverse.AccessibleName);
        reverse.Click+=(s,e)=>{CloseModes(true);SwapLanguages(false);ShowRecordingModes();};
        row(ui.Get("sendOriginal"),settings.OriginalSpeech,()=>ChooseRecordingMode(true,settings.SpeechLock));
        if(settings.OriginalSpeech) {
            row(ui.Get("language.auto"),String.IsNullOrEmpty(settings.SpeechLock),()=>ChooseRecordingMode(true,""));
            foreach(var lang in new[]{languages[own],languages[1-own]}) {
                var chosen=lang;
                if(lang!=PairLanguage.Auto)row(lang.Name(ui),lang.Code==settings.SpeechLock,()=>ChooseRecordingMode(true,chosen.Code));
            }
        }
        var auto=new ThemeSwitch {Name="desktopAutoVoice",Text=ui.Get("voiceSendAuto"),Checked=autoVoiceSend,
            AutoCheck=false,AutoSize=false,Font=Font,ForeColor=Style.Text,BackColor=Style.Panel,
            Enabled=autoVoiceSend||HasVoiceOutput};
        auto.Click+=(s,e)=>{ToggleAutoVoiceSend();auto.Checked=autoVoiceSend;};
        width=Math.Min(ClientSize.Width-16,Math.Max(width,auto.GetPreferredSize(Size.Empty).Width+26));
        int position=0;
        foreach(Control item in drawer.Controls) {
            int indent=position>=2?20:0;
            int area=width-26-(position==0?h+6:0)-indent;
            int height=Math.Max(h,InterfaceCaption.WrappedHeight(item.Text,Font,Math.Max(20,area-52*DeviceDpi/96))+12);
            item.Bounds=new Rectangle(13+indent,y,area,height);
            if(position==0)reverse.Bounds=new Rectangle(width-h-13,y+(height-h)/2,h,h);
            y+=height;position++;
        }
        drawer.Controls.Add(reverse);
        int line=y+5;y+=11;
        drawer.Controls.Add(new Panel{BackColor=DesktopTheme.Current.Border,Bounds=new Rectangle(13,line,width-26,1)});
        auto.Bounds=new Rectangle(13,y,width-26,Math.Max(h,InterfaceCaption.WrappedHeight(auto.Text,Font,width-26-52*DeviceDpi/96)+12));
        drawer.Controls.Add(auto);y+=auto.Height;
        if(!auto.Enabled){
            var hint=new ThemeLabel{AutoSize=false,Text=ui.Get("voiceSendNoRoute"),Font=status.Font,
                TextAlign=ContentAlignment.MiddleLeft,ForeColor=Style.Muted,BackColor=Style.Panel};
            hint.Bounds=new Rectangle(18,y,width-36,InterfaceCaption.WrappedHeight(hint.Text,hint.Font,width-36)+10);
            drawer.Controls.Add(hint);y+=hint.Height;
        }
        int maxHeight=Math.Max(135,ClientSize.Height-24);
        drawer.Size=new Size(width,Math.Min(maxHeight,y+8));
        Control first=drawer.Controls[0];
        if(y+8>maxHeight) {
            var page=new Panel{Height=y+8,BackColor=Style.Panel};
            while(drawer.Controls.Count>0)page.Controls.Add(drawer.Controls[0]);
            drawer.Controls.Add(new ThemeScrollView(page,ui.Get("verticalScrollbar")));
        }
        modes=drawer;
        Controls.Add(drawer);drawer.BringToFront();
        modeFilter=new DrawerDismissFilter(this,true);
        Application.AddMessageFilter(modeFilter);
        AnimateModes(true);
        drawer.Visible=true;
        first.Focus();
    }
    async Task ProcessOriginalSpeech(RecordingSession session,Settings snapshot,string text,string tag,PairLanguage a,PairLanguage b) {
        tag=SpeechMode.NormalizeTag(tag);
        bool reject;
        var from=SpeechMode.Resolve(text,tag,a,b,snapshot.SpeechLock,out reject);
        var draft=session.Conversation;
        bool direct=draft!=null&&draft.Direct;
        // Only a manual draft can challenge a conflicting tag. Never guess a replacement transcript.
        bool conflict=reject&&!direct&&!String.IsNullOrEmpty(tag)&&SpeechMode.Matches(PairLanguage.Get("zh-Hans"),tag)&&
            Regex.Matches(text,@"[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d]").Count>=2;
        if(conflict) {
            bool invalid;
            var candidate=SpeechMode.Resolve(text,"",a,b,snapshot.SpeechLock,out invalid);
            if(!invalid&&candidate!=null&&candidate.Code=="ja"){from=candidate;reject=false;}
        }
        var required=PairLanguage.Get(snapshot.SpeechLock);
        if(!reject&&required!=null) {
            if(required!=a&&required!=b||from!=null&&from!=required)reject=true;
            else from=required;
        }
        // Keep only the failure stage, never transcript content or raw provider tags.
        string rejectedBy=required!=null&&!SpeechMode.Matches(required,tag)?"tag":"script";
        bool reviewable=SpeechMode.Reviewable(text,tag,required,direct,reject);
        bool mixedCandidate=SpeechMode.NeedsCheck(text);
        if(!reject&&from==null&&mixedCandidate)from=PairLanguage.Get("ja");
        // In auto mode retain the low-latency path for a provider-detected source.
        // When a language was forced, its echoed tag cannot validate shared scripts.
        bool verify=conflict||mixedCandidate||
            (required!=null||from!=null&&from.Code=="ja")&&SpeechMode.SharedScript(text);
        bool sourceVerified=false;
        string reference="";
        if(!reject&&(verify||from==null||!direct)) {
            status.Text=ui.Get("translating");
            // Reuse the reference translation to disambiguate shared scripts. Never submit a second ASR call.
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(18000);
                try {
                    rejectedBy="source-check";
                    if(from==null) {
                        var result=await api.IdentifyAndReference(snapshot,text,a,b,ui,timeout.Token);
                        from=result.Source;reference=result.Text;
                        if(from==null||String.IsNullOrWhiteSpace(reference)||!SpeechMode.Matches(from,tag)||!String.IsNullOrEmpty(snapshot.SpeechLock)&&from.Code!=snapshot.SpeechLock||
                            !Api.CouldBeListeningLanguage(text,from))reject=true;
                    } else reference=await api.TranslateVrMicrophone(snapshot,text,from,from==a?b:a,ui,timeout.Token,
                        matched=>sourceVerified=matched);
                    timeout.Token.ThrowIfCancellationRequested();
                } catch(Exception ex) {
                    if(!VoiceActive(session))return;
                    bool mismatch=from!=null&&ex.Message==ui.Get("vrMicrophoneLanguageMismatch",from.Name(ui));
                    // A verified source remains usable in a manual draft when only
                    // its gloss is missing. Conflicting tags still require a valid gloss.
                    bool confirmed=!direct&&!conflict&&!mixedCandidate&&required!=null&&sourceVerified&&!mismatch;
                    if(confirmed||reviewable){
                        session.RevisionFailure=ui.Get(mismatch||(verify&&!confirmed)?"speechReview":"speechNoGloss");
                        speechTrace+=" · review";
                    }else if(mismatch)reject=true;
                    else if(from==null||verify){speechTrace+=" · reference-error";status.Text=RecordingTranslationError(ex);return;}
                    else session.RevisionFailure=ui.Get("speechNoGloss");
                }
            }
        }
        if(!VoiceActive(session))return;
        if(reject||from==null) {
            var other=required==a?b:a;
            speechTrace+=" · rejected ("+rejectedBy+")";
            status.Text=required==null?ui.Get("speechUnclear"):
                tag.Length>0&&other!=null&&!SpeechMode.Matches(required,tag)&&SpeechMode.Matches(other,tag)?
                ui.Get("speechDifferent",other.Name(ui)):ui.Get("vrMicrophoneLanguageMismatch",required.Name(ui));
            if(draft!=null&&direct)draft.Unclear=true;
            return;
        }
        speechTrace+=" · "+(direct?"direct":"manual");
        int outgoing=from==a?0:1;
        var to=outgoing==0?b:a;
        ApplyDetectedText(1-outgoing,reference,text,fromVoice:true,verbatim:true);
        if(session.RevisionFailure!=null)status.Text=session.RevisionFailure;
        if(draft==null)return;
        draft.Verbatim=true;
        draft.Original=reference;
        draft.SetTranslation(1-outgoing,text);
        draft.HistoryId=replyHistoryId;
        if(direct&&reference.Length==0) FetchReference(snapshot,draft,from,to);
    }
    async void FetchReference(Settings snapshot,VrReplyDraft draft,PairLanguage from,PairLanguage to) {
        using(var timeout=new CancellationTokenSource(18000)) {
            try {
                string reference=await api.TranslateVrMicrophone(snapshot,draft.Translation,from,to,ui,timeout.Token);
                if(resourcesDisposed||IsDisposed||timeout.IsCancellationRequested)return;
                vrHistory.UpdateReference(draft.HistoryId,reference);
                draft.Original=reference;
                if(IsCurrentVrReply(draft)&&originalRevision==revision&&replyHistoryId==draft.HistoryId) {
                    SetTexts(draft.Side==0?reference:null,draft.Side==1?reference:null);
                    UpdateActions();
                }
            } catch(Exception) { /* An optional gloss never retries or resends the transcript. */ }
        }
    }
}
}
