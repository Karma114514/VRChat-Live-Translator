using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class OvrShortcutWindow : Form {
    readonly InterfaceText ui;
    readonly VrPanel panel;
    readonly Func<bool> defaultCaptureEnabled;
    readonly Action<bool> changeDefaultCapture;
    readonly Action changed;
    readonly Func<OvrShortcutAction,bool> canReceive;
    readonly MotionPicker button=new MotionPicker {CornerRadius=8},gesture=new MotionPicker {CornerRadius=8};
    readonly ThemeSwitch[] partners=new ThemeSwitch[10];
    readonly ThemeSwitch defaultCapture=new ThemeSwitch {Dock=DockStyle.Fill};
    readonly TableLayoutPanel partnerGrid=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=5,RowCount=2};
    readonly RowStyle defaultHeight=new RowStyle(SizeType.Absolute,0);
    readonly NumericUpDown threshold=new NumericUpDown {Minimum=25,Maximum=95,Increment=5,Value=65,Width=84};
    readonly Label notice=Style.Label("",10,Style.Muted);
    readonly Button restore;
    readonly Control thresholdRow;
    readonly Panel optionsRow=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
    readonly RowStyle optionsHeight=new RowStyle(SizeType.Absolute,0);
    string[] gestures;
    OvrShortcutAction action;
    bool updating;

    public OvrShortcutWindow(InterfaceText ui,VrPanel panel,Func<bool> defaultCaptureEnabled=null,
        Action<bool> changeDefaultCapture=null,Action changed=null,Func<OvrShortcutAction,bool> canReceive=null) {
        this.ui=ui;this.panel=panel;
        this.defaultCaptureEnabled=defaultCaptureEnabled;this.changeDefaultCapture=changeDefaultCapture;this.changed=changed;
        this.canReceive=canReceive;
        PairUi.StyleForm(this);
        Text=ui.Get("ovrShortcutTitle");
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(724,506);
        MinimumSize=new Size(690,535);
        ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=10,Padding=new Padding(24,14,24,12)};
        foreach(int height in new[]{52,35,46,0,50,0,48,-1,43,46})
            layout.RowStyles.Add(new RowStyle(height<0?SizeType.Percent:SizeType.Absolute,height<0?100:height));
        layout.RowStyles[3]=defaultHeight;
        layout.RowStyles[5]=optionsHeight;
        Controls.Add(layout);
        layout.Controls.Add(Style.Label(Text,20,Style.Text),0,0);
        var intro=Style.Label(ui.Get("ovrShortcutIntro"),10,Style.Muted);
        intro.Dock=DockStyle.Fill;intro.AutoSize=false;
        layout.Controls.Add(intro,0,1);
        var targetButtons=new Button[OvrRecordingBinding.ActionLabels.Length];
        var targets=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=targetButtons.Length,RowCount=1,Margin=Padding.Empty};
        for(int i=0;i<targetButtons.Length;i++) {
            var selected=(OvrShortcutAction)i;
            targets.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/targetButtons.Length));
            targetButtons[i]=PairUi.Action(ui.Get(OvrRecordingBinding.ActionLabels[i]),()=>{
                action=selected;
                for(int j=0;j<targetButtons.Length;j++)
                    targetButtons[j].BackColor=j==(int)action?DesktopTheme.Current.Highlight:DesktopTheme.Current.Button;
                LoadAction();
            });
            targetButtons[i].AccessibleRole=AccessibleRole.PageTab;
            targetButtons[i].Dock=DockStyle.Fill;
            targets.Controls.Add(targetButtons[i],i,0);
        }
        targetButtons[0].BackColor=DesktopTheme.Current.Highlight;
        layout.Controls.Add(targets,0,2);
        defaultCapture.Text=ui.Get("vrCaptureShortcut");
        defaultCapture.CheckedChanged+=(s,e)=>UpdateDefaultCapture();
        layout.Controls.Add(defaultCapture,0,3);
        var choices=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};
        foreach(int width in new[]{85,42,86,58})
            choices.ColumnStyles.Add(new ColumnStyle(choices.ColumnStyles.Count%2==0?SizeType.Absolute:SizeType.Percent,width));
        choices.Controls.Add(Style.Label(ui.Get("ovrButton"),11,Style.Text),0,0);
        choices.Controls.Add(button,1,0);
        choices.Controls.Add(Style.Label(ui.Get("ovrGesture"),11,Style.Text),2,0);
        choices.Controls.Add(gesture,3,0);
        button.AccessibleName=ui.Get("ovrButton");gesture.AccessibleName=ui.Get("ovrGesture");
        var buttons=OvrRecordingBinding.Buttons.Select(key=>key.StartsWith("ovr",StringComparison.Ordinal)?ui.Get(key):key).ToArray();
        layout.Controls.Add(choices,0,4);

        partnerGrid.AccessibleName=ui.Get("ovrChordHelp");
        for(int i=0;i<5;i++) partnerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
        for(int i=0;i<2;i++) partnerGrid.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        for(int i=0;i<partners.Length;i++) {
            partners[i]=new ThemeSwitch {Text=buttons[i],Dock=DockStyle.Fill,Margin=Padding.Empty};
            partnerGrid.Controls.Add(partners[i],i%5,i/5);
        }
        var thresholdControls=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(4),WrapContents=false};
        thresholdControls.Controls.Add(Style.Label(ui.Get("ovrPressure"),10,Style.Text));
        threshold.AccessibleName=ui.Get("ovrPressure");
        threshold.BackColor=Style.Panel;threshold.ForeColor=Style.Text;
        thresholdControls.Controls.Add(threshold);
        thresholdRow=thresholdControls;
        optionsRow.Controls.Add(partnerGrid);
        optionsRow.Controls.Add(thresholdRow);
        layout.Controls.Add(optionsRow,0,5);
        var tools=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        tools.Controls.Add(PairUi.Action(ui.Get("ovrApply"),SetBinding));
        restore=PairUi.Action(ui.Get("ovrRestore"),Restore);
        restore.Width=188;
        restore.Enabled=File.Exists(OvrRecordingBinding.ReceiptPath);
        tools.Controls.Add(restore);
        layout.Controls.Add(tools,0,6);
        notice.AutoSize=false;notice.Dock=DockStyle.Fill;
        layout.Controls.Add(notice,0,7);
        var steam=PairUi.Action(ui.Get("ovrSteamBindings"),OpenSteamBindings);
        steam.Width=235;steam.Anchor=AnchorStyles.Left;
        layout.Controls.Add(steam,0,8);
        var close=PairUi.Action(Word("Close","关闭"),Close);
        close.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
        layout.Controls.Add(close,0,9);CancelButton=close;

        button.SelectedIndexChanged+=(s,e)=>UpdateGestures();
        gesture.SelectedIndexChanged+=(s,e)=>RefreshGesture();
        button.SetChoices(buttons,0);
        LoadAction();
    }
    void LoadAction() {
        var saved=OvrRecordingBinding.ReadSavedShortcut(action);
        int prior=saved==null?-1:OvrRecordingBinding.ButtonIndex(saved.Path);
        button.SelectedIndex=Math.Max(0,prior);
        gesture.SelectedIndex=0;
        threshold.Value=65;
        foreach(var partner in partners) partner.Checked=false;
        bool full=action==OvrShortcutAction.FullScreenshot&&defaultCaptureEnabled!=null;
        defaultHeight.Height=full?37:0;
        defaultCapture.Visible=full;
        updating=true;
        try {defaultCapture.Checked=full&&defaultCaptureEnabled();}
        finally {updating=false;}
        if(prior>=0) {
            string selected=saved.Chord!=null?"chord":saved.Mode=="toggle_button"?"toggle":saved.Mode=="trigger"?"threshold":saved.Variant;
            int index=Array.IndexOf(gestures,selected);
            if(index>=0) gesture.SelectedIndex=index;
            if(saved.Threshold>=25&&saved.Threshold<=95) threshold.Value=saved.Threshold;
            if(saved.Chord!=null) foreach(string member in saved.Chord.Split('|')) {
                int partner=OvrRecordingBinding.ButtonIndex(member);
                if(partner>=0&&partner<partners.Length&&partner!=prior) partners[partner].Checked=true;
            }
        }
        RefreshGesture();
    }
    void UpdateDefaultCapture() {
        if(updating||changeDefaultCapture==null) return;
        try {
            if(defaultCapture.Checked&&new[]{OvrShortcutAction.Record,OvrShortcutAction.Listen,OvrShortcutAction.RegionScreenshot,OvrShortcutAction.CancelReply}
                .Select(OvrRecordingBinding.ReadSavedShortcut).Any(record=>record!=null&&record.Chord!=null&&
                    record.Chord.Split('|').Select(OvrRecordingBinding.ButtonIndex).OrderBy(i=>i).SequenceEqual(new[]{4,5})))
                throw new InvalidOperationException(Word("Both sticks are already assigned to another action.",
                    "双摇杆已用于另一项功能。请先更换该功能的快捷键。"));
            changeDefaultCapture(defaultCapture.Checked);
        }
        catch(Exception ex) {
            updating=true;
            try {defaultCapture.Checked=defaultCaptureEnabled();}
            finally {updating=false;}
            notice.Text=ex.Message;
        }
    }
    string Word(string english,string chinese) {return VrOptions.TextFor(ui,english,chinese);}
    string Gesture {get {return gesture.SelectedIndex<0?null:gestures[gesture.SelectedIndex];}}
    void UpdateGestures() {
        string previous=Gesture;
        gestures=OvrRecordingBinding.Gestures.Where(key=>OvrRecordingBinding.SupportsGesture(button.SelectedIndex,key)).ToArray();
        gesture.SetChoices(gestures.Select(key=>ui.Get("ovrGesture_"+key)).ToArray(),Math.Max(0,Array.IndexOf(gestures,previous)));
        for(int i=0;i<partners.Length;i++) partners[i].Enabled=i!=button.SelectedIndex;
        RefreshGesture();
    }
    void RefreshGesture() {
        string key=Gesture;
        bool chord=key=="chord",pressure=key=="threshold";
        optionsHeight.Height=chord?87:pressure?39:0;
        partnerGrid.Visible=chord;thresholdRow.Visible=pressure;
        notice.Text=ui.Get(chord?"ovrChordHelp":key=="toggle"?"ovrToggleHelp":"ovrShortcutHelp");
    }
    void SetBinding() {
        try {
            var selected=Gesture;
            var checkedButtons=Enumerable.Range(0,partners.Length).Where(i=>i!=button.SelectedIndex&&partners[i].Checked).ToArray();
            if(selected=="chord"&&checkedButtons.Length==0) {
                notice.Text=ui.Get("ovrChordHelp");return;
            }
            if(action!=OvrShortcutAction.FullScreenshot&&selected=="chord"&&checkedButtons.Length==1&&
                new[]{4,5}.Contains(button.SelectedIndex)&&checkedButtons[0]==(button.SelectedIndex==4?5:4)&&
                defaultCaptureEnabled!=null&&defaultCaptureEnabled()) {
                notice.Text=Word("Both sticks already trigger Full Screenshot. Turn that default off in its tab first.",
                    "双摇杆已用于全屏截图。请先在「全屏截图」页关闭这个默认快捷键。");
                return;
            }
            if(canReceive!=null&&!canReceive(action)) {
                notice.Text=Word("Another Windows app is using this key. Close that app or change its shortcut.",
                    "对应的 Windows 快捷键已被其他程序使用。请关闭该程序，或更改它的快捷键。");
                return;
            }
            panel.WithRuntime(session=>{
                if(session.ControllerType()!="oculus_touch") throw new InvalidOperationException(Word(
                    "Wake your Touch controllers. For other controllers, open SteamVR Bindings.",
                    "请唤醒 Touch 手柄。其他手柄可打开 SteamVR 绑定配置。"));
                var url=session.CurrentBinding();
                var ini=OvrRecordingBinding.OvrIniPath;
                if(!File.Exists(ini)) throw new IOException(Word("Open OVR Advanced Settings once to create its configuration.",
                    "请先启动一次 OVR Advanced Settings，生成初始配置。"));
                var input=OvrRecordingBinding.ProfilePath(url,session.RuntimeFolder);
                var setup=new OvrRecordingBinding(ini,OvrRecordingBinding.BindingFolder,url,input,button.SelectedIndex,selected,
                    (int)threshold.Value,checkedButtons,action);
                if(setup.ConflictDescription.Length>0) {
                    notice.Text=Word("Already assigned. Choose a different gesture: ","所选动作已占用，请换一个动作。现有绑定为 ")+
                        setup.ConflictDescription;
                    return false;
                }
                if(setup.IniChanged&&VrRuntime.Running("AdvancedSettings")) {
                    notice.Text=Word("Exit OVR Advanced Settings from its own menu and click Apply again.",
                        "请从 OVR Advanced Settings 自己的菜单正常退出，再点一次「应用快捷键」。");
                    return false;
                }
                string receipt=setup.Apply(session.CurrentBinding,session.SelectBinding,()=>VrRuntime.Running("AdvancedSettings"));
                restore.Enabled=File.Exists(OvrRecordingBinding.ReceiptPath);
                if(changed!=null) changed();
                notice.Text=receipt==null?Word("Already configured. Try the gesture in VR.","快捷键已配置，可以在头显里试用。"):
                    Word("Saved. Reopen OVR Advanced Settings to load it.","已保存。请重新打开 OVR Advanced Settings 载入绑定。");
                if(selected=="toggle") notice.Text+="\n"+ui.Get("ovrToggleHelp");
                return true;
            });
        } catch(Exception ex) {notice.Text=ex.Message;}
    }
    void Restore() {
        try {
            panel.WithRuntime(session=>{
                OvrRecordingBinding.Restore(OvrRecordingBinding.OvrIniPath,OvrRecordingBinding.BindingFolder,
                    session.CurrentBinding,session.SelectBinding,()=>VrRuntime.Running("AdvancedSettings"));
                return true;
            });
            restore.Enabled=File.Exists(OvrRecordingBinding.ReceiptPath);
            LoadAction();
            if(changed!=null) changed();
            notice.Text=Word("Previous profile restored. Reopen OVR Advanced Settings to reload it.",
                "已恢复上次配置。请重新打开 OVR Advanced Settings。");
        } catch(Exception ex) {notice.Text=ex.Message;}
    }
    void OpenSteamBindings() {
        try {Process.Start(new ProcessStartInfo("http://localhost:27062/dashboard/controllerbinding.html") {UseShellExecute=true});}
        catch(Exception ex) {notice.Text=ex.Message;}
    }
}
}
