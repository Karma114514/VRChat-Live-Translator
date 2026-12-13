using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
public class InputDevice {
    public int Id; public string Name;
    public override string ToString() { return Id < 0 ? "请选择头显麦克风" : Id + "  ·  " + Name; }
}
public sealed class Recorder : IDisposable {
    public const int MaxDurationSeconds = 60;
    public const int MaxPcmBytes = MaxDurationSeconds * 48000;
    public static bool ShouldFinish(double elapsedSeconds, bool captureFinished) { return elapsedSeconds >= MaxDurationSeconds || captureFinished; }
    [StructLayout(LayoutKind.Sequential)] struct Format {
        public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct Header {
        public IntPtr data; public uint length, recorded; public UIntPtr user; public uint flags, loops; public IntPtr next; public UIntPtr reserved;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Caps {
        public ushort manufacturer, product; public uint version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string name;
        public uint formats; public ushort channels, reserved;
    }
    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet=CharSet.Unicode, EntryPoint="waveInGetDevCapsW")] static extern uint waveInGetDevCaps(UIntPtr id, out Caps caps, uint size);
    [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr handle, uint id, ref Format fmt, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr handle);
    IntPtr handle; readonly List<IntPtr> headers = new List<IntPtr>();
    readonly Queue<IntPtr> pending = new Queue<IntPtr>();
    readonly List<IntPtr> memory = new List<IntPtr>();
    readonly MemoryStream pcm = new MemoryStream();
    volatile bool stopping; Task capture; Exception failure;
    public volatile float Level;
    internal Action<byte[]> Block;
    public double Peak; public double Seconds { get { lock(pcm) return pcm.Length / 48000.0; } }
    static uint Size { get { return (uint)Marshal.SizeOf(typeof(Header)); } }
    public static List<InputDevice> Devices() {
        var devices = new List<InputDevice>();
        for (uint i=0; i<waveInGetNumDevs(); i++) {
            Caps caps;
            if (waveInGetDevCaps(new UIntPtr(i), out caps, (uint)Marshal.SizeOf(typeof(Caps))) == 0)
                devices.Add(new InputDevice { Id=(int)i, Name=caps.name });
        }
        return devices;
    }
    internal static InputDevice FindDevice(IEnumerable<InputDevice> devices,int id,string name) {
        if(id<0||String.IsNullOrWhiteSpace(name)) return null;
        var named=devices.Where(device=>device.Name==name).ToArray();
        return named.FirstOrDefault(device=>device.Id==id)??(named.Length==1?named[0]:null);
    }
    static void Check(uint code) { if(code != 0) throw new Exception("麦克风打开或录制失败（" + code + "）。请检查设备选择、连接状态和 Windows 麦克风权限。"); }
    public void Start(int device) {
        if (device < 0) throw new Exception("请先选择头显麦克风。");
        var f = new Format {tag=1,channels=1,rate=24000,bytes=48000,align=2,bits=16,extra=0};
        Check(waveInOpen(out handle, (uint)device, ref f, IntPtr.Zero, IntPtr.Zero, 0));
        try {
            for(int i=0;i<6;i++) {
                var data=Marshal.AllocHGlobal(4800); memory.Add(data);
                var ptr=Marshal.AllocHGlobal((int)Size); headers.Add(ptr);
                Marshal.StructureToPtr(new Header {data=data,length=4800}, ptr, false);
                Check(waveInPrepareHeader(handle,ptr,Size)); Check(waveInAddBuffer(handle,ptr,Size)); pending.Enqueue(ptr);
            }
            Check(waveInStart(handle));
            capture=Task.Run((Action)Loop);
        } catch { Release(); throw; }
    }
    void ReadBuffer(IntPtr ptr, bool requeue) {
        var h=(Header)Marshal.PtrToStructure(ptr,typeof(Header));
        if ((h.flags & 1)==0) return;
        if(h.recorded>0) {
            byte[] bytes=new byte[h.recorded]; Marshal.Copy(h.data,bytes,0,bytes.Length);
            float peak=0;
            for(int i=0;i+1<bytes.Length;i+=2) peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(bytes,i))/32768f);
            Level=peak; Peak=Math.Max(Peak,peak);
            AppendPcm(bytes);
            if(requeue&&Block!=null) Block(bytes);
        }
        if(requeue) Check(waveInAddBuffer(handle,ptr,Size));
    }
    void AppendPcm(byte[] bytes) {
        lock(pcm) {
            int count=(int)Math.Min(bytes.Length,Math.Max(0,MaxPcmBytes-pcm.Length));
            count-=count%2; // Preserve complete PCM16 samples even at the limit.
            pcm.Write(bytes,0,count);
        }
    }
    void Loop() {
        try {
            while(!stopping) {
                while(pending.Count>0) {
                    var ptr=pending.Peek(); var h=(Header)Marshal.PtrToStructure(ptr,typeof(Header));
                    if((h.flags & 1)==0) break;
                    pending.Dequeue(); ReadBuffer(ptr,true); pending.Enqueue(ptr);
                    if(Seconds>=MaxDurationSeconds) break;
                }
                if(Seconds>=MaxDurationSeconds) break;
                Thread.Sleep(10);
            }
            waveInReset(handle);
            while(pending.Count>0) ReadBuffer(pending.Dequeue(),false);
        } catch(Exception ex) { failure=ex; }
    }
    public bool Finished { get { return capture != null && capture.IsCompleted; } }
    internal void FinishCapture() {
        stopping=true;
        if(capture!=null) capture.GetAwaiter().GetResult();
        Release();
        if(failure!=null) throw failure;
    }
    public byte[] Stop() {
        FinishCapture();
        lock(pcm) return Wav(pcm.GetBuffer(),24000,(int)pcm.Length);
    }
    public static byte[] Wav(byte[] data) {
        return Wav(data,24000);
    }
    internal static byte[] Wav(byte[] data,int rate) {
        return Wav(data,rate,data.Length);
    }
    internal static byte[] Wav(byte[] data,int rate,int length) {
        if(length<0||length>data.Length)throw new ArgumentOutOfRangeException("length");
        // Write into the final array. Never include unused capacity or old tail audio.
        var wave=new byte[checked(44+length)];
        using(var stream=new MemoryStream(wave,true)) using(var writer=new BinaryWriter(stream)) {
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36+length);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(rate); writer.Write(rate*2); writer.Write((short)2); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(length); writer.Write(data,0,length);
            return wave;
        }
    }
    void Release() {
        if(handle==IntPtr.Zero) return;
        waveInReset(handle);
        foreach(var ptr in headers) waveInUnprepareHeader(handle,ptr,Size);
        waveInClose(handle); handle=IntPtr.Zero;
        foreach(var ptr in headers) Marshal.FreeHGlobal(ptr); headers.Clear();
        foreach(var ptr in memory) Marshal.FreeHGlobal(ptr); memory.Clear();
    }
    public void Dispose() { stopping=true; if(capture!=null) capture.GetAwaiter().GetResult(); Release(); pcm.Dispose(); }
}
}
