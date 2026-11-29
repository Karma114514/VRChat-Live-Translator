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
    readonly bool[] triggerReleased=new bool[2];
    uint cursor,device;
    Point first;
    Rectangle box;
    long lostFocus=-1;
    internal readonly long OpenedAt;
    internal bool IsDragging {get {return holding;}}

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
    internal void SetScale(Size scale) {
        int w=(Width-32)*scale.Width/100,h=(height-32)*scale.Height/100;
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
    internal VrProjectedCrop Selection() {
        var area=SelectionArea;
        var meters=new RectangleF((area.X-Width*.5f)*metersPerPixel,(area.Y-height*.5f)*metersPerPixel,
            area.Width*metersPerPixel,area.Height*metersPerPixel);
        var pose=anchoredPlane.HasValue?runtime.CaptureHead().Inverse()*anchoredPlane.Value:VrCaptureGeometry.Front;
        return new VrProjectedCrop(Eye,pose,meters,MirrorSize,
            full?profile.FullX:profile.LocalX,full?profile.FullY:profile.LocalY);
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
    internal VrGuideAction Poll(long now,bool allowBegin) {
        VrEvent item;
        for(int i=0;i<48&&runtime.Poll(handle,out item);i++) {
            if(item.Type==304&&holding&&lostFocus<0) lostFocus=now;
            if(item.Type==300&&holding&&SamePointer(item)) lostFocus=-1;
            var outcome=Input(item);
            if(outcome!=VrGuideAction.None) return outcome;
        }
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
    bool visible;
    internal void SetVisible(bool show) {
        if(visible==show) return;
        if(show) runtime.Show(handle);
        else runtime.Hide(handle);
        visible=show;
    }
    internal void Show() {
        Paint();
        SetInteractive(!full&&!calibrationPreview);
        SetVisible(true);
    }
    internal void SetInteractive(bool ready) {
        if(interactive==ready) return;
        runtime.Interactive(handle,ready);
        interactive=ready;
    }
    internal void Paint() {
        if(!dirty) return;
        using(var g=Graphics.FromImage(canvas)) {
            g.Clear(Color.Transparent);
            g.PageUnit=GraphicsUnit.Pixel;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Rectangle outline=calibrationPreview?SelectionArea:full||!holding||box.IsEmpty?workArea:box;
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
        var pixels=canvas.LockBits(new Rectangle(0,0,Width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {Marshal.Copy(pixels.Scan0,rgba,0,rgba.Length);}
        finally {canvas.UnlockBits(pixels);}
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
