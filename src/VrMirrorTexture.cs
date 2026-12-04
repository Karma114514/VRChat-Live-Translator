using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
internal sealed class VrMirrorBlackFrameException : InvalidOperationException {
    internal VrMirrorBlackFrameException() : base("SteamVR returned a black frame.") {}
}

internal sealed class VrMirrorTexture : IDisposable {
    internal delegate IntPtr OpenView(IntPtr device);
    readonly Action<IntPtr> closeView;
    readonly object worker=new object();
    readonly VrOverlayTexture.Description description;
    IntPtr device,context,view,eye;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetResource(IntPtr view,out IntPtr resource);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Describe(IntPtr texture,out VrOverlayTexture.Description desc);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyRegion(IntPtr context,IntPtr sink,uint sinkIndex,
        uint x,uint y,uint z,IntPtr source,uint sourceIndex,ref CopyBox box);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Map(IntPtr context,IntPtr resource,uint index,uint access,uint flags,out Mapped mapped);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Unmap(IntPtr context,IntPtr resource,uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Flush(IntPtr context);
    [StructLayout(LayoutKind.Sequential)] struct CopyBox {public uint Left,Top,Front,Right,Bottom,Back;}
    [StructLayout(LayoutKind.Sequential)] struct Mapped {public IntPtr Pixels;public uint Stride,Depth;}

    internal VrMirrorTexture(int adapter,OpenView open,Action<IntPtr> close) {
        closeView=close;
        try {
            VrOverlayTexture.CreateDevice(adapter,out device,out context);
            view=open(device);
            if(view==IntPtr.Zero) throw new InvalidOperationException("SteamVR returned no mirror texture.");
            VrOverlayTexture.Method<GetResource>(view,7)(view,out eye);
            if(eye==IntPtr.Zero) throw new InvalidOperationException("SteamVR returned no left-eye image.");
            VrOverlayTexture.Method<Describe>(eye,10)(eye,out description);
            if(description.Width<16||description.Height<16||description.Width>8192||description.Height>8192||
                description.Samples!=1||!IsColorFormat(description.Format))
                throw new InvalidOperationException("Unsupported SteamVR mirror texture format "+description.Format+".");
        } catch {Dispose();throw;}
    }

    static bool IsColorFormat(uint format) {
        return format==24||format>=27&&format<=29||format==87||format==88||format>=90&&format<=93;
    }

    internal Size Size {get {return new Size((int)description.Width,(int)description.Height);}}
    // Issue the GPU copy at the shutter event. Only CPU mapping and conversion run later.
    internal Task<Bitmap> Read(Rectangle region,CancellationToken token) {
        if(region.Width<8||region.Height<8) throw new InvalidOperationException("The mirror selection is too small.");
        var copy=VrOverlayTexture.Method<CopyRegion>(context,46);
        return ReadStage(region.Size,(cmd,target)=>Copy(copy,cmd,target,0,region),
            mapped=>Decode(mapped.Pixels,(int)mapped.Stride,region.Size,description.Format,token),token);
    }
    internal Task<byte[]> ReadSceneProbe(CancellationToken token) {
        int width=Size.Width,height=Size.Height;
        var size=new Size(width,VrGameSceneWatch.Height);
        var copy=VrOverlayTexture.Method<CopyRegion>(context,46);
        return ReadStage(size,(cmd,target)=>{
            for(int row=0;row<size.Height;row++) {
                int top=(int)((row+.5)*height/size.Height);
                Copy(copy,cmd,target,(uint)row,new Rectangle(0,top,width,1));
            }
        },mapped=>DecodeSceneProbe(mapped,width,description.Format,token),token);
    }
    void Copy(CopyRegion copy,IntPtr commands,IntPtr staging,uint destinationY,Rectangle region) {
        var box=new CopyBox {Left=(uint)region.Left,Top=(uint)region.Top,Right=(uint)region.Right,Bottom=(uint)region.Bottom,Back=1};
        copy(commands,staging,0,0,destinationY,0,eye,0,ref box);
    }
    Task<T> ReadStage<T>(Size size,Action<IntPtr,IntPtr> copy,Func<Mapped,T> decode,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var commands=context;
        var card=device;
        var desc=new VrOverlayTexture.Description {
            Width=(uint)size.Width,Height=(uint)size.Height,Mips=1,ArraySize=1,Format=description.Format,
            Samples=1,Usage=3,CpuAccess=0x20000
        };
        IntPtr staging;
        Marshal.ThrowExceptionForHR(VrOverlayTexture.Method<VrOverlayTexture.CreateTexture>(card,5)(card,ref desc,IntPtr.Zero,out staging));
        try {
            lock(worker) {
                copy(commands,staging);
                VrOverlayTexture.Method<Flush>(commands,111)(commands);
            }
            Marshal.AddRef(commands);
        } catch {Marshal.Release(staging);throw;}
        return Task.Run(()=>{
          try {
            var map=VrOverlayTexture.Method<Map>(commands,14);
            var watch=Stopwatch.StartNew();
            Mapped mapped;
            while(true) {
                token.ThrowIfCancellationRequested();
                int result;lock(worker) result=map(commands,staging,0,1,0x100000,out mapped);
                if(result!=unchecked((int)0x887A000A)) {Marshal.ThrowExceptionForHR(result);break;}
                if(watch.ElapsedMilliseconds>=800) throw new TimeoutException("SteamVR mirror readback timed out.");
                Thread.Sleep(5);
            }
            try {return decode(mapped);}
            finally {lock(worker) VrOverlayTexture.Method<Unmap>(commands,15)(commands,staging,0);}
          } finally {Marshal.Release(staging);Marshal.Release(commands);}
        });
    }
    static byte[] DecodeSceneProbe(Mapped mapped,int sourceWidth,uint format,CancellationToken token) {
        var sample=new byte[VrGameSceneWatch.Width*VrGameSceneWatch.Height];
        var row=new int[sourceWidth];
        for(int y=0;y<VrGameSceneWatch.Height;y++) {
            token.ThrowIfCancellationRequested();
            Marshal.Copy(IntPtr.Add(mapped.Pixels,y*(int)mapped.Stride),row,0,row.Length);
            for(int x=0;x<VrGameSceneWatch.Width;x++) {
                int at=(int)((x+.5)*sourceWidth/VrGameSceneWatch.Width);
                int a=row[Math.Max(0,at-2)],b=row[at],c=row[Math.Min(sourceWidth-1,at+2)];
                sample[y*VrGameSceneWatch.Width+x]=(byte)((Luma(a,format)+2*Luma(b,format)+Luma(c,format))/4);
            }
        }
        return sample;
    }
    static int Luma(int pixel,uint format) {
        if(format==24) return (54*(pixel&1023)+183*((pixel>>10)&1023)+19*((pixel>>20)&1023))>>10;
        bool bgra=format>=87;
        return ((bgra?19:54)*(pixel&255)+183*((pixel>>8)&255)+(bgra?54:19)*((pixel>>16)&255))>>8;
    }

    internal static Bitmap Decode(IntPtr source,int stride,Size size,uint format,CancellationToken token) {
        if(source==IntPtr.Zero||stride<size.Width*4||!IsColorFormat(format))
            throw new InvalidOperationException("Invalid SteamVR mirror image.");
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        try {
            var data=bitmap.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            try {
                var row=new byte[size.Width*4];
                bool visible=false;
                for(int y=0;y<size.Height;y++) {
                    token.ThrowIfCancellationRequested();
                    Marshal.Copy(IntPtr.Add(source,y*stride),row,0,row.Length);
                    for(int x=0;x<row.Length;x+=4) {
                        if(format==24) {
                            uint rgba=(uint)(row[x]|row[x+1]<<8|row[x+2]<<16|row[x+3]<<24);
                            row[x]=(byte)(((rgba>>20)&1023)*255/1023);
                            row[x+1]=(byte)(((rgba>>10)&1023)*255/1023);
                            row[x+2]=(byte)((rgba&1023)*255/1023);
                        } else if(format>=27&&format<=29) {
                            byte red=row[x];row[x]=row[x+2];row[x+2]=red;
                        }
                        row[x+3]=255;
                        visible|=(row[x]|row[x+1]|row[x+2])>4;
                    }
                    Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),row.Length);
                }
                if(!visible) throw new VrMirrorBlackFrameException();
            } finally {bitmap.UnlockBits(data);}
            return bitmap;
        } catch {bitmap.Dispose();throw;}
    }

    public void Dispose() {
        try {
            if(view!=IntPtr.Zero) {var previous=view;view=IntPtr.Zero;closeView(previous);}
        } finally {
            if(eye!=IntPtr.Zero) {Marshal.Release(eye);eye=IntPtr.Zero;}
            if(context!=IntPtr.Zero) {Marshal.Release(context);context=IntPtr.Zero;}
            if(device!=IntPtr.Zero) {Marshal.Release(device);device=IntPtr.Zero;}
        }
    }
}
}
