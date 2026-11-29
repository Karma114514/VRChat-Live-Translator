using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class VrCaptureResult {
    internal readonly string Original,Translation,Language;
    internal readonly VrCaptureBlock[] Blocks;
    internal VrCaptureResult(string original,string translation,string language) {
        Original=original;Translation=translation;Language=language;
        var left=original.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var right=translation.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        Blocks=Enumerable.Range(0,Math.Max(left.Length,right.Length)).Select(i=>
            new VrCaptureBlock(i<left.Length?left[i]:"",i<right.Length?right[i]:"")).ToArray();
    }
    internal VrCaptureResult(VrCaptureBlock[] blocks,string language,string otherHeader) {
        Blocks=blocks;Language=language;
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
    static readonly Rectangle captureFullButton=new Rectangle(366,486,66,56);
    static readonly Rectangle capturePartialButton=new Rectangle(440,486,66,56);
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

    bool CanStartCapture(VrOverlayFrame frame) {
        return TranslateCapture!=null&&calibrationDraft==null&&!historyOpen&&capturePanelText==null&&!placement.Editing&&
            !frame.Recording&&!frame.CanChooseDirection;
    }

    void PollCaptureShortcut(VrOverlayFrame frame,bool dashboard,long now) {
        if(!dashboard&&!settings().VrCaptureShortcutDisabled&&CanStartCapture(frame)) {
            bool both;
            bool readable=runtime.CaptureSticksPressed(out both);
            if(captureHold.Read(readable,both,now)) BeginOverlayCapture(false);
        } else {
            runtime.ReleaseCaptureInput();
            captureHold.Read(false,false,now);
        }
    }
    internal void TriggerScreenshotShortcut(bool partial) {
        if(runtime!=null&&!suspended&&settings().VrOverlayEnabled&&!runtime.DashboardVisible&&CanStartCapture(snapshot()))
            BeginOverlayCapture(partial);
    }

    async void BeginOverlayCapture(bool partial) {
        if(runtime==null||overlayCapture!=null||capturePanelText!=null) return;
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
            long deadline=clock.ElapsedMilliseconds+3000;
            for(int second=3;second>0;second--) {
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
            guide.SetInteractive(guide.IsDragging||!aimsAtWrist);
            guide.Paint();
        } catch {FailCapture(locale().Get("vrCaptureNoFrame"));}
    }

    async void FinishGuideCapture(CancellationTokenSource operation,VrRuntime session,VrCaptureGuide guide) {
        await CaptureAndTranslate(operation,session,guide);
    }
    void HideWristForFrame(VrRuntime session) {
        captureFrameHidden=true;
        if(interactive) session.Interactive(handle,false);
        if(displayed) session.Hide(handle);
        displayed=interactive=VisibleConfirmed=false;
        inputFocus.Reset();
        ResetCapturePointer();
    }

    async Task CaptureAndTranslate(CancellationTokenSource operation,VrRuntime session,VrCaptureGuide guide) {
        bool captured=false;
        Bitmap frozen=null;
        var token=operation.Token;
        try {
            if(!CaptureCurrent(operation,session)) return;
            if(session.DashboardVisible) {ShowCapturePage(locale().Get("vrCaptureDashboard"));return;}
            var selection=guide.Selection();
            PointF? focus=guide.Full?(PointF?)new PointF(.5f,.5f):null;
            // CaptureEye queues the GPU copy before returning. Overlay destruction and OCR follow it.
            var pending=session.CaptureEye(selection.Pixels,token);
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
            var png=await Task.Run(()=>VrCaptureImage.Encode(frozen),token);
            if(!CaptureCurrent(operation,session)) return;
            using(var stream=new MemoryStream(png))
            using(var frame=new Bitmap(stream)) SetCaptureThumbnail(frame);
            ShowCapturePage(locale().Get("vrCaptureFrameTaken"));
            var input=new VrCaptureInput(png,focus);
            if(!CaptureCurrent(operation,session)) return;
            var result=await TranslateCapture(input,token);
            if(!CaptureCurrent(operation,session)) return;
            captureReader=new VrCaptureReader(result,buttonFont,labelFont,locale().Get("vrCaptureOther"));
            captureResult=result;
            SetCaptureThumbnail(null);
            if(History!=null) History.AddResult(captureResult.Original,captureResult.Translation,true);
            ShowCapturePage("");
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
        if(operation!=null) {operation.Cancel();operation.Dispose();}
        ResetCapturePointer();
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
        Label(g,ui.Get("vrCaptureResult"),titleFont,theme.Text,new Rectangle(21,12,500,54),false);
        Icon(g,hideButton,"clear",theme,borderless:true);
        var reader=captureReader;
        if(reader==null) {
            var card=new Rectangle(16,79,848,465);
            Surface(g,card,theme.Panel,theme.Border,12);
            const TextFormatFlags centered=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
            if(captureCountdown>0) {
                using(var font=VrText.Font(104,FontStyle.Bold))
                    VrText.Draw(g,captureCountdown.ToString(),font,new Rectangle(42,170,796,133),theme.Text,centered);
                VrText.Draw(g,capturePanelText,buttonFont,new Rectangle(42,317,796,60),theme.Text,centered);
            } else {
                var statusArea=captureThumbnail==null?new Rectangle(42,107,796,409):
                    new Rectangle(42,card.Top+18,796,card.Height/2-36);
                VrText.Draw(g,capturePanelText,buttonFont,statusArea,theme.Text,centered|TextFormatFlags.WordBreak);
                if(captureThumbnail!=null) DrawCaptureThumbnail(g,theme,card);
            }
            return;
        }
        bool locked=settings().VrShowCaptureTranslation;
        var toggleText=ui.Get("vrCaptureShowTranslation");
        SwitchButton(g,VrCaptureReader.Toggle,toggleText,locked,theme);
        reader.Draw(g,theme,locked,ui);
    }
    void ScrollCaptureResult(VrEvent item) {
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
        if(captureReader==null) return 0;
        if(VrCaptureReader.Toggle.Contains(point)) return CaptureToggle;
        if(captureReader.ScrollRange>0&&VrCaptureReader.TrackHit.Contains(point)) return CaptureTrack;
        if(VrCaptureReader.TextArea.Contains(point)) return CaptureBody;
        return 0;
    }
    void MoveCapturePointer(VrEvent item,Point point,long now) {
        if(captureReader==null) return;
        captureReader.Aim(pressed!=CaptureTrack&&VrCaptureReader.TextArea.Contains(point),now);
        if(item.Cursor!=pressedCursor||item.Device!=pressedDevice&&item.Device!=VrRuntime.NoDevice&&
            pressedDevice!=VrRuntime.NoDevice) return;
        if(pressed==CaptureTrack) {
            if(captureReader.DragTrack(point.Y)) updateNeeded=true;
            pressedAt=now;
        } else if(pressed==CaptureBody) {
            if(captureReader.Scroll(readerDragY-point.Y)) updateNeeded=true;
            readerDragY=point.Y;pressedAt=now;
        }
    }
}
}
