using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class VrCaptureResult {
    internal readonly string Original,Translation,Language;
    internal readonly VrCaptureBlock[] Blocks;
    internal readonly string OtherHeader;
    internal readonly VrCaptureInput Capture;
    internal readonly PairLanguage Target,Detected;
    internal byte[] Png {get{return Capture==null?null:Capture.Png;}}
    internal VrCaptureResult(string original,string translation,string language) {
        Original=original;Translation=translation;Language=language;
        var left=original.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var right=translation.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        Blocks=Enumerable.Range(0,Math.Max(left.Length,right.Length)).Select(i=>
            new VrCaptureBlock(i<left.Length?left[i]:"",i<right.Length?right[i]:"")).ToArray();
    }
    internal VrCaptureResult(VrCaptureBlock[] blocks,string language,string otherHeader,VrCaptureInput capture=null,
        PairLanguage target=null,PairLanguage detected=null) {
        Blocks=blocks;Language=language;OtherHeader=otherHeader;
        Capture=capture;Target=target;Detected=detected;
        Original=Join(blocks,otherHeader,false);Translation=Join(blocks,otherHeader,true);
    }
    static string Join(VrCaptureBlock[] blocks,string otherHeader,bool translated) {
        var lines=new List<string>();
        foreach(var block in blocks) {
            if(block.StartsOther) {lines.Add("");lines.Add(otherHeader);}
            else if(block.StartsGroup) lines.Add("");
            lines.Add(translated?block.Translation:block.Original);
        }
        return String.Join("\n",lines);
    }
}

internal sealed class VrCaptureHold {
    long pressedAt;
    bool released,fired;
    internal bool Read(bool available,bool held,long now) {
        if(!available) {released=false;fired=false;pressedAt=0;return false;}
        if(!held) {released=true;fired=false;pressedAt=0;return false;}
        if(!released||fired) return false;
        if(pressedAt==0) pressedAt=now+1;
        if(now+1-pressedAt<600) return false;
        fired=true;
        return true;
    }
}

internal sealed partial class VrPanel {
    const int CaptureFull=23,CapturePartial=24,CaptureClose=25;
    const int CaptureToggle=26,CaptureTrack=27,CaptureBody=28;
    const int CaptureViewMode=60,CaptureOriginal=61,CaptureNext=62,CaptureFavorite=63,CaptureSave=64,CaptureScene=65,HistoryImage=66,CaptureHands=67;
    static readonly Rectangle captureFullButton=new Rectangle(366,479,66,44);
    static readonly Rectangle capturePartialButton=new Rectangle(440,479,66,44);
    readonly VrCaptureHold captureHold=new VrCaptureHold();
    internal Func<bool> ScreenshotReady;
    internal Func<VrCaptureInput,CancellationToken,Task<VrCaptureResult>> TranslateCapture;
    internal Action<bool> SaveCaptureLanguage;
    internal Func<byte[],CancellationToken,Task> PlayScreenshotSound=WavePlayback.PlayAsync;
    CancellationTokenSource overlayCapture;
    VrCaptureGuide captureGuide;
    VrCaptureResult captureResult;
    bool captureFrameHidden;
    Bitmap captureThumbnail;
    long lastHead;
    string capturePanelText;
    int captureCountdown;
    VrCaptureReader captureReader;
    int readerDragY;
    Bitmap captureOriginal,captureArtwork;
    internal Func<string,bool,string> ScreenshotAction;
    int artScroll;
    void ScrollArtwork(int delta) {
        if(captureImageOriginal||capturePaint==null)return;
        int next=Math.Max(0,Math.Min(capturePaint.ScrollRange,artScroll+delta*VrText.Scale));
        if(next==artScroll)return;
        var old=captureArtwork;
        captureArtwork=VrCaptureArtwork.Readable(captureResult,captureOriginal,old.Size,19*VrText.Scale,next,out capturePaint);
        artScroll=next;old.Dispose();updateNeeded=true;
    }
    int captureHistoryId;
    bool captureTextView,captureImageOriginal;
    bool? nextCapturePartial;
    string captureFeedback="";
    long feedbackUntil;
    ulong sceneTranslation;
    VrOverlayTexture sceneTexture;
    bool captureSaveNear,scenePublishPending;
    long sceneRequestedAt;
    VrGameSceneWatch gameSceneWatch;
    VrSceneDismissal sceneDismissal;
    VrCapturePaintReport capturePaint;

    bool CanStartCapture(VrOverlayFrame frame) {
        return TranslateCapture!=null&&overlayCapture==null&&calibrationDraft==null&&!historyOpen&&
            (capturePanelText==null||captureReader!=null)&&!placement.Editing&&
            !frame.Recording&&!frame.CanChooseDirection;
    }

    void PollCaptureShortcut(VrOverlayFrame frame,bool dashboard,long now) {
        if(SaveWorkspace==null&&!dashboard&&!settings().VrWorkspaceConfigured&&!settings().VrCaptureShortcutDisabled&&CanStartCapture(frame)) {
            bool both;
            bool readable=runtime.CaptureSticksPressed(out both);
            if(captureHold.Read(readable,both,now)) BeginOverlayCapture(false);
        } else {
            runtime.ReleaseCaptureInput();
            captureHold.Read(false,false,now);
        }
    }
    internal void TriggerScreenshotShortcut(bool partial) {
        if(runtime!=null&&!suspended&&settings().VrOverlayEnabled&&settings().VrWorkspaceConfigured&&WorkspaceKeysReady&&
            !runtime.DashboardVisible&&CanStartCapture(snapshot()))
            BeginOverlayCapture(partial);
    }

