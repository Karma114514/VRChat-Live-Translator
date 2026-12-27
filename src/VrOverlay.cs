using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed class VrPlacement {
    public bool Editing {get;private set;}
    public uint GrabDevice {get;private set;}
    public int SelectedHand {get;set;}
    public int DragHand {get {return 3-SelectedHand;}}
    public VrTransform World {get;private set;}
    public VrTransform GrabOffset {get;private set;}
    VrTransform draftOffset;
    bool gripReady;
    long gripEdgeAt=-1000;
    uint gripDevice=VrRuntime.NoDevice;
    public bool Holding {get {return GrabDevice!=VrRuntime.NoDevice;}}
    public VrPlacement() { Cancel(); }

    public void Edit(VrTransform world,int hand) {
        World=world;
        SelectedHand=hand;
        GrabDevice=VrRuntime.NoDevice;
        ResetGrip();
        draftOffset=default(VrTransform);
        Editing=true;
    }
    public void Follow(VrTransform anchor,VrTransform savedOffset) {
        if(Editing&&!Holding&&anchor.IsValid()) World=anchor*(draftOffset.IsValid()?draftOffset:savedOffset);
    }
    public bool CanGrab(int hand,uint device,bool held,bool aiming,long now=0) {
        if(!Editing||hand!=DragHand||device==VrRuntime.NoDevice) return false;
        if(gripDevice!=device) {ResetGrip();gripDevice=device;}
        if(!held) {gripReady=true;gripEdgeAt=-1000;return false;}
        if(gripReady) {gripReady=false;gripEdgeAt=now;}
        // SteamVR reports its pointer and controller state on separate samples.
        bool start=aiming&&!Holding&&now-gripEdgeAt<=180;
        if(start) gripEdgeAt=-1000;
        return start;
    }
    public void ResetGrip() {gripDevice=VrRuntime.NoDevice;gripReady=false;gripEdgeAt=-1000;}
    public bool Grab(uint device,VrTransform hand) {
        if(!Editing||Holding||device==VrRuntime.NoDevice||!hand.IsValid()) return false;
        GrabOffset=hand.Inverse()*World;
        GrabDevice=device;
        return true;
    }
    public bool Move(VrTransform hand) {
        if(!Holding||!hand.IsValid()) return false;
        var next=hand*GrabOffset;
        if(!next.IsValid()) return false;
        World=next;
        return true;
    }
    public bool Release(VrTransform anchor,out VrTransform result) {
        result=default(VrTransform);
        if(!Holding||!anchor.IsValid()) return false;
        result=anchor.Inverse()*World;
        if(!result.IsValid()) return false;
        draftOffset=result;
        GrabDevice=VrRuntime.NoDevice;
        return true;
    }
    public bool ChangeAnchor(int hand,VrTransform anchor,out VrTransform result) {
        result=default(VrTransform);
        if(!Editing||Holding||!anchor.IsValid()) return false;
        result=anchor.Inverse()*World;
        if(!result.IsValid()) return false;
        draftOffset=result;
        SelectedHand=hand;
        return true;
    }
    public bool Offset(VrTransform anchor,out VrTransform result) {
        result=default(VrTransform);
        if(!Editing||Holding||!anchor.IsValid()) return false;
        result=draftOffset.IsValid()?draftOffset:anchor.Inverse()*World;
        return result.IsValid();
    }
    public void Cancel() {Editing=false;GrabDevice=VrRuntime.NoDevice;draftOffset=default(VrTransform);ResetGrip();}
    public static bool RayHits(VrTransform panel,VrTransform ray,float width,float height) {
        if(!panel.IsValid()||!ray.IsValid()) return false;
        var local=panel.Inverse()*ray;
        if(local.Z<=0||local.ZZ<=.01f) return false;
        float distance=local.Z/local.ZZ;
        return distance<=2f&&Math.Abs(local.X-local.XZ*distance)<=width/2+.012f&&
            Math.Abs(local.Y-local.YZ*distance)<=height/2+.012f;
    }
    public static VrTransform WristOffset(int hand) {
        // Device-local watch frame measured on a left Quest 2 Touch controller.
        // Mirror both the controller basis and the panel's horizontal axis for a readable right wrist.
        float side=hand==2?-1f:1f;
        var watch=new VrTransform {
            XX=.224144f,XY=-.973408f*side,XZ=.047297f*side,X=-.103231f*side,
            YX=-.325608f*side,YY=-.029058f,YZ=.945058f,Y=.051444f,
            ZX=-.918553f*side,ZY=-.227230f,ZZ=-.323462f,Z=.093203f
        };
        // Keep other wrist overlays from sharing this exact plane.
        return watch*VrTransform.At(0,0,.018f);
    }
}

internal sealed class VrInputFocus {
    long lastAim=-1;
    public bool Active {get;private set;}
    public bool Update(long now,bool aimed,bool captured,bool dashboard) {
        if(dashboard) {Reset();return false;}
        if(aimed) lastAim=now;
        Active=aimed||Active&&(captured||lastAim>=0&&now-lastAim<=380);
        return Active;
    }
    public void Reset() {lastAim=-1;Active=false;}
}

// Head direction is the only gaze signal available on every supported headset.
// A controller ray cannot open this gate. A captured drag can finish outside it.
internal sealed class VrWristAttention {
    long entered=-1,away=-1;
    internal bool Ready {get;private set;}
    internal void Reset() {Ready=false;entered=away=-1;}
    internal bool Update(long now,double angle,bool tracked,bool captured,bool intentional) {
        if(!tracked) {Reset();return false;}
        if(intentional) {Ready=true;entered=away=-1;return true;}
        if(!Ready) {
            if(angle>20)entered=-1;
            else if(entered<0)entered=now;
            else if(now-entered>=100)Ready=true;
        }
        if(Ready) {
            if(angle<=32)away=-1;
            else if(away<0)away=now;
            if(!captured&&away>=0&&now-away>=180)Reset();
        }
        return Ready;
    }
    static double Angle(double x,double y,double z) {
        return z>=-.01?180:Math.Atan2(Math.Sqrt(x*x+y*y),-z)*180/Math.PI;
    }
    // Project the forward ray onto the two visible panel axes. Allow reading a
    // corner of a close or tilted panel without turning it into a giant hitbox.
    internal static double Degrees(VrTransform head,VrTransform panel,float width) {
        var m=head.Inverse()*panel;
        double center=Angle(m.X,m.Y,m.Z);
        if(center>42||width<=0)return center;
        double w=width/2,h=w*VrPanel.Height/VrPanel.Width;
        double x=Math.Max(-w,Math.Min(w,-m.X*m.XX-m.Y*m.YX));
        double y=Math.Max(-h,Math.Min(h,-m.X*m.XY-m.Y*m.YY));
        double nearest=Angle(m.X+x*m.XX+y*m.XY,m.Y+x*m.YX+y*m.YY,m.Z+x*m.ZX+y*m.ZY);
        return Math.Max(center-8,Math.Min(center,nearest));
    }
}

internal static class VrGazeFade {
    internal static float Target(VrTransform head,VrTransform panel) {
        return Target(VrWristAttention.Degrees(head,panel,0));
    }
    internal static float Target(double degrees) {
        double t=Math.Max(0,Math.Min(1,(degrees-16)/31));
        return (float)(1-t*t*(3-2*t));
    }
    internal static float Step(float current,float target,long elapsed) {
        float next=current+(target-current)*(float)(1-Math.Exp(-Math.Max(1,Math.Min(120,elapsed))/(target>current?105.0:165.0)));
        return Math.Abs(next-target)<.014f?target:next;
    }
}

internal sealed class VrMousePosition {
    Point location;
    uint cursor;
    bool valid;
    public bool Read(VrEvent item,int width,int height,bool move,out Point point) {
        if(!move&&valid&&item.Cursor==cursor) {point=location;return true;}
        point=Point.Empty;
        if(Single.IsNaN(item.X)||Single.IsNaN(item.Y)||item.X<0||item.X>width||item.Y<0||item.Y>height) return false;
        point=new Point((int)item.X,height-(int)item.Y);
        if(move) {location=point;cursor=item.Cursor;valid=true;}
        return true;
    }
    public bool MatchesCursor(uint value) {return valid&&cursor==value;}
    internal bool HasPosition {get {return valid;}}
    public void Clear() { valid=false; }
}

internal sealed class VrOverlayFrame {
    public string TopLabel="",BottomLabel="",Top="",Bottom="",Status="",Voice="";
    public bool CanCopyTop,CanCopyBottom,CanReadTop,CanReadBottom,CanChooseDirection,Recording;
    public string ListenCaption="",Heard="",HeardOriginal="",ListenStatus="",ListenDisplay="",HeardSpeaker="";
    internal IList<ListenSession.Line> CaptionLines;
    internal int CaptionGeneration,CaptionDisplay;
    public string ReplyLabel="",ReplyOriginal="",ReplyText="",ReplyHint="",ReplyRetryLabel="";
    public string ReplyOutputLabel="";
    internal VrReplyDraft Recovery;
    public bool ReplyCanCancel,ReplyCanRetry,ReplyGuide,ReplyFailed;
    public bool ReplyRecording,ReplyRevising,ReplyRestart;
    public int ReplyTicket=-1;
    public bool Listening,KeepListenPair;
    public int ChatboxTicket=-1,ReviseTicket=-1,VoiceTicket=-1;
    public bool SendingVoice,CanConfigureAutoVoice,AutoVoice;
    public bool ReviseRecording,CanUndo;
    public string Situation="";
    public bool SituationRecording,SituationRecognizing;
    public bool AutoCopy,AutoCopyRomaji,HasJapanese;
    public TextReading TopReading,BottomReading;
    public int ReadingRevision;
    internal TextReading ReadingAt(int side) {return side==0?TopReading:BottomReading;}
    internal bool CanCopyRomaji(int side) {var reading=ReadingAt(side);return reading!=null&&reading.Romanization.Length>0;}
    public string Signature() {
        return String.Join("\0",TopLabel,BottomLabel,Top,Bottom,Status,Voice,CanCopyTop.ToString(),CanCopyBottom.ToString(),
            CanReadTop.ToString(),CanReadBottom.ToString(),CanChooseDirection.ToString(),Recording.ToString(),
            ListenCaption,Heard,HeardOriginal,ListenStatus,ListenDisplay,HeardSpeaker,Listening.ToString(),KeepListenPair.ToString(),
            VoiceTicket.ToString(),SendingVoice.ToString(),CanConfigureAutoVoice.ToString(),AutoVoice.ToString(),
            ChatboxTicket.ToString(),ReviseTicket.ToString(),ReviseRecording.ToString(),CanUndo.ToString(),Situation,SituationRecording.ToString(),
            SituationRecognizing.ToString(),AutoCopy.ToString(),AutoCopyRomaji.ToString(),HasJapanese.ToString(),ReadingRevision.ToString(),
            (TopReading!=null).ToString(),(BottomReading!=null).ToString(),ReplyTicket.ToString(),
            ReplyCanCancel.ToString(),ReplyCanRetry.ToString(),ReplyRetryLabel);
    }
}

