using System;
using System.Drawing;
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

    public static string TextFor(InterfaceText ui,string english,string chinese) {
        return ui.Code=="zh-Hans"||ui.Code=="zh-Hant"?chinese:english;
    }
    string Word(string en,string zh) {return TextFor(ui,en,zh);}

    public VrOptions(InterfaceText language,Func<Settings> settings,VrPanel panel,Action<bool> apply,Action<int> reset,
        Action<int> resizePanel=null,Action<bool> setFade=null,Action<bool> setOcr=null) {
        ui=language;this.settings=settings;this.panel=panel;this.apply=apply;this.reset=reset;
        this.resizePanel=resizePanel;
        PairUi.StyleForm(this);
        Text=Word("VR overlay","VR 覆盖层");
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(640,453);
        MinimumSize=new Size(615,484);
        ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;

        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,Padding=new Padding(24,12,24,10),RowCount=11};
        foreach(var size in new[]{52,37,48,30,49,resizePanel==null?0:40,resizePanel==null?0:42,setFade==null?0:35,setOcr==null?0:40,-1,47})
            layout.RowStyles.Add(new RowStyle(size<0?SizeType.Percent:SizeType.Absolute,size<0?100:size));
        Controls.Add(layout);
        layout.Controls.Add(Style.Label(Text,20,Style.Text),0,0);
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
            layout.Controls.Add(sizeRow,0,5);
            var resetSize=PairUi.Action(ui.Get("vrPanelSizeReset"),()=>{scale.Value=100;ApplySize();});
            resetSize.Anchor=AnchorStyles.Left;
            layout.Controls.Add(resetSize,0,6);
            scaleTimer.Tick+=(s,e)=>ApplySize();
            scale.ValueChanged+=(s,e)=>{
                scaleValue.Text=scale.Value+"%";
                if(!updating) {scaleTimer.Stop();scaleTimer.Start();}
            };
            FormClosing+=(s,e)=>ApplySize();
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
            layout.Controls.Add(gazeFade,0,7);
        }
        if(setOcr!=null) {
            var local=new ThemeSwitch {Dock=DockStyle.Fill,Text=ui.Get("captureLocalOcr"),Checked=settings().LocalScreenshotOcr};
            local.CheckedChanged+=(s,e)=>{
                if(updating) return;
                try {setOcr(local.Checked);}
                catch(Exception ex) {
                    updating=true;
                    try {local.Checked=settings().LocalScreenshotOcr;}
                    finally {updating=false;}
                    ShowError(ex);
                }
            };
            layout.Controls.Add(local,0,8);
        }
        var close=PairUi.Action(Word("Close","关闭"),Close);
        close.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
        layout.Controls.Add(close,0,10);
        CancelButton=close;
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
