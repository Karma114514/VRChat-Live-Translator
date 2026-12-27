using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VrLanguage {
internal enum VrReplyStage { Recording, Working, Direction, Ready, Sending, Finished, Failed }

public sealed class VrCaptionProfile {
    internal const int MinVertical=-120,MaxVertical=95;
    internal const float LowerLane=-.301f,UpperLane=-.146f,PanelWidth=.72f;
    internal const int TextureWidth=950,LowerHeight=156,UpperHeight=181;
    public int Horizontal,Vertical;
    public int Scale=100,Opacity=100;
    public bool Completed;
    internal VrCaptionProfile Copy() {return (VrCaptionProfile)MemberwiseClone();}
    internal float SizeMultiplier {get {return Clamp(Scale,65,135)/100f;}}
    internal float OpacityMultiplier {get {return Clamp(Opacity,25,100)/100f;}}
    internal static int Clamp(int value,int min,int max) {return Math.Max(min,Math.Min(max,value));}
    internal VrTransform Pose(float lane) {
        return Pose(lane,Clamp(Vertical,MinVertical,MaxVertical));
    }
    VrTransform Pose(float lane,int shift) {
        float x=Clamp(Horizontal,-25,25)/100f;
        float y=LaneHeight(lane)+shift/100f;
        float d=VrCaptureGeometry.Distance;
        float horizontal=(float)Math.Sqrt(d*d+x*x);
        float distance=(float)Math.Sqrt(horizontal*horizontal+y*y);
        // The panel's +Z faces the headset origin. Its right edge stays level as it tilts.
        float rightX=d/horizontal,rightZ=x/horizontal;
        float towardX=-x/distance,towardY=-y/distance,towardZ=d/distance;
        return new VrTransform {
            XX=rightX,YX=0,ZX=rightZ,
            XY=towardY*rightZ,YY=horizontal/distance,ZY=-towardY*rightX,
            XZ=towardX,YZ=towardY,ZZ=towardZ,X=x,Y=y,Z=-d
        };
    }
    float LaneHeight(float lane) {return -.22f+(lane+.22f)*SizeMultiplier;}
    internal void VerticalLimits(VrCaptureGeometry left,VrCaptureGeometry right,out int minimum,out int maximum) {
        if(left==null||right==null) {minimum=-80;maximum=55;return;}
        float width=PanelWidth*SizeMultiplier;
        Func<int,bool,bool> fits=(shift,optical)=>FitsPanel(left,right,Pose(LowerLane,shift),width,LowerHeight,optical)&&
            FitsPanel(left,right,Pose(UpperLane,shift),width,UpperHeight,optical);
        bool useOptical=fits(0,true);
        if(!useOptical&&!fits(0,false)) {minimum=maximum=0;return;}
        minimum=-LastVisibleOffset(-MinVertical,-1,i=>fits(i,useOptical));
        maximum=LastVisibleOffset(MaxVertical,1,i=>fits(i,useOptical));
    }
    static bool FitsPanel(VrCaptureGeometry left,VrCaptureGeometry right,VrTransform pose,float width,int height,bool optical) {
        float halfWidth=width/2+.012f;
        float halfHeight=width*height/(2*TextureWidth)+.012f;
        foreach(float x in new[]{-halfWidth,halfWidth})
            foreach(float y in new[]{-halfHeight,halfHeight})
                if(!left.Visible(pose,x,y,optical)||!right.Visible(pose,x,y,optical)) return false;
        return true;
    }
    static int LastVisibleOffset(int limit,int direction,Func<int,bool> fits) {
        int inside=0,outside=limit+1;
        while(outside-inside>1) {
            int test=(inside+outside)/2;
            if(fits(test*direction)) inside=test;else outside=test;
        }
        return inside;
    }
}

internal sealed class VrReplyDraft {
    internal bool Unclear;
    internal readonly int Revision;
    internal string Output {get;private set;}
    internal bool Direct,Verbatim;
    internal VrReplyDraft ReceiptFrom;
    internal int Side=-1, Ticket=-1;
    internal int HistoryId;
    internal string Original="", Translation="", Feedback="";
    internal VrReplyStage Stage=VrReplyStage.Recording;
    internal long Expires=long.MaxValue;
    internal long StoppedAt;
    // A receipt is display-only. Never copy the previous draft, ticket or send state.
    internal string LastReceipt="",LastSentText="";
    internal long LastReceiptUntil;
    internal bool SentAutomatically {get {return Direct&&Stage==VrReplyStage.Finished&&
        (!SendsText||TextSubmitted)&&(!SendsVoice||VoiceStarted);}}
    internal bool TextSubmitted,VoiceStarted,CountedConfirmation;
    internal const int FamiliarAfter=3;
    internal bool ShowGuide(int count) {
        return Stage==VrReplyStage.Failed||Stage==VrReplyStage.Ready&&
            (count<FamiliarAfter||TooLong||Feedback.Length>0);
    }
    internal bool LearnConfirmation(Settings profile) {
        if(Direct||CountedConfirmation||!TextSubmitted||profile.VrGuidedReplies>=FamiliarAfter)return false;
        CountedConfirmation=true;
        profile.VrGuidedReplies=Math.Max(0,profile.VrGuidedReplies)+1;
        return true;
    }
    internal CancellationTokenSource Retry;

    internal VrReplyDraft(int revision,bool direct,string output) {
        Revision=revision;Direct=direct;
        Output=output=="voice"||output=="both"?output:"text";
    }
    internal void DisablePendingVoice() {
        if(Direct&&Output=="both"&&!TextSubmitted&&!VoiceStarted) Output="text";
    }
    internal bool SendsText {get {return Output!="voice";}}
    internal bool SendsVoice {get {return Output!="text";}}
    internal bool TooLong {get {return SendsText&&!TextSubmitted&&
        VrcChatbox.Validate(VrcChatbox.Normalize(Translation))==ChatboxResult.TooLong;}}
    internal bool CanRetry {get {return !Verbatim&&Side>=0&&Original.Length>0&&(Stage==VrReplyStage.Ready||Stage==VrReplyStage.Failed);}}
    internal bool Recoverable {get {return CanRetry&&(Stage==VrReplyStage.Failed||TooLong)&&
        (!TextSubmitted||SendsVoice&&!VoiceStarted);}}
    internal bool CanCancel {get {return Stage!=VrReplyStage.Finished;}}
    internal bool CanSubmit(int painted,long now) {
        return Stage==VrReplyStage.Ready&&Ticket>=0&&painted==Ticket&&now<Expires;
    }
    internal void SetTranslation(int side,string translation) {Side=side;Translation=translation??"";}
    internal void Ready(int ticket,long now) {Stage=VrReplyStage.Ready;Ticket=ticket;Expires=now+30000;Feedback="";}
    internal void FeedbackFor(VrReplyStage stage,string message,long now) {
        Stage=stage;Feedback=message;Ticket=-1;Expires=now+(stage==VrReplyStage.Finished?2100:9000);
    }
}

internal sealed partial class PairWindow {
    readonly Stopwatch vrConversationClock=Stopwatch.StartNew();
    VrReplyDraft vrReply;
    int nextVrReplyTicket;
    string vrConversationNotice="";
    long vrConversationNoticeUntil;

    bool IsCurrentVrReply(VrReplyDraft draft) {return draft!=null&&ReferenceEquals(vrReply,draft)&&draft.Revision==revision&&!resourcesDisposed;}
    [DllImport("user32.dll")] static extern int GetMessageTime();
    bool VrRecordingShortcut() {
        if(ContainsFocus) return false;
        if(vrPanel==null||!vrPanel.ConversationAvailable) return IsCurrentVrReply(vrReply);
        long now=vrConversationClock.ElapsedMilliseconds;
        if(settings.VrWorkspaceConfigured&&now-workspaceRecordAt<300)return true;
        if(vrReply!=null&&vrReply.Stage==VrReplyStage.Ready&&
            !VrPanel.ReplyEventAfterPaint(GetMessageTime(),vrPanel.ReplyVisibleAt)) return true;
        workspaceRecordAt=now;
        ToggleVrConversationRecord();
        return true;
    }
    void ToggleVrConversationRecord() {
        if(vrPanel==null||!vrPanel.ConversationAvailable) {
            if(vrPanel!=null&&settings.VrOverlayEnabled&&!(settings.VrCaptionPosition??new VrCaptionProfile()).Completed) {
                vrPanel.OpenWorkspaceCalibration(false);
            }
            return;
        }
        if(voiceOutputSetupOpen||showingOvrShortcut||editingDesktopShortcuts||IsComposing()||resourcesDisposed) return;
        if(voice!=null) {
            if(voice.CanStop) FinishRecording(voice);
            return;
        }
        long now=vrConversationClock.ElapsedMilliseconds;
        var draft=vrReply;
        if(IsCurrentVrReply(draft)&&now<draft.Expires) {
            if(draft.CanSubmit(vrPanel.VisibleReplyTicket,now)) {SubmitVrReply(draft);return;}
            if(draft.Stage!=VrReplyStage.Failed&&draft.Stage!=VrReplyStage.Finished) return;
        }
        if(!VrVoiceReady()) {ShowVrConversationNotice(status.Text);return;}
        InvalidatePending();
        vrConversationNotice="";
        vrReply=new VrReplyDraft(revision,settings.VrReplyDirect,settings.VrReplyDirect&&settings.VrReplyOutput=="both"?"both":"text");
        StartRecording(null,false,vrReply);
    }
    void CompleteConversationRecording(VrReplyDraft draft,string revisionFailure) {
        if(draft.Translation.Length>0) {
            PublishVrReply(draft,draft.Direct);
            if(revisionFailure!=null) draft.Feedback=revisionFailure;
            return;
        }
        if(pendingVoiceText!=null) {
            draft.Stage=VrReplyStage.Direction;
            return;
        }
        draft.FeedbackFor(VrReplyStage.Failed,status.Text,vrConversationClock.ElapsedMilliseconds);
        if(draft.Direct&&(draft.Unclear||status.Text==ui.Get("speechUnclear")))draft.Expires=vrConversationClock.ElapsedMilliseconds+1400;
    }
    void PublishVrReply(VrReplyDraft draft,bool automatic) {
        draft.Ready(++nextVrReplyTicket,vrConversationClock.ElapsedMilliseconds);
        if(!automatic) return;
        if(vrPanel!=null&&vrPanel.ConversationAvailable&&VoiceSendRules.Fresh(draft.StoppedAt,Stopwatch.GetTimestamp())) SubmitVrReply(draft);
        else {
            draft.Direct=false;
            draft.Feedback=ui.Get("vrReplyReview");
        }
    }
    void SubmitVrReply(VrReplyDraft draft) {
        if(!IsCurrentVrReply(draft)||draft.Stage!=VrReplyStage.Ready||draft.Side<0||
            voiceOutputSetupOpen||IsComposing()||vrPanel==null||!vrPanel.ConversationAvailable) return;
        var text=VrcChatbox.Normalize(draft.Translation);
        long now=vrConversationClock.ElapsedMilliseconds;
        int output=1-draft.Side;
        if(draft.SendsText&&!draft.TextSubmitted&&VrcChatbox.Validate(text)!=ChatboxResult.Ready) {
            draft.FeedbackFor(VrReplyStage.Failed,ui.Get("chatboxVrLimit"),now);
            return;
        }
        if(ListenCapture.FindVrChat()==0) {
            draft.FeedbackFor(VrReplyStage.Failed,ui.Get("voiceSendNoGame"),now);
            return;
        }
        bool skipVoice=false;
        if(draft.SendsVoice) {
            string error=ConversationVoiceProblem(output);
            if(error!=null) {
                if(draft.Direct&&draft.SendsText) {skipVoice=true;draft.Feedback=ui.Get(error);}
                else {draft.FeedbackFor(VrReplyStage.Failed,ui.Get(error),now);return;}
            }
        }
        draft.Stage=VrReplyStage.Sending;
        draft.Ticket=-1;
        if(draft.SendsText&&!draft.TextSubmitted) {
            var result=chatbox.Submit(text,Stopwatch.GetTimestamp());
            if(result!=ChatboxResult.Submitted) {
                if(result==ChatboxResult.Duplicate) {
                    draft.FeedbackFor(VrReplyStage.Finished,ui.Get("chatboxSubmitted"),now);
                    return;
                }
                draft.FeedbackFor(VrReplyStage.Failed,ui.Get("chatboxFailed"),now);
                return;
            }
            draft.TextSubmitted=true;
            chatboxSubmitted=true;
            vrHistory.MarkSent(draft.HistoryId);
            if(draft.LearnConfirmation(settings)) {
                try {settings.Save();}
                catch(Exception error) {Trace.TraceWarning("Reply hint preference: "+error.GetType().Name);}
            }
        }
        if(skipVoice) {
            draft.FeedbackFor(VrReplyStage.Failed,ui.Get("chatboxSubmitted")+" · "+draft.Feedback,now);
            draft.Expires=now+2100; // Preserve the normal hands-free interval when voice is unavailable.
        }
        else if(!draft.SendsVoice) draft.FeedbackFor(VrReplyStage.Finished,ui.Get("chatboxSubmitted"),now);
        else if(!BeginVoiceSend(output,draft.Direct,draft))
            draft.FeedbackFor(VrReplyStage.Failed,(draft.TextSubmitted?ui.Get("chatboxSubmitted")+" · ":"")+ui.Get("voiceSendFailed"),now);
    }
    void ShowVrConversationNotice(string text) {
        vrConversationNotice=text;
        vrConversationNoticeUntil=vrConversationClock.ElapsedMilliseconds+2200;
    }
    void DropVrReply(bool stopPlayback) {
        var draft=vrReply;
        vrReply=null;
        if(draft==null) return;
        if(draft.HistoryId==0&&!String.IsNullOrWhiteSpace(draft.Original))
            draft.HistoryId=vrHistory.AddUntranslatedReply(draft.Original);
        if(draft.Retry!=null) draft.Retry.Cancel();
        if(stopPlayback&&sending!=null&&sending.Conversation==draft) sending.Stop.Cancel();
    }
    void CancelVrReply() {
        if(!IsCurrentVrReply(vrReply)) return;
        bool isPlaying=vrReply.VoiceStarted;
        bool submitted=vrReply.TextSubmitted;
        if(vrReply.Translation.Length>0) chatboxRevision=-1;
        DropVrReply(true);
        if(voice!=null&&voice.Conversation!=null) CancelVoice();
        else ShowVoiceChoices(null);
        string notice=ui.Get(isPlaying?"voiceSendStopped":"voiceCancelled");
        ShowVrConversationNotice(submitted?ui.Get("chatboxSubmitted")+" · "+notice:notice);
        UpdateActions();
    }
    void RetryVrReply() {
        var draft=vrReply;
        if(!IsCurrentVrReply(draft)||!draft.Recoverable||draft.Expires<=vrConversationClock.ElapsedMilliseconds)return;
        if(draft.Stage==VrReplyStage.Failed&&draft.Translation.Length>0&&!draft.TooLong) {
            // Re-open for a fresh confirmation. Never submit on the recovery gesture.
            draft.Direct=false;
            PublishVrReply(draft,false);
        } else TranslateVrReplyAgain(draft,draft.Side,false,draft.TooLong);
    }
    async void TranslateVrReplyAgain(VrReplyDraft draft,int side,bool automatic,bool shorten=false) {
        if(!IsCurrentVrReply(draft)||voice!=null||draft.Retry!=null||IsComposing()||voiceOutputSetupOpen) return;
        ShowVoiceChoices(null);
        draft.Direct=automatic;
        draft.Stage=VrReplyStage.Working;
        status.Text=ui.Get("translating");
        draft.Ticket=-1;
        draft.Expires=long.MaxValue;
        string previous=draft.Translation;
        draft.Translation="";
        draft.Feedback="";
        draft.Side=side;
        var token=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        draft.Retry=token;
        try {
            string result=shorten?
                await api.RevisePair(ReplySettings(),draft.Original,previous,
                    "Shorten this translation to at most 144 characters for a chatbox. Keep the essential meaning.",
                    languages[1-side],ui,token.Token,languages[side],true,fixedVoiceTarget:true):
                await api.TranslateVrMicrophone(ReplySettings(),draft.Original,languages[side],languages[1-side],ui,token.Token);
            token.Token.ThrowIfCancellationRequested();
            if(!IsCurrentVrReply(draft)) return;
            draft.SetTranslation(side,result);
            ApplyDetectedText(side,draft.Original,result,fromVoice:true);
            draft.HistoryId=replyHistoryId;
            // An edited draft is a new result, even if a previous submission reached the game.
            draft.TextSubmitted=false;
            draft.VoiceStarted=false;
            PublishVrReply(draft,automatic);
        } catch(Exception error) {
            if(IsCurrentVrReply(draft)) {
                if(shorten) draft.Translation=previous;
                status.Text=RecordingTranslationError(error);
                draft.FeedbackFor(VrReplyStage.Failed,status.Text,vrConversationClock.ElapsedMilliseconds);
            }
        } finally {
            draft.Retry=null;
            token.Dispose();
            if(IsCurrentVrReply(draft)) UpdateActions();
        }
    }
    VrReplyDraft DisplayVrReply() {
        if(!IsCurrentVrReply(vrReply)) return null;
        if(vrConversationClock.ElapsedMilliseconds<vrReply.Expires) return vrReply;
        DropVrReply(false);
        return null;
    }
    void FillConversationFrame(VrOverlayFrame frame,VrReplyDraft draft) {
        if(draft==null) {
            if(vrConversationClock.ElapsedMilliseconds<vrConversationNoticeUntil) frame.ReplyLabel=vrConversationNotice;
            return;
        }
        frame.ReplyLabel=ui.Get("vrMyReply");
        frame.ReplyOriginal=draft.Original;
        frame.ReplyText=draft.Translation;
        frame.ReplyCanCancel=draft.CanCancel;
        frame.ReplyGuide=!draft.TextSubmitted&&draft.ShowGuide(settings.VrGuidedReplies);
        frame.ReplyFailed=(draft.Stage==VrReplyStage.Failed||draft.Stage==VrReplyStage.Ready&&draft.TooLong)&&!draft.TextSubmitted;
        frame.ReplyCanRetry=draft.Recoverable;
        frame.ReplyRestart=draft.Stage==VrReplyStage.Failed&&!draft.Recoverable&&!draft.TextSubmitted;
        if(draft.Recoverable)frame.Recovery=draft;
        frame.ReplyRetryLabel=ui.Get(draft.TooLong?"vrReplyShorten":
            draft.Stage==VrReplyStage.Failed&&draft.Translation.Length>0?"vrRestoreDraft":"vrReplyRetry");
        frame.ReplyTicket=draft.Stage==VrReplyStage.Ready&&!draft.TooLong?draft.Ticket:-1;
        if(draft.Verbatim&&draft.Stage==VrReplyStage.Ready&&draft.Feedback.Length>0&&!draft.TextSubmitted)
            frame.ReplyLabel=draft.Feedback;
        else if(draft.Verbatim&&draft.TextSubmitted)frame.ReplyLabel+=" · "+draft.Feedback;
        else if(draft.Feedback.Length>0&&draft.Stage!=VrReplyStage.Ready) {
            frame.ReplyText=draft.Feedback;
            if(draft.Translation.Length>0)frame.ReplyOriginal=draft.Translation;
        }
        switch(draft.Stage) {
            case VrReplyStage.Recording:
                if(voice!=null&&voice.Conversation==draft&&voice.HandsFree&&
                    vrConversationClock.ElapsedMilliseconds<draft.LastReceiptUntil&&!voice.Turn.HasSpeech) {
                    bool original=draft.ReceiptFrom!=null&&draft.ReceiptFrom.Verbatim;
                    frame.ReplyText=original?draft.LastSentText:draft.LastReceipt;
                    frame.ReplyOriginal=original?draft.ReceiptFrom.Original:draft.LastSentText;
                }
                frame.ReplyRecording=voice!=null&&voice.Conversation==draft&&voice.CanStop&&!voice.HandsFree;
                frame.ReplyRevising=frame.ReplyRecording&&voice.RevisionInstruction;
                frame.ReplyHint=ui.Get(voice!=null&&voice.RevisionInstruction?"vrReplyReviseSpeak":"stopRecording");
                break;
            case VrReplyStage.Working: frame.ReplyHint=ui.Get(draft.Original.Length==0?"recognizing":"translating");break;
            case VrReplyStage.Direction: frame.ReplyHint=ui.Get("voiceChooseDirection");break;
            case VrReplyStage.Ready:
                frame.ReplyOutputLabel=ui.Get("vrReplyOutput_"+(draft.TextSubmitted?"voice":draft.Output));
                frame.ReplyHint=draft.TooLong?ui.Get("vrReplyTooLong"):ui.Get("vrReplyConfirm",frame.ReplyOutputLabel);
                if(draft.Feedback.Length!=0) frame.ReplyLabel=draft.Feedback;
                break;
            case VrReplyStage.Sending:
                frame.ReplyHint=ui.Get(draft.VoiceStarted?"voiceSendPlaying":"voiceSendPrepare");
                break;
        }
    }
}

internal sealed class VrListeningCaptionQueue {
    const int MinimumDisplayMilliseconds=1250, MaximumReadyAgeSeconds=8;
    int generation=-1,mode=-1,current;
    long currentSince;
    internal long ShownAt {get;private set;}
    internal long VisibleUntil {get;private set;}
    bool hasTranslation;

    internal void Reset() {
        generation=mode=-1;current=0;currentSince=0;
        ShownAt=VisibleUntil=0;hasTranslation=false;
    }
    internal ListenSession.Line Select(IList<ListenSession.Line> lines,int session,int display,long now,DateTime wall,int hold=5) {
        if(lines==null) {Reset();return null;}
        if(generation!=session) {Reset();generation=session;}
        if(mode!=display) {
            // A mode change may hide a pending transcript, but never rewind to an older number.
            mode=display;
            currentSince=now-MinimumDisplayMilliseconds;
        }
        ListenSession.Line shown=null,next=null;
        foreach(var line in lines) {
            if(line.HistoryOnly) continue;
            bool translated=line.State==ListenSession.LineState.Translated&&!String.IsNullOrWhiteSpace(line.Translation);
            if(display==1&&!translated) continue;
            if(line.Number==current) {shown=line;continue;}
            if(line.Number<=current) continue;
            double ready=display==1?line.TotalSeconds:line.DecodeSeconds;
            if(wall-line.ReceivedAt.AddSeconds(ready)>TimeSpan.FromSeconds(MaximumReadyAgeSeconds)) continue;
            if(next==null||line.Number<next.Number) next=line;
        }
        if(next!=null&&(shown==null||now-currentSince>=MinimumDisplayMilliseconds)) {
            ShownAt=now;
            VisibleUntil=now+Math.Max(3,Math.Min(8,hold))*1000;
            hasTranslation=false;
            current=next.Number;currentSince=now;shown=next;
        }
        // A slow translation can arrive as its own original fades. Give just that
        // line a reading window. Do not postpone the next turn or replay history.
        if(shown!=null&&!hasTranslation&&shown.State==ListenSession.LineState.Translated&&
            !String.IsNullOrWhiteSpace(shown.Translation)) {
            hasTranslation=true;
            if(display!=2&&VisibleUntil<now+MinimumDisplayMilliseconds) {
                if(now>=VisibleUntil) ShownAt=now;
                VisibleUntil=now+Math.Max(3,Math.Min(8,hold))*1000;
            }
        }
        return shown;
    }
}

internal sealed partial class VrPanel {
    readonly VrConversationLayer captionLayer=new VrConversationLayer("caption",VrCaptionProfile.LowerLane,VrCaptionProfile.LowerHeight);
    readonly VrConversationLayer replyLayer=new VrConversationLayer("reply",VrCaptionProfile.UpperLane,VrCaptionProfile.UpperHeight);
    readonly VrListeningCaptionQueue captionQueue=new VrListeningCaptionQueue();
    int replyCueTicket=-1;
    string replyCue="",replyHelp="",cueAction="";
    Settings cueSettings;
    bool cueGuide;
    internal string CaptionBinding(string action) {
        var binding=GetWorkspaceBinding(action);
        if(binding==null)return "";
        if(binding.Gesture!=13&&binding.Key<6)return WorkspaceBindingLabel(action);
        var compact=new[]{"LT","RT","LG","RG","L Touch","R Touch"};
        if(binding.Gesture==13)return String.Join("+",System.Linq.Enumerable.Select(System.Linq.Enumerable.Distinct(binding.Keys),
            key=>key<6?WorkspaceKeyName(key):compact[key-6]));
        return compact[binding.Key-6]+(binding.Gesture==0?" ×2":binding.Gesture==1?"":" · "+
            locale().Get(binding.Gesture==3?"vrHoldShort":"ovrGesture_"+VrWorkspaceRules.Gestures[binding.Gesture]));
    }
    internal string ExtraReplyAction(VrOverlayFrame frame) {
        if(SaveWorkspace==null||!WorkspaceKeysReady||frame.ReplyTicket>=0||frame.Recovery!=null)return "";
        if(frame.ReplyRecording)return frame.ReplyRevising?"revise":"stop";
        if(frame.ReplyFailed)return frame.ReplyRestart&&ReplyKeysLinked?"confirm":"redo";
        return "";
    }
    internal string ReplyHelp() {
        return CaptionBinding("redo")+"  "+locale().Get("replySpeakAgain")+"      "+
            CaptionBinding("cancel")+"  "+locale().Get("cancel");
    }
    bool conversationAvailable;
    internal VrReplyDraft VisibleRecovery;
    internal int VisibleReplyTicket=-1;
    internal int ReplyVisibleAt {get;private set;}
    internal static bool ReplyEventAfterPaint(int when,int painted) {return unchecked(when-painted)>0;}
    internal bool ConversationAvailable {
        get {
            try {return conversationAvailable&&runtime!=null&&!suspended&&settings().VrOverlayEnabled&&WorkspaceConversationReady&&
                CaptureCaptionPosition.Completed&&capturePanelText==null&&!runtime.DashboardVisible;}
            catch(ExternalException) {return false;}
            catch(InvalidOperationException) {return false;}
        }
    }
    void UpdateConversation(VrOverlayFrame frame,long now,bool show) {
        if(workspaceCaptionDraft!=null&&capturePanelText==null&&!runtime.DashboardVisible) {
            conversationAvailable=false;VisibleReplyTicket=-1;VisibleRecovery=null;
            string sample=Word("Let's watch the sunset","一起去看日落吧");
            string reply=Word("Where should we meet?","在哪里见面？");
            captionLayer.Display(runtime,Word("Speaker 1","说话人 1"),sample,"夕日を見に行こう","",1,false,workspaceCaptionDraft);
            replyLayer.Display(runtime,locale().Get("vrMyReply"),"どこで会う？",reply,"",1,true,workspaceCaptionDraft);
            return;
        }
        var position=CaptureCaptionPosition;
        show=show&&position.Completed;
        conversationAvailable=show;
        if(!show) {HideConversation();return;}
        try {
            var caption=settings().VrConversationHud?
                captionQueue.Select(frame.CaptionLines,frame.CaptionGeneration,frame.CaptionDisplay,now,DateTime.Now,settings().VrCaptionHold):null;
            if(caption==null) {
                if(!settings().VrConversationHud||!frame.Listening) captionQueue.Reset();
                captionLayer.Hide(runtime);
            } else {
                if(now>=captionQueue.VisibleUntil) captionLayer.Hide(runtime);
                else {
                    float alpha=MotionTween.Enabled?Math.Min(1f,Math.Min((now-captionQueue.ShownAt+25)/145f,(captionQueue.VisibleUntil-now)/260f)):1f;
                    string text=frame.CaptionDisplay==2||String.IsNullOrWhiteSpace(caption.Translation)?caption.Original:caption.Translation;
                    string original=frame.CaptionDisplay==0&&text!=caption.Original?caption.Original:"";
                    string speaker=ListenSpeakers.Caption(caption.Speaker,locale(),caption.SpeakerAlias);
                    captionLayer.Display(runtime,speaker,text,original,"",alpha,false,position);
                }
            }
            if(frame.ReplyLabel.Length==0) replyLayer.Hide(runtime);
            else {
                bool guided=SaveWorkspace!=null&&frame.ReplyGuide&&(frame.ReplyTicket>=0||frame.ReplyFailed);
                string action=ExtraReplyAction(frame);
                if(replyCueTicket!=frame.ReplyTicket||cueSettings!=settings()||guided!=cueGuide||cueAction!=action) {
                    cueAction=action;
                    cueSettings=settings();
                    cueGuide=guided;
                    replyHelp=guided?ReplyHelp():"";
                    replyCueTicket=frame.ReplyTicket;
                    replyCue=action.Length==0?"":CaptionBinding(action);
                    if(replyCueTicket>=0) try {
                        replyCue=SaveWorkspace!=null?CaptionBinding("confirm"):
                            OvrRecordingBinding.DescribeActiveRecordShortcut(runtime.CurrentBinding(),locale());
                    } catch(InvalidOperationException) {}
                }
                string title=frame.ReplyLabel,footer=frame.ReplyHint,text=frame.ReplyText,command=locale().Get("chatboxSendShort");
                if(action.Length!=0&&replyCue.Length>0) {
                    if(frame.ReplyRecording) {
                        command=locale().Get("recordStopShort");
                        if(!frame.ReplyRevising) {
                            if(text.Length==0)text=locale().Get("hubRecording");
                            footer="";
                        }
                    } else {
                        command=locale().Get("replySpeakAgain");
                        if(footer.Length>0)title+="  ·  "+footer;
                        footer=guided?CaptionBinding("cancel")+"  "+locale().Get("cancel"):"";
                    }
                } else if(replyCue.Length>0) {
                    if(title==locale().Get("vrMyReply"))title+="  ·  "+locale().Get("replyAwaiting");
                    title+="  /  "+frame.ReplyOutputLabel;
                    footer=replyHelp;
                } else if(frame.ReplyFailed&&guided) {
                    if(footer.Length>0) title+="  ·  "+footer;
                    footer=replyHelp;
                }
                bool recover=frame.Recovery!=null&&SaveWorkspace!=null;
                string key=recover?CaptionBinding("confirm"):replyCue;
                if(recover&&frame.Recovery.TextSubmitted)footer=CaptionBinding("cancel")+"  "+locale().Get("cancel");
                replyLayer.Display(runtime,title,text,frame.ReplyOriginal,footer,1f,true,position,
                    key,recover?frame.ReplyRetryLabel:command);
            }
            VisibleRecovery=replyLayer.Visible?frame.Recovery:null;
            int visible=replyLayer.Visible?frame.ReplyTicket:-1;
            if(visible!=VisibleReplyTicket) ReplyVisibleAt=Environment.TickCount;
            VisibleReplyTicket=visible;
        } catch(ExternalException) {CloseConversationLayers(runtime);}
        catch(InvalidOperationException) {CloseConversationLayers(runtime);}
    }
    void HideConversation() {
        VisibleRecovery=null;VisibleReplyTicket=-1;conversationAvailable=false;
        if(runtime==null) return;
        captionLayer.Hide(runtime);replyLayer.Hide(runtime);
    }
    void CloseConversationLayers(VrRuntime session) {
        VisibleRecovery=null;VisibleReplyTicket=-1;conversationAvailable=false;
        captionQueue.Reset();
        replyCueTicket=-1;replyCue="";replyHelp="";cueSettings=null;
        captionLayer.Close(session);replyLayer.Close(session);
    }
}

internal sealed class VrConversationLayer {
    const int Width=VrCaptionProfile.TextureWidth;
    readonly string suffix;
    readonly float y;
    readonly int height;
    ulong handle;
    VrOverlayTexture texture;
    string last="";
    bool raw;
    float alpha=-1;
    float size=0;
    int horizontal=int.MinValue,vertical=int.MinValue;
    internal bool Visible {get;private set;}

    internal VrConversationLayer(string suffix,float y,int height) {this.suffix=suffix;this.y=y;this.height=height;}
    internal void Display(VrRuntime runtime,string title,string text,string original,string hint,float opacity,bool reply,VrCaptionProfile position,
        string cue="",string send="") {
        if(handle==0) {
            handle=runtime.CreatePanel(Width,(uint)height,"karma114514.vrctranslate.conversation."+suffix,VrCaptionProfile.PanelWidth);
            runtime.PointerInput(handle,false);
        }
        var scale=position.SizeMultiplier;
        if(size!=scale||horizontal!=position.Horizontal||vertical!=position.Vertical) {
            if(size!=scale) runtime.SetPanelWidth(handle,VrCaptionProfile.PanelWidth*scale);
            runtime.Position(handle,position.Pose(y),0);
            size=scale;horizontal=position.Horizontal;vertical=position.Vertical;
        }
        opacity*=position.OpacityMultiplier;
        string signature=String.Join("\0",title,text,original,hint,cue,send);
        if(last!=signature) {
            using(var bitmap=Draw(height,title,text,original,hint,reply,cue,send)) Upload(runtime,bitmap);
            last=signature;
        }
        if(Math.Abs(alpha-opacity)>.025f) {runtime.SetPanelAlpha(handle,opacity);alpha=opacity;}
        if(!Visible) {runtime.Show(handle);Visible=true;}
    }
    // Keep the approved lane and type size for ordinary messages. Only compact a
    // long sentence when even the standard wrapped label would be truncated.
    static void Sentence(Graphics g,string text,Font font,Color color,Rectangle area,bool center) {
        if(!VrText.CaptionFits(g,text,font,area)) {
            for(int size=27;size>=19;size-=2) {
                using(var smaller=new Font(font.FontFamily,size,font.Style,GraphicsUnit.Pixel)) {
                    if(size==19||VrText.CaptionFits(g,text,smaller,area)) {
                        VrPanel.Label(g,text,smaller,color,area,center);return;
                    }
                }
            }
        }
        VrPanel.Label(g,text,font,color,area,center);
    }
    // Borrow space between the two text rows only, never from the other speaker
    // or the controller hint. The ordinary one-line reading stays unchanged.
    static bool LongPair(Graphics g,string text,string detail,Font secondary,Color ink,Color muted,Rectangle body,int detailHeight,bool center) {
        if(detail.Length==0||VrText.CaptionFits(g,detail,secondary,new Rectangle(0,0,body.Width,detailHeight)))return false;
        foreach(int size in new[]{29,25,22,20,19,18,17,16}) {
            using(var first=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var second=new Font("Segoe UI",Math.Max(15,Math.Min(19,size-3)),GraphicsUnit.Pixel)) {
                // Two unusually long lines may need a condensed setting. Preserve
                // glyph height, and leave the full text available in history.
                for(int extra=0;extra<=(size==16?36:0);extra+=6) {
                    int width=body.Width*(100+extra)/100;
                    int h1=VrText.Measure(g,text,first,width).Height;
                    int h2=VrText.Measure(g,detail,second,width).Height;
                    if(h1+h2>body.Height)continue;
                    var state=g.Save();
                    try {
                        g.SetClip(body);
                        g.TranslateTransform(body.X,body.Y);
                        g.ScaleTransform(body.Width/(float)width,1);
                        int split=body.Height-h2;
                        VrPanel.Label(g,text,first,ink,new Rectangle(0,0,width,split),center);
                        VrPanel.Label(g,detail,second,muted,new Rectangle(0,split,width,h2),center);
                    } finally {g.Restore(state);}
                    return true;
                }
            }
        }
        return false;
    }
    internal static Bitmap Draw(int height,string title,string text,string original,string hint,bool reply,string cue="",string send="") {
        var bitmap=new Bitmap(Width,height,PixelFormat.Format32bppArgb);
        var paper=Color.FromArgb(247,16,30,26);
        var ink=Color.FromArgb(242,251,246);
        var muted=Color.FromArgb(204,225,215);
        var edge=Color.FromArgb(162,191,170);
        using(var g=Graphics.FromImage(bitmap))
        using(var heading=new Font("Segoe UI",18,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var secondary=new Font("Segoe UI",20,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var main=new Font("Segoe UI",35,FontStyle.Bold,GraphicsUnit.Pixel)) {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            VrPanel.Surface(g,new Rectangle(7,4,Width-14,height-8),paper,reply?edge:paper,16);
            string detail=original;
            if(!reply) {
                if(title.Length>0) detail=detail.Length==0?title:title+"  ·  "+detail;
                if(LongPair(g,text,detail,secondary,ink,muted,new Rectangle(33,11,Width-66,height-22),38,true))return bitmap;
                Sentence(g,text,main,ink,new Rectangle(32,detail.Length==0?16:12,Width-64,detail.Length==0?height-32:height-61),true);
                if(detail.Length>0) VrPanel.Label(g,detail,secondary,muted,new Rectangle(33,height-49,Width-66,38),true);
                return bitmap;
            }
            VrPanel.Label(g,title,heading,muted,new Rectangle(28,12,Width-56,24),false);
            bool hasCue=cue.Length>0&&send.Length>0;
            int bottom=hasCue?height-55:hint.Length>0?height-50:height-11;
            bool paired=LongPair(g,text,detail,secondary,ink,muted,new Rectangle(28,36,Width-56,bottom-36),29,false);
            if(!paired)Sentence(g,text,main,ink,new Rectangle(28,36,Width-56,detail.Length==0?bottom-36:66),false);
            int available=Width-56;
            if(hasCue) {
                int key=Math.Min(340,Math.Max(42,VrText.Measure(g,cue,heading,340).Width+20));
                int name=Math.Max(45,VrText.Measure(g,send,heading,155).Width+12);
                var chip=new Rectangle(Width-26-key-name-14,height-55,key+name+14,38);
                VrPanel.Surface(g,chip,Color.FromArgb(211,239,220),edge,9);
                var keyCap=new Rectangle(chip.X+6,chip.Y+5,key,28);
                VrPanel.Surface(g,keyCap,paper,edge,7);
                VrPanel.Label(g,cue,heading,ink,keyCap,true);
                VrPanel.Label(g,send,heading,paper,new Rectangle(keyCap.Right,chip.Top,name+6,chip.Height),true);
                available=chip.Left-44;
            }
            if(!paired&&detail.Length>0) {
                int top=VrText.Measure(g,text,main,Width-56).Height<=50?91:102;
                VrPanel.Label(g,detail,secondary,muted,new Rectangle(28,top,Width-56,Math.Min(29,bottom-top)),false);
            }
            if(hint.Length>0) {
                var bounds=new Rectangle(28,height-50,available,36);
                var font=hasCue?heading:secondary;
                if(VrText.CaptionFits(g,hint,font,bounds)) VrPanel.Label(g,hint,font,muted,bounds,false);
                else using(var small=new Font("Segoe UI",14,FontStyle.Bold,GraphicsUnit.Pixel))
                    VrPanel.Label(g,hint,small,muted,bounds,false);
            }
        }
        return bitmap;
    }
    void Upload(VrRuntime runtime,Bitmap bitmap) {
        byte[] pixels=new byte[Width*height*4];
        VrOverlayTexture.ReadRgba(bitmap,pixels);
        var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try {
            var data=pin.AddrOfPinnedObject();
            if(!raw) {
                try {
                    if(texture==null) texture=new VrOverlayTexture(runtime.GraphicsAdapter(),Width,(uint)height);
                    texture.Update(data);runtime.Texture(handle,texture);
                    return;
                } catch(ExternalException) {raw=true;}
                catch(InvalidOperationException) {raw=true;}
            }
            runtime.Texture(handle,data,Width,(uint)height);
            if(texture!=null) {texture.Dispose();texture=null;}
        } finally {pin.Free();}
    }
    internal void Hide(VrRuntime runtime) {
        if(Visible&&handle!=0) runtime.Hide(handle);
        Visible=false;
    }
    internal void Close(VrRuntime runtime) {
        if(handle!=0&&runtime!=null) {runtime.Hide(handle);runtime.DestroyPanel(handle);}
        if(texture!=null) {texture.Dispose();texture=null;}
        handle=0;Visible=raw=false;last="";alpha=-1;size=0;horizontal=vertical=int.MinValue;
    }
}
}