    async void BeginOverlayCapture(bool partial) {
        if(runtime==null||overlayCapture!=null||capturePanelText!=null&&captureReader==null) return;
        if(captureReader!=null) CloseCapture();
        var profile=settings().GetCaptureProfile(runtime.CaptureDevice);
        if(!profile.Completed) {
            calibrationRequired=true;
            ShowCapturePage(locale().Get("vrCalibrationRequired"));
            return;
        }
        if(ScreenshotReady==null||!ScreenshotReady()) {ShowCapturePage(locale().Get("screenshotConfigure"));return;}
        if(runtime.DashboardVisible) {ShowCapturePage(locale().Get("vrCaptureDashboard"));return;}
        var session=runtime;
        var operation=new CancellationTokenSource();
        var token=operation.Token;
        overlayCapture=operation;
        ShowCapturePage(locale().Get("vrCaptureStarting"));
        try {
            var guide=new VrCaptureGuide(session,!partial,profile,clock.ElapsedMilliseconds);
            captureGuide=guide;
            lastHead=clock.ElapsedMilliseconds;
            guide.Show();
            if(partial) {
                ShowCapturePage(locale().Get("vrCaptureDrag"));
                timer.Interval=12;
                return;
            }
            int seconds=VrWorkspaceRules.Countdown(settings().VrScreenshotCountdown);
            long deadline=clock.ElapsedMilliseconds+seconds*1000;
            if(seconds==0) {
                HideWristForFrame(session);
                guide.SetVisible(false);
                await Task.Delay(70,token);
            }
            for(int second=seconds;second>0;second--) {
                if(!CaptureCurrent(operation,session)) return;
                if(session.DashboardVisible) {CloseCapture();return;}
                captureCountdown=second;
                ShowCapturePage(locale().Get("vrCaptureCountdown"));
                PlayCaptureCue(false,token);
                long next=deadline-(second-1)*1000;
                if(second==1) {
                    await Task.Delay((int)Math.Max(0,next-150-clock.ElapsedMilliseconds),token);
                    if(!CaptureCurrent(operation,session)) return;
                    HideWristForFrame(session);
                    guide.SetVisible(false);
                }
                await Task.Delay((int)Math.Max(0,next-clock.ElapsedMilliseconds),token);
            }
            if(CaptureCurrent(operation,session)) {
                captureCountdown=0;
                await CaptureAndTranslate(operation,session,guide);
            }
        } catch(OperationCanceledException) {}
        catch {if(CaptureCurrent(operation,session)) FailCapture(locale().Get("vrCaptureNoFrame"));}
    }

    bool CaptureCurrent(CancellationTokenSource operation,VrRuntime session) {
        return !disposed&&overlayCapture==operation&&runtime==session&&!operation.IsCancellationRequested;
    }

    void UpdateCaptureGuide(long now,bool dashboard,bool aimsAtWrist) {
        var guide=captureGuide;
        try {
            VrTransform head;
            if(runtime.Pose(0,out head)) lastHead=now;
            if(dashboard||now-lastHead>1050||now-guide.OpenedAt>90000) {CloseCapture();return;}
            if(guide.Full) return;
            switch(guide.Poll(now,!aimsAtWrist)) {
                case VrGuideAction.Cancel: CloseCapture();return;
                case VrGuideAction.Capture:
                    FinishGuideCapture(overlayCapture,runtime,guide);
                    return;
            }
            if(guide.IsDragging&&!captureFrameHidden) HideWristForFrame(runtime);
            if(!guide.IsDragging&&captureFrameHidden) captureFrameHidden=false;
            guide.SetInteractive(!guide.TwoHanded&&(guide.IsDragging||!aimsAtWrist));
            guide.Paint();
        } catch {FailCapture(locale().Get("vrCaptureNoFrame"));}
    }

    async void FinishGuideCapture(CancellationTokenSource operation,VrRuntime session,VrCaptureGuide guide) {
        await CaptureAndTranslate(operation,session,guide);
    }
    void HideWristForFrame(VrRuntime session) {
        captureFrameHidden=true;
        RestWrist();
        if(displayed) session.Hide(handle);
        displayed=VisibleConfirmed=false;
        ResetCapturePointer();
    }

    async Task CaptureAndTranslate(CancellationTokenSource operation,VrRuntime session,VrCaptureGuide guide) {
        bool captured=false;
        Bitmap frozen=null;
        var token=operation.Token;
        try {
            if(!CaptureCurrent(operation,session)) return;
            if(session.DashboardVisible) {ShowCapturePage(locale().Get("vrCaptureDashboard"));return;}
            VrTransform? head=null;
            try {head=session.CaptureHead();}
            catch(InvalidOperationException) {if(guide.NeedsShutterPose) throw;}
            VrCapturePlacement placement;
            var selection=guide.Selection(head,out placement);
            PointF? focus=guide.Full?(PointF?)new PointF(.5f,.5f):null;
            // CaptureEye queues the GPU copy before returning. Overlay destruction and OCR follow it.
            var pending=session.CaptureEye(selection.Pixels,token);
            sceneDismissal=new VrSceneDismissal(head);
            if(head.HasValue) StartSceneWatch(operation,session,guide.Eye,head.Value);
            CloseCaptureGuide();
            PlayCaptureCue(true,token);
            captureFrameHidden=false;
            ShowCapturePage(locale().Get("vrCaptureStarting"));
            frozen=await pending;
            if(!CaptureCurrent(operation,session)) return;
            var warped=await Task.Run(()=>selection.Rectify(frozen,token),token);
            if(!ReferenceEquals(warped,frozen)) {frozen.Dispose();frozen=warped;}
            if(!CaptureCurrent(operation,session)) return;
            captured=true;
            var png=await Task.Run(()=>VrCaptureInput.Freeze(frozen),token);
            if(!CaptureCurrent(operation,session)) return;
            SetCaptureThumbnail(frozen);
            frozen.Dispose();
            frozen=null;
            ShowCapturePage(locale().Get("vrCaptureFrameTaken"));
            var input=new VrCaptureInput(png,focus,head,placement);
            if(!CaptureCurrent(operation,session)) return;
            retryCapture=input;retryPartial=!guide.Full;
            var result=await TranslateCapture(input,token);
            if(!CaptureCurrent(operation,session)) return;
            SetCaptureThumbnail(null);
            OpenLiveCaptureResult(result,!guide.Full);
        } catch(OperationCanceledException) {
            if(CaptureCurrent(operation,session)) ShowCapturePage(locale().Get("screenshotTimeout"));
        } catch(ApiResponseException ex) {
            if(CaptureCurrent(operation,session)) ShowCapturePage(ex.Message);
        } catch(HttpRequestException) {
            if(CaptureCurrent(operation,session)) ShowCapturePage(locale().Get("screenshotNetwork"));
        } catch(InvalidOperationException ex) {
            if(CaptureCurrent(operation,session)) ShowCapturePage(captured?ex.Message:locale().Get("vrCaptureNoFrame"));
        } catch {
            if(CaptureCurrent(operation,session)) ShowCapturePage(locale().Get(captured?"screenshotFailed":"vrCaptureNoFrame"));
        } finally {
            if(frozen!=null) frozen.Dispose();
            if(overlayCapture==operation) {CloseCaptureGuide();overlayCapture=null;operation.Dispose();captureFrameHidden=false;updateNeeded=true;}
        }
    }

