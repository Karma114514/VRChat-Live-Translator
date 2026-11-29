using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal static class QuickPresets {
    public const string DeepSeekChat="https://api.deepseek.com/chat/completions";
    public const string DeepSeekRecognition="https://api.deepseek.com/v1/tools/asr";
    public const string DeepSeekSpeech="https://api.deepseek.com/v1/tools/tts";
    public const string DeepSeekOcr="https://api.deepseek.com/v1/tools/ocr";
    public const string BailianSpeech="https://dashscope.aliyuncs.com/api/v1/services/aigc/multimodal-generation/generation";
    public const string SampleText="こんにちは。今日、一緒に遊びませんか？";
    public static readonly string[] Labels={"文字翻译","语音识别","截图识字","日文朗读"};

    static EndpointSettings Make(string url,string model,string protocol,string key,string voice="") {
        var route=new EndpointSettings {Url=url,Model=model,Protocol=protocol,Voice=voice};
        route.SetKey(key);
        return route;
    }
    public static EndpointSettings DeepSeek(int feature,string key) {
        switch(feature) {
            case 0:
            case 2: return Make(DeepSeekChat,"deepseek-flash","deepseek-chat",key);
            case 1: return Make(DeepSeekRecognition,"DeepSeek ASR","deepseek-asr",key);
            case 3: return Make(DeepSeekSpeech,"DeepSeek TTS","deepseek-tts",key,"stella");
            default: throw new ArgumentOutOfRangeException("feature");
        }
    }
    public static EndpointSettings OnoAnna(string key) {
        return Make(BailianSpeech,"qwen3-tts-flash","bailian-tts",key,"Ono Anna");
    }
    public static bool CanReuseDeepSeekKey(EndpointSettings translation) {
        return translation.IsPreset("deepseek-chat",DeepSeekChat)&&!String.IsNullOrWhiteSpace(translation.EncryptedKey);
    }
    public static EndpointSettings ScreenshotRecognition(string key) {
        return Make(DeepSeekOcr,"DeepSeek OCR","deepseek-ocr",key);
    }
    public static EndpointSettings Get(Settings settings,int index) {
        switch(index) {
            case 0: return settings.Translation;
            case 1: return settings.Recognition;
            case 2: return settings.Ocr;
            case 3: return settings.Speech;
            default: throw new ArgumentOutOfRangeException("index");
        }
    }
    public static void Set(Settings settings,int index,EndpointSettings endpoint) {
        switch(index) {
            case 0: settings.Translation=endpoint;break;
            case 1: settings.Recognition=endpoint;break;
            case 2: settings.Ocr=endpoint;break;
            case 3: settings.Speech=endpoint;break;
            default: throw new ArgumentOutOfRangeException("index");
        }
    }
    public static string SavedKey(Settings settings,bool bailian) {
        var profiles=Enumerable.Range(0,4).Select(i=>Get(settings,i));
        foreach(var profile in profiles) {
            Uri uri;
            if(!EndpointSettings.TryUrl(profile.Url,out uri)||uri.Scheme!="https"||!uri.IsDefaultPort||
                uri.Host!=(bailian?"dashscope.aliyuncs.com":"api.deepseek.com")) continue;
            try {string key=profile.Key();if(key.Length>0)return key;} catch(InvalidOperationException) {}
        }
        return "";
    }
    internal static byte[] Fixture(string extension) {
        using(var resource=typeof(QuickPresets).Assembly.GetManifestResourceStream("QuickSetup.Sample."+extension))
        using(var buffer=new MemoryStream()) {
            if(resource==null) throw new InvalidOperationException("试用样本缺失。");
            resource.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
    public static async Task Check(Api api,int index,EndpointSettings endpoint,CancellationToken token) {
        // Tests use the app's fixtures and neutral prompt, not the user's settings or content.
        var sample=new Settings();
        Set(sample,index,endpoint);
        switch(index) {
            case 0: await api.Translate(sample,"晚上好。",token); break;
            case 1: await api.Transcribe(sample,Fixture("wav"),token); break;
            case 2: await api.RecognizeImage(sample,Fixture("png"),token); break;
            case 3: await api.SynthesizeJapanese(sample,SampleText,token); break;
            default: throw new ArgumentOutOfRangeException("index");
        }
    }
}

internal sealed class QuickSetupWindow : Form {
    readonly Api api;
    readonly CheckBox[] features=new CheckBox[4];
    readonly Label[] states=new Label[4];
    readonly TextBox deepKey=new TextBox {UseSystemPasswordChar=true,Dock=DockStyle.Fill};
    readonly TextBox bailianKey=new TextBox {UseSystemPasswordChar=true,Dock=DockStyle.Fill};
    readonly Label deepStatus=Style.Label("",11,Style.Muted);
    readonly Label bailianStatus=Style.Label("",11,Style.Muted);
    readonly List<Control> inputs=new List<Control>();
    readonly Button done;
    readonly Button advanced;
    CancellationTokenSource active;
    public Settings Result {get;private set;}
    public bool Saved {get;private set;}

    public QuickSetupWindow(Settings initial,Api api) {
        this.api=api;Result=initial.Clone();
        Text="VRC翻译 · 快速配置";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font=new Font("Microsoft YaHei UI",11);BackColor=Style.Background;ForeColor=Style.Text;
        ClientSize=new Size(730,630);MinimumSize=new Size(600,535);StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.Dpi;
        var outer=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=3};
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute,66));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        outer.RowStyles.Add(new RowStyle(SizeType.Absolute,62));Controls.Add(outer);
        outer.Controls.Add(Style.Label("快速配置",22,Style.Text),0,0);
        var tabs=new ThemeTabs();outer.Controls.Add(tabs,0,1);
        var deep=new Panel {Text="DeepSeek 一键配置"};
        var bailian=new Panel {Text="百炼 · 小野杏"};
        tabs.AddPages(deep,bailian);
        BuildDeepSeek(deep);BuildBailian(bailian);RefreshStates();
        var footer=Buttons();outer.Controls.Add(footer,0,2);
        done=Style.Button("完成",()=>{if(active!=null)active.Cancel();else Close();});footer.Controls.Add(done);
        advanced=Style.Button("高级设置",()=>{DialogResult=DialogResult.Retry;Close();});footer.Controls.Add(advanced);
        FormClosing+=(s,e)=>{if(active!=null)active.Cancel();};
    }
    static FlowLayoutPanel Buttons() {
        return new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
    }
    static TableLayoutPanel Page(Panel tab) {
        var panel=new TableLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(18)};
        tab.Controls.Add(new ThemeScrollView(panel,"垂直滚动条"));return panel;
    }
    static void Row(TableLayoutPanel panel,Control control,int height) {
        int index=panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,height));panel.Controls.Add(control,0,index);
    }
    void KeyRow(TableLayoutPanel panel,TextBox box,string label,string officialPage) {
        var row=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,148));
        box.AccessibleName=label;box.Margin=new Padding(4,8,6,2);
        box.BackColor=Style.Panel;box.ForeColor=Style.Text;
        row.Controls.Add(box,0,0);inputs.Add(box);
        var help=Style.Button("获取密钥 ↗",()=>Process.Start(new ProcessStartInfo(officialPage){UseShellExecute=true}));
        help.Dock=DockStyle.Fill;row.Controls.Add(help,1,0);Row(panel,row,42);
    }
    void BuildDeepSeek(Panel tab) {
        var panel=Page(tab);
        Row(panel,Style.Label("粘贴 DeepSeek API 密钥，再打开需要的功能。",12,Style.Text),36);
        KeyRow(panel,deepKey,"DeepSeek API 密钥","https://platform.deepseek.com/api_keys");
        var grid=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=4};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,146));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<4;i++) {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            features[i]=new ThemeSwitch {Text=QuickPresets.Labels[i],Dock=DockStyle.Fill,Checked=i==0};
            states[i]=Style.Label("",10,Style.Muted);
            states[i].AutoEllipsis=true;states[i].AutoSize=false;states[i].Dock=DockStyle.Fill;
            grid.Controls.Add(features[i],0,i);grid.Controls.Add(states[i],1,i);inputs.Add(features[i]);
        }
        Row(panel,grid,144);
        Row(panel,Style.Label("测试会发送软件自带的样例，可能产生少量调用费用。",10,Style.Muted),32);
        var actions=Buttons();Row(panel,actions,57);
        AddAction(actions,"测试并保存",()=>Run(false,false));
        AddAction(actions,"试听女声",()=>Run(false,true));
        deepStatus.Dock=DockStyle.Fill;deepStatus.AutoSize=false;Row(panel,deepStatus,54);
    }
    void BuildBailian(Panel tab) {
        var panel=Page(tab);
        Row(panel,Style.Label("只更换日文朗读为「小野杏」。",13,Style.Text),42);
        Row(panel,Style.Label("请输入阿里云百炼北京地域的 API 密钥。",11,Style.Muted),40);
        KeyRow(panel,bailianKey,"百炼 API 密钥","https://bailian.console.aliyun.com/");
        var actions=Buttons();Row(panel,actions,58);
        AddAction(actions,"测试并保存",()=>Run(true,false));
        AddAction(actions,"试听小野杏",()=>Run(true,true));
        bailianStatus.Dock=DockStyle.Fill;bailianStatus.AutoSize=false;Row(panel,bailianStatus,75);
    }
    void AddAction(FlowLayoutPanel actions,string title,Action click) {
        var button=Style.Button(title,click);actions.Controls.Add(button);inputs.Add(button);
    }
    void RefreshStates() {
        for(int i=0;i<4;i++) states[i].Text=QuickPresets.Get(Result,i).IsConfigured?"已配置":"未配置";
        deepStatus.Text=QuickPresets.SavedKey(Result,false).Length==0?"":"留空可使用该服务已保存的密钥。";
        bailianStatus.Text=QuickPresets.SavedKey(Result,true).Length==0?"":"留空可使用该服务已保存的密钥。";
    }
    async void Run(bool bailian,bool audition) {
        if(active!=null) return;
        var status=bailian?bailianStatus:deepStatus;
        var field=bailian?bailianKey:deepKey;
        string key=field.Text.Trim();
        if(key.Length==0) key=QuickPresets.SavedKey(Result,bailian);
        if(key.Length==0) {status.Text="请先粘贴对应服务的 API 密钥。";field.Focus();return;}
        var selected=bailian||audition?new[]{3}:Enumerable.Range(0,4).Where(i=>features[i].Checked).ToArray();
        if(selected.Length==0) {status.Text="请至少打开一项功能。";return;}
        var cancel=new CancellationTokenSource();active=cancel;
        foreach(var input in inputs) input.Enabled=false;
        advanced.Enabled=false;
        done.Text="取消";
        var next=Result.Clone();
        var passed=new List<int>();
        try {
            foreach(int feature in selected) {
                var profile=bailian?QuickPresets.OnoAnna(key):QuickPresets.DeepSeek(feature,key);
                Label line=bailian||audition?status:states[feature];
                line.Text=audition?"正在生成试听…":"正在测试…";
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token)) {
                    timeout.CancelAfter(TimeSpan.FromSeconds(18));
                    try {
                        if(audition) {
                            var sample=new Settings {Speech=profile};
                            await new JapaneseSpeech().PlayAsync(api,sample,QuickPresets.SampleText,timeout.Token);
                            cancel.Token.ThrowIfCancellationRequested();
                            line.Text="试听完成。";
                        } else {
                            await QuickPresets.Check(api,feature,profile,timeout.Token);
                            cancel.Token.ThrowIfCancellationRequested();
                            QuickPresets.Set(next,feature,profile);
                            passed.Add(feature);line.Text="测试通过";
                        }
                    } catch(OperationCanceledException) {
                        cancel.Token.ThrowIfCancellationRequested();line.Text="服务连接或响应超时。";
                    } catch(HttpRequestException) {
                        cancel.Token.ThrowIfCancellationRequested();line.Text="无法连接服务，请检查网络后重试。";
                    } catch(Exception ex) {
                        cancel.Token.ThrowIfCancellationRequested();line.Text=ex.Message;
                    }
                }
            }
            if(!audition&&passed.Count>0) {
                cancel.Token.ThrowIfCancellationRequested();
                next.Save();Result=next;Saved=true;field.Clear();
                status.Text=bailian?"已保存小野杏朗读。":"已保存 "+passed.Count+" 项。失败或未勾选的项目保留原配置。";
            } else if(!audition&&!bailian) status.Text="未保存。请根据各项提示检查后重试。";
        } catch(OperationCanceledException) {
            if(!IsDisposed) status.Text="已取消，本次未保存。";
        } catch {
            if(!IsDisposed) status.Text="无法保存配置，请检查本机配置目录是否可写。";
        } finally {
            active=null;cancel.Dispose();
            if(!IsDisposed) {
                foreach(var input in inputs) input.Enabled=true;
                advanced.Enabled=true;done.Text="完成";
            }
        }
    }
}
}
