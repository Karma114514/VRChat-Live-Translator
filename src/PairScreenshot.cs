using System;
using System.Drawing;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton captureButton=new IconButton("capture");
    CancellationTokenSource screenshotOperation;
    ScreenSnipRegion screenshotOverlay;
    PairLanguage screenshotSourceLanguage;
    DesktopScreenshotResultWindow desktopScreenshotResult;

    bool CanRecognizeScreenshot() {
        return settings.Translation.IsConfigured&&
            (settings.Ocr.IsConfigured||QuickPresets.CanReuseDeepSeekKey(settings.Translation));
    }
    void InitializeScreenshot() {
        captureButton.Click+=(s,e)=>BeginScreenshot();
    }
    void RefreshCaptureButton() {
        if(resourcesDisposed) return;
        string label=ui.Get("screenshotTranslate");
        captureButton.Enabled=voice==null&&!IsComposing();
        string setup=CanRecognizeScreenshot()?null:ui.Get("screenshotConfigure");
        captureButton.ForeColor=setup==null?Style.Text:DesktopTheme.Current.Disabled;
        captureButton.AccessibleDescription=setup??"";
        if(captureButton.AccessibleName!=label) captureButton.AccessibleName=label;
        string shortcut=DesktopShortcutText(DesktopShortcutAction.Screenshot);
        SetTooltipText(captureButton,setup??(DesktopShortcutOccupied(DesktopShortcutAction.Screenshot)?
            ui.Get("desktopShortcutOccupied",shortcut):shortcut.Length==0?label:label+" ("+shortcut+")"));
        UpdateCaptureCaption();
    }
    void UpdateCaptureCaption() {
        string label=ui.Get(footerTextOnly?"screenshotButtonShort":"screenshotTranslate");
        captureButton.SetCaption(label,FooterShortcut(captureButton,DesktopShortcutAction.Screenshot,label));
    }
    void CancelScreenshot() {
        var pending=screenshotOperation;
        screenshotOperation=null;
        if(pending!=null) pending.Cancel();
        if(screenshotOverlay!=null&&!screenshotOverlay.IsDisposed) screenshotOverlay.Close();
    }
    void CancelScreenshotFromWindow() {
        CancelScreenshot();
        Queue();
        status.Text=ui.Get("screenshotCancelled");
    }
    bool ScreenshotCurrent(CancellationTokenSource operation) {
        return !resourcesDisposed&&!IsDisposed&&screenshotOperation==operation&&!operation.IsCancellationRequested;
    }
    async void BeginScreenshot() {
        if(settingsOpen||voice!=null||resourcesDisposed||IsComposing()) return;
        if(screenshotOverlay!=null) {CancelScreenshotFromWindow();return;}
        if(!CanRecognizeScreenshot()) {status.Text=ui.Get("screenshotConfigure");return;}
        if(desktopScreenshotResult!=null) desktopScreenshotResult.Close();
        InvalidatePending();
        var operation=new CancellationTokenSource();
        screenshotOperation=operation;
        var token=operation.Token;
        var snapshot=settings.Clone();
        var first=languages[0];
        var second=languages[1];
        status.Text=ui.Get("screenshotSelect");
        UpdateActions();
        try {
            var desktop=ScreenSnipRegion.GetCaptureBounds();
            byte[] png;
            using(var frame=await Task.Run(()=>ScreenSnipRegion.CaptureDesktop(desktop))) {
                if(!ScreenshotCurrent(operation)) return;
                Rectangle selected;
                using(var overlay=new ScreenSnipRegion(desktop,frame,ui.Get("screenshotSelect"))) {
                    screenshotOverlay=overlay;
                    try {
                        if(overlay.ShowDialog(this)!=DialogResult.OK) {
                            if(ScreenshotCurrent(operation)) status.Text=ui.Get("screenshotCancelled");
                            return;
                        }
                        selected=overlay.Selection;
                    } finally { screenshotOverlay=null; }
                }
                if(!ScreenshotCurrent(operation)) return;
                if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
                status.Text=ui.Get("screenshotRecognizing");
                png=await Task.Run(()=>ScreenSnipRegion.EncodeRegion(frame,selected),token);
            }
            if(!ScreenshotCurrent(operation)) return;
            await TranslateCapturedImage(operation,snapshot,png,first,second);
        } catch(OperationCanceledException) {
            if(ScreenshotCurrent(operation)) status.Text=ui.Get("screenshotTimeout");
        } catch(ApiResponseException ex) {
            if(ScreenshotCurrent(operation)) status.Text=ex.Message;
        } catch(HttpRequestException) {
            if(ScreenshotCurrent(operation)) status.Text=ui.Get("screenshotNetwork");
        } catch(InvalidOperationException ex) {
            if(ScreenshotCurrent(operation)) status.Text=ex.Message;
        } catch {
            if(ScreenshotCurrent(operation)) status.Text=ui.Get("screenshotFailed");
        } finally {
            if(screenshotOperation==operation) screenshotOperation=null;
            operation.Dispose();
            if(!resourcesDisposed&&!IsDisposed) UpdateActions();
        }
    }
    async Task TranslateCapturedImage(CancellationTokenSource operation,Settings snapshot,byte[] png,PairLanguage first,PairLanguage second) {
        if(!snapshot.Ocr.IsConfigured) snapshot.Ocr=QuickPresets.ScreenshotRecognition(snapshot.Translation.Key());
        ScreenOcrBlock[] blocks;
        var capture=new VrCaptureInput(png,null);
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)) {
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            try {
                blocks=await ReadScreenshotBlocks(snapshot,capture,first,second,ui,deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
            } catch(InvalidOperationException ex) {
                if(ScreenshotCurrent(operation)) status.Text=ex.Message;
                return;
            }
        }
        if(!ScreenshotCurrent(operation)) return;
        string recognized=String.Join("\n",Array.ConvertAll(blocks,block=>block.Text));
        var detected=Api.DesktopScreenshotByScript(recognized,first,second);
        status.Text=ui.Get("translating");
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)) {
            deadline.CancelAfter(TimeSpan.FromSeconds(18));
            VrCaptureResult result;
            int resultSide;
            try {
                var own=snapshot.PairSwapped?second:first;
                var other=snapshot.PairSwapped?first:second;
                var target=own==PairLanguage.Auto?other:own;
                var alternate=first==PairLanguage.Auto||second==PairLanguage.Auto?null:other;
                result=await api.TranslateScreenshotLayout(snapshot,capture,blocks,target,ui,deadline.Token,alternate,detected);
                detected=result.Detected??PairLanguage.Auto;
                resultSide=result.Target==second?0:1;
                deadline.Token.ThrowIfCancellationRequested();
            } catch(Exception ex) {
                if(!ScreenshotCurrent(operation)) return;
                detected=detected??Api.DesktopScreenshotByScript(recognized,first,second);
                int side=Api.ScreenshotSourceSide(snapshot.PairSwapped,first,second,detected);
                SetTexts(side==0?recognized:"",side==1?recognized:"");
                source=side;
                translatedSide=-1;
                currentResult=false;
                sourceFromVoice=false;
                sourceFromScreenshot=true;
                screenshotSourceLanguage=detected;
                UpdateActions();
                if(ex is OperationCanceledException) status.Text=ui.Get("translateTimeout");
                else if(ex is HttpRequestException) status.Text=ui.Get("translateNetworkFailed");
                else if(ex is ApiResponseException||ex is InvalidOperationException) status.Text=ex.Message;
                else status.Text=ui.Get("translateFailed");
                return;
            }
            if(!ScreenshotCurrent(operation)) return;
            ApplyDetectedText(resultSide,result.Original,result.Translation,fromScreenshot:true,detectedScreenshotSource:detected,
                screenshot:result);
            ShowDesktopScreenshot(result,replyHistoryId);
        }
    }
    void ShowDesktopScreenshot(VrCaptureResult result,int id) {
        if(desktopScreenshotResult!=null) desktopScreenshotResult.Close();
        var window=new DesktopScreenshotResultWindow(result,ui,()=>vrHistory.ToggleFavorite(id),()=>vrHistory.IsFavorite(id));
        desktopScreenshotResult=window;
        window.FormClosed+=(s,e)=>{if(desktopScreenshotResult==window)desktopScreenshotResult=null;};
        window.Show(this);
    }
    async Task<ScreenOcrBlock[]> ReadScreenshotBlocks(Settings snapshot,VrCaptureInput capture,PairLanguage first,PairLanguage second,
        InterfaceText locale,CancellationToken token) {
        ScreenOcrBlock[] candidate=null;
        if(snapshot.LocalScreenshotOcr&&first!=PairLanguage.Auto&&second!=PairLanguage.Auto) {
            using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                budget.CancelAfter(TimeSpan.FromSeconds(3));
                try {
                    var local=await LocalScreenshotOcr.Recognize(capture.Png,new[]{second.Code,first.Code},budget.Token).ConfigureAwait(false);
                    if(LocalScreenshotOcr.Usable(local,capture.Focus.HasValue)) candidate=local;
                } catch(OperationCanceledException) {token.ThrowIfCancellationRequested();}
            }
        }
        return await api.ReadAnchoredScreenshot(snapshot,capture.Png,locale,token,capture.Focus.HasValue,candidate,
            count=>capture.UnreadRegions=count).ConfigureAwait(false);
    }
    async Task<VrCaptureResult> TranslateVrScreenshot(VrCaptureInput capture,CancellationToken cancellation) {
        var snapshot=settings.Clone();
        int ownSide=snapshot.PairSwapped?1:0;
        var own=languages[ownSide];
        var other=languages[1-ownSide];
        var language=own==PairLanguage.Auto?other:own;
        var locale=ui;
        if(!snapshot.Ocr.IsConfigured) snapshot.Ocr=QuickPresets.ScreenshotRecognition(snapshot.Translation.Key());
        ScreenOcrBlock[] blocks;
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            blocks=await ReadScreenshotBlocks(snapshot,capture,own,other,locale,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
        }
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            var candidates=capture.Focus.HasValue?Api.ScreenshotLanguageContext(blocks,capture.Focus.Value):Array.ConvertAll(blocks,block=>block.Text);
            bool cjk=own.Code=="ja"&&(other.Code=="zh-Hans"||other.Code=="zh-Hant")||
                other.Code=="ja"&&(own.Code=="zh-Hans"||own.Code=="zh-Hant");
            var detected=Api.DesktopScreenshotByScript(String.Join("\n",candidates),own,other);
            var translated=await api.TranslateScreenshotLayout(snapshot,capture,blocks,language,locale,timeout.Token,cjk?other:null,detected);
            timeout.Token.ThrowIfCancellationRequested();
            return translated;
        }
    }
}
}
