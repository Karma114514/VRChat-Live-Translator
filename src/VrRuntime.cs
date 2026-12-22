using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace VrLanguage {
[StructLayout(LayoutKind.Sequential)]
public struct VrTransform {
    public float XX,XY,XZ,X,YX,YY,YZ,Y,ZX,ZY,ZZ,Z;
    public static VrTransform At(float x,float y,float z) {
        return new VrTransform {XX=1,YY=1,ZZ=1,X=x,Y=y,Z=z};
    }
    public static VrTransform operator *(VrTransform a,VrTransform b) {
        return new VrTransform {
            XX=a.XX*b.XX+a.XY*b.YX+a.XZ*b.ZX,XY=a.XX*b.XY+a.XY*b.YY+a.XZ*b.ZY,XZ=a.XX*b.XZ+a.XY*b.YZ+a.XZ*b.ZZ,
            YX=a.YX*b.XX+a.YY*b.YX+a.YZ*b.ZX,YY=a.YX*b.XY+a.YY*b.YY+a.YZ*b.ZY,YZ=a.YX*b.XZ+a.YY*b.YZ+a.YZ*b.ZZ,
            ZX=a.ZX*b.XX+a.ZY*b.YX+a.ZZ*b.ZX,ZY=a.ZX*b.XY+a.ZY*b.YY+a.ZZ*b.ZY,ZZ=a.ZX*b.XZ+a.ZY*b.YZ+a.ZZ*b.ZZ,
            X=a.XX*b.X+a.XY*b.Y+a.XZ*b.Z+a.X,Y=a.YX*b.X+a.YY*b.Y+a.YZ*b.Z+a.Y,Z=a.ZX*b.X+a.ZY*b.Y+a.ZZ*b.Z+a.Z
        };
    }
    public VrTransform Inverse() {
        return new VrTransform {
            XX=XX,XY=YX,XZ=ZX,YX=XY,YY=YY,YZ=ZY,ZX=XZ,ZY=YZ,ZZ=ZZ,
            X=-(XX*X+YX*Y+ZX*Z),Y=-(XY*X+YY*Y+ZY*Z),Z=-(XZ*X+YZ*Y+ZZ*Z)
        };
    }
    static bool Unit(float a,float b,float c) { return Math.Abs(a*a+b*b+c*c-1)<0.04; }
    public bool IsValid() {
        return Math.Abs(X)<100&&Math.Abs(Y)<100&&Math.Abs(Z)<100&&
            Unit(XX,XY,XZ)&&Unit(YX,YY,YZ)&&Unit(ZX,ZY,ZZ)&&
            Math.Abs(XX*YX+XY*YY+XZ*YZ)<0.04&&
            Math.Abs(XX*(YY*ZZ-YZ*ZY)-XY*(YX*ZZ-YZ*ZX)+XZ*(YX*ZY-YY*ZX)-1)<0.06;
    }
}

[StructLayout(LayoutKind.Sequential,Size=80)]
internal struct VrPose {
    public VrTransform Transform;
    public float Vx,Vy,Vz,Ax,Ay,Az;
    public int Tracking;
    public byte Valid,Connected;
    public bool Ready { get { return Valid!=0&&Connected!=0&&Transform.IsValid(); } }
}

// VREvent_Data_t is an 8-byte-aligned union on Windows x64.
[StructLayout(LayoutKind.Explicit,Size=64)]
internal struct VrEvent {
    [FieldOffset(0)] public uint Type;
    [FieldOffset(4)] public uint Device;
    [FieldOffset(8)] public float Age;
    [FieldOffset(16)] public float X;
    [FieldOffset(20)] public float Y;
    [FieldOffset(24)] public uint Button;
    [FieldOffset(28)] public uint Cursor;
}

internal sealed class VrRuntimeException : InvalidOperationException {
    internal readonly int ErrorCode;
    internal VrRuntimeException(string message,int errorCode) : base(message) {ErrorCode=errorCode;}
}

internal sealed class VrRuntime : IDisposable {
    public const uint NoDevice=UInt32.MaxValue;
    public const string OvrApp="steam.overlay.1009850";
    public const string TouchBindingKey="oculus_touch_250820_CurrentURL_steamvrinput";
    const int Standing=1;
    IntPtr library,system,overlay,settings,models,input;
    VrMirrorTexture mirror;
    bool initialized;
    ulong gripSet,gripAction,gripClickAction,handPoseAction,captureSet,captureStick,captureStickPosition;
    readonly ulong[] workspaceActions=new ulong[11];
    public string GripDetail {get;private set;}
    readonly ulong[] handSources=new ulong[2];
    readonly VrActionSet[] activeGripSet=new VrActionSet[1];
    bool gripSetActive,captureSetActive,monitorLocomotion;
    public string GripSource {get;private set;}
    readonly Dictionary<string,Delegate> functions=new Dictionary<string,Delegate>();
    readonly VrPose[] poses=new VrPose[64];
    readonly Dictionary<uint,ControllerParts> parts=new Dictionary<uint,ControllerParts>();
    readonly int serverPid;
    public int ServerPid {get {return serverPid;}}
    // Pin the process identity across PID reuse. A synchronization-only handle
    // avoids enumerating every process on the UI thread four times per second.
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeWaitHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(SafeWaitHandle handle,uint milliseconds);
    SafeWaitHandle serverExit;
    internal static SafeWaitHandle WatchServer(int pid) {
        var process=OpenProcess(0x00100000,false,pid); // SYNCHRONIZE
        if(!process.IsInvalid)return process;
        process.Dispose();
        return null;
    }
    public bool SameServer {
        get {
            if(serverPid==0)return false;
            if(serverExit!=null) {
                uint state=WaitForSingleObject(serverExit,0);
                if(state==258)return true; // WAIT_TIMEOUT: still running
                if(state==0)return false;
            }
            return serverPid==FindServer();
        }
    }
    internal static int FindServer() {
        var processes=Process.GetProcessesByName("vrserver");
        try {return processes.Length==1?processes[0].Id:0;}
        finally {foreach(var process in processes) process.Dispose();}
    }
    public string RuntimeFolder {get;private set;}
    public static bool Running(string name) {
        var processes=Process.GetProcessesByName(name);
        try { return processes.Length>0; }
        finally {foreach(var process in processes) process.Dispose();}
    }

    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Init(ref int error,int type);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Shutdown();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Interface(string version,ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Create(string key,string title,out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OverlayOp(ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OverlayFloat(ulong handle,float value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OverlayInt(ulong handle,int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OverlayScale(ulong handle,ref VrScale scale);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OverlayFlag(ulong handle,uint flag,[MarshalAs(UnmanagedType.I1)] bool enabled);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Absolute(ulong handle,int space,ref VrTransform transform);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Relative(ulong handle,uint device,ref VrTransform transform);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PixelData(ulong handle,IntPtr pixels,uint width,uint height,uint depth);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void AdapterIndex(out int adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SubmitTexture(ulong handle,ref TextureDescriptor texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void EyeProjection(int eye,out float left,out float right,out float top,out float bottom);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate VrTransform EyeTransform(int eye);
    [StructLayout(LayoutKind.Sequential)] struct AreaMesh {public IntPtr Vertices;public uint Count;}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate AreaMesh HiddenAreaMesh(int eye,int kind);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MirrorView(int eye,IntPtr device,out IntPtr view);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ReleaseMirrorView(IntPtr view);
    [StructLayout(LayoutKind.Sequential)]
    struct TextureDescriptor {public IntPtr Handle;public int Api,ColorSpace;}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int InputSource(string path,out ulong source);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ActionManifest([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int ActivateHand([In] VrActionSet[] sets,uint size,uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int AnalogAction(ulong action,out AnalogState data,uint size,ulong source);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int DigitalAction(ulong action,out DigitalState data,uint size,ulong source);
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct DigitalState {
        [FieldOffset(0)] public byte Active;
        [FieldOffset(16)] public byte State;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int PoseAction(ulong action,int space,float predicted,out ActionPose data,uint size,ulong source);
    [StructLayout(LayoutKind.Explicit,Size=32)]
    struct VrActionSet {
        [FieldOffset(0)] public ulong Set;
        [FieldOffset(8)] public ulong Source;
        [FieldOffset(28)] public int Priority;
    }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct AnalogState {
        [FieldOffset(0)] public byte Active;
        [FieldOffset(16)] public float Value;
        [FieldOffset(20)] public float Y;
    }
    [StructLayout(LayoutKind.Explicit,Size=96)]
    struct ActionPose {
        [FieldOffset(0)] public byte Active;
        [FieldOffset(16)] public VrPose Pose;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool ComponentState(string model,string component,ulong source,ref byte mode,out PartState result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)] delegate bool Event(ulong handle,out VrEvent item,uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)] delegate bool SystemEvent(out VrEvent item,uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void AcknowledgeQuit();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)] delegate bool Visible();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetPoses(int origin,float predict,[Out] VrPose[] poses,uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint GetHand(int hand);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool GetControllerState(uint device,out ControllerState state,uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool ControllerWithPose(int space,uint device,out ControllerState state,uint size,out VrPose pose);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint GetDeviceString(uint device,int property,StringBuilder text,uint size,ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDeviceInt(uint device,int property,out int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetString(string section,string key,StringBuilder text,uint size,ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)] delegate bool GetBool(string section,string key,ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetString(string section,string key,[MarshalAs(UnmanagedType.LPUTF8Str)] string value,ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Remove(string section,string key,ref int error);

    public VrRuntime(bool withOverlay,int quittingServer=0) {
        serverPid=FindServer();
        if(serverPid==0) throw new InvalidOperationException("SteamVR is not running.");
        if(serverPid==quittingServer) throw new InvalidOperationException("SteamVR is shutting down.");
        var paths=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"openvr","openvrpaths.vrpath");
        var data=Json.Read<Dictionary<string,object>>(File.ReadAllText(paths));
        var roots=Json.Read<string[]>(Json.Write(data["runtime"]));
        foreach(var root in roots) {
            if(!Path.IsPathRooted(root)||root.StartsWith(@"\\",StringComparison.Ordinal)) continue;
            string dll=Path.Combine(root,"bin","win64","openvr_api.dll");
            if(!File.Exists(dll)) continue;
            library=LoadLibraryEx(dll,IntPtr.Zero,0x1100);
            if(library!=IntPtr.Zero) {RuntimeFolder=root;break;}
        }
        if(library==IntPtr.Zero) throw new InvalidOperationException("SteamVR's OpenVR runtime was not found.");
        try {
            int error=0;
            Export<Init>("VR_InitInternal")(ref error,withOverlay?2:3);
            if(error!=0) throw new VrRuntimeException("SteamVR connection failed ("+error+").",error);
            initialized=true;
            system=Table("IVRSystem_023",true);
            settings=Table("IVRSettings_003",true);
            if(withOverlay) {
                serverExit=WatchServer(serverPid);
                overlay=Table("IVROverlay_028",true);
                models=Table("IVRRenderModels_006",false);
                input=Table("IVRInput_010",false);
                InitializeGripAction();
            }
        } catch {Dispose();throw;}
    }
    void InitializeGripAction() {
        GripDetail="no input interface";
        if(input==IntPtr.Zero) return;
        string manifest;
        try {manifest=BundledActionManifest();}
        catch(IOException) {GripDetail="binding files unavailable";return;}
        catch(UnauthorizedAccessException) {GripDetail="binding files unavailable";return;}
        int status=Slot<ActionManifest>(input,0)(manifest);
        GripDetail="manifest="+status;
        if(status!=0) return;
        if(Slot<InputSource>(input,1)("/actions/placement",out gripSet)!=0||
            Slot<InputSource>(input,3)("/user/hand/left",out handSources[0])!=0||
            Slot<InputSource>(input,3)("/user/hand/right",out handSources[1])!=0) {gripSet=0;return;}
        Slot<InputSource>(input,2)("/actions/placement/in/grip",out gripAction);
        Slot<InputSource>(input,2)("/actions/placement/in/grip_click",out gripClickAction);
        Slot<InputSource>(input,2)("/actions/placement/in/hand_pose",out handPoseAction);
        Slot<InputSource>(input,1)("/actions/capture",out captureSet);
        Slot<InputSource>(input,2)("/actions/capture/in/stick",out captureStick);
        Slot<InputSource>(input,2)("/actions/capture/in/stick_position",out captureStickPosition);
        string[] names={"stick_touch","face_first","face_first_touch","face_second","face_second_touch",
            "trigger_pull","trigger_click","trigger_touch","grip_pull","grip_button","thumbrest"};
        for(int i=0;i<names.Length;i++) Slot<InputSource>(input,2)("/actions/capture/in/"+names[i],out workspaceActions[i]);
    }
    static string BundledActionManifest() {
        var assembly=typeof(VrRuntime).Assembly;
        var names=new[]{"actions.json","touch-grip.json","vd-touch.json"};
        var data=new byte[names.Length][];
        for(int i=0;i<2;i++) using(var source=assembly.GetManifestResourceStream("VRCTranslate.VrInput."+names[i]))
        using(var bytes=new MemoryStream()) {
            if(source==null) throw new IOException("Missing SteamVR input resource.");
            source.CopyTo(bytes);data[i]=bytes.ToArray();
        }
        data[2]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data[1]).Replace("oculus_touch","vd_hand_controller"));
        string key;
        using(var sha=SHA256.Create()) {
            sha.TransformBlock(data[0],0,data[0].Length,data[0],0);
            sha.TransformBlock(data[1],0,data[1].Length,data[1],0);
            sha.TransformFinalBlock(data[2],0,data[2].Length);
            key=BitConverter.ToString(sha.Hash,0,12).Replace("-","");
        }
        var folder=Path.Combine(Settings.Folder,"vr-input",key);
        Directory.CreateDirectory(folder);
        for(int i=0;i<names.Length;i++) {
            var path=Path.Combine(folder,names[i]);
            if(File.Exists(path)&&SameBytes(File.ReadAllBytes(path),data[i])) continue;
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllBytes(temp,data[i]);
                if(File.Exists(path)) File.Replace(temp,path,null);else File.Move(temp,path);
            } finally {if(File.Exists(temp)) File.Delete(temp);}
        }
        return Path.Combine(folder,names[0]);
    }
    static bool SameBytes(byte[] a,byte[] b) {
        if(a.Length!=b.Length) return false;
        for(int i=0;i<a.Length;i++) if(a[i]!=b[i]) return false;
        return true;
    }
    T Export<T>(string name) where T:class {
        return Marshal.GetDelegateForFunctionPointer(GetProcAddress(library,name),typeof(T)) as T;
    }
    IntPtr Table(string version,bool required) {
        int error=0;
        var result=Export<Interface>("VR_GetGenericInterface")("FnTable:"+version,ref error);
        if(required&&(error!=0||result==IntPtr.Zero)) throw new InvalidOperationException("SteamVR does not expose "+version+".");
        return result;
    }
    // Slots match Valve's OpenVR SDK v2.12.14 openvr_capi.h and are only used on these exact interface versions.
    T Slot<T>(IntPtr table,int position) where T:class {
        string key=table.ToInt64()+":"+position;
        Delegate method;
        if(!functions.TryGetValue(key,out method)) {
            method=Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table,position*IntPtr.Size),typeof(T));
            functions.Add(key,method);
        }
        return method as T;
    }
    static void Check(int error) {
        if(error!=0) throw new VrRuntimeException("SteamVR overlay error "+error+".",error);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct VrScale {public float X,Y;}
    [StructLayout(LayoutKind.Sequential)]
    struct PartState {public VrTransform Render,Local;public uint Flags;}
    sealed class ControllerParts {
        public VrTransform Tip=VrTransform.At(0,0,0);
        public VrTransform Grip=VrTransform.At(0,0,.097f);
        public int Hand;
        public bool Touch;
    }
    [StructLayout(LayoutKind.Explicit,Size=64)]
    struct ControllerState {
        [FieldOffset(8)] public ulong Pressed;
        [FieldOffset(16)] public ulong Touched;
        [FieldOffset(32)] public float Axis1X;
        [FieldOffset(40)] public float Axis2X;
        [FieldOffset(24)] VrAxis stick0;
        [FieldOffset(32)] VrAxis stick1;
        [FieldOffset(40)] VrAxis stick2;
        [FieldOffset(48)] VrAxis stick3;
        [FieldOffset(56)] VrAxis stick4;
        internal VrAxis Axis(int index) {
            switch(index) {
                case 0:return stick0;
                case 1:return stick1;
                case 2:return stick2;
                case 3:return stick3;
                default:return stick4;
            }
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct VrAxis { internal float X,Y; }
    // OpenVR IVROverlay_028 flags.
    const int VisibleInDashboard=1<<15, InteractiveIfVisible=1<<16, SendSmoothScroll=1<<17, MultiCursor=1<<28;

    public ulong CreatePanel(uint width,uint height,string key="karma114514.vrctranslate.panel",float meters=VrPanel.WidthMeters) {
        ulong handle;
        Check(Slot<Create>(overlay,1)(key,"VRC Translate",out handle));
        try {
            SetPanelWidth(handle,meters);
            var scale=new VrScale {X=width,Y=height};
            Check(Slot<OverlayScale>(overlay,52)(handle,ref scale));
            Check(Slot<OverlayInt>(overlay,50)(handle,1));
            Check(Slot<OverlayFlag>(overlay,11)(handle,VisibleInDashboard,true));
            Check(Slot<OverlayFlag>(overlay,11)(handle,SendSmoothScroll,true));
            // The free hand of a wrist panel may be SteamVR's secondary laser.
            Check(Slot<OverlayFlag>(overlay,11)(handle,MultiCursor,true));
            return handle;
        } catch {DestroyPanel(handle);throw;}
    }
    public void PointerInput(ulong handle,bool enabled) {Check(Slot<OverlayInt>(overlay,50)(handle,enabled?1:0));}
    public void SetPanelWidth(ulong handle,float meters) {Check(Slot<OverlayFloat>(overlay,22)(handle,meters));}
    public void SetPanelAlpha(ulong handle,float alpha) {Check(Slot<OverlayFloat>(overlay,16)(handle,alpha));}
    public void Show(ulong handle) {Check(Slot<OverlayOp>(overlay,43)(handle));}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool Shown(ulong handle);
    public bool IsShown(ulong handle) {return Slot<Shown>(overlay,45)(handle);}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int ReadPixels(ulong handle,[Out] byte[] pixels,uint size,out uint width,out uint height);
    public bool HasOpaquePanelPixels(ulong handle,byte[] pixels) {
        uint width,height;
        int error=Slot<ReadPixels>(overlay,7)(handle,pixels,(uint)pixels.Length,out width,out height);
        if(error==24) return false; // Texture not yet available to the compositor.
        Check(error);
        if(width!=VrPanel.RenderWidth||height!=VrPanel.RenderHeight) return false;
        // This panel has an opaque background. A texture of the right size can still be all transparent.
        return pixels[3]==255&&pixels[pixels.Length-1]==255;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Ray {public float X,Y,Z,Dx,Dy,Dz;public int Origin;}
    [StructLayout(LayoutKind.Sequential)]
    struct Hit {public float X,Y,Z,Nx,Ny,Nz,U,V,Distance;}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool Intersect(ulong handle,ref Ray ray,out Hit result);
    public bool Intersects(ulong handle,VrTransform tip) {
        float u,v;
        return Intersects(handle,tip,out u,out v);
    }
    public bool Intersects(ulong handle,VrTransform tip,out float u,out float v) {
        var ray=new Ray {X=tip.X,Y=tip.Y,Z=tip.Z,Dx=-tip.XZ,Dy=-tip.YZ,Dz=-tip.ZZ,Origin=Standing};
        Hit hit;
        bool valid=Slot<Intersect>(overlay,53)(handle,ref ray,out hit)&&hit.Distance>=0&&hit.Distance<=2f;
        u=hit.U;v=hit.V;return valid;
    }
    public bool HasPointer(ulong handle) {return Slot<Shown>(overlay,54)(handle);}
    public void Interactive(ulong handle,bool active) {
        Check(Slot<OverlayFlag>(overlay,11)(handle,InteractiveIfVisible,active));
    }
    public void Hide(ulong handle) {Slot<OverlayOp>(overlay,44)(handle);}
    public void DestroyPanel(ulong handle) {if(handle!=0) Slot<OverlayOp>(overlay,3)(handle);}
    public bool DashboardVisible {get {return Slot<Visible>(overlay,68)();}}
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint DashboardPointer();
    public uint DashboardPointerDevice {get {return Slot<DashboardPointer>(overlay,73)();}}
    public void Position(ulong handle,VrTransform transform,uint device) {
        if(device==NoDevice) Check(Slot<Absolute>(overlay,33)(handle,Standing,ref transform));
        else Check(Slot<Relative>(overlay,35)(handle,device,ref transform));
    }
    public void Texture(ulong handle,IntPtr pixels,uint width,uint height) {Check(Slot<PixelData>(overlay,62)(handle,pixels,width,height,4));}
    public int GraphicsAdapter() {
        int adapter;
        Slot<AdapterIndex>(system,7)(out adapter);
        return adapter;
    }
    public void Texture(ulong handle,VrOverlayTexture texture) {
        var descriptor=new TextureDescriptor {Handle=texture.Handle,Api=0,ColorSpace=0};
        Check(Slot<SubmitTexture>(overlay,60)(handle,ref descriptor));
        texture.Submit();
    }
    public bool Poll(ulong handle,out VrEvent item) {return Slot<Event>(overlay,48)(handle,out item,64);}
    public VrCaptureGeometry CaptureGeometry(int index) {
        float left,right,top,bottom;
        Slot<EyeProjection>(system,2)(index,out left,out right,out top,out bottom);
        var eye=Slot<EyeTransform>(system,4)(index);
        return new VrCaptureGeometry(eye,left,right,top,bottom,CaptureVisibleBoundary(index));
    }
    PointF[] CaptureVisibleBoundary(int index) {
        // IVRSystem_023 slot 33: LineLoop uses Count for the number of vertices.
        var mesh=Slot<HiddenAreaMesh>(system,33)(index,2);
        if(mesh.Vertices==IntPtr.Zero||mesh.Count<3||mesh.Count>2048) return null;
        var values=new float[mesh.Count*2];
        Marshal.Copy(mesh.Vertices,values,0,values.Length);
        var points=new PointF[mesh.Count];
        for(int i=0;i<points.Length;i++) {
            float x=values[2*i],y=values[2*i+1];
            if(!(x>=-.01f&&x<=1.01f&&y>=-.01f&&y<=1.01f)) return null;
            points[i]=new PointF(x,1-y);
        }
        return points;
    }
    string captureDevice;
    public string CaptureDevice {get {
        if(captureDevice==null) {
            string model=DeviceProperty(0,1001),serial=DeviceProperty(0,1002);
            if(model.Length==0&&serial.Length==0) return "";
            using(var hash=SHA256.Create())
                captureDevice=Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(model+"|"+serial)));
        }
        return captureDevice;
    }}
    public Size PrepareMirror() {
        if(mirror==null) {
            var compositor=Table("IVRCompositor_029",true);
            var read=Slot<MirrorView>(compositor,35);
            var release=Slot<ReleaseMirrorView>(compositor,36);
            mirror=new VrMirrorTexture(GraphicsAdapter(),device=>{
                IntPtr view;
                int error=read(0,device,out view);
                if(error!=0) throw new VrRuntimeException("SteamVR mirror error "+error+".",error);
                return view;
            },view=>release(view));
        }
        return mirror.Size;
    }
    public Task<Bitmap> CaptureEye(Rectangle pixels,CancellationToken token) {
        return mirror.Read(pixels,token);
    }
    internal Task<byte[]> ReadSceneProbe(CancellationToken token) {return mirror.ReadSceneProbe(token);}
    // The local client uses standing coordinates for its absolute overlays.
    [StructLayout(LayoutKind.Explicit,Size=192)]
    struct FrameTiming {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(96)] public VrPose Head;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return:MarshalAs(UnmanagedType.I1)]
    delegate bool Timing(ref FrameTiming timing,uint ago);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TrackingSpace();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate VrTransform TrackingOrigin();
    public VrTransform CaptureHead() {
        var compositor=Table("IVRCompositor_029",true);
        var timing=new FrameTiming {Size=(uint)Marshal.SizeOf(typeof(FrameTiming))};
        ReadPoses();
        VrTransform latest;
        bool tracked=Pose(0,out latest);
        if(Slot<Timing>(compositor,10)(ref timing,0)&&timing.Head.Ready) {
            int space=Slot<TrackingSpace>(compositor,1)();
            var head=timing.Head.Transform;
            if(space==0||space==2) {
                var origin=Slot<TrackingOrigin>(system,space==0?12:13)();
                if(origin.IsValid()) head=origin*head;
            }
            // A compositor reset or a runtime using a different tracking universe can yield
            // a valid matrix that belongs to another origin. Use our standing pose in that case.
            if(!tracked) return head;
            var delta=latest.Inverse()*head;
            if(delta.X*delta.X+delta.Y*delta.Y+delta.Z*delta.Z<.0225f&&delta.XX+delta.YY+delta.ZZ>2.9f)
                return head;
        }
        if(tracked) return latest;
        throw new InvalidOperationException("No headset pose for capture.");
    }
    public bool QuitRequested() {
        VrEvent item;
        for(int i=0;i<64&&Slot<SystemEvent>(system,29)(out item,64);i++) {
            if(item.Type==700) return true; // VREvent_Quit
        }
        return false;
    }
    public void ConfirmQuit() {
        Slot<AcknowledgeQuit>(system,44)(); // IVRSystem_023::AcknowledgeQuit_Exiting
    }
    public void ReadPoses() { Slot<GetPoses>(system,11)(Standing,0,poses,(uint)poses.Length); }
    public bool Pose(uint device,out VrTransform transform) {
        transform=default(VrTransform);
        if(device>=poses.Length||!poses[device].Ready) return false;
        transform=poses[device].Transform;
        return true;
    }
    public bool PlacementPose(uint device,int hand,out VrTransform transform) {
        if(Pose(device,out transform)) return true;
        if(device==NoDevice) return false;
        // Fetch another pose without depending on the availability of the legacy grip state.
        if(handPoseAction!=0&&UpdateGripAction(hand)) {
            ActionPose sample;
            if(Slot<PoseAction>(input,7)(handPoseAction,Standing,0,out sample,96,handSources[hand-1])==0&&
                sample.Active!=0&&sample.Pose.Ready) {
                transform=sample.Pose.Transform;
                return true;
            }
        }
        ControllerState state;
        VrPose pose;
        if(!Slot<ControllerWithPose>(system,35)(Standing,device,out state,64,out pose)||!pose.Ready) return false;
        transform=pose.Transform;
        return true;
    }
    public uint Device(int hand) {return Slot<GetHand>(system,17)(hand);}
    public void ControllerTransforms(uint device,int hand,out VrTransform tip,out VrTransform grip) {
        ControllerParts result;
        if(!parts.TryGetValue(device,out result)||result.Hand!=hand) {
            result=new ControllerParts {Hand=hand,Touch=DeviceProperty(device,7000)=="oculus_touch"};
            string model=DeviceProperty(device,1003);
            if(model.IndexOf("quest2",StringComparison.OrdinalIgnoreCase)>=0)
                result.Tip=Quest2Tip(hand);
            ulong origin;
            if(models!=IntPtr.Zero&&input!=IntPtr.Zero&&model.Length>0&&
                Slot<InputSource>(input,3)(hand==1?"/user/hand/left":"/user/hand/right",out origin)==0) {
                byte mode=0;
                PartState component;
                var state=Slot<ComponentState>(models,13);
                if(state(model,"tip",origin,ref mode,out component)&&component.Local.IsValid()) result.Tip=component.Local;
                if(state(model,"handgrip",origin,ref mode,out component)&&component.Local.IsValid()) result.Grip=component.Local;
            }
            parts[device]=result;
        }
        tip=result.Tip;grip=result.Grip;
    }
    static VrTransform Quest2Tip(int hand) {
        var tip=VrTransform.At(hand==1?.016694f:-.016694f,-.02522f,.024687f);
        double angle=-37.4*Math.PI/180;
        tip.YY=tip.ZZ=(float)Math.Cos(angle);
        tip.YZ=-(float)Math.Sin(angle);tip.ZY=-tip.YZ;
        return tip;
    }
    public bool ReadGrip(uint device,int hand,bool wasPressed,bool useAction,bool requireAction,out bool pressed,out float squeeze) {
        pressed=false;squeeze=0;
        if(!useAction) ReleaseGripAction();
        int update=useAction?UpdateGripActionStatus(hand):-1, analog=-1, click=-1;
        bool analogReady=false,clickReady=false,clicked=false;
        if(update==0) {
            var source=handSources[hand-1];
            if(gripAction!=0) {
                AnalogState action;
                analog=Slot<AnalogAction>(input,6)(gripAction,out action,48,source);
                analogReady=analog==0&&action.Active!=0&&!Single.IsNaN(action.Value);
                if(analogReady) squeeze=action.Value;
            }
            if(gripClickAction!=0) {
                DigitalState action;
                click=Slot<DigitalAction>(input,5)(gripClickAction,out action,24,source);
                clickReady=click==0&&action.Active!=0;
                clicked=clickReady&&action.State!=0;
            }
        }
        GripDetail="update="+update+", pull="+analog+(analogReady?"/active":"")+", click="+click+(clickReady?"/active":"");
        if(analogReady||clickReady) {
            pressed=clicked||analogReady&&GripPressed(0,squeeze,true,wasPressed);
            GripSource="SteamVR Input";
            return true;
        }
        if(requireAction) return false;
        ControllerState state;
        bool readable=Slot<GetControllerState>(system,34)(device,out state,64);
        VrTransform tip,grip;
        ControllerTransforms(device,hand,out tip,out grip);
        bool touch=parts[device].Touch;
        squeeze=readable&&touch?state.Axis2X:0;
        pressed=readable&&GripPressed(state.Pressed,squeeze,touch,wasPressed);
        GripSource=readable?"OpenVR legacy":"—";
        GripDetail+=readable?", legacy=available":", legacy=unavailable";
        return readable;
    }
    bool UpdateGripAction(int hand) { return UpdateGripActionStatus(hand)==0; }
    int UpdateGripActionStatus(int hand) {
        if(gripSet==0||hand<1||hand>2) return -2;
        // Only this hand while unlocked. Ordinary overlay priority; no global overrides.
        activeGripSet[0]=new VrActionSet {Set=gripSet,Source=handSources[hand-1],Priority=100};
        int status=Slot<ActivateHand>(input,4)(activeGripSet,32,1);
        gripSetActive|=status==0;
        if(status==0) captureSetActive=false;
        return status;
    }
    public bool CaptureSticksPressed(out bool both) {
        both=false;
        bool actionReady=false,actionLeft=false,actionRight=false;
        if(captureStick!=0&&UpdateCaptureActions()) {
            var read=Slot<DigitalAction>(input,5);
            DigitalState left,right;
            bool leftReady=read(captureStick,out left,24,handSources[0])==0&&left.Active!=0;
            bool rightReady=read(captureStick,out right,24,handSources[1])==0&&right.Active!=0;
            actionReady=leftReady&&rightReady;
            actionLeft=leftReady&&left.State!=0;actionRight=rightReady&&right.State!=0;
            if(actionLeft&&actionRight) {both=true;return true;}
        }
        uint a=Device(1),b=Device(2);
        if(a==NoDevice||b==NoDevice||a==b) return false;
        ControllerState one,two;
        var legacy=Slot<GetControllerState>(system,34);
        if(legacy(a,out one,64)&&legacy(b,out two,64)) {
            const ulong stickClick=1UL<<32;
            both=(actionLeft||(one.Pressed&stickClick)!=0)&&(actionRight||(two.Pressed&stickClick)!=0);
            return true;
        }
        return actionReady;
    }
    public void ReleaseCaptureInput() {
        if(!captureSetActive||monitorLocomotion) return;
        Slot<ActivateHand>(input,4)(null,32,0);
        captureSetActive=false;
    }
    internal bool ReadWorkspaceControls(VrWorkspaceSample[] samples) {
        bool actionReady=UpdateCaptureActions();
        bool available=false;
        var legacy=Slot<GetControllerState>(system,34);
        for(int hand=0;hand<2;hand++) {
            uint device=Device(hand+1);
            ControllerState state=default(ControllerState);
            bool legacyReady=device!=NoDevice&&legacy(device,out state,64);
            ulong source=actionReady?handSources[hand]:0;
            bool first=WorkspaceDigital(workspaceActions[1],source,(state.Pressed&(1UL<<7))!=0,ref available);
            bool second=WorkspaceDigital(workspaceActions[3],source,(state.Pressed&(1UL<<1))!=0,ref available);
            bool stick=WorkspaceDigital(captureStick,source,(state.Pressed&(1UL<<32))!=0,ref available);
            bool trigger=WorkspaceDigital(workspaceActions[6],source,(state.Pressed&(1UL<<33))!=0,ref available);
            bool grip=WorkspaceDigital(workspaceActions[9],source,(state.Pressed&(1UL<<2|1UL<<34))!=0,ref available);
            float stickY;
            var axis=state.Axis(0);
            float stickX=WorkspaceAnalog(captureStickPosition,source,axis.X,axis.Y,out stickY);
            float unused;
            float pull=WorkspaceAnalog(workspaceActions[5],source,state.Axis1X,0,out unused);
            float squeeze=WorkspaceAnalog(workspaceActions[8],source,state.Axis2X,0,out unused);
            samples[hand*2]=new VrWorkspaceSample {Click=first,Touch=WorkspaceDigital(workspaceActions[2],source,(state.Touched&(1UL<<7))!=0,ref available)};
            samples[hand*2+1]=new VrWorkspaceSample {Click=second,Touch=WorkspaceDigital(workspaceActions[4],source,(state.Touched&(1UL<<1))!=0,ref available)};
            samples[4+hand]=new VrWorkspaceSample {Click=stick,X=stickX,Y=stickY,Touch=WorkspaceDigital(workspaceActions[0],source,(state.Touched&(1UL<<32))!=0,ref available)};
            samples[6+hand]=new VrWorkspaceSample {Click=trigger,Level=pull,Touch=WorkspaceDigital(workspaceActions[7],source,(state.Touched&(1UL<<33))!=0,ref available)};
            samples[8+hand]=new VrWorkspaceSample {Click=grip||squeeze>.65f,Level=squeeze,Touch=squeeze>.05f};
            samples[10+hand]=new VrWorkspaceSample {Touch=WorkspaceDigital(workspaceActions[10],source,false,ref available)};
            available|=legacyReady;
        }
        return available;
    }
    bool WorkspaceDigital(ulong action,ulong source,bool fallback,ref bool available) {
        DigitalState value;
        if(action==0||source==0||Slot<DigitalAction>(input,5)(action,out value,24,source)!=0||value.Active==0) return fallback;
        available=true;
        return value.State!=0;
    }
    float WorkspaceAnalog(ulong action,ulong source,float x,float y,out float resultY) {
        AnalogState value;
        if(action!=0&&source!=0&&Slot<AnalogAction>(input,6)(action,out value,48,source)==0&&value.Active!=0) {
            resultY=value.Y;return value.Value;
        }
        resultY=y;return x;
    }
    bool UpdateCaptureActions() {
        if(captureSet==0) return false;
        // Use the ordinary app priority for monitoring, never the experimental overlay override range.
        activeGripSet[0]=new VrActionSet {Set=captureSet,Priority=monitorLocomotion?0:-10};
        if(Slot<ActivateHand>(input,4)(activeGripSet,32,1)!=0) return false;
        captureSetActive=true;gripSetActive=false;
        return true;
    }
    internal void ReleaseLocomotionInput() {
        if(!monitorLocomotion) return;
        monitorLocomotion=false;
        ReleaseCaptureInput();
    }
    internal bool LocomotionStickActive() {
        monitorLocomotion=true;
        if(captureStickPosition!=0&&UpdateCaptureActions()) {
            var analog=Slot<AnalogAction>(input,6);
            foreach(var hand in handSources) {
                AnalogState state;
                if(hand!=0&&analog(captureStickPosition,out state,48,hand)==0&&state.Active!=0&&
                    VrSceneDismissal.IntentionalStick(state.Value,state.Y)) return true;
            }
        }
        var read=Slot<GetControllerState>(system,34);
        var property=Slot<GetDeviceInt>(system,22);
        for(int hand=1;hand<=2;hand++) {
            uint device=Device(hand);
            ControllerState controller;
            if(device==NoDevice||!read(device,out controller,64)) continue;
            for(int axis=0;axis<5;axis++) {
                int error;
                if(property(device,3002+axis,out error)!=2||error!=0) continue;
                var stick=controller.Axis(axis);
                if(VrSceneDismissal.IntentionalStick(stick.X,stick.Y)) return true;
            }
        }
        return false;
    }
    public bool TryReadCaptureTrigger(uint device,out bool pressed) {
        pressed=false;
        if(device==NoDevice) device=DashboardPointerDevice;
        if(Hand(device)==0) return false;
        ControllerState data;
        if(!Slot<GetControllerState>(system,34)(device,out data,64)) return false;
        pressed=(data.Pressed&(1UL<<33))!=0||data.Axis1X>.35f;
        return true;
    }
    public void ReleaseGripAction() {
        if(!gripSetActive) return;
        Slot<ActivateHand>(input,4)(null,32,0);
        gripSetActive=false;
    }
    internal static bool GripPressed(ulong buttons,float squeeze,bool touch,bool wasPressed) {
        const ulong gripButton=1ul<<2, touchGripClick=1ul<<34;
        return (buttons&gripButton)!=0||touch&&
            ((buttons&touchGripClick)!=0||squeeze>=(wasPressed?.25f:.55f));
    }
    public int Hand(uint device) {
        if(device==NoDevice) return 0;
        if(device==Device(1)) return 1;
        return device==Device(2)?2:0;
    }
    public string ControllerType() {
        uint device=Device(1);
        if(device==NoDevice) device=Device(2);
        return device==NoDevice?"":DeviceProperty(device,7000);
    }
    string DeviceProperty(uint device,int property) {
        int error=0;
        var text=new StringBuilder(1024);
        Slot<GetDeviceString>(system,27)(device,property,text,1024,ref error);
        return error==0?text.ToString():"";
    }
    public string CurrentBinding() {
        int error=0;
        var text=new StringBuilder(4096);
        Slot<GetString>(settings,8)(OvrApp,TouchBindingKey,text,4096,ref error);
        if(error==5) return "";
        if(error!=0) throw new InvalidOperationException("SteamVR could not read the active binding ("+error+").");
        return text.ToString();
    }
    public void SelectBinding(string url) {
        int error=0;
        bool needsAutosave=Slot<GetBool>(settings,5)(OvrApp,"oculus_touch_250820_NeedToUpdateAutosave_steamvrinput",ref error);
        if(needsAutosave||error!=0&&error!=5)
            throw new IOException("Save or close the SteamVR controller-binding editor, then retry.");
        error=0;
        if(String.IsNullOrEmpty(url)) Slot<Remove>(settings,10)(OvrApp,TouchBindingKey,ref error);
        else Slot<SetString>(settings,4)(OvrApp,TouchBindingKey,url,ref error);
        if(error!=0||CurrentBinding()!=url) throw new IOException("SteamVR did not save the selected binding.");
    }
    public void Dispose() {
        if(serverExit!=null) {serverExit.Dispose();serverExit=null;}
        if(library==IntPtr.Zero) return;
        try {if(mirror!=null) {mirror.Dispose();mirror=null;}}
        finally {
            try {if(initialized) Export<Shutdown>("VR_ShutdownInternal")();}
            finally {FreeLibrary(library);library=IntPtr.Zero;initialized=false;}
        }
    }
}
}
