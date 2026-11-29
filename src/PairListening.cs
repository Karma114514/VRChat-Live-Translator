using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Timer=System.Windows.Forms.Timer;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton listenButton=new IconButton("listen");
    readonly List<ListenSession.Line> incoming=new List<ListenSession.Line>();
    readonly Dictionary<int,string> speakerAliases=new Dictionary<int,string>();
    ListenSession listenSession,stoppingListen;
    ListenWindow listenWindow;
    CancellationTokenSource listenProbeStop;
    ListenSignal listenProbe;
    string listenProbeStatus="";
    string listenStatus="";
    int listenGeneration,shownListenGeneration;
    bool restartListening;
    PairLanguage ListenTarget {get {return PairLanguage.ListenTarget(settings,ui);}}
    PairLanguage ListenSource {get {return PairLanguage.ListenSource(settings.ListenSourceLanguage);}}
    void RefreshListenButton() {
        var shortcut=DesktopShortcutText(DesktopShortcutAction.Listen);
        listenButton.SetCaption(compactRail?"":ui.Get("listenTitle"),compactRail?"":shortcut);
        listenButton.SetIcon("listen");
        listenButton.BackColor=listenSession!=null?DesktopTheme.Current.Highlight:Style.Panel;
        string label=ui.Get(listenSession==null?"listenTitle":"listenActive");
        Tooltip(listenButton,DesktopShortcutOccupied(DesktopShortcutAction.Listen)?ui.Get("desktopShortcutOccupied",shortcut):
            shortcut.Length==0?label:label+" ("+shortcut+")");
    }
    void OpenListening() {
        if(resourcesDisposed||settingsOpen) return;
        if(listenWindow==null||listenWindow.IsDisposed) {
            listenWindow=new ListenWindow(ui,ListenSource,ListenTarget,ToggleListening,SetListenSourceLanguage,
                settings.Recognition.IsPreset("deepseek-asr",QuickPresets.DeepSeekRecognition)||
                !settings.Recognition.IsConfigured&&QuickPresets.CanReuseDeepSeekKey(settings.Translation),RenameListeningSpeaker,OpenListenSettings,ToggleListenProbe);
            listenWindow.FormClosed+=(s,e)=>{listenWindow=null;StopListenProbe();};
            UpdateListening();
            listenWindow.Show(this);
        } else listenWindow.Activate();
    }
    void OpenListenSettings() {
        if(listenWindow==null||listenWindow.IsDisposed) return;
        if(listenProbeStop!=null) {StopListenProbe();UpdateListening();}
        using(var dialog=new Form()) {
            PairUi.StyleForm(dialog);
            dialog.Text=ui.Get("listenSettings");dialog.ClientSize=new Size(664,502);
            dialog.MinimumSize=new Size(535,360);dialog.StartPosition=FormStartPosition.CenterParent;
            dialog.MinimizeBox=dialog.MaximizeBox=dialog.ShowInTaskbar=false;
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(13),RowCount=3,ColumnCount=1};
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
            var preferences=new ListenPreferences(ui,settings);
            root.Controls.Add(preferences,0,0);
            var feedback=Style.Label("",10,Style.Muted);
            root.Controls.Add(feedback,0,1);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
            var save=PairUi.Action(ui.Get("save"),()=>{
                var next=settings.Clone();
                try {preferences.Write(next);next.Save();}
                catch(InvalidOperationException ex) {feedback.Text=ex.Message;return;}
                catch {feedback.Text=ui.Get("saveFailed");return;}
                bool restart=settings.ListenMode!=next.ListenMode||settings.ListenProcess!=next.ListenProcess||
                    settings.ListenDevice!=next.ListenDevice||settings.ListenSourceLanguage!=next.ListenSourceLanguage||
                    settings.ListenTargetLanguage!=next.ListenTargetLanguage||settings.ListenSpeakers!=next.ListenSpeakers;
                bool resume=restart&&(listenSession!=null||restartListening);
                if(restart&&listenSession!=null) StopListening();
                settings=next;
                if(resume) {
                    if(stoppingListen==null) StartListening();
                    else restartListening=true;
                }
                UpdateListening();
                dialog.DialogResult=DialogResult.OK;
            });
            save.BackColor=DesktopTheme.Current.Primary;save.ForeColor=DesktopTheme.Current.OnPrimary;
            var cancel=PairUi.Action(ui.Get("cancel"),dialog.Close);
            actions.Controls.AddRange(new Control[]{save,cancel});
            root.Controls.Add(actions,0,2);dialog.Controls.Add(root);
            dialog.AcceptButton=save;dialog.CancelButton=cancel;
            dialog.ShowDialog(listenWindow);
        }
    }
    string ListeningAlias(int speaker) {
        string alias;
        return speakerAliases.TryGetValue(speaker,out alias)?alias:"";
    }
    void RenameListeningSpeaker(int speaker) {
        if(speaker<=0||!incoming.Any(line=>line.Speaker==speaker)||listenWindow==null) return;
        int generation=shownListenGeneration;
        string title=ui.Get("listenSpeakerRename");
        using(var dialog=new GlossaryTextDialog(ui,title,"listenSpeakerAlias",24,ListeningAlias(speaker),allowEmpty:true)) {
            if(dialog.ShowDialog(listenWindow)!=DialogResult.OK||generation!=shownListenGeneration) return;
            speakerAliases[speaker]=dialog.Value;
            for(int i=0;i<incoming.Count;i++)
                if(incoming[i].Speaker==speaker) incoming[i]=incoming[i].WithSpeaker(speaker,dialog.Value);
            vrHistory.SetListeningAlias(generation,speaker,dialog.Value);
            UpdateListening();
        }
    }
    void SetListenSourceLanguage(PairLanguage selected) {
        var next=settings.Clone();
        next.ListenSourceLanguage=selected==null?"":selected.Code;
        if(next.ListenSourceLanguage==settings.ListenSourceLanguage) return;
        try {next.Save();}
        catch {listenStatus=ui.Get("saveFailed");UpdateListening();return;}
        bool resume=listenSession!=null||restartListening;
        if(listenSession!=null) StopListening();
        settings=next;
        if(resume) {
            if(stoppingListen==null) StartListening();
            else restartListening=true;
        }
        UpdateListening();
    }
    async void ToggleListenProbe() {
        if(listenProbeStop!=null) {StopListenProbe();UpdateListening();return;}
        if(resourcesDisposed||listenSession!=null||stoppingListen!=null) return;
        if(!IsListenSourceSaved()) {
            listenProbeStatus=ui.Get("listenChooseOnDesktop");
            UpdateListening();
            return;
        }
        var source=settings.Clone();
        var signal=new ListenSignal();
        var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        listenProbe=signal;
        listenProbeStop=stop;
        listenProbeStatus="";
        UpdateListening();
        string error="";
        try {
            await Task.Run(()=>ListenSession.FollowSource(source,signal,(pid,device,token)=>
                ListenCapture.Run(pid,device,(mono,frames,rate)=>signal.Observe(mono,frames),
                    ()=>signal.Reset(ListenSignalPhase.Connected),token),stop.Token));
        } catch(OperationCanceledException) {}
        catch(Exception ex) {
            if(!stop.IsCancellationRequested) error=ui.Get("listenCaptureError","0x"+ex.HResult.ToString("X8"));
        } finally {
            if(listenProbeStop==stop) {
                listenProbeStop=null;
                listenProbe=null;
                listenProbeStatus=error;
                if(!resourcesDisposed) UpdateListening();
            }
            stop.Dispose();
        }
    }
    void StopListenProbe() {
        var probe=listenProbeStop;
        listenProbeStop=null;
        listenProbe=null;
        listenProbeStatus="";
        if(probe!=null) probe.Cancel();
    }
    string ListenProcessLabel {get {return settings.ListenMode=="vrchat"?"VRChat.exe":
        settings.ListenMode=="process"?settings.ListenProcess+".exe":"";}}
    string LiveListeningStatus {
        get {
            int level;bool heard;
            return listenStatus.Length!=0||listenSession==null?listenStatus:
                ListenWindow.SignalStatus(ui,listenSession.Signal,ListenProcessLabel,out level,out heard);
        }
    }
    void ToggleVrListening() { ToggleListening(); }
    void ToggleListening() {
        if(listenSession!=null) {StopListening();return;}
        if(stoppingListen!=null) return;
        if(!IsListenSourceSaved()) {
            listenStatus=ui.Get("listenChooseOnDesktop");
            UpdateListening();
            return;
        }
        if(!StartListening()) UpdateListening();
    }
    bool IsListenSourceSaved() {
        if(settings.ListenMode=="device") return !String.IsNullOrEmpty(settings.ListenDevice);
        return ListenCapture.WindowsBuild>=ListenCapture.MinProcessBuild&&(settings.ListenMode=="vrchat"||
            settings.ListenMode=="process"&&!String.IsNullOrWhiteSpace(settings.ListenProcess));
    }
    void CycleListenDisplay() {
        var next=settings.Clone();
        var modes=ListenPreferences.Displays;
        next.ListenDisplay=modes[(ListenPreferences.DisplayIndex(settings.ListenDisplay)+1)%modes.Length];
        try {next.Save();settings=next;}
        catch {listenStatus=ui.Get("saveFailed");UpdateListening();return;}
    }
    bool StartListening() {
        if(resourcesDisposed||stoppingListen!=null||listenSession!=null||!IsListenSourceSaved()) return false;
        var configuration=settings.Clone();
        if(!configuration.Translation.IsConfigured||
            !configuration.Recognition.IsConfigured&&!QuickPresets.CanReuseDeepSeekKey(configuration.Translation)) {
            listenStatus=ui.Get("listenProvider");UpdateListening();return false;
        }
        if(!configuration.Recognition.IsConfigured) {
            try {configuration.Recognition=QuickPresets.DeepSeek(1,configuration.Translation.Key());}
            catch(InvalidOperationException) {listenStatus=ui.Get("keyReadFailed");UpdateListening();return false;}
        }
        StopListenProbe();
        if(VoiceSendRules.Conflicts(configuration,configuration.VoiceSendOutput)) CancelVoiceSend(false);
        int revision=++listenGeneration;
        shownListenGeneration=revision;
        speakerAliases.Clear();
        var session=new ListenSession(configuration,ListenTarget,ui,api,
            message=>PostListen(revision,()=>listenStatus=message),
            line=>PostListen(revision,()=>{
                if(line.Target!=ListenTarget) return;
                int existing=incoming.FindIndex(item=>item.Number==line.Number);
                int speaker=line.Speaker==ListenSpeakers.Unknown&&existing>=0?incoming[existing].Speaker:line.Speaker;
                var display=line.WithSpeaker(speaker,ListeningAlias(speaker));
                vrHistory.UpdateListening(revision,display);
                if(existing>=0) incoming[existing]=display;
                else if(line.State==ListenSession.LineState.Pending) {
                    if(incoming.Count==30) incoming.RemoveAt(0);
                    incoming.Add(display);
                }
                if(line.State==ListenSession.LineState.Translated||line.State==ListenSession.LineState.NoTranslation) listenStatus="";
            }),identify:(number,speaker)=>PostListen(revision,()=>{
                int index=incoming.FindIndex(item=>item.Number==number);
                string alias=ListeningAlias(speaker);
                if(index>=0) incoming[index]=incoming[index].WithSpeaker(speaker,alias);
                vrHistory.UpdateListeningSpeaker(revision,number,speaker,alias);
            }));
        incoming.Clear();
        listenSession=session;
        listenStatus="";
        UpdateListening();
        RunListening(session);
        return true;
    }
    async void RunListening(ListenSession session) {
        string error=null;
        try {await session.Run();}
        catch(Exception ex) {
            error=ex is InvalidOperationException&&ex.Message==ui.Get("listenDetectorError")?
                ex.Message:ui.Get("listenCaptureError","0x"+ex.HResult.ToString("X8"));
        }
        if(resourcesDisposed) return;
        if(stoppingListen==session) stoppingListen=null;
        if(listenSession==session) {
            listenSession=null;
            listenStatus=error??"";
            MarkUnfinishedListening();
        }
        if(restartListening&&listenSession==null&&stoppingListen==null) {
            restartListening=false;
            StartListening();
        }
        UpdateListening();
    }
    void StopListening() {
        restartListening=false;
        ++listenGeneration;
        var session=listenSession;
        if(session!=null) {
            listenSession=null;
            stoppingListen=session;
            session.Stop();
        }
        listenStatus="";
        MarkUnfinishedListening();
        if(!resourcesDisposed) UpdateListening();
    }
    void MarkUnfinishedListening() {
        vrHistory.InterruptListening();
        for(int i=0;i<incoming.Count;i++) {
            var item=incoming[i];
            if(item.State==ListenSession.LineState.Pending)
                incoming[i]=item.WithResult("",0,ListenSession.LineState.Interrupted);
        }
    }
    internal static ListenSession.Line SelectVrListeningLine(IList<ListenSession.Line> history,int displayMode,DateTime now) {
        if(history.Count==0) return null;
        var newest=history[history.Count-1];
        if(displayMode==2||newest.State!=ListenSession.LineState.Pending) return newest;
        for(int i=history.Count-2;i>=0;i--) {
            var previous=history[i];
            if(previous.State!=ListenSession.LineState.Translated) continue;
            // Keep a readable pair briefly when a newer transcript arrives before its translation.
            // Original-only mode keeps following the newest recognized line immediately.
            if(displayMode==1||now-previous.ReceivedAt.AddSeconds(previous.TotalSeconds)<TimeSpan.FromSeconds(2))
                return previous;
            break;
        }
        return newest;
    }
    void PostListen(int revision,Action value) {
        if(!IsHandleCreated||IsDisposed) return;
        try {BeginInvoke((Action)(()=>{
            if(!resourcesDisposed&&revision==listenGeneration&&listenSession!=null) {value();UpdateListening();}
        }));} catch(InvalidOperationException) {}
    }
    string ListenCaptureScope() {
        if(settings.ListenMode=="device") return ui.Get("listenScopeSelectedDevice");
        if(ListenCapture.WindowsBuild<ListenCapture.MinProcessBuild) return ui.Get("listenScopeOlder");
        if(settings.ListenMode=="vrchat") return ui.Get("listenScopeSelectedProgram","VRChat");
        if(settings.ListenMode=="process"&&!String.IsNullOrWhiteSpace(settings.ListenProcess))
            return ui.Get("listenScopeSelectedProgram",settings.ListenProcess+".exe");
        return "";
    }
    void UpdateListening() {
        RefreshListenButton();
        if(listenWindow!=null&&!listenWindow.IsDisposed)
        {
            listenWindow.SetLanguages(ListenSource,ListenTarget);
            listenWindow.SetCaptureScope(ListenCaptureScope());
            listenWindow.SetSignal(listenSession==null?listenProbe:listenSession.Signal,ListenProcessLabel,
                listenProbeStop!=null,IsListenSourceSaved()&&listenSession==null&&stoppingListen==null);
            listenWindow.UpdateState(listenSession!=null,stoppingListen!=null,
                listenStatus.Length==0?listenProbeStatus:listenStatus,incoming);
        }
    }
}

