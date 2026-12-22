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
        if(candidate.Code=="ja"&&tag.Equals("jpn",StringComparison.OrdinalIgnoreCase))return true;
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
        bool latin=Regex.IsMatch(text,@"[a-zA-Z\u00c0-\u024f]");
        if((kana&&hangul)||(cyrillic&&(kana||hangul||han))||
           ((han||kana||hangul||cyrillic)&&Regex.IsMatch(text,@"[A-Za-z]{2,}(?:\s+[A-Za-z]+){2,}"))||
           (kana&&Regex.IsMatch(text,@"[饭吗么们这没让还说钱东车买]")))return null;
        if((kana||hangul)&&han&&(Api.HasMandarinGrammar(text)||hangul&&
            Regex.IsMatch(text,@"(?:^|[。！？!?，,])\s*[\u3400-\u9fff]{3,}\s*(?:$|[。！？!?，,])")))return null;
        if(han&&!kana&&!hangul&&Api.HasMandarinGrammar(text)&&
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
            if(original&&!String.IsNullOrEmpty(settings.SpeechLock))status.Text+=" · "+PairLanguage.Get(settings.SpeechLock).Name(ui);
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
                BackColor=Style.Panel,Location=new Point(13,y),Height=h,AutoSize=false,Font=Font};
            width=Math.Max(width,TextRenderer.MeasureText(caption,Font).Width+2*h+28);
            choice.Click+=(sender,e)=>{bool expand=!settings.OriginalSpeech;CloseModes();click();
                if(expand&&settings.OriginalSpeech){CloseModes(true);ShowRecordingModes();}};
            drawer.Controls.Add(choice);
            y+=h;
        };
        row(ui.Get("sendTranslated")+"    "+languages[own].Name(ui)+" → "+languages[1-own].Name(ui),
            !settings.OriginalSpeech,()=>ChooseRecordingMode(false,settings.SpeechLock));
        row(ui.Get("sendOriginal"),settings.OriginalSpeech,()=>ChooseRecordingMode(true,settings.SpeechLock));
        if(settings.OriginalSpeech) {
            y+=6;
            row(ui.Get("language.auto"),String.IsNullOrEmpty(settings.SpeechLock),()=>ChooseRecordingMode(true,""));
            foreach(var lang in new[]{languages[own],languages[1-own]}) {
                var chosen=lang;
                if(lang!=PairLanguage.Auto)row(lang.Name(ui),lang.Code==settings.SpeechLock,()=>ChooseRecordingMode(true,chosen.Code));
            }
        }
        drawer.Size=new Size(Math.Min(ClientSize.Width-16,width),y+8);
        foreach(Control c in drawer.Controls)c.Width=drawer.Width-26;
        modes=drawer;
        Controls.Add(drawer);drawer.BringToFront();
        modeFilter=new DrawerDismissFilter(this,true);
        Application.AddMessageFilter(modeFilter);
        AnimateModes(true);
        drawer.Visible=true;
        drawer.Controls[0].Focus();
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
        bool verify=!reject&&(conflict||from==null&&(SpeechMode.NeedsCheck(text)||snapshot.SpeechLock=="ja"));
        if(verify)from=PairLanguage.Get("ja");
        string reference="";
        if(!reject&&(verify||from==null||!direct)) {
            status.Text=ui.Get("translating");
            // Reuse the reference translation to disambiguate shared scripts. Never submit a second ASR call.
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(18000);
                try {
                    if(from==null) {
                        var result=await api.IdentifyAndReference(snapshot,text,a,b,ui,timeout.Token);
                        from=result.Source;reference=result.Text;
                        if(from==null||String.IsNullOrWhiteSpace(reference)||!SpeechMode.Matches(from,tag)||!String.IsNullOrEmpty(snapshot.SpeechLock)&&from.Code!=snapshot.SpeechLock||
                            !Api.CouldBeListeningLanguage(text,from))reject=true;
                    } else reference=await api.TranslateVrMicrophone(snapshot,text,from,from==a?b:a,ui,timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();
                } catch(Exception ex) {
                    if(!VoiceActive(session))return;
                    if(from!=null&&ex.Message==ui.Get("vrMicrophoneLanguageMismatch",from.Name(ui)))reject=true;
                    else if(from==null||verify){status.Text=RecordingTranslationError(ex);return;}
                    else session.RevisionFailure=RecordingTranslationError(ex);
                }
            }
        }
        if(!VoiceActive(session))return;
        if(reject||from==null) {
            var locked=PairLanguage.Get(snapshot.SpeechLock);
            status.Text=locked==null?ui.Get("speechUnclear"):ui.Get("vrMicrophoneLanguageMismatch",locked.Name(ui));
            if(draft!=null&&direct)draft.Unclear=true;
            return;
        }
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
