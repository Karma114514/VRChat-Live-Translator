using System;
using System.Diagnostics;

namespace VrLanguage {
internal sealed partial class PairWindow {
    long workspaceRecordAt=-1000,workspaceResumeAt,workspaceGameCheckAt;
    bool workspaceGameRunning;
    readonly ListeningReference listeningReference=new ListeningReference();
    void BindWorkspace(VrPanel panel) {
        panel.DesktopEditingKeys=()=>editingDesktopShortcuts||showingOvrShortcut;
        panel.SelectRecordingMode=ChooseRecordingMode;
        panel.SaveWorkspace=ApplyWorkspaceSettings;
        panel.WorkspaceLanguage=SelectLanguage;
        panel.WorkspaceSwap=()=>SwapLanguages(false);
        panel.WorkspaceVoiceCable=()=>BeginInvoke(new Action(()=>OpenVoiceOutput(false,true)));
        panel.WorkspaceToggleConversation=ToggleWorkspaceConversation;
        panel.WorkspaceHandsFree=UpdateWorkspaceHandsFree;
        panel.WorkspacePhase=WorkspaceReplyPhase;
        panel.WorkspaceShortcut=DispatchWorkspaceShortcut;
        panel.WorkspaceSend=SendWorkspaceHistory;
        panel.WorkspaceVoiceAvailable=WorkspaceHistoryVoiceAvailable;
        panel.WorkspaceRead=ReadWorkspaceHistory;
    }
    bool ApplyWorkspaceSettings(Action<Settings> change) {
        if(resourcesDisposed)return false;
        var current=settings;
        var next=settings.Clone();
        change(next);
        try {next.Save();}
        catch {status.Text=ui.Get("saveFailed");return false;}
        if(current.OriginalSpeech!=next.OriginalSpeech||current.SpeechLock!=next.SpeechLock) {
            if(!modeClosing)CloseModes(true);
            CancelVoiceSend(false);InvalidatePending();
        }
        settings=next;
        if(center!=null)center.SharedChanged(current,next);
        if(vrPanel!=null) vrPanel.WorkspaceRefresh();
        if(current.DesktopAppearance!=next.DesktopAppearance)ApplyAppearance(DesktopTheme.FromId(next.DesktopAppearance));
        if(current.DeviceId!=next.DeviceId||current.DeviceName!=next.DeviceName)UpdateDesktopShortcuts();
        ReconcileAutomaticReply(current);
        if(current.ListenMode!=next.ListenMode||current.ListenDevice!=next.ListenDevice||
            current.ListenProcess!=next.ListenProcess||current.ListenSourceLanguage!=next.ListenSourceLanguage||
            current.ListenSpeakers!=next.ListenSpeakers) {
            if(listenSession!=null) {StopListening();restartListening=true;}
            UpdateListening();
        } else if(current.ListenTargetLanguage!=next.ListenTargetLanguage||current.ListenDisplay!=next.ListenDisplay) {
            if(listenSession!=null)listenSession.UpdateTarget(ListenTarget);
            UpdateListening();
        }
        return true;
    }
    void ReconcileAutomaticReply(Settings previous) {
        var draft=vrReply;
        if(!IsCurrentVrReply(draft)||!draft.Direct||!draft.CanCancel||draft.VoiceStarted)return;
        bool changedInput=previous.DeviceId!=settings.DeviceId||previous.DeviceName!=settings.DeviceName;
        bool changedOutput=previous.VoiceSendOutput!=settings.VoiceSendOutput||
            previous.VrReplyOutput=="both"&&settings.VrReplyOutput!="both";
        bool preparing=draft.Stage==VrReplyStage.Sending;
        if((!settings.VrReplyDirect&&(!draft.TextSubmitted||preparing))||
            (changedInput&&voice!=null&&voice.Conversation==draft)||
            (changedOutput&&preparing&&draft.SendsVoice)) {
            CancelVrReply();
        } else if(changedOutput) draft.DisablePendingVoice();
    }
    void ToggleWorkspaceConversation() {
        if(!settings.VrReplyDirect&&(settings.VrCaptionPosition==null||!settings.VrCaptionPosition.Completed)) {
            if(vrPanel!=null)vrPanel.OpenWorkspaceCalibration(false);
            return;
        }
        if(!settings.VrReplyDirect&&(!VrVoiceReady()||!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName))) {
            if(!String.IsNullOrWhiteSpace(settings.DeviceName)&&!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName))
                status.Text=ui.Get("voiceSendCaptureLoop");
            ShowVrConversationNotice(status.Text);
            return;
        }
        ApplyWorkspaceSettings(s=>s.VrReplyDirect=!s.VrReplyDirect);
    }
    VrWorkspacePhase WorkspaceReplyPhase() {
        if(!IsCurrentVrReply(vrReply)) return voice==null?VrWorkspacePhase.Idle:VrWorkspacePhase.Working;
        if(voice!=null&&voice.RevisionInstruction&&voice.CanStop) return VrWorkspacePhase.RevisionRecording;
        switch(vrReply.Stage) {
            case VrReplyStage.Recording:return VrWorkspacePhase.Recording;
            case VrReplyStage.Ready:return VrWorkspacePhase.Review;
            case VrReplyStage.Failed:return vrReply.Recoverable?VrWorkspacePhase.Retry:VrWorkspacePhase.Failed;
            case VrReplyStage.Finished:return VrWorkspacePhase.Idle;
            default:return VrWorkspacePhase.Working;
        }
    }
    bool EditingAnyShortcut {
        get {return editingDesktopShortcuts||showingOvrShortcut||vrPanel!=null&&vrPanel.EditingBindings;}
    }
    void DispatchWorkspaceShortcut(string action) {
        if(resourcesDisposed||EditingAnyShortcut||voiceOutputSetupOpen||IsComposing())return;
        switch(action) {
            case "mode":ChooseRecordingMode(!settings.OriginalSpeech,settings.SpeechLock);return;
            case "conversation":ToggleWorkspaceConversation();return;
            case "listen":ToggleVrListening();return;
            case "cancel":workspaceResumeAt=vrConversationClock.ElapsedMilliseconds+1500;CancelVrReply();return;
            case "revise":ToggleVrVoiceRevision();return;
        }
        long now=vrConversationClock.ElapsedMilliseconds;
        if(now-workspaceRecordAt<300)return;
        workspaceRecordAt=now;
        if(action=="stop") {
            if(voice!=null&&voice.CanStop&&voice.Conversation!=null&&!voice.RevisionInstruction)FinishRecording(voice);
            return;
        }
        if(action=="redo"||action=="confirm"&&WorkspaceReplyPhase()==VrWorkspacePhase.Failed&&
                vrPanel!=null&&vrPanel.ReplyKeysLinked) {
            var pending=DisplayVrReply();
            if(pending==null||pending.TextSubmitted)return;
            CancelVrReply();
            if(voice==null)ToggleVrConversationRecord();
            return;
        }
        if(action=="confirm") {
            var draft=DisplayVrReply();
            if(draft==null||vrPanel==null||!vrPanel.ConversationAvailable)return;
            if(draft.Recoverable) {
                if(vrPanel.VisibleRecovery==draft)RetryVrReply();
                return;
            }
            if(!draft.CanSubmit(vrPanel.VisibleReplyTicket,now))return;
        }
        if(action=="record"&&WorkspaceReplyPhase()==VrWorkspacePhase.Idle||action=="confirm")ToggleVrConversationRecord();
    }
    void ToggleVrVoiceRevision() {
        var draft=vrReply;
        if(draft!=null&&draft.Verbatim)return;
        if(voice!=null&&voice.RevisionInstruction) {FinishRecording(voice);return;}
        if(voice!=null||!IsCurrentVrReply(draft)||draft.Stage!=VrReplyStage.Ready||draft.TextSubmitted||!VrVoiceReady())return;
        draft.Direct=false;
        draft.Stage=VrReplyStage.Recording;draft.Ticket=-1;draft.Expires=long.MaxValue;
        StartRecording(null,false,draft,revisionInstruction:true);
    }
    void UpdateWorkspaceHandsFree(bool canCapture) {
        var session=voice;
        if(!settings.VrReplyDirect||!canCapture||voiceOutputSetupOpen||showingOvrShortcut||
            editingDesktopShortcuts||resourcesDisposed||!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName)) {
            if(session!=null&&session.HandsFree&&session.CanStop)CancelVrReply();
            return;
        }
        if(sending!=null||reading!=null||vrConversationClock.ElapsedMilliseconds<workspaceOutputQuietAt) {
            if(session!=null&&session.HandsFree&&session.CanStop)CancelVrReply();
            return;
        }
        long now=vrConversationClock.ElapsedMilliseconds;
        if(now>=workspaceGameCheckAt) {
            workspaceGameCheckAt=now+1000;
            workspaceGameRunning=ListenCapture.FindVrChat()!=0;
        }
        if(!workspaceGameRunning) {
            if(session!=null&&session.HandsFree&&session.CanStop)CancelVrReply();
            return;
        }
        if(session!=null||!settings.VrWorkspaceConfigured||request!=null||screenshotOperation!=null||debounce.Enabled||IsComposing())return;
        if(vrPanel==null||!vrPanel.ConversationAvailable||!VrVoiceReady()||pendingVoiceText!=null)return;
        if(now<workspaceResumeAt)return;
        var receipt=IsCurrentVrReply(vrReply)&&now<vrReply.Expires?vrReply:null;
        if(receipt!=null&&!receipt.SentAutomatically)return;
        InvalidatePending();
        string output=HasVoiceOutput&&settings.VrReplyOutput=="both"?"both":"text";
        vrReply=new VrReplyDraft(revision,true,output);
        if(receipt!=null) {
            receipt.ReceiptFrom=null;vrReply.ReceiptFrom=receipt;
            vrReply.LastReceipt=receipt.Feedback;
            vrReply.LastSentText=receipt.Translation;
            vrReply.LastReceiptUntil=receipt.Expires;
        }
        StartRecording(null,false,vrReply,true);
    }
    long workspaceOutputQuietAt;
    bool HandsFreeSilence(RecordingSession session) {
        if(session.Turn.Complete)return true;
        if(Recorder.ShouldFinish(session.Clock.Elapsed.TotalSeconds,session.Capture.Finished)) {
            if(session.Turn.HasSpeech)return true;
            workspaceResumeAt=vrConversationClock.ElapsedMilliseconds+240;
            CancelVrReply();
        }
        return false;
    }
    string WorkspaceHistoryLanguage(VrHistoryEntry entry) {
        if(entry.Verbatim)return entry.OriginalLanguage;
        return String.IsNullOrEmpty(entry.TranslationLanguage)||entry.TranslationLanguage=="auto"?languages[ResultSide].Code:entry.TranslationLanguage;
    }
    bool WorkspaceHistoryVoiceAvailable(VrHistoryEntry entry) {
        return HasVoiceOutput&&!VoiceSendConflict&&!voiceOutputSetupOpen&&VoiceSendRules.SpeechProfile(settings,WorkspaceHistoryLanguage(entry))!=null;
    }
    string SendWorkspaceHistory(VrHistoryEntry entry,bool synthesize) {
        if(entry.Source!=VrHistorySource.Reply||voiceOutputSetupOpen||resourcesDisposed||vrPanel==null||vrPanel.WorkspacePageOpen)return "";
        string text=entry.Outgoing;
        if(String.IsNullOrWhiteSpace(text))return ui.Get("chatboxInvalid");
        if(ListenCapture.FindVrChat()==0)return ui.Get("voiceSendNoGame");
        if(synthesize) {
            if(!WorkspaceHistoryVoiceAvailable(entry))return ui.Get("voiceSendNoRoute");
            if(sending!=null)return ui.Get("voiceSendPlaying");
            var profile=VoiceSendRules.SpeechProfile(settings,WorkspaceHistoryLanguage(entry));
            RunVoiceSend(new VoiceSendJob(settings.VoiceSendOutput,text,ResultSide,false,profile,historyId:entry.Id));
            return ui.Get("voiceSendPrepare");
        }
        var result=chatbox.Submit(text,Stopwatch.GetTimestamp());
        if(result==ChatboxResult.Submitted) {chatboxSubmitted=true;vrHistory.MarkSent(entry.Id);}
        return ui.Get(result==ChatboxResult.TooLong?"chatboxVrLimit":result==ChatboxResult.Submitted||result==ChatboxResult.Duplicate?
            "chatboxSubmitted":result==ChatboxResult.Invalid?"chatboxInvalid":"chatboxFailed");
    }
    void ReadWorkspaceHistory(VrHistoryEntry entry) {
        string language=WorkspaceHistoryLanguage(entry);
        if(!StellaSupports(language)||!QuickPresets.CanReuseDeepSeekKey(settings.Translation))return;
        string text=entry.Outgoing;
        if(String.IsNullOrWhiteSpace(text))return;
        StopReadAloud();
        var next=new ReadAloudSession(ResultSide,text,language);
        reading=next;
        RefreshReadAloudActions();
        readingTail=ReadAfter(readingTail,next,settings.Translation,ui);
    }
}
}
