using System;

namespace VrLanguage {
internal sealed class VrOptions {
    readonly InterfaceText ui;
    readonly Func<Settings> settings;
    readonly VrPanel panel;
    public static string TextFor(InterfaceText ui,string english,string chinese) {
        return ui.Code=="zh-Hans"||ui.Code=="zh-Hant"?chinese:english;
    }

    internal VrOptions(InterfaceText language,Func<Settings> settings,VrPanel panel) {
        ui=language;this.settings=settings;this.panel=panel;
    }
    internal string Status {get{return OverlaySummary(settings().VrOverlayEnabled);}}
    string OverlaySummary(bool active) {
        if(!active) return ui.Get("vrDiagOff");
        if(panel.Suspended) return ui.Get("vrDiagHidden");
        if(panel.FailureStep!=VrFailureStep.None)
            return FailureDescription(panel.FailureStep)+" · "+ui.Get("vrDiagRetry");
        if(!panel.Connected) return ui.Get("vrDiagWaiting");
        if(panel.TrackingState!=VrTrackingState.Wrist&&panel.TrackingState!=VrTrackingState.Recalled)
            return TrackingDescription();
        return ImageDescription();
    }
    string FailureDescription(VrFailureStep step) {
        switch(step) {
            case VrFailureStep.Connection: return ui.Get("vrDiagConnection");
            case VrFailureStep.Panel: return ui.Get("vrDiagPanel");
            case VrFailureStep.Tracking: return ui.Get("vrDiagTracking");
            case VrFailureStep.Image: return ui.Get("vrDiagImageError");
            case VrFailureStep.Pointer: return ui.Get("vrDiagInputError");
            default: return "—";
        }
    }
    string TrackingDescription() {
        switch(panel.TrackingState) {
            case VrTrackingState.NoController: return ui.Get("vrDiagNoController");
            case VrTrackingState.NoWristPose: return ui.Get("vrDiagNoPose");
            case VrTrackingState.Wrist: return ui.Get("vrDiagWrist");
            case VrTrackingState.NoHeadPose: return ui.Get("vrDiagHeadWait");
            case VrTrackingState.Recalled: return ui.Get("vrDiagRecalled");
            default: return panel.Recalled?ui.Get("vrDiagFindWait"):
                ui.Get("vrDiagTrackWait");
        }
    }
    string PointerDescription() {
        switch(panel.PointerState) {
            case VrPointerState.Dashboard: return ui.Get("vrDiagDashboard");
            case VrPointerState.Resting: return ui.Get("hubGaze");
            case VrPointerState.NoPose: return ui.Get("vrDiagPointWait");
            case VrPointerState.Outside: return ui.Get("vrDiagOutside");
            case VrPointerState.OnPanel: return ui.Get("vrDiagHit");
            default: return ui.Get("vrDiagPanelWait");
        }
    }
    string ImageDescription() {
        if(panel.ImageMissing) return ui.Get("vrDiagNoImage");
        if(panel.VisibleConfirmed) return ui.Get("vrDiagReceived");
        if(panel.ImageShown) return ui.Get("vrDiagSubmitted");
        return ui.Get("vrDiagImageWait");
    }
    string Configured(string key,bool value) {
        return ui.Get(key)+" · "+ui.Get(value?"vrDiagReady":"vrDiagUnset");
    }
    internal string DiagnosticReport() {
        var config=settings();
        string failure=panel.FailureStep==VrFailureStep.None?"—":
            FailureDescription(panel.FailureStep)+" · "+panel.FailureCode;
        return String.Join(Environment.NewLine,new[]{
            ui.Get("vrDiagStatus")+" · "+OverlaySummary(config.VrOverlayEnabled),
            "SteamVR · "+(panel.Connected?ui.Get("vrDiagOnline"):ui.Get("vrDiagOffline")),
            ui.Get(config.VrAnchorHand==2?"pcRight":"pcLeft")+" · "+TrackingDescription(),
            ui.Get("vrDiagRay")+" · "+PointerDescription(),
            ui.Get("vrDiagImage")+" · "+(panel.ImageShown?panel.ImageStatus+" · ":"")+ImageDescription(),
            ui.Get("vrDiagLastError")+" · "+failure,
            ui.Get("vrDiagInput")+" · "+(panel.InputStatus??ui.Get("vrDiagUnlock")),
            ui.Get("vrDiagPlacement")+" · "+(panel.LastGrab??"—"),
            Configured("microphone",config.DeviceId>=0&&!String.IsNullOrWhiteSpace(config.DeviceName))+
                (panel.Connected&&panel.Recording?" · "+ui.Get("vrDiagRecording"):""),
            Configured("speechRecognition",PairServiceChecks.IsAvailable(config,1)),
            Configured("textTranslation",PairServiceChecks.IsAvailable(config,0)),
            Configured("imageText",PairServiceChecks.IsAvailable(config,2)),
            Configured("voiceSendTitle",PairServiceChecks.IsAvailable(config,3))
        });
    }
}
}
