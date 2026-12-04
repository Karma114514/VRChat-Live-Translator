using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VrLanguage {
internal sealed class VrOverlayTexture : IDisposable {
    IntPtr device,context,texture;
    readonly Upload upload;
    readonly Flush submit;
    readonly uint stride;
    internal IntPtr Handle {get {return texture;}}

    [StructLayout(LayoutKind.Sequential)]
    internal struct Description {
        public uint Width,Height,Mips,ArraySize,Format,Samples,Quality,Usage,Bind,CpuAccess,Misc;
    }
    [DllImport("dxgi.dll")]
    static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter,uint driver,IntPtr software,uint flags,
        IntPtr levels,uint count,uint sdk,out IntPtr device,IntPtr level,out IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumAdapters(IntPtr factory,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int CreateTexture(IntPtr device,ref Description description,IntPtr initial,out IntPtr texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void Upload(IntPtr context,IntPtr texture,uint subresource,IntPtr region,IntPtr pixels,uint stride,uint depth);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Flush(IntPtr context);

    internal static T Method<T>(IntPtr obj,int slot) where T:class {
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size),typeof(T)) as T;
    }
    public VrOverlayTexture(int adapterIndex,uint width,uint height) {
        try {
            CreateDevice(adapterIndex,out device,out context);
            // RGBA8, usable as a shader resource and a render target.
            var desc=new Description {Width=width,Height=height,Mips=1,ArraySize=1,Format=28,Samples=1,Bind=0x28};
            Marshal.ThrowExceptionForHR(Method<CreateTexture>(device,5)(device,ref desc,IntPtr.Zero,out texture));
            upload=Method<Upload>(context,48);
            submit=Method<Flush>(context,111);
            stride=width*4;
        } catch {Dispose();throw;}
    }
    internal static void CreateDevice(int adapterIndex,out IntPtr device,out IntPtr context) {
        device=context=IntPtr.Zero;
        IntPtr factory=IntPtr.Zero,adapter=IntPtr.Zero;
        try {
            if(adapterIndex>=0) {
                var iid=new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
                Marshal.ThrowExceptionForHR(CreateDXGIFactory1(ref iid,out factory));
                Marshal.ThrowExceptionForHR(Method<EnumAdapters>(factory,7)(factory,(uint)adapterIndex,out adapter));
            }
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(adapter,adapter==IntPtr.Zero?1u:0u,IntPtr.Zero,0,
                IntPtr.Zero,0,7,out device,IntPtr.Zero,out context));
        } finally {
            if(adapter!=IntPtr.Zero) Marshal.Release(adapter);
            if(factory!=IntPtr.Zero) Marshal.Release(factory);
        }
    }
    public void Update(IntPtr pixels) {
        upload(context,texture,0,IntPtr.Zero,pixels,stride,0);
        Submit();
    }
    internal static void ReadRgba(Bitmap bitmap,byte[] pixels,bool opaque=false) {
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {
            int stride=bitmap.Width*4;
            if(data.Stride==stride) Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
            else for(int row=0;row<bitmap.Height;row++)
                Marshal.Copy(IntPtr.Add(data.Scan0,row*data.Stride),pixels,row*stride,stride);
        } finally {bitmap.UnlockBits(data);}
        for(int i=0;i<pixels.Length;i+=4) {
            byte blue=pixels[i];pixels[i]=pixels[i+2];pixels[i+2]=blue;
            if(opaque) pixels[i+3]=255;
        }
    }
    // Overlay-only processes never call Present. Flush our upload and SteamVR's subsequent copy.
    public void Submit() {submit(context);}
    public void Dispose() {
        if(texture!=IntPtr.Zero) {Marshal.Release(texture);texture=IntPtr.Zero;}
        if(context!=IntPtr.Zero) {Marshal.Release(context);context=IntPtr.Zero;}
        if(device!=IntPtr.Zero) {Marshal.Release(device);device=IntPtr.Zero;}
    }
}
}