internal enum VrFailureStep { None, Connection, Panel, Tracking, Image, Pointer }
internal enum VrTrackingState { Waiting, NoController, NoWristPose, Wrist, NoHeadPose, Recalled }
internal enum VrPointerState { Waiting, Dashboard, NoPose, Outside, OnPanel, Resting }

internal sealed partial class VrPanel : IDisposable {
    public const int Width=880,Height=560;
    internal const int RenderWidth=Width*VrText.Scale,RenderHeight=Height*VrText.Scale;
    internal const float WidthMeters=.24f;
    internal static int PanelScale(int scale) {return scale==0?100:Math.Max(75,Math.Min(175,scale));}
    const uint MouseMove=300,MouseDown=301,MouseUp=302,FocusLeave=304,Scroll=305,SmoothScroll=309,Closed=534;
    const uint LeftButton=1,MiddleButton=4;
    const int Edit=1,Anchor=2,Cancel=3,Hide=4,Record=5,CopyTop=6,ReadTop=7,CopyBottom=8,ReadBottom=9,
        FirstLanguage=10,SecondLanguage=11,ReturnToWrist=12,Listen=13,ChangeListenDisplay=14,SendChatbox=15,
        HistoryOpen=16,HistoryClose=17,HistoryTrack=18,HistoryContent=19,Revise=20,FinishRevision=21,UndoRevision=22;
    static readonly Rectangle editButton=new Rectangle(660,12,56,54), hideButton=new Rectangle(784,12,58,54),
        anchorButton=new Rectangle(377,12,130,54), cancelButton=new Rectangle(516,12,100,54),
        recordButton=new Rectangle(18,479,181,44), triggerDragButton=new Rectangle(665,479,195,44);
    static readonly Rectangle topCard=new Rectangle(16,79,848,190), bottomCard=new Rectangle(16,280,848,190);
    readonly Bitmap bitmap=new Bitmap(RenderWidth,RenderHeight,PixelFormat.Format32bppArgb);
    readonly byte[] pixels=new byte[RenderWidth*RenderHeight*4];
    readonly Font labelFont=VrText.Font(17,FontStyle.Bold);
    readonly Font buttonFont=VrText.Font(22);
    readonly Font bodyFont=VrText.Font(30);
    readonly Font resultFont=VrText.Font(32,FontStyle.Bold);
    readonly Font rubyFont=VrText.Font(15);
    readonly Font romajiFont=VrText.Font(21);
    readonly Font compactRubyFont=VrText.Font(12);
    readonly Font compactBodyFont=VrText.Font(25);
    readonly Font compactRomajiFont=VrText.Font(17);
    readonly Font titleFont=VrText.Font(25,FontStyle.Bold);
    readonly VrPlacement placement=new VrPlacement();
    readonly VrInputFocus inputFocus=new VrInputFocus();
    readonly VrWristAttention attention=new VrWristAttention();
    bool pointerEnabled;
    long pointerSince;
    readonly VrMousePosition mousePosition=new VrMousePosition();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Timer timer=new Timer {Interval=33};
    readonly Func<Settings> settings;
    readonly Func<InterfaceText> locale;
    readonly Func<VrOverlayFrame> snapshot;
    readonly Action<int,bool> textAction;
    readonly Action record,hide;
    readonly Action<int> chooseDirection;
    readonly Action<int,VrTransform> savePlacement;
    public Action ListenClick;
    public Action ListenDisplayClick;
    public Action<int> SendClick;
    public Action<int> SendVoiceClick;
    public Action AutoVoiceClick;
    public Action<int> ReviseClick,UndoClick;
    public Action SituationClick,SituationClose;
    public Action AutoCopyClick,AutoCopyRomajiClick;
    public Action<int> CopyRomajiClick;
    VrRuntime runtime;
    VrOverlayTexture gpuTexture;
    ulong handle;
    float panelMeters=WidthMeters;
    float panelAlpha=1;
    long fadeAt;
    bool displayed,interactive,inTick,disposed,rawFallback,recalled,recallPending,gripPressed,grabUsesAction;
    uint boundDevice=VrRuntime.NoDevice;
    VrTransform boundOffset;
    long retryAt,checkAt,grabSampleAt,pressedAt,anchorLostAt=-1,leaveAt=-1,lastAim=-1000,nativeAim=-1000;
    long quitCheckAt;
    int quittingServer;
    bool updateNeeded=true,suspended;
    int pressed,intTop,intBottom,missingFrames;
    int topOverflow=0,bottomOverflow=0;
    TextReading pressedReading;
    int pressedChatboxTicket=-1,paintedChatboxTicket=-1,paintedReviseTicket=-1;
    long reviseChangedAt;
    long chatboxChangedAt,voiceSendChangedAt;
    int paintedVoiceTicket=-1;
    uint pointerGrabButton,pointerGrabCursor;
    long pointerGrabAt,pointerLostAt=-1;
    uint pressedDevice,pressedCursor,aimDevice=VrRuntime.NoDevice,nativeAimDevice=VrRuntime.NoDevice,sampledGripDevice=VrRuntime.NoDevice;
    string signature="",lastTop="",lastBottom="",hint="",lastListenFrame="";
    int listenScroll;
    long hintUntil;
    public bool VisibleConfirmed {get;private set;}
    public bool HasAnchor {get {return boundDevice!=VrRuntime.NoDevice;}}
    public bool Recalled {get {return recalled;}}
    public bool Connected {get {return runtime!=null;}}
    public bool Recording {get;private set;}
    public string InputStatus {get;private set;}
    public string LastGrab {get;private set;}
    public string ImageStatus {get {return !displayed?"—":rawFallback?"RGBA":"Direct3D";}}
    internal VrFailureStep FailureStep {get;private set;}
    internal string FailureCode {get;private set;}
    internal VrTrackingState TrackingState {get;private set;}
    internal VrPointerState PointerState {get;private set;}
    internal bool Suspended {get {return suspended;}}
    internal bool ImageShown {get {return displayed;}}
    internal bool ImageMissing {get {return missingFrames>0;}}

