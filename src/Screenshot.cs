using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
public sealed class CaptureGate {
    public bool Armed {get;private set;}
    uint sequence; DateTime started;
    public void Arm(uint current,DateTime now) {sequence=current;started=now;Armed=true;}
    public void Cancel() {Armed=false;}
    public bool Expired(DateTime now) {return Armed&&(now-started).TotalSeconds>=60;}
    public bool IsNew(uint current) {return Armed&&current!=sequence;}
    public bool Accept(uint current,bool hasImage,DateTime now) {
        if(Expired(now)){Cancel();return false;}
        if(!IsNew(current)||!hasImage) return false;
        Cancel();return true;
    }
}
public static class Screenshot {
    public sealed class ClipboardImage { public uint Sequence; public byte[] Png; }
    public static string ReaderExecutable=Application.ExecutablePath;
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    public static bool ImageAvailable() {return IsClipboardFormatAvailable(2)||IsClipboardFormatAvailable(8)||IsClipboardFormatAvailable(17);}
    // Runs before the main-window mutex. OLE clipboard calls can wait on another
    // app; keep them out of the UI process so cancellation can really stop them.
    public static void ReadClipboardWorker() {
        try {
            uint sequence=GetClipboardSequenceNumber();
            if(!Clipboard.ContainsImage()) {Console.Write("EMPTY");return;}
            byte[] png;
            using(var image=Clipboard.GetImage()) {if(image==null){Console.Write("EMPTY");return;}png=Encode(image);}
            if(sequence!=GetClipboardSequenceNumber()){Console.Write("EMPTY");return;}
            Console.Write(sequence.ToString()+"\n"+Convert.ToBase64String(png));
        } catch(ExternalException) {Console.Write("EMPTY");}
        catch {Console.Write("ERROR");}
    }
    public static async Task<ClipboardImage> ReadClipboardAsync(CancellationToken token) {
        string output=await RunReaderAsync(ReaderExecutable,"--read-screenshot",8000,token).ConfigureAwait(false);
        if(output=="EMPTY") return null;
        int split=output.IndexOf('\n');uint sequence;
        if(split<0||!UInt32.TryParse(output.Substring(0,split).Trim(),out sequence)) throw new Exception("无法读取截图，请缩小框选范围后重试。");
        return new ClipboardImage {Sequence=sequence,Png=Convert.FromBase64String(output.Substring(split+1))};
    }
    internal static async Task<string> RunReaderAsync(string executable,string arguments,int timeoutMs,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        using(var worker=new Process()) using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
            worker.StartInfo=new ProcessStartInfo(executable,arguments){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true};
            worker.Start();
            var output=worker.StandardOutput.ReadToEndAsync();
            try {
                if(await Task.WhenAny(output,Task.Delay(timeoutMs,deadline.Token)).ConfigureAwait(false)!=output) {
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("读取截图超时，窗口已恢复。请重新框选一次。");
                }
                token.ThrowIfCancellationRequested();
                return await output.ConfigureAwait(false);
            } finally {
                deadline.Cancel();
                try {if(!worker.HasExited) worker.Kill();} catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
                // Observe pipe errors after killing a timed-out worker; never wait on it on the UI thread.
                ObserveFailure(output);
            }
        }
    }
    static void ObserveFailure(Task task) {task.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern uint SendInput(uint count,INPUT[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)] struct INPUT {public uint type;public INPUTUNION data;}
    [StructLayout(LayoutKind.Explicit)] struct INPUTUNION {
        [FieldOffset(0)] public KEYBDINPUT keyboard;
        [FieldOffset(0)] public MOUSEINPUT mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT {public ushort key,scan;public uint flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT {public int x,y;public uint mouseData,flags,time;public UIntPtr extra;}
    static INPUT Key(ushort key,bool up) {return new INPUT {type=1,data=new INPUTUNION {keyboard=new KEYBDINPUT {key=key,flags=up?2u:0u}}};}
    public static void OpenWindowsSnip() {
        // Use the standard Windows shortcut, independent of Snipping Tool protocol versions.
        var keys=new[]{Key(0x5b,false),Key(0x10,false),Key(0x53,false),Key(0x53,true),Key(0x10,true),Key(0x5b,true)};
        if(SendInput((uint)keys.Length,keys,Marshal.SizeOf(typeof(INPUT)))!=keys.Length) {
            SendInput(3,new[]{Key(0x53,true),Key(0x10,true),Key(0x5b,true)},Marshal.SizeOf(typeof(INPUT)));
            throw new Exception("无法打开 Windows 截图，请用 Print Screen 框选。");
        }
    }
    public static byte[] Encode(Image image) {
        if(image==null||image.Width<8||image.Height<8) throw new Exception("框选范围太小，请框选完整文字。");
        if((long)image.Width*image.Height>8388608) throw new Exception("截图范围太大，请只框选要阅读的文字。");
        using(var bitmap=new Bitmap(image.Width,image.Height,PixelFormat.Format24bppRgb)) {
            using(var g=Graphics.FromImage(bitmap)){g.Clear(Color.White);g.DrawImageUnscaled(image,0,0);}
            using(var stream=new MemoryStream()) {
                bitmap.Save(stream,ImageFormat.Png);
                if(stream.Length>7*1024*1024) throw new Exception("截图过大，请缩小框选范围。");
                return stream.ToArray();
            }
        }
    }
}
}
