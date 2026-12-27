using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
public static class Program {
#if TRIAL
    const string InstanceName="Local\\VRCTranslate-FirstTranslation-0474-Preview";
#else
    const string InstanceName="Local\\VRCTranslate";
#endif
    internal static readonly string DisplayVersion="v"+typeof(Program).Assembly.GetName().Version.ToString(3);
    internal static string MainTitle(InterfaceText ui) {
        return ui.Get("appTitle")+" · "+DisplayVersion;
    }
    internal static string SetupTitle(InterfaceText ui) { return ui.Get("appTitle")+" · "+ui.Get("getStarted"); }
    // Use Setup's language only as the first-run suggestion for that installation.
    // Portable copies and existing profiles keep their own language selection.
    internal static string SetupLanguage(string registered,string folder,string id) {
        if(String.IsNullOrEmpty(registered)||String.IsNullOrEmpty(folder)||
           !String.Equals(registered.TrimEnd('\\'),folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) return "";
        switch(id) {
            case "2052":return "zh-Hans";
            case "1028":return "zh-Hant";
            case "1033":return "en";
            case "1041":return "ja";
            case "1042":return "ko";
            case "1034":case "3082":return "es";
            case "1046":return "pt-BR";
            case "1049":return "ru";
            case "1031":return "de";
            case "1036":return "fr";
            default:return "";
        }
    }
    static string InstalledLanguage() {
        try {
            using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VRChatLiveTranslator")) {
                if(key!=null) return SetupLanguage(key.GetValue("InstallLocation") as string,
                    AppDomain.CurrentDomain.BaseDirectory,key.GetValue("SetupLanguage") as string);
            }
        } catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {} catch(IOException) {}
        return "";
    }
    public static EventWaitHandle ShowRequest;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string className,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);
    [STAThread] public static void Main(string[] args) {
        if(args.Length==1&&args[0]=="--read-screenshot") {Screenshot.ReadClipboardWorker();return;}
        if(args.Length==1&&(args[0]=="--read-vr-game"||args[0]=="--read-vr-preview")) {
            VrGameWindow.CaptureWorker(args[0]=="--read-vr-preview");return;
        }
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==1&&args[0]=="--preview-setup") {
            using(var api=new Api())
            using(var setup=new PairSetupWindow(new Settings(),api,persist:false)) setup.ShowDialog();
            return;
        }
        bool created;
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,InstanceName+"-Show"))
        using(var mutex=new Mutex(true,InstanceName,out created)) {
            if(!created) {
                uint process;
                var window=IntPtr.Zero;
                foreach(string locale in InterfaceText.Supported) {
                    var language=new InterfaceText(locale);
                    window=FindWindow(null,MainTitle(language));
                    if(window==IntPtr.Zero) window=FindWindow(null,SetupTitle(language));
                    if(window!=IntPtr.Zero) break;
                }
                if(window!=IntPtr.Zero) {GetWindowThreadProcessId(window,out process);AllowSetForegroundWindow(process);}
                show.Set();return;
            }
            ShowRequest=show;
            var ui=new InterfaceText("");
            try {
                string recoveredProfile;
                var settings=Settings.Load(out recoveredProfile);
                if(String.IsNullOrEmpty(settings.InterfaceLanguage)&&!File.Exists(Settings.FilePath))
                    settings.InterfaceLanguage=InstalledLanguage();
                DesktopTheme.Current=DesktopTheme.FromId(settings.DesktopAppearance);
                ui=new InterfaceText(settings.InterfaceLanguage);
                if(recoveredProfile!=null)
                    MessageBox.Show(ui.Get("settingsRecovered"),MainTitle(ui),MessageBoxButtons.OK,MessageBoxIcon.Information);
                VoiceCableSetup.TryRecoverInstallationDefaults();
                using(var api=new Api()) {
                    SetupTranslation firstTranslation=null;
                    if(PairSetupWindow.NeedsOnboarding(settings)) {
                        using(var setup=new PairSetupWindow(settings,api)) {
                            if(setup.ShowDialog()!=DialogResult.OK) return;
                            settings=setup.Result;
                            firstTranslation=setup.TrialResult;
                            ui=new InterfaceText(settings.InterfaceLanguage);
                        }
                    }
                    using(var main=new PairWindow(settings,api,show)) {
                        if(firstTranslation!=null) main.RestoreSetupTranslation(firstTranslation);
                        main.Shown+=(s,e)=>main.BeginInvoke((Action)main.ResumeVoiceOutput);
                        Application.Run(main);
                    }
                }
            } catch(SettingsFormatException) {
                if(MessageBox.Show(ui.Get("settingsRecoveryUnavailable"),MainTitle(ui),MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes) {
                    try {Process.Start(new ProcessStartInfo(Settings.Folder){UseShellExecute=true});}
                    catch(System.ComponentModel.Win32Exception) {MessageBox.Show(ui.Get("startupFailed"),MainTitle(ui));}
                }
            } catch(Exception) {
                MessageBox.Show(ui.Get("startupFailed"),MainTitle(ui));
            } finally {
                VoiceCableSetup.TryRecoverInstallationDefaults();
            }
        }
    }
}
public class InputBox : TextBox {
    public bool Composing {get;private set;}
    public event EventHandler CompositionStarted;
    public event EventHandler CompositionEnded;
    public event Action ViewChanged;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    public int FirstLine {get{return (int)SendMessage(Handle,0xce,IntPtr.Zero,IntPtr.Zero);}}
    public int LineCount {get{return (int)SendMessage(Handle,0xba,IntPtr.Zero,IntPtr.Zero);}}
    public int PageLines {get{return Math.Max(1,ClientSize.Height/Math.Max(1,Font.Height));}}
    public void ScrollToLine(int line) {
        int target=Math.Max(0,Math.Min(LineCount-PageLines,line));
        SendMessage(Handle,0xb6,IntPtr.Zero,new IntPtr(target-FirstLine));
    }
    int wheel;
    int lastFirst=-1,lastLines,lastPage,lastSelection,lastLength;
    void NotifyViewChange() {
        if(ViewChanged==null||!IsHandleCreated||Disposing||IsDisposed)return;
        // A composited editor repaints its siblings too. Do not trigger another paint
        // from that pass unless the native viewport or the selection actually moved.
        int first=FirstLine,lines=LineCount,page=PageLines,start=SelectionStart,length=SelectionLength;
        if(first==lastFirst&&lines==lastLines&&page==lastPage&&start==lastSelection&&length==lastLength)return;
        lastFirst=first;lastLines=lines;lastPage=page;lastSelection=start;lastLength=length;
        ViewChanged();
    }
    public void ScrollWheel(int delta) {
        wheel+=delta;
        int steps=wheel/SystemInformation.MouseWheelScrollDelta;
        wheel%=SystemInformation.MouseWheelScrollDelta;
        int lines=SystemInformation.MouseWheelScrollLines;
        ScrollToLine(FirstLine-steps*(lines<0?PageLines:lines));
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x10d) {
            Composing=true;
            if(CompositionStarted!=null) CompositionStarted(this,EventArgs.Empty);
        }
        if(m.Msg==0x20a&&ViewChanged!=null) {ScrollWheel((short)(m.WParam.ToInt64()>>16));return;}
        base.WndProc(ref m);
        if(m.Msg==0x10e) {
            Composing=false;
            if(CompositionEnded!=null) CompositionEnded(this,EventArgs.Empty);
        }
        if(m.Msg==0xf||m.Msg==0xb6||m.Msg==0x115||m.Msg==0x5||m.Msg==0x100||m.Msg==0xc||m.Msg==0xb1) NotifyViewChange();
    }
}
sealed class PremiseBox : TextBox {
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        bool paint=m.Msg==0xf, print=m.Msg==0x318||m.Msg==0x317;
        if((!paint&&!print)||TextLength!=0||Focused||!IsHandleCreated)return;
        using(var g=print&&m.WParam!=IntPtr.Zero?Graphics.FromHdc(m.WParam):Graphics.FromHwnd(Handle))
            TextRenderer.DrawText(g,"以此为前提",Font,ClientRectangle,Style.Muted,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
}
// The native edit control keeps selection, wrapping and IME behavior. This
// separate thumb reads and scrolls its real display lines, including soft wraps.
sealed class TextScrollRail : ThemeScrollRail {
    readonly InputBox editor;
    public TextScrollRail(InputBox editor) : base("垂直滚动条",()=>editor.FirstLine,
        ()=>Math.Max(0,editor.LineCount-editor.PageLines),()=>editor.PageLines,editor.ScrollToLine,editor.ScrollWheel) {
        this.editor=editor;BackColor=Style.Panel;
        editor.ViewChanged+=RefreshRail;
    }
    void RefreshRail() {if(!IsDisposed) Invalidate();}
    protected override void Dispose(bool disposing) {
        if(disposing) editor.ViewChanged-=RefreshRail;
        base.Dispose(disposing);
    }
}
public static class Style {
    public static Color Background { get { return DesktopTheme.Current.Background; } }
    public static Color Panel { get { return DesktopTheme.Current.Panel; } }
    public static Color Text { get { return DesktopTheme.Current.Text; } }
    public static Color Muted { get { return DesktopTheme.Current.Muted; } }
    public static Color Accent { get { return DesktopTheme.Current.Accent; } }
    public static Button Button(string text, Action click) {
        var b=new MotionButton {Text=text, AutoSize=false, Width=160, Height=48, FlatStyle=FlatStyle.Flat, BackColor=DesktopTheme.Current.Button, ForeColor=Text, Margin=new Padding(4), Cursor=Cursors.Hand};
        b.FlatAppearance.BorderColor=DesktopTheme.Current.Border; b.Click+=(s,e)=>click(); return b;
    }
    public static TextBox Box(bool readOnly, float size) {
        return new InputBox { Multiline=true, WordWrap=true, ReadOnly=readOnly, Dock=DockStyle.Fill, Font=new Font("Microsoft YaHei UI",size), BackColor=Panel, ForeColor=Text, BorderStyle=BorderStyle.None, ScrollBars=ScrollBars.None, MaxLength=Int32.MaxValue, Margin=new Padding(10), AcceptsReturn=true };
    }
    public static Control Scrollable(TextBox box) {
        var group=new Panel {Dock=DockStyle.Fill,Margin=box.Margin,BackColor=Panel};
        group.Controls.Add(box);
        group.Controls.Add(new TextScrollRail((InputBox)box));
        return group;
    }
    public static Label Label(string text, float size, Color color) { return new ThemeLabel { Text=text, AutoSize=true, ForeColor=color, Font=new Font("Microsoft YaHei UI",size), Margin=new Padding(4,6,4,6) }; }
}
public class MainWindow : Form {
    [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    delegate IntPtr KeyboardProc(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int kind,KeyboardProc callback,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
    [DllImport("kernel32.dll",CharSet=CharSet.Auto)] static extern IntPtr GetModuleHandle(string name);
    KeyboardProc keyboardProc;IntPtr keyboardHook;bool printDown;
    readonly CaptureGate captureGate=new CaptureGate();bool captureHidden;
    int screenshotLaunchRevision=-1;
    CancellationTokenSource clipboardRead;
    Func<CancellationToken,Task<Screenshot.ClipboardImage>> readScreenshot=Screenshot.ReadClipboardAsync;
    Settings settings; readonly Api api; readonly Action<string> writeClipboard; Recorder recorder; CancellationTokenSource operation;
    readonly TextBox source=Style.Box(false,16), japanese=Style.Box(false,22), romaji=Style.Box(false,19);
    SpeechButton speakJapanese;
    readonly JapaneseSpeech japaneseSpeech=new JapaneseSpeech();
    readonly ToolTip speechHint=new ToolTip();
    CancellationTokenSource speechPlayback;
    readonly TextBox conditions=Style.Box(false,12);
    readonly TextBox premise=new PremiseBox();
    readonly System.Windows.Forms.Timer premiseSave=new System.Windows.Forms.Timer {Interval=450};
    bool premiseDirty;
    Button addCondition,conditionDetails;
    CancellationTokenSource preparingConditions;
    readonly Label status=Style.Label("就绪",13,Style.Text), timing=Style.Label("每句独立翻译 · 不自动发送到 VRChat",10,Style.Muted);
    Button record, translate, copyZh, copyJa, copyRo, cancel, configure, screenshot, clear;
    CheckBox autoCopy; RadioButton autoJa,autoRo;
    TableLayoutPanel actions;
    byte[] lastWave; bool busy, closing, modal,writingFields; readonly bool testMode;
    int revision; TextBox pendingEditor; readonly System.Windows.Forms.Timer debounce=new System.Windows.Forms.Timer {Interval=1000};
    string lastSource=""; Stopwatch recordClock; readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer {Interval=100};
    readonly List<int> registered=new List<int>();
    public MainWindow() : this(null,false) { }
    public MainWindow(Settings overrideSettings, bool forTest) : this(overrideSettings,forTest,null) { }
    public MainWindow(Settings overrideSettings, bool forTest,Api injectedApi) : this(overrideSettings,forTest,injectedApi,null) { }
    public MainWindow(Settings overrideSettings, bool forTest,Api injectedApi,Action<string> clipboardWriter) {
        testMode=forTest;
        api=injectedApi??new Api();
        writeClipboard=clipboardWriter??(text=>Clipboard.SetText(text,TextDataFormat.UnicodeText));
        settings=overrideSettings ?? Settings.Load();
        if(!settings.Translation.IsConfigured) status.Text="首次使用，请点「快速开始」配置。";
        Text=Program.MainTitle(new InterfaceText("zh-Hans")); Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); ClientSize=new Size(1000,930); MinimumSize=new Size(860,830); StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Microsoft YaHei UI",12); BackColor=Style.Background; ForeColor=Style.Text; AutoScaleMode=AutoScaleMode.Dpi;
        var root=new TableLayoutPanel {Dock=DockStyle.Fill, ColumnCount=1,RowCount=6,Padding=new Padding(22)};
        root.RowStyles.Add(new RowStyle(SizeType.Percent,30)); root.RowStyles.Add(new RowStyle(SizeType.Percent,35)); root.RowStyles.Add(new RowStyle(SizeType.Percent,35));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,78)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,98)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,94));
        Controls.Add(root);
        root.Controls.Add(ResultPanel("原文",source,"翻译",out translate),0,0);
        translate.Click+=(s,e)=>StartTranslation(false);
        root.Controls.Add(ResultPanel("日文",japanese,"复制日文",out copyJa),0,1);
        root.Controls.Add(ResultPanel("罗马字",romaji,"复制罗马字",out copyRo),0,2);
        copyJa.Click+=(s,e)=>Copy(japanese); copyRo.Click+=(s,e)=>Copy(romaji);
        actions=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0,7,0,3)};
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,0));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
        record=Style.Button("开始录音    Ctrl + Alt + S",ToggleRecording);record.Dock=DockStyle.Fill;record.BackColor=Style.Accent;record.Font=new Font(Font.FontFamily,16,FontStyle.Bold);
        cancel=Style.Button("取消",Cancel);cancel.Dock=DockStyle.Fill;
        actions.Controls.Add(record,0,0);actions.Controls.Add(cancel,1,0);root.Controls.Add(actions,0,3);
        screenshot=Style.Button("截图翻译 · F8",()=>BeginScreenshot(true,Screenshot.GetClipboardSequenceNumber()));screenshot.Dock=DockStyle.Fill;actions.Controls.Add(screenshot,2,0);
        var preferencesPanel=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=2,BackColor=Style.Panel,Margin=new Padding(4,4,4,5),Padding=new Padding(8,0,8,4)};
        preferencesPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        preferencesPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
        preferencesPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160));
        preferencesPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
        preferencesPanel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var preferencesLabel=Style.Label("条件添加",11,Style.Muted);
        preferencesLabel.Anchor=AnchorStyles.Left;
        preferencesPanel.Controls.Add(preferencesLabel,0,0);
        preferencesPanel.SetColumnSpan(preferencesLabel,3);
        conditions.AccessibleName="翻译条件";
        conditions.Margin=new Padding(4,1,4,3);
        conditions.MaxLength=8000;
        conditions.KeyDown+=(s,e)=> {
            if(e.KeyCode==Keys.Enter&&!e.Shift&&!((InputBox)conditions).Composing) {
                e.SuppressKeyPress=true;AddConditions();
            }
        };
        addCondition=Style.Button("添加",AddConditions);
        conditionDetails=Style.Button("",OpenConditions);
        addCondition.Dock=conditionDetails.Dock=DockStyle.Fill;
        preferencesPanel.Controls.Add(Style.Scrollable(conditions),0,1);
        preferencesPanel.Controls.Add(addCondition,1,1);
        preferencesPanel.Controls.Add(conditionDetails,2,1);
        UpdateConditionCount();
        root.Controls.Add(preferencesPanel,0,4);
        var footer=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=2,ColumnCount=2};
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,310));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent,55));footer.RowStyles.Add(new RowStyle(SizeType.Percent,45));
        status.AutoSize=false;status.Dock=DockStyle.Fill;status.Margin=new Padding(4,2,4,2);
        timing.AutoSize=false;timing.Dock=DockStyle.Fill;timing.Margin=new Padding(4,2,4,2);
        footer.Controls.Add(status,0,0); footer.Controls.Add(timing,0,1); root.Controls.Add(footer,0,5);
        var automatic=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=new Padding(4,0,4,0)};
        automatic.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));automatic.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        automatic.RowStyles.Add(new RowStyle(SizeType.Percent,50));automatic.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        autoCopy=new ThemeSwitch {Text="自动复制",Dock=DockStyle.Fill,Checked=settings.AutoCopy,Margin=new Padding(2)};
        autoJa=new RadioButton {Text="日文",Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Checked=settings.AutoCopyTarget!="romaji",Margin=new Padding(2)};
        autoRo=new RadioButton {Text="罗马文",Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Checked=settings.AutoCopyTarget=="romaji",Margin=new Padding(2)};
        automatic.Controls.Add(autoCopy,0,0);automatic.SetColumnSpan(autoCopy,2);automatic.Controls.Add(autoJa,0,1);automatic.Controls.Add(autoRo,1,1);
        footer.Controls.Add(automatic,1,0);footer.SetRowSpan(automatic,2);
        autoCopy.CheckedChanged+=(s,e)=>SaveAutoCopy();autoJa.CheckedChanged+=(s,e)=>{if(autoJa.Checked) SaveAutoCopy();};autoRo.CheckedChanged+=(s,e)=>{if(autoRo.Checked) SaveAutoCopy();};UpdateAutoCopy();
        source.TextChanged+=(s,e)=>Edited(source);
        japanese.TextChanged+=(s,e)=>{StopJapaneseSpeech();Edited(japanese);};
        romaji.TextChanged+=(s,e)=>Edited(romaji);
        debounce.Tick+=(s,e)=> {
            var editor=pendingEditor;if(editor==null){debounce.Stop();return;}
            if(((InputBox)editor).Composing) return;
            debounce.Stop();pendingEditor=null;RunConversion(editor,false);
        };
        foreach(var editor in new[]{source,japanese,romaji}) editor.KeyDown+=(s,e)=> {
            if(e.Control&&e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;RunConversion((TextBox)s,false);}
        };
        UpdateControls();
        tick.Tick+=(s,e)=> {
            if(!testMode&&Program.ShowRequest!=null&&Program.ShowRequest.WaitOne(0)) ReopenWindow();
            if(captureHidden&&!captureGate.Armed&&clipboardRead==null) RestoreCaptureWindow();
            PollScreenshot();
            if(recorder==null) return;
            status.Text="录音中  " + Math.Min(recordClock.Elapsed.TotalSeconds,Recorder.MaxDurationSeconds).ToString("0.0") + " / 60 秒 · 到时自动结束";
            if(Recorder.ShouldFinish(recordClock.Elapsed.TotalSeconds,recorder.Finished)) ToggleRecording();
        }; tick.Start();
        Shown+=(s,e)=> { if(premise.Focused) translate.Focus();if(!testMode) RegisterKeys(); };
        FormClosing+=(s,e)=> { closing=true;StopJapaneseSpeech();speechHint.Dispose();SavePremise();premiseSave.Dispose(); if(preparingConditions!=null) preparingConditions.Cancel(); Cancel(); tick.Stop();debounce.Stop(); foreach(int id in registered) UnregisterHotKey(Handle,id); if(keyboardHook!=IntPtr.Zero) {UnhookWindowsHookEx(keyboardHook);keyboardHook=IntPtr.Zero;} api.Dispose(); };
    }
    Control SourceHeader(Label label) {
        var header=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        label.Dock=DockStyle.None;label.Anchor=AnchorStyles.Left;header.Controls.Add(label,0,0);
        var field=new Panel {Anchor=AnchorStyles.Left|AnchorStyles.Right,BackColor=Style.Background,Height=40,Margin=new Padding(6,0,8,0),Padding=new Padding(8,7,8,5)};
        premise.BorderStyle=BorderStyle.None;premise.Dock=DockStyle.Fill;premise.Font=Font;
        premise.ForeColor=Style.Text;premise.BackColor=field.BackColor;premise.AccessibleName="以此为前提";
        premise.Text=settings.Premise??"";
        field.Controls.Add(premise);
        field.Click+=(s,e)=>premise.Focus();
        premise.Leave+=(s,e)=>SavePremise();
        premise.TextChanged+=(s,e)=> {
            settings.Premise=premise.Text;premiseDirty=true;
            premiseSave.Stop();premiseSave.Start();
        };
        premiseSave.Tick+=(s,e)=>SavePremise();
        header.Controls.Add(field,1,0);return header;
    }
    void SavePremise() {
        if(!premiseDirty) return;
        premiseSave.Stop();
        try {settings.Save();premiseDirty=false;}
        catch {status.Text="前提已生效，但未能保存到下次启动。";}
    }
    Control ResultPanel(string title,TextBox box,string buttonText,out Button button) {
        var panel=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=box==source?5:box==japanese?3:2,RowCount=2,BackColor=Style.Panel,Margin=new Padding(4,5,4,5),Padding=new Padding(10,3,10,8)};
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        if(box==japanese) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,62));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,box==source?120:220));
        if(box==source){panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,180));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));}
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,72)); panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var label=Style.Label(title,12,Style.Muted);label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleLeft;panel.Controls.Add(box==source?SourceHeader(label):label,0,0); button=null;
        if(buttonText!=null) {button=Style.Button(buttonText,()=>{});button.Dock=DockStyle.Fill;button.Font=new Font(Font.FontFamily,box==source?12:16,FontStyle.Bold);button.BackColor=Color.FromArgb(42,66,83);panel.Controls.Add(button,box==japanese?2:1,0);}
        if(box==japanese) {
            speakJapanese=new SpeechButton {Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=Style.Panel,
                Margin=new Padding(4,10,4,10),Cursor=Cursors.Hand,AccessibleName="朗读日文"};
            speakJapanese.FlatAppearance.BorderColor=Color.FromArgb(65,84,105);
            speakJapanese.Click+=(s,e)=>ToggleJapaneseSpeech();
            speechHint.SetToolTip(speakJapanese,"朗读日文");
            panel.Controls.Add(speakJapanese,1,0);
        }
        if(box==source) {
            copyZh=Style.Button("复制原文",()=>Copy(source));copyZh.Dock=DockStyle.Fill;copyZh.Font=new Font(Font.FontFamily,15,FontStyle.Bold);copyZh.BackColor=Color.FromArgb(42,66,83);panel.Controls.Add(copyZh,2,0);
            clear=Style.Button("清除",ClearAll);clear.Dock=DockStyle.Fill;panel.Controls.Add(clear,3,0);
            configure=Style.Button(settings.Translation.IsConfigured?"设置":"快速开始",OpenSettings);configure.Dock=DockStyle.Fill;panel.Controls.Add(configure,4,0);
        }
        Control editor=Style.Scrollable(box);panel.Controls.Add(editor,0,1);panel.SetColumnSpan(editor,panel.ColumnCount);return panel;
    }
    void StopJapaneseSpeech() {
        if(speechPlayback!=null) speechPlayback.Cancel();
    }
    async void ToggleJapaneseSpeech() {
        if(speechPlayback!=null) {StopJapaneseSpeech();return;}
        if(busy||recorder!=null||String.IsNullOrWhiteSpace(japanese.Text)) return;
        var playback=new CancellationTokenSource();
        speechPlayback=playback;
        speakJapanese.Playing=true;
        speakJapanese.AccessibleName="停止朗读";
        speechHint.SetToolTip(speakJapanese,"停止朗读");
        try {
            await japaneseSpeech.PlayAsync(api,settings,japanese.Text,playback.Token);
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            if(!closing&&!playback.IsCancellationRequested) {
                status.Text=ex is HttpRequestException?"无法连接朗读接口，请检查地址和网络后重试。":ex.Message;
            }
        } finally {
            speechPlayback=null;
            playback.Dispose();
            if(!closing) {
                speakJapanese.Playing=false;
                speakJapanese.AccessibleName="朗读日文";
                speechHint.SetToolTip(speakJapanese,"朗读日文");
                UpdateControls();
            }
        }
    }
    void UpdateAutoCopy() {
        autoCopy.Text=autoCopy.Checked?"自动复制 · 开":"自动复制 · 关";
        autoCopy.BackColor=autoCopy.Checked?Style.Accent:Style.Panel;
        autoCopy.FlatAppearance.CheckedBackColor=Style.Accent;autoCopy.FlatAppearance.BorderColor=Color.FromArgb(65,84,105);
        autoJa.ForeColor=autoRo.ForeColor=autoCopy.Checked?Style.Text:Style.Muted;
        autoJa.FlatAppearance.CheckedBackColor=autoRo.FlatAppearance.CheckedBackColor=Color.FromArgb(42,66,83);
        autoJa.FlatAppearance.BorderColor=autoRo.FlatAppearance.BorderColor=Color.FromArgb(65,84,105);
        autoJa.BackColor=autoJa.Checked?Color.FromArgb(42,66,83):Style.Panel;autoRo.BackColor=autoRo.Checked?Color.FromArgb(42,66,83):Style.Panel;
    }
    void SaveAutoCopy() {
        settings.AutoCopy=autoCopy.Checked;settings.AutoCopyTarget=autoRo.Checked?"romaji":"japanese";UpdateAutoCopy();
        try {settings.Save();}catch {status.Text="自动复制选择已生效，但未能保存到下次启动。";}
    }
    void UpdateConditionCount() {
        conditionDetails.Text="条件详情（"+ConditionList.Ordinary(settings.TranslationConditions).Count+"）";
    }
    void SaveRuleList(bool core,string value) {
        var snapshot=settings.Clone();
        if(core) snapshot.Prompt=value; else snapshot.TranslationConditions=value;
        snapshot.Save();
        settings.Prompt=snapshot.Prompt;
        settings.TranslationConditions=snapshot.TranslationConditions;
        UpdateConditionCount();
    }
    async void AddConditions() {
        if(preparingConditions!=null||String.IsNullOrWhiteSpace(conditions.Text)||closing||modal) return;
        var cts=new CancellationTokenSource();
        preparingConditions=cts;
        conditions.ReadOnly=true;
        addCondition.Text="整理中…";
        UpdateControls();
        try {
            var rules=await api.PrepareConditions(settings.Clone(),conditions.Text,cts.Token);
            if(closing||cts.IsCancellationRequested) return;
            var all=ConditionList.Ordinary(settings.TranslationConditions);
            all.AddRange(rules);
            SaveRuleList(false,String.Join(Environment.NewLine,all));
            conditions.Clear();
            status.Text="已添加 "+rules.Count+" 条普通条件";
        } catch(Exception ex) {if(!closing) status.Text="条件未添加："+ex.Message;}
        finally {
            preparingConditions=null;cts.Dispose();
            if(!closing) {conditions.ReadOnly=false;addCondition.Text="添加";UpdateControls();}
        }
    }
    void OpenConditions() {
        if(modal||busy||recorder!=null||preparingConditions!=null) return;
        StopPending();modal=true;
        try {
            using(var dialog=new RuleListWindow(settings,false,SaveRuleList)) dialog.ShowDialog(this);
        } finally {modal=false;UpdateControls();}
    }
    void ApplyTranslation(string input,Translation translation) {
        lastSource=input;writingFields=true;
        try{japanese.Text=translation.japanese;romaji.Text=translation.romaji;}finally{writingFields=false;}
        status.Text="";
        if(settings.AutoCopy) {
            try {writeClipboard(settings.AutoCopyTarget=="romaji"?translation.romaji:translation.japanese);}
            catch(ExternalException) {status.Text="自动复制失败，请点击复制按钮。";}
        }
    }
    void StopPending() {
        var reader=clipboardRead;clipboardRead=null;if(reader!=null) reader.Cancel();
        captureGate.Cancel();RestoreCaptureWindow();
        revision++;debounce.Stop();pendingEditor=null;
        var previous=operation;operation=null;busy=false;if(previous!=null) previous.Cancel();
    }
    void Edited(TextBox editor) {
        if(writingFields||closing) return;
        StopPending();writingFields=true;
        try {
            if(editor!=source) source.Clear();
            if(editor!=japanese) japanese.Clear();
            if(editor!=romaji) romaji.Clear();
        }finally{writingFields=false;}
        timing.Text="";status.Text="";
        if(editor!=source&&!String.IsNullOrWhiteSpace(editor.Text)) {
            pendingEditor=editor;debounce.Start();status.Text=editor==japanese?"等待更新中文与罗马字…":"等待更新中文与日文…";
        }
        UpdateControls();
    }
    void RegisterKeys() {
        if(RegisterHotKey(Handle,101,0x4003,(uint)Keys.S)) registered.Add(101);
        keyboardProc=KeyboardShortcut;keyboardHook=SetWindowsHookEx(13,keyboardProc,GetModuleHandle(null),0);
        if(!registered.Contains(101)) status.Text="Ctrl + Alt + S 已被占用，可点击录音按钮。";
        RegisterScreenshotKey();
    }
    void RegisterScreenshotKey() {
        if(testMode) return;
        if(registered.Remove(102)) UnregisterHotKey(Handle,102);
        if(settings.ScreenshotEnabled) {
            if(RegisterHotKey(Handle,102,0x4000,(uint)Keys.F8)) registered.Add(102);
            else status.Text="F8 已被占用，可使用截图按钮。";
        }
    }
    IntPtr KeyboardShortcut(int code,IntPtr message,IntPtr data) {
        if(code>=0) {
            int key=Marshal.ReadInt32(data),kind=message.ToInt32();bool down=kind==0x100||kind==0x104,up=kind==0x101||kind==0x105;
            if(key==(int)Keys.PrintScreen) {
                if(up) printDown=false;
                if(down&&!printDown){printDown=true;if(settings.ScreenshotEnabled&&settings.WatchPrintScreen&&GetAsyncKeyState((int)Keys.ControlKey)>=0&&GetAsyncKeyState((int)Keys.Menu)>=0&&GetAsyncKeyState((int)Keys.LWin)>=0&&GetAsyncKeyState((int)Keys.RWin)>=0) PostMessage(Handle,0x8010,IntPtr.Zero,new IntPtr((long)Screenshot.GetClipboardSequenceNumber()));}
            }
            if(key==(int)Keys.Escape&&down&&captureGate.Armed) PostMessage(Handle,0x8011,IntPtr.Zero,IntPtr.Zero);
        }
        return CallNextHookEx(keyboardHook,code,message,data);
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x0312 && !modal) {
            int id=m.WParam.ToInt32();
            if(id==101) ToggleRecording();
            if(id==102) BeginScreenshot(true,Screenshot.GetClipboardSequenceNumber());
        }
        if(m.Msg==0x8010) BeginScreenshot(false,unchecked((uint)m.LParam.ToInt64()));
        if(m.Msg==0x8011&&captureGate.Armed) Cancel();
        base.WndProc(ref m);
    }
    void UpdateControls() {
        bool active=recorder!=null;
        if(active||busy) StopJapaneseSpeech();
        speakJapanese.Enabled=!active&&!busy&&!String.IsNullOrWhiteSpace(japanese.Text);
        record.Enabled=!busy&&!captureGate.Armed; record.Text=active ? "结束录音  Ctrl + Alt + S" : (busy ? "处理中…" : "开始录音  Ctrl + Alt + S");
        record.BackColor=active ? Color.FromArgb(183,84,91) : Style.Accent;
        translate.Enabled=!busy&&!active; source.ReadOnly=japanese.ReadOnly=romaji.ReadOnly=active;
        configure.Enabled=!busy&&!active&&!captureGate.Armed&&preparingConditions==null;
        conditionDetails.Enabled=configure.Enabled;
        addCondition.Enabled=preparingConditions==null&&!modal;
        screenshot.Enabled=settings.ScreenshotEnabled&&!active&&!modal;
        bool cancellable=busy||active||pendingEditor!=null||captureGate.Armed;
        cancel.Visible=cancel.Enabled=cancellable;actions.ColumnStyles[1].Width=cancellable?145:0;
        copyJa.Enabled=!busy&&!active&&japanese.Text.Length>0;
        copyRo.Enabled=!busy&&!active&&romaji.Text.Length>0;
        copyZh.Enabled=!busy&&!active&&!String.IsNullOrWhiteSpace(source.Text);
    }
    void InvalidateResults() { writingFields=true;try{japanese.Clear();romaji.Clear();}finally{writingFields=false;}if(copyJa!=null){copyJa.Enabled=false;copyRo.Enabled=false;} }
    void OpenSettings() {
        if(busy||recorder!=null) return;
        StopPending();UpdateControls();
        modal=true;
        bool changed=false;
        try {
            DialogResult choice;
            using(var quick=new QuickSetupWindow(settings,api)) {
                choice=quick.ShowDialog(this);
                if(quick.Saved) {settings=quick.Result;changed=true;}
            }
            if(choice==DialogResult.Retry) using(var advanced=new SettingsWindow(settings)) {
                if(advanced.ShowDialog(this)==DialogResult.OK) {settings=advanced.Result;changed=true;}
            }
            if(changed) {
                InvalidateResults();
                configure.Text=settings.Translation.IsConfigured?"设置":"快速开始";
                status.Text="设置已保存";RegisterScreenshotKey();
            }
        } finally {modal=false;UpdateControls();}
    }
    void Copy(TextBox box) {
        if(busy||recorder!=null||String.IsNullOrWhiteSpace(box.Text)) return;
        try { writeClipboard(box.Text); status.Text=(box==source?"原文":box==japanese ? "日文" : "罗马字")+"已复制"; }
        catch(ExternalException) {status.Text="剪贴板正在被其他程序使用，请再点一次复制。";}
    }
    void ToggleRecording() {
        if(busy || modal || captureGate.Armed) return;
        if(recorder==null) {
            if(!settings.Translation.IsConfigured||!settings.Recognition.IsConfigured) {status.Text="请先在设置中配置文字翻译和语音识别接口。";return;}
            InputDevice d;
            try {var list=Recorder.Devices();d=list.FirstOrDefault(x=>x.Id==settings.DeviceId&&x.Name==settings.DeviceName) ?? list.FirstOrDefault(x=>x.Name==settings.DeviceName);} catch(Exception ex) {status.Text=ex.Message;return;}
            if(d==null||d.Id<0) {status.Text="请打开设置 → 麦克风，重新选择头显麦克风。";return;}
            var newRecorder=new Recorder();
            try {
                newRecorder.Start(d.Id); recorder=newRecorder; recordClock=Stopwatch.StartNew();
                StopPending();InvalidateResults();lastWave=null;writingFields=true;try{source.Clear();}finally{writingFields=false;}timing.Text="";
                status.Text="录音中：再按快捷键结束，最长 60 秒。";
                UpdateControls();
            } catch(Exception ex) {newRecorder.Dispose();status.Text=ex.Message;}
            return;
        }
        var old=recorder; recorder=null;
        try {
            byte[] wave=old.Stop();
            if(wave.Length<44+12000) status.Text="录音太短，请至少说一句短句。";
            else if(old.Peak<0.0001) status.Text="没有检测到有效声音，请检查麦克风后重录。";
            else {lastWave=wave; StartTranslation(true);}
        } catch(Exception ex) {status.Text=ex.Message;}
        finally {old.Dispose();UpdateControls();}
    }
    void StartTranslation(bool withAudio) {RunConversion(source,withAudio);}
    async void RunConversion(TextBox editor,bool withAudio) {
        if(recorder!=null||modal||closing) return;
        StopPending();UpdateControls();
        if(!settings.Translation.IsConfigured) {status.Text="请先在设置中配置文字翻译接口。";return;}
        if(withAudio&&!settings.Recognition.IsConfigured) {status.Text="请先在设置中配置语音识别接口。";return;}
        if(withAudio && lastWave==null) return;
        if(!withAudio && String.IsNullOrWhiteSpace(editor.Text)) {status.Text="请输入原文，或录制一句话。";UpdateControls();return;}
        busy=true;
        writingFields=true;try{if(editor!=source) source.Clear();if(editor!=japanese) japanese.Clear();if(editor!=romaji) romaji.Clear();}finally{writingFields=false;}
        UpdateControls();
        var snapshot=settings.Clone(); string input=editor.Text; byte[] wave=lastWave;
        string mode=editor==japanese?"japanese":editor==romaji?"romaji":"auto";
        int requestRevision=revision;
        operation=new CancellationTokenSource(); var cts=operation; var timer=Stopwatch.StartNew(); double asr=0; string service="文字翻译";
        try {
            if(withAudio) {
                service="语音识别";status.Text="正在识别语音…"; timing.Text="";
                input=await api.Transcribe(snapshot,wave,cts.Token);
                cts.Token.ThrowIfCancellationRequested(); asr=timer.Elapsed.TotalSeconds;
                if(closing||requestRevision!=revision) return;writingFields=true;try{source.Text=input;}finally{writingFields=false;}
            }
            service="文字翻译";status.Text=mode=="japanese"?"正在生成中文与罗马字…":mode=="romaji"?"正在生成中文与日文…":"正在处理原文…";
            var translation=await api.Translate(snapshot,input,mode,cts.Token);
            cts.Token.ThrowIfCancellationRequested(); if(closing||requestRevision!=revision) return;
            if(editor==japanese) translation.japanese=input;
            if(editor==romaji) translation.romaji=input;
            if(editor!=source) {writingFields=true;try{source.Text=translation.chinese;}finally{writingFields=false;}}
            ApplyTranslation(input,translation);
            timing.Text=(withAudio ? "识别 "+asr.ToString("0.0")+" 秒  ·  " : "")+"处理 "+(timer.Elapsed.TotalSeconds-asr).ToString("0.0")+" 秒";
        } catch(OperationCanceledException) {
            if(!closing&&requestRevision==revision) status.Text=cts.IsCancellationRequested ? "已取消" : "请求超时，可在输入栏按 Ctrl+Enter 重试。";
        } catch(HttpRequestException) {if(!closing&&requestRevision==revision) status.Text="无法连接"+service+"，可在输入栏按 Ctrl+Enter 重试。";}
        catch(Exception ex) {if(!closing&&requestRevision==revision) status.Text=ex.Message;}
        finally { if(operation==cts) {operation=null;busy=false;if(!closing) UpdateControls();}cts.Dispose(); }
    }
    void RestoreCaptureWindow() {
        if(!captureHidden||closing) return;
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        Show();captureHidden=false;
    }
    void ReopenWindow() {
        if(closing) return;
        if(captureGate.Armed||clipboardRead!=null) {StopPending();status.Text="已返回窗口，可重新截图。";UpdateControls();}
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        Show();captureHidden=false;Activate();
        foreach(var owned in OwnedForms) if(owned.Visible) {owned.Activate();break;}
    }
    async void BeginScreenshot(bool launch,uint clipboardSequence) {
        if(closing||modal||recorder!=null||!settings.ScreenshotEnabled) return;
        if(!settings.Translation.IsConfigured||!settings.Ocr.IsConfigured) {status.Text="请先在设置中配置文字翻译和截图识字接口。";return;}
        StopPending();captureGate.Arm(clipboardSequence,DateTime.UtcNow);int expected=revision;
        status.Text="请框选文字 · Esc 取消";timing.Text="";UpdateControls();
        if(!launch||testMode) return;
        screenshotLaunchRevision=expected;
        try {
            captureHidden=Visible; if(captureHidden) Hide();
            await Task.Delay(250);
            var released=Stopwatch.StartNew();
            while(GetAsyncKeyState((int)Keys.F8)<0||GetAsyncKeyState((int)Keys.ControlKey)<0||GetAsyncKeyState((int)Keys.Menu)<0||GetAsyncKeyState((int)Keys.ShiftKey)<0) {
                if(closing||expected!=revision||!captureGate.Armed) return;
                if(released.ElapsedMilliseconds>2000) throw new Exception("请松开按键后，再按 F8 截图。");
                await Task.Delay(30);
            }
            if(closing||expected!=revision||!captureGate.Armed) return;
            captureGate.Arm(Screenshot.GetClipboardSequenceNumber(),DateTime.UtcNow);
            Screenshot.OpenWindowsSnip();
        } catch(Exception ex) {if(!closing&&expected==revision){captureGate.Cancel();RestoreCaptureWindow();status.Text=ex.Message;UpdateControls();}}
        finally {if(screenshotLaunchRevision==expected) screenshotLaunchRevision=-1;}
    }
    async void PollScreenshot() {
        if(!captureGate.Armed||closing) return;
        if(captureGate.Expired(DateTime.UtcNow)) {captureGate.Cancel();RestoreCaptureWindow();status.Text="未收到新截图，请按 F8 重新框选。";UpdateControls();return;}
        if(clipboardRead!=null||screenshotLaunchRevision==revision) return;
        uint sequence=Screenshot.GetClipboardSequenceNumber();if(!captureGate.IsNew(sequence)) return;
        if(!Screenshot.ImageAvailable()) return;
        var reader=new CancellationTokenSource();clipboardRead=reader;int expected=revision;
        try {
            RestoreCaptureWindow();status.Text="正在读取截图…";
            var result=await readScreenshot(reader.Token);
            if(closing||expected!=revision||reader.IsCancellationRequested) return;
            if(result==null||Screenshot.GetClipboardSequenceNumber()!=result.Sequence) return;
            if(!captureGate.Accept(result.Sequence,true,DateTime.UtcNow)) return;
            clipboardRead=null;ProcessScreenshot(result.Png);
        } catch(OperationCanceledException) { }
        catch(Exception ex) {if(!closing&&expected==revision){captureGate.Cancel();RestoreCaptureWindow();status.Text=ex.Message;UpdateControls();}}
        finally {if(clipboardRead==reader) clipboardRead=null;reader.Dispose();if(!closing&&expected==revision&&!captureGate.Armed) RestoreCaptureWindow();}
    }
    async void ProcessScreenshot(byte[] png) {
        if(closing||modal||recorder!=null) return;
        StopPending();busy=true;UpdateControls();var snapshot=settings.Clone();
        int expected=revision;operation=new CancellationTokenSource();var cts=operation;var watch=Stopwatch.StartNew();
        string service="截图识字";
        try {
            status.Text="正在识别截图文字…";timing.Text="";
            string extracted=await api.RecognizeImage(snapshot,png,cts.Token);
            cts.Token.ThrowIfCancellationRequested();if(closing||expected!=revision) return;
            double ocrSeconds=watch.Elapsed.TotalSeconds;service="文字翻译";status.Text="正在翻译截图文字…";
            var result=await api.TranslateCapture(snapshot,extracted,cts.Token);
            cts.Token.ThrowIfCancellationRequested();if(closing||expected!=revision) return;
            writingFields=true;try{source.Text=result.chinese;}finally{writingFields=false;}
            ApplyTranslation(result.source_text,result);
            timing.Text="识字 "+ocrSeconds.ToString("0.0")+" 秒 · 翻译 "+(watch.Elapsed.TotalSeconds-ocrSeconds).ToString("0.0")+" 秒";
        } catch(OperationCanceledException) {if(!closing&&expected==revision) status.Text=cts.IsCancellationRequested?"已取消":"截图处理超时，请重新框选。";}
        catch(HttpRequestException) {if(!closing&&expected==revision) status.Text="无法连接"+service+"，请稍后重新截图。";}
        catch(Exception ex) {if(!closing&&expected==revision) status.Text=ex.Message;}
        finally {if(operation==cts){operation=null;busy=false;if(!closing) UpdateControls();}cts.Dispose();}
    }
    void ClearAll() {
        Cancel();
        writingFields=true;
        try {source.Clear();japanese.Clear();romaji.Clear();}
        finally {writingFields=false;}
        lastSource="";lastWave=null;
        if(recordClock!=null) recordClock.Stop();
        timing.Text="";status.Text="已清除";UpdateControls();
    }
    void Cancel() {
        StopPending();if(!closing){status.Text="已取消";UpdateControls();}
        if(recorder!=null) {var old=recorder;recorder=null;old.Dispose();status.Text="录音已取消，未上传。";UpdateControls();}
    }
}
public sealed class RuleListWindow : Form {
    readonly Settings settings;
    readonly bool core;
    readonly Action<bool,string> saveRules;
    readonly DataGridView list=new DataGridView();
    readonly List<string> original;
    readonly Label empty=Style.Label("",13,Style.Muted);
    public RuleListWindow(Settings settings,bool core,Action<bool,string> saveRules) {
        this.settings=settings;this.core=core;this.saveRules=saveRules;
        original=core?ConditionList.Core(settings.Prompt):ConditionList.Ordinary(settings.TranslationConditions);
        Text=core?"VRC翻译 · 核心条件":"VRC翻译 · 普通条件";
        StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(800,600);MinimumSize=new Size(580,410);
        Font=new Font("Microsoft YaHei UI",12);BackColor=Style.Background;ForeColor=Style.Text;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16),RowCount=3,ColumnCount=1};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,62));Controls.Add(layout);
        var heading=Style.Label(core?"核心条件 · 翻译提示词":"普通条件",18,Style.Text);
        var titleRow=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=1,ColumnCount=2,Margin=Padding.Empty};
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.Anchor=AnchorStyles.Left;titleRow.Controls.Add(heading,0,0);
        if(!core) {
            var openCore=Style.Button("核心条件",()=>{using(var next=new RuleListWindow(settings,true,saveRules)) next.ShowDialog(this);});
            openCore.Size=new Size(110,38);openCore.Anchor=AnchorStyles.Right;openCore.Font=new Font(Font.FontFamily,11);
            titleRow.Controls.Add(openCore,1,0);
        }
        layout.Controls.Add(titleRow,0,0);
        var panel=new Panel {Dock=DockStyle.Fill,BackColor=Style.Panel};layout.Controls.Add(panel,0,1);
        list.Dock=DockStyle.Fill;list.BackgroundColor=Style.Panel;list.BorderStyle=BorderStyle.None;
        list.ColumnHeadersVisible=false;list.RowHeadersVisible=false;list.AllowUserToAddRows=false;
        list.AllowUserToDeleteRows=false;list.AllowUserToResizeRows=false;
        list.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
        list.RowTemplate.MinimumHeight=52;list.GridColor=Style.Background;
        list.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        list.DefaultCellStyle=new DataGridViewCellStyle {Font=Font,BackColor=Style.Panel,ForeColor=Style.Text,
            SelectionBackColor=Color.FromArgb(42,66,83),SelectionForeColor=Style.Text,
            WrapMode=DataGridViewTriState.True,Padding=new Padding(5),Alignment=DataGridViewContentAlignment.MiddleLeft};
        list.EditMode=DataGridViewEditMode.EditOnEnter;
        list.Columns.Add(new DataGridViewTextBoxColumn {Name="number",HeaderText="序号",Width=58,ReadOnly=true});
        list.Columns.Add(new DataGridViewTextBoxColumn {Name="rule",HeaderText="条件",ReadOnly=!core,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,MaxInputLength=Int32.MaxValue});
        list.Columns.Add(new DataGridViewButtonColumn {Name="remove",HeaderText="删除",Width=60,Text="×",UseColumnTextForButtonValue=true,FlatStyle=FlatStyle.Flat});
        list.CellContentClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==2) RemoveRule(e.RowIndex);};
        panel.Controls.Add(list);
        empty.Dock=DockStyle.Fill;empty.TextAlign=ContentAlignment.MiddleCenter;
        empty.Text=core?"暂无核心条件，点击「新增一条」开始。":"暂无普通条件，在主界面输入要求并点「添加」。";
        panel.Controls.Add(empty);
        foreach(string rule in original) AddRow(rule);
        RefreshNumbers();
        var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        layout.Controls.Add(footer,0,2);
        if(core) {
            footer.Controls.Add(Style.Button("保存并返回",SaveCore));
            footer.Controls.Add(Style.Button("新增一条",()=>{AddRow("");RefreshNumbers();list.CurrentCell=list.Rows[list.Rows.Count-1].Cells[1];list.BeginEdit(true);}));
        } else {
            footer.Controls.Add(Style.Button("关闭",Close));
        }
    }
    void AddRow(string text) {
        int index=list.Rows.Add("",core?CoreDisplay(text):ConditionList.Display(text));
        list.Rows[index].Tag=text;
        list.Rows[index].Cells[2].ToolTipText="删除这条条件";
    }
    static string CoreDisplay(string text) {
        return System.Text.RegularExpressions.Regex.Replace(text,@"^\d+[.、．)]\s*(?=\S)","");
    }
    void RefreshNumbers() {
        foreach(DataGridViewRow row in list.Rows) row.Cells[0].Value=(row.Index+1).ToString();
        empty.Visible=list.Rows.Count==0;
        if(empty.Visible) empty.BringToFront();
    }
    void RemoveRule(int index) {
        if(!core) {
            var remaining=list.Rows.Cast<DataGridViewRow>().Where(row=>row.Index!=index).Select(row=>(string)row.Tag);
            if(!TrySave(String.Join(Environment.NewLine,remaining))) return;
        }
        list.Rows.RemoveAt(index);RefreshNumbers();
    }
    void SaveCore() {
        if(!list.EndEdit()) return;
        var changed=new List<string>();
        foreach(DataGridViewRow row in list.Rows) {
            string previous=(string)row.Tag;
            string value=Convert.ToString(row.Cells[1].Value).Trim();
            if(value.Length>0) changed.Add(value==CoreDisplay(previous)?previous:value);
        }
        if(changed.SequenceEqual(original)||TrySave(String.Join(Environment.NewLine+Environment.NewLine,changed))) Close();
    }
    bool TrySave(string value) {
        try {saveRules(core,value);return true;}
        catch(Exception ex) {MessageBox.Show(this,"保存失败："+ex.Message,"翻译条件");return false;}
    }
}
public class SettingsWindow : Form {
    public Settings Result;
    readonly EndpointEditor translation,recognition,ocr,speech;
    TextBox prompt;
    ComboBox devices;
    CheckBox screenshotEnabled,watchPrint;
    Label deviceStatus;
    public SettingsWindow(Settings initial) {
        Result=initial.Clone(); Text="VRC翻译 · 设置"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); ClientSize=new Size(900,840); MinimumSize=new Size(870,800); StartPosition=FormStartPosition.CenterParent;
        BackColor=Style.Background; ForeColor=Style.Text; Font=new Font("Microsoft YaHei UI",11); AutoScaleMode=AutoScaleMode.Dpi;
        var tabs=new ThemeTabs();
        translation=new EndpointEditor("文字翻译",Result.Translation,"/v1/chat/completions",false);
        recognition=new EndpointEditor("语音识别",Result.Recognition,"/v1/audio/transcriptions",false);
        ocr=new EndpointEditor("截图识字",Result.Ocr,"/v1/chat/completions",false);
        speech=new EndpointEditor("日文朗读",Result.Speech,"/v1/audio/speech",true);
        var audioTab=new Panel {Text="麦克风"};var promptTab=new Panel {Text="翻译提示词"};
        var captureTab=new Panel {Text="截图选项"};
        tabs.AddPages(translation,recognition,ocr,speech,audioTab,promptTab,captureTab);
        var captureLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(24)};
        foreach(int height in new[]{52,52}) captureLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));captureLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));captureTab.Controls.Add(captureLayout);
        screenshotEnabled=new ThemeSwitch {Text="启用截图翻译（F8 或主界面按钮）",Checked=Result.ScreenshotEnabled,Dock=DockStyle.Fill};captureLayout.Controls.Add(screenshotEnabled,0,0);
        watchPrint=new ThemeSwitch {Text="也自动处理 Print Screen 框选的新截图",Checked=Result.WatchPrintScreen,Dock=DockStyle.Fill};captureLayout.Controls.Add(watchPrint,0,1);
        captureLayout.Controls.Add(Style.Label("只向已配置的截图识字接口提交本次框选的图片。\n识别出的文字会送到文字翻译接口。",11,Style.Muted),0,2);
        var outer=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(12)};
        outer.RowStyles.Add(new RowStyle(SizeType.Percent,100));outer.RowStyles.Add(new RowStyle(SizeType.Absolute,64));Controls.Add(outer);outer.Controls.Add(tabs,0,0);
        var commonFooter=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        commonFooter.Controls.Add(Style.Button("保存",Save));commonFooter.Controls.Add(Style.Button("取消",()=>{DialogResult=DialogResult.Cancel;Close();}));outer.Controls.Add(commonFooter,0,1);
        var audioLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(24)};
        foreach(int height in new[]{48,52,70,48}) audioLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));audioLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));audioTab.Controls.Add(audioLayout);
        audioLayout.Controls.Add(Style.Label("选择头显麦克风",19,Style.Text),0,0);
        var selection=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2};selection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));selection.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
        devices=new ComboBox {Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList,Margin=new Padding(4,12,8,4)};selection.Controls.Add(devices,0,0);
        var refresh=Style.Button("刷新",RefreshDevices);refresh.Dock=DockStyle.Fill;selection.Controls.Add(refresh,1,0);audioLayout.Controls.Add(selection,0,1);
        deviceStatus=Style.Label("",11,Style.Muted);deviceStatus.Dock=DockStyle.Fill;audioLayout.Controls.Add(deviceStatus,0,2);
        audioLayout.Controls.Add(Style.Label("录音快捷键：Ctrl + Alt + S",16,Style.Text),0,3);
        audioLayout.Controls.Add(Style.Label("按一次开始录音，再按一次结束并翻译。\n单次最长 60 秒，到时自动结束并识别、翻译。\n连接 Virtual Desktop 后可刷新设备列表。\nVRChat 内保持静音，不影响本工具收音。",12,Style.Muted),0,4);
        RefreshDevices();
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(20)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        promptTab.Controls.Add(layout);
        layout.Controls.Add(Style.Label("中文翻译提示词",12,Style.Text),0,0);
        prompt=Style.Box(false,12);prompt.Text=Result.Prompt;
        layout.Controls.Add(Style.Scrollable(prompt),0,1);
    }
    void RefreshDevices() {
        var selected=devices.SelectedItem as InputDevice;
        string name=selected==null ? Result.DeviceName : selected.Name;int id=selected==null ? Result.DeviceId : selected.Id;
        try {
            var list=Recorder.Devices();devices.Items.Clear();devices.Items.Add(new InputDevice {Id=-1,Name=""});foreach(var d in list) devices.Items.Add(d);
            var same=list.FirstOrDefault(d=>d.Name==name&&d.Id==id)??list.FirstOrDefault(d=>d.Name==name);
            devices.SelectedIndex=same==null?0:devices.Items.IndexOf(same);
            deviceStatus.Text=same==null ? "未找到已选麦克风；连接头显后刷新并选择。\n不选择新设备时，保存会保留原来的设备设置。" : "已找到上次选择的麦克风。更换设备后请点击保存。";
        } catch(Exception ex) {deviceStatus.Text=ex.Message;}
    }
    static Control Row(string label,Control field) {
        var row=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2};row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,225));row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.Controls.Add(Style.Label(label,11,Style.Muted),0,0);field.Margin=new Padding(4,6,4,4);row.Controls.Add(field,1,0);return row;
    }
    void Save() {
        try {
            var next=Result.Clone();
            next.Translation=translation.Read();next.Recognition=recognition.Read();next.Ocr=ocr.Read();next.Speech=speech.Read();
            next.Prompt=prompt.Text;next.ScreenshotEnabled=screenshotEnabled.Checked;next.WatchPrintScreen=watchPrint.Checked;
            var device=devices.SelectedItem as InputDevice;if(device!=null&&device.Id>=0) {next.DeviceId=device.Id;next.DeviceName=device.Name;}
            next.Save();Result=next;DialogResult=DialogResult.OK;Close();
        } catch(InvalidOperationException ex) {MessageBox.Show(this,ex.Message,"设置");}
        catch {MessageBox.Show(this,"保存失败，请检查当前 Windows 用户的配置目录是否可写。","设置");}
    }

    internal sealed class EndpointEditor : Panel {
        readonly EndpointSettings saved;
        readonly TextBox url,model,key,voice;
        readonly CheckBox removeKey;
        readonly InterfaceText ui;

        public EndpointEditor(string title,EndpointSettings saved,string route,bool hasVoice,InterfaceText language=null) {
            this.saved=saved;ui=language??new InterfaceText("zh-Hans");Text=title;BackColor=Style.Background;
            var layout=new TableLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(24)};
            Controls.Add(new ThemeScrollView(layout,ui.Get("verticalScrollbar")));
            url=Field(saved.Url);
            model=Field(saved.Model);
            key=Field("");key.UseSystemPasswordChar=true;
            removeKey=new ThemeSwitch {Text=ui.Get("removeKey"),Dock=DockStyle.Fill};
            Add(layout,Style.Label(ui.Get("compatibleEndpoint",route),13,Style.Text),44);
            Add(layout,Row(ui.Get("endpointUrl"),PairUi.CardField(url)),46);
            Add(layout,Row(ui.Get("modelName"),PairUi.CardField(model)),46);
            Add(layout,Row(ui.Get("apiKey"),PairUi.CardField(key)),46);
            Add(layout,removeKey,36);
            if(hasVoice) {
                voice=Field(saved.Voice);
                Add(layout,Row(ui.Get("voiceName"),PairUi.CardField(voice)),46);
            }
            var note=ui.Get(String.IsNullOrEmpty(saved.EncryptedKey)?"keyNotSaved":"keySaved");
            var noteLabel=Style.Label(note+"\n"+ui.Get("endpointKeyNote"),10,Style.Muted);
            noteLabel.AutoSize=false;
            noteLabel.Dock=DockStyle.Fill;
            Add(layout,noteLabel,105);
        }
        static TextBox Field(string value) {
            return new TextBox {Text=value,Dock=DockStyle.Fill,BackColor=Style.Panel,ForeColor=Style.Text,BorderStyle=BorderStyle.None};
        }
        static void Add(TableLayoutPanel layout,Control value,int height) {
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            layout.Controls.Add(value,0,layout.RowCount++);
        }
        internal bool Modified {
            get {
                return url.Text!=(saved.Url??"")||model.Text!=(saved.Model??"")||
                    (voice!=null&&voice.Text!=(saved.Voice??""))||removeKey.Checked||!String.IsNullOrWhiteSpace(key.Text);
            }
        }
        public EndpointSettings Read() {
            var next=new EndpointSettings {Url=url.Text.Trim(),Model=model.Text.Trim(),Voice=voice==null?"":voice.Text.Trim()};
            if(String.Equals(next.Url,saved.Url,StringComparison.OrdinalIgnoreCase)) next.Protocol=saved.Protocol;
            if(next.Url.Length==0&&next.Model.Length==0&&next.Voice.Length==0&&String.IsNullOrWhiteSpace(key.Text)) return next;
            Uri current,prior;
            if(!EndpointSettings.TryUrl(next.Url,out current))
                throw new InvalidOperationException(ui.Get("endpointRequired"));
            if(next.Model.Length==0||(voice!=null&&next.Voice.Length==0))
                throw new InvalidOperationException(ui.Get(voice==null?"modelRequired":"modelAndVoiceRequired"));
            if(String.IsNullOrWhiteSpace(key.Text)) {
                if(!removeKey.Checked&&EndpointSettings.TryUrl(saved.Url,out prior)&&
                    current.GetLeftPart(UriPartial.Authority)==prior.GetLeftPart(UriPartial.Authority))
                    next.EncryptedKey=saved.EncryptedKey;
            } else next.SetKey(key.Text);
            return next;
        }
    }
}
}