    public VrPanel(Func<Settings> settings,Func<InterfaceText> locale,Func<VrOverlayFrame> snapshot,Action<int,bool> textAction,
        Action record,Action hide,Action<int> chooseDirection,Action<int,VrTransform> savePlacement) {
        this.settings=settings;this.locale=locale;this.snapshot=snapshot;this.textAction=textAction;this.record=record;this.hide=hide;
        this.chooseDirection=chooseDirection;this.savePlacement=savePlacement;
        timer.Tick+=(s,e)=>Tick();
    }
    public void Start() { retryAt=0;timer.Start();Tick(); }
    internal void StartAfterLaunch() {retryAt=clock.ElapsedMilliseconds+460;timer.Interval=460;timer.Start();}
    public void RefreshSize() {Tick();}
    public void Stop() {timer.Stop();Disconnect();SetHistoryOpen(false);FailureStep=VrFailureStep.None;FailureCode=null;}
    public void Suspend(bool suspend) {
        suspended=suspend;
        if(suspend&&WorkspaceHandsFree!=null)WorkspaceHandsFree(false);
        if(suspend)workspaceInput.Reset();
        if(suspend&&runtime!=null) {
            try {CloseCapture();HideConversation();HidePanel();} catch {Disconnect(true);}
        }
    }
    public void InvalidatePlacement() {
        attention.Reset();
        boundDevice=VrRuntime.NoDevice;
        placement.Cancel();
        pressed=0;
        mousePosition.Clear();hoveredAction=0;
        recalled=recallPending=false;
        TrackingState=VrTrackingState.Waiting;
        PointerState=VrPointerState.Waiting;
        if(runtime!=null) runtime.ReleaseGripAction();
        ResetGrabInput();
        updateNeeded=true;
    }
    public void ToggleRecall() {
        if(capturePanelText!=null) CloseCapture();
        if(recalled) {InvalidatePlacement();Tick();return;}
        placement.Cancel();
        if(runtime!=null) runtime.ReleaseGripAction();
        ResetGrabInput();
        workspaceHidden=false;
        recalled=recallPending=true;
        updateNeeded=true;
        retryAt=0;
        Tick();
    }
    public T WithRuntime<T>(Func<VrRuntime,T> work) {
        if(runtime!=null) return work(runtime);
        using(var session=new VrRuntime(false,quittingServer)) return work(session);
    }
    void Disconnect(bool preserveRecall=false) {
        if(WorkspaceHandsFree!=null)WorkspaceHandsFree(false);
        if(WristEditing) {CloseWorkspaceChoices();EndShortcutEdit();}
        if(LearningKeys)LearnKeys(null);
        workspaceInput.Reset();
        pressed=hoveredAction=0;workspaceDrag=workspaceTrackDrag=false;ClearRange();
        mousePosition.Clear();leaveAt=-1;
        bool findAgain=preserveRecall&&recalled;
        var current=runtime;
        if(current!=null) {
            try {
                CloseConversationLayers(current);
                CloseCapture();
                current.ReleaseGripAction();
                current.ReleaseCaptureInput();
                if(handle!=0) {
                    current.Hide(handle);
                    current.DestroyPanel(handle);
                }
            } catch {} finally {current.Dispose();}
        }
        runtime=null;handle=0;pointerEnabled=VisibleConfirmed=displayed=interactive=false;checkAt=quitCheckAt=0;
        if(gpuTexture!=null) {gpuTexture.Dispose();gpuTexture=null;}
        rawFallback=false;
        missingFrames=0;
        inputFocus.Reset();
        InvalidatePlacement();
        recalled=recallPending=findAgain;
    }
    void ReleaseWristInput() {
        if(interactive)runtime.Interactive(handle,false);
        if(pointerEnabled)runtime.PointerInput(handle,false);
        interactive=pointerEnabled=false;
        inputFocus.Reset();mousePosition.Clear();leaveAt=-1;
        workspaceDrag=workspaceTrackDrag=false;ClearRange();
        nativeAimDevice=VrRuntime.NoDevice;nativeAim=-1000;
        if(pressed!=0||hoveredAction!=0||captureSaveNear)updateNeeded=true;
        pressed=hoveredAction=0;captureSaveNear=false;
        lastPointer=Point.Empty;
        if(captureReader!=null)captureReader.Aim(false,clock.ElapsedMilliseconds);
    }
    void RestWrist() {
        attention.Reset();
        ReleaseWristInput();
        PointerState=VrPointerState.Waiting;
    }
    void HidePanel() {
        placement.Cancel();pressed=0;leaveAt=-1;
        runtime.ReleaseGripAction();
        runtime.ReleaseCaptureInput();
        ResetGrabInput();
        RestWrist();
        if(displayed) runtime.Hide(handle);
        VisibleConfirmed=interactive=displayed=false;
        missingFrames=0;
        boundDevice=VrRuntime.NoDevice;
        PointerState=VrPointerState.Waiting;
        updateNeeded=true;
    }
    void Tick() {
        if(disposed||inTick||!settings().VrOverlayEnabled) return;
        inTick=true;
        long now=clock.ElapsedMilliseconds;
        VrFailureStep step=VrFailureStep.Connection;
        try {
            if(runtime!=null&&now>=quitCheckAt) {
                quitCheckAt=now+250;
                if(!runtime.SameServer) {Disconnect(true);retryAt=now+750;return;}
                if(runtime.QuitRequested()) {
                    quittingServer=runtime.ServerPid;
                    try {runtime.ConfirmQuit();}
                    finally {Disconnect(true);}
                    retryAt=now+750;
                    return;
                }
            }
            if(suspended) return;
            var config=settings();
            float desiredWidth=WidthMeters*PanelScale(config.VrPanelScale)/100;
            if(runtime==null) {
                if(now<retryAt) return;
                retryAt=now+3500;
                int running=VrRuntime.FindServer();
                if(running==0||running==quittingServer)return;
                runtime=new VrRuntime(true,quittingServer);
                timer.Interval=33;
                quittingServer=0;
                step=VrFailureStep.Panel;
                handle=runtime.CreatePanel(Width,Height,meters:desiredWidth);
                runtime.PointerInput(handle,false);pointerEnabled=false;
                panelMeters=desiredWidth;
                panelAlpha=1;fadeAt=now;
                FailureStep=VrFailureStep.None;
                FailureCode=null;
                updateNeeded=true;
            }
            bool check=now>=checkAt;
            if(check) checkAt=now+750;
            step=VrFailureStep.Tracking;
            bool dashboard=runtime.DashboardVisible;
            if(sceneDismissal!=null||sceneTranslation!=0) UpdateCaptureScene(now,dashboard);
            runtime.ReadPoses();
            // During an anchored drag the wrist is hidden. Avoid building the workspace and polling unrelated actions.
            if(captureFrameHidden&&captureGuide!=null&&captureGuide.IsDragging) {
                UpdateCaptureGuide(now,dashboard,false);
                return;
            }
            var frame=snapshot();
            VrTransform conversationHead;
            UpdateConversation(frame,now,WorkspaceConversationReady&&!dashboard&&capturePanelText==null&&
                !captureFrameHidden&&runtime.Pose(0,out conversationHead));
            TickWorkspace(frame,dashboard,now);
            if(captureFrameHidden) {
                if(captureGuide!=null) UpdateCaptureGuide(now,dashboard,false);
                return;
            }
            if(panelMeters!=desiredWidth) {
                step=VrFailureStep.Panel;
                runtime.SetPanelWidth(handle,desiredWidth);
                panelMeters=desiredWidth;
                step=VrFailureStep.Tracking;
            }
            int anchor=config.VrAnchorHand==2?2:1;
            uint device=runtime.Device(anchor);
            if(device==VrRuntime.NoDevice&&!recalled) {
                RestWrist();
                if(sceneTools!=0)SceneEvents(dashboard);
                TickCalibration(now,dashboard,false);
                if(captureGuide!=null) {
                    UpdateCaptureGuide(now,dashboard,false);
                }
                TrackingState=VrTrackingState.NoController;
                PointerState=VrPointerState.Waiting;
                if(anchorLostAt<0) anchorLostAt=now;
                if(displayed&&now-anchorLostAt>=300) {
                    if(placement.Holding) LastGrab=Word("Anchor lost · saved placement kept","手腕追踪中断 · 已保留上次位置");
                    HidePanel();
                }
                return;
            }
            anchorLostAt=-1;
            if(!recalled&&boundDevice!=device) {
                RestWrist();
                placement.Cancel();pressed=0;
                runtime.ReleaseGripAction();
                ResetGrabInput();
                boundOffset=config.VrAnchorOffset.IsValid()?config.VrAnchorOffset:VrPlacement.WristOffset(anchor);
                runtime.Position(handle,boundOffset,device);
                boundDevice=device;
                updateNeeded=true;
            }
            if(recalled&&recallPending) {
                runtime.Position(handle,VrTransform.At(0,-.06f,-.53f),0);
                recallPending=false;
            }
            // SteamVR tracks the locked panel at compositor rate, including when our pose sample is late.
            VrTransform hand;
            bool tracked=runtime.Pose(device,out hand);
            if(placement.Editing) {
                VrTransform editAnchor;
                uint editDevice=runtime.Device(placement.SelectedHand);
                bool anchorTracked=runtime.PlacementPose(editDevice,placement.SelectedHand,out editAnchor);
                if(anchorTracked) placement.Follow(editAnchor,boundOffset);
                step=VrFailureStep.Pointer;
                UpdateGrab(now,anchorTracked);
            }
            if(recalled) {
                VrTransform head;
                TrackingState=runtime.Pose(0,out head)?VrTrackingState.Recalled:VrTrackingState.NoHeadPose;
            } else TrackingState=tracked?VrTrackingState.Wrist:VrTrackingState.NoWristPose;
            step=VrFailureStep.Pointer;
            if(pressed!=0&&now-pressedAt>2200) {pressed=0;workspaceDrag=workspaceTrackDrag=false;ClearRange();}
            bool captured=pressed!=0||placement.Holding;
            bool guideDragging=captureGuide!=null&&captureGuide.IsDragging;
            VrTransform headPose;
            bool hasHead=runtime.Pose(0,out headPose);
            bool available=hasHead&&(tracked||recalled)&&!workspaceHidden&&!dashboard&&!guideDragging;
            double angle=available&&!recalled?VrWristAttention.Degrees(headPose,hand*boundOffset,panelMeters):180;
            bool attending=attention.Update(now,angle,available,captured,recalled||placement.Editing);
            bool fade=config.VrPanelGazeFade&&tracked&&!placement.Editing&&!recalled&&!dashboard&&!captured&&
                captureGuide==null&&captureCountdown==0&&calibrationDraft==null;
            float target=fade?VrGazeFade.Target(angle):1;
            float opacity=VrGazeFade.Step(panelAlpha,target,now-fadeAt);
            fadeAt=now;
            if(opacity!=panelAlpha) {runtime.SetPanelAlpha(handle,opacity);panelAlpha=opacity;}
            bool canPoint=attending&&(captured||panelAlpha>=.4f);
            bool pointerTracked=false;
            int aiming=canPoint?AimedHand(device,now,out pointerTracked):0;
            if(!canPoint||!pointerTracked) {
                if(pointerEnabled||interactive||pressed!=0)ReleaseWristInput();
            }
            if(sceneTranslation!=0&&sceneTools!=0)SceneEvents(aiming!=0||pressed!=0||placement.Holding||dashboard);
            TickCalibration(now,dashboard,tracked||recalled);
            step=VrFailureStep.Image;
            Recording=frame.Recording;
            if(frame.Top!=lastTop) {lastTop=frame.Top;intTop=0;}
            if(frame.Bottom!=lastBottom) {lastBottom=frame.Bottom;intBottom=0;}
            string listenFrame=frame.HeardOriginal+"\0"+(frame.KeepListenPair?"":frame.Heard)+"\0"+frame.ListenDisplay;
            if(lastListenFrame!=listenFrame) {lastListenFrame=listenFrame;listenScroll=0;}
            if(hint.Length>0&&now>=hintUntil) {hint="";updateNeeded=true;}
            if(leaveAt>=0&&now-leaveAt>130) {
                mousePosition.Clear();leaveAt=-1;
                SetCaptureSaveNear(false);
                if(hoveredAction!=0) {hoveredAction=0;updateNeeded=true;}
            }
            if(captureReader!=null&&captureReader.UpdateHover(now)) updateNeeded=true;
            string state=(capturePanelText!=null?"Capture\0"+capturePanelText:
                historyOpen?"History\0"+History.Revision:frame.Signature())+locale().Code+DesktopTheme.Current.Id;
            bool imageMissing=check&&displayed&&!runtime.HasOpaquePanelPixels(handle,pixels);
            if(check&&displayed) {
                missingFrames=imageMissing?missingFrames+1:0;
                if(missingFrames>=2) rawFallback=true;
            }
            if(updateNeeded||signature!=state||imageMissing) {
                Paint(frame);
                int ticket=historyOpen||capturePanelText!=null?-1:frame.ChatboxTicket;
                if(paintedChatboxTicket!=ticket) {
                    paintedChatboxTicket=ticket;
                    chatboxChangedAt=now;
                }
                int voiceTicket=historyOpen||capturePanelText!=null?-1:frame.VoiceTicket;
                if(paintedVoiceTicket!=voiceTicket) {paintedVoiceTicket=voiceTicket;voiceSendChangedAt=now;}
                int reviseTicket=historyOpen||capturePanelText!=null?-1:frame.ReviseTicket;
                if(paintedReviseTicket!=reviseTicket) {
                    paintedReviseTicket=reviseTicket;
                    reviseChangedAt=now;
                }
                signature=state;
                updateNeeded=false;
            }
            if(workspaceHidden) return;
            if(!displayed) {
                runtime.Show(handle);
                displayed=true;
                checkAt=now+80;
            } else if(check) {
                if(!runtime.IsShown(handle)) runtime.Show(handle);
                VisibleConfirmed=!imageMissing&&runtime.IsShown(handle);
            }
            step=VrFailureStep.Pointer;
            PointerState=dashboard?VrPointerState.Dashboard:
                TrackingState!=VrTrackingState.Wrist&&TrackingState!=VrTrackingState.Recalled?VrPointerState.Waiting:
                !canPoint?VrPointerState.Resting:!pointerTracked?VrPointerState.NoPose:
                aiming!=0?VrPointerState.OnPanel:VrPointerState.Outside;
            bool wantsInput=pointerEnabled&&inputFocus.Update(now,aiming!=0,pressed!=0||placement.Holding,dashboard);
            if(activeSceneHandle!=0){wantsInput=false;inputFocus.Reset();}
            if(wantsInput!=interactive) {
                runtime.Interactive(handle,wantsInput);
                interactive=wantsInput;
                if(!interactive&&!dashboard) leaveAt=now;
            }
            VrEvent item;
            for(int i=0;i<48&&runtime!=null&&displayed&&runtime.Poll(handle,out item);i++)
                Handle(item,frame,hand*boundOffset,now,dashboard,tracked||recalled);
            if(runtime!=null&&captureGuide!=null) UpdateCaptureGuide(now,dashboard,pointerEnabled&&(aiming!=0||runtime.HasPointer(handle)));
            if(runtime!=null&&captureReader!=null&&!wantsInput&&(!pointerEnabled||!runtime.HasPointer(handle))) captureReader.Aim(false,now);
            if(runtime!=null&&displayed&&SaveWorkspace==null) PollCaptureShortcut(frame,dashboard,now);
        } catch(Exception ex) {
            FailureStep=step;
            var vrError=ex as VrRuntimeException;
            FailureCode=vrError==null?"0x"+ex.HResult.ToString("X8"):"SteamVR #"+vrError.ErrorCode;
            retryAt=now+3500;
            Disconnect(true);
        } finally {
            inTick=false;
            // While SteamVR is unavailable the frame loop has nothing to draw.
            // Wake at the existing retry deadline, including after a server quit.
            if(runtime==null&&!disposed&&timer.Enabled)
                timer.Interval=(int)Math.Max(33L,Math.Min(3500L,retryAt-clock.ElapsedMilliseconds));
        }
    }
    void ResetGrabInput() {
        pointerGrabButton=0;pointerLostAt=-1;
        gripPressed=false;
        sampledGripDevice=aimDevice=nativeAimDevice=VrRuntime.NoDevice;
        lastAim=nativeAim=-1000;
        placement.ResetGrip();
        InputStatus=null;
    }
    void UpdateGrab(long now,bool anchorTracked) {
        int mover=placement.DragHand;
        uint device=runtime.Device(mover);
        VrTransform hand;
        bool held=false;
        float squeeze=0;
        if(!runtime.PlacementPose(device,mover,out hand)) {
            if(!placement.Holding) {
                runtime.ReleaseGripAction();
                ResetGrabInput();
            }
            InputStatus=(mover==2?Word("Right","右手"):Word("Left","左手"))+" · "+
                (device==VrRuntime.NoDevice?Word("controller not assigned","SteamVR 未分配手柄编号"):
                    Word("tracking pose unavailable","手柄已分配，暂未取得有效位姿"));
            if(placement.Holding&&now-grabSampleAt>=250) AbortGrab();
            return;
        }
        VrTransform tip,grip;
        runtime.ControllerTransforms(device,mover,out tip,out grip);
        var ray=hand*tip;
        bool aims=runtime.Intersects(handle,ray)||VrPlacement.RayHits(placement.World,ray,panelMeters,panelMeters*Height/Width);
        if(aims) {aimDevice=device;lastAim=now;}
        bool nativeHit=nativeAimDevice==device&&(now-nativeAim<=220||runtime.HasPointer(handle));
        bool onPanel=aims||aimDevice==device&&now-lastAim<=180||nativeHit;
        if(pointerGrabButton!=0) {
            if(device!=placement.GrabDevice||!placement.Move(hand)||now-pointerGrabAt>=15000) {AbortGrab();return;}
            if(onPanel) pointerLostAt=-1;
            else if(pointerLostAt<0) pointerLostAt=now;
            else if(now-pointerLostAt>=1200) {AbortGrab();return;}
            grabSampleAt=now;
            return;
        }
        // Keep the opposite hand's action set stable throughout the edit. SteamVR's pointer
        // focus and action availability can change on different frames when the ray moves.
        bool inputReady=runtime.ReadGrip(device,mover,gripPressed&&sampledGripDevice==device,
            true,placement.Holding&&grabUsesAction,out held,out squeeze);
        if(!inputReady) {
            InputStatus=(mover==2?Word("Right","右手"):Word("Left","左手"))+" · "+
                (onPanel?Word("aim on panel","命中面板"):Word("aim outside","未命中"))+" · "+
                Word("Grip polling unavailable; listening for overlay events","握持状态暂不可读，正在监听覆盖层握持事件")+" ("+runtime.GripDetail+")";
            if(placement.Holding&&now-grabSampleAt>=250) AbortGrab();
            return;
        }
        InputStatus=(mover==2?Word("Right","右手"):Word("Left","左手"))+" · "+
            (held?Word("grip held","已握持"):Word("grip released","已松开"))+" · "+
            (onPanel?Word("aim on panel","命中面板"):Word("aim outside","未命中"))+" · "+squeeze.ToString("0.00")+" · "+runtime.GripSource;
        ApplyGripSample(now,device,hand,held,onPanel,anchorTracked);
    }
    void ApplyGripSample(long now,uint device,VrTransform hand,bool held,bool onPanel,bool anchorTracked) {
        if(held&&(!gripPressed||sampledGripDevice!=device))
            LastGrab=onPanel?Word("Grip detected on panel","检测到握持键按下，射线已命中"):
                Word("Grip detected outside panel","检测到握持键按下，射线未命中");
        sampledGripDevice=device;
        gripPressed=held;
        if(placement.Holding) {
            if(device!=placement.GrabDevice) {AbortGrab();return;}
            grabSampleAt=now;
            if(!placement.Move(hand)) {AbortGrab();return;}
            if(!held) {
                ReleasePlacement();
            }
            return;
        }
        if(!placement.CanGrab(runtime.Hand(device),device,held,onPanel&&anchorTracked,now)) return;
        if(!placement.Grab(device,hand)) return;
        grabUsesAction=runtime.GripSource=="SteamVR Input";
        grabSampleAt=now;
        pressed=0;
        runtime.Position(handle,placement.GrabOffset,device);
        LastGrab=Word("Panel grabbed","面板已抓住");
        updateNeeded=true;
    }
    internal static uint GripPointerDevice(uint reported,uint dashboardDevice,uint expected) {
        if(expected==VrRuntime.NoDevice) return VrRuntime.NoDevice;
        if(reported==0||reported==VrRuntime.NoDevice) reported=dashboardDevice;
        return reported==expected?reported:VrRuntime.NoDevice;
    }
    bool HandlePlacementPointer(VrEvent item,long now,bool tracked) {
        if(!placement.Editing||(item.Type!=MouseDown&&item.Type!=MouseUp)) return false;
        if(pointerGrabButton!=0) {
            if(item.Type==MouseUp&&item.Button==pointerGrabButton&&item.Cursor==pointerGrabCursor&&
                (item.Device==placement.GrabDevice||item.Device==0||item.Device==VrRuntime.NoDevice)) {
                VrTransform hand;
                if(runtime.PlacementPose(placement.GrabDevice,placement.DragHand,out hand)&&placement.Move(hand)) {
                    ReleasePlacement();
                } else AbortGrab();
            }
            return true;
        }
        if(placement.Holding) return true;
        bool middle=item.Button==MiddleButton;
        Point position;
        bool handlePress=item.Button==LeftButton&&mousePosition.Read(item,Width,Height,false,out position)&&triggerDragButton.Contains(position);
        if(!middle&&!handlePress) return false;
        if(item.Type!=MouseDown||!tracked) return true;
        uint expected=runtime.Device(placement.DragHand);
        uint dashboardDevice=runtime.DashboardPointerDevice;
        uint device=GripPointerDevice(item.Device,dashboardDevice,expected);
        // Some compositor events omit a tracked device. Use a recent device-tagged
        // pointer sample for this cursor only if the primary pointer is unknown.
        if(device==VrRuntime.NoDevice&&(item.Device==0||item.Device==VrRuntime.NoDevice)&&(dashboardDevice==0||dashboardDevice==VrRuntime.NoDevice)&&now-nativeAim<=220&&
            mousePosition.MatchesCursor(item.Cursor)) device=GripPointerDevice(nativeAimDevice,VrRuntime.NoDevice,expected);
        VrTransform pose;
        if(device==VrRuntime.NoDevice||!runtime.PlacementPose(device,placement.DragHand,out pose)||!placement.Grab(device,pose)) return true;
        runtime.Position(handle,placement.GrabOffset,device);
        runtime.ReleaseGripAction();
        pointerGrabButton=item.Button;pointerGrabCursor=item.Cursor;pointerGrabAt=grabSampleAt=now;pointerLostAt=-1;
        InputStatus=middle?Word("Grip · SteamVR overlay event","侧握键 · SteamVR 覆盖层事件"):
            Word("Trigger · SteamVR overlay event","扳机键 · SteamVR 覆盖层事件");
        LastGrab=Word("Panel grabbed","面板已抓住");
        pressed=0;updateNeeded=true;
        return true;
    }
    void AbortGrab() {
        CancelPlacement();
        LastGrab=Word("Tracking interrupted · last saved placement restored","追踪中断 · 已恢复上次位置");
        Hint(LastGrab);
    }
    bool Aims(uint device,int candidate,VrTransform hand) {
        VrTransform tip,grip;
        runtime.ControllerTransforms(device,candidate,out tip,out grip);
        return runtime.Intersects(handle,hand*tip);
    }
    int AimedHand(uint anchored,long now,out bool tracked) {
        tracked=false;
        int opposite=runtime.Hand(anchored)==1?2:1;
        for(int i=0;i<(placement.Editing||recalled?2:1);i++) {
            int candidate=i==0?opposite:3-opposite;
            uint index=runtime.Device(candidate);
            VrTransform hand;
            if(!runtime.Pose(index,out hand)) continue;
            tracked=true;
            if(!pointerEnabled) {
                runtime.PointerInput(handle,true);pointerEnabled=true;pointerSince=now;
            }
            if(Aims(index,candidate,hand)) return candidate;
        }
        return 0;
    }
    void Handle(VrEvent item,VrOverlayFrame frame,VrTransform world,long now,bool dashboard,bool tracked) {
        if(item.Type==Closed) {hide();return;}
        if(item.Type==FocusLeave) {
            leaveAt=now;
            nativeAimDevice=VrRuntime.NoDevice;
            if(captureReader!=null) captureReader.Aim(false,now);
            return;
        }
        if(!pointerEnabled||item.Age>.6f||now-item.Age*1000.0<pointerSince||!interactive&&pointerGrabButton==0)return;
        if(HandlePlacementPointer(item,now,tracked)) return;
        if(placement.Holding&&item.Type!=MouseMove) return;
        if(item.Type==Scroll||item.Type==SmoothScroll) {
            if(placement.Editing) return;
            if(capturePanelText!=null) {ScrollCaptureResult(item);return;}
            if(historyOpen) {
                ScrollHistory(item.Type==SmoothScroll?-80f*item.Y:item.Y>0?-72:item.Y<0?72:0);
                return;
            }
            if(UsesWorkspace(frame)) {
                if(!WorkspacePageOpen||workspaceDetail!=null) ScrollWorkspace(item.Type==SmoothScroll?-80f*item.Y:item.Y>0?-72:item.Y<0?72:0);
                return;
            }
            var top=HasListenStrip(frame)?listenTopCard:topCard;
            var bottom=HasListenStrip(frame)?listenBottomCard:bottomCard;
            if(HasListenStrip(frame)&&listenStrip.Contains(lastPointer)) {
                int row=frame.KeepListenPair?52:104;
                int labelWidth=ListenLabelWidth(frame.HeardSpeaker);
                int range=Math.Max(ListenOverflow(frame.HeardOriginal,row,labelWidth),ListenOverflow(frame.Heard,row,labelWidth));
                int next=Math.Max(0,Math.Min(range,listenScroll+(item.Y>0?-28:28)));
                if(next!=listenScroll) {listenScroll=next;updateNeeded=true;}
            } else if(bottom.Contains(lastPointer)) ScrollCard(1,item.Y>0?-1:1);
            else if(top.Contains(lastPointer)) ScrollCard(0,item.Y>0?-1:1);
            return;
        }
        if(item.Type<MouseMove||item.Type>MouseUp) return;
        Point pointer;
        if(!mousePosition.Read(item,Width,Height,item.Type==MouseMove,out pointer)) return;
        if(item.Type==MouseMove) {
            lastPointer=pointer;leaveAt=-1;
            if(rangeCommit!=null&&pressed!=0&&item.Cursor==pressedCursor) {
                if(rangeSerial!=workspaceSerial) {ClearRange();pressed=0;return;}
                int preview=rangeValue(pointer.X);
                if(preview!=rangePreview) {
                    rangePreview=preview;
                    if(rangeLive!=null)rangeLive(preview);
                    updateNeeded=true;
                }
                pressedAt=now;return;
            }
            int hover=Hit(pointer,frame);
            if(hoveredAction!=hover) {hoveredAction=hover;updateNeeded=true;}
            MoveCapturePointer(item,pointer,now);
            if(pressed==WorkspaceFeed&&item.Cursor==pressedCursor) {
                int delta=workspacePointerY-pointer.Y;
                workspaceDragDistance+=Math.Abs(delta);
                if(workspaceTrackDrag) {
                    float fraction=Math.Max(0,Math.Min(1,(pointer.Y-feedRail.Top)/(float)feedRail.Height));
                    ScrollWorkspace(fraction*WorkspaceScrollMax-WorkspaceScrollOffset);
                } else if(workspaceDragDistance>=6) {
                    workspaceDrag=true;
                    ScrollWorkspace(delta);
                }
                workspacePointerY=pointer.Y;pressedAt=now;
            }
            if(historyOpen&&item.Cursor==pressedCursor) {
                if(pressed==HistoryTrack) {DragHistoryTrack(pointer.Y);pressedAt=now;}
                if(pressed==HistoryContent) {
                    ScrollHistory(historyDragY-pointer.Y);
                    historyDragY=pointer.Y;pressedAt=now;
                }
            }
            uint source=item.Device;
            if(runtime.Hand(source)==0) source=runtime.DashboardPointerDevice;
            if(runtime.Hand(source)!=0) {
                nativeAimDevice=source;nativeAim=now;
                if(TrackingState==VrTrackingState.Wrist||TrackingState==VrTrackingState.Recalled)
                    PointerState=VrPointerState.OnPanel;
            }
            return;
        }
        if(item.Button!=LeftButton) return;
        int target=Hit(pointer,frame);
        if(item.Type==MouseDown) {
            if(pressed!=0||target==0||!tracked) return;
            if(target==SendChatbox&&(paintedChatboxTicket!=frame.ChatboxTicket||now-item.Age*1000.0<chatboxChangedAt)) return;
            if(target==SendVoice&&(paintedVoiceTicket!=frame.VoiceTicket||now-item.Age*1000.0<voiceSendChangedAt)) return;
            if(target==Record&&frame.ReplyTicket>=0&&VisibleReplyTicket!=frame.ReplyTicket) return;
            bool replyButton=target==Revise||target==FinishRevision||target==UndoRevision;
            if(replyButton&&(paintedReviseTicket!=frame.ReviseTicket||now-item.Age*1000.0<reviseChangedAt)) return;
            pressed=target;
            if(UsesWorkspace(frame)&&target>=WorkspaceStart) {
                if(rangeCommit!=null)ClearRange();
                var control=target==WorkspaceFeed?null:workspaceControls[target-WorkspaceStart];
                if(control!=null&&control.BeginDrag!=null)control.BeginDrag(pointer.X);
                workspacePressedSerial=workspaceSerial;
                workspacePointerY=pointer.Y;workspaceDragDistance=0;workspaceDrag=false;
                workspaceTrackDrag=target==WorkspaceFeed&&Rectangle.Inflate(feedRail,5,0).Contains(pointer);
                workspacePressEntry=target==WorkspaceFeed?WorkspaceEntryAt(pointer):
                    workspaceControls[target-WorkspaceStart].Entry;
                if(workspaceBrowsing)workspaceAccess=now;
            }
            pressedHistoryEntry=target==HistoryCopy?HistoryEntryAtCopy(pointer,out pressedHistoryPart):
                target==HistoryImage?HistoryEntryAtImage(pointer):
                target==HistorySendText||target==HistorySendVoice?HistoryEntryAtSend(pointer,target==HistorySendVoice):null;
            pressedReading=target==RomajiTop?frame.TopReading:target==RomajiBottom?frame.BottomReading:null;
            pressedChatboxTicket=target==SendVoice?frame.VoiceTicket:target==SendChatbox?frame.ChatboxTicket:
                target==Record?frame.ReplyTicket:replyButton?frame.ReviseTicket:-1;
            pressedDevice=item.Device;
            pressedCursor=item.Cursor;
            pressedAt=now;
            if(target==HistoryTrack) BeginHistoryTrackDrag(pointer);
            if(target==HistoryContent) historyDragY=pointer.Y;
            if(target==CaptureTrack&&captureReader.BeginTrack(pointer)) updateNeeded=true;
            if(target==CaptureBody) readerDragY=pointer.Y;
            return;
        }
        if(item.Cursor!=pressedCursor||item.Device!=pressedDevice&&
            item.Device!=VrRuntime.NoDevice&&pressedDevice!=VrRuntime.NoDevice) return;
        int saved=pressed;
        pressed=0;
        if(rangeCommit!=null) {
            var commit=rangeCommit;int value=rangeValue(pointer.X);
            ClearRange();
            if(saved!=0&&rangeSerial==workspaceSerial){commit(value);WorkspaceRefresh();}
            return;
        }
        if(saved==WorkspaceFeed) {
            bool select=!workspaceDrag&&!workspaceTrackDrag&&target==WorkspaceFeed&&workspacePressEntry>=0&&
                workspacePressEntry==WorkspaceEntryAt(pointer);
            workspaceDrag=workspaceTrackDrag=false;
            if(workspaceBrowsing)workspaceAccess=now;
            if(select&&workspaceDetail==null)SelectWorkspaceLine(workspacePressEntry);
            return;
        }
        if(target==0||target!=saved) return;
        if(UsesWorkspace(frame)&&target>=WorkspaceStart) {
            if(workspaceBrowsing)workspaceAccess=now;
            var action=workspaceControls[target-WorkspaceStart];
            if(workspacePressedSerial==workspaceSerial&&workspacePressEntry==action.Entry&&action.Invoke!=null) {
                action.Invoke();WorkspaceRefresh();
            }
            return;
        }
        if(target>=CalibrationOpen&&target<CalibrationAdjust+10) {ActOnCalibration(target);return;}
        if(target>=CaptureViewMode&&target<=CaptureScene||target==CaptureSubmit||target==CaptureRetry||target==CaptureHands) {CaptureActionClick(target);return;}
        switch(target) {
            case HistoryOpen: SetHistoryOpen(true);break;
            case HistoryClose: SetHistoryOpen(false);break;
            case HistoryCopy:
                HistoryCopyPart picked;
                var entry=HistoryEntryAtCopy(pointer,out picked);
                if(entry!=null&&ReferenceEquals(entry,pressedHistoryEntry)&&picked==pressedHistoryPart)
                    CopyVrHistory(entry,picked);
                pressedHistoryEntry=null;
                break;
            case HistorySendText:
            case HistorySendVoice:
                ClickHistorySend(pointer,target==HistorySendVoice);
                pressedHistoryEntry=null;
                break;
            case HistoryImage:
                var screenshot=HistoryEntryAtImage(pointer);
                if(screenshot!=null&&ReferenceEquals(screenshot,pressedHistoryEntry)) OpenCaptureHistory(screenshot);
                pressedHistoryEntry=null;
                break;
            case CaptureFull: BeginOverlayCapture(false);break;
            case CapturePartial: BeginOverlayCapture(true);break;
            case CaptureClose: CloseCapture();break;
            case CaptureToggle: ToggleCaptureLanguage();break;
            case SituationStart: if(SituationClick!=null) SituationClick();break;
            case SituationStop: if(SituationClose!=null) SituationClose();break;
            case AutoCopyToggle: if(AutoCopyClick!=null) AutoCopyClick();break;
            case AutoRomajiToggle: if(AutoCopyRomajiClick!=null) AutoCopyRomajiClick();break;
            case RomajiTop: case RomajiBottom:
                int side=target==RomajiTop?0:1;
                if(CopyRomajiClick!=null&&ReferenceEquals(pressedReading,frame.ReadingAt(side))) CopyRomajiClick(side);
                break;
            case Edit:
                if(placement.Editing) CommitPlacement();
                else if(tracked) {
                    // Keep recent pointer events while arming the next fresh grip.
                    placement.Edit(world,settings().VrAnchorHand==2?2:1);
                    uint source=item.Device;
                    if(runtime.Hand(source)==0) source=runtime.DashboardPointerDevice;
                    if(runtime.Hand(source)==placement.DragHand) {nativeAimDevice=source;nativeAim=now;}
                    LastGrab=Word("Unlocked · waiting for grip","已解锁 · 等待握持");
                    updateNeeded=true;
                }
                break;
            case Anchor:
                ChangePlacementWrist();
                break;
            case Cancel: CancelPlacement();break;
            case ReturnToWrist: ToggleRecall();break;
            case Hide: hide();break;
            case Record: if(pressedChatboxTicket==frame.ReplyTicket) record();break;
            case Listen: if(ListenClick!=null) ListenClick();break;
            case ChangeListenDisplay: if(ListenDisplayClick!=null) ListenDisplayClick();break;
            case CopyTop: textAction(0,false);break;
            case ReadTop: textAction(0,true);break;
            case CopyBottom: textAction(1,false);break;
            case ReadBottom: textAction(1,true);break;
            case SendChatbox:
                if(SendClick!=null&&pressedChatboxTicket==frame.ChatboxTicket) SendClick(pressedChatboxTicket);
                break;
            case SendVoice:
                if(SendVoiceClick!=null&&pressedChatboxTicket==frame.VoiceTicket) SendVoiceClick(pressedChatboxTicket);
                break;
            case AutoVoiceToggle: if(AutoVoiceClick!=null) AutoVoiceClick();break;
            case Revise:
            case FinishRevision:
                if(ReviseClick!=null&&pressedChatboxTicket==frame.ReviseTicket) ReviseClick(pressedChatboxTicket);
                break;
            case UndoRevision:
                if(UndoClick!=null&&pressedChatboxTicket==frame.ReviseTicket) UndoClick(pressedChatboxTicket);
                break;
            case FirstLanguage: chooseDirection(0);break;
            case SecondLanguage: chooseDirection(1);break;
        }
    }
    Point lastPointer;
    int hoveredAction;
    void ReleasePlacement() {
        uint device=runtime.Device(placement.SelectedHand);
        VrTransform wrist,relative;
        if(!runtime.PlacementPose(device,placement.SelectedHand,out wrist)||!placement.Release(wrist,out relative)) {
            AbortGrab();return;
        }
        runtime.Position(handle,relative,device);
        runtime.ReleaseGripAction();
        ResetGrabInput();
        LastGrab=Word("Follows wrist · drag again or press Lock","已贴回手腕 · 可继续拖动，点「锁定」保存");
        updateNeeded=true;
    }
    void ChangePlacementWrist() {
        int hand=3-placement.SelectedHand;
        uint device=runtime.Device(hand);
        VrTransform wrist,relative;
        if(!runtime.PlacementPose(device,hand,out wrist)||!placement.ChangeAnchor(hand,wrist,out relative)) {
            Hint(Word("Other wrist not tracked","暂时无法追踪另一只手腕"));return;
        }
        runtime.Position(handle,relative,device);
        runtime.ReleaseGripAction();
        ResetGrabInput();
        updateNeeded=true;
    }
    void CommitPlacement() {
        uint device=runtime.Device(placement.SelectedHand);
        VrTransform hand,offset;
        if(!runtime.PlacementPose(device,placement.SelectedHand,out hand)||!placement.Offset(hand,out offset)) {
            AbortGrab();
            return;
        }
        runtime.Position(handle,offset,device);
        try {savePlacement(placement.SelectedHand,offset);}
        catch {
            CancelPlacement();
            LastGrab=Word("Position could not be saved","保存位置失败，已恢复上次位置");
            Hint(LastGrab);
            return;
        }
        boundDevice=device;boundOffset=offset;
        placement.Cancel();
        runtime.ReleaseGripAction();
        ResetGrabInput();
        LastGrab=Word("Position locked and saved","已锁定并保存腕位");
        Hint(LastGrab);
    }
    void CancelPlacement() {
        placement.Cancel();pressed=0;updateNeeded=true;
        runtime.ReleaseGripAction();
        ResetGrabInput();
        if(boundDevice!=VrRuntime.NoDevice) runtime.Position(handle,boundOffset,boundDevice);
    }
    void Hint(string value) {hint=value;hintUntil=clock.ElapsedMilliseconds+4300;updateNeeded=true;}
    void ScrollCard(int side,int delta) {
        int value=side==0?intTop:intBottom;
        int next=Math.Max(0,Math.Min(side==0?topOverflow:bottomOverflow,value+delta*38));
        if(side==0) intTop=next;else intBottom=next;
        if(value!=next) updateNeeded=true;
    }
    static Rectangle CardAction(Rectangle card,int slot) {return new Rectangle(card.Right-72-slot*62,card.Top+7,56,51);}
    static Rectangle CopyArea(Rectangle card) {return CardAction(card,0);}
    static Rectangle ReadArea(Rectangle card) {return CardAction(card,1);}
    static Rectangle SendArea(Rectangle card) {return CardAction(card,2);}
    static Rectangle ReviseArea(Rectangle card) {return CardAction(card,3);}
    static Rectangle UndoArea(Rectangle card) {return CardAction(card,4);}
    static Rectangle VoiceArea(Rectangle card) {return CardAction(card,6);}
    static Rectangle AutoVoiceArea(Rectangle card) {return CardAction(card,7);}
    Rectangle RomajiArea(Rectangle card,int side,VrOverlayFrame frame) {
        if(side==0) return CardAction(card,2);
        bool revise=frame.ReviseTicket>=0&&ReviseClick!=null;
        int slot=revise?(frame.CanUndo&&UndoClick!=null?5:4):frame.ChatboxTicket>=0?3:frame.CanReadBottom?2:frame.CanCopyBottom?1:0;
        return CardAction(card,slot);
    }
    static readonly Rectangle listenArea=new Rectangle(210,479,148,44);
    static readonly Rectangle footerCaption=new Rectangle(21,527,838,29);
    static Rectangle DirectionArea(int side) {return new Rectangle(369+side*247,474,238,52);}
    static readonly Rectangle listenStrip=new Rectangle(16,356,848,114);
    static readonly Rectangle listenModeButton=new Rectangle(228,12,166,54);
    static readonly Rectangle autoCopyArea=new Rectangle(406,17,129,45),autoRomajiArea=new Rectangle(540,17,113,45);
    static readonly Rectangle listenTopCard=new Rectangle(16,79,848,134),listenBottomCard=new Rectangle(16,217,848,134);
    const int SituationStart=29,SituationStop=30,RomajiTop=31,RomajiBottom=32,AutoCopyToggle=33,AutoRomajiToggle=34,SendVoice=36,AutoVoiceToggle=37;
    static Rectangle SituationArea(Rectangle card) {return new Rectangle(card.Left+275,card.Top+9,180,42);}
    static Rectangle SituationCloseArea(Rectangle card) {return new Rectangle(card.Left+458,card.Top+9,40,42);}
    static bool HasListenStrip(VrOverlayFrame f) {return f.Listening||f.ListenStatus.Length!=0;}
    internal int Hit(Point point,VrOverlayFrame frame) {
        if(capturePanelText!=null) return CaptureHit(point);
        if(historyOpen) return HitHistory(point);
        if(UsesWorkspace(frame)) return WorkspaceHit(point);
#if VR_LAYOUT_TEST
        if(editButton.Contains(point)) return recalled?ReturnToWrist:Edit;
        if(hideButton.Contains(point)) return Hide;
        if(placement.Editing) {
            if(anchorButton.Contains(point)) return Anchor;
            if(cancelButton.Contains(point)) return Cancel;
            return 0;
        }
        if(History!=null&&historyButton.Contains(point)) return HistoryOpen;
        if(AutoCopyClick!=null&&autoCopyArea.Contains(point)) return AutoCopyToggle;
        if(AutoCopyRomajiClick!=null&&frame.HasJapanese&&autoRomajiArea.Contains(point)) return AutoRomajiToggle;
        if(!frame.ReviseRecording&&!frame.SituationRecording&&recordButton.Contains(point)) return Record;
        if(frame.ListenDisplay.Length!=0&&listenModeButton.Contains(point)) return ChangeListenDisplay;
        if(frame.ListenCaption.Length!=0&&listenArea.Contains(point)) return Listen;
        if(frame.CanChooseDirection&&DirectionArea(0).Contains(point)) return FirstLanguage;
        if(frame.CanChooseDirection&&DirectionArea(1).Contains(point)) return SecondLanguage;
        if(CanStartCapture(frame)) {
            if(captureFullButton.Contains(point)) return CaptureFull;
            if(capturePartialButton.Contains(point)) return CapturePartial;
            if(SaveCaptureCalibration!=null&&calibrationButton.Contains(point)) return CalibrationOpen;
        }
        var top=HasListenStrip(frame)?listenTopCard:topCard;
        var bottom=HasListenStrip(frame)?listenBottomCard:bottomCard;
        if(SendVoiceClick!=null&&frame.VoiceTicket>=0&&VoiceArea(bottom).Contains(point)) return SendVoice;
        if(AutoVoiceClick!=null&&frame.CanConfigureAutoVoice&&AutoVoiceArea(bottom).Contains(point)) return AutoVoiceToggle;
        if(SituationClick!=null&&!frame.SituationRecognizing&&(!frame.Recording||frame.SituationRecording)&&SituationArea(top).Contains(point))
            return SituationStart;
        if(SituationClose!=null&&(frame.Situation.Length>0||frame.SituationRecording||frame.SituationRecognizing)&&SituationCloseArea(top).Contains(point))
            return SituationStop;
        if(CopyRomajiClick!=null&&frame.CanCopyRomaji(0)&&RomajiArea(top,0,frame).Contains(point)) return RomajiTop;
        if(CopyRomajiClick!=null&&frame.CanCopyRomaji(1)&&RomajiArea(bottom,1,frame).Contains(point)) return RomajiBottom;
        if(frame.CanCopyTop&&CopyArea(top).Contains(point)) return CopyTop;
        if(frame.CanReadTop&&ReadArea(top).Contains(point)) return ReadTop;
        if(frame.CanCopyBottom&&CopyArea(bottom).Contains(point)) return CopyBottom;
        if(frame.CanReadBottom&&ReadArea(bottom).Contains(point)) return ReadBottom;
        if(frame.ChatboxTicket>=0&&SendArea(bottom).Contains(point)) return SendChatbox;
        if(frame.ReviseTicket>=0&&ReviseClick!=null&&ReviseArea(bottom).Contains(point))
            return frame.ReviseRecording?FinishRevision:Revise;
        if(frame.CanUndo&&UndoClick!=null&&UndoArea(bottom).Contains(point)) return UndoRevision;
#endif
        return 0;
    }
    string Word(string en,string zh) {return VrOptions.TextFor(locale(),en,zh);}
    internal Bitmap DrawFrame(VrOverlayFrame frame) {
        var theme=DesktopTheme.Current;
        using(var g=Graphics.FromImage(bitmap)) {
            g.PageUnit=GraphicsUnit.Pixel;
            g.ScaleTransform(VrText.Scale,VrText.Scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.Clear(theme.Background);
            if(capturePanelText!=null) {DrawCapturePage(g,theme);return bitmap;}
            if(historyOpen) {DrawHistory(g,theme);return bitmap;}
            if(UsesWorkspace(frame)) {DrawWorkspace(g,theme,frame);return bitmap;}
#if VR_LAYOUT_TEST
            Label(g,"VRC "+Word("Translate","翻译"),
                titleFont,theme.Text,new Rectangle(21,12,207,54),false);
            Icon(g,editButton,recalled?"vr":placement.Editing?"unlock":"lock",theme,true);
            Icon(g,hideButton,"clear",theme,borderless:true);
            if(placement.Editing) {
                Button(g,anchorButton,placement.SelectedHand==1?Word("Left hand","左手锚点"):Word("Right hand","右手锚点"),
                    false,theme);
                Icon(g,cancelButton,"clear",theme,borderless:true);
            } else {
                if(History!=null) Icon(g,historyButton,"history",theme);
                if(AutoCopyClick!=null) SwitchButton(g,autoCopyArea,locale().Get("vrAutoCopy"),frame.AutoCopy,theme,compact:true);
                if(AutoCopyRomajiClick!=null&&frame.HasJapanese)
                    SwitchButton(g,autoRomajiArea,locale().Get("vrRomaji"),frame.AutoCopyRomaji,theme,compact:true,enabled:frame.AutoCopy);
            }
            bool showHeard=!placement.Editing&&HasListenStrip(frame);
            intTop=Card(g,showHeard?listenTopCard:topCard,0,frame,intTop,theme,out topOverflow);
            intBottom=Card(g,showHeard?listenBottomCard:bottomCard,1,frame,intBottom,theme,out bottomOverflow);
            if(!placement.Editing&&SituationClick!=null&&(!frame.Recording||frame.SituationRecording)) {
                var topArea=showHeard?listenTopCard:topCard;
                string command=locale().Get(frame.SituationRecording?"vrSituationStop":frame.SituationRecognizing?"vrSituationWorking":
                    frame.Situation.Length>0?"vrSituationEdit":"vrSituationSpeak");
                var control=SituationArea(topArea);
                Surface(g,control,frame.SituationRecording?theme.Recording:frame.Situation.Length>0?theme.Highlight:theme.Button,theme.Border,8);
                Icon(g,new Rectangle(control.X,control.Y,43,control.Height),frame.SituationRecording?"stop":"microphone",theme,
                    borderless:true,recording:frame.SituationRecording);
                Label(g,command,labelFont,frame.SituationRecording?theme.OnRecording:theme.Text,
                    Rectangle.FromLTRB(control.X+45,control.Top,control.Right-5,control.Bottom),false);
                if(frame.Situation.Length!=0||frame.SituationRecording||frame.SituationRecognizing) {
                    Icon(g,SituationCloseArea(topArea),"clear",theme,borderless:true);
                    Label(g,frame.Situation,labelFont,theme.Muted,new Rectangle(topArea.Left+502,topArea.Top+9,141,42),false);
                } else Label(g,locale().Get("vrSituationExample"),labelFont,theme.Muted,
                    new Rectangle(topArea.Left+462,topArea.Top+9,181,42),false);
            }
            if(showHeard) {
                Surface(g,listenStrip,theme.Panel,theme.Border,9);
                int labelWidth=ListenLabelWidth(frame.HeardSpeaker);
                if(frame.KeepListenPair) {
                    ListenRow(g,"editorSource",frame.HeardOriginal,360,52,labelWidth,theme,false,frame.HeardSpeaker);
                    ListenRow(g,"editorTranslation",frame.Heard.Length>0?frame.Heard:frame.ListenStatus,413,52,labelWidth,theme,frame.Heard.Length>0);
                } else if(frame.HeardOriginal.Length>0)
                    ListenRow(g,"editorSource",frame.HeardOriginal,360,104,labelWidth,theme,false,frame.HeardSpeaker);
                else if(frame.Heard.Length>0)
                    ListenRow(g,"editorTranslation",frame.Heard,360,104,labelWidth,theme,true,frame.HeardSpeaker);
                else ListenRow(g,"listenTitle",frame.ListenStatus,360,104,labelWidth,theme,false);
            }
            string action=ActionCaption(frame);
            string status=placement.Holding?Word("Grabbed · Release to place","已抓住 · 松手放下"):
                placement.Editing?(placement.DragHand==2?
                    Word("Right grip to move · Lock to save","右手侧握拖动 · 点「锁定」保存"):
                    Word("Left grip to move · Lock to save","左手侧握拖动 · 点「锁定」保存")):
                hint.Length>0?hint:!frame.Recording&&action.Length>0?action:frame.Status;
            if(placement.Editing) {
                if(!placement.Holding) Button(g,triggerDragButton,Word("Hold trigger here","按住扳机拖动"),false,theme);
            } else {
                if(frame.Recording&&!frame.ReviseRecording&&!frame.SituationRecording) {
                    Icon(g,recordButton,"stop",theme,recording:true);
                    if(hint.Length==0&&frame.Status.Length==0) status=frame.Voice;
                } else if(!frame.ReviseRecording&&!frame.SituationRecording)
                    Icon(g,recordButton,frame.ReplyTicket>=0?"send":"microphone",theme,true);
                if(frame.ListenCaption.Length!=0) SwitchButton(g,listenArea,"",frame.Listening,theme,"listen");
                if(frame.ListenDisplay.Length!=0) DrawListenMode(g,frame.ListenDisplay,theme);
                if(frame.CanChooseDirection) {
                    Button(g,DirectionArea(0),frame.TopLabel,false,theme);
                    Button(g,DirectionArea(1),frame.BottomLabel,false,theme);
                } else if(CanStartCapture(frame)) {
                    Icon(g,captureFullButton,"capture",theme);
                    Icon(g,capturePartialButton,"captureRegion",theme);
                    if(SaveCaptureCalibration!=null) {
                        bool pending=runtime!=null&&!settings().GetCaptureProfile(runtime.CaptureDevice).Completed;
                        Button(g,calibrationButton,locale().Get("vrCalibrationTitle"),pending,theme);
                    }
                }
            }
            Label(g,status,labelFont,theme.Muted,footerCaption,false);
#endif
        }
        return bitmap;
    }
    int ListenLabelWidth(string speaker) {
        return Math.Max(111,Math.Min(425,VrText.Measure(speaker,rubyFont,850).Width+8));
    }
    static int ListenTextWidth(int labelWidth) {return 810-labelWidth;}
    void ListenRow(Graphics g,string label,string value,int y,int height,int labelWidth,DesktopTheme theme,bool translated,string speaker="") {
        var labelArea=new Rectangle(30,y,labelWidth,height);
        if(speaker.Length>0) {
            Label(g,speaker,rubyFont,theme.Accent,new Rectangle(labelArea.Left,y+1,labelArea.Width,22),false);
            labelArea.Y+=23;labelArea.Height-=23;
        }
        Label(g,locale().Get(label),labelFont,theme.Muted,labelArea,false);
        var area=new Rectangle(labelArea.Right+4,y,ListenTextWidth(labelWidth),height);
        int textHeight=VrText.Measure(g,value,buttonFont,area.Width).Height;
        int overflow=Math.Max(0,textHeight-height);
        var color=translated?theme.Text:theme.Muted;
        if(overflow==0) {
            area.Y+=Math.Max(0,(area.Height-textHeight)/2);
            VrText.Draw(g,value,buttonFont,area,color,VrText.Wrapped);
            return;
        }
        var previous=g.Save();
        g.SetClip(area);
        area.Y-=Math.Min(overflow,listenScroll);
        area.Height=VrText.MaxTextHeight;
        VrText.Draw(g,value,buttonFont,area,color,VrText.Wrapped);
        g.Restore(previous);
    }
    int ListenOverflow(string value,int height,int labelWidth) {
        if(value.Length==0) return 0;
        return Math.Max(0,VrText.Measure(value,buttonFont,ListenTextWidth(labelWidth)).Height-height);
    }
    void Paint(VrOverlayFrame frame) {
        DrawFrame(frame);
        VrOverlayTexture.ReadRgba(bitmap,pixels,true);
        var pinned=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try {
            IntPtr address=pinned.AddrOfPinnedObject();
            if(!rawFallback) {
                try {
                    if(gpuTexture==null) gpuTexture=new VrOverlayTexture(runtime.GraphicsAdapter(),RenderWidth,RenderHeight);
                    gpuTexture.Update(address);
                    runtime.Texture(handle,gpuTexture);
                    return;
                } catch(COMException) {rawFallback=true;}
                catch(InvalidOperationException) {rawFallback=true;}
            }
            runtime.Texture(handle,address,RenderWidth,RenderHeight);
            if(gpuTexture!=null) {gpuTexture.Dispose();gpuTexture=null;}
        }
        finally {pinned.Free();}
    }
    int Card(Graphics g,Rectangle area,int side,VrOverlayFrame frame,int scroll,DesktopTheme theme,out int overflow) {
        bool result=side==1;
        bool send=result&&!placement.Editing&&frame.ChatboxTicket>=0;
        bool sendVoice=result&&!placement.Editing&&SendVoiceClick!=null&&frame.VoiceTicket>=0;
        bool autoVoice=result&&!placement.Editing&&AutoVoiceClick!=null&&frame.CanConfigureAutoVoice;
        bool revise=result&&!placement.Editing&&frame.ReviseTicket>=0&&ReviseClick!=null;
        bool undo=revise&&frame.CanUndo&&UndoClick!=null;
        bool read=result?frame.CanReadBottom:frame.CanReadTop,copy=result?frame.CanCopyBottom:frame.CanCopyTop;
        bool canCopyRomaji=!placement.Editing&&CopyRomajiClick!=null&&frame.CanCopyRomaji(side);
        var reading=frame.ReadingAt(side);
        var title=result?frame.BottomLabel:frame.TopLabel;
        Surface(g,area,result?theme.Result:theme.Panel,theme.Border,12);
        int edge=undo?UndoArea(area).Left:revise?ReviseArea(area).Left:send?SendArea(area).Left:
            read?ReadArea(area).Left:copy?CopyArea(area).Left:area.Right;
        var romajiArea=canCopyRomaji?RomajiArea(area,side,frame):Rectangle.Empty;
        if(canCopyRomaji) edge=Math.Min(edge,romajiArea.Left);
        if(sendVoice) edge=Math.Min(edge,VoiceArea(area).Left);
        if(autoVoice) edge=Math.Min(edge,AutoVoiceArea(area).Left);
        if(!result&&!placement.Editing&&SituationClick!=null) edge=Math.Min(edge,SituationArea(area).Left);
        Label(g,title,labelFont,theme.Muted,new Rectangle(area.Left+16,area.Top+7,edge-area.Left-24,51),false);
        if(send) Icon(g,SendArea(area),"send",theme,true);
        if(sendVoice) Icon(g,VoiceArea(area),frame.SendingVoice?"stop":"voiceSend",theme,recording:frame.SendingVoice);
        if(autoVoice) Icon(g,AutoVoiceArea(area),"voiceAuto",theme,frame.AutoVoice);
        if(revise) Icon(g,ReviseArea(area),frame.ReviseRecording?"stop":"editDraft",theme,recording:frame.ReviseRecording);
        if(undo) Icon(g,UndoArea(area),"undo",theme);
        if(read) Icon(g,ReadArea(area),"read",theme);
        if(copy) Icon(g,CopyArea(area),"copy",theme);
        if(canCopyRomaji) Icon(g,romajiArea,"romaji",theme);
        bool compactReading=reading!=null&&area.Height<160;
        int inset=compactReading?55:62;
        var content=new Rectangle(area.Left+18,area.Top+inset,area.Width-37,area.Height-inset-7);
        var font=result?resultFont:bodyFont;
        string text=result?frame.Bottom:frame.Top;
        var saved=g.Save();
        g.SetClip(content);
        int height;
        if(reading!=null) {
            var writing=compactReading?compactBodyFont:font;
            var hint=compactReading?compactRubyFont:rubyFont;
            var roman=compactReading?compactRomajiFont:romajiFont;
            height=VrText.DrawReading(g,reading,content,scroll,writing,hint,roman);
            int maximum=Math.Max(0,height-content.Height);
            if(scroll>maximum) {
                using(var fill=new SolidBrush(result?theme.Result:theme.Panel)) g.FillRectangle(fill,content);
                height=VrText.DrawReading(g,reading,content,maximum,writing,hint,roman);
            }
        } else {
            height=VrText.Measure(g,text,font,content.Width).Height;
            scroll=Math.Min(scroll,Math.Max(0,height-content.Height));
            var display=new Rectangle(content.X,content.Y-scroll,content.Width,VrText.MaxTextHeight);
            VrText.Draw(g,text,font,display,theme.Text,VrText.Wrapped);
        }
        g.Restore(saved);
        overflow=Math.Max(0,height-content.Height);
        return Math.Min(scroll,overflow);
    }
    void Button(Graphics g,Rectangle area,string title,bool primary,DesktopTheme theme) {
        Surface(g,area,primary?theme.Primary:theme.Button,theme.Border,9);
        Label(g,title,buttonFont,primary?theme.OnPrimary:theme.Text,area,true);
    }
    void DrawListenMode(Graphics g,string mode,DesktopTheme theme) {
        var area=listenModeButton;
        Surface(g,area,theme.Button,theme.Border,9);
        Icon(g,new Rectangle(area.Left+5,area.Top,41,area.Height),"listen",theme,borderless:true);
        Label(g,locale().Get("vrListenDisplayShort"),rubyFont,theme.Muted,new Rectangle(area.Left+49,area.Top+2,110,24),false);
        Label(g,mode,labelFont,theme.Text,new Rectangle(area.Left+49,area.Top+26,110,26),false);
    }
    string ActionCaption(VrOverlayFrame frame) {
        switch(hoveredAction) {
            case Edit: return placement.Editing?Word("Lock","锁定"):Word("Unlock","解锁");
            case ReturnToWrist: return Word("Return to wrist","回手腕");
            case Hide: return Word("Close","关闭");
            case Record: return frame.ReplyTicket>=0?frame.ReplyHint:frame.Voice;
            case CopyTop: case CopyBottom: return Word("Copy","复制");
            case ReadTop: case ReadBottom: return Word("Read aloud","朗读");
            case Listen: return frame.ListenCaption;
            case ChangeListenDisplay: return locale().Get("vrListenDisplay")+" · "+frame.ListenDisplay;
            case HistoryOpen: return locale().Get("vrHistoryTitle");
            case SendChatbox: return locale().Get("chatboxSendShort");
            case SendVoice: return locale().Get(frame.SendingVoice?"voiceSendStop":"voiceSendManual");
            case AutoVoiceToggle: return locale().Get(frame.AutoVoice?"voiceSendAutoOn":"voiceSendAutoOff");
            case Revise: return locale().Get("reviseShort");
            case FinishRevision: return locale().Get("reviseFinish");
            case UndoRevision: return locale().Get("reviseUndoShort");
            case CaptureFull: return locale().Get("vrCaptureFull");
            case CapturePartial: return locale().Get("vrCapturePartial");
            case CalibrationOpen: return locale().Get("vrCalibrationTitle");
            case SituationStart: return locale().Get(frame.SituationRecording?"vrSituationStop":"vrSituationExplain");
            case SituationStop: return locale().Get("situationClose");
            case RomajiTop: case RomajiBottom: return locale().Get("pronunciationCopy");
            case AutoCopyToggle: return locale().Get(frame.AutoCopy?"automaticCopyEnabled":"automaticCopyDisabled");
            case AutoRomajiToggle: return locale().Get(frame.AutoCopy?"vrAutoRomajiTip":"vrAutoRomajiDisabled");
            default: return "";
        }
    }
    static void Icon(Graphics g,Rectangle area,string icon,DesktopTheme theme,bool primary=false,bool borderless=false,bool recording=false,
        bool enabled=true) {
        if(!borderless) Surface(g,area,recording?theme.Recording:primary?theme.Primary:theme.Button,theme.Border,9);
        var saved=g.Save();
        try {
            g.TranslateTransform(area.Left+area.Width/2f,area.Top+area.Height/2f);
            g.ScaleTransform(1.65f,1.65f);
            using(var pen=new Pen(!enabled?theme.Disabled:recording?theme.OnRecording:primary?theme.OnPrimary:theme.Text,1.55f) {
                StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
            }) UiGlyph.Draw(g,pen,icon);
        } finally {g.Restore(saved);}
    }
    void SwitchButton(Graphics g,Rectangle area,string title,bool active,DesktopTheme theme,string icon=null,bool compact=false,bool enabled=true) {
        Surface(g,area,theme.Button,theme.Border,9);
        var track=new Rectangle(area.X+(compact?8:12),area.Top+(area.Height-19)/2,compact?29:34,19);
        ThemeSwitch.DrawTrack(g,track,theme,active,enabled,false,compact?11:13);
        var caption=Rectangle.FromLTRB(track.Right+(compact?5:8),area.Top,area.Right-5,area.Bottom);
        if(icon==null) Label(g,title,compact?rubyFont:buttonFont,enabled?theme.Text:theme.Disabled,caption,false);
        else Icon(g,caption,icon,theme,borderless:true);
    }
    internal static void Surface(Graphics g,Rectangle rect,Color fill,Color outline,int radius) {
        using(var shape=MotionCard.Rounded(rect,radius))
        using(var brush=new SolidBrush(fill))
        using(var pen=new Pen(outline)) {g.FillPath(brush,shape);g.DrawPath(pen,shape);}
    }
    internal static void Label(Graphics g,string text,Font font,Color color,Rectangle rect,bool center) {
        VrText.DrawCaption(g,text,font,rect,color,center);
    }
    public void Dispose() {
        if(disposed) return;
        disposed=true;Stop();timer.Dispose();bitmap.Dispose();
        labelFont.Dispose();buttonFont.Dispose();bodyFont.Dispose();resultFont.Dispose();titleFont.Dispose();rubyFont.Dispose();romajiFont.Dispose();
        compactRubyFont.Dispose();compactBodyFont.Dispose();compactRomajiFont.Dispose();
    }
}

internal static class VrText {
    internal const int Scale=2, MaxTextHeight=30000;
    internal const TextFormatFlags Wrapped=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;

