using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VrLanguage {
internal enum VrGuideAction { None, Capture, Cancel }

internal sealed class VrCaptureGuide : IDisposable {
    const int Width=VrCaptureGeometry.GuideWidth;
    readonly ulong handle;
    readonly VrRuntime runtime;
    readonly Bitmap canvas;
    readonly byte[] rgba;
    readonly VrMousePosition pointer=new VrMousePosition();
    Rectangle workArea;
    readonly int height;
    readonly bool full;
    readonly VrCaptureProfile profile;
    readonly bool calibrationPreview;
    readonly float metersPerPixel;
    VrTransform? anchoredPlane;
    internal readonly VrCaptureGeometry Eye;
    internal readonly Size MirrorSize;
    VrOverlayTexture upload;
    bool dirty=true,raw,holding,interactive,sawPhysicalHold,directDrag;
    bool twoHanded,gripsReleased,leftGrip,rightGrip;
    readonly bool[] triggerReleased=new bool[2];
    uint cursor,device;
    Point first;
    Rectangle box;
    long lostFocus=-1;
    internal readonly long OpenedAt;
    internal bool IsDragging {get {return holding;}}
    internal bool TwoHanded {get {return twoHanded;}}
    internal void ToggleHands() {
        if(full||holding) return;
        twoHanded=!twoHanded;gripsReleased=leftGrip=rightGrip=false;
        runtime.ReleaseGripAction();
        SetInteractive(!twoHanded);
    }

    internal VrCaptureGuide(VrRuntime runtime,bool full,VrCaptureProfile profile,long now,bool calibrationPreview=false) {
        this.runtime=runtime;this.full=full;this.profile=profile;this.calibrationPreview=calibrationPreview;OpenedAt=now;
        MirrorSize=runtime.PrepareMirror();
        Eye=runtime.CaptureGeometry(0);
        var right=runtime.CaptureGeometry(1);
        var common=VrCaptureGeometry.CommonFrame(Eye,right,!full);
        DefaultScale=VrCaptureGeometry.DefaultFullScale(Eye,right);
        metersPerPixel=common.Width/(Width-32);
        height=Math.Max(64,(int)Math.Round(common.Height/metersPerPixel)+32);
        if(height>4096) throw new InvalidOperationException("Unsupported guide aspect ratio.");
        canvas=new Bitmap(Width,height,PixelFormat.Format32bppArgb);
        rgba=new byte[Width*height*4];
        SetScale(full?profile.Scale(DefaultScale):new Size(100,100));
        try {
            handle=runtime.CreatePanel(Width,(uint)height,"karma114514.vrctranslate.snip",Width*metersPerPixel);
            runtime.Position(handle,VrCaptureGeometry.Front,0);
            if(full||calibrationPreview) runtime.PointerInput(handle,false);
        } catch {Dispose();throw;}
    }
    internal readonly Size DefaultScale;
    internal Size CurrentScale {get{return new Size((int)Math.Round(100.0*workArea.Width/(Width-32)),(int)Math.Round(100.0*workArea.Height/(height-32)));}}
    internal void SetScale(Size scale) {
        var extent=VrCaptureGeometry.GuideExtent(new Size(Width-32,height-32),scale,full&&(profile.Width==0||profile.Height==0));
        int w=extent.Width,h=extent.Height;
        workArea=new Rectangle((Width-w)/2,(height-h)/2,w,h);
        dirty=true;
    }
    internal bool Full {get{return full;}}
    internal bool HasSelection {get {return box.Width>=12&&box.Height>=12;}}
    Rectangle SelectionArea {
        get {
            if(full) return workArea;
            if(!calibrationPreview) return box;
            int w=workArea.Width*42/100,h=workArea.Height*28/100;
            return new Rectangle((Width-w)/2,(height-h)/2,w,h);
        }
    }
    internal bool NeedsShutterPose {get{return anchoredPlane.HasValue;}}
    internal VrProjectedCrop Selection(VrTransform? shutter=null) {
        VrCapturePlacement placement;
        return Selection(shutter,out placement);
    }
    internal VrProjectedCrop Selection(VrTransform? shutter,out VrCapturePlacement placement) {
        var area=SelectionArea;
        var meters=new RectangleF((area.X-Width*.5f)*metersPerPixel,(area.Y-height*.5f)*metersPerPixel,
            area.Width*metersPerPixel,area.Height*metersPerPixel);
        if(!shutter.HasValue&&anchoredPlane.HasValue) shutter=runtime.CaptureHead();
        var pose=anchoredPlane.HasValue?shutter.Value.Inverse()*anchoredPlane.Value:VrCaptureGeometry.Front;
        var crop=new VrProjectedCrop(Eye,pose,meters,MirrorSize,
            full?profile.FullX:profile.LocalX,full?profile.FullY:profile.LocalY);
        placement=default(VrCapturePlacement);
        if(shutter.HasValue) {
            if(full) {
                // Full-frame calibration can move the edge of the captured view. Display that adjusted frame.
                try {placement=VrCapturePlacement.Full(shutter.Value,Eye.FrontBounds(crop.Pixels,MirrorSize));}
                catch(InvalidOperationException) {} // Still return a readable wrist result if the eye cannot be reprojected.
            } else {
                placement=new VrCapturePlacement(anchoredPlane??(shutter.Value*VrCaptureGeometry.Front),meters);
            }
        }
        return crop;
    }
    void Recenter() {
        anchoredPlane=null;runtime.Position(handle,VrCaptureGeometry.Front,0);
    }
    internal VrGuideAction Input(VrEvent item) {
        if(item.Type==534) return VrGuideAction.Cancel;
        if(item.Type==304) {
            if(!holding) pointer.Clear();
            return VrGuideAction.None;
        }
        if(item.Age>.6f||item.Type<300||item.Type>302) return VrGuideAction.None;
        Point at;
        if(!pointer.Read(item,Width,height,item.Type==300,out at)) return VrGuideAction.None;
        if(item.Type==300) {
            if(holding&&!directDrag&&SamePointer(item)) {
                var next=VrCaptureGeometry.Normalize(first,at,workArea);
                if(next!=box) {box=next;dirty=true;}
            }
            return VrGuideAction.None;
        }
        if(item.Button!=1) return VrGuideAction.None;
        if(item.Type==301) {
            if(holding||!workArea.Contains(at)) return VrGuideAction.None;
            BeginDrag(at,item.Device,item.Cursor,false);
            return VrGuideAction.None;
        }
        if(!holding||directDrag||!SamePointer(item)) return VrGuideAction.None;
        box=VrCaptureGeometry.Normalize(first,at,workArea);
        return FinishDrag();
    }
    void BeginDrag(Point at,uint source,uint cursorId,bool direct) {
        VrTransform head;
        if(!runtime.Pose(0,out head)) return;
        anchoredPlane=head*VrCaptureGeometry.Front;
        runtime.Position(handle,anchoredPlane.Value,VrRuntime.NoDevice);
        cursor=cursorId;device=source;first=at;holding=true;box=Rectangle.Empty;
        directDrag=direct;sawPhysicalHold=direct;lostFocus=-1;dirty=true;
    }
    bool DirectPoint(uint source,int hand,out Point at) {
        at=Point.Empty;
        VrTransform controller,head;
        if(!runtime.Pose(source,out controller)||!runtime.Pose(0,out head)) return false;
        VrTransform tip,grip;
        runtime.ControllerTransforms(source,hand,out tip,out grip);
        var plane=anchoredPlane??(head*VrCaptureGeometry.Front);
        var ray=plane.Inverse()*controller*tip;
        if(ray.ZZ<.05f||ray.Z<=0) return false;
        float distance=ray.Z/ray.ZZ;
        at=new Point((int)Math.Round(Width*.5f+(ray.X-ray.XZ*distance)/metersPerPixel),
            (int)Math.Round(height*.5f-(ray.Y-ray.YZ*distance)/metersPerPixel));
        return true;
    }
    VrGuideAction FinishDrag() {
        holding=false;dirty=true;
        if(HasSelection) return VrGuideAction.Capture;
        box=Rectangle.Empty;Recenter();
        return VrGuideAction.None;
    }
    bool SamePointer(VrEvent item) {
        return item.Cursor==cursor&&(item.Device==device||item.Device==VrRuntime.NoDevice||device==VrRuntime.NoDevice);
    }
    internal static bool AcceptPress(VrEvent item,bool allowBegin,long elapsed) {
        return item.Type!=301||allowBegin&&item.Age>=0&&item.Age*1000<=elapsed+5;
    }
    internal VrGuideAction Poll(long now,bool allowBegin) {
        VrEvent item;
        for(int i=0;i<48&&runtime.Poll(handle,out item);i++) {
            if(item.Type==304&&holding&&lostFocus<0) lostFocus=now;
            if(item.Type==300&&holding&&SamePointer(item)) lostFocus=-1;
            // A queued wrist press must not pin a new guide to the pose used to open it.
            if(!AcceptPress(item,allowBegin,now-OpenedAt))continue;
            var outcome=twoHanded?(item.Type==534?VrGuideAction.Cancel:VrGuideAction.None):Input(item);
            if(outcome!=VrGuideAction.None) return outcome;
        }
        if(twoHanded) return PollTwoHands(allowBegin);
        // A transparent overlay need not receive mouse events on every driver. Use the same
        // plane for a physical pointer only when SteamVR hasn't already begun a mouse drag.
        for(int hand=1;hand<=2;hand++) {
            uint source=runtime.Device(hand);bool down;
            if(source==VrRuntime.NoDevice||!runtime.TryReadCaptureTrigger(source,out down)) {
                triggerReleased[hand-1]=false;continue;
            }
            bool rising=down&&triggerReleased[hand-1];
            triggerReleased[hand-1]=!down;
            Point at;
            if(holding&&directDrag&&source==device) {
                if(DirectPoint(source,hand,out at)) {
                    var next=VrCaptureGeometry.Normalize(first,at,workArea);
                    if(next!=box) {box=next;dirty=true;}
                }
                if(!down) return FinishDrag();
            } else if(!holding&&allowBegin&&rising&&DirectPoint(source,hand,out at)&&workArea.Contains(at))
                BeginDrag(at,source,0,true);
        }
        // SteamVR can route the release away from the overlay after the laser leaves its bounds.
        bool trigger;
        if(holding) {
            bool readable=runtime.TryReadCaptureTrigger(device,out trigger);
            if(readable&&trigger) sawPhysicalHold=true;
            else if(readable&&sawPhysicalHold) return FinishDrag();
            else if(lostFocus>=0&&now-lostFocus>=1250) {
                holding=false;box=Rectangle.Empty;lostFocus=-1;dirty=true;Recenter();
            }
        }
        return VrGuideAction.None;
    }
    VrGuideAction PollTwoHands(bool allowBegin) {
        var left=runtime.Device(1);var right=runtime.Device(2);
        float squeeze;
        bool a,b;
        if(left==VrRuntime.NoDevice||right==VrRuntime.NoDevice||
            !runtime.ReadGrip(left,1,leftGrip,true,false,out a,out squeeze)||
            !runtime.ReadGrip(right,2,rightGrip,true,false,out b,out squeeze)) {
            if(holding) ResetTwoHandDrag();
            gripsReleased=false;
            return VrGuideAction.None;
        }
        leftGrip=a;rightGrip=b;
        if(!a&&!b) gripsReleased=true;
        if(holding&&(!a||!b)) {
            gripsReleased=!a&&!b;
            if(a&&!b&&HasSelection) return FinishDrag();
            ResetTwoHandDrag();
            return VrGuideAction.None;
        }
        if(!gripsReleased||!a||!b||(!holding&&!allowBegin)) return VrGuideAction.None;
        VrTransform head,l,r;
        if(!runtime.Pose(0,out head)||!runtime.Pose(left,out l)||!runtime.Pose(right,out r)) {
            if(holding) ResetTwoHandDrag();
            return VrGuideAction.None;
        }
        var plane=anchoredPlane??(head*VrCaptureGeometry.Front);
        var inverse=plane.Inverse();
        var headLocal=inverse*head;
        Point first,last;
        if(!HandPoint(headLocal,inverse*l,out first)||!HandPoint(headLocal,inverse*r,out last)) return VrGuideAction.None;
        var next=VrCaptureGeometry.Normalize(first,last,workArea);
        if(!holding) {
            if(next.Width<28||next.Height<28) return VrGuideAction.None;
            anchoredPlane=plane;runtime.Position(handle,plane,VrRuntime.NoDevice);holding=true;
        }
        if(next!=box) {box=next;dirty=true;}
        return VrGuideAction.None;
    }
    bool HandPoint(VrTransform head,VrTransform hand,out Point point) {
        point=Point.Empty;
        if(head.Z-hand.Z<.14f) return false;
        float scale=head.Z/(head.Z-hand.Z);
        point=new Point((int)Math.Round(Width*.5f+(head.X+(hand.X-head.X)*scale)/metersPerPixel),
            (int)Math.Round(height*.5f-(head.Y+(hand.Y-head.Y)*scale)/metersPerPixel));
        return true;
    }
    void ResetTwoHandDrag() {
        box=Rectangle.Empty;holding=false;dirty=true;Recenter();
    }
    bool visible;
    internal void SetVisible(bool show) {
        if(visible==show) return;
        if(show) runtime.Show(handle);
        else runtime.Hide(handle);
        visible=show;
    }
    internal void Show() {
        if(calibrationPreview) UpdateCalibrationFrame();
        else runtime.SetPanelAlpha(handle,VrCaptionProfile.Clamp(profile.GuideOpacity<=0?100:profile.GuideOpacity,20,100)/100f);
        Paint();
        SetInteractive(!full&&!calibrationPreview);
        SetVisible(true);
    }
    internal void UpdateCalibrationFrame() {
        runtime.SetPanelAlpha(handle,VrCaptionProfile.Clamp(profile.GuideOpacity<=0?100:profile.GuideOpacity,20,100)/100f);
        dirty=true;
        Paint();
    }
    internal void SetInteractive(bool ready) {
        if(interactive==ready) return;
        runtime.Interactive(handle,ready);
        interactive=ready;
    }
    Rectangle lastOutline;
    // Only the previous and new outlines change. Draw directly in the upload buffer.
    static void Border(byte[] pixels,int stride,Rectangle rect,int thickness,byte color,byte alpha) {
        for(int y=rect.Top;y<rect.Bottom;y++) {
            int start=(y*stride+rect.Left)*4;
            int end=start+rect.Width*4;
            bool middle=rect.Width>2*thickness&&y>=rect.Top+thickness&&y<rect.Bottom-thickness;
            for(int i=start;i<end;i+=4) {
                if(middle&&i==start+thickness*4)i=end-thickness*4;
                pixels[i]=pixels[i+1]=pixels[i+2]=color;pixels[i+3]=alpha;
            }
        }
    }
    internal static void DragPixels(byte[] pixels,int stride,Rectangle previous,Rectangle next) {
        if(previous.IsEmpty)Array.Clear(pixels,0,pixels.Length);
        else Border(pixels,stride,previous,5,0,0);
        Border(pixels,stride,next,5,0,174);
        Border(pixels,stride,Rectangle.Inflate(next,-2,-2),2,255,225);
    }
    internal void Paint() {
        if(!dirty) return;
        if(holding&&!calibrationPreview&&!box.IsEmpty) {
            var next=Rectangle.Inflate(box,9,9);
            DragPixels(rgba,Width,lastOutline,next);
            lastOutline=next;
        } else {
            lastOutline=Rectangle.Empty;
            using(var g=Graphics.FromImage(canvas)) {
                g.Clear(Color.Transparent);
                g.PageUnit=GraphicsUnit.Pixel;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                Rectangle outline=calibrationPreview?SelectionArea:full||!holding||box.IsEmpty?workArea:box;
                if(calibrationPreview) {
                    try {
                        var area=Eye.FrontBounds(Selection().Pixels,MirrorSize);
                        outline=Rectangle.Round(new RectangleF(Width*.5f+area.X/metersPerPixel,height*.5f-area.Bottom/metersPerPixel,
                            area.Width/metersPerPixel,area.Height/metersPerPixel));
                    } catch(InvalidOperationException) {}
                }
                if(outline.Width>0&&outline.Height>0) {
                    outline.Inflate(6,6);
                    using(var shadow=new Pen(Color.FromArgb(174,Color.Black),5))
                    using(var marker=new Pen(Color.FromArgb(225,Color.White),2)) {
                        foreach(var pen in new[]{shadow,marker}) {
                            if(holding) g.DrawRectangle(pen,outline);
                            else foreach(int x in new[]{outline.Left,outline.Right})
                                foreach(int y in new[]{outline.Top,outline.Bottom})
                                    g.DrawLines(pen,new[]{new Point(x+(x==outline.Left?22:-22),y),
                                        new Point(x,y),new Point(x,y+(y==outline.Top?22:-22))});
                        }
                    }
                }
            }
            VrOverlayTexture.ReadRgba(canvas,rgba);
        }
        var data=GCHandle.Alloc(rgba,GCHandleType.Pinned);
        try {
            IntPtr address=data.AddrOfPinnedObject();
            if(!raw) {
                try {
                    if(upload==null) upload=new VrOverlayTexture(runtime.GraphicsAdapter(),Width,(uint)height);
                    upload.Update(address);runtime.Texture(handle,upload);
                } catch(ExternalException) {raw=true;}
                catch(InvalidOperationException) {raw=true;}
            }
            if(raw) {
                runtime.Texture(handle,address,Width,(uint)height);
                if(upload!=null) {upload.Dispose();upload=null;}
            }
            dirty=false;
        } finally {data.Free();}
    }
    public void Dispose() {
        if(twoHanded) runtime.ReleaseGripAction();
        if(handle!=0) {
            try {runtime.Interactive(handle,false);runtime.Hide(handle);}
            catch(InvalidOperationException) {}
            finally {runtime.DestroyPanel(handle);}
        }
        if(upload!=null) upload.Dispose();

        canvas.Dispose();
    }
}
}