internal sealed class ListenWindow : Form {
    readonly InterfaceText ui;
    readonly Label targetLabel=Style.Label("",10,Style.Muted), status=Style.Label("",10,Style.Muted);
    readonly ThemeScrollView history;
    readonly FlowLayoutPanel feed=new FlowLayoutPanel {AutoSize=true,
        AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};
    readonly Label empty=Style.Label("",11,Style.Muted), captureScope=Style.Label("",9,Style.Muted);
    readonly List<MessageRow> rows=new List<MessageRow>();
    readonly ListenSwitch toggle;
    readonly Button probeButton;
    readonly ListenLevelMeter meter=new ListenLevelMeter();
    readonly Label signalStatus=Style.Label("",9,Style.Muted);
    readonly Timer signalTimer=new Timer {Interval=120};
    ListenSignal signal;
    string processName="";
    readonly MotionPicker language=new MotionPicker {CornerRadius=7};
    readonly ToolTip languageTip=new ToolTip();
    readonly Action<int> renameSpeaker;
    bool layingOut;
    internal ListenWindow(InterfaceText ui,PairLanguage source,PairLanguage target,Action toggleListening,
        Action<PairLanguage> chooseLanguage,bool automaticProvider) : this(ui,source,target,toggleListening,chooseLanguage,automaticProvider,null) {}
    internal ListenWindow(InterfaceText ui,PairLanguage source,PairLanguage target,Action toggleListening,
        Action<PairLanguage> chooseLanguage,bool automaticProvider,Action<int> renameSpeaker,Action openSettings=null,Action checkAudio=null) {
        this.ui=ui;this.renameSpeaker=renameSpeaker;
        PairUi.StyleForm(this);Text=ui.Get("listenTitle");
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new Size(Math.Max(510,Math.Min(880,work.Width-90)),Math.Max(330,Math.Min(640,work.Height-110)));
        MinimumSize=new Size(530,365);StartPosition=FormStartPosition.CenterParent;
        var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(10),ColumnCount=1,RowCount=6};
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(root);
        var header=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,openSettings==null?0:115));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145));
        header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        targetLabel.Dock=DockStyle.Fill;targetLabel.AutoSize=false;targetLabel.TextAlign=ContentAlignment.MiddleLeft;
        header.Controls.Add(targetLabel,0,0);
        toggle=new ListenSwitch(ui);toggle.Click+=(s,e)=>toggleListening();toggle.Anchor=AnchorStyles.Right;
        if(openSettings!=null) {
            var settingsButton=PairUi.Action(ui.Get("settings"),openSettings);
            settingsButton.AccessibleName=ui.Get("listenSettings");
            settingsButton.Dock=DockStyle.Fill;
            header.Controls.Add(settingsButton,1,0);
            languageTip.SetToolTip(settingsButton,settingsButton.AccessibleName);
        }
        header.Controls.Add(toggle,2,0);root.Controls.Add(header,0,0);
        var languageRow=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        var caption=Style.Label(ui.Get("listenRecognitionLanguage"),10,Style.Text);
        caption.Anchor=AnchorStyles.Left;
        languageRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        languageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));
        languageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42));
        languageRow.Controls.Add(caption,0,0);
        language.AccessibleName=caption.Text;
        language.Margin=new Padding(8,3,5,4);
        languageRow.Controls.Add(language,1,0);
        root.Controls.Add(languageRow,0,1);
        language.SetChoices(ListenPreferences.SourceNames(ui),0);
        language.SelectionChangeCommitted+=(s,e)=>chooseLanguage(ListenPreferences.SourceAt(language.SelectedIndex));
        if(automaticProvider) languageTip.SetToolTip(language,ui.Get("listenHintLimit"));
        SetLanguages(source,target);
        captureScope.MaximumSize=new Size(500,0);
        captureScope.Visible=false;
        root.Controls.Add(captureScope,0,2);
        var audioRow=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        signalStatus.Anchor=AnchorStyles.Left;signalStatus.MaximumSize=new Size(315,0);
        audioRow.Controls.Add(signalStatus,0,0);
        meter.AccessibleName=ui.Get("listenAudioLevel");meter.Size=new Size(68,13);meter.Anchor=AnchorStyles.Left;
        meter.Visible=false;audioRow.Controls.Add(meter,1,0);
        probeButton=PairUi.Action(ui.Get("listenAudioCheck"),()=>checkAudio());
        probeButton.Width=Math.Max(130,TextRenderer.MeasureText(ui.Get("listenAudioCheck"),probeButton.Font).Width+24);
        probeButton.Margin=new Padding(10,0,0,3);probeButton.Visible=checkAudio!=null;
        if(checkAudio!=null) audioRow.Controls.Add(probeButton,2,0);
        root.Controls.Add(audioRow,0,3);
        status.MaximumSize=new Size(540,0);root.Controls.Add(status,0,4);
        signalTimer.Tick+=(s,e)=>RefreshSignal();
        history=new ThemeScrollView(feed,ui.Get("verticalScrollbar")) {AccessibleName=ui.Get("listenHistory"),
            BackColor=DesktopTheme.Current.Rail};
        feed.Padding=new Padding(8);
        empty.Text=ui.Get("listenEmpty");empty.Margin=new Padding(12,16,12,10);
        feed.Controls.Add(empty);root.Controls.Add(history,0,5);
        history.ViewportResized+=(s,e)=>FitRows();
        Shown+=(s,e)=>FollowLatest();
    }
    internal static string SignalStatus(InterfaceText ui,ListenSignal signal,string processName,out int level,out bool heard) {
        var phase=signal.Read(out level,out heard);
        if(phase==ListenSignalPhase.Waiting) return ui.Get("listenWaiting",processName);
        if(phase==ListenSignalPhase.Connecting) return ui.Get("listenPreparing");
        return ui.Get(heard?"listenAudioDetected":"listenAudioSilent");
    }
    internal void SetSignal(ListenSignal source,string program,bool probing,bool canProbe) {
        signal=source;processName=program;
        probeButton.Text=ui.Get(probing?"listenAudioStop":"listenAudioCheck");
        probeButton.Width=Math.Max(130,TextRenderer.MeasureText(probeButton.Text,probeButton.Font).Width+24);
        probeButton.Enabled=canProbe;
        signalTimer.Enabled=source!=null;
        RefreshSignal();
    }
    void RefreshSignal() {
        int level=0;
        bool heard;
        var value=signal==null?"":SignalStatus(ui,signal,processName,out level,out heard);
        if(signalStatus.Text!=value) signalStatus.Text=value;
        meter.Visible=signal!=null;
        meter.SetLevel(level);
    }
    internal void SetCaptureScope(string text) {
        captureScope.Text=text;
        captureScope.Visible=text.Length!=0;
    }
    internal void SetLanguages(PairLanguage source,PairLanguage target) {
        targetLabel.Text=(source==null?ui.Get("listenAutoSource"):PairLanguage.Get(source.Code)!=null?
            source.Name(ui):source.NativeName)+"  →  "+target.Name(ui);
        language.SelectedIndex=source==null?0:1+Array.IndexOf(PairLanguage.ListenSources,source);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {signalTimer.Dispose();languageTip.Dispose();}
        base.Dispose(disposing);
    }
    void FitRows() {
        if(layingOut) return;
        layingOut=true;
        try {
            // Reserve the scrollbar gutter so its appearance does not rewrap the messages.
            int width=Math.Max(90,history.ViewportWidth-feed.Padding.Horizontal-4);
            feed.SuspendLayout();
            foreach(var row in rows) row.Fit(width);
            empty.MaximumSize=new Size(width-24,0);
            feed.ResumeLayout(true);
        } finally {layingOut=false;}
    }
    void FollowLatest() {
        history.SetScroll(history.Range);
    }
    void UpdateMessages(List<ListenSession.Line> entries) {
        if(entries.Count==rows.Count&&!entries.Where((item,i)=>!ReferenceEquals(item,rows[i].Line)).Any()) return;
        int offset=history.Offset;
        bool follow=history.Range-offset<=24;
        // Anchor to the first still-visible old message rather than to the scrollbar alone:
        // a message above it may grow when translation completes or leave the bounded history.
        var byNumber=entries.ToDictionary(item=>item.Number);
        MessageRow anchor=null;
        int anchorY=0;
        if(!follow) foreach(var row in rows) {
            ListenSession.Line item;
            int y=row.Top+feed.Top;
            if(y+row.Height>0&&byNumber.TryGetValue(row.Line.Number,out item)&&row.Line.ReceivedAt==item.ReceivedAt) {
                anchor=row;anchorY=y;break;
            }
        }
        feed.SuspendLayout();
        try {
            for(int i=rows.Count-1;i>=0;i--) {
                var row=rows[i];ListenSession.Line item;
                if(byNumber.TryGetValue(row.Line.Number,out item)&&row.Line.ReceivedAt==item.ReceivedAt) continue;
                rows.RemoveAt(i);feed.Controls.Remove(row);row.Dispose();
            }
            for(int i=0;i<entries.Count;i++) {
                var item=entries[i];
                if(i<rows.Count&&rows[i].Line.Number==item.Number) {rows[i].UpdateLine(item);continue;}
                var row=new MessageRow(ui,item,renameSpeaker);rows.Insert(i,row);
                feed.Controls.Add(row);feed.Controls.SetChildIndex(row,i+1);
            }
            empty.Visible=entries.Count==0;
        } finally {feed.ResumeLayout(true);}
        FitRows();
        history.Reflow();
        if(follow) FollowLatest();
        else if(anchor!=null) {
            int delta=anchor.Top+feed.Top-anchorY;
            history.SetScroll(history.Offset+delta);
        } else history.SetScroll(offset);
    }
    internal void UpdateState(bool active,bool ending,string message,List<ListenSession.Line> entries) {
        status.Text=ending?ui.Get("listenStopping"):signal!=null&&String.IsNullOrEmpty(message)?"":String.IsNullOrEmpty(message)?
            ui.Get("listenOff"):message;
        status.Visible=status.Text.Length!=0;
        UpdateMessages(entries);
        toggle.SetActive(active);
        toggle.Enabled=!ending;
    }
    sealed class ListenLevelMeter : Control {
        int level;
        internal ListenLevelMeter() {DoubleBuffered=true;TabStop=false;AccessibleRole=AccessibleRole.ProgressBar;}
        internal void SetLevel(int current) {
            if(level==current) return;
            level=current;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            var theme=DesktopTheme.Current;
            e.Graphics.Clear(theme.Border);
            using(var fill=new SolidBrush(theme.Accent)) e.Graphics.FillRectangle(fill,0,0,Width*level/100,Height);
        }
    }
    sealed class ListenSwitch : ThemeSwitch {
        readonly InterfaceText ui;
        internal ListenSwitch(InterfaceText ui) {
            this.ui=ui;
            Text=ui.Get("listenTitle");AutoCheck=false;
            Size=new Size(137,39);Margin=new Padding(0,3,6,3);
            SetActive(false);
        }
        internal void SetActive(bool value) {
            Checked=value;
            AccessibleName=ui.Get(value?"listenStop":"listenStart");
            AccessibleDescription=ui.Get(value?"listenActive":"listenOff");
        }
    }
    sealed class MessageRow : TableLayoutPanel {
        readonly InterfaceText ui;
        readonly Label meta=Style.Label("",10,Style.Muted),original=Style.Label("",14,Style.Muted),translated=Style.Label("",16,Style.Text);
        readonly ContextMenuStrip menu=new ContextMenuStrip {ShowImageMargin=false};
        readonly ToolStripMenuItem copyOriginal,copyTranslation,rename;
        internal ListenSession.Line Line {get;private set;}
        internal MessageRow(InterfaceText ui,ListenSession.Line line,Action<int> renameSpeaker) {
            this.ui=ui;
            AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;ColumnCount=1;RowCount=3;
            Margin=new Padding(0,0,0,7);Padding=new Padding(12,5,12,7);BackColor=DesktopTheme.Current.Panel;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<3;i++) RowStyles.Add(new RowStyle(SizeType.AutoSize));
            foreach(var label in new[]{meta,original,translated}) {
                label.Margin=new Padding(4,3,0,3);
                label.UseMnemonic=false;label.ContextMenuStrip=menu;
            }
            Controls.Add(meta,0,0);Controls.Add(original,0,1);Controls.Add(translated,0,2);
            ContextMenuStrip=menu;
            copyOriginal=new ToolStripMenuItem(ui.Get("listenCopySource"),null,(s,e)=>Copy(Line.Original));
            copyTranslation=new ToolStripMenuItem(ui.Get("listenCopyResult"),null,(s,e)=>Copy(Line.Translation));
            rename=new ToolStripMenuItem(ui.Get("listenSpeakerRename"),null,(s,e)=>{if(renameSpeaker!=null) renameSpeaker(Line.Speaker);});
            menu.Items.AddRange(new ToolStripItem[]{copyOriginal,copyTranslation,rename});
            menu.Opening+=(s,e)=>rename.Visible=renameSpeaker!=null&&Line.Speaker>0;
            UpdateLine(line);
        }
        internal void UpdateLine(ListenSession.Line item) {
            if(ReferenceEquals(Line,item)) return;
            Line=item;
            var culture=System.Globalization.CultureInfo.GetCultureInfo(ui.Code);
            string time=item.ReceivedAt.ToString("t",culture);
            meta.Text=(item.Speaker==ListenSpeakers.Disabled?ui.Get("listenTitle"):ListenSpeakers.Caption(item.Speaker,ui,item.SpeakerAlias))+"  ·  "+time;
            original.Text=item.Original;
            original.AccessibleName=ui.Get("editorSource")+": "+item.Original;
            bool success=item.State==ListenSession.LineState.Translated;
            translated.ForeColor=success?DesktopTheme.Current.Text:DesktopTheme.Current.Muted;
            translated.Text=success?item.Translation:ui.Get(item.State==ListenSession.LineState.Pending?"listenTranslating":
                item.State==ListenSession.LineState.Failed?"listenLineFailed":
                item.State==ListenSession.LineState.Interrupted?"listenLineInterrupted":"listenLineUnavailable");
            translated.AccessibleName=ui.Get("editorTranslation")+": "+translated.Text;
            copyTranslation.Enabled=success;
            if(success) meta.Text+="  ·  "+ui.Get("listenSeconds",item.DecodeSeconds,item.TotalSeconds);
        }
        internal void Fit(int width) {
            MinimumSize=new Size(width,0);MaximumSize=new Size(width,0);
            var limit=new Size(Math.Max(80,width-Padding.Horizontal-10),0);
            foreach(var label in new[]{meta,original,translated}) label.MaximumSize=limit;
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var ink=new SolidBrush(DesktopTheme.Current.Accent)) e.Graphics.FillRectangle(ink,0,8,2,Math.Max(1,Height-16));
        }
        static void Copy(string value) {
            if(value.Length==0) return;
            try {Clipboard.SetText(value);} catch(System.Runtime.InteropServices.ExternalException) {}
        }
        protected override void Dispose(bool disposing) {if(disposing) menu.Dispose();base.Dispose(disposing);}
    }
}

