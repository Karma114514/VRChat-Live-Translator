using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
// Shared-mode WASAPI capture. The caller explicitly chooses a process or an output device.
internal static partial class ListenCapture {
    const uint Loopback=0x20000, EventCallback=0x40000, Silent=2, Active=1;
    const string ProcessDevice=@"VAD\Process_Loopback";
    internal const int MinProcessBuild=20348;
    internal const int ProcessSampleRate=44100;
    static readonly Guid ClientId=typeof(IAudioClient).GUID;
    static readonly Guid CaptureId=typeof(IAudioCaptureClient).GUID;
    static readonly Guid DeviceEnumeratorId=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
    static readonly Guid PcmId=new Guid("00000001-0000-0010-8000-00AA00389B71");
    static readonly Guid FloatId=new Guid("00000003-0000-0010-8000-00AA00389B71");
    static readonly PropertyKey FriendlyName=new PropertyKey {
        Format=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id=14
    };

    internal sealed class Output {
        public readonly string Id,Name;
        internal Output(string id,string name) {Id=id;Name=name;}
        public override string ToString() {return Name;}
    }
    // Buffer is borrowed for this callback only. 'frames' is mono samples.
    internal delegate void Samples(float[] mono,int frames,int sampleRate);
    internal static int WindowsBuild {
        get {
            var version=new OsVersion {Size=Marshal.SizeOf(typeof(OsVersion))};
            return RtlGetVersion(ref version)==0?version.Build:Environment.OSVersion.Version.Build;
        }
    }
    internal static int FindVrChat() {
        return FindProcess("VRChat");
    }
    internal static int FindProcess(string name) {
        if(String.IsNullOrWhiteSpace(name)) return 0;
        name=name.Trim();
        if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
        var candidates=new Dictionary<int,ProcessCandidate>();
        var list=Process.GetProcessesByName(name);
        try {
            foreach(var process in list) {
                try {
                    if(process.HasExited||process.SessionId!=CurrentSession) continue;
                    candidates[process.Id]=new ProcessCandidate(process.StartTime,process.MainWindowHandle!=IntPtr.Zero);
                } catch(InvalidOperationException) { /* The app exited during enumeration. */ }
                catch(Win32Exception) { /* The process is unavailable to this session. */ }
            }
        } finally {foreach(var process in list) process.Dispose();}
        if(candidates.Count<=1) return candidates.Keys.FirstOrDefault();
        var parents=ProcessParents();
        return ChooseProcessRoot(candidates,parents);
    }
    internal struct ProcessCandidate {
        internal readonly DateTime Started;
        internal readonly bool HasWindow;
        internal ProcessCandidate(DateTime started,bool hasWindow) {Started=started;HasWindow=hasWindow;}
    }
    internal static int ChooseProcessRoot(Dictionary<int,ProcessCandidate> candidates,Dictionary<int,int> parents) {
        // Chrome, Firefox and other multi-process apps reuse the executable for their workers.
        // Windows loopback includes descendants of the selected PID, so attach to a root.
        return candidates.Where(candidate=>!HasMatchingAncestor(candidate.Key,candidate.Value.Started,candidates,parents))
            .OrderByDescending(candidate=>candidate.Value.HasWindow).ThenBy(candidate=>candidate.Value.Started)
            .ThenBy(candidate=>candidate.Key).Select(candidate=>candidate.Key).FirstOrDefault();
    }
    static bool HasMatchingAncestor(int pid,DateTime started,Dictionary<int,ProcessCandidate> candidates,Dictionary<int,int> parents) {
        var visited=new HashSet<int> {pid};
        int parent;
        while(parents.TryGetValue(pid,out parent)&&parent>0&&visited.Add(parent)) {
            ProcessCandidate ancestor;
            if(candidates.TryGetValue(parent,out ancestor)) return ancestor.Started<=started;
            pid=parent;
        }
        return false;
    }
    static Dictionary<int,int> ProcessParents() {
        var parents=new Dictionary<int,int>();
        var snapshot=CreateToolhelp32Snapshot(2,0); // TH32CS_SNAPPROCESS
        if(snapshot==new IntPtr(-1)) return parents;
        try {
            var entry=new ProcessEntry {Size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
            if(Process32First(snapshot,ref entry)) {
                do {parents[(int)entry.Pid]=(int)entry.ParentPid;} while(Process32Next(snapshot,ref entry));
            }
        } finally {CloseHandle(snapshot);}
        return parents;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ProcessEntry {
        internal uint Size,Usage,Pid;
        internal UIntPtr DefaultHeap;
        internal uint ModuleId,Threads,ParentPid;
        internal int BasePriority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] internal string Name;
    }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",EntryPoint="Process32FirstW")] static extern bool Process32First(IntPtr snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",EntryPoint="Process32NextW")] static extern bool Process32Next(IntPtr snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    internal static string[] Processes() {
        var names=new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        int self;
        using(var current=Process.GetCurrentProcess()) self=current.Id;
        var list=Process.GetProcesses();
        try {
            foreach(var p in list) {
                try {
                    if(p.Id!=self&&p.SessionId==CurrentSession&&p.MainWindowHandle!=IntPtr.Zero&&
                        !String.Equals(p.ProcessName,"VRChatTranslator",StringComparison.OrdinalIgnoreCase))
                        names.Add(p.ProcessName+".exe");
                } catch(InvalidOperationException) {} catch(Win32Exception) {}
            }
        } finally {foreach(var p in list) p.Dispose();}
        return new List<string>(names).ToArray();
    }
    static readonly int CurrentSession=GetSession();
    static int GetSession() {using(var process=Process.GetCurrentProcess()) return process.SessionId;}

    internal static Output[] Outputs() {return Endpoints(0,true);}
    static Output[] Endpoints(int flow,bool disambiguate) {
        var outputs=new List<Output>();
        var enumerator=NewEnumerator();
        IMMDeviceCollection collection=null;
        try {
            Check(enumerator.EnumAudioEndpoints(flow,Active,out collection));
            uint count;
            Check(collection.GetCount(out count));
            for(uint i=0;i<count;i++) {
                IMMDevice device=null;
                try {
                    Check(collection.Item(i,out device));
                    string id;
                    Check(device.GetId(out id));
                    string name=DeviceName(device)??id;
                    outputs.Add(new Output(id,name));
                } catch(COMException) { /* A device disappeared during enumeration. */ }
                finally {Release(device);}
            }
        } finally {Release(collection);Release(enumerator);}
        for(int i=0;disambiguate&&i<outputs.Count;i++) {
            var entry=outputs[i];
            int duplicate=outputs.FindIndex(i+1,next=>next.Name==entry.Name);
            if(duplicate<0) continue;
            int number=1;
            for(int j=i;j<outputs.Count;j++)
                if(outputs[j].Name==entry.Name) outputs[j]=new Output(outputs[j].Id,entry.Name+" ("+(number++)+")");
        }
        return outputs.ToArray();
    }

    internal static void Run(int processId,string endpointId,Samples onSamples,Action onReady,CancellationToken token) {
        if((processId>0)==!String.IsNullOrEmpty(endpointId)) throw new ArgumentException("Choose exactly one audio source.");
        if(processId>0&&WindowsBuild<MinProcessBuild) throw new PlatformNotSupportedException();
        token.ThrowIfCancellationRequested();
        bool process=processId>0;
        IAudioClient client=null;
        IAudioCaptureClient capture=null;
        IntPtr format=IntPtr.Zero;
        bool started=false;
        using(var audioReady=new EventWaitHandle(false,EventResetMode.AutoReset)) {
            try {
                client=process?OpenProcess(processId,token):OpenOutput(endpointId);
                token.ThrowIfCancellationRequested();
                if(process) {
                    // The virtual process device does not implement GetMixFormat.
                    var wave=new WaveFormat {Tag=1,Channels=2,Rate=ProcessSampleRate, BytesPerSecond=ProcessSampleRate*4,Align=4,Bits=16};
                    format=Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WaveFormat)));
                    Marshal.StructureToPtr(wave,format,false);
                } else Check(client.GetMixFormat(out format));
                var layout=Format.Read(format);
                Check(client.Initialize(0,Loopback|EventCallback,0,0,format,IntPtr.Zero));
                Check(client.SetEventHandle(audioReady.SafeWaitHandle.DangerousGetHandle()));
                object service;
                var iid=CaptureId;
                Check(client.GetService(ref iid,out service));
                capture=(IAudioCaptureClient)service;
                Check(client.Start());
                started=true;
                onReady();
                var waits=new WaitHandle[]{token.WaitHandle,audioReady};
                byte[] raw=new byte[0];
                float[] mono=new float[0];
                var lastAudio=Stopwatch.StartNew();
                bool hadAudio=false;
                while(!token.IsCancellationRequested&&WaitHandle.WaitAny(waits,120)!=0) {
                    uint packet;
                    while(!token.IsCancellationRequested) {
                        Check(capture.GetNextPacketSize(out packet));
                        if(packet==0) break;
                        IntPtr data;
                        uint frames,flags;
                        ulong position,time;
                        Check(capture.GetBuffer(out data,out frames,out flags,out position,out time));
                        try {
                            if(frames==0) continue;
                            int count=checked((int)frames);
                            if(count>layout.Rate*2) throw new InvalidOperationException("Unexpected audio packet size.");
                            int bytes=checked(count*layout.Align);
                            if(mono.Length<count) mono=new float[count];
                            if((flags&Silent)!=0||data==IntPtr.Zero) Array.Clear(mono,0,count);
                            else {
                                if(raw.Length<bytes) raw=new byte[bytes];
                                Marshal.Copy(data,raw,0,bytes);
                                layout.ToMono(raw,mono,count);
                            }
                        } finally {Check(capture.ReleaseBuffer(frames));}
                        if(!token.IsCancellationRequested) {
                            hadAudio=true;lastAudio.Restart();
                            onSamples(mono,(int)frames,layout.Rate);
                        }
                    }
                    // Endpoint loopback can stop sending packets when all streams close.
                    // Supply silence so the last queued phrase can still finish.
                    if(hadAudio&&lastAudio.ElapsedMilliseconds>=120) {
                        int frames=layout.Rate*120/1000;
                        if(mono.Length<frames) mono=new float[frames];else Array.Clear(mono,0,frames);
                        lastAudio.Restart();
                        onSamples(mono,frames,layout.Rate);
                    }
                }
            } finally {
                if(started) client.Stop();
                Release(capture);
                Release(client);
                if(format!=IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            }
        }
    }
    static IAudioClient OpenProcess(int processId,CancellationToken token) {
        var data=Marshal.AllocCoTaskMem(12);
        IActivationOperation operation=null;
        var complete=new ActivationCompletion();
        try {
            Marshal.WriteInt32(data,0,1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(data,4,processId);
            Marshal.WriteInt32(data,8,0); // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
            var arguments=new PropVariant {Type=65,Count=12,Blob=data}; // VT_BLOB
            var iid=ClientId;
            Check(ActivateAudioInterfaceAsync(ProcessDevice,ref iid,ref arguments,complete,out operation));
            // Windows copies the activation parameters on entry. A late callback only signals
            // its own task, and never uses this thread's handles or a disposed event.
            if(!complete.Done.Task.Wait(5000,token)) throw new TimeoutException("Audio capture activation timed out.");
            token.ThrowIfCancellationRequested();
            int result;
            object client;
            Check(operation.GetActivateResult(out result,out client));
            if(result<0) {Release(client);Check(result);}
            return (IAudioClient)client;
        } finally {Release(operation);Marshal.FreeCoTaskMem(data);GC.KeepAlive(complete);}
    }
    static IAudioClient OpenOutput(string id) {
        var enumerator=NewEnumerator();
        IMMDevice device=null;
        try {
            Check(enumerator.GetDevice(id,out device));
            object client;
            var iid=ClientId;
            Check(device.Activate(ref iid,23,IntPtr.Zero,out client));
            return (IAudioClient)client;
        } finally {Release(device);Release(enumerator);}
    }
    static IMMDeviceEnumerator NewEnumerator() {
        return (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(DeviceEnumeratorId,true));
    }
    static string DeviceName(IMMDevice device) {
        IPropertyStore properties;
        if(device.OpenPropertyStore(0,out properties)<0) return null;
        try {
            var key=FriendlyName;
            PropVariant value;
            if(properties.GetValue(ref key,out value)<0) return null;
            try {return value.Type==31?Marshal.PtrToStringUni(value.Pointer):null;}
            finally {PropVariantClear(ref value);}
        } finally {Release(properties);}
    }
    static void Check(int result) {if(result<0) Marshal.ThrowExceptionForHR(result,new IntPtr(-1));}
    static void Release(object value) {if(value!=null&&Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);}

    internal struct Format {
        public int Rate,Channels,Align,Bits;
        public bool Float;
        public static Format Read(IntPtr pointer) {
            var wave=(WaveFormat)Marshal.PtrToStructure(pointer,typeof(WaveFormat));
            var kind=wave.Tag==3?FloatId:wave.Tag==1?PcmId:Guid.Empty;
            if(wave.Tag==0xFFFE&&wave.ExtraSize>=22) kind=(Guid)Marshal.PtrToStructure(IntPtr.Add(pointer,24),typeof(Guid));
            if(wave.Rate<8000||wave.Rate>384000||wave.Channels<1||wave.Channels>32||
                wave.Align!=wave.Channels*(wave.Bits/8)||
                (kind==FloatId?wave.Bits!=32:kind!=PcmId||(wave.Bits!=16&&wave.Bits!=24&&wave.Bits!=32)))
                throw new NotSupportedException("Unsupported WASAPI audio format.");
            return new Format {Rate=wave.Rate,Channels=wave.Channels,Align=wave.Align,Bits=wave.Bits,Float=kind==FloatId};
        }
        public void ToMono(byte[] raw,float[] mono,int count) {
            int bytes=Bits/8;
            for(int i=0,j=0;i<count;i++) {
                float sum=0;
                for(int c=0;c<Channels;c++,j+=bytes) {
                    float s;
                    if(Float) s=BitConverter.ToSingle(raw,j);
                    else if(Bits==16) s=BitConverter.ToInt16(raw,j)/32768f;
                    else if(Bits==24) s=(unchecked((sbyte)raw[j+2])*65536+raw[j+1]*256+raw[j])/8388608f;
                    else s=BitConverter.ToInt32(raw,j)/2147483648f;
                    if(!Single.IsNaN(s)) sum+=Math.Max(-1,Math.Min(1,s));
                }
                mono[i]=sum/Channels;
            }
        }
    }
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormat {public ushort Tag,Channels;public int Rate,BytesPerSecond;public ushort Align,Bits,ExtraSize;}
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct PropVariant {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Count;
        [FieldOffset(8)] public IntPtr Pointer;
        [FieldOffset(16)] public IntPtr Blob;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey {public Guid Format; public uint Id;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct OsVersion {
        public int Size,Major,Minor,Build,Platform;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string ServicePack;
    }
    [DllImport("ntdll.dll")] static extern int RtlGetVersion(ref OsVersion version);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
    [DllImport("mmdevapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int ActivateAudioInterfaceAsync(string path,ref Guid riid,ref PropVariant parameters,
        [MarshalAs(UnmanagedType.Interface)] IActivationCompletion handler,out IActivationOperation operation);

    [ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivationOperation {
        [PreserveSig] int GetActivateResult(out int activation,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }
    [ComImport,Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivationCompletion {
        [PreserveSig] int ActivateCompleted(IActivationOperation operation);
    }
    [ComImport,Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject {}
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    internal sealed class ActivationCompletion : IActivationCompletion,IAgileObject {
        internal readonly TaskCompletionSource<bool> Done=new TaskCompletionSource<bool>();
        public int ActivateCompleted(IActivationOperation operation) {Done.TrySetResult(true);return 0;}
    }
    [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient {
        [PreserveSig] int Initialize(int mode,uint flags,long buffer,long period,IntPtr format,IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode,IntPtr format,out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal,out long min);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient {
        [PreserveSig] int GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong position,out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow,uint state,out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IMMDevice device);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index,out IMMDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint mode,out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key,out PropVariant value);
    }
}
}
