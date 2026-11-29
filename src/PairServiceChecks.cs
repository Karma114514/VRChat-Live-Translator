using System;
using System.Drawing;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class PairServiceChecksWindow : Form {
    readonly Api api;
    readonly Settings settings;
    readonly InterfaceText ui;
    readonly Button[] actions=new Button[4];
    readonly ToolTip feedbackTips=new ToolTip {ShowAlways=true};
    CancellationTokenSource running;
    bool closing;

    internal PairServiceChecksWindow(Api api,Settings settings,InterfaceText ui) {
        this.api=api;this.settings=settings;this.ui=ui;
        PairUi.StyleForm(this);
        Text=ui.Get("serviceChecks");ClientSize=new Size(710,378);
        MinimumSize=new Size(600,409);StartPosition=FormStartPosition.CenterParent;
        MaximizeBox=MinimizeBox=ShowInTaskbar=false;
        var body=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16,10,16,10),ColumnCount=3,RowCount=6};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,119));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute,74));
        for(int i=0;i<4;i++) body.RowStyles.Add(new RowStyle(SizeType.Absolute,54));
        body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var help=Style.Label(ui.Get("serviceChecksHelp"),11,Style.Muted);
        help.AutoSize=false;help.Dock=DockStyle.Fill;
        body.Controls.Add(help,0,0);body.SetColumnSpan(help,3);
        string[] titles={"textTranslation","speechRecognition","imageText","readAloud"};
        for(int i=0;i<titles.Length;i++) {
            int service=i;
            var caption=Style.Label(ui.Get(titles[i]),11,Style.Text);
            caption.Anchor=AnchorStyles.Left;
            var feedback=Style.Label(ui.Get(IsAvailable(settings,i)?"serviceCheckReady":"serviceCheckMissing"),10,Style.Muted);
            feedback.TextAlign=ContentAlignment.MiddleLeft;feedback.AutoSize=false;
            feedback.Dock=DockStyle.Fill;feedback.AutoEllipsis=true;
            feedback.AccessibleRole=AccessibleRole.StatusBar;
            feedback.AccessibleName=caption.Text+" · "+feedback.Text;
            var button=PairUi.Action(ui.Get("setupTest"),()=>Test(service,feedback));
            button.Dock=DockStyle.Fill;button.Enabled=IsAvailable(settings,i);
            button.AccessibleName=caption.Text+" · "+button.Text;
            actions[i]=button;
            body.Controls.Add(caption,0,i+1);body.Controls.Add(feedback,1,i+1);body.Controls.Add(button,2,i+1);
        }
        var close=PairUi.Action(ui.Get("serviceCheckClose"),Close);
        close.Dock=DockStyle.Fill;
        body.Controls.Add(close,2,5);CancelButton=close;
        Controls.Add(body);
        FormClosing+=(s,e)=>CancelRunning();
    }

    internal static bool IsAvailable(Settings settings,int service) {
        bool inherits=QuickPresets.CanReuseDeepSeekKey(settings.Translation);
        switch(service) {
            case 0: return settings.Translation.IsConfigured;
            case 1: return settings.Recognition.IsConfigured||inherits;
            case 2: return settings.Ocr.IsConfigured||inherits;
            case 3: return inherits;
            default: return false;
        }
    }
    internal static async Task CheckAsync(Api api,Settings settings,int service,InterfaceText ui,CancellationToken token) {
        var sample=new Settings {Translation=settings.Translation,Ocr=settings.Ocr,Recognition=settings.Recognition};
        if(!IsAvailable(settings,service)) throw new InvalidOperationException(ui.Get("serviceCheckMissing"));
        switch(service) {
            case 0:
                CheckAddress(sample.Translation,ui);
                await api.TranslatePair(sample,"Hello!",PairLanguage.Get("en"),PairLanguage.Get("es"),ui,token).ConfigureAwait(false);
                break;
            case 1:
                if(!sample.Recognition.IsConfigured) sample.Recognition=QuickPresets.DeepSeek(1,settings.Translation.Key());
                CheckAddress(sample.Recognition,ui);
                await api.Transcribe(sample,QuickPresets.Fixture("wav"),ui,token).ConfigureAwait(false);
                break;
            case 2:
                if(!sample.Ocr.IsConfigured) sample.Ocr=QuickPresets.ScreenshotRecognition(settings.Translation.Key());
                CheckAddress(sample.Ocr,ui);
                await api.RecognizeScreenshot(sample,QuickPresets.Fixture("png"),ui,token).ConfigureAwait(false);
                break;
            case 3:
                await api.SynthesizeSpeech(QuickPresets.DeepSeek(3,settings.Translation.Key()),QuickPresets.SampleText,ui,token).ConfigureAwait(false);
                break;
            default: throw new ArgumentOutOfRangeException("service");
        }
        token.ThrowIfCancellationRequested();
    }
    static void CheckAddress(EndpointSettings endpoint,InterfaceText ui) {
        Uri address;
        if(!EndpointSettings.TryUrl(endpoint.Url,out address))
            throw new InvalidOperationException(ui.Get("endpointRequired"));
    }
    void CancelRunning() {
        closing=true;
        if(running!=null) running.Cancel();
    }
    void SetFeedback(int service,Label feedback,string text) {
        feedback.Text=text;
        feedback.AccessibleName=actions[service].AccessibleName+" · "+text;
        feedbackTips.SetToolTip(feedback,text);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {CancelRunning();feedbackTips.Dispose();}
        base.Dispose(disposing);
    }
    async void Test(int service,Label feedback) {
        if(running!=null||!IsAvailable(settings,service)) return;
        using(var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(18))) {
            running=cancellation;
            foreach(var button in actions) button.Enabled=false;
            SetFeedback(service,feedback,ui.Get("testing"));
            string result;
            try {
                await CheckAsync(api,settings,service,ui,cancellation.Token);
                result=ui.Get("setupTestPassed");
            } catch(OperationCanceledException) {result=ui.Get("connectionTimeout");}
            catch(TimeoutException) {result=ui.Get("connectionTimeout");}
            catch(HttpRequestException) {result=ui.Get("serviceCheckNetwork");}
            catch(ApiResponseException ex) {result=ex.Message;}
            catch(InvalidOperationException ex) {result=ex.Message;}
            catch {result=ui.Get("connectionTestFailed");}
            finally {running=null;}
            if(closing||IsDisposed) return;
            SetFeedback(service,feedback,result);
            for(int i=0;i<actions.Length;i++) actions[i].Enabled=IsAvailable(settings,i);
        }
    }
}
}
