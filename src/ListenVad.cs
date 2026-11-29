using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace VrLanguage {
// The stable ONNX Runtime C API v20; slots are defined by onnxruntime_c_api.h.
internal sealed class ListenVad : IDisposable {
    const string NativeHash="4CB41E89B8BF30578E1DD95E9C40292D61974A4BFCD666409302C4F0C5AA8CE0";
    internal const int Frame=512;
    readonly float[] input=new float[Frame+64],state=new float[256];
    readonly IntPtr[] inputs=new IntPtr[3],outputs=new IntPtr[2],names=new IntPtr[3],resultNames=new IntPtr[2];
    readonly GCHandle[] pins=new GCHandle[3];
    IntPtr module,table,environment,session,memory;
    RunOrt run;
    GetData getData;
    ReleaseOrt releaseValue;
    internal static IntPtr LoadRuntime() {
        var handle=LoadLibraryEx(Extract(),IntPtr.Zero,0x900);
        if(handle==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return handle;
    }
    internal ListenVad() {
        try {
            module=LoadRuntime();
            var entry=GetProcAddress(module,"OrtGetApiBase");
            if(entry==IntPtr.Zero) throw new InvalidOperationException("Voice detector runtime missing its API.");
            var apiBase=Function<ApiBase>(entry)();
            table=Function<GetApi>(Marshal.ReadIntPtr(apiBase))(20);
            if(table==IntPtr.Zero) throw new InvalidOperationException("Voice detector runtime API unavailable.");
            run=Slot<RunOrt>(9);getData=Slot<GetData>(51);releaseValue=Slot<ReleaseOrt>(96);
            Check(Slot<MakeEnv>(3)(3,"VRC Translate",out environment));
            IntPtr options=IntPtr.Zero;
            try {
                Check(Slot<MakeOptions>(10)(out options));
                Check(Slot<SetInt>(24)(options,1));Check(Slot<SetInt>(25)(options,1));
                using(var stream=typeof(ListenVad).Assembly.GetManifestResourceStream("VRCTranslate.Listen.Model"))
                using(var data=new MemoryStream()) {
                    if(stream==null) throw new InvalidOperationException("Voice detector model is not bundled.");
                    stream.CopyTo(data);
                    var bytes=data.ToArray();
                    Check(Slot<MakeSession>(8)(environment,bytes,(UIntPtr)bytes.Length,options,out session));
                }
            } finally {if(options!=IntPtr.Zero) Slot<ReleaseOrt>(100)(options);}
            Check(Slot<MakeMemory>(69)(0,0,out memory));
            MakeInput(0,"input",input,input.Length*4,new long[]{1,input.Length},1);
            MakeInput(1,"state",state,state.Length*4,new long[]{2,1,128},1);
            MakeInput(2,"sr",new long[]{16000},8,new long[0],7);
            resultNames[0]=Marshal.StringToHGlobalAnsi("output");
            resultNames[1]=Marshal.StringToHGlobalAnsi("stateN");
        } catch {Dispose();throw;}
    }
    void MakeInput(int i,string name,object data,int bytes,long[] shape,int type) {
        names[i]=Marshal.StringToHGlobalAnsi(name);
        pins[i]=GCHandle.Alloc(data,GCHandleType.Pinned);
        Check(Slot<MakeTensor>(49)(memory,pins[i].AddrOfPinnedObject(),(UIntPtr)bytes,shape,(UIntPtr)shape.Length,type,out inputs[i]));
    }
    internal float Evaluate(short[] pcm) {
        for(int i=0;i<Frame;i++) input[64+i]=pcm[i]/32768f;
        try {
            Check(run(session,IntPtr.Zero,names,inputs,(UIntPtr)3,resultNames,(UIntPtr)2,outputs));
            IntPtr probability,recurrent;
            Check(getData(outputs[0],out probability));Check(getData(outputs[1],out recurrent));
            float score=(float)Marshal.PtrToStructure(probability,typeof(float));
            Marshal.Copy(recurrent,state,0,state.Length);
            Array.Copy(input,Frame,input,0,64);
            return score;
        } finally {
            for(int i=0;i<outputs.Length;i++) if(outputs[i]!=IntPtr.Zero) {releaseValue(outputs[i]);outputs[i]=IntPtr.Zero;}
        }
    }
    static string Extract() {
        string dir=Path.Combine(Settings.Folder,"listen-runtime",NativeHash.Substring(0,16));
        string native=Path.Combine(dir,"onnxruntime.dll");
        if(HashMatches(native)) return native;
        Directory.CreateDirectory(dir);
        string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
        try {
            using(var stream=typeof(ListenVad).Assembly.GetManifestResourceStream("VRCTranslate.Listen.Runtime")) {
                if(stream==null) throw new InvalidOperationException("Voice detector runtime is not bundled.");
                using(var zip=new GZipStream(stream,CompressionMode.Decompress))
                using(var file=File.Open(temp,FileMode.CreateNew)) zip.CopyTo(file);
            }
            if(!HashMatches(temp)) throw new InvalidOperationException("Voice detector runtime checksum mismatch.");
            if(File.Exists(native)) File.Replace(temp,native,null);
            else {
                try {File.Move(temp,native);}
                catch(IOException) {if(!HashMatches(native)) throw;}
            }
            return native;
        } finally {if(File.Exists(temp)) File.Delete(temp);}
    }
    static bool HashMatches(string path) {
        if(!File.Exists(path)) return false;
        using(var file=File.OpenRead(path))
        using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")==NativeHash;
    }
    void Check(IntPtr status) {
        if(status==IntPtr.Zero) return;
        try {throw new InvalidOperationException(Marshal.PtrToStringAnsi(Slot<ErrorText>(2)(status)));}
        finally {Slot<ReleaseOrt>(93)(status);}
    }
    T Slot<T>(int slot) where T:class {return Function<T>(Marshal.ReadIntPtr(table,slot*IntPtr.Size));}
    static T Function<T>(IntPtr ptr) where T:class {return Marshal.GetDelegateForFunctionPointer(ptr,typeof(T)) as T;}
    public void Dispose() {
        if(module==IntPtr.Zero) return;
        try {
            for(int i=0;i<inputs.Length;i++) {
                if(inputs[i]!=IntPtr.Zero) releaseValue(inputs[i]);
                if(pins[i].IsAllocated) pins[i].Free();
                if(names[i]!=IntPtr.Zero) Marshal.FreeHGlobal(names[i]);
            }
            foreach(var value in resultNames) if(value!=IntPtr.Zero) Marshal.FreeHGlobal(value);
            if(memory!=IntPtr.Zero) Slot<ReleaseOrt>(94)(memory);
            if(session!=IntPtr.Zero) Slot<ReleaseOrt>(95)(session);
            if(environment!=IntPtr.Zero) Slot<ReleaseOrt>(92)(environment);
        } finally {FreeLibrary(module);module=IntPtr.Zero;}
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr unused,uint flags);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ApiBase();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetApi(uint version);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ErrorText(IntPtr status);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ReleaseOrt(IntPtr ptr);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MakeOptions(out IntPtr options);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MakeEnv(int level,string log,out IntPtr env);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr SetInt(IntPtr options,int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MakeSession(IntPtr env,byte[] bytes,UIntPtr size,IntPtr options,out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MakeMemory(int allocator,int type,out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MakeTensor(IntPtr info,IntPtr data,UIntPtr bytes,long[] shape,UIntPtr rank,int type,out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetData(IntPtr value,out IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr RunOrt(IntPtr session,IntPtr options,IntPtr[] names,
        IntPtr[] input,UIntPtr inputCount,IntPtr[] outNames,UIntPtr outputCount,[In,Out] IntPtr[] output);
}
}
