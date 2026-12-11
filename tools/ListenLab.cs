using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class ListenLab : Form {
    const long MaxWaveBytes=1536L*1024*1024;
    readonly ComboBox mode=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=148};
    readonly TextBox source=new TextBox {Width=355};
    readonly ComboBox programs=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=355,AccessibleName="运行中的程序"};
    readonly Button reload=new Button {Text="刷新程序",AutoSize=true};
    readonly CheckBox keepWave=new CheckBox {Text="同时保存 WAV（本机）",AutoSize=true,Margin=new Padding(10,8,3,3)};
    readonly Label captureStatus=new Label {Text="尚未开始采集",AutoSize=true,Margin=new Padding(3,8,12,3)};
    readonly ProgressBar levelBar=new ProgressBar {Width=220,Height=19,Margin=new Padding(3,6,8,3),AccessibleName="实时输入音量"};
    readonly CheckBox online=new CheckBox {Text="测识别和翻译（使用已配置的 API）",AutoSize=true,Margin=new Padding(10,8,3,3)};
    readonly TextBox notes=new TextBox {Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill};
    readonly Button choose=new Button {Text="选择 WAV…",AutoSize=true},run=new Button {Text="开始",AutoSize=true},
        stop=new Button {Text="停止",AutoSize=true},save=new Button {Text="导出 CSV…",AutoSize=true};
    readonly System.Windows.Forms.Timer refresh=new System.Windows.Forms.Timer {Interval=160};
    ConcurrentQueue<Row> rows=new ConcurrentQueue<Row>();
    CancellationTokenSource active;
    CancellationTokenSource stopCapture;
    readonly object meterLock=new object();
    volatile bool connected;
    double audioPeak,audioSeconds;
    long peakAt;
    bool loading,closing;
    int printed;
    static string translatorSettings;

    static void Init() {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        translatorSettings=Path.Combine(local,"VRCTranslate-Multilingual-Trial","settings.json");
        if(!File.Exists(translatorSettings)) translatorSettings=Path.Combine(local,"VRCTranslate","settings.json");
        Settings.Folder=Path.Combine(local,"VRCTranslate-ListenLab");
    }
    [STAThread] static int Main(string[] args) {
        Init();
        if(args.Length==3&&args[0]=="--wav") return Batch(args[1],false,args[2]);
        if(args.Length==3&&args[0]=="--speaker-wav") return Batch(args[1],false,args[2],speakers:true);
        if(args.Length==3&&args[0]=="--online-wav") return Batch(args[1],true,args[2]);
        if(args.Length==3&&args[0]=="--online-auto-wav") return Batch(args[1],true,args[2],autoSource:true);
        if(args.Length==4&&args[0]=="--online-language-wav")
            return Batch(args[2],true,args[3],fixedSource:args[1]);
        if(args.Length==4&&args[0]=="--online-auto-wav") {
            Directory.CreateDirectory(args[3]);
            return Batch(args[1],true,args[2],autoSource:true,
                replayClip:(index,wave)=>File.WriteAllBytes(Path.Combine(args[3],index.ToString("D3",CultureInfo.InvariantCulture)+".wav"),wave));
        }
        if(args.Length==4&&args[0]=="--process") {
            int time;
            if(!Int32.TryParse(args[2],out time)||time<5||time>180) return 2;
            return Batch(args[1],false,args[3],time);
        }
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var dialog=new ListenLab()) Application.Run(dialog);
        return 0;
    }
    static int Batch(string input,bool cloud,string output,int time=0,bool speakers=false,bool autoSource=false,
        Action<int,byte[]> replayClip=null,string fixedSource=null) {
        var result=new ConcurrentQueue<Row>();
        int code=0;
        try {Execute(input,time,cloud,result,CancellationToken.None,speakerReplay:speakers,autoSource:autoSource,
            replayClip:replayClip,fixedSource:fixedSource).GetAwaiter().GetResult();}
        catch(Exception ex) {result.Enqueue(new Row(0,"error",detail:ex.Message));code=1;}
        Export(output,result);
        return code;
    }
    ListenLab() {
        Text="VRC 听译测试台";StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(870,530);MinimumSize=new Size(670,375);
        Font=new Font("Microsoft YaHei UI",10);
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(layout);
        var intro=new Label {AutoSize=true,Margin=new Padding(3,3,3,10),Text=
            "指定程序后可持续采集，直到主动停止。音量和分句会实时显示。\n"+
            "默认离线，不保存音频。可以选择另存 WAV；开启线上测试才会提交语音并显示译文。"};
        layout.Controls.Add(intro,0,0);
        var inputs=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
        mode.Items.AddRange(new object[]{"本地 WAV 文件","指定程序的声音"});mode.SelectedIndex=1;
        source.AccessibleName="WAV 文件路径";
        inputs.Controls.AddRange(new Control[]{mode,programs,reload,source,choose});
        layout.Controls.Add(inputs,0,1);
        var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
        actions.Controls.AddRange(new Control[]{run,stop,save,keepWave,online});layout.Controls.Add(actions,0,2);
        var meter=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
        meter.Controls.AddRange(new Control[]{levelBar,captureStatus});layout.Controls.Add(meter,0,3);
        notes.Font=new Font("Consolas",10);layout.Controls.Add(notes,0,4);
        mode.SelectedIndexChanged+=(s,e)=>ControlsState();
        programs.SelectedIndexChanged+=(s,e)=>ControlsState();
        reload.Click+=(s,e)=>ReloadPrograms();
        Shown+=(s,e)=>ReloadPrograms();
        source.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&active==null){e.SuppressKeyPress=true;Start();}};
        choose.Click+=(s,e)=>{
            using(var picker=new OpenFileDialog{Filter="WAV 音频 (*.wav)|*.wav"}) if(picker.ShowDialog(this)==DialogResult.OK) source.Text=picker.FileName;
        };
        run.Click+=(s,e)=>Start();stop.Click+=(s,e)=>RequestStop();
        save.Click+=(s,e)=>{
            using(var picker=new SaveFileDialog{Filter="CSV (*.csv)|*.csv",FileName="listen-lab.csv"}) {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                try {Export(picker.FileName,rows);}
                catch(IOException ex){MessageBox.Show(this,ex.Message,Text);}
                catch(UnauthorizedAccessException ex){MessageBox.Show(this,ex.Message,Text);}
            }
        };
        refresh.Tick+=(s,e)=>{ShowRows();UpdateMeter();};refresh.Start();
        FormClosing+=(s,e)=>{
            if(active==null)return;
            e.Cancel=true;closing=true;active.Cancel();ControlsState();
        };
        ControlsState();
    }
    void ControlsState() {
        bool start=active==null,live=mode.SelectedIndex==1;
        mode.Enabled=source.Enabled=online.Enabled=save.Enabled=start;
        programs.Visible=reload.Visible=keepWave.Visible=live;
        source.Visible=choose.Visible=!live;
        programs.Enabled=reload.Enabled=start&&!loading;keepWave.Enabled=start;
        choose.Enabled=start&&!live;
        run.Enabled=start&&(!live||!loading&&programs.SelectedItem!=null);
        run.Text=live?"开始采集":"开始测试";
        stop.Text=live?"停止采集":"停止";
        stop.Enabled=!start&&(stopCapture==null||!stopCapture.IsCancellationRequested)&&!closing;
    }
    async void ReloadPrograms() {
        if(loading||active!=null)return;
        loading=true;ControlsState();
        var previous=programs.SelectedItem as string;
        try {
            var found=await Task.Run(()=>ListenCapture.Processes().Where(name=>
                !name.Equals("VRCListenLab.exe",StringComparison.OrdinalIgnoreCase)).OrderBy(name=>
                !name.Equals("VRChat.exe",StringComparison.OrdinalIgnoreCase)).ThenBy(name=>name,StringComparer.CurrentCultureIgnoreCase).ToArray());
            if(IsDisposed||closing)return;
            programs.Items.Clear();
            programs.Items.AddRange(found);
            programs.SelectedIndex=Array.FindIndex(found,name=>name.Equals(previous??"VRChat.exe",StringComparison.OrdinalIgnoreCase));
            captureStatus.Text=found.Length==0?"没有可选程序，请打开目标程序后刷新。":
                programs.SelectedIndex>=0?"已选中 "+programs.SelectedItem+"，等待开始。":"请选择要采集的程序。";
        } catch(Exception) {
            if(!IsDisposed) captureStatus.Text="无法读取程序列表，请重试刷新。";
        } finally {loading=false;if(!IsDisposed)ControlsState();}
    }
    void RequestStop() {
        if(active==null)return;
        if(stopCapture!=null) stopCapture.Cancel();
        else active.Cancel();
        ControlsState();
    }
    async void Start() {
        bool live=mode.SelectedIndex==1;
        string value=live?programs.SelectedItem as string:source.Text.Trim().Trim('"');
        if(String.IsNullOrWhiteSpace(value)) {captureStatus.Text=live?"请先选择程序。":"请选择一个 WAV 文件。";return;}
        if(live&&ListenCapture.WindowsBuild<ListenCapture.MinProcessBuild) {
            captureStatus.Text="这个 Windows 版本不支持按程序采集，可以用 WAV 测试。";return;
        }
        string wavePath=null;
        if(live&&keepWave.Checked) using(var picker=new SaveFileDialog {Filter="WAV 音频 (*.wav)|*.wav",
            FileName="listen-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".wav",DefaultExt="wav",AddExtension=true}) {
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            wavePath=picker.FileName;
        }
        bool cloud=online.Checked;
        var cancel=new CancellationTokenSource();
        var endInput=live?new CancellationTokenSource():null;
        stopCapture=endInput;
        lock(meterLock) {audioPeak=audioSeconds=0;peakAt=0;}
        connected=false;
        active=cancel;rows=new ConcurrentQueue<Row>();printed=0;notes.Clear();ControlsState();
        captureStatus.Text=live?"正在连接 "+value+"…":"正在读入 WAV…";
        bool completed=false;
        try {
            await Execute(value,live?-1:0,cloud,rows,cancel.Token,
                endInput==null?CancellationToken.None:endInput.Token,wavePath,UpdateAudio,()=>connected=true);
            completed=true;
        }
        catch(OperationCanceledException) {}
        catch(Exception ex) {rows.Enqueue(new Row(0,"error",detail:ex.Message));}
        finally {
            active=null;stopCapture=null;cancel.Dispose();if(endInput!=null)endInput.Dispose();
            if(!IsDisposed){
                ShowRows();ControlsState();levelBar.Value=0;
                captureStatus.Text=completed?(live?"采集已结束，可以导出 CSV。":"文件测试已完成，可以导出 CSV。"):
                    "测试已停止或未完成，详情见记录。";
                if(closing)Close();
            }
        }
    }
    void UpdateAudio(float[] mono,int count,int rate) {
        double peak=0;
        for(int i=0;i<count;i++)peak=Math.Max(peak,Math.Abs(mono[i]));
        lock(meterLock) {
            audioSeconds+=count/(double)rate;
            audioPeak=Math.Max(audioPeak,peak);peakAt=Stopwatch.GetTimestamp();
        }
    }
    void UpdateMeter() {
        if(active==null)return;
        if(stopCapture!=null&&stopCapture.IsCancellationRequested) {
            levelBar.Value=0;captureStatus.Text="已请求停止采集，正在收尾…";return;
        }
        if(!connected)return;
        double elapsed,peak;long stamp;
        lock(meterLock) {elapsed=audioSeconds;peak=audioPeak;audioPeak=0;stamp=peakAt;}
        if(stamp==0||Stopwatch.GetTimestamp()-stamp>Stopwatch.Frequency/3)peak=0;
        double db=20*Math.Log10(Math.Max(0.00001,peak));
        levelBar.Value=(int)Math.Max(0,Math.Min(100,(db+60)/.6));
        captureStatus.Text="已连接 · "+TimeSpan.FromSeconds(elapsed).ToString(@"hh\:mm\:ss")+
            (db>-50?" · 有声音":" · 等待声音");
    }
    void ShowRows() {
        if(rows.Count<=printed)return;
        var values=rows.ToArray();
        if(values.Length<=printed) return;
        notes.AppendText(String.Join(Environment.NewLine,values.Skip(printed).Select(row=>row.ToString()))+Environment.NewLine);
        printed=values.Length;
    }
    protected override void Dispose(bool disposing) {if(disposing) refresh.Dispose();base.Dispose(disposing);}

    sealed class Row {
        internal readonly int Segment;
        internal readonly string Event,Detail,Original,Translation;
        internal readonly double At,Duration;
        internal Row(int segment,string kind,double at=Double.NaN,double duration=Double.NaN,string detail="",string original="",string translation="") {
            Segment=segment;Event=kind;At=at;Duration=duration;Detail=detail;Original=original;Translation=translation;
        }
        static string Number(double value){return Double.IsNaN(value)?"":value.ToString("0.000",CultureInfo.InvariantCulture);}
        static string Quote(string s) {
            if(s.Length>0&&"=+-@\t\r\n".IndexOf(s[0])>=0) s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        public override string ToString() {
            return (Segment==0?"—":Segment.ToString())+"  "+Event+"  "+Number(At)+"  "+Number(Duration)+"  "+Detail+
                (Original.Length>0?"  "+Original:"")+(Translation.Length>0?"  →  "+Translation:"");
        }
        internal string Csv() {
            return String.Join(",",Segment.ToString(CultureInfo.InvariantCulture),Quote(Event),Number(At),Number(Duration),
                Quote(Detail),Quote(Original),Quote(Translation));
        }
    }
    static void Export(string path,ConcurrentQueue<Row> rows) {
        using(var writer=new StreamWriter(path,false,new UTF8Encoding(true))) {
            writer.WriteLine("segment,event,audio_time_seconds,duration_or_delay_seconds,detail,original,translation");
            foreach(var item in rows) writer.WriteLine(item.Csv());
        }
    }
    static int ProcessId(string input) {
        var name=input.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?input.Substring(0,input.Length-4):input;
        if(name.IndexOfAny(new[]{'\\','/',':'})>=0) throw new ArgumentException("请输入程序名，不要填写文件路径。");
        int pid=ListenCapture.FindProcess(name);
        if(pid==0) throw new InvalidOperationException("没有找到正在运行的程序："+name);
        return pid;
    }
    static async Task Execute(string source,int duration,bool cloud,ConcurrentQueue<Row> rows,CancellationToken stop,
        CancellationToken endInput=default(CancellationToken),string wavePath=null,
        ListenCapture.Samples meter=null,Action onConnected=null,bool speakerReplay=false,bool autoSource=false,
        Action<int,byte[]> replayClip=null,string fixedSource=null) {
        // All providers and the current UI language are read only for an explicitly enabled online run.
        Settings settings=null;InterfaceText ui=null;
        if(cloud) {
            if(!File.Exists(translatorSettings))throw new InvalidOperationException("找不到 VRC 翻译的设置。");
            settings=Json.Read<Settings>(File.ReadAllText(translatorSettings));
            if(settings==null||settings.Translation==null||!settings.Translation.IsConfigured)
                throw new InvalidOperationException("请先配置文字翻译 API。");
            if(autoSource) settings.ListenSourceLanguage="";
            if(fixedSource!=null) {
                if(PairLanguage.ListenSource(fixedSource)==null) throw new ArgumentException("Unknown recognition language.");
                settings.ListenSourceLanguage=fixedSource;
            }
            if(settings.Recognition==null||!settings.Recognition.IsConfigured) {
                if(!QuickPresets.CanReuseDeepSeekKey(settings.Translation))throw new InvalidOperationException("请先配置语音识别 API。");
                settings.Recognition=QuickPresets.DeepSeek(1,settings.Translation.Key());
            }
            ui=new InterfaceText(settings.InterfaceLanguage);
        }
        int segments=0;
        double framesSeconds=0,quiet=0,at=0;
        string reason="";
        var watch=Stopwatch.StartNew();
        Action<ListenCapture.Samples,CancellationToken> input=(samples,token)=>{
            LiveWave recording=null;
            try {
                if(wavePath!=null) recording=new LiveWave(wavePath);
                ListenCapture.Samples tracked=(mono,count,rate)=>{
                    framesSeconds+=count/(double)rate;
                    if(meter!=null)meter(mono,count,rate);
                    if(recording!=null)recording.Write(mono,count,rate);
                    samples(mono,count,rate);
                };
                if(duration==0) FeedWave(source,tracked,cloud,token);
                else {
                    int pid=ProcessId(source);
                    using(var process=Process.GetProcessById(pid))
                    using(var limited=CancellationTokenSource.CreateLinkedTokenSource(token,endInput)) {
                        if(duration>0)limited.CancelAfter(TimeSpan.FromSeconds(duration));
                        EventHandler exited=(sender,e)=>{try {limited.Cancel();} catch(ObjectDisposedException) {}};
                        process.Exited+=exited;
                        try {
                            process.EnableRaisingEvents=true;
                            if(process.HasExited)throw new InvalidOperationException("目标程序已退出，请重新打开并刷新列表。");
                            ListenCapture.Run(pid,null,tracked,()=>{
                                rows.Enqueue(new Row(0,"connected",detail:source));
                                if(onConnected!=null)onConnected();
                            },limited.Token);
                        } catch(OperationCanceledException) {if(!limited.IsCancellationRequested||token.IsCancellationRequested)throw;}
                        finally {process.Exited-=exited;}
                        if(process.HasExited)rows.Enqueue(new Row(0,"source_exited",detail:"目标程序已退出："+source));
                    }
                    token.ThrowIfCancellationRequested();
                }
            } finally {
                if(recording!=null) {
                    recording.Dispose();
                    if(recording.HasAudio)rows.Enqueue(new Row(0,"wav_saved",detail:wavePath));
                }
            }
        };
        rows.Enqueue(new Row(0,cloud?"online":"offline",detail:Path.GetFileName(source)));
        if(!cloud) {
            await Task.Run(()=>{
                using(var vad=new ListenVad())
                using(var speakers=speakerReplay?new ListenSpeakers():null) {
                    var splitter=new ListenSegments((wave,overlap)=>{
                        rows.Enqueue(new Row(++segments,"segment",at,(wave.Length-44)/32000d,
                            reason+"; trailing pause "+quiet.ToString("0.000",CultureInfo.InvariantCulture)));
                        if(speakers==null) return;
                        var began=Stopwatch.StartNew();
                        int label=speakers.Identify(wave);
                        rows.Enqueue(new Row(segments,"speaker",at,began.Elapsed.TotalSeconds,label.ToString(CultureInfo.InvariantCulture)));
                    },
                        vad.Evaluate,(time,pause,why)=>{at=time;quiet=pause;reason=why;},
                        speakerChanged:speakers==null?null:(Func<float[],float[],bool>)speakers.Changes);
                    input(splitter.Feed,stop);
                    if(!stop.IsCancellationRequested)splitter.Finish();
                }
            }).ConfigureAwait(false);
        } else using(var api=new Api()) {
            var session=new ListenSession(settings,PairLanguage.ListenTarget(settings,ui),ui,api,
                message=>rows.Enqueue(new Row(0,"status",detail:message)),
                line=>{
                    if(line.State==ListenSession.LineState.Pending||line.Recovered) Interlocked.Increment(ref segments);
                    if(line.Recovered) rows.Enqueue(new Row(line.Number,"Pending",duration:line.DecodeSeconds,
                        detail:line.HistoryOnly?"history_only":"recovered_live",original:line.Original));
                    rows.Enqueue(new Row(line.Number,line.State.ToString(),duration:line.State==ListenSession.LineState.Pending?
                        line.DecodeSeconds:line.TotalSeconds,original:line.Original,translation:line.Translation));
                },(segment,kind,value)=>rows.Enqueue(new Row(segment,kind,duration:value)),
                (segment,speaker)=>rows.Enqueue(new Row(segment,"speaker_update",detail:speaker.ToString(CultureInfo.InvariantCulture))));
            using(stop.Register(session.Stop)) await session.Run(input,
                (index,position,pause,why)=>rows.Enqueue(new Row(index,"boundary",position,pause,why)),replayClip).ConfigureAwait(false);
        }
        int boundaries=cloud?rows.Count(item=>item.Event=="boundary"):segments;
        rows.Enqueue(new Row(0,stop.IsCancellationRequested?"stopped":"summary",framesSeconds,watch.Elapsed.TotalSeconds,
            cloud?"boundaries="+boundaries+", recognized="+segments:"segments="+segments));
    }
    sealed class LiveWave : IDisposable {
        readonly string path,temp;
        readonly Stream stream;
        readonly BinaryWriter writer;
        readonly byte[] buffer=new byte[8192];
        int rate;
        long bytes;
        internal bool HasAudio {get {return bytes>0;}}
        internal LiveWave(string path) {
            this.path=path;
            temp=path+"."+Guid.NewGuid().ToString("N")+".part";
            stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
            writer=new BinaryWriter(stream);
            writer.Write(new byte[44]);
        }
        internal void Write(float[] samples,int count,int atRate) {
            if(rate==0)rate=atRate;
            if(rate!=atRate)throw new InvalidOperationException("采集采样率发生变化。");
            if(bytes+count*2L>MaxWaveBytes)throw new InvalidOperationException("WAV 已达文件大小上限，本段已保存。");
            for(int i=0;i<count;) {
                int frames=Math.Min(buffer.Length/2,count-i);
                for(int j=0;j<frames;j++,i++) {
                    short value=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,samples[i]*32768));
                    buffer[2*j]=(byte)value;buffer[2*j+1]=(byte)(value>>8);
                }
                writer.Write(buffer,0,frames*2);bytes+=frames*2;
            }
        }
        public void Dispose() {
            try {
                if(HasAudio) {
                    stream.Position=0;
                    writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write((int)(36+bytes));
                    writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);
                    writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);
                    writer.Write((short)2);writer.Write((short)16);
                    writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write((int)bytes);
                }
            } finally {writer.Dispose();}
            if(!HasAudio)File.Delete(temp);
            else if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
    }
    static void FeedWave(string path,ListenCapture.Samples emit,bool realtime,CancellationToken token) {
        using(var stream=File.OpenRead(path))
        using(var reader=new BinaryReader(stream)) {
            if(ReadTag(reader)!="RIFF") throw new FormatException("请选择标准 PCM WAV 文件。");
            reader.ReadUInt32();
            if(ReadTag(reader)!="WAVE") throw new FormatException("请选择标准 PCM WAV 文件。");
            int rate=0,channels=0;
            long data=0,dataLength=0;
            while(stream.Position+8<=stream.Length) {
                var tag=ReadTag(reader);long length=reader.ReadUInt32();
                long end=stream.Position+length;
                if(end>stream.Length) throw new FormatException("WAV 文件不完整。");
                if(tag=="fmt "&&length>=16) {
                    int type=reader.ReadUInt16();channels=reader.ReadUInt16();rate=reader.ReadInt32();
                    reader.ReadInt32();reader.ReadUInt16();int bits=reader.ReadUInt16();
                    if(type!=1||bits!=16||channels<1||channels>2||rate<8000||rate>96000)
                        throw new FormatException("需要 16 位 PCM WAV，单声道或立体声。");
                } else if(tag=="data") {data=stream.Position;dataLength=length;}
                stream.Position=end+(length&1);
                if(rate!=0&&data!=0) break;
            }
            if(data==0||rate==0||dataLength==0) throw new FormatException("WAV 中没有可读取的音频。");
            if(realtime&&dataLength/(double)(rate*channels*2)>180)
                throw new ArgumentException("在线测试请选择不超过三分钟的 WAV。");
            stream.Position=data;
            var watch=Stopwatch.StartNew();
            long frames=dataLength/(channels*2),seen=0;
            var output=new float[Math.Max(1,rate/50)];
            while(seen<frames) {
                token.ThrowIfCancellationRequested();
                int count=(int)Math.Min(output.Length,frames-seen);
                for(int i=0;i<count;i++) {
                    float sample=reader.ReadInt16();
                    if(channels==2) sample=(sample+reader.ReadInt16())/2;
                    output[i]=sample/32768;
                }
                seen+=count;
                if(realtime) {
                    int wait=(int)(seen*1000d/rate-watch.Elapsed.TotalMilliseconds);
                    if(wait>0&&token.WaitHandle.WaitOne(wait)) token.ThrowIfCancellationRequested();
                }
                emit(output,count,rate);
            }
        }
    }
    static string ReadTag(BinaryReader reader) {return Encoding.ASCII.GetString(reader.ReadBytes(4));}
}
}
