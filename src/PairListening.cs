using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Timer=System.Windows.Forms.Timer;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton listenButton=new IconButton("listen") {CausesValidation=false};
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
        string title=ui.Get("listenTitle");
        listenButton.SetCaption(title,FooterShortcut(listenButton,DesktopShortcutAction.Listen,title));
        listenButton.SetIcon("listen");
        listenButton.BackColor=listenSession!=null?DesktopTheme.Current.Highlight:Style.Panel;
        string label=ui.Get(listenSession==null?"listenTitle":"listenActive");
        string setup=listenSession==null?ListeningSetupProblem():null;
        listenButton.ForeColor=setup==null?Style.Text:DesktopTheme.Current.Disabled;
        listenButton.AccessibleDescription=setup??"";
        Tooltip(listenButton,setup??(DesktopShortcutOccupied(DesktopShortcutAction.Listen)?ui.Get("desktopShortcutOccupied",shortcut):
            shortcut.Length==0?label:label+" ("+shortcut+")"));
    }
    readonly RowStyle listenRow=new RowStyle(SizeType.Absolute,0);
    readonly MotionCard listenHost=new MotionCard {Dock=DockStyle.Fill,Visible=false,Margin=new Padding(0,8,0,2),Padding=new Padding(3)};
    bool listeningExpanded;
    void OpenListening() {
        bool open=!listeningExpanded;
        SetListeningExpanded(open);
        if(open&&listeningExpanded&&!IsListenSourceSaved()) OpenListenSettings();
    }
    void SetListeningExpanded(bool open) {
        if(resourcesDisposed||voiceOutputSetupOpen) return;
        if(listeningExpanded==open) return;
        if(listenWindow==null||listenWindow.IsDisposed) {
            listenWindow=new ListenWindow(ui,ListenSource,ListenTarget,ToggleDesktopListening,SetListenSourceLanguage,
                Api.FileOnlyRecognition(settings.Recognition)||
                !settings.Recognition.IsConfigured&&QuickPresets.CanReuseDeepSeekKey(settings.Translation),RenameListeningSpeaker,OpenListenSettings,ToggleListenProbe);
            listenWindow.Dock=DockStyle.Fill;listenHost.Controls.Add(listenWindow);
            UpdateListening();
        }
        listeningExpanded=open;
        if(!open) listenHost.Hide();
        FitListeningArea();
        QueueWorkspaceRefresh();
        if(open) listenHost.Show();
        if(!open) {StopListenProbe();UpdateListening();}
    }

    void FitListeningArea() {
        int dpi=DeviceDpi;
        bool shortWindow=ClientSize.Width<850*dpi/96&&ClientSize.Height<620*dpi/96;
        int height=shortWindow?Math.Min(130*dpi/96,ClientSize.Height-335*dpi/96):
            Math.Max(150*dpi/96,Math.Min(250*dpi/96,ClientSize.Height/3));
        listenRow.Height=listeningExpanded?Math.Max(112*dpi/96,height):0;
    }

    async void OpenListenSettings() {
        if(inline!=null||center!=null||resourcesDisposed)return;
        if(listenProbeStop!=null) {StopListenProbe();UpdateListening();}
        using(var dialog=new InlinePage{Text=ui.Get("listenSettings"),PreferredWidth=628,PreferredHeight=382}) {
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(13),RowCount=3,ColumnCount=1};
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
            var preferences=new ListenPreferences(ui,settings,true);
            root.Controls.Add(preferences,0,0);
            var feedback=Style.Label(IsListenSourceSaved()?"":ui.Get("setupListeningUnavailable"),10,Style.Muted);
            feedback.Margin=new Padding(4,0,4,0);feedback.AutoSize=false;feedback.Dock=DockStyle.Fill;
            root.Controls.Add(feedback,0,1);
            var save=PairUi.Action(ui.Get("save"),()=>{
                var next=settings.Clone();
                try {preferences.Write(next,true);
                    if(VoiceSendRules.Conflicts(next,next.VoiceSendOutput)){feedback.Text=ui.Get("voiceSendConflict");return;}
                    next.Save();}
                catch(InvalidOperationException ex) {feedback.Text=ex.Message;return;}
                catch {feedback.Text=ui.Get("saveFailed");return;}
                bool restart=settings.ListenMode!=next.ListenMode||settings.ListenProcess!=next.ListenProcess||
                    settings.ListenDevice!=next.ListenDevice||settings.ListenSourceLanguage!=next.ListenSourceLanguage||
                    settings.ListenSpeakers!=next.ListenSpeakers;
                bool resume=restart&&(listenSession!=null||restartListening);
                if(restart&&listenSession!=null) StopListening();
                settings=next;
                if(listenSession!=null)listenSession.UpdateTarget(ListenTarget);
                if(vrPanel!=null)vrPanel.WorkspaceRefresh();
                if(resume) {
                    if(stoppingListen==null) StartListening();
                    else restartListening=true;
                }
                UpdateListening();
                dialog.Finish(DialogResult.OK);
            });
            var cancel=PairUi.Action(ui.Get("cancel"),dialog.Close);
            root.Controls.Add(dialog.Actions(save,cancel),0,2);dialog.Controls.Add(root);
            await dialog.ShowInside(this,listenWindow==null?listenButton:listenWindow.SettingsButton);
        }
    }
    string ListeningAlias(int speaker) {
        string alias;
        return speakerAliases.TryGetValue(speaker,out alias)?alias:"";
    }
    async void RenameListeningSpeaker(int speaker) {
        if(speaker<=0||!incoming.Any(line=>line.Speaker==speaker)||listenWindow==null) return;
        int generation=shownListenGeneration;
        string title=ui.Get("listenSpeakerRename");
        using(var dialog=new GlossaryTextDialog(ui,title,"listenSpeakerAlias",24,ListeningAlias(speaker),allowEmpty:true)) {
            if(await dialog.ShowInside(this,listenWindow)!=DialogResult.OK||generation!=shownListenGeneration||resourcesDisposed) return;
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
        if(vrPanel!=null)vrPanel.WorkspaceRefresh();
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
    void ToggleDesktopListening() {
        if(!IsListenSourceSaved()) {
            OpenListenSettings();
            if(!IsListenSourceSaved()) return;
        }
        if(!HasListeningProvider()) {
            OpenSettings(true,ui.Get("listenProvider"));
            return;
        }
        ToggleListening();
    }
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
        return ListenPreferences.HasConfiguredSource(settings);
    }
    bool HasListeningProvider() {
        return settings.Translation.IsConfigured&&HasVoiceProvider();
    }
    string ListeningSetupProblem() {
        if(!IsListenSourceSaved()) return ui.Get("setupListeningUnavailable");
        return HasListeningProvider()?null:ui.Get("listenProvider");
    }
    void CycleListenDisplay() {
        var modes=ListenPreferences.Displays;
        ApplyWorkspaceSettings(next=>next.ListenDisplay=modes[(ListenPreferences.DisplayIndex(settings.ListenDisplay)+1)%modes.Length]);
    }
    bool StartListening() {
        if(resourcesDisposed||stoppingListen!=null||listenSession!=null||!IsListenSourceSaved()) return false;
        var configuration=settings.Clone();
        if(!HasListeningProvider()) {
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
        listeningReference.Reset();
        var session=new ListenSession(configuration,ListenTarget,ui,api,
            message=>PostListen(revision,()=>listenStatus=message),
            line=>PostListen(revision,()=>{
                if(line.Target!=ListenTarget) return;
                int existing=incoming.FindIndex(item=>item.Number==line.Number);
                int speaker=line.Speaker==ListenSpeakers.Unknown&&existing>=0?incoming[existing].Speaker:line.Speaker;
                var display=line.WithSpeaker(speaker,ListeningAlias(speaker));
                vrHistory.UpdateListening(revision,display);
                UpdateIncomingListening(incoming,display);
                if(!display.HistoryOnly&&(line.State==ListenSession.LineState.Translated||
                    line.State==ListenSession.LineState.NoTranslation)) listenStatus="";
            }),identify:(number,speaker)=>PostListen(revision,()=>{
                int index=incoming.FindIndex(item=>item.Number==number);
                string alias=ListeningAlias(speaker);
                if(index>=0) incoming[index]=incoming[index].WithSpeaker(speaker,alias);
                vrHistory.UpdateListeningSpeaker(revision,number,speaker,alias);
            }),reference:listeningReference.Observe);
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
    internal static void UpdateIncomingListening(List<ListenSession.Line> history,ListenSession.Line line) {
        int existing=history.FindIndex(item=>item.Number==line.Number);
        if(existing>=0) {history[existing]=line;return;}
        if(line.State!=ListenSession.LineState.Pending&&!line.Recovered) return;
        int index=history.FindIndex(item=>item.Number>line.Number);
        history.Insert(index<0?history.Count:index,line);
        if(history.Count>VrHistory.Limit) history.RemoveAt(0);
    }
    internal static ListenSession.Line SelectVrListeningLine(IList<ListenSession.Line> history,int displayMode,DateTime now) {
        int index=history.Count-1;
        while(index>=0&&history[index].HistoryOnly) index--;
        if(index<0) return null;
        var newest=history[index];
        if(displayMode==2||newest.State!=ListenSession.LineState.Pending) return newest;
        for(int i=index-1;i>=0;i--) {
            var previous=history[i];
            if(previous.HistoryOnly||previous.State!=ListenSession.LineState.Translated) continue;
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
    void UpdateListening() {
        RefreshListenButton();
        if(listenWindow!=null&&!listenWindow.IsDisposed)
        {
            listenWindow.SetLanguages(ListenSource,ListenTarget);
            listenWindow.SetSignal(listenSession==null?listenProbe:listenSession.Signal,ListenProcessLabel,
                listenProbeStop!=null,listenSession==null&&stoppingListen==null);
            listenWindow.UpdateState(listenSession!=null,stoppingListen!=null,
                listenStatus.Length==0?listenProbeStatus:listenStatus,incoming,ListeningSetupProblem());
        }
    }
}

internal sealed class ListenWindow : UserControl {
    readonly InterfaceText ui;
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly ThemeScrollView history;
    readonly FlowLayoutPanel feed=new FlowLayoutPanel {AutoSize=true,
        AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};
    readonly Label empty=Style.Label("",11,Style.Muted);
    readonly List<MessageRow> rows=new List<MessageRow>();
    internal Control SettingsButton;
    readonly ListenSwitch toggle;
    readonly ListenAudioButton probeButton=new ListenAudioButton();
    readonly Timer signalTimer=new Timer {Interval=120};
    ListenSignal signal;
    string processName="";
    readonly MotionPicker language=new MotionPicker {CornerRadius=7};
    readonly ToolTip languageTip=new ToolTip();
    readonly bool automaticProvider;
    readonly Action<int> renameSpeaker;
    bool layingOut;
    int fittedWidth=-1;
    internal ListenWindow(InterfaceText ui,PairLanguage source,PairLanguage target,Action toggleListening,
        Action<PairLanguage> chooseLanguage,bool automaticProvider,Action<int> renameSpeaker,Action openSettings=null,Action checkAudio=null) {
        this.ui=ui;this.renameSpeaker=renameSpeaker;this.automaticProvider=automaticProvider;
        BackColor=Style.Background;ForeColor=Style.Text;Font=new Font("Microsoft YaHei UI",11);
        DoubleBuffered=true;ResizeRedraw=true;Text=ui.Get("listenTitle");
        var root=new PaintLayout {Dock=DockStyle.Fill,Padding=new Padding(7,2,7,6),ColumnCount=1,RowCount=2};
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var headerHeight=new RowStyle(SizeType.Absolute,41);
        root.RowStyles.Add(headerHeight);
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(root);
        var header=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
        header.Controls.Add(language);
        toggle=new ListenSwitch(ui) {Dock=DockStyle.Fill};
        toggle.Click+=(s,e)=>toggleListening();
        header.Controls.Add(toggle);
        if(checkAudio!=null) {
            probeButton.Click+=(s,e)=>checkAudio();
            header.Controls.Add(probeButton);
        }
        Button settingsButton=null;
        if(openSettings!=null) {
            settingsButton=PairUi.Action(ui.Get("settings"),openSettings);
            SettingsButton=settingsButton;settingsButton.Name="listenOptions";
            settingsButton.AccessibleName=ui.Get("listenSettings");
            settingsButton.Dock=DockStyle.Fill;
            header.Controls.Add(settingsButton);
            languageTip.SetToolTip(settingsButton,settingsButton.AccessibleName);
        }
        root.Controls.Add(header,0,0);
        language.AccessibleName=ui.Get("listenRecognitionLanguage");
        language.Margin=new Padding(2,4,5,4);
        foreach(Control control in header.Controls) control.Dock=DockStyle.None;
        bool arranging=false;
        Action arrange=()=>{
            if(arranging||header.Width<=0) return;
            arranging=true;
            try {
                int dpi=DeviceDpi,available=header.ClientSize.Width;
                int row=Math.Max(41*dpi/96,Font.Height+16);
                int audio=checkAudio==null?0:40*dpi/96;
                int turn=toggle.GetPreferredSize(Size.Empty).Width+toggle.Margin.Horizontal+3;
                int options=settingsButton==null?0:Math.Max(72*dpi/96,
                    InterfaceCaption.Width(settingsButton.Text,settingsButton.Font)+settingsButton.Margin.Horizontal+18);
                int room=available-turn-audio-options;
                bool wrap=room<language.CaptionColumnWidth;
                PlaceHeaderControl(language,0,0,wrap?available:Math.Min(room,Math.Max(available/4,language.CaptionColumnWidth)),row);
                turn=Math.Min(turn,available-audio-options);
                int x=available-turn-audio-options,y=wrap?row:0;
                int toggleTextWidth=turn-toggle.Margin.Horizontal-48*dpi/96;
                int controlRow=Math.Max(row,InterfaceCaption.WrappedHeight(toggle.Text,toggle.Font,toggleTextWidth)+toggle.Margin.Vertical+4);
                PlaceHeaderControl(toggle,x,y,turn,controlRow);
                if(checkAudio!=null) PlaceHeaderControl(probeButton,x+turn,y,audio,controlRow);
                if(settingsButton!=null) PlaceHeaderControl(settingsButton,x+turn+audio,y,options,controlRow);
                int height=y+controlRow;
                if(headerHeight.Height!=height) headerHeight.Height=height;
            } finally {arranging=false;}
        };
        header.SizeChanged+=(s,e)=>arrange();
        language.TextChanged+=(s,e)=>arrange();
        language.SetChoices(ListenPreferences.SourceNames(ui),0);
        language.SelectionChangeCommitted+=(s,e)=>chooseLanguage(ListenPreferences.SourceAt(language.SelectedIndex));
        SetLanguages(source,target);
        arrange();
        signalTimer.Tick+=(s,e)=>RefreshSignal();
        history=new ThemeScrollView(feed,ui.Get("verticalScrollbar")) {AccessibleName=ui.Get("listenHistory"),
            BackColor=DesktopTheme.Current.Rail};
        feed.Padding=new Padding(8);
        empty.Text=ui.Get("listenEmpty");empty.Margin=new Padding(12,16,12,10);
        status.Visible=false;
        status.UseMnemonic=false;
        status.Margin=new Padding(12,6,12,6);
        status.AccessibleRole=AccessibleRole.StatusBar;
        feed.Controls.Add(status);
        feed.Controls.Add(empty);
        root.Controls.Add(history,0,1);
        history.ViewportResized+=(s,e)=>FitRows();
        VisibleChanged+=(s,e)=>{if(Visible) FollowLatest();};
    }
    static void PlaceHeaderControl(Control control,int x,int y,int width,int height) {
        var margin=control.Margin;
        control.SetBounds(x+margin.Left,y+margin.Top,Math.Max(1,width-margin.Horizontal),height-margin.Vertical);
    }
    internal static string SignalStatus(InterfaceText ui,ListenSignal signal,string processName,out int level,out bool heard) {
        var phase=signal.Read(out level,out heard);
        if(phase==ListenSignalPhase.Waiting) return ui.Get("listenWaiting",processName);
        if(phase==ListenSignalPhase.Connecting) return ui.Get("listenPreparing");
        return ui.Get(heard?"listenAudioDetected":"listenAudioSilent");
    }
    internal void SetSignal(ListenSignal source,string program,bool probing,bool canProbe) {
        signal=source;processName=program;
        probeButton.AccessibleName=ui.Get(probing?"listenAudioStop":source!=null?"listenAudioLevel":"listenAudioCheck");
        probeButton.SetChecking(probing);
        probeButton.Enabled=canProbe;
        signalTimer.Enabled=source!=null;
        RefreshSignal();
    }
    void RefreshSignal() {
        int level=0;
        bool heard;
        var value=signal==null?"":SignalStatus(ui,signal,processName,out level,out heard);
        var tooltip=probeButton.AccessibleName;
        if(value.Length!=0) tooltip+=Environment.NewLine+value;
        if(languageTip.GetToolTip(probeButton)!=tooltip) languageTip.SetToolTip(probeButton,tooltip);
        probeButton.SetLevel(level);
    }
    internal void SetLanguages(PairLanguage source,PairLanguage target) {
        language.SelectedIndex=source==null?0:1+Array.IndexOf(PairLanguage.ListenSources,source);
        string caption=ui.Get("listenRecognitionLanguage")+" · "+language.Text+" → "+target.Name(ui);
        language.AccessibleDescription=caption;
        languageTip.SetToolTip(language,automaticProvider?caption+Environment.NewLine+ui.Get("listenHintLimit"):caption);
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
            if(width==fittedWidth) return;
            fittedWidth=width;
            feed.SuspendLayout();
            foreach(var row in rows) row.Fit(width);
            empty.MaximumSize=new Size(width-24,0);
            status.MaximumSize=empty.MaximumSize;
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
                feed.Controls.Add(row);feed.Controls.SetChildIndex(row,i+2);
                if(history.Visible&&follow&&i==entries.Count-1&&!item.HistoryOnly) row.Reveal();
            }
            empty.Visible=entries.Count==0;
        } finally {feed.ResumeLayout(true);}
        fittedWidth=-1;FitRows();
        history.Reflow();
        if(follow) FollowLatest();
        else if(anchor!=null) {
            int delta=anchor.Top+feed.Top-anchorY;
            history.SetScroll(history.Offset+delta);
        } else history.SetScroll(offset);
    }
    internal void UpdateState(bool active,bool ending,string message,List<ListenSession.Line> entries,string setup=null) {
        string summary=ending?ui.Get("listenStopping"):message.Length==0?setup??"":message;
        if(status.Text!=summary) {
            bool follow=history.Range-history.Offset<=24;
            status.Text=summary;
            status.Visible=summary.Length!=0;
            history.Reflow();
            if(follow) FollowLatest();
        }
        UpdateMessages(entries);
        toggle.SetActive(active);
        toggle.Enabled=!ending;
        toggle.ForeColor=setup==null?Style.Text:DesktopTheme.Current.Disabled;
        if(setup!=null) toggle.AccessibleDescription=setup;
    }
    sealed class ListenAudioButton : MotionButton {
        int level;
        bool checking;
        internal ListenAudioButton() {
            Dock=DockStyle.Fill;
            Margin=new Padding(2,4,2,4);
            CornerRadius=8;
            FlatStyle=FlatStyle.Flat;
            BackColor=Style.Panel;
            FlatAppearance.BorderColor=DesktopTheme.Current.Border;
            Cursor=Cursors.Hand;
            AccessibleRole=AccessibleRole.PushButton;
        }
        internal void SetChecking(bool value) {
            if(checking==value) return;
            checking=value;
            FlatAppearance.BorderColor=value?DesktopTheme.Current.Accent:DesktopTheme.Current.Border;
            Invalidate();
        }
        internal void SetLevel(int current) {
            current=Math.Max(0,Math.Min(100,current));
            if(level==current) return;
            level=current;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var theme=DesktopTheme.Current;
            var graphics=e.Graphics;
            var saved=graphics.Save();
            try {
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                float unit=Math.Min(Width,Height)*.033f;
                graphics.TranslateTransform(Width/2f,Height/2f);
                graphics.ScaleTransform(unit,unit);
                using(var dim=new Pen(level==0&&Enabled&&!checking?theme.Muted:theme.Disabled,1.6f))
                    UiGlyph.Draw(graphics,dim,"read");
                if(level>0) {
                    graphics.SetClip(new RectangleF(-10,-10,20*level/100f,20),CombineMode.Intersect);
                    using(var bright=new Pen(theme.Accent,1.65f)) {
                        bright.StartCap=bright.EndCap=LineCap.Round;
                        UiGlyph.Draw(graphics,bright,"read");
                    }
                }
            } finally {graphics.Restore(saved);}
        }
    }
    sealed class ListenSwitch : ThemeSwitch {
        readonly InterfaceText ui;
        internal ListenSwitch(InterfaceText ui) {
            this.ui=ui;
            Text=ui.Get("listenTitle");AutoCheck=false;
            Size=new Size(110,36);Margin=new Padding(0,3,2,3);
            SetActive(false);
        }
        internal void SetActive(bool value) {
            Checked=value;
            AccessibleName=ui.Get(value?"listenStop":"listenStart");
            AccessibleDescription=ui.Get(value?"listenActive":"listenOff");
        }
    }
    sealed class MessageRow : TableLayoutPanel {
        readonly MotionTween entrance=new MotionTween();
        float reveal=1;
        internal void Reveal() {entrance.Run(0,1,220,v=>{reveal=v;Invalidate();});}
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
            using(var ink=new SolidBrush(DesktopTheme.Current.Accent)) e.Graphics.FillRectangle(ink,0,8,2,Math.Max(1,(Height-16)*reveal));
        }
        static void Copy(string value) {
            if(value.Length==0) return;
            try {Clipboard.SetText(value);} catch(System.Runtime.InteropServices.ExternalException) {}
        }
        protected override void Dispose(bool disposing) {if(disposing) {entrance.Dispose();menu.Dispose();}base.Dispose(disposing);}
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
        sourceLanguage=new MotionPicker {CornerRadius=7},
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
    internal bool SourceReady {get {return !loading&&(AudioMode==1||SelectedAudio!=null);}}
    internal event Action SourceAvailabilityChanged;
    readonly bool attached;
    internal ListenPreferences(InterfaceText ui,Settings initial,bool attached=false) {
        this.attached=attached;
        this.ui=ui;this.initial=initial.Clone();
        Dock=DockStyle.Fill;
        var root=new PaintLayout {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=9};
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<9;i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(new ThemeScrollView(root,ui.Get("verticalScrollbar")));
        foreach(var picker in new[]{mode,selection,sourceLanguage,targetLanguage}) {
            picker.CornerRadius=8;picker.MinimumSize=new Size(0,36);picker.Margin=new Padding(4,3,4,5);
        }
        mode.Name="listen-mode";selection.Name="listen-source";targetLanguage.Name="listen-target";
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
        sourceLanguage.SetChoices(SourceNames(ui),
            1+Array.FindIndex(PairLanguage.ListenSources,l=>l.Code==initial.ListenSourceLanguage));
        targetLanguage.SetChoices(new[]{ui.Get("listenFollowUi")}.Concat(PairLanguage.Available.Select(l=>l.Name(ui))).ToArray(),
            1+Array.FindIndex(PairLanguage.Available,l=>l.Code==initial.ListenTargetLanguage));
        var langs=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(0,8,0,0)};
        for(int i=0;i<2;i++) langs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        langs.RowStyles.Add(new RowStyle(SizeType.AutoSize));langs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sourceLanguage.AccessibleName=ui.Get("listenRecognitionLanguage");
        targetLanguage.AccessibleName=ui.Get("listenOutputLanguage");
        if(!attached) {
            langs.Controls.Add(Style.Label(sourceLanguage.AccessibleName,10,Style.Text),0,0);
            langs.Controls.Add(sourceLanguage,0,1);
            var hint=Style.Label(ui.Get("listenHintLimit"),9,Style.Muted);
            hint.MaximumSize=new Size(510,0);root.Controls.Add(hint,0,6);
            bool deepSeek=Api.FileOnlyRecognition(initial.Recognition)||
                !initial.Recognition.IsConfigured&&QuickPresets.CanReuseDeepSeekKey(initial.Translation);
            hint.Visible=deepSeek&&sourceLanguage.SelectedIndex>0;
            sourceLanguage.SelectedIndexChanged+=(s,e)=>hint.Visible=deepSeek&&sourceLanguage.SelectedIndex>0;
        } else {
            sourceLanguage.Dispose();
            langs.ColumnCount=1;langs.ColumnStyles.RemoveAt(1);langs.ColumnStyles[0].Width=100;
        }
        int column=attached?0:1;
        langs.Controls.Add(Style.Label(targetLanguage.AccessibleName,10,Style.Text),column,0);
        langs.Controls.Add(targetLanguage,column,1);
        root.Controls.Add(langs,0,5);
        Action resizeNotes=()=>{
            int width=Math.Max(140,root.Width-16);scope.MaximumSize=notice.MaximumSize=status.MaximumSize=new Size(width,0);
        };
        root.SizeChanged+=(s,e)=>resizeNotes();
        line.Visible=AudioMode!=1;
        mode.SelectedIndexChanged+=(s,e)=>line.Visible=AudioMode!=1;
        speakers.Text=ui.Get("listenIdentifySpeakers");speakers.Checked=initial.ListenSpeakers;
        root.Controls.Add(speakers,0,7);
        status.Visible=false;status.MaximumSize=new Size(540,0);root.Controls.Add(status,0,8);
        mode.SelectionChangeCommitted+=(s,e)=>{sourceChanged=true;LoadChoices();};
        selection.SelectionChangeCommitted+=(s,e)=>sourceChanged=true;
        selection.SelectedIndexChanged+=(s,e)=>OnSourceAvailabilityChanged();
        Load+=(s,e)=>LoadChoices();
        mode.Enabled=canIsolate;
        UpdateButtons();
    }
    async void LoadChoices() {
        int ticket=++scan;status.Visible=false;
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
        } catch(Exception) {if(!IsDisposed&&ticket==scan){status.Text=ui.Get("listenListError");status.Visible=true;}}
        finally {if(!IsDisposed&&ticket==scan) {loading=false;UpdateButtons();}}
    }
    internal static bool HasConfiguredSource(Settings settings) {
        if(settings.ListenMode=="device") return !String.IsNullOrEmpty(settings.ListenDevice);
        return ListenCapture.WindowsBuild>=ListenCapture.MinProcessBuild&&(settings.ListenMode=="vrchat"||
            settings.ListenMode=="process"&&!String.IsNullOrWhiteSpace(settings.ListenProcess));
    }
    internal void Write(Settings next,bool requireSource=false) {
        // The wrist can keep editing the live profile while this dialog is open.
        // Patch only controls the desktop user actually changed.
        if(speakers.Checked!=initial.ListenSpeakers)next.ListenSpeakers=speakers.Checked;
        if(!attached) {
            var source=SourceAt(sourceLanguage.SelectedIndex);
            if(source!=PairLanguage.ListenSource(initial.ListenSourceLanguage))
                next.ListenSourceLanguage=source==null?"":source.Code;
        }
        var target=targetLanguage.SelectedIndex<=0?null:PairLanguage.Available[targetLanguage.SelectedIndex-1];
        if(target!=PairLanguage.Get(initial.ListenTargetLanguage))
            next.ListenTargetLanguage=target==null?"":target.Code;
        if(!sourceChanged&&(!requireSource||HasConfiguredSource(next))&&(next.ListenMode!=initial.ListenMode||
            next.ListenDevice!=initial.ListenDevice||next.ListenProcess!=initial.ListenProcess))return;
        if(loading) {
            if(sourceChanged||requireSource&&!HasConfiguredSource(next))
                throw new InvalidOperationException(ui.Get("listenSelectSource"));
            return;
        }
        var output=SelectedAudio as ListenCapture.Output;
        var process=SelectedAudio as string;
        if(AudioMode==1) {next.ListenMode="vrchat";next.ListenProcess=next.ListenDevice="";}
        else if(AudioMode==2&&output!=null) {next.ListenMode="device";next.ListenDevice=output.Id;next.ListenProcess="";}
        else if(AudioMode==0&&process!=null) {next.ListenMode="process";next.ListenProcess=process.Substring(0,process.Length-4);next.ListenDevice="";}
        else if(sourceChanged||requireSource&&!HasConfiguredSource(next))
            throw new InvalidOperationException(ui.Get("listenSelectSource"));
    }
    void UpdateButtons() {
        selection.Enabled=!loading&&AudioMode!=1;
        refresh.Enabled=!loading&&AudioMode!=1;
        OnSourceAvailabilityChanged();
    }
    void OnSourceAvailabilityChanged() {
        if(SourceAvailabilityChanged!=null) SourceAvailabilityChanged();
    }
}
}
