using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal static class VoiceSendRules {
    internal static EndpointSettings SpeechProfile(Settings settings,string language) {
        if(PairWindow.StellaSupports(language)&&QuickPresets.CanReuseDeepSeekKey(settings.Translation))
            return new EndpointSettings {Url=QuickPresets.DeepSeekSpeech,Model="DeepSeek TTS",Protocol="deepseek-tts",
                Voice="stella",EncryptedKey=settings.Translation.EncryptedKey};
        return settings.Speech.IsConfigured?settings.Speech:null;
    }
    internal static bool Conflicts(Settings settings,string output) {
        return settings.ListenMode=="device"&&!String.IsNullOrEmpty(output)&&settings.ListenDevice==output;
    }
    internal static bool Automatic(bool armedWhenRecording,bool enabled,bool ordinaryRecording,bool sameArm) {
        return armedWhenRecording&&enabled&&ordinaryRecording&&sameArm;
    }
    internal static bool IsSafeAutomaticInput(string input) {
        if(String.IsNullOrWhiteSpace(input)||ListenCapture.IsVirtualSendName(input))return false;
        string name=input.ToLowerInvariant();
        return !name.Contains("stereo mix")&&!name.Contains("what u hear")&&!name.Contains("立体声混音")&&
            !name.Contains("立體聲混音")&&!name.Contains("ステレオ ミキサー")&&!name.Contains("loopback");
    }
    internal static bool Fresh(long queued,long now) {
        return now>=queued&&(now-queued)/(double)Stopwatch.Frequency<=8;
    }
}

internal sealed partial class PairWindow {
    readonly ReplyTicketButton[] voiceSendButtons={new ReplyTicketButton("voiceSend"),new ReplyTicketButton("voiceSend")};
    readonly ColumnStyle[] voiceSendColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    bool autoVoiceSend;
    bool voiceOutputSetupOpen;
    int voiceArm,voiceSendControlTicket;
    int pendingDirectionVoiceArm=-1;
    VoiceSendJob sending,queuedVoice;

