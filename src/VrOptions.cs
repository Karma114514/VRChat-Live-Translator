using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class VrOptions : Form {
    readonly InterfaceText ui;
    readonly Func<Settings> settings;
    readonly VrPanel panel;
    readonly Action<bool> apply;
    readonly Action<int> reset;
    readonly Action<int> resizePanel;
    readonly ThemeSwitch enabled=new ThemeSwitch {Dock=DockStyle.Fill},gazeFade=new ThemeSwitch {Dock=DockStyle.Fill};
    readonly TrackBar scale=new TrackBar {Minimum=75,Maximum=175,SmallChange=5,LargeChange=25,
        TickFrequency=25,Dock=DockStyle.Fill,AutoSize=false,Height=40};
    readonly Label scaleValue=Style.Label("",11,Style.Text);
    readonly Timer scaleTimer=new Timer {Interval=140};
    readonly Button recall;
    readonly ContextMenuStrip resetMenu=new ContextMenuStrip();
    readonly Label connection=Style.Label("",10,Style.Muted);
    readonly Timer connectionTimer=new Timer {Interval=350};
    bool updating;
    event Action<Settings> syncControls;

    public static string TextFor(InterfaceText ui,string english,string chinese) {
        return ui.Code=="zh-Hans"||ui.Code=="zh-Hant"?chinese:english;
    }
    string Word(string en,string zh) {return TextFor(ui,en,zh);}

    public VrOptions(InterfaceText language,Func<Settings> settings,VrPanel panel,Action<bool> apply,Action<int> reset,
        Action<int> resizePanel,Action<bool> setFade,Func<Action<Settings>,bool> save,Action openListening,Action openVoice,
        Action openOvrAdvanced) {
        ui=language;this.settings=settings;this.panel=panel;this.apply=apply;this.reset=reset;
        this.resizePanel=resizePanel;
        PairUi.StyleForm(this);
        Text=Word("VR overlay","VR 覆盖层");
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(730,459);
        MinimumSize=new Size(690,443);
        ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;

        var layout=SettingsPage(ui.Get("settingsGeneral"),52,42,52,41,49,54);
        var listen=SettingsPage(ui.Get("listenTitle"),52,45,45,47,47,45);
        var capture=SettingsPage(Word("Screenshots","截图"),52,45,45,47,45);
        var keys=SettingsPage(Word("Shortcuts","快捷键"),52,49,66,49,50);
        var appearance=SettingsPage(ui.Get("appearance"),52,49,45,44,44);
        var tabs=new ThemeTabs(showFrame:false,vertical:true) {Padding=new Padding(13)};
        Controls.Add(tabs);
        tabs.AddPages(layout,listen,capture,keys,appearance);
        enabled.Text=Word("Show VR overlay when SteamVR is running","SteamVR 运行时显示覆盖层");
        enabled.Checked=settings().VrOverlayEnabled;
        enabled.CheckedChanged+=(s,e)=>SetEnabled();
        layout.Controls.Add(enabled,0,1);
        Label instructions=Style.Label(Word(
            "Select Unlock in VR and grip to move. Release to place it. Select Lock when you want to save.",
            "在头显里点「解锁」，用另一只手柄侧握拖动。松手放下，可再抓取，点「锁定」保存腕位。"),10,Style.Muted);
        instructions.AutoSize=false;instructions.Dock=DockStyle.Fill;
        layout.Controls.Add(instructions,0,2);
        connection.AutoSize=false;connection.Dock=DockStyle.Fill;
        layout.Controls.Add(connection,0,3);
        recall=PairUi.Action(Word("Find panel","找回面板"),Recall);
        recall.Width=146;
        Button resetButton=null;
        resetButton=PairUi.Action(Word("Reset wrist position","恢复默认腕位"),
            ()=>resetMenu.Show(resetButton,new Point(0,resetButton.Height)));
        resetButton.Width=155;
        resetMenu.Items.Add(Word("Left wrist","默认左腕"),null,(s,e)=>ResetPosition(1));
        resetMenu.Items.Add(Word("Right wrist","默认右腕"),null,(s,e)=>ResetPosition(2));
        var positionRow=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        positionRow.Controls.Add(recall);
        positionRow.Controls.Add(resetButton);
        var diagnostics=PairUi.Action(Word("Diagnostics","本机诊断"),OpenDiagnostics);
        diagnostics.Width=130;
        positionRow.Controls.Add(diagnostics);
        layout.Controls.Add(positionRow,0,4);
        layout.Controls.Add(PairUi.Action(Word("Configure virtual microphone","配置虚拟麦克风"),openVoice),0,5);
        connectionTimer.Tick+=(s,e)=>RefreshConnection();
        Shown+=(s,e)=>{RefreshConnection();connectionTimer.Start();};
        if(resizePanel!=null) {
            var sizeRow=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
            sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,134));
            sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,58));
            var title=Style.Label(ui.Get("vrPanelSize"),11,Style.Text);
            title.Anchor=AnchorStyles.Left;
            scale.AccessibleName=title.Text;scale.BackColor=Style.Background;
            scale.Value=VrPanel.PanelScale(settings().VrPanelScale);
            scaleValue.Text=scale.Value+"%";scaleValue.Anchor=AnchorStyles.Left;
            sizeRow.Controls.Add(title,0,0);
            sizeRow.Controls.Add(scale,1,0);
            sizeRow.Controls.Add(scaleValue,2,0);
            appearance.Controls.Add(sizeRow,0,2);
            var resetSize=PairUi.Action(ui.Get("vrPanelSizeReset"),()=>{scale.Value=100;ApplySize();});
            resetSize.Anchor=AnchorStyles.Left;
            appearance.Controls.Add(resetSize,0,3);
            scaleTimer.Tick+=(s,e)=>ApplySize();
            scale.ValueChanged+=(s,e)=>{
                scaleValue.Text=scale.Value+"%";
                if(!updating) {scaleTimer.Stop();scaleTimer.Start();}
            };
            FormClosing+=(s,e)=>{if(scaleTimer.Enabled)ApplySize();};
        }
        if(setFade!=null) {
            gazeFade.Text=Word("Fade wrist panel when looking away","视线移开时渐隐腕上面板");
            gazeFade.Checked=settings().VrPanelGazeFade;
            gazeFade.CheckedChanged+=(s,e)=>{
                if(updating) return;
                try {setFade(gazeFade.Checked);}
                catch(Exception ex) {
                    updating=true;
                    try {gazeFade.Checked=settings().VrPanelGazeFade;}
                    finally {updating=false;}
                    ShowError(ex);
                }
            };
            appearance.Controls.Add(gazeFade,0,4);
        }

        ButtonIn(listen,1,ui.Get("listenSettings"),openListening);
        ToggleIn(listen,2,Word("Cinematic subtitles","电影式字幕"),s=>s.VrConversationHud,(s,v)=>s.VrConversationHud=v,save);
        ChoiceIn(listen,3,Word("Subtitle content","字幕内容"),ListenPreferences.DisplayKeys.Select(key=>ui.Get(key)).ToArray(),
            s=>ListenPreferences.DisplayIndex(s.ListenDisplay),(s,i)=>s.ListenDisplay=ListenPreferences.Displays[i],save);
        var seconds=new[]{3,5,8};
        ChoiceIn(listen,4,Word("Subtitle display time","字幕停留"),seconds.Select(t=>t+Word(" s"," 秒")).ToArray(),
            s=>Math.Max(0,Array.IndexOf(seconds,s.VrCaptionHold)),(s,i)=>s.VrCaptionHold=seconds[i],save);
        ButtonIn(listen,5,Word("Calibrate subtitles in VR","在 VR 中校准字幕"),()=>OpenInHeadset(()=>panel.OpenWorkspaceCalibration(false)));
        ButtonIn(capture,1,Word("Calibrate viewfinder in VR","在 VR 中校准取景框"),()=>OpenInHeadset(()=>panel.OpenWorkspaceCalibration(true)));
        ToggleIn(capture,2,Word("Show screenshot in view","在视野内显示截图"),s=>s.VrCaptureInView,(s,v)=>s.VrCaptureInView=v,save);
        var counts=new[]{0,1,3};
        ChoiceIn(capture,3,Word("Full screenshot countdown","全屏截图倒计时"),new[]{Word("Immediately","立即截图"),
            "1"+Word(" s"," 秒"),"3"+Word(" s"," 秒")},
            s=>Array.IndexOf(counts,VrWorkspaceRules.Countdown(s.VrScreenshotCountdown)),(s,i)=>s.VrScreenshotCountdown=counts[i],save);
        ButtonIn(keys,1,ui.Get("ovrShortcutTitle"),()=>EditWorkspaceShortcuts(ui,panel,this));
        var summary=Style.Label("",10,Style.Muted);
        summary.AutoSize=false;summary.Dock=DockStyle.Fill;keys.Controls.Add(summary,0,2);
        Action update=()=>summary.Text=Word("Confirm","确认发送")+"  "+panel.WorkspaceBindingLabel("confirm")+"    "+
            Word("Speak again","重说")+"  "+panel.WorkspaceBindingLabel("redo")+"    "+
            ui.Get("cancel")+"  "+panel.WorkspaceBindingLabel("cancel");
        update();connectionTimer.Tick+=(s,e)=>update();
        ButtonIn(keys,3,"OVR Advanced Settings",openOvrAdvanced);
        if(panel.WorkspaceToggleConversation!=null)
            ToggleIn(keys,4,ui.Get("vrHandsFreeMode"),s=>s.VrReplyDirect,null,null,panel.WorkspaceToggleConversation);
        ChoiceIn(appearance,1,ui.Get("appearance"),DesktopTheme.Choices.Select(key=>ui.Get("theme."+key)).ToArray(),
            s=>Math.Max(0,Array.IndexOf(DesktopTheme.Choices,s.DesktopAppearance)),(s,i)=>s.DesktopAppearance=DesktopTheme.Choices[i],save);
    }
    TableLayoutPanel SettingsPage(string title,params int[] rows) {
        var page=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,Padding=new Padding(14,0,7,7),RowCount=rows.Length,Text=title};
        foreach(int row in rows) page.RowStyles.Add(new RowStyle(SizeType.Absolute,row));
        page.Controls.Add(Style.Label(title,18,Style.Text),0,0);
        return page;
    }
    void ButtonIn(TableLayoutPanel page,int row,string title,Action action) {
        var button=PairUi.Action(title,action);
        button.Dock=DockStyle.Fill;
        page.Controls.Add(button,0,row);
    }
    void OpenInHeadset(Action action) {
        if(!panel.Connected) {
            MessageBox.Show(this,Word("Open SteamVR and enable the overlay to continue.","请先打开 SteamVR 并启用覆盖层。"),Text);
            return;
        }
        if(panel.Suspended) panel.Suspend(false);
        action();
        Close();
    }
    void ToggleIn(TableLayoutPanel page,int row,string title,Func<Settings,bool> read,Action<Settings,bool> write,
        Func<Action<Settings>,bool> save,Action guardedToggle=null) {
        var toggle=new ThemeSwitch {Dock=DockStyle.Fill,Text=title,Checked=read(settings())};
        toggle.CheckedChanged+=(s,e)=>{
            if(updating)return;
            if(guardedToggle!=null) {
                if(toggle.Checked!=read(settings()))guardedToggle();
            } else if(save(next=>write(next,toggle.Checked)))return;
            updating=true;try {toggle.Checked=read(settings());} finally {updating=false;}
        };
        syncControls+=config=>{if(toggle.Checked!=read(config))toggle.Checked=read(config);};
        page.Controls.Add(toggle,0,row);
    }
    void ChoiceIn(TableLayoutPanel page,int row,string title,string[] choices,Func<Settings,int> read,Action<Settings,int> write,
        Func<Action<Settings>,bool> save) {
        var picker=new MotionPicker {Dock=DockStyle.Fill,AccessibleName=title};
        picker.SetChoices(choices,read(settings()));
        picker.SelectedIndexChanged+=(s,e)=>{
            if(updating||picker.SelectedIndex<0)return;
            if(save(next=>write(next,picker.SelectedIndex)))return;
            updating=true;try {picker.SelectedIndex=read(settings());} finally {updating=false;}
        };
        syncControls+=config=>{int value=read(config);if(picker.SelectedIndex!=value)picker.SelectedIndex=value;};
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
        var label=Style.Label(title,10,Style.Text);
        label.AutoSize=false;label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleLeft;
        layout.Controls.Add(label,0,0);layout.Controls.Add(picker,1,0);
        page.Controls.Add(layout,0,row);
    }
    internal static void EditWorkspaceShortcuts(InterfaceText ui,VrPanel panel,IWin32Window owner) {
        using(var dialog=new Form()) {
            PairUi.StyleForm(dialog);
            dialog.Text=ui.Get("ovrShortcutTitle");dialog.ShowInTaskbar=false;
            dialog.StartPosition=FormStartPosition.CenterParent;dialog.ClientSize=new Size(630,405);
            dialog.MinimumSize=new Size(600,460);dialog.MaximizeBox=dialog.MinimizeBox=false;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=7,Padding=new Padding(17)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,162));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int height in new[]{45,45,45,84,41,52,46}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            dialog.Controls.Add(layout);
            var action=new MotionPicker {Dock=DockStyle.Fill,AccessibleName=TextFor(ui,"Feature","功能")};
            var key=new MotionPicker {Dock=DockStyle.Fill,AccessibleName=ui.Get("ovrButton")};
            var gesture=new MotionPicker {Dock=DockStyle.Fill,AccessibleName=ui.Get("ovrGesture")};
            var labels=new[]{action.AccessibleName,key.AccessibleName,gesture.AccessibleName};
            var selectors=new[]{action,key,gesture};
            for(int i=0;i<selectors.Length;i++) {
                var label=Style.Label(labels[i],11,Style.Text);label.Anchor=AnchorStyles.Left;
                layout.Controls.Add(label,0,i);layout.Controls.Add(selectors[i],1,i);
            }
            var partners=new ThemeSwitch[10];
            var chord=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=5,RowCount=2};
            for(int i=0;i<5;i++) chord.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            for(int i=0;i<2;i++) chord.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            for(int i=0;i<partners.Length;i++) {
                partners[i]=new ThemeSwitch {Dock=DockStyle.Fill,Text=panel.WorkspaceKeyName(i)};
                chord.Controls.Add(partners[i],i%5,i/5);
            }
            layout.Controls.Add(chord,0,3);layout.SetColumnSpan(chord,2);
            var threshold=new MotionPicker {Dock=DockStyle.Fill,AccessibleName=ui.Get("ovrPressure")};
            threshold.SetChoices(Enumerable.Range(5,15).Select(i=>i*5+"%").ToArray(),8);
            var pressure=Style.Label(threshold.AccessibleName,11,Style.Text);
            layout.Controls.Add(pressure,0,4);layout.Controls.Add(threshold,1,4);
            var notice=Style.Label("",10,Style.Muted);
            notice.AutoSize=false;notice.Dock=DockStyle.Fill;
            layout.Controls.Add(notice,0,5);layout.SetColumnSpan(notice,2);
            int[] choices=new int[0];
            Action updateGesture=()=>{
                int selected=gesture.SelectedIndex;
                int current=selected>=0&&selected<choices.Length?choices[selected]:-1;
                chord.Visible=current==13;
                threshold.Visible=pressure.Visible=current==7;
                for(int i=0;i<partners.Length;i++) partners[i].Enabled=i!=key.SelectedIndex;
            };
            Action<int> loadGestures=prior=>{
                choices=Enumerable.Range(0,VrWorkspaceRules.Gestures.Length)
                    .Where(i=>OvrRecordingBinding.SupportsGesture(key.SelectedIndex,VrWorkspaceRules.Gestures[i])).ToArray();
                gesture.SetChoices(choices.Select(i=>ui.Get("ovrGesture_"+VrWorkspaceRules.Gestures[i])).ToArray(),
                    Math.Max(0,Array.IndexOf(choices,prior)));
                updateGesture();
            };
            Action load=()=>{
                string name=VrWorkspaceRules.Actions[action.SelectedIndex];
                var saved=panel.GetWorkspaceBinding(name);
                key.SelectedIndex=saved==null?0:saved.Key;
                var selectedPartners=saved==null||saved.Partners==null?new int[0]:saved.Partners;
                for(int i=0;i<partners.Length;i++) partners[i].Checked=selectedPartners.Contains(i);
                threshold.SelectedIndex=saved==null?8:(VrCaptionProfile.Clamp(saved.Threshold,25,95)-25)/5;
                loadGestures(saved==null?1:saved.Gesture);
                notice.Text=panel.WorkspaceBindingLabel(name);
            };
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            var close=PairUi.Action(ui.Get("done"),dialog.Close);
            Action<VrBinding> save=value=>{
                string result=panel.StoreWorkspaceBinding(VrWorkspaceRules.Actions[action.SelectedIndex],value);
                if(result.Length==0) load();else notice.Text=result;
            };
            var commit=PairUi.Action(ui.Get("save"),()=>{
                if(gesture.SelectedIndex<0)return;
                save(new VrBinding {Key=key.SelectedIndex,Gesture=choices[gesture.SelectedIndex],
                    Partners=Enumerable.Range(0,partners.Length).Where(i=>i!=key.SelectedIndex&&partners[i].Checked).ToArray(),
                    Threshold=25+threshold.SelectedIndex*5});
            });
            buttons.Controls.AddRange(new Control[]{close,commit,PairUi.Action(TextFor(ui,"Clear binding","清除绑定"),()=>save(null))});
            layout.Controls.Add(buttons,0,6);layout.SetColumnSpan(buttons,2);
            dialog.CancelButton=close;
            action.SetChoices(VrWorkspaceRules.Actions.Select(panel.WorkspaceActionName).ToArray(),0);
            key.SetChoices(Enumerable.Range(0,OvrRecordingBinding.Buttons.Length).Select(panel.WorkspaceKeyName).ToArray(),0);
            action.SelectedIndexChanged+=(s,e)=>{if(action.SelectedIndex>=0) load();};
            key.SelectedIndexChanged+=(s,e)=>loadGestures(gesture.SelectedIndex>=0&&gesture.SelectedIndex<choices.Length?choices[gesture.SelectedIndex]:1);
            gesture.SelectedIndexChanged+=(s,e)=>updateGesture();
            load();dialog.ShowDialog(owner);
        }
    }
    void ApplySize() {
        scaleTimer.Stop();
        int value=scale.Value;
        int saved=VrPanel.PanelScale(settings().VrPanelScale);
        if(value==saved) return;
        try {resizePanel(value);}
        catch(Exception ex) {
            updating=true;
            try {scale.Value=saved;}
            finally {updating=false;}
            ShowError(ex);
        }
    }
    void SetEnabled() {
        if(updating) return;
        try {
            apply(enabled.Checked);
            RefreshConnection();
        } catch(Exception ex) {
            SyncEnabled();
            ShowError(ex);
        }
    }
    void RefreshConnection() {
        if(!updating) {
            updating=true;
            try {
                var config=settings();
                enabled.Checked=config.VrOverlayEnabled;
                gazeFade.Checked=config.VrPanelGazeFade;
                if(resizePanel!=null&&!scaleTimer.Enabled&&!scale.Capture)
                    scale.Value=VrPanel.PanelScale(config.VrPanelScale);
                if(syncControls!=null)syncControls(config);
            } finally {updating=false;}
        }
        string state=OverlaySummary(enabled.Checked);
        if(connection.Text!=state) connection.Text=state;
        recall.Enabled=enabled.Checked;
        var caption=panel.Recalled?Word("Return to wrist","回到手腕"):Word("Find panel","找回面板");
        if(recall.Text!=caption) recall.Text=caption;
    }
    string OverlaySummary(bool active) {
        if(!active) return Word("Overlay off","覆盖层已关闭");
        if(panel.Suspended) return Word("Overlay temporarily hidden","面板暂时隐藏");
        if(panel.FailureStep!=VrFailureStep.None)
            return FailureDescription(panel.FailureStep)+" · "+Word("retrying","自动重试中");
        if(!panel.Connected) return Word("Waiting for SteamVR","等待 SteamVR 连接");
        if(panel.TrackingState!=VrTrackingState.Wrist&&panel.TrackingState!=VrTrackingState.Recalled)
            return TrackingDescription();
        return ImageDescription();
    }
    string FailureDescription(VrFailureStep step) {
        switch(step) {
            case VrFailureStep.Connection: return Word("SteamVR connection unavailable","SteamVR 连接未就绪");
            case VrFailureStep.Panel: return Word("Overlay creation failed","面板创建失败");
            case VrFailureStep.Tracking: return Word("Tracking query failed","读取追踪状态失败");
            case VrFailureStep.Image: return Word("Overlay image submission failed","面板画面提交失败");
            case VrFailureStep.Pointer: return Word("Controller interaction failed","面板交互失败");
            default: return "—";
        }
    }
    string TrackingDescription() {
        switch(panel.TrackingState) {
            case VrTrackingState.NoController: return Word("Waiting for the wrist controller","等待手腕手柄连接");
            case VrTrackingState.NoWristPose: return Word("Wrist controller connected · tracking unavailable","手腕手柄已连接 · 暂无有效追踪");
            case VrTrackingState.Wrist: return Word("Wrist tracked","手腕追踪正常");
            case VrTrackingState.NoHeadPose: return Word("Waiting for headset tracking to find the panel","等待头显追踪以找回面板");
            case VrTrackingState.Recalled: return Word("Recalled in front of the headset","已找回到头显前方");
            default: return panel.Recalled?Word("Find requested · waiting for SteamVR","已请求找回 · 等待 SteamVR"):
                Word("Waiting for tracking data","等待追踪数据");
        }
    }
    string PointerDescription() {
        switch(panel.PointerState) {
            case VrPointerState.Dashboard: return Word("SteamVR dashboard handling input","SteamVR 仪表盘正在接收输入");
            case VrPointerState.NoPose: return Word("Waiting for the pointing controller to track","等待指向手柄的有效追踪");
            case VrPointerState.Outside: return Word("Controller tracked · ray outside panel","指向手柄已追踪 · 射线未命中面板");
            case VrPointerState.OnPanel: return Word("Ray on panel","射线已命中面板");
            default: return Word("Waiting for panel and tracking","等待面板和追踪就绪");
        }
    }
    string ImageDescription() {
        if(panel.ImageMissing) return Word("Image missing · resubmitting","未读回有效画面 · 正在重新提交");
        if(panel.VisibleConfirmed) return Word("SteamVR received the overlay image","SteamVR 已收到面板画面");
        if(panel.ImageShown) return Word("Image submitted · awaiting confirmation","画面已提交 · 等待确认");
        return Word("Waiting to submit the overlay image","等待提交面板画面");
    }
    void Recall() {
        panel.ToggleRecall();
        RefreshConnection();
    }
    string Configured(string english,string chinese,bool value) {
        return Word(english,chinese)+" · "+(value?Word("configured","已配置"):Word("not configured","未配置"));
    }
    internal string DiagnosticReport() {
        var config=settings();
        string failure=panel.FailureStep==VrFailureStep.None?"—":
            FailureDescription(panel.FailureStep)+" · "+panel.FailureCode;
        return String.Join(Environment.NewLine,new[]{
            Word("Status","状态")+" · "+OverlaySummary(config.VrOverlayEnabled),
            "SteamVR · "+(panel.Connected?Word("connected","已连接"):Word("disconnected","未连接")),
            Word("Wrist","手腕")+" · "+(config.VrAnchorHand==2?Word("Right","右腕"):Word("Left","左腕"))+" · "+TrackingDescription(),
            Word("Controller ray","手柄射线")+" · "+PointerDescription(),
            Word("Image","画面")+" · "+(panel.ImageShown?panel.ImageStatus+" · ":"")+ImageDescription(),
            Word("Last error","最近异常")+" · "+failure,
            Word("Hand input","手柄输入")+" · "+(panel.InputStatus??Word("Unlock in VR to inspect","在头显中解锁后可查看")),
            Word("Last placement event","最近定位事件")+" · "+(panel.LastGrab??"—"),
            Configured("Microphone","麦克风",config.DeviceId>=0&&!String.IsNullOrWhiteSpace(config.DeviceName))+
                (panel.Connected&&panel.Recording?" · "+Word("recording","录音中"):""),
            Configured("Transcription","语音识别",config.Recognition.IsConfigured||QuickPresets.CanReuseDeepSeekKey(config.Translation)),
            Configured("Translation","文字翻译",config.Translation.IsConfigured),
            Configured("OCR","截图识字",config.Ocr.IsConfigured),
            Configured("Speech","朗读",config.Speech.IsConfigured)
        });
    }
    void OpenDiagnostics() {
        using(var dialog=new Form())
        using(var refresh=new Timer {Interval=250}) {
            PairUi.StyleForm(dialog);
            dialog.Text=Word("Local VR diagnostics","VR 本机诊断");
            dialog.StartPosition=FormStartPosition.CenterParent;
            dialog.ClientSize=new Size(590,388);
            dialog.MinimizeBox=false;dialog.MaximizeBox=false;dialog.ShowInTaskbar=false;
            var data=new InputBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.None,Dock=DockStyle.Fill,
                BackColor=Style.Panel,ForeColor=Style.Text,BorderStyle=BorderStyle.None};
            var controls=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=50,Padding=new Padding(6,4,0,0)};
            controls.Controls.Add(PairUi.Action(Word("Copy","复制"),()=>{
                try {Clipboard.SetText(data.Text);}
                catch(System.Runtime.InteropServices.ExternalException) {System.Media.SystemSounds.Beep.Play();}
            }));
            var close=PairUi.Action(Word("Close","关闭"),dialog.Close);
            controls.Controls.Add(close);
            var body=Style.Scrollable(data);
            foreach(Control child in body.Controls)
                if(child is TextScrollRail) child.AccessibleName=ui.Get("verticalScrollbar");
            dialog.Controls.Add(body);
            dialog.Controls.Add(controls);
            dialog.CancelButton=close;
            Action update=()=>{
                string report=DiagnosticReport();
                if(data.Text==report) return;
                int start=data.SelectionStart,length=data.SelectionLength;
                data.Text=report;
                if(length>0) data.Select(Math.Min(start,report.Length),length);
            };
            refresh.Tick+=(s,e)=>update();
            update();
            refresh.Start();
            dialog.ShowDialog(this);
        }
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {connectionTimer.Dispose();scaleTimer.Dispose();resetMenu.Dispose();}
        base.Dispose(disposing);
    }
    internal void SyncEnabled() {
        updating=true;
        try {enabled.Checked=settings().VrOverlayEnabled;}
        finally {updating=false;}
        RefreshConnection();
    }
    void ResetPosition(int hand) {
        try {reset(hand);RefreshConnection();}
        catch(Exception ex) {ShowError(ex);}
    }
    void ShowError(Exception ex) {
        MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
}
}
