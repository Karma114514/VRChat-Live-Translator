using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace VrLanguage {
internal static class VrGameWindow {
    delegate bool VisitWindow(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(VisitWindow visit,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out ClientRect bounds);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr target,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct ClientRect {public int Left,Top,Right,Bottom;}

    // PrintWindow may wait on the game. The existing screenshot worker launcher bounds this in another process.
    internal static void CaptureWorker(bool preview) {
        try {
            IntPtr window=IntPtr.Zero;
            Size largest=Size.Empty;
            var ids=new HashSet<uint>();
            foreach(var process in Process.GetProcessesByName("VRChat")) using(process) ids.Add((uint)process.Id);
            EnumWindows((candidate,unused)=>{
                uint id;GetWindowThreadProcessId(candidate,out id);
                ClientRect bounds;
                if(ids.Contains(id)&&IsWindowVisible(candidate)&&!IsIconic(candidate)&&GetWindow(candidate,4)==IntPtr.Zero&&
                    GetClientRect(candidate,out bounds)) {
                    var size=new Size(bounds.Right-bounds.Left,bounds.Bottom-bounds.Top);
                    if(size.Width>=16&&size.Height>=16&&(long)size.Width*size.Height>(long)largest.Width*largest.Height&&
                        size.Width<=8192&&size.Height<=8192) {window=candidate;largest=size;}
                }
                return true;
            },IntPtr.Zero);
            if(window==IntPtr.Zero) {Console.Write("EMPTY");return;}
            using(var pixels=new Bitmap(largest.Width,largest.Height,PixelFormat.Format32bppRgb)) {
                using(var paint=Graphics.FromImage(pixels)) {
                    IntPtr buffer=paint.GetHdc();
                    try {
                        if(!PrintWindow(window,buffer,3)) {Console.Write("EMPTY");return;}
                    } finally {paint.ReleaseHdc(buffer);}
                }
                var mapped=pixels.LockBits(new Rectangle(Point.Empty,largest),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                Bitmap image;
                try {image=VrMirrorTexture.Decode(mapped.Scan0,mapped.Stride,largest,88,CancellationToken.None);}
                finally {pixels.UnlockBits(mapped);}
                using(image) Console.Write(Convert.ToBase64String(preview?VrCaptureImage.Preview(image):VrCaptureImage.Encode(image)));
            }
        } catch {Console.Write("EMPTY");}
    }
}

internal static class VrCaptureImage {
    internal static byte[] Preview(Bitmap original) {
        int side=Math.Max(original.Width,original.Height);
        int target=Math.Min(side,1600);
        using(var image=new Bitmap(Math.Max(1,original.Width*target/side),Math.Max(1,original.Height*target/side),PixelFormat.Format24bppRgb))
        using(var canvas=Graphics.FromImage(image))
        using(var stream=new MemoryStream()) {
            canvas.InterpolationMode=InterpolationMode.HighQualityBilinear;
            canvas.DrawImage(original,0,0,image.Width,image.Height);
            image.Save(stream,ImageFormat.Jpeg);
            return stream.ToArray();
        }
    }
    internal static byte[] Encode(Bitmap original) {
        const int limit=7*1024*1024;
        // Keep small selected text at its original resolution. Scale only large frames.
        int side=Math.Max(original.Width,original.Height);
        for(int target=Math.Min(side,2560);target>=Math.Min(side,512);target=target*3/4) {
            using(var data=new MemoryStream()) {
                if(target==side) original.Save(data,ImageFormat.Png);
                else {
                    using(var image=new Bitmap(Math.Max(1,original.Width*target/side),
                        Math.Max(1,original.Height*target/side),PixelFormat.Format24bppRgb))
                    using(var canvas=Graphics.FromImage(image)) {
                        canvas.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        canvas.DrawImage(original,0,0,image.Width,image.Height);
                        image.Save(data,ImageFormat.Png);
                    }
                }
                if(data.Length<=limit) return data.ToArray();
            }
        }
        throw new InvalidOperationException("The VR screenshot is too large.");
    }
}
}
