using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
public sealed class VrCaptureProfile {
    public int Width,Height,FullX,FullY,LocalX,LocalY;
    public bool Completed;
    internal Size Scale(Size automatic) {
        return new Size(Width==0?automatic.Width:Math.Max(50,Math.Min(100,Width)),
            Height==0?automatic.Height:Math.Max(50,Math.Min(100,Height)));
    }
    internal VrCaptureProfile Copy() {return (VrCaptureProfile)MemberwiseClone();}
}

internal sealed class VrCalibrationDraft {
    internal enum Page {Full,Region,Review,Done}
    internal Page Step {get;private set;}
    internal readonly string Device;
    internal readonly VrCaptureProfile Profile;
    internal VrCalibrationDraft(string device,VrCaptureProfile saved) {
        Device=device;Profile=saved.Copy();
    }
    internal void Next() {
        if(Step<Page.Review) Step++;
    }
    internal void Back() {
        if(Step>Page.Full&&Step<Page.Done) Step--;
    }
    internal void Save(Action<string,VrCaptureProfile> save) {
        if(Step!=Page.Review) return;
        var completed=Profile.Copy();
        completed.Completed=true;
        save(Device,completed);
        Step=Page.Done;
    }
}

internal sealed partial class VrPanel {
    const int CalibrationOpen=38,CalibrationNext=39,CalibrationBack=40,CalibrationReset=41,CalibrationAdjust=42;
    static readonly Rectangle calibrationButton=new Rectangle(515,479,220,44);
    static readonly Rectangle calibrationNext=new Rectangle(638,478,218,59);
    static readonly Rectangle calibrationBack=new Rectangle(22,478,150,59);
    static readonly Rectangle calibrationReset=new Rectangle(185,478,242,59);
    static readonly Rectangle calibrationPrompt=new Rectangle(251,350,378,64);
    internal Action<string,VrCaptureProfile> SaveCaptureCalibration;
    VrCalibrationDraft calibrationDraft;
    VrCaptureGuide calibrationGuide;
    CancellationTokenSource calibrationLifetime;
    bool calibrationRequired;
    long calibrationPreviewAt;
    VrCaptureGuide readingCalibration;
    Size calibrationDefaults=new Size(94,98);

    void OpenCalibration() {
        if(runtime==null||SaveCaptureCalibration==null) return;
        if(runtime.DashboardVisible) {Hint(locale().Get("vrCaptureDashboard"));return;}
        string device=runtime.CaptureDevice;
        if(String.IsNullOrWhiteSpace(device)) {Hint(locale().Get("vrCaptureNoFrame"));return;}
        CloseCapture();
        calibrationDraft=new VrCalibrationDraft(device,settings().GetCaptureProfile(device));
        ShowCalibrationStep();
    }

    void CloseCalibrationGuide() {
        var pending=calibrationLifetime;calibrationLifetime=null;
        if(pending!=null) {pending.Cancel();pending.Dispose();}
        var guide=calibrationGuide;calibrationGuide=null;
        if(guide!=null) guide.Dispose();
        readingCalibration=null;
    }
    void CloseCalibration() {
        CloseCalibrationGuide();
        calibrationDraft=null;
    }