    sealed class VoiceSendJob {
        internal readonly string Device,Text;
        internal readonly int Side;
        internal readonly int HistoryId;
        internal readonly bool Automatic;
        internal readonly EndpointSettings Profile;
        internal readonly VrReplyDraft Conversation;
        internal readonly long Queued=Stopwatch.GetTimestamp();
        internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
        internal VoiceSendJob(string device,string text,int side,bool automatic,EndpointSettings profile,VrReplyDraft conversation=null,int historyId=0) {
            Device=device;Text=text;Side=side;Automatic=automatic;Profile=profile;
            Conversation=conversation;
            HistoryId=conversation==null?historyId:conversation.HistoryId;
        }
    }
    bool HasVoiceOutput {get {return !String.IsNullOrWhiteSpace(settings.VoiceSendOutput);}}
    bool VoiceSendConflict {get {return listenSession!=null&&VoiceSendRules.Conflicts(settings,settings.VoiceSendOutput);}}
    int VoiceSendTicket(int side) {
        if(settingsOpen||voiceOutputSetupOpen||resourcesDisposed) return -1;
        if(sending!=null) return sending.Side==side&&!sending.Stop.IsCancellationRequested?voiceSendControlTicket:-1;
        int ticket=ChatboxTicket(side);
        return HasVoiceOutput&&!VoiceSendConflict&&ticket>=0&&VoiceSendRules.SpeechProfile(settings,languages[side].Code)!=null?
            voiceSendControlTicket:-1;
    }
    void RefreshVoiceSend() {
        for(int i=0;i<2;i++) {
            bool active=sending!=null&&sending.Side==i;
            bool show=(HasVoiceOutput&&i==ResultSide)||active;
            var button=voiceSendButtons[i];
            button.Visible=show;voiceSendColumns[i].Width=show?48:0;
            button.Enabled=VoiceSendTicket(i)>=0;
            button.SetIcon(active?"stop":"voiceSend");
            Tooltip(button,ui.Get(active?"voiceSendStop":"voiceSendManual"));
        }
    }
    void InvalidateVoiceSendTicket() {voiceSendControlTicket++;}
    int ArmAtRecording(bool ordinary) {return ordinary&&autoVoiceSend?voiceArm:-1;}
    void OfferAutomaticVoice(int side,int arm) {
        if(VoiceSendRules.Automatic(arm>=0,autoVoiceSend,sourceFromVoice,arm==voiceArm))
            BeginVoiceSend(side,true);
    }
    void SubmitVoiceSend(int side,int ticket) {
        if(ticket<0||VoiceSendTicket(side)!=ticket) return;
        if(sending!=null) {CancelVoiceSend(false);status.Text=ui.Get("voiceSendStopped");return;}
        BeginVoiceSend(side,false);
    }
    void ToggleAutoVoiceSend() {
        if(autoVoiceSend) {SetAutoVoiceSend(false);return;}
        if(!HasVoiceOutput||!ListenCapture.VoiceRouteAvailable(settings.VoiceSendOutput)) {
            status.Text=ui.Get("voiceSendNoRoute");return;
        }
        if(!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName)) {
            status.Text=ui.Get("voiceSendCaptureLoop");return;
        }
        SetAutoVoiceSend(true);
    }
    void SetAutoVoiceSend(bool enabled) {
        if(autoVoiceSend==enabled) return;
        autoVoiceSend=enabled;voiceArm++;
        if(!enabled) CancelVoiceSend(true);
        status.Text=ui.Get(enabled?"voiceSendAutoOn":"voiceSendAutoOff");
        RefreshVoiceSend();
    }
    void CancelVoiceSend(bool automaticOnly) {
        if(queuedVoice!=null&&(!automaticOnly||queuedVoice.Automatic)) {
            queuedVoice.Stop.Dispose();queuedVoice=null;
        }
        if(sending!=null&&(!automaticOnly||sending.Automatic)) sending.Stop.Cancel();
        InvalidateVoiceSendTicket();
        if(!resourcesDisposed) RefreshVoiceSend();
    }
    string ConversationVoiceProblem(int side) {
        if(!HasVoiceOutput||voiceOutputSetupOpen) return "voiceSendNoRoute";
        if(sending!=null) return "voiceSendPlaying";
        if(!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName)) return "voiceSendCaptureLoop";
        if(VoiceSendConflict) return "voiceSendConflict";
        return VoiceSendRules.SpeechProfile(settings,languages[side].Code)==null?"voiceSendUnsupported":null;
    }
    bool BeginVoiceSend(int side,bool automatic,VrReplyDraft conversation=null) {
        if(!HasVoiceOutput||resourcesDisposed||voiceOutputSetupOpen) return false;
        if(automatic&&!VoiceSendRules.IsSafeAutomaticInput(settings.DeviceName)) {
            status.Text=ui.Get("voiceSendCaptureLoop");return false;
        }
        if(VoiceSendConflict) {status.Text=ui.Get("voiceSendConflict");return false;}
        if(ListenCapture.FindVrChat()==0) {status.Text=ui.Get("voiceSendNoGame");return false;}
        var profile=VoiceSendRules.SpeechProfile(settings,languages[side].Code);
        if(profile==null) {status.Text=ui.Get("voiceSendUnsupported");return false;}
        string text=(conversation==null?editors[side].Text:conversation.Translation).Trim();
        if(text.Length==0) return false;
        var job=new VoiceSendJob(settings.VoiceSendOutput,text,side,automatic,profile,conversation,replyHistoryId);
        if(sending!=null) {
            if(queuedVoice!=null) queuedVoice.Stop.Dispose();
            queuedVoice=job;
        } else RunVoiceSend(job);
        return true;
    }
    async void RunVoiceSend(VoiceSendJob job) {
        if(voice!=null&&voice.HandsFree&&voice.CanStop)CancelVrReply();
        sending=job;
        InvalidateVoiceSendTicket();
        RefreshVoiceSend();
        status.Text=ui.Get("voiceSendPrepare");
        string result=null;
        try {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(job.Stop.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(40));
                var token=timeout.Token;
                result=await Task.Run(()=>VoiceRouteProblem(job.Device),token);
                if(result!=null) return;
                bool first=true;
                foreach(string part in JapaneseSpeech.SplitText(job.Text)) {
                    var wave=await api.SynthesizeSpeech(job.Profile,part,ui,token);
                    token.ThrowIfCancellationRequested();
                    if(ListenCapture.FindVrChat()==0) {result="voiceSendNoGame";return;}
                    result=await Task.Run(()=>VoiceRouteProblem(job.Device),token);
                    if(result!=null) return;
                    token.ThrowIfCancellationRequested();
                    if(job.Conversation!=null&&(!IsCurrentVrReply(job.Conversation)||vrPanel==null||!vrPanel.ConversationAvailable)) {
                        result="voiceSendExpired";return;
                    }
                    long started=job.Conversation==null?job.Queued:job.Conversation.StoppedAt;
                    if(first&&job.Automatic&&!VoiceSendRules.Fresh(started,Stopwatch.GetTimestamp())) {
                        result="voiceSendExpired";return;
                    }
                    first=false;
                    if(job.Conversation!=null) job.Conversation.VoiceStarted=true;
                    status.Text=ui.Get("voiceSendPlaying");
                    await ListenCapture.PlayToVoiceOutput(job.Device,ListenCapture.MonoVoiceWave(wave),null,token);
                }
                result="voiceSendDone";
            }
        } catch(OperationCanceledException) {if(!job.Stop.IsCancellationRequested) result="voiceSendFailed";}
        catch(VoiceIsolationException) {if(!job.Stop.IsCancellationRequested) result="voiceSendIsolation";}
        catch(Exception) {if(!job.Stop.IsCancellationRequested) result="voiceSendFailed";}
        finally {
            workspaceOutputQuietAt=vrConversationClock.ElapsedMilliseconds+350;
            sending=null;
            job.Stop.Dispose();
            InvalidateVoiceSendTicket();
            if(!resourcesDisposed&&!IsDisposed) {
                if(result=="voiceSendDone") vrHistory.MarkSent(job.HistoryId);
                if(result=="voiceSendIsolation") SetAutoVoiceSend(false);
                if(result!=null) status.Text=ui.Get(result);
                if(IsCurrentVrReply(job.Conversation)) {
                    var draft=job.Conversation;
                    string message=ui.Get(result??"voiceSendStopped");
                    if(draft.TextSubmitted&&result!="voiceSendDone") message=ui.Get("chatboxSubmitted")+" · "+message;
                    draft.FeedbackFor(result=="voiceSendDone"?VrReplyStage.Finished:VrReplyStage.Failed,
                        message,vrConversationClock.ElapsedMilliseconds);
                }
                RefreshVoiceSend();
                var next=queuedVoice;
                queuedVoice=null;
                if(next!=null) {
                    if(result=="voiceSendNoRoute"||result=="voiceSendNoGame"||result=="voiceSendIsolation"||!autoVoiceSend||
                        !VoiceSendRules.Fresh(next.Queued,Stopwatch.GetTimestamp())) next.Stop.Dispose();
                    else RunVoiceSend(next);
                }
            }
        }
    }
    static string VoiceRouteProblem(string output) {
        var route=ListenCapture.VoiceRoutes().FirstOrDefault(candidate=>candidate.Playback.Id==output);
        if(route==null) return "voiceSendNoRoute";
        if(!ListenCapture.VoiceRouteIsolated(route)) return "voiceCableDefault";
        return VoiceCableSetup.GameUsesCable(route.Capture.Name)?null:"voiceCableGameMismatch";
    }
    bool SaveVoiceOutput(string output,InputDevice microphone) {
        var next=settings.Clone();
        next.VoiceSendOutput=output;
        if(microphone!=null) {next.DeviceId=microphone.Id;next.DeviceName=microphone.Name;}
        try {next.Save();}
        catch {status.Text=ui.Get("saveFailed");return false;}
        var previous=settings;
        settings=next;
        ReconcileAutomaticReply(previous);
        return true;
    }
    void OpenVoiceOutput() {
        OpenVoiceOutput(false);
    }
    internal void ResumeVoiceOutput() {
        if(VoiceCableSetup.ResumeReady) OpenVoiceOutput(true);
    }
    void OpenVoiceOutput(bool resume,bool automaticSetup=false) {
        if(voiceOutputSetupOpen||settingsOpen) return;
        voiceOutputSetupOpen=true;
        CancelVoiceSend(false);
        voiceArm++;
        try {
            using(var dialog=new VoiceOutputDialog(ui,settings,autoVoiceSend,SaveVoiceOutput)) {
                if(resume||automaticSetup) dialog.Shown+=(s,e)=>dialog.AutoSetup();
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                if(!SaveVoiceOutput(dialog.Output,null)) return;
                SetAutoVoiceSend(dialog.Automatic);
            }
        } finally {
            voiceOutputSetupOpen=false;
            RefreshVoiceSend();
        }
    }
}

