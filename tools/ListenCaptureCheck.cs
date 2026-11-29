using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace VrLanguage.Check {
internal sealed class CaptureCheckWindow : Form {
    readonly bool zh=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="zh";
    readonly int build=ListenCapture.WindowsBuild;
    readonly RadioButton game=new RadioButton {AutoSize=true};
    readonly RadioButton device=new RadioButton {AutoSize=true};
    readonly ComboBox outputs=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
    readonly Button refresh=new Button {AutoSize=true},toggle=new Button {AutoSize=true},reset=new Button {AutoSize=true};
    readonly Label status=new Label {AutoSize=true},readings=new Label {AutoSize=true};
    readonly ProgressBar meter=new ProgressBar {Dock=DockStyle.Fill};
    readonly Timer timer=new Timer {Interval=110};
    CancellationTokenSource session;
    readonly object sync=new object();
    float current,peak;
    long packets,lastPacket;
    string state,error;
    bool loading;
    bool Running {get {return session!=null;}}
    string L(string cn,string en) {return zh?cn:en;}
    internal CaptureCheckWindow() {
        Text=L("VRC 翻译 · 听译采集检查","VRC Translate · Listening capture check");
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Font;
        Font=new Font("Segoe UI",10.5f);
        ClientSize=new Size(610,365);
        MinimumSize=new Size(570,400);
        var rows=new TableLayoutPanel {Dock=DockStyle.Fill,AutoScroll=true,ColumnCount=1,RowCount=10,Padding=new Padding(18,14,18,12)};
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<10;i++) rows.RowStyles.Add(new RowStyle(i==9?SizeType.Percent:SizeType.AutoSize,i==9?100:0));
        Controls.Add(rows);
        var heading=new Label {Text=L("听译音频采集检查","Listening audio capture check"),AutoSize=true,
            Font=new Font(Font,FontStyle.Bold),Margin=new Padding(0,0,0,9)};
        rows.Controls.Add(heading,0,0);
        rows.Controls.Add(new Label {Text=L("只显示本机音量。不会上传、保存音频或修改现有翻译设置。",
            "Shows local audio levels only. It does not upload or store audio or change translator settings."),AutoSize=true,
            MaximumSize=new Size(540,0),Margin=new Padding(0,0,0,10)},0,1);
        game.Text=L("只听 VRChat（推荐）","VRChat only (recommended)");
        game.Checked=build>=ListenCapture.MinProcessBuild;
        device.Text=L("听指定播放设备（会包含该设备上其他程序的声音）",
            "Listen to an output device (includes other apps playing through it)");
        rows.Controls.Add(game,0,2);
        rows.Controls.Add(device,0,3);
        var row=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,2,0,8)};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        refresh.Text=L("刷新设备","Refresh devices");
        row.Controls.Add(outputs,0,0);row.Controls.Add(refresh,1,0);rows.Controls.Add(row,0,4);
        status.Margin=new Padding(0,2,0,6);status.MaximumSize=new Size(540,0);
        rows.Controls.Add(status,0,5);
        rows.Controls.Add(meter,0,6);
        readings.Margin=new Padding(0,7,0,1);rows.Controls.Add(readings,0,7);
        var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,Margin=new Padding(0,8,0,0)};
        toggle.Padding=new Padding(6,2,6,2);reset.Padding=toggle.Padding;
        reset.Text=L("清零峰值","Reset peak");
        actions.Controls.Add(toggle);actions.Controls.Add(reset);rows.Controls.Add(actions,0,8);
        rows.Controls.Add(new Label {Text="Windows Build "+build,AutoSize=true,ForeColor=SystemColors.GrayText,
            Margin=new Padding(0,5,0,0)},0,9);
        game.CheckedChanged+=(s,e)=>{if(!Running)error=null;RefreshControls();};
        device.CheckedChanged+=(s,e)=>{RefreshControls();if(device.Checked&&outputs.Items.Count==0) LoadOutputs();};
        outputs.SelectedIndexChanged+=(s,e)=>RefreshControls();
        refresh.Click+=(s,e)=>LoadOutputs();
        reset.Click+=(s,e)=>{lock(sync) peak=0;RefreshDisplay();};
        toggle.Click+=(s,e)=>{if(Running) {session.Cancel();RefreshControls();} else RunCheck();};
        timer.Tick+=(s,e)=>RefreshDisplay();
        FormClosing+=(s,e)=>{timer.Stop();if(Running) session.Cancel();};
        RefreshControls();RefreshDisplay();timer.Start();
    }
    void RefreshControls() {
        game.Enabled=!Running&&build>=ListenCapture.MinProcessBuild;
        device.Enabled=!Running;outputs.Enabled=device.Checked&&!Running&&!loading;
        refresh.Enabled=outputs.Enabled;
        toggle.Enabled=Running?!session.IsCancellationRequested:game.Checked||device.Checked&&outputs.SelectedIndex>=0;
        toggle.Text=Running?L("停止检查","Stop check"):L("开始检查","Start check");
    }
    async void LoadOutputs() {
        if(loading||Running) return;
        var selected=outputs.SelectedItem as ListenCapture.Output;
        string previous=selected==null?null:selected.Id;
        loading=true;RefreshControls();
        try {
            var list=await Task.Run(() => ListenCapture.Outputs());
            if(IsDisposed) return;
            outputs.Items.Clear();
            outputs.Items.AddRange(list);
            outputs.SelectedIndex=Array.FindIndex(list,entry=>entry.Id==previous);
            error=list.Length==0?L("没有找到可用播放设备。","No active playback device was found."):null;
        } catch(Exception) {
            if(!IsDisposed) error=L("无法读取播放设备。","Could not list playback devices.");
        } finally {loading=false;if(!IsDisposed) {RefreshControls();RefreshDisplay();}}
    }
    async void RunCheck() {
        bool forGame=game.Checked;
        var output=outputs.SelectedItem as ListenCapture.Output;
        if(!forGame&&output==null) return;
        var source=new CancellationTokenSource();
        session=source;
        lock(sync) {state=null;current=peak=0;packets=lastPacket=0;}
        error=null;RefreshControls();RefreshDisplay();
        try {
            await Task.Run(()=> {
                if(forGame) RunGame(source.Token);
                else ListenCapture.Run(0,output.Id,Measure,()=>State(L("正在检查设备：","Checking device: ")+output.Name),source.Token);
            });
        } catch(Exception ex) {
            if(!source.IsCancellationRequested)
                error=L("采集未能启动或设备已断开。错误：","Capture failed or the device disconnected. Error: ")+
                    "0x"+ex.HResult.ToString("X8");
        } finally {
            lock(sync) {state=null;current=0;lastPacket=0;}
            session=null;
            source.Dispose();
            if(!IsDisposed) {RefreshControls();RefreshDisplay();}
        }
    }
    void RunGame(CancellationToken token) {
        // A closed game can leave a silent stream. Watch for its exit and look for the replacement PID.
        while(!token.IsCancellationRequested) {
            int pid=ListenCapture.FindVrChat();
            if(pid==0) {
                State(L("等待 VRChat 启动…","Waiting for VRChat…"));
                token.WaitHandle.WaitOne(650);
                continue;
            }
            Process gameProcess;
            try {gameProcess=Process.GetProcessById(pid);}
            catch(ArgumentException) {continue;}
            using(var process=gameProcess)
            using(var lost=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                EventHandler closed=(s,e)=>{try {lost.Cancel();}catch(ObjectDisposedException) {}};
                try {
                    process.Exited+=closed;
                    process.EnableRaisingEvents=true;
                    if(process.HasExited) continue;
                    State(L("正在连接 VRChat 音频…","Connecting to VRChat audio…"));
                    ListenCapture.Run(pid,null,Measure,()=>State(L("已连接 VRChat · 只检查这个游戏的声音","VRChat connected · checking game audio only")),lost.Token);
                } catch(OperationCanceledException) {if(!lost.IsCancellationRequested) throw;}
                finally {process.Exited-=closed;}
            }
        }
    }
    void State(string value) {lock(sync) {state=value;current=0;lastPacket=0;}}
    void Measure(float[] samples,int count,int sampleRate) {
        float max=0;
        for(int i=0;i<count;i++) max=Math.Max(max,Math.Abs(samples[i]));
        lock(sync) {current=Math.Max(current,max);peak=Math.Max(peak,max);packets++;lastPacket=Stopwatch.GetTimestamp();}
    }
    static double Db(float amplitude) {return 20*Math.Log10(Math.Max(.00001f,amplitude));}
    static string Level(float amplitude) {return amplitude<.00001f?"—":Db(amplitude).ToString("0")+" dBFS";}
    void RefreshDisplay() {
        string text;float level,maximum;long count,timestamp;
        lock(sync) {text=state;level=current;maximum=peak;count=packets;timestamp=lastPacket;current=0;}
        if(!Running||timestamp==0||Stopwatch.GetTimestamp()-timestamp>Stopwatch.Frequency/3) level=0;
        meter.Value=level==0?0:(int)Math.Max(0,Math.Min(100,(Db(level)+60)/.6));
        status.Text=error??(Running?(session.IsCancellationRequested?L("正在停止…","Stopping…"):text??L("正在准备…","Preparing…")):
            build<ListenCapture.MinProcessBuild&&!device.Checked?L("此 Windows 版本请先选择一个播放设备。","Select a playback device on this Windows version."):
            L("检查已停止 · 可开始新测试","Check stopped · ready for a new check"));
        readings.Text=L("当前：","Now: ")+Level(level)+L("   峰值：","   Peak: ")+Level(maximum)+
            L("   已读音频包：","   Audio packets: ")+count.ToString("N0");
        reset.Enabled=maximum>0;
    }
    protected override void Dispose(bool disposing) {if(disposing)timer.Dispose();base.Dispose(disposing);}
    [STAThread] static void Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using(var window=new CaptureCheckWindow()) Application.Run(window);
    }
}
}