    void ShowCalibrationStep() {
        CloseCalibrationGuide();
        SetCaptureThumbnail(null);
        var step=calibrationDraft.Step;
        ShowCapturePage("");
        if(step>=VrCalibrationDraft.Page.Review) return;
        try {
            calibrationGuide=new VrCaptureGuide(runtime,step==VrCalibrationDraft.Page.Full,calibrationDraft.Profile,
                clock.ElapsedMilliseconds,calibrationPreview:true);
            calibrationGuide.Show();
            calibrationDefaults=calibrationGuide.DefaultScale;
            calibrationLifetime=new CancellationTokenSource();
            calibrationPreviewAt=clock.ElapsedMilliseconds;
        } catch(InvalidOperationException) {
            CloseCalibrationGuide();
            ShowCapturePage(locale().Get("vrCaptureNoFrame"));
        }
    }
    void TickCalibration(long now,bool dashboard,bool canUsePanel) {
        if(calibrationGuide==null) return;
        if(dashboard||!canUsePanel) {calibrationGuide.SetVisible(false);return;}
        calibrationGuide.SetVisible(true);
        if(calibrationGuide!=readingCalibration&&now>=calibrationPreviewAt) {
            calibrationPreviewAt=now+750;
            ReadCalibrationPreview(runtime,calibrationGuide,calibrationLifetime.Token);
        }
    }
    async void ReadCalibrationPreview(VrRuntime session,VrCaptureGuide guide,CancellationToken token) {
        readingCalibration=guide;
        try {
            var crop=guide.Selection();
            using(var frame=await session.CaptureEye(crop.Pixels,token)) {
                if(calibrationGuide!=guide||calibrationLifetime==null||runtime!=session||token.IsCancellationRequested) return;
                var image=await Task.Run(()=>crop.Rectify(frame,token),token);
                try {
                    if(calibrationGuide!=guide||token.IsCancellationRequested) return;
                    SetCaptureThumbnail(image);
                    updateNeeded=true;
                } finally {if(!ReferenceEquals(image,frame)) image.Dispose();}
            }
        } catch(OperationCanceledException) {}
        catch(InvalidOperationException) {}
        catch(System.Runtime.InteropServices.ExternalException) {}
        catch(TimeoutException) {}
        finally {if(readingCalibration==guide) readingCalibration=null;}
    }
    static Rectangle CalibrationMinus(int row) {return new Rectangle(27,177+row*70,62,55);}
    static Rectangle CalibrationPlus(int row) {return new Rectangle(361,177+row*70,62,55);}
    int CalibrationHit(Point point) {
        if(SaveCaptureInView!=null&&captureSceneSwitch.Contains(point)) return CaptureScene;
        if(calibrationRequired) return calibrationPrompt.Contains(point)?CalibrationOpen:0;
        var step=calibrationDraft.Step;
        if(calibrationNext.Contains(point)&&(step>=VrCalibrationDraft.Page.Review||calibrationGuide!=null)) return CalibrationNext;
        if(step>VrCalibrationDraft.Page.Full&&step<VrCalibrationDraft.Page.Done&&calibrationBack.Contains(point))
            return CalibrationBack;
        if(step>=VrCalibrationDraft.Page.Review) return 0;
        if(calibrationReset.Contains(point)) return CalibrationReset;
        int rows=step==VrCalibrationDraft.Page.Full?4:2;
        for(int i=0;i<rows;i++) {
            if(CalibrationMinus(i).Contains(point)) return CalibrationAdjust+2*i;
            if(CalibrationPlus(i).Contains(point)) return CalibrationAdjust+2*i+1;
        }
        return 0;
    }
    void ActOnCalibration(int action) {
        if(action==CalibrationOpen) {OpenCalibration();return;}
        var draft=calibrationDraft;
        if(draft==null) return;
        if(action==CalibrationNext) {
            switch(draft.Step) {
                case VrCalibrationDraft.Page.Done: CloseCapture();return;
                case VrCalibrationDraft.Page.Review:
                    try {draft.Save(SaveCaptureCalibration);}
                    catch {ShowCapturePage(locale().Get("saveFailed"));return;}
                    break;
                default: draft.Next();break;
            }
            ShowCalibrationStep();
            return;
        }
        if(action==CalibrationBack) {draft.Back();ShowCalibrationStep();return;}
        AdjustCalibration(action);
    }
    void AdjustCalibration(int action) {
        if(calibrationGuide==null) {ShowCalibrationStep();return;}
        var profile=calibrationDraft.Profile;
        bool full=calibrationDraft.Step==VrCalibrationDraft.Page.Full;
        if(action==CalibrationReset) {
            if(full) profile.Width=profile.Height=profile.FullX=profile.FullY=0;
            else profile.LocalX=profile.LocalY=0;
        } else {
            int index=(action-CalibrationAdjust)/2,delta=(action-CalibrationAdjust)%2==0?-1:1;
            var size=profile.Scale(calibrationDefaults);
            if(full) {
                switch(index) {
                    case 0: profile.Width=Math.Max(50,Math.Min(100,size.Width+2*delta));break;
                    case 1: profile.Height=Math.Max(50,Math.Min(100,size.Height+2*delta));break;
                    case 2: profile.FullX=Shift(profile.FullX,delta);break;
                    case 3: profile.FullY=Shift(profile.FullY,delta);break;
                }
            } else if(index==0) profile.LocalX=Shift(profile.LocalX,delta);
            else profile.LocalY=Shift(profile.LocalY,delta);
        }
        if(full) {
            calibrationGuide.SetScale(profile.Scale(calibrationDefaults));
            calibrationGuide.Paint();
        }
        calibrationPreviewAt=clock.ElapsedMilliseconds+100;
        updateNeeded=true;
    }
    static int Shift(int previous,int delta) {return Math.Max(-20,Math.Min(20,previous+delta));}
    void DrawCalibration(Graphics g,DesktopTheme theme) {
        var ui=locale();
        Label(g,ui.Get("vrCalibrationTitle"),titleFont,theme.Text,new Rectangle(21,12,530,54),false);
        if(SaveCaptureInView!=null) SwitchButton(g,captureSceneSwitch,ui.Get("captureShowScene"),settings().VrCaptureInView,theme,compact:true);
        Icon(g,hideButton,"clear",theme,borderless:true);
        if(calibrationRequired||calibrationDraft==null) {
            CalibrationMessage(g,capturePanelText??ui.Get("vrCalibrationRequired"),new Rectangle(63,153,754,133),theme);
            Button(g,calibrationPrompt,ui.Get("vrCalibrationStart"),true,theme);
            return;
        }
        var draft=calibrationDraft;
        var step=draft.Step;
        if(step>=VrCalibrationDraft.Page.Review) {
            string message=step==VrCalibrationDraft.Page.Done?ui.Get("vrCalibrationDone"):ui.Get("vrCalibrationReview");
            CalibrationMessage(g,message,new Rectangle(55,150,770,145),theme);
            if(capturePanelText.Length>0) CalibrationMessage(g,capturePanelText,new Rectangle(55,318,770,85),theme);
            if(step==VrCalibrationDraft.Page.Review) Button(g,calibrationBack,ui.Get("back"),false,theme);
            Button(g,calibrationNext,ui.Get(step==VrCalibrationDraft.Page.Done?"vrCalibrationFinish":"save"),true,theme);
            return;
        }
        bool full=step==VrCalibrationDraft.Page.Full;
        Label(g,ui.Get(full?"vrCalibrationFullStep":"vrCalibrationRegionStep"),titleFont,theme.Text,
            new Rectangle(24,73,830,45),false);
        Label(g,ui.Get("vrCalibrationGuide"),labelFont,theme.Muted,new Rectangle(26,120,827,44),false);
        var preview=new Rectangle(448,173,408,281);
        Surface(g,preview,theme.Panel,theme.Border,12);
        if(captureThumbnail!=null)
            g.DrawImage(captureThumbnail,VrCaptureGeometry.FitImage(Rectangle.Inflate(preview,-10,-10),captureThumbnail.Size));
        else CalibrationMessage(g,capturePanelText.Length>0?capturePanelText:ui.Get("vrCaptureStarting"),preview,theme);
        var p=draft.Profile;
        var size=p.Scale(calibrationDefaults);
        string[] fields=full?new[]{"vrCaptureWidth","vrCaptureHeight","vrCalibrationFullX","vrCalibrationFullY"}:
            new[]{"vrCalibrationLocalX","vrCalibrationLocalY"};
        int[] values=full?new[]{size.Width,size.Height,p.FullX,p.FullY}:new[]{p.LocalX,p.LocalY};
        for(int i=0;i<fields.Length;i++) {
            var row=CalibrationMinus(i);
            Button(g,row,"−",false,theme);
            Button(g,CalibrationPlus(i),"+",false,theme);
            Label(g,ui.Get(fields[i]),labelFont,theme.Text,new Rectangle(95,row.Y,260,25),true);
            Label(g,(values[i]>0&&(!full||i>=2)?"+":"")+values[i]+"%",buttonFont,theme.Muted,
                new Rectangle(96,row.Y+25,257,31),true);
        }
        if(!full) Button(g,calibrationBack,ui.Get("back"),false,theme);
        Button(g,calibrationReset,ui.Get("vrCalibrationReset"),false,theme);
        if(calibrationGuide!=null) Button(g,calibrationNext,ui.Get("setupNext"),true,theme);
    }
    void CalibrationMessage(Graphics g,string value,Rectangle area,DesktopTheme theme) {
        Label(g,value,buttonFont,theme.Text,Rectangle.Inflate(area,-12,-8),true);
    }
}
}
