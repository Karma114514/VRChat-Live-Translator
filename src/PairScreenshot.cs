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
        if(captureButton.AccessibleName!=label) captureButton.AccessibleName=label;
        string shortcut=DesktopShortcutText(DesktopShortcutAction.Screenshot);
        SetTooltipText(captureButton,DesktopShortcutOccupied(DesktopShortcutAction.Screenshot)?
            ui.Get("desktopShortcutOccupied",shortcut):shortcut.Length==0?label:label+" ("+shortcut+")");
        UpdateCaptureCaption();
    }
    void UpdateCaptureCaption() {
        captureButton.SetCaption(compactRail?"":ui.Get("screenshotTranslate"),
            compactRail?"":DesktopShortcutText(DesktopShortcutAction.Screenshot));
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
        string recognized;
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)) {
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            try {
                recognized=await api.RecognizeScreenshot(snapshot,png,ui,deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
            } catch(InvalidOperationException ex) {
                if(ScreenshotCurrent(operation)) status.Text=ex.Message;
                return;
            }
        }
        if(!ScreenshotCurrent(operation)) return;
        VoiceTranslation result=null;
        status.Text=ui.Get("translating");
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(operation.Token)) {
            deadline.CancelAfter(TimeSpan.FromSeconds(18));
            try {
                result=await api.TranslateScreenshotPair(snapshot,recognized,first,second,ui,deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
            } catch { result=null; }
        }
        if(!ScreenshotCurrent(operation)) return;
        if(result==null||result.Source==null) {
            ShowVoiceChoices(recognized,true);
            status.Text=ui.Get("voiceChooseDirection");
            return;
        }
        ApplyDetectedText(result.Source==first?0:1,recognized,result.Text,true);
    }
    async Task<VrCaptureResult> TranslateVrScreenshot(VrCaptureInput capture,CancellationToken cancellation) {
        var snapshot=settings.Clone();
        int ownSide=snapshot.PairSwapped?1:0;
        var own=languages[ownSide];
        var other=languages[1-ownSide];
        var language=own==PairLanguage.Auto?other:own;
        var locale=ui;
        if(!snapshot.Ocr.IsConfigured) snapshot.Ocr=QuickPresets.ScreenshotRecognition(snapshot.Translation.Key());
        ScreenOcrBlock[] blocks=null;
        string original=null;
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            if(capture.Focus.HasValue) blocks=await api.RecognizeScreenshotLayout(snapshot,capture.Png,locale,timeout.Token);
            else original=await api.RecognizeScreenshot(snapshot,capture.Png,locale,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
        }
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            var candidates=blocks==null?new[]{original}:Api.ScreenshotLanguageContext(blocks,capture.Focus.Value);
            var detected=await api.IdentifyScreenshotCjk(snapshot,candidates,own,other,locale,timeout.Token);
            if(detected!=null&&detected==language&&other!=PairLanguage.Auto) language=other;
            if(blocks!=null)
                return await api.TranslateScreenshotLayout(snapshot,capture,blocks,language,locale,timeout.Token);
            string translated=await api.TranslateScreenTo(snapshot,original,language,locale,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return new VrCaptureResult(original,translated,language.Name(locale));
        }
    }
}
}
