using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VrLanguage {
internal sealed class ListenSpeakers : IDisposable {
    internal const int Disabled=0,Unknown=-1,Mixed=-2;
    const int Rate=ListenSegments.SampleRate;
    const float MatchMinimum=.58f, NewLimit=.44f, Separation=.07f;
    const float TurnChangeMaximum=.40f;
    readonly List<float[]> profiles=new List<float[]>();
    readonly object inference=new object();
    readonly Func<float[],int,float[]> embed;
    float[] slice;
    readonly IDisposable native;

    internal ListenSpeakers() {
        var model=new SpeakerEmbedding();
        native=model;embed=model.Compute;
    }
    internal ListenSpeakers(Func<float[],int,float[]> embed) {this.embed=embed;}
    internal static string Caption(int id,InterfaceText ui,string alias="") {
        if(id>0&&!String.IsNullOrEmpty(alias)) return alias;
        if(id==Disabled) return "";
        if(id==Unknown) return ui.Get("listenSpeakerUnknown");
        if(id==Mixed) return ui.Get("listenSpeakerMixed");
        return ui.Get("listenSpeakerName",id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    internal bool Changes(float[] before,float[] after) {
        var left=Embed(before,0,before.Length);
        var right=Embed(after,0,after.Length);
        if(left==null||right==null||left.Length!=right.Length) return false;
        float similarity=0;
        for(int i=0;i<left.Length;i++) similarity+=left[i]*right[i];
        if(similarity>=TurnChangeMaximum) return false;
        lock(profiles) {
            float ignored;
            int previous=Find(left,out ignored),next=Find(right,out ignored);
            return previous<=0||next!=previous;
        }
    }

    internal int Identify(byte[] wave) {
        return IdentifyTurn(wave,null);
    }
    internal int IdentifyTurn(byte[] wave,ListenTurnReview review) {
        if(wave==null||wave.Length<44+Rate*2/2) return Unknown;
        int n=(wave.Length-44)/2;
        var samples=new float[n];
        for(int i=0;i<n;i++) samples[i]=BitConverter.ToInt16(wave,44+i*2)/32768f;
        int start,end;
        Trim(samples,out start,out end);
        int length=end-start;
        if(length<Rate*65/100) return Unknown;
        // Do not use a mixture of two sustained voices to seed or update one player's profile.
        if(review!=null&&review.OverlappingVoices(samples)) return Mixed;
        var voice=Embed(samples,start,Math.Min(length,Rate*3));
        if(voice==null) return Unknown;
        lock(profiles) return IdentifyVoice(samples,start,end,voice);
    }
    int IdentifyVoice(float[] samples,int start,int end,float[] voice) {
        int length=end-start;
        if(length>=Rate*25/10&&profiles.Count>=2) {
            int half=Math.Min(length/2,Rate*2);
            float ignored;
            int first=Find(Embed(samples,start,half),out ignored);
            // Comparing the tail cannot change this decision without a known first voice.
            if(first>0) {
                int last=Find(Embed(samples,end-half,half),out ignored);
                if(last>0&&first!=last) return Mixed;
            }
        }
        float score;
        int id=Find(voice,out score);
        if(id>0) {
            // Keep the profile anchored to clean, confidently identified utterances.
            if(score>=.68f) {
                var profile=profiles[id-1];
                for(int i=0;i<profile.Length;i++) profile[i]=profile[i]*.88f+voice[i]*.12f;
                Normalize(profile);
            }
            return id;
        }
        if(score>=NewLimit||profiles.Count>=24||length<Rate*85/100) return Unknown;
        profiles.Add(voice);
        return profiles.Count;
    }
    float[] Embed(float[] samples,int offset,int count) {
        float[] result;
        // The native stream consumes exactly count samples before returning. A prefix
        // needs no copy. Reuse one bounded buffer for trimmed starts and trailing halves.
        lock(inference) {
            if(offset!=0) {
                if(slice==null) slice=new float[Rate*3];
                Array.Copy(samples,offset,slice,0,count);
                samples=slice;
            }
            result=embed(samples,count);
        }
        return Normalize(result)?result:null;
    }
    int Find(float[] voice,out float best) {
        best=-1;float second=-1;int index=0;
        if(voice==null) return Unknown;
        for(int n=0;n<profiles.Count;n++) {
            float score=0;
            for(int i=0;i<voice.Length;i++) score+=profiles[n][i]*voice[i];
            if(score>best) {second=best;best=score;index=n+1;}
            else if(score>second) second=score;
        }
        return best>=MatchMinimum&&best-second>=Separation?index:Unknown;
    }
    static bool Normalize(float[] data) {
        if(data==null||data.Length==0) return false;
        double sum=0;
        foreach(float value in data) sum+=(double)value*value;
        if(!(sum>1e-12)||Double.IsInfinity(sum)) return false;
        float scale=(float)(1/Math.Sqrt(sum));
        for(int i=0;i<data.Length;i++) data[i]*=scale;
        return true;
    }
    static void Trim(float[] samples,out int first,out int last) {
        const int step=320;
        var levels=new double[(samples.Length+step-1)/step];
        double max=0;
        for(int n=0;n<levels.Length;n++) {
            int begin=n*step,end=Math.Min(samples.Length,begin+step);
            double sum=0;
            for(int i=begin;i<end;i++) sum+=(double)samples[i]*samples[i];
            levels[n]=Math.Sqrt(sum/(end-begin));
            max=Math.Max(max,levels[n]);
        }
        double floor=Math.Max(.0007,max*.10);
        int start=Array.FindIndex(levels,rms=>rms>=floor);
        int endIndex=Array.FindLastIndex(levels,rms=>rms>=floor);
        first=start<0?0:Math.Max(0,start-2)*step;
        last=endIndex<0?0:Math.Min(samples.Length,(endIndex+3)*step);
    }
    public void Dispose() {if(native!=null) native.Dispose();}
}

internal sealed class SpeakerEmbedding : IDisposable {
    IntPtr ort,module,extractor;
    int dimension;
    UnaryPointer stream;
    UnaryAction destroyExtractor,destroyStream,destroyVector,finish;
    Feed feed;
    MakeVector compute;
    Ready ready;
    internal SpeakerEmbedding() : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"speaker","speaker.onnx")) {}
    internal SpeakerEmbedding(string model) {
        string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"speaker");
        if(!File.Exists(model)) throw new FileNotFoundException("Speaker model missing.",model);
        try {
            // sherpa uses the same Windows ONNX runtime already shipped for the listener.
            ort=ListenVad.LoadRuntime();
            module=LoadLibraryEx(Path.Combine(folder,"sherpa-onnx-c-api.dll"),IntPtr.Zero,0x900);
            if(module==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            destroyExtractor=Symbol<UnaryAction>("SherpaOnnxDestroySpeakerEmbeddingExtractor");
            destroyStream=Symbol<UnaryAction>("SherpaOnnxDestroyOnlineStream");
            destroyVector=Symbol<UnaryAction>("SherpaOnnxSpeakerEmbeddingExtractorDestroyEmbedding");
            stream=Symbol<UnaryPointer>("SherpaOnnxSpeakerEmbeddingExtractorCreateStream");
            finish=Symbol<UnaryAction>("SherpaOnnxOnlineStreamInputFinished");
            feed=Symbol<Feed>("SherpaOnnxOnlineStreamAcceptWaveform");
            ready=Symbol<Ready>("SherpaOnnxSpeakerEmbeddingExtractorIsReady");
            compute=Symbol<MakeVector>("SherpaOnnxSpeakerEmbeddingExtractorComputeEmbedding");
            IntPtr path=Utf8(model),provider=Utf8("cpu");
            try {
                var config=new Configuration {Model=path,Threads=1,Provider=provider};
                extractor=Symbol<Create>("SherpaOnnxCreateSpeakerEmbeddingExtractor")(ref config);
                if(extractor==IntPtr.Zero) throw new InvalidOperationException("Speaker model did not open.");
                dimension=Symbol<Dimension>("SherpaOnnxSpeakerEmbeddingExtractorDim")(extractor);
                if(dimension<=0||dimension>1024) throw new InvalidOperationException("Unexpected speaker model output.");
            } finally {Marshal.FreeHGlobal(path);Marshal.FreeHGlobal(provider);}
        } catch {Dispose();throw;}
    }
    internal float[] Compute(float[] samples,int count) {
        if(count<=0||count>samples.Length) return null;
        IntPtr input=stream(extractor);
        if(input==IntPtr.Zero) return null;
        IntPtr output=IntPtr.Zero;
        try {
            feed(input,ListenSegments.SampleRate,samples,count);
            finish(input);
            if(ready(extractor,input)==0) return null;
            output=compute(extractor,input);
            if(output==IntPtr.Zero) return null;
            var values=new float[dimension];
            Marshal.Copy(output,values,0,values.Length);
            return values;
        } finally {
            if(output!=IntPtr.Zero) destroyVector(output);
            destroyStream(input);
        }
    }
    T Symbol<T>(string name) where T:class {
        IntPtr address=GetProcAddress(module,name);
        if(address==IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }
    static IntPtr Utf8(string value) {
        byte[] encoded=Encoding.UTF8.GetBytes(value+"\0");
        var pointer=Marshal.AllocHGlobal(encoded.Length);
        Marshal.Copy(encoded,0,pointer,encoded.Length);
        return pointer;
    }
    public void Dispose() {
        if(extractor!=IntPtr.Zero) {destroyExtractor(extractor);extractor=IntPtr.Zero;}
        if(module!=IntPtr.Zero) {FreeLibrary(module);module=IntPtr.Zero;}
        if(ort!=IntPtr.Zero) {FreeLibrary(ort);ort=IntPtr.Zero;}
    }
    [StructLayout(LayoutKind.Sequential)] struct Configuration {public IntPtr Model;public int Threads,Debug;public IntPtr Provider;}
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Create(ref Configuration config);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr UnaryPointer(IntPtr target);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void UnaryAction(IntPtr target);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Feed(IntPtr target,int rate,[In] float[] samples,int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Dimension(IntPtr target);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Ready(IntPtr target,IntPtr input);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr MakeVector(IntPtr target,IntPtr input);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
}
}