internal sealed class ListenPreferences : UserControl {
    internal static readonly string[] Displays={"both","translation","original"};
    internal static readonly string[] DisplayKeys={"listenDisplayBoth","editorTranslation","editorSource"};
    internal static int DisplayIndex(string mode) {return Math.Max(0,Array.IndexOf(Displays,mode));}
    internal static string[] SourceNames(InterfaceText ui) {
        return new[]{ui.Get("listenAutoSource")}.Concat(PairLanguage.ListenSources
            .Select(l=>PairLanguage.Get(l.Code)!=null?l.Name(ui):l.NativeName)).ToArray();
    }
    internal static PairLanguage SourceAt(int index) {
        return index>0&&index<=PairLanguage.ListenSources.Length?PairLanguage.ListenSources[index-1]:null;
    }
    readonly InterfaceText ui;
    readonly Settings initial;
    readonly MotionPicker mode=new MotionPicker {CornerRadius=7},selection=new MotionPicker {CornerRadius=7},
        display=new MotionPicker {CornerRadius=7},sourceLanguage=new MotionPicker {CornerRadius=7},
        targetLanguage=new MotionPicker {CornerRadius=7};
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly ThemeSwitch speakers=new ThemeSwitch {Dock=DockStyle.Fill,MinimumSize=new Size(0,32)};
    readonly Button refresh;
    readonly bool canIsolate=ListenCapture.WindowsBuild>=ListenCapture.MinProcessBuild;
    bool loading,sourceChanged;
    int scan;
    object[] audioChoices=new object[0];
    int AudioMode {get {return canIsolate?mode.SelectedIndex:2;}}
    object SelectedAudio {
        get {return selection.SelectedIndex<0||selection.SelectedIndex>=audioChoices.Length?null:audioChoices[selection.SelectedIndex];}
    }
    internal string LocaleCode {get {return ui.Code;}}
    internal ListenPreferences(InterfaceText ui,Settings initial) {
        this.ui=ui;this.initial=initial.Clone();
        Dock=DockStyle.Fill;
        var root=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=9};
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<9;i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(new ThemeScrollView(root,ui.Get("verticalScrollbar")));
        foreach(var picker in new[]{mode,selection,display,sourceLanguage,targetLanguage}) {
            picker.MinimumSize=new Size(0,34);picker.Margin=new Padding(4,3,4,5);
        }
        mode.Text=mode.AccessibleName=ui.Get("listenProgram");
        mode.SetChoices(canIsolate?new[]{ui.Get("listenProgram"),ui.Get("listenVrchat"),ui.Get("listenDevice")}:
            new[]{ui.Get("listenDevice")},canIsolate?(initial.ListenMode=="vrchat"?1:initial.ListenMode=="device"?2:0):0);
        root.Controls.Add(mode,0,0);
        selection.AccessibleName=ui.Get("listenProgram");
        var line=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,AutoSize=true,Margin=new Padding(0,3,0,5)};
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        refresh=PairUi.Action(ui.Get("listenRefresh"),LoadChoices);refresh.Width=116;
        line.Controls.Add(selection,0,0);line.Controls.Add(refresh,1,0);root.Controls.Add(line,0,1);
        var scope=Style.Label(ui.Get(canIsolate?"listenScope":"listenScopeOlder"),9,Style.Muted);
        scope.MaximumSize=new Size(540,0);
        root.Controls.Add(scope,0,2);
        var notice=Style.Label(ui.Get("listenCloud"),9,Style.Muted);notice.MaximumSize=new Size(540,0);
        root.Controls.Add(notice,0,3);
        display.SetChoices(DisplayKeys.Select(k=>ui.Get(k)).ToArray(),DisplayIndex(initial.ListenDisplay));
        display.AccessibleName=ui.Get("listenVrDisplay");
        var displayRow=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=1};
        displayRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,45));
        displayRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,55));
        var caption=Style.Label(display.AccessibleName,10,Style.Text);
        caption.Anchor=AnchorStyles.Left;
        displayRow.Controls.Add(caption,0,0);displayRow.Controls.Add(display,1,0);root.Controls.Add(displayRow,0,4);
        sourceLanguage.SetChoices(SourceNames(ui),
            1+Array.FindIndex(PairLanguage.ListenSources,l=>l.Code==initial.ListenSourceLanguage));
        targetLanguage.SetChoices(new[]{ui.Get("listenFollowUi")}.Concat(PairLanguage.Available.Select(l=>l.Name(ui))).ToArray(),
            1+Array.FindIndex(PairLanguage.Available,l=>l.Code==initial.ListenTargetLanguage));
        var langs=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(0,8,0,0)};
        for(int i=0;i<2;i++) langs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        langs.RowStyles.Add(new RowStyle(SizeType.AutoSize));langs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sourceLanguage.AccessibleName=ui.Get("listenRecognitionLanguage");
        targetLanguage.AccessibleName=ui.Get("listenOutputLanguage");
        langs.Controls.Add(Style.Label(sourceLanguage.AccessibleName,10,Style.Text),0,0);
        langs.Controls.Add(Style.Label(targetLanguage.AccessibleName,10,Style.Text),1,0);
        langs.Controls.Add(sourceLanguage,0,1);langs.Controls.Add(targetLanguage,1,1);
        root.Controls.Add(langs,0,5);
        var hint=Style.Label(ui.Get("listenHintLimit"),9,Style.Muted);
        hint.MaximumSize=new Size(510,0);root.Controls.Add(hint,0,6);
        bool deepSeek=initial.Recognition.IsPreset("deepseek-asr",QuickPresets.DeepSeekRecognition)||
            !initial.Recognition.IsConfigured&&QuickPresets.CanReuseDeepSeekKey(initial.Translation);
        hint.Visible=deepSeek&&sourceLanguage.SelectedIndex>0;
        sourceLanguage.SelectedIndexChanged+=(s,e)=>hint.Visible=deepSeek&&sourceLanguage.SelectedIndex>0;
        speakers.Text=ui.Get("listenIdentifySpeakers");speakers.Checked=initial.ListenSpeakers;
        root.Controls.Add(speakers,0,7);
        status.MaximumSize=new Size(540,0);root.Controls.Add(status,0,8);
        mode.SelectionChangeCommitted+=(s,e)=>{sourceChanged=true;LoadChoices();};
        selection.SelectionChangeCommitted+=(s,e)=>sourceChanged=true;
        Load+=(s,e)=>LoadChoices();
        mode.Enabled=canIsolate;
        UpdateButtons();
    }
    async void LoadChoices() {
        int ticket=++scan;
        bool playback=AudioMode==2,choose=AudioMode==0;
        string remembered=playback?initial.ListenDevice:initial.ListenProcess;
        var oldOutput=SelectedAudio as ListenCapture.Output;
        var oldProcess=SelectedAudio as string;
        selection.AccessibleName=ui.Get(playback?"listenDevice":"listenProgram");
        audioChoices=new object[0];
        selection.SetChoices(new string[0],-1);
        loading=playback||choose;UpdateButtons();
        if(!loading) return;
        try {
            var entries=await Task.Run<object[]>(()=>playback?(object[])ListenCapture.Outputs():ListenCapture.Processes());
            if(IsDisposed||ticket!=scan) return;
            if(choose&&!String.IsNullOrWhiteSpace(remembered)&&!entries.Cast<string>().Contains(remembered+".exe",StringComparer.OrdinalIgnoreCase))
                entries=entries.Concat(new object[]{remembered+".exe"}).ToArray();
            if(playback&&initial.ListenMode=="device"&&!String.IsNullOrEmpty(remembered)&&
                !entries.Cast<ListenCapture.Output>().Any(o=>o.Id==remembered))
                entries=entries.Concat(new object[]{new ListenCapture.Output(remembered,ui.Get("listenSavedOutput"))}).ToArray();
            audioChoices=entries;
            int index=Array.FindIndex(entries,entry=>{
                var output=entry as ListenCapture.Output;
                return output!=null?output.Id==(oldOutput==null?remembered:oldOutput.Id):
                    String.Equals((string)entry,oldProcess??remembered+".exe",StringComparison.OrdinalIgnoreCase);
            });
            selection.SetChoices(entries.Select(entry=>entry.ToString()).ToArray(),index);
        } catch(Exception) {if(!IsDisposed&&ticket==scan) status.Text=ui.Get("listenListError");}
        finally {if(!IsDisposed&&ticket==scan) {loading=false;UpdateButtons();}}
    }
    internal void Write(Settings next) {
        next.ListenSpeakers=speakers.Checked;
        next.ListenDisplay=Displays[Math.Max(0,display.SelectedIndex)];
        var source=SourceAt(sourceLanguage.SelectedIndex);
        next.ListenSourceLanguage=source==null?"":source.Code;
        next.ListenTargetLanguage=targetLanguage.SelectedIndex<=0?"":PairLanguage.Available[targetLanguage.SelectedIndex-1].Code;
        if(loading) {
            if(sourceChanged)
                throw new InvalidOperationException(ui.Get("listenSelectSource"));
            return;
        }
        var output=SelectedAudio as ListenCapture.Output;
        var process=SelectedAudio as string;
        if(AudioMode==1) {next.ListenMode="vrchat";next.ListenProcess=next.ListenDevice="";}
        else if(AudioMode==2&&output!=null) {next.ListenMode="device";next.ListenDevice=output.Id;next.ListenProcess="";}
        else if(AudioMode==0&&process!=null) {next.ListenMode="process";next.ListenProcess=process.Substring(0,process.Length-4);next.ListenDevice="";}
        else if(sourceChanged)
            throw new InvalidOperationException(ui.Get("listenSelectSource"));
    }
    void UpdateButtons() {
        selection.Enabled=!loading&&AudioMode!=1;
        refresh.Enabled=!loading&&AudioMode!=1;
    }
}
}
