using System;
using System.Diagnostics;
using System.Drawing;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace VrLanguage {
internal sealed partial class PairWindow {
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnregisterHotKey(IntPtr window,int id);

    readonly IconButton record=new IconButton("microphone");
    readonly Timer voiceTick=new Timer { Interval=125 };
    readonly RowStyle voiceChoiceRow=new RowStyle(SizeType.Absolute,0);
    readonly Label voiceQuestion=Style.Label("",10,Style.Muted);
    readonly TextBox voicePreview=Style.Box(true,11);
    readonly Button[] voiceChoices=new Button[2];
    Control voiceChoicePanel;
    RecordingSession voice;
    string pendingVoiceText;
    bool voiceHotkeyStarted;

    sealed class RecordingSession {
        public readonly CancellationTokenSource Cancel=new CancellationTokenSource();
        public readonly TaskCompletionSource<bool> End=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Stopwatch Clock=new Stopwatch();
        public Recorder Capture;
        internal ReplyChange Change;
        internal bool Situation;
        internal VrReplyDraft Conversation;
        internal bool HandsFree;
        internal bool RevisionInstruction;
        internal string RevisionFailure;
        internal HandsFreeTurn Turn;
        internal int VrSourceSide=-1;
        internal int SendArm=-1;
        public bool CanStop { get { return !End.Task.IsCompleted&&!Cancel.IsCancellationRequested; } }
    }

    Control VoiceChoicePanel() {
        var panel=new TableLayoutPanel { Dock=DockStyle.Fill,Margin=new Padding(0,5,0,0),Padding=new Padding(4,0,4,0),
            ColumnCount=2,RowCount=3,BackColor=Style.Panel,Visible=false };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,28));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        voiceQuestion.Dock=DockStyle.Fill;
        voiceQuestion.AutoSize=false;
        panel.Controls.Add(voiceQuestion,0,0);
        panel.SetColumnSpan(voiceQuestion,2);
        voicePreview.Margin=new Padding(4,1,4,1);
        var previewPanel=Style.Scrollable(voicePreview);
        panel.Controls.Add(previewPanel,0,1);
        panel.SetColumnSpan(previewPanel,2);
        for(int i=0;i<2;i++) {
            int side=i;
            voiceChoices[i]=PairUi.Action("",()=>ChooseVoiceDirection(side));
            voiceChoices[i].Dock=DockStyle.Fill;
            panel.Controls.Add(voiceChoices[i],i,2);
        }
        voiceChoicePanel=panel;
        return panel;
    }

    void InitializeVoice() {
        recordHost.Controls.Add(record);
        recordHost.Controls.Add(recordArrow);
        recordArrow.Click+=(s,e)=>ShowRecordingModes();
        record.Click+=(s,e)=>ToggleRecordingFromButton();
        voiceTick.Tick+=(s,e)=>{
            if(record.Visible&&record.RecordingWave&&MotionTween.Enabled) record.Invalidate();
            var session=voice;
            if(session==null||session.Capture==null||!session.CanStop) return;
            if(session.HandsFree?HandsFreeSilence(session):Recorder.ShouldFinish(session.Clock.Elapsed.TotalSeconds,session.Capture.Finished)) {
                FinishRecording(session);
                return;
            }
            status.Text=ui.Get("recordingNow",(int)session.Clock.Elapsed.TotalSeconds,Recorder.MaxDurationSeconds);
        };
        Shown+=(s,e)=>{
            if(show==null) return;
            voiceHotkeyStarted=true;
            UpdateDesktopShortcuts();
            UpdateOvrHotkeys();
        };
    }
    bool HasVoiceProvider() {
        return settings.Recognition.IsConfigured||QuickPresets.CanReuseDeepSeekKey(settings.Translation);
    }
    protected override void OnHandleDestroyed(EventArgs e) {
        ReleaseDesktopHotkeys();
        ReleaseOvrHotkeys();
        base.OnHandleDestroyed(e);
    }
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        if(voiceHotkeyStarted) UpdateDesktopShortcuts();
        if(voiceHotkeyStarted) UpdateOvrHotkeys();
    }
    protected override void WndProc(ref Message message) {
        if(message.Msg==0x0312&&DispatchDesktopHotkey(message.WParam.ToInt32())) return;
        if(message.Msg==0x0312&&DispatchOvrHotkey(message.WParam.ToInt32())) return;
        base.WndProc(ref message);
    }

    void RefreshVoiceLabels() {
        voiceQuestion.Text=ui.Get("voiceDirection");
        voicePreview.AccessibleName=ui.Get("voiceTranscript");
        foreach(Control child in voicePreview.Parent.Controls)
            if(child is TextScrollRail) child.AccessibleName=ui.Get("verticalScrollbar");
        for(int i=0;i<voiceChoices.Length;i++) {
            string label=ui.Get("voiceUseLanguage",languages[i].Name(ui));
            voiceChoices[i].Text=label;
            Tooltip(voiceChoices[i],label);
        }
    }
    void RefreshVoiceActions() {
        if(resourcesDisposed) return;
        bool canStop=voice!=null&&voice.CanStop;
        record.Enabled=canStop||voice==null;
        record.RecordingWave=canStop;
        if(canStop) record.Invalidate();
        record.SetIcon(canStop?"stop":"microphone");
        record.BackColor=canStop?DesktopTheme.Current.Recording:DesktopTheme.Current.Button;
        string setup=voice==null?VoiceSetupProblem():null;
        record.ForeColor=canStop?DesktopTheme.Current.OnRecording:setup==null?Style.Text:DesktopTheme.Current.Disabled;
        record.AccessibleDescription=setup??"";
        string label=ui.Get(canStop?"stopRecording":"startRecording");
        if(record.AccessibleName!=label) record.AccessibleName=label;
        string shortcut=DesktopShortcutText(DesktopShortcutAction.Record);
        SetTooltipText(record,setup??(DesktopShortcutOccupied(DesktopShortcutAction.Record)?ui.Get("voiceHotkeyInUse",shortcut):
            shortcut.Length==0?label:label+" ("+shortcut+")"));
        UpdateRecordCaption();
    }
    void UpdateRecordCaption() {
        recordArrow.AccessibleName=ui.Get("recordMode");
        record.SetCaption("","");
    }
    void MoveRecordIcon(int side) {
        var host=paneContents[side];
        if(recordHost.Parent==host) return;
        var previous=recordHost.Parent;
        if(previous!=null) previous.SuspendLayout();
        host.SuspendLayout();
        try {
            if(previous!=null) previous.Controls.Remove(recordHost);
            recordColumns[side].Width=78;
            recordColumns[1-side].Width=0;
            record.Dock=DockStyle.Fill;
            host.Controls.Add(recordHost,9,1);
        } finally {
            host.ResumeLayout(true);
            if(previous!=null) previous.ResumeLayout(true);
        }
    }
    void ShowVoiceChoices(string transcript,bool fromScreenshot=false) {
        if(transcript==null||fromScreenshot) pendingDirectionVoiceArm=-1;
        if(pendingVoiceText==transcript&&pendingDirectionFromScreenshot==fromScreenshot) return;
        pendingVoiceText=transcript;
        pendingDirectionFromScreenshot=fromScreenshot;
        if(resourcesDisposed) return;
        var layout=voiceChoicePanel.Parent;
        layout.SuspendLayout();
        try {
            voiceChoicePanel.Visible=false;
            voiceQuestion.Text=ui.Get(fromScreenshot?"screenshotDirection":"voiceDirection");
            voicePreview.Text=transcript??"";
            voiceChoiceRow.Height=transcript==null?0:119;
            voiceChoicePanel.Visible=transcript!=null;
        } finally {layout.ResumeLayout();}
        QueueWorkspaceRefresh();
    }
    void CancelVoice() {
        ShowVoiceChoices(null);
        var session=voice;
        if(session==null) return;
        session.Cancel.Cancel();
        session.End.TrySetResult(false);
        if(!resourcesDisposed) voiceTick.Stop();
    }
    void CancelVoiceFromWindow() {
        if(voice!=null&&voice.Change!=null) CancelVoice();
        else {InvalidatePending();Queue();}
        status.Text=ui.Get("voiceCancelled");
    }
    void FinishRecording(RecordingSession session) {
        if(!session.CanStop) return;
        if(IsCurrentVrReply(session.Conversation)) {
            session.Conversation.Stage=VrReplyStage.Working;
            session.Conversation.StoppedAt=Stopwatch.GetTimestamp();
        }
        voiceTick.Stop();
        status.Text=ui.Get("recognizing");
        session.End.TrySetResult(true);
        UpdateActions();
    }
    bool VoiceActive(RecordingSession session) {
        return !resourcesDisposed&&!Disposing&&!IsDisposed&&!session.Cancel.IsCancellationRequested&&voice==session;
    }
    void ToggleRecordingFromButton() {
        if(voice==null&&!voiceOutputSetupOpen&&!resourcesDisposed&&!IsComposing()) {
            string setup=VoiceSetupProblem();
            if(setup!=null) {OpenSettings(!settings.Translation.IsConfigured||!HasVoiceProvider(),setup);return;}
        }
        ToggleRecording();
    }
    void ToggleRecording() {
        if(voiceOutputSetupOpen||resourcesDisposed||IsComposing()) return;
        if(voice!=null) { FinishRecording(voice); return; }
        if(!VoiceReady()) return;
        InvalidatePending();
        StartRecording(null);
    }
    string VoiceSetupProblem() {
        if(!settings.Translation.IsConfigured||!HasVoiceProvider()) return ui.Get("voiceConfigure");
        if(settings.DeviceId<0||String.IsNullOrWhiteSpace(settings.DeviceName)) return ui.Get("setupRecordingUnavailable");
        return null;
    }
    bool VoiceReady() {
        string setup=VoiceSetupProblem();
        if(setup==null) return true;
        status.Text=setup;
        return false;
    }
    bool VrVoiceReady() {
        if(PairLanguage.VrMicrophoneSide(settings.PairSwapped,languages[0],languages[1])>=0) return VoiceReady();
        status.Text=ui.Get("vrMicrophoneChooseLanguages");
        return false;
    }
    void StartRecording(ReplyChange change,bool situation=false,VrReplyDraft conversation=null,bool handsFree=false,bool revisionInstruction=false) {
        var snapshot=ReplySettings();
        var session=new RecordingSession {Change=change,Situation=situation,Conversation=conversation,HandsFree=handsFree,
            RevisionInstruction=revisionInstruction,Turn=handsFree?new HandsFreeTurn(listeningReference):null,
            VrSourceSide=conversation==null?-1:PairLanguage.VrMicrophoneSide(snapshot.PairSwapped,languages[0],languages[1]),
            SendArm=ArmAtRecording(change==null&&!situation&&conversation==null)};
        voice=session;
        status.Text=ui.Get("openingMicrophone");
        UpdateActions();
        RunRecording(session,snapshot,languages[0],languages[1]);
    }
    void ArmHandsFreeStop(RecordingSession session) {
        session.Turn.Completed=()=>{
            try {
                BeginInvoke((Action)(()=>{
                    if(VoiceActive(session)&&session.Capture!=null&&session.CanStop) FinishRecording(session);
                }));
            } catch(InvalidOperationException) { } // Window closing. The timer remains the fallback.
        };
    }
    async void RunRecording(RecordingSession session,Settings snapshot,PairLanguage first,PairLanguage second) {
        Recorder capture=null;
        try {
            if(session.HandsFree) ArmHandsFreeStop(session);
            capture=await Task.Run(()=>OpenCapture(snapshot,session.Cancel.Token,session.Turn));
            if(!VoiceActive(session)) return;
            if(capture==null) { status.Text=ui.Get("microphoneUnavailable"); return; }
            session.Capture=capture;
            session.Clock.Start();
            voiceTick.Start();
            if(!await session.End.Task||!VoiceActive(session)) return;
            session.Capture=null;
            var ending=capture;
            capture=null;
            // Device I/O and driver cleanup stay off the window's message thread.
            byte[] wave=await Task.Run(()=>{
                using(ending) {
                    if(session.Turn==null)return ending.Stop();
                    ending.FinishCapture();
                    return session.Turn.Wave();
                }
            });
            if(!VoiceActive(session)) return;
            speechTrace="PCM "+Math.Max(0,wave.Length-44)+" B";
            if(wave.Length<44+12000) { status.Text=ui.Get("recordingTooShort"); return; }
            if(ending.Peak<0.0001) { status.Text=ui.Get("recordingSilent"); return; }
            await ProcessRecordedWave(session,snapshot,wave,first,second);
        } catch(Exception) {
            if(VoiceActive(session)) status.Text=ui.Get("microphoneFailed");
        } finally {
            if(capture==null) CompleteVoiceSession(session);
            else ReleaseCapture(session,capture);
        }
    }
    async void ReleaseCapture(RecordingSession session,Recorder capture) {
        try { await Task.Run((Action)capture.Dispose); } catch { }
        CompleteVoiceSession(session);
    }
    // Last local attempt only. Never retain audio, words, endpoint URLs or raw provider tags.
    string speechTrace="";
    void CompleteVoiceSession(RecordingSession session) {
        if(voice==session) voice=null;
        session.Cancel.Dispose();
        if(resourcesDisposed||IsDisposed||Disposing) return;
        voiceTick.Stop();
        if(IsCurrentVrReply(session.Conversation)) CompleteConversationRecording(session.Conversation,session.RevisionFailure);
        UpdateActions();
    }
    static Recorder OpenCapture(Settings saved,CancellationToken token,HandsFreeTurn turn) {
        var device=Recorder.FindDevice(Recorder.Devices(),saved.DeviceId,saved.DeviceName);
        if(device==null) return null;
        token.ThrowIfCancellationRequested();
        var capture=new Recorder();
        try {
            if(turn!=null) capture.Block=turn.Observe;
            capture.Start(device.Id);
            return capture;
        } catch {
            capture.Dispose();
            throw;
        }
    }
    async Task ProcessRecordedWave(RecordingSession session,Settings snapshot,byte[] wave,PairLanguage first,PairLanguage second) {
        int fixedSide=session.VrSourceSide;
        if(session.Conversation!=null&&fixedSide<0) {
            status.Text=ui.Get("vrMicrophoneChooseLanguages");
            return;
        }
        bool original=snapshot.OriginalSpeech&&!session.RevisionInstruction&&!session.Situation&&session.Change==null;
        if(original&&PairLanguage.VrMicrophoneSide(false,first,second)<0){status.Text=ui.Get("vrMicrophoneChooseLanguages");return;}
        string reported=null;
        var microphoneLanguage=original?PairLanguage.Get(snapshot.SpeechLock):fixedSide<0?null:fixedSide==0?first:second;
        string transcript;
        try {
            if(!snapshot.Recognition.IsConfigured) {
                string key;
                try { key=snapshot.Translation.Key(); }
                catch(InvalidOperationException) {
                    if(VoiceActive(session)) status.Text=ui.Get("keyReadFailed");
                    return;
                }
                snapshot.Recognition=QuickPresets.DeepSeek(1,key);
            }
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var timer=Stopwatch.StartNew();
                string requested=microphoneLanguage==null?"auto":microphoneLanguage.Code;
                speechTrace="PCM "+Math.Max(0,wave.Length-44)+" B · lock "+requested+" · ASR "+(Api.FileOnlyRecognition(snapshot.Recognition)?"auto":requested);
                try {
                    transcript=await api.Transcribe(snapshot,wave,ui,timeout.Token,microphoneLanguage,
                        allowEmpty:original,detectedLanguage:code=>reported=code);
                    if(original&&Regex.IsMatch(transcript,@"^[\s\p{P}]*$")) {
                        if(!VoiceActive(session))return;
                        speechTrace+=" · empty";
                        status.Text=ui.Get("noTranscript");
                        if(session.Conversation!=null&&session.Conversation.Direct)session.Conversation.Unclear=true;
                        return;
                    }
                    if(VoiceActive(session))speechTrace+=" · text · "+(String.IsNullOrWhiteSpace(reported)?"?":SpeechMode.Matches(first,reported)?first.Code:SpeechMode.Matches(second,reported)?second.Code:"other");
                }catch{if(VoiceActive(session))speechTrace+=" · ASR-error";throw;}
                finally{if(VoiceActive(session))speechTrace+=" · "+timer.ElapsedMilliseconds+" ms";}
                timeout.Token.ThrowIfCancellationRequested();
            }
        } catch(OperationCanceledException) {
            if(VoiceActive(session)) status.Text=ui.Get("recognitionTimeout");
            return;
        } catch(ApiResponseException ex) {
            if(VoiceActive(session)) status.Text=ex.Message;
            return;
        } catch(InvalidOperationException ex) {
            if(VoiceActive(session)) status.Text=ex.Message;
            return;
        } catch {
            if(VoiceActive(session)) status.Text=ui.Get("recognitionFailed");
            return;
        }
        if(!VoiceActive(session)) return;
        if(original) {
            await ProcessOriginalSpeech(session,snapshot,transcript,reported,first,second);
            return;
        }
        if(session.RevisionInstruction) {
            var draft=session.Conversation;
            if(!IsCurrentVrReply(draft)||draft.Side!=fixedSide)return;
            status.Text=ui.Get("translating");
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(18));
                try {
                    string edited=await api.RevisePair(snapshot,draft.Original,draft.Translation,transcript,
                        fixedSide==0?second:first,ui,timeout.Token,microphoneLanguage,true,microphoneLanguage,fixedVoiceTarget:true);
                    if(!VoiceActive(session)||!IsCurrentVrReply(draft)||timeout.IsCancellationRequested)return;
                    ApplyDetectedText(fixedSide,draft.Original,edited,fromVoice:true);
                    draft.HistoryId=replyHistoryId;
                    draft.SetTranslation(fixedSide,edited);
                    draft.TextSubmitted=false;draft.VoiceStarted=false;
                } catch(Exception ex) {
                    if(VoiceActive(session)&&IsCurrentVrReply(draft)) status.Text=session.RevisionFailure=RecordingTranslationError(ex);
                }
            }
        } else if(session.Situation) {
            SetSituation(transcript,true);
            status.Text=ui.Get("situationActive");
        } else if(fixedSide>=0) await ProcessVrTranscript(session,snapshot,transcript,microphoneLanguage,fixedSide==0?second:first);
        else if(session.Change==null) await ProcessTranscript(session,snapshot,transcript,first,second);
        else await ReviseReply(session.Change,transcript,session.Cancel.Token);
    }
    string RecordingTranslationError(Exception error) {
        if(error is ApiResponseException||error is InvalidOperationException) return error.Message;
        return ui.Get(error is OperationCanceledException?"translateTimeout":
            error is HttpRequestException?"translateNetworkFailed":"translateFailed");
    }
    async Task ProcessVrTranscript(RecordingSession session,Settings snapshot,string transcript,PairLanguage from,PairLanguage to) {
        var draft=session.Conversation;
        if(!IsCurrentVrReply(draft)) return;
        // Retain the transcript and its original direction even when translation times out.
        draft.Original=transcript;
        draft.Side=session.VrSourceSide;
        status.Text=ui.Get("translating");
        try {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(18));
                string result=await api.TranslateVrMicrophone(snapshot,transcript,from,to,ui,timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if(!VoiceActive(session)||!IsCurrentVrReply(draft)) return;
                ApplyDetectedText(session.VrSourceSide,transcript,result,fromVoice:true);
                draft.SetTranslation(session.VrSourceSide,result);
                draft.HistoryId=replyHistoryId;
            }
        } catch(Exception ex) {
            if(VoiceActive(session)&&IsCurrentVrReply(draft)) {
                status.Text=RecordingTranslationError(ex);
                if(status.Text==ui.Get("vrMicrophoneLanguageMismatch",from.Name(ui)))draft.Side=-1;
            }
        }
    }
    async Task ProcessTranscript(RecordingSession session,Settings snapshot,string transcript,PairLanguage first,PairLanguage second) {
        status.Text=ui.Get("translating");
        string pendingStatus=ui.Get("voiceChooseDirection");
        try {
            VoiceTranslation result;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Cancel.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(18));
                result=await api.TranslateVoicePair(snapshot,transcript,first,second,ui,timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
            }
            if(!VoiceActive(session)) return;
            if(result.Source==null) {pendingDirectionVoiceArm=session.SendArm;ShowVoiceChoices(transcript);return;}
            int side=result.Source==first?0:1;
            ApplyDetectedText(side,transcript,result.Text,fromVoice:true);
            OfferAutomaticVoice(1-side,session.SendArm);
            return;
        } catch(InvalidOperationException ex) {
            if(!VoiceActive(session)) return;
            pendingDirectionVoiceArm=session.SendArm;ShowVoiceChoices(transcript);
            if(ex.Message==ui.Get("glossaryUnapplied")) pendingStatus=ex.Message;
        } catch(Exception ex) {
            pendingStatus=RecordingTranslationError(ex)+" · "+pendingStatus;
            // A recorded transcript remains available even if translation or direction detection failed.
            if(!VoiceActive(session)) return;
            pendingDirectionVoiceArm=session.SendArm;ShowVoiceChoices(transcript);
        } finally {
            if(VoiceActive(session)&&pendingVoiceText!=null) status.Text=pendingStatus;
        }
    }
    void ChooseVoiceDirection(int side) {
        var transcript=pendingVoiceText;
        if(transcript==null||IsComposing()) return;
        if(AutoSourceSide>=0) side=AutoSourceSide;
        if(vrReply!=null&&IsCurrentVrReply(vrReply)&&vrReply.Stage==VrReplyStage.Direction) {
            if(languages[side]!=PairLanguage.Auto) TranslateVrReplyAgain(vrReply,side,vrReply.Direct);
            return;
        }
        bool fromScreenshot=pendingDirectionFromScreenshot;
        int autoVoiceArm=pendingDirectionVoiceArm;
        InvalidatePending();
        SetTexts(side==0?transcript:"",side==1?transcript:"");
        source=side;
        sourceFromScreenshot=fromScreenshot;
        sourceFromVoice=!fromScreenshot;
        translatedSide=-1;
        currentResult=false;
        if(Api.PairTooLong(transcript)) { Queue(false); return; }
        BeginTranslation(autoVoiceArm);
    }
}
}