    internal static Font Font(int size,FontStyle style=FontStyle.Regular) {
        return new Font("Microsoft YaHei UI",size,style,GraphicsUnit.Pixel);
    }
    internal static Graphics MeasurementGraphics() {
        var g=Graphics.FromHwnd(IntPtr.Zero);
        g.PageUnit=GraphicsUnit.Pixel;
        g.ScaleTransform(Scale,Scale);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        return g;
    }
    internal static Size Measure(string text,Font font,int width,TextFormatFlags flags=Wrapped) {
        using(var g=MeasurementGraphics()) return Measure(g,text,font,width,flags);
    }
    internal static Size Measure(Graphics g,string text,Font font,int width,TextFormatFlags flags=Wrapped) {
        if(String.IsNullOrEmpty(text)) return Size.Empty;
        using(var fallback=EmojiFont(text,font))
        using(var format=Format(flags)) return Size.Ceiling(g.MeasureString(text,fallback??font,new SizeF(width,MaxTextHeight),format));
    }
    internal static bool DrawCaption(Graphics g,string text,Font font,Rectangle bounds,Color color,bool center) {
        bool complete=PaintCaption(g,text,font,bounds,color,center);
#if VR_LAYOUT_TEST
        if(CaptionTest!=null&&!String.IsNullOrWhiteSpace(text)) CaptionTest(text,bounds,complete);
#endif
        return complete;
    }
    internal static bool CaptionFits(Graphics g,string text,Font font,Rectangle bounds) {
        if(String.IsNullOrEmpty(text))return true;
        if(FitCaption(g,text,font,bounds))return true;
        float size=Math.Max(15,font.Size*.83f);
        if(size>=font.Size)return false;
        using(var smaller=new Font(font.FontFamily,size,font.Style,GraphicsUnit.Pixel))
            return FitCaption(g,text,smaller,bounds);
    }
    static bool FitCaption(Graphics g,string text,Font font,Rectangle bounds) {
        if(bounds.Width<=0||bounds.Height<=0)return false;
        var single=Measure(g,text,font,16384,TextFormatFlags.SingleLine);
        return single.Height<=bounds.Height&&(single.Width<=bounds.Width||Measure(g,text,font,bounds.Width).Height<=bounds.Height);
    }
#if VR_LAYOUT_TEST
    internal static Action<string,Rectangle,bool> CaptionTest;
#endif
    static bool PaintCaption(Graphics g,string text,Font font,Rectangle bounds,Color color,bool center) {
        if(String.IsNullOrEmpty(text)) return true;
        if(bounds.Width<=0||bounds.Height<=0) return false;
        var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|
            (center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left);
        if(TryCaption(g,text,font,bounds,color,flags)) return true;
        float compact=Math.Max(15,font.Size*.83f);
        if(compact<font.Size) {
            using(var smaller=new Font(font.FontFamily,compact,font.Style,GraphicsUnit.Pixel))
                if(TryCaption(g,text,smaller,bounds,color,flags)) return true;
        }
        Draw(g,text,font,bounds,color,flags|TextFormatFlags.EndEllipsis|TextFormatFlags.WordBreak);
        return false;
    }
    static bool TryCaption(Graphics g,string text,Font font,Rectangle bounds,Color color,TextFormatFlags flags) {
        var single=Measure(g,text,font,16384,TextFormatFlags.SingleLine);
        if(single.Height>bounds.Height) return false;
        if(single.Width>bounds.Width) {
            var wrapped=Measure(g,text,font,bounds.Width);
            if(wrapped.Height>bounds.Height) return false;
            flags|=TextFormatFlags.WordBreak;
        }
        Draw(g,text,font,bounds,color,flags);
        return true;
    }
    static StringFormat Format(TextFormatFlags flags) {
        var format=new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags&=~StringFormatFlags.NoClip;
        if((flags&TextFormatFlags.WordBreak)==0) format.FormatFlags|=StringFormatFlags.NoWrap;
        if((flags&TextFormatFlags.VerticalCenter)!=0) format.LineAlignment=StringAlignment.Center;
        if((flags&TextFormatFlags.HorizontalCenter)!=0) format.Alignment=StringAlignment.Center;
        if((flags&TextFormatFlags.EndEllipsis)!=0) format.Trimming=StringTrimming.EllipsisCharacter;
        return format;
    }
    internal static void Draw(Graphics g,string text,Font font,Rectangle area,Color color,TextFormatFlags flags) {
        if(String.IsNullOrEmpty(text)||area.Width<=0||area.Height<=0) return;
        using(var fallback=EmojiFont(text,font))
        using(var format=Format(flags))
        using(var ink=new SolidBrush(color)) g.DrawString(text,fallback??font,ink,area,format);
    }
    static Font EmojiFont(string text,Font font) {
        for(int i=0;i<text.Length;i++) {
            if(text[i]=='\uFE0F') return new Font("Segoe UI Emoji",font.Size,FontStyle.Regular,GraphicsUnit.Pixel);
            if(i+1<text.Length&&Char.IsSurrogatePair(text,i)) {
                int code=Char.ConvertToUtf32(text,i++);
                if(code>=0x1f000&&code<=0x1faff) return new Font("Segoe UI Emoji",font.Size,FontStyle.Regular,GraphicsUnit.Pixel);
            }
        }
        return null;
    }
    internal static int DrawReading(Graphics g,TextReading reading,Rectangle area,int scroll,Font body,Font ruby,Font romaji) {
        int height;
        ReadingLayout.Draw(g,reading,area,scroll,body,ruby,romaji,0,out height,true);
        return height;
    }
}
}