internal sealed class VoiceOutputDialog : Form {
    readonly InterfaceText ui;
    readonly MotionPicker routes=new MotionPicker {CornerRadius=8};
    readonly ThemeSwitch auto=new ThemeSwitch {Dock=DockStyle.Fill};
    readonly Label state=Style.Label("",10,Style.Muted);
    readonly Button test,save,setup,undo,close,refresh;
    readonly Settings configuration;
    readonly Func<string,InputDevice,bool> applySettings;
    ListenCapture.VoiceCableRoute[] devices=new ListenCapture.VoiceCableRoute[0];
    CancellationTokenSource sample;
    bool settingUp;
    ListenCapture.VoiceCableRoute Route {get {return routes.SelectedIndex<=0?null:devices[routes.SelectedIndex-1];}}
    internal string Output {get {return Route==null?"":Route.Playback.Id;}}
    internal bool Automatic {get {return Output.Length>0&&auto.Checked;}}
    internal VoiceOutputDialog(InterfaceText ui,Settings settings,bool automatic,Func<string,InputDevice,bool> applySettings) {
        this.ui=ui;
        configuration=settings;
        this.applySettings=applySettings;
        PairUi.StyleForm(this);Text=ui.Get("voiceSendTitle");
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=MinimizeBox=MaximizeBox=false;
        ClientSize=new Size(690,375);MinimumSize=new Size(665,395);
        var root=GlossaryUi.Layout(49,80,49,38,-1,46,47);Controls.Add(root);
        root.Controls.Add(Style.Label(Text,21,Style.Text),0,0);
        var help=Style.Label(ui.Get("voiceSendHelp"),10,Style.Muted);help.AutoSize=false;help.Dock=DockStyle.Fill;
        root.Controls.Add(help,0,1);
        var chooser=GlossaryUi.Columns(-1,125);
        routes.AccessibleName=ui.Get("voiceSendRoute");chooser.Controls.Add(routes,0,0);
        refresh=GlossaryUi.Action(ui.Get("listenRefresh"),()=>LoadOutputs(Output));
        chooser.Controls.Add(refresh,1,0);
        root.Controls.Add(chooser,0,2);
        auto.Text=ui.Get("voiceSendAuto");auto.Checked=automatic;
        root.Controls.Add(auto,0,3);
        state.Dock=DockStyle.Fill;state.AutoSize=false;root.Controls.Add(state,0,4);
        var actions=GlossaryUi.Columns(195,148,-1,177);
        setup=GlossaryUi.Action(ui.Get("voiceSendCable"),AutoSetup);
        test=GlossaryUi.Action(ui.Get("voiceSendTest"),Test);
        undo=GlossaryUi.Action(ui.Get("voiceCableUndo"),UndoGame);
        actions.Controls.Add(setup,0,0);actions.Controls.Add(test,1,0);actions.Controls.Add(undo,3,0);
        root.Controls.Add(actions,0,5);
        var footer=GlossaryUi.Columns(-1,102,100);
        close=GlossaryUi.Action(ui.Get("cancel"),()=>DialogResult=DialogResult.Cancel);
        save=GlossaryUi.Action(ui.Get("save"),()=>DialogResult=DialogResult.OK);
        footer.Controls.Add(close,1,0);footer.Controls.Add(save,2,0);
        root.Controls.Add(footer,0,6);
        CancelButton=close;
        routes.SelectedIndexChanged+=(s,e)=>{
            state.Text=Route==null?"":ui.Get("voiceCablePickup",Route.Capture.Name);
            RefreshButtons();
        };
        FormClosing+=(s,e)=>{
            if(settingUp&&e.CloseReason!=CloseReason.WindowsShutDown&&e.CloseReason!=CloseReason.TaskManagerClosing)
                {e.Cancel=true;return;}
            if(sample!=null) sample.Cancel();
        };
        LoadOutputs(settings.VoiceSendOutput);
    }
    void LoadOutputs(string selected) {
        try {devices=ListenCapture.VoiceRoutes();}
        catch(Exception) {devices=new ListenCapture.VoiceCableRoute[0];}
        int saved=Array.FindIndex(devices,item=>item.Playback.Id==selected);
        routes.SetChoices(new[]{ui.Get("voiceSendNoDevice")}.Concat(devices.Select(route=>route.Playback.Name)).ToArray(),saved+1);
        state.Text=Route==null?"":ui.Get("voiceCablePickup",Route.Capture.Name);
        RefreshButtons();
    }
    void RefreshButtons() {
        bool idle=sample==null&&!settingUp;
        routes.Enabled=refresh.Enabled=setup.Enabled=save.Enabled=idle;
        close.Enabled=!settingUp;
        test.Enabled=auto.Enabled=Output.Length>0&&idle;
        undo.Enabled=idle&&VoiceCableSetup.HasGameBackup;
    }
    internal async void AutoSetup() {
        if(settingUp||sample!=null) return;
        settingUp=true;
        RefreshButtons();
        string selected=Output;
        try {
            state.Text=ui.Get("voiceCableInstalling");
            var result=await Task.Run(()=>VoiceCableSetup.Install());
            if(IsDisposed) return;
            if(result!=VoiceCableSetup.InstallResult.Ready) {
                state.Text=ui.Get(result==VoiceCableSetup.InstallResult.Restart?"voiceCableRestart":
                    result==VoiceCableSetup.InstallResult.Cancelled?"voiceCableCancelled":
                    result==VoiceCableSetup.InstallResult.CloseGame?"voiceCableCloseGame":"voiceCableFailed");
                return;
            }
            var route=VoiceCableSetup.SelectRoute(selected);
            LoadOutputs(route==null?"":route.Playback.Id);
            if(route==null) {state.Text=ui.Get("voiceCableFailed");return;}
            if(!ListenCapture.VoiceRouteIsolated(route)) {state.Text=ui.Get("voiceCableDefault");return;}
            var microphone=VoiceCableSetup.RecordingMic(configuration);
            if(microphone==null) {state.Text=ui.Get("voiceSendCaptureLoop");return;}
            if(!applySettings(route.Playback.Id,microphone)) {state.Text=ui.Get("saveFailed");return;}
            if(!VoiceCableSetup.ConfigureGame(route.Capture.Name)) {
                state.Text=ui.Get(ListenCapture.FindVrChat()!=0?"voiceCableCloseGame":"voiceCableGameMismatch",route.Capture.Name);
                return;
            }
            VoiceCableSetup.FinishSetup();
            state.Text=ui.Get("voiceCableReady",route.Capture.Name,microphone.Name);
        } catch(Exception) {if(!IsDisposed) state.Text=ui.Get("voiceCableFailed");}
        finally {settingUp=false;if(!IsDisposed) RefreshButtons();}
    }
    void UndoGame() {
        try {state.Text=ui.Get(VoiceCableSetup.UndoGame()?"voiceCableUndone":"voiceCableCloseGame");}
        catch(Exception) {state.Text=ui.Get("voiceCableFailed");}
        RefreshButtons();
    }
    async void Test() {
        if(Output.Length==0||sample!=null) return;
        string route=Output;
        var token=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        sample=token;
        RefreshButtons();
        try {
            state.Text=ui.Get("voiceSendPlaying");
            var wave=VoiceTestTone();
            await ListenCapture.PlayToVoiceOutput(route,ListenCapture.MonoVoiceWave(wave),null,token.Token);
            if(!IsDisposed) state.Text=ui.Get("voiceSendTestReady");
        } catch(VoiceIsolationException) {if(!IsDisposed&&!Disposing) state.Text=ui.Get("voiceSendIsolation");}
        catch(Exception) {if(!IsDisposed&&!Disposing) state.Text=ui.Get("voiceSendFailed");}
        finally {sample=null;token.Dispose();if(!IsDisposed&&!Disposing) RefreshButtons();}
    }
    internal static byte[] VoiceTestTone() {
        const int rate=24000, count=rate/4;
        var pcm=new byte[count*2];
        for(int i=0;i<count;i++) {
            double envelope=Math.Min(1,Math.Min(i,count-1-i)/300.0);
            int value=(int)(5500*envelope*Math.Sin(2*Math.PI*550*i/rate));
            pcm[i*2]=(byte)value;pcm[i*2+1]=(byte)(value>>8);
        }
        return Recorder.Wav(pcm,rate);
    }
}
}