    async void StartSceneWatch(CancellationTokenSource operation,VrRuntime session,VrCaptureGeometry eye,VrTransform head) {
        try {
            var baseline=await session.ReadSceneProbe(operation.Token);
            if(CaptureCurrent(operation,session)) gameSceneWatch=new VrGameSceneWatch(eye,head,baseline,clock.ElapsedMilliseconds);
        } catch(InvalidOperationException) {}
        catch(ExternalException) {}
        catch(TimeoutException) {}
        catch(OperationCanceledException) {}
    }

    async void PlayCaptureCue(bool shutter,CancellationToken token) {
        try {await PlayScreenshotSound(VrCaptureCue.Wave(shutter),token);}
        catch(Exception) {} // Unavailable audio output must not interrupt a screenshot.
    }

    void ShowCapturePage(string message) {
        if(capturePanelText==null) ResetCapturePointer();
        capturePanelText=message;
        updateNeeded=true;
    }
    void ResetCapturePointer() {
        pressed=0;paintedChatboxTicket=paintedReviseTicket=-1;
        mousePosition.Clear();lastPointer=Point.Empty;
        captureSaveNear=false;
        updateNeeded=true;
    }
    void CloseCaptureGuide() {
        var guide=captureGuide;
        captureGuide=null;
        timer.Interval=33;
        if(guide!=null) guide.Dispose();
    }
    void FailCapture(string message) {
        CloseCapture();
        ShowCapturePage(message);
    }
    void CloseCapture() {
        CloseCalibration();
        CloseCaptureGuide();
        var operation=overlayCapture;
        overlayCapture=null;calibrationRequired=false;captureResult=null;captureReader=null;capturePanelText=null;captureFrameHidden=false;captureCountdown=0;
        SetCaptureThumbnail(null);
        ResetCaptureResult();
        gameSceneWatch=null;
        sceneDismissal=null;
        if(runtime!=null) runtime.ReleaseLocomotionInput();
        if(operation!=null) {operation.Cancel();operation.Dispose();}
        ResetCapturePointer();
    }
    void ResetCaptureResult() {
        CloseCaptureScene();
        scenePublishPending=false;
        if(captureOriginal!=null) {captureOriginal.Dispose();captureOriginal=null;}
        if(captureArtwork!=null) {captureArtwork.Dispose();captureArtwork=null;}
        captureHistoryId=0;nextCapturePartial=null;captureSaveNear=false;
        captureImageOriginal=false;captureTextView=false;captureFeedback="";
        retryCapture=null;capturePaint=sceneReport=null;artScroll=sceneScroll=0;
    }
    void OpenCaptureResult(VrCaptureResult result,int historyId) {
        ResetCaptureResult();
        captureResult=result;captureHistoryId=historyId;
        captureReader=new VrCaptureReader(result,buttonFont,labelFont,locale().Get("vrCaptureOther"));
        if(result.Png!=null) {
            captureOriginal=VrCaptureArtwork.Open(result.Png);
            captureArtwork=VrCaptureArtwork.Readable(result,captureOriginal,new Size(CaptureImageBounds().Width*VrText.Scale,CaptureImageBounds().Height*VrText.Scale),19*VrText.Scale,0,out capturePaint);
            if(!capturePaint.Complete) captureFeedback=CaptureCoverageCaption(locale(),capturePaint);
        }
        captureTextView=captureOriginal==null;
        ShowCapturePage("");
    }
    void OpenLiveCaptureResult(VrCaptureResult result,bool partial) {
        OpenCaptureResult(result,History==null?0:History.AddScreenshot(result));
        nextCapturePartial=partial;
        if(sceneDismissal==null) sceneDismissal=new VrSceneDismissal(result.Capture==null?null:result.Capture.HeadAtShutter);
        if(settings().VrCaptureInView) RequestCaptureScene();
    }
    void OpenCaptureHistory(VrHistoryEntry entry) {
        if(entry==null||entry.Screenshot==null) return;
        SetHistoryOpen(false);
        gameSceneWatch=null;
        sceneDismissal=null;
        try {OpenCaptureResult(entry.Screenshot,entry.Id);}
        catch {FailCapture(locale().Get("screenshotFailed"));}
    }
    async void SaveCaptureImages() {
        var result=captureResult;
        if(result==null||result.Png==null) return;
        string message;
        try {
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"VRC Translate");
            if(!Path.IsPathRooted(folder)) folder=Path.Combine(Settings.Folder,"Screenshots");
            await Task.Run(()=>VrCaptureArtwork.Save(result,folder));
            message=locale().Get("captureSaved");
        } catch {message=locale().Get("saveFailed");}
        if(captureResult==result) {captureFeedback=message;updateNeeded=true;}
    }
    void CloseCaptureScene() {
        if(sceneTranslation!=0&&runtime!=null) runtime.DestroyPanel(sceneTranslation);
        if(sceneTools!=0&&runtime!=null)runtime.DestroyPanel(sceneTools);
        sceneTools=activeSceneHandle=0;feedbackUntil=0;
        sceneTranslation=0;scenePress=0;sceneMouse.Clear();
        if(sceneTexture!=null) {sceneTexture.Dispose();sceneTexture=null;}
    }
    internal static bool CanShowCaptureScene(VrCaptureResult result,bool live) {
        return live&&result!=null&&result.Capture!=null&&result.Capture.HeadAtShutter.HasValue&&
            result.Capture.Placement.Valid&&!String.IsNullOrWhiteSpace(result.Translation);
    }
    // The only persistent choice lives on the wrist settings page. Everything
    // below belongs to this one capture. History has no safe current placement.
    internal bool SceneRequested {get{return sceneTranslation!=0||scenePublishPending;}}
    bool WatchCaptureMovement {get{return SceneRequested||overlayCapture!=null&&captureReader==null&&settings().VrCaptureInView;}}
    bool CanPlaceCurrent {
        get{return CanShowCaptureScene(captureResult,nextCapturePartial.HasValue)&&
            captureArtwork!=null&&capturePaint!=null&&capturePaint.HasTranslation&&
            (sceneDismissal==null||!sceneDismissal.Invalidated)&&(gameSceneWatch==null||!gameSceneWatch.Invalidated);}
    }
    void HideCurrentScene(){
        scenePublishPending=false;CloseCaptureScene();
        if(runtime!=null)runtime.ReleaseLocomotionInput();
        updateNeeded=true;
    }
    void ToggleCaptureInView() {
        if(SceneRequested)HideCurrentScene();
        else if(CanPlaceCurrent){
            if(captureFeedback==locale().Get("pcSceneTimeout"))captureFeedback="";
            RequestCaptureScene();
        }
        updateNeeded=true;
    }
    void RequestCaptureScene() {
        sceneRequestedAt=clock.ElapsedMilliseconds;
        scenePublishPending=true;
        ShowCaptureScene();
    }
    void ShowCaptureScene() {
        if(!scenePublishPending) return;
        if(sceneTranslation!=0||!CanPlaceCurrent||runtime==null||runtime.DashboardVisible){
            scenePublishPending=false;updateNeeded=true;return;
        }
        if(gameSceneWatch!=null&&(gameSceneWatch.MovementSuspected||gameSceneWatch.LastObserved<0||
            clock.ElapsedMilliseconds-gameSceneWatch.LastObserved>250)) return;
        scenePublishPending=false;
        var placement=captureResult.Capture.Placement;
        var size=placement.TextureSize;
        try {
            int w=size.Width,h=size.Height;
            using(var bitmap=CaptureSceneImage(size)) {
                sceneTranslation=runtime.CreatePanel((uint)w,(uint)h,"karma114514.vrctranslate.capture.scene",placement.Meters.Width);
                runtime.PointerInput(sceneTranslation,false);
                runtime.Position(sceneTranslation,placement.World,VrRuntime.NoDevice);
                var pixels=new byte[w*h*4];
                VrOverlayTexture.ReadRgba(bitmap,pixels);
                var data=GCHandle.Alloc(pixels,GCHandleType.Pinned);
                try {
                    try {
                        sceneTexture=new VrOverlayTexture(runtime.GraphicsAdapter(),(uint)w,(uint)h);
                        sceneTexture.Update(data.AddrOfPinnedObject());runtime.Texture(sceneTranslation,sceneTexture);
                    } catch(ExternalException) {UploadRawScene(data,(uint)w,(uint)h);}
                    catch(InvalidOperationException) {UploadRawScene(data,(uint)w,(uint)h);}
                } finally {data.Free();}
                runtime.Show(sceneTranslation);
                sceneTools=runtime.CreatePanel(ToolWidth,ToolHeight,"karma114514.vrctranslate.capture.tools",ToolMeters);
                runtime.Position(sceneTools,SceneToolPose(placement),VrRuntime.NoDevice);
                PaintSceneTools();
                runtime.Show(sceneTools);
                if(sceneDismissal!=null) sceneDismissal.Shown(clock.ElapsedMilliseconds);
            }
        } catch {CloseCaptureScene();captureFeedback=locale().Get("screenshotFailed");}
        updateNeeded=true;
    }
    Bitmap CaptureSceneImage(Size size) {
        var surface=new Bitmap(size.Width,size.Height);
        using(var g=Graphics.FromImage(surface)) {
            if(captureImageOriginal)g.DrawImage(captureOriginal,new Rectangle(Point.Empty,size));
            else using(var text=VrCaptureArtwork.Readable(captureResult,captureOriginal,size,Math.Max(19,size.Width/52f),sceneScroll,out sceneReport))
                g.DrawImageUnscaled(text,0,0);
        }
        return surface;
    }
    const int ToolWidth=372,ToolHeight=60;
    const float ToolMeters=.32f;
    ulong sceneTools,activeSceneHandle;
    readonly VrMousePosition sceneMouse=new VrMousePosition();
    int sceneScroll,scenePress;
    uint sceneCursor,sceneDevice;
    VrCapturePaintReport sceneReport;
    bool SceneScrollable {get{return !captureImageOriginal&&sceneReport!=null&&sceneReport.ScrollRange>0;}}
    static PointF SceneToolOffset(SizeF meters) {
        // Place the entire tool strip beyond the upper edge; center it on wide captures.
        float x=meters.Width>.85f?0:Math.Max(0,(meters.Width-ToolMeters)/2);
        return new PointF(x,meters.Height/2+ToolMeters*ToolHeight/ToolWidth/2+.022f);
    }
    internal static VrTransform SceneToolPose(VrCapturePlacement placement) {
        var p=SceneToolOffset(placement.Meters);
        return placement.World*VrTransform.At(p.X,p.Y,.002f);
    }
    static readonly int[] sceneCommands={CaptureOriginal,CaptureViewMode,CaptureSubmit,CaptureClose};
    static readonly Rectangle[] toolBoxes={new Rectangle(0,0,168,60),new Rectangle(174,0,62,60),
        new Rectangle(242,0,62,60),new Rectangle(310,0,62,60)};
    internal static int SceneCommand(Point p) {
        for(int i=0;i<toolBoxes.Length;i++)if(toolBoxes[i].Contains(p))return sceneCommands[i];
        return 0;
    }
    void PaintSceneTools() {
        var theme=DesktopTheme.FromId(settings().DesktopAppearance);
        using(var surface=new Bitmap(ToolWidth,ToolHeight)) {
            using(var g=Graphics.FromImage(surface)) {
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Button(g,toolBoxes[0],locale().Get(captureImageOriginal?"captureTranslatedShort":"captureOriginalShort"),false,theme);
                int index=1;
                foreach(var icon in new[]{"copy","send","clear"}) {
                    var b=toolBoxes[index++];
                    Surface(g,b,theme.Button,theme.Border,9);Icon(g,b,icon,theme,borderless:true);
                }
            }
            var bytes=new byte[ToolWidth*ToolHeight*4];
            VrOverlayTexture.ReadRgba(surface,bytes);
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try {runtime.Texture(sceneTools,pin.AddrOfPinnedObject(),ToolWidth,ToolHeight);}
            finally {pin.Free();}
        }
    }
    void SceneEvents(bool wristBusy) {
        ulong aim=0;
        for(int side=1;side<=2&&!wristBusy;side++) {
            uint device=runtime.Device(side);
            VrTransform pose,tip,grip;
            if(!runtime.Pose(device,out pose))continue;
            runtime.ControllerTransforms(device,side,out tip,out grip);
            if(runtime.Intersects(sceneTools,pose*tip)){aim=sceneTools;break;}
            if(SceneScrollable&&runtime.Intersects(sceneTranslation,pose*tip))aim=sceneTranslation;
        }
        if(aim!=activeSceneHandle) {
            if(activeSceneHandle!=0)runtime.Interactive(activeSceneHandle,false);
            if(aim==sceneTranslation||activeSceneHandle==sceneTranslation)runtime.PointerInput(sceneTranslation,aim==sceneTranslation);
            if(aim!=0)runtime.Interactive(aim,true);
            activeSceneHandle=aim;sceneMouse.Clear();scenePress=0;
        }
        VrEvent item;
        for(int i=0;i<24&&runtime.Poll(sceneTranslation,out item);i++) {
            if(aim!=sceneTranslation||item.Age>.45f||!SceneScrollable)continue;
            if(item.Type==Scroll||item.Type==SmoothScroll) {
                int next=Math.Max(0,Math.Min(sceneReport.ScrollRange,sceneScroll-(int)(item.Y*90)));
                if(next!=sceneScroll){sceneScroll=next;RefreshScene();return;}
            }
        }
        for(int i=0;i<24&&runtime.Poll(sceneTools,out item);i++) {
            if(aim!=sceneTools||item.Age>.45f||item.Type==FocusLeave){scenePress=0;sceneMouse.Clear();continue;}
            int action=SceneClick(item);
            if(action==0)continue;
            if(action==CaptureClose)HideCurrentScene();
            else {CaptureActionClick(action);if(action!=CaptureOriginal&&captureFeedback.Length>0)Hint(captureFeedback);}
            return;
        }
    }
    internal int SceneClick(VrEvent item) {
        Point p;
        if(item.Type<MouseMove||item.Type>MouseUp)return 0;
        if(!sceneMouse.Read(item,ToolWidth,ToolHeight,item.Type==MouseMove,out p)){scenePress=0;return 0;}
        if(item.Type==MouseMove||item.Button!=LeftButton)return 0;
        int action=SceneCommand(p);
        if(item.Type==MouseDown){scenePress=action;sceneCursor=item.Cursor;sceneDevice=item.Device;return 0;}
        bool accept=scenePress==action&&sceneCursor==item.Cursor&&
            (sceneDevice==item.Device||sceneDevice==VrRuntime.NoDevice||item.Device==VrRuntime.NoDevice);
        scenePress=0;
        return accept?action:0;
    }
    void RefreshScene() {
        using(var bitmap=CaptureSceneImage(captureResult.Capture.Placement.TextureSize)){
            var bytes=new byte[bitmap.Width*bitmap.Height*4];VrOverlayTexture.ReadRgba(bitmap,bytes);
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try {
                if(sceneTexture==null) UploadRawScene(pin,(uint)bitmap.Width,(uint)bitmap.Height);
                else {sceneTexture.Update(pin.AddrOfPinnedObject());runtime.Texture(sceneTranslation,sceneTexture);}
            } finally {pin.Free();}
        }
    }
    void UpdateCaptureScene(long now,bool dashboard) {
        var watch=gameSceneWatch;
        if(dashboard) {
            if(SceneRequested||sceneDismissal!=null&&!sceneDismissal.Invalidated)InvalidateCaptureScene();
            return;
        }
        // A missing or stalled mirror must not leave a live-looking switch
        // armed or reserve locomotion input indefinitely. Keep the wrist result.
        if(scenePublishPending&&now-sceneRequestedAt>=2000) {
            HideCurrentScene();
            captureFeedback=locale().Get("pcSceneTimeout");
            return;
        }
        if(sceneDismissal==null||sceneDismissal.Invalidated||!WatchCaptureMovement||
            overlayCapture==null&&nextCapturePartial==null) {runtime.ReleaseLocomotionInput();return;}
        bool stick=runtime.LocomotionStickActive();
        VrTransform head;
        VrTransform? tracked=null;
        if(sceneTranslation!=0) {
            runtime.ReadPoses();
            if(runtime.Pose(0,out head)) tracked=head;
        }
        if(ApplyCaptureSceneMovement(now,stick,tracked)) return;

        if(watch==null||watch.Invalidated||watch.Sampling||now<watch.SampleAfter) return;
        if(stick) watch.NotifyLocomotion(now);
        watch.Sampling=true;watch.SampleAfter=now+125;
        ReadSceneMotion(runtime,watch,now);
    }
    bool ApplyCaptureSceneMovement(long now,bool stick,VrTransform? tracked) {
        if(sceneDismissal==null) return false;
        sceneDismissal.Observe(now,stick,tracked);
        if(!sceneDismissal.Invalidated) return false;
        InvalidateCaptureScene();
        return true;
    }
    async void ReadSceneMotion(VrRuntime session,VrGameSceneWatch watch,long now) {
        try {
            var head=session.CaptureHead();
            var pixels=await session.ReadSceneProbe(CancellationToken.None);
            if(runtime!=session||gameSceneWatch!=watch||!WatchCaptureMovement) return;
            if(watch.Observe(pixels,head,now)) InvalidateCaptureScene();
            else if(captureReader!=null) ShowCaptureScene();
        } catch(InvalidOperationException) {}
        catch(ExternalException) {}
        catch(TimeoutException) {}
        finally {watch.Sampling=false;}
    }
    void InvalidateCaptureScene() {
        if(sceneDismissal!=null) sceneDismissal.Invalidate();
        if(gameSceneWatch!=null) gameSceneWatch.Invalidated=true;
        scenePublishPending=false;
        if(runtime!=null) runtime.ReleaseLocomotionInput();
        if(sceneTranslation!=0)CloseCaptureScene();
        updateNeeded=true;
    }
    internal static string CaptureCoverageCaption(InterfaceText ui,VrCapturePaintReport report) {
        return report.Missing>0?ui.Get("captureMissingRegions",report.Missing):ui.Get("captureUnplaced");
    }
    void UploadRawScene(GCHandle data,uint w,uint h) {
        runtime.Texture(sceneTranslation,data.AddrOfPinnedObject(),w,h);
        if(sceneTexture!=null) {sceneTexture.Dispose();sceneTexture=null;}
    }
    static readonly Rectangle captureImageArea=new Rectangle(16,73,848,425);
    static readonly Rectangle captureSceneSwitch=new Rectangle(208,16,196,46);
    Rectangle CaptureImageBounds() {
        return VrCaptureGeometry.FitImage(Rectangle.Inflate(captureImageArea,-8,-8),captureOriginal.Size);
    }
    Rectangle CaptureAction(int index) {
        switch(index) {
            case 0:return new Rectangle(660,16,52,46);
            case 1:return new Rectangle(490,16,160,46);
            case 2:return new Rectangle(651,508,208,43);
            case 3:return new Rectangle(418,16,50,46);
            case 4:
                if(captureTextView) return new Rectangle(327,16,50,46);
                var image=CaptureImageBounds();
                return new Rectangle(Math.Max(captureImageArea.Left,image.Right-46),image.Top+5,41,41);
            case 5:return captureSceneSwitch;
            case 6:return new Rectangle(722,16,52,46);
            default:return Rectangle.Empty;
        }
    }
    bool CaptureActionAvailable(int index) {
        switch(index) {
            case 0:case 6:return ScreenshotAction!=null;
            case 1:return captureOriginal!=null;
            case 2:return nextCapturePartial.HasValue&&overlayCapture==null;
            case 3:return captureOriginal!=null&&captureHistoryId!=0;
            case 4:return captureOriginal!=null;
            case 5:return SceneRequested||CanPlaceCurrent;
            default:return false;
        }
    }
    const int CaptureSubmit=105,CaptureRetry=106;
    VrCaptureInput retryCapture;
    bool retryPartial;
    static readonly Rectangle RetryButton=new Rectangle(334,235,212,49);
    async void RetryCapture() {
        if(retryCapture==null||runtime==null||overlayCapture!=null)return;
        var op=new CancellationTokenSource();
        var session=runtime;
        overlayCapture=op;
        ShowCapturePage(locale().Get("screenshotRecognizing"));
        try {
            var result=await TranslateCapture(retryCapture,op.Token);
            if(!CaptureCurrent(op,session))return;
            SetCaptureThumbnail(null);
            OpenLiveCaptureResult(result,retryPartial);
        } catch(Exception ex) {
            if(CaptureCurrent(op,session))ShowCapturePage(ex is OperationCanceledException?locale().Get("screenshotTimeout"):locale().Get("screenshotFailed"));
        } finally {
            if(overlayCapture==op){overlayCapture=null;op.Dispose();updateNeeded=true;}
        }
    }
    void CaptureActionClick(int action) {
        if(action==CaptureRetry){RetryCapture();return;}
        if(action==CaptureViewMode||action==CaptureSubmit) {
            bool original=captureTextView?!settings().VrShowCaptureTranslation:captureImageOriginal;
            if(ScreenshotAction!=null&&captureResult!=null) {
                captureFeedback=ScreenshotAction(original?captureResult.Original:captureResult.Translation,action==CaptureSubmit)??"";
                feedbackUntil=clock.ElapsedMilliseconds+3500;
            }
        } else if(action==CaptureOriginal) {
            captureImageOriginal=!captureImageOriginal;
            captureFeedback="";
            if(sceneTranslation!=0){RefreshScene();PaintSceneTools();}
        }
        else if(action==CaptureNext&&nextCapturePartial.HasValue&&overlayCapture==null) {
            BeginOverlayCapture(nextCapturePartial.Value);
        }
        else if(action==CaptureFavorite) {
            try {captureFeedback=History.ToggleFavorite(captureHistoryId)?"":locale().Get("captureFavoriteLimit");}
            catch {captureFeedback=locale().Get("saveFailed");}
        } else if(action==CaptureSave) SaveCaptureImages();
        else if(action==CaptureScene) ToggleCaptureInView();
        else if(action==CaptureHands&&captureGuide!=null) {
            captureGuide.ToggleHands();
            ShowCapturePage(locale().Get(captureGuide.TwoHanded?"captureHandsHint":"vrCaptureDrag"));
        }
        updateNeeded=true;
    }
    void SetCaptureThumbnail(Bitmap frame) {
        if(captureThumbnail!=null) {captureThumbnail.Dispose();captureThumbnail=null;}
        if(frame==null) return;
        var bounds=VrCaptureGeometry.FitImage(new Rectangle(0,0,776,384),frame.Size);
        captureThumbnail=new Bitmap(bounds.Width,bounds.Height);
        using(var g=Graphics.FromImage(captureThumbnail)) {
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(frame,0,0,bounds.Width,bounds.Height);
        }
    }
    internal static Rectangle CapturePreviewTile(Rectangle card,bool rightWrist) {
        return Rectangle.FromLTRB(rightWrist?card.Left:card.Left+card.Width/2,card.Top+card.Height/2,
            rightWrist?card.Left+card.Width/2:card.Right,card.Bottom);
    }
    void DrawCaptureThumbnail(Graphics g,DesktopTheme theme,Rectangle card) {
        bool rightWrist=settings().VrAnchorHand==2;
        var tile=CapturePreviewTile(card,rightWrist);
        using(var divider=new Pen(theme.Border,1)) {
            int vertical=rightWrist?tile.Right:tile.Left;
            g.DrawLine(divider,tile.Left+1,tile.Top,tile.Right-1,tile.Top);
            g.DrawLine(divider,vertical,tile.Top,vertical,tile.Bottom-1);
        }
        var inset=Rectangle.Inflate(tile,-14,-13);
        var image=VrCaptureGeometry.FitImage(inset,captureThumbnail.Size);
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.DrawImage(captureThumbnail,image);
    }
    void DrawCapturePage(Graphics g,DesktopTheme theme) {
        var ui=locale();
        if(calibrationRequired||calibrationDraft!=null) {DrawCalibration(g,theme);return;}
        Label(g,ui.Get("vrCaptureResult"),captureReader==null?titleFont:labelFont,theme.Text,
            new Rectangle(21,12,captureReader==null?500:177,54),false);
        Icon(g,hideButton,"clear",theme,borderless:true);
        var reader=captureReader;
        if(reader==null) {
            var card=new Rectangle(16,79,848,465);
            Surface(g,card,theme.Panel,theme.Border,12);
            const TextFormatFlags centered=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
            if(captureCountdown>0) {
                using(var font=VrText.Font(104,FontStyle.Bold))
                    VrText.Draw(g,captureCountdown.ToString(),font,new Rectangle(42,170,796,133),theme.Text,centered);
                Label(g,capturePanelText,buttonFont,theme.Text,new Rectangle(42,317,796,70),true);
            } else {
                bool chooseFraming=captureGuide!=null&&!captureGuide.Full;
                var statusArea=captureThumbnail==null?new Rectangle(42,107,796,chooseFraming?348:409):
                    new Rectangle(42,card.Top+18,796,card.Height/2-36);
                if(retryCapture!=null&&overlayCapture==null) {
                    statusArea.Height=Math.Min(statusArea.Height,RetryButton.Top-statusArea.Top-4);
                    Button(g,RetryButton,ui.Get("translateRetry"),false,theme);
                }
                Label(g,capturePanelText,buttonFont,theme.Text,statusArea,true);
                if(captureThumbnail!=null) DrawCaptureThumbnail(g,theme,card);
                if(chooseFraming)
                    Button(g,HandsButton,ui.Get(captureGuide.TwoHanded?"captureSingleHand":"captureTwoHands"),false,theme);
            }
            return;
        }
        bool favorite=History!=null&&History.IsFavorite(captureHistoryId);
        if(CaptureActionAvailable(0)) DrawCaptureIcon(g,0,"copy",theme);
        if(CaptureActionAvailable(6)) DrawCaptureIcon(g,6,"send",theme);
        if(CaptureActionAvailable(3)) DrawCaptureIcon(g,3,favorite?"shotFavoriteOn":"shotFavorite",theme,favorite);
        if(CaptureActionAvailable(5)) SwitchButton(g,captureSceneSwitch,ui.Get("pcThisView"),SceneRequested,theme,compact:true);
        string detail=captureFeedback;
        if(hoveredAction==CaptureViewMode) detail=ui.Get("captureCopyText");
        else if(hoveredAction==CaptureSubmit) detail=ui.Get("chatboxSendShort");
        else if(hoveredAction==CaptureSave) detail=ui.Get("captureSaveImages");
        else if(hoveredAction==CaptureFavorite) detail=ui.Get(favorite?"captureUnfavorite":"captureFavorite");
        else if(captureTextView&&hoveredAction==CaptureOriginal) detail=ui.Get("captureCopyText");
        if(clock.ElapsedMilliseconds<feedbackUntil&&!String.IsNullOrEmpty(captureFeedback))detail=captureFeedback;
        if(!captureTextView) {
            var preview=captureImageOriginal?captureOriginal:captureArtwork;
            if(CaptureActionAvailable(1))
                Button(g,CaptureAction(1),ui.Get(captureImageOriginal?"captureTranslatedShort":"captureOriginalShort"),false,theme);
            Surface(g,captureImageArea,theme.Panel,theme.Border,12);
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            if(captureImageOriginal) g.DrawImage(preview,CaptureImageBounds());
            else {
                var state=g.Save();var location=CaptureImageBounds().Location;
                g.ResetTransform();g.DrawImageUnscaled(preview,location.X*VrText.Scale,location.Y*VrText.Scale);g.Restore(state);
            }
            DrawCaptureSave(g,theme);
        } else {
            if(CaptureActionAvailable(1)) DrawCaptureIcon(g,1,"copy",theme);
            if(CaptureActionAvailable(4)) DrawCaptureIcon(g,4,"shotSave",theme);
            bool locked=settings().VrShowCaptureTranslation;
            reader.Draw(g,theme,locked,ui,CaptureTextToggle.Left-8);
            SwitchButton(g,CaptureTextToggle,ui.Get("vrCaptureShowTranslation"),locked,theme);
        }
        bool hasNext=CaptureActionAvailable(2);
        if(hasNext) Button(g,CaptureAction(2),ui.Get(nextCapturePartial.Value?"captureNext":"captureNextShot"),true,theme);
        Label(g,detail,labelFont,theme.Muted,new Rectangle(20,518,hasNext?615:840,35),false);
    }
    void DrawCaptureIcon(Graphics g,int index,string icon,DesktopTheme theme,bool selected=false) {
        var area=CaptureAction(index);
        Surface(g,area,hoveredAction==(index==6?CaptureSubmit:CaptureViewMode+index)||selected?theme.Highlight:theme.Button,theme.Border,9);
        Icon(g,area,icon,theme,borderless:true);
    }
    void DrawCaptureSave(Graphics g,DesktopTheme theme) {
        var area=CaptureAction(4);
        bool bright=captureSaveNear||hoveredAction==CaptureSave;
        Surface(g,area,Color.FromArgb(bright?225:72,theme.Button),Color.FromArgb(bright?230:55,theme.Border),9);
        var state=g.Save();
        try {
            g.TranslateTransform(area.Left+area.Width*.5f,area.Top+area.Height*.5f);
            g.ScaleTransform(1.35f,1.35f);
            using(var pen=new Pen(Color.FromArgb(bright?255:100,theme.Text),1.6f) {
                StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
            }) UiGlyph.Draw(g,pen,"shotSave");
        } finally {g.Restore(state);}
    }
    void SetCaptureSaveNear(bool nearby) {
        if(captureSaveNear==nearby) return;
        captureSaveNear=nearby;updateNeeded=true;
    }
    void ScrollCaptureResult(VrEvent item) {
        if(!captureTextView){ScrollArtwork((int)(item.Type==SmoothScroll?-86*item.Y:item.Y>0?-72:item.Y<0?72:0));return;}
        if(captureReader!=null&&captureReader.Scroll(item.Type==SmoothScroll?-86*item.Y:item.Y>0?-72:item.Y<0?72:0))
            updateNeeded=true;
    }
    void ToggleCaptureLanguage() {
        try {if(SaveCaptureLanguage!=null) SaveCaptureLanguage(!settings().VrShowCaptureTranslation);}
        catch {Hint(locale().Get("saveFailed"));}
        updateNeeded=true;
    }
    int CaptureHit(Point point) {
        if(hideButton.Contains(point)) return CaptureClose;
        if(calibrationRequired||calibrationDraft!=null) return CalibrationHit(point);
        if(retryCapture!=null&&overlayCapture==null&&RetryButton.Contains(point))return CaptureRetry;
        if(captureReader==null) return captureGuide!=null&&!captureGuide.Full&&!captureGuide.IsDragging&&HandsButton.Contains(point)?CaptureHands:0;
        if(CaptureActionAvailable(6)&&CaptureAction(6).Contains(point))return CaptureSubmit;
        for(int i=0;i<6;i++) if(CaptureActionAvailable(i)&&CaptureAction(i).Contains(point)) return CaptureViewMode+i;
        if(!captureTextView) return !captureImageOriginal&&capturePaint.ScrollRange>0&&captureImageArea.Contains(point)?CaptureBody:0;
        if(CaptureTextToggle.Contains(point)) return CaptureToggle;
        if(captureReader.ScrollRange>0&&VrCaptureReader.TrackHit.Contains(point)) return CaptureTrack;
        if(VrCaptureReader.TextArea.Contains(point)) return CaptureBody;
        return 0;
    }
    static readonly Rectangle CaptureTextToggle=new Rectangle(550,76,281,42);
    static readonly Rectangle HandsButton=new Rectangle(302,473,276,54);
    void MoveCapturePointer(VrEvent item,Point point,long now) {
        if(captureReader==null) return;
        SetCaptureSaveNear(!captureTextView&&captureOriginal!=null&&Rectangle.Inflate(CaptureAction(4),28,28).Contains(point));
        captureReader.Aim(pressed!=CaptureTrack&&VrCaptureReader.TextArea.Contains(point),now);
        if(item.Cursor!=pressedCursor||item.Device!=pressedDevice&&item.Device!=VrRuntime.NoDevice&&
            pressedDevice!=VrRuntime.NoDevice) return;
        if(pressed==CaptureTrack) {
            if(captureReader.DragTrack(point.Y)) updateNeeded=true;
            pressedAt=now;
        } else if(pressed==CaptureBody) {
            if(!captureTextView) ScrollArtwork((int)(readerDragY-point.Y));
            else if(captureReader.Scroll(readerDragY-point.Y)) updateNeeded=true;
            readerDragY=point.Y;pressedAt=now;
        }
    }
}
}
