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

    Form screenshotRegionResult;
    Action restoreScreenshotWindow;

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
        if(pending!=null) {pending.Cancel();if(screenshotRegionResult!=null)screenshotRegionResult.Close();}
        if(screenshotOverlay!=null&&!screenshotOverlay.IsDisposed) screenshotOverlay.Close();
        var restore=restoreScreenshotWindow;
        restoreScreenshotWindow=null;
        if(restore!=null) restore();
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
        if(voiceOutputSetupOpen||voice!=null||resourcesDisposed||IsComposing()) return;
        if(screenshotOperation!=null||screenshotOverlay!=null) {CancelScreenshotFromWindow();return;}
        if(!CanRecognizeScreenshot()) {status.Text=ui.Get("screenshotConfigure");return;}
        if(screenshotRegionResult!=null) screenshotRegionResult.Close();

        InvalidatePending();
        var operation=new CancellationTokenSource();
        screenshotOperation=operation;
        var token=operation.Token;
        var snapshot=settings.Clone();
        var first=languages[0];
        var second=languages[1];
        status.Text=ui.Get("screenshotSelect");
        UpdateActions();
        var previousState=WindowState;
        bool wasVisible=Visible,restored=false;
        Action restore=()=>{
            if(restored||resourcesDisposed||IsDisposed)return;
            restored=true;
            if(wasVisible&&!Visible){WindowState=previousState;Show();}
        };
        restoreScreenshotWindow=restore;
        bool showingRegion=false;
        try {
            // Remove the window from composition before DwmFlush. Minimizing leaves animated frames.
            CloseModes(true);CloseTranslationDrawer();CloseToolsDrawer();
            if(wasVisible&&previousState!=FormWindowState.Minimized)Hide();
            var desktop=ScreenSnipRegion.GetCaptureBounds();
            byte[] png;
            Rectangle selected;
            using(var frame=await Task.Run(()=>ScreenSnipRegion.CaptureAfterHide(desktop,token),token)) {
                if(!ScreenshotCurrent(operation)) return;
                using(var overlay=new ScreenSnipRegion(desktop,frame,ui.Get("screenshotSelect"))) {
                    screenshotOverlay=overlay;
                    try {
                        if(overlay.ShowDialog()!=DialogResult.OK) {
                            if(ScreenshotCurrent(operation)) status.Text=ui.Get("screenshotCancelled");
                            return;
                        }
                        selected=overlay.Selection;
                    } finally { screenshotOverlay=null; }
                }
                if(!ScreenshotCurrent(operation)) return;
                status.Text=ui.Get("screenshotRecognizing");
                png=await Task.Run(()=>ScreenSnipRegion.EncodeRegion(frame,selected),token);
            }
            if(!ScreenshotCurrent(operation)) return;
            selected.Offset(desktop.Location);
            await RunSelection(operation,snapshot,png,first,second,selected,restore);
            showingRegion=screenshotRegionResult!=null;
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
            if(screenshotOperation==operation) {
                if(!showingRegion) restore();
                restoreScreenshotWindow=null;
                screenshotOperation=null;
            }
            operation.Dispose();
            if(!resourcesDisposed&&!IsDisposed) UpdateActions();
        }
    }
    internal static string ScreenshotMessage(string text) {
        string value=VrcChatbox.Normalize(text).Trim();
        // OCR inserts group spacers and layout line breaks. Only fold if VRChat would reject the message.
        if(VrcChatbox.Validate(value)==ChatboxResult.TooLong)
            value=System.Text.RegularExpressions.Regex.Replace(value,@"[ \t]*\n[ \t\n]*"," ");
        return value;
    }
    string ScreenshotAction(string text,bool send) {
        if(!send) return ui.Get(CopyClipboardText(text,"copied","clipboardBusy")?"copied":"clipboardBusy");
        if(ListenCapture.FindVrChat()==0)return ui.Get("captureSendNoGame");
        var outcome=chatbox.Submit(ScreenshotMessage(text),System.Diagnostics.Stopwatch.GetTimestamp());
        if(outcome==ChatboxResult.Submitted||outcome==ChatboxResult.Duplicate) {
            var receipt=ui.Get(chatboxSubmitted?"chatboxSubmitted":"chatboxFirstSubmit");
            chatboxSubmitted=true;
            return receipt;
        }
        return ui.Get(outcome==ChatboxResult.TooLong?"chatboxLimit":
            outcome==ChatboxResult.Invalid?"chatboxInvalid":"chatboxFailed");
    }
    async Task RunSelection(CancellationTokenSource op,Settings snapshot,byte[] png,PairLanguage first,PairLanguage second,
        Rectangle selected,Action restore) {
        var pending=new VrCaptureResult(new VrCaptureBlock[0],"","",new VrCaptureInput(png,null));
        bool done=false;
        Action<DesktopScreenshotRegionWindow> swap=window=>{
            var old=screenshotRegionResult;
            screenshotRegionResult=window;
            window.Submit=ScreenshotAction;
            window.FormClosed+=(s,e)=>{
                if(screenshotRegionResult!=window)return;
                screenshotRegionResult=null;
                if(ScreenshotCurrent(op))op.Cancel();
                restore();
            };
            if(old!=null)old.Close();
            try {window.Show();} catch {screenshotRegionResult=null;window.Dispose();throw;}
        };
        swap(new DesktopScreenshotRegionWindow(pending,ui,selected,false,ui.Get("screenshotRecognizing")));
        try {
            await TranslateCapturedImage(op,snapshot,png,first,second,result=>{
                if(String.IsNullOrWhiteSpace(result.Translation)) {
                    pending=result;
                    swap(new DesktopScreenshotRegionWindow(result,ui,selected,false,ui.Get("translating")));
                    return;
                }
                swap(new DesktopScreenshotRegionWindow(result,ui,selected));
                done=true;
            });
        } catch(Exception ex) {
            if(ScreenshotCurrent(op)) status.Text=ex is OperationCanceledException?ui.Get("screenshotTimeout"):ui.Get("screenshotFailed");
        }
        if(!ScreenshotCurrent(op)||screenshotRegionResult==null||done) return;
        var error=new DesktopScreenshotRegionWindow(pending,ui,selected,false,status.Text,true);
        error.Retry=async ()=>{
            if(screenshotOperation!=null||resourcesDisposed)return;
            using(var retry=new CancellationTokenSource()) {
                screenshotOperation=retry;restoreScreenshotWindow=restore;
                try {await RunSelection(retry,settings.Clone(),png,languages[0],languages[1],selected,restore);}
                catch {restore();status.Text=ui.Get("screenshotFailed");}
                finally {if(screenshotOperation==retry){screenshotOperation=null;restoreScreenshotWindow=null;UpdateActions();}}
            }
        };
        swap(error);
    }
    async Task TranslateCapturedImage(CancellationTokenSource operation,Settings snapshot,byte[] png,PairLanguage first,PairLanguage second,
        Action<VrCaptureResult> swap) {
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
        if(String.IsNullOrWhiteSpace(recognized)){status.Text=ui.Get("screenshotFailed");return;}
        swap(new VrCaptureResult(new[]{new VrCaptureBlock(recognized,"")},"","",capture));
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
            if(String.IsNullOrWhiteSpace(result.Translation)){status.Text=ui.Get("translateFailed");return;}
            ApplyDetectedText(resultSide,result.Original,result.Translation,fromScreenshot:true,detectedScreenshotSource:detected,
                screenshot:result);
            swap(result);
        }
    }
    void ShowDesktopScreenshot(VrCaptureResult result,int id) {
        if(result==null||result.Png==null||screenshotOperation!=null)return;
        if(screenshotRegionResult!=null) screenshotRegionResult.Close();
        Rectangle area;
        using(var frame=VrCaptureArtwork.Open(result.Png))
            area=VrCaptureGeometry.FitImage(Rectangle.Inflate(Screen.FromControl(this).WorkingArea,-40,-64),frame.Size);
        var window=new DesktopScreenshotRegionWindow(result,ui,area,true);
        screenshotRegionResult=window;
        window.Submit=ScreenshotAction;
        window.Favorite=()=>{try {vrHistory.ToggleFavorite(id);status.Text=ui.Get(vrHistory.IsFavorite(id)?"captureFavorite":"captureUnfavorite");}
            catch {status.Text=ui.Get("saveFailed");}};
        window.SaveImages=async ()=>{
            string folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"VRC Translate");
            try {await Task.Run(()=>VrCaptureArtwork.Save(result,folder));status.Text=ui.Get("captureSaved");}
            catch {status.Text=ui.Get("saveFailed");}
        };
        window.FormClosed+=(s,e)=>{if(screenshotRegionResult==window)screenshotRegionResult=null;};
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
