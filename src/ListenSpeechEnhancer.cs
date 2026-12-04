using System;

namespace VrLanguage {
// GTCRN uses complex STFT frames at 16 kHz with a 512-sample window and 256-sample hop.
// The overlap-add output is aligned to the input, with one hop of lookahead.
internal sealed class ListenSpeechEnhancer : IDisposable {
    const int Size=512,Hop=Size/2,Bins=Hop+1;
    readonly ListenOrt runtime;
    readonly float[] spectrum=new float[Bins*2],enhancedSpectrum=new float[Bins*2];
    readonly float[][] outputs;
    readonly short[] pending=new short[Hop],previous=new short[Hop],result=new short[Hop];
    readonly double[] real=new double[Size],imaginary=new double[Size],tail=new double[Hop];
    static readonly double[] window=Window();
    static readonly double[] cosine=Twiddle(false),sine=Twiddle(true);
    int pendingCount,previousCount;
    bool failed;
    internal bool Active {get {return !failed;}}

    internal ListenSpeechEnhancer() {
        var convolution=new float[2*16*16*33];
        var temporal=new float[2*3*16];
        var recurrent=new float[2*33*16];
        outputs=new[]{enhancedSpectrum,convolution,temporal,recurrent};
        runtime=new ListenOrt("VRCTranslate.Listen.Enhancement",4,"enh","conv_cache_out","tra_cache_out","inter_cache_out");
        try {
            runtime.SetInput(0,"mix",spectrum,spectrum.Length*4,new long[]{1,Bins,1,2},1);
            runtime.SetInput(1,"conv_cache",convolution,convolution.Length*4,new long[]{2,1,16,16,33},1);
            runtime.SetInput(2,"tra_cache",temporal,temporal.Length*4,new long[]{2,3,1,1,16},1);
            runtime.SetInput(3,"inter_cache",recurrent,recurrent.Length*4,new long[]{2,1,33,16},1);
        } catch {runtime.Dispose();throw;}
    }
    internal void Feed(short[] input,int count,Action<short[],int> accept) {
        int offset=0;
        while(offset<count) {
            int take=Math.Min(Hop-pendingCount,count-offset);
            Array.Copy(input,offset,pending,pendingCount,take);
            offset+=take;pendingCount+=take;
            if(pendingCount==Hop) ProcessHop(accept);
        }
    }
    internal void Finish(Action<short[],int> accept) {
        if(pendingCount>0) {
            Array.Clear(pending,pendingCount,Hop-pendingCount);
            ProcessHop(accept);
        }
        if(previousCount>0) {
            Array.Clear(pending,0,Hop);
            ProcessHop(accept);
        }
    }
    void ProcessHop(Action<short[],int> accept) {
        if(!failed) {
            try { Enhance(); }
            catch(InvalidOperationException) { failed=true; }
        }
        // If inference fails, the buffered input can continue through VAD without dropping a hop.
        if(previousCount>0) accept(failed?previous:result,previousCount);
        Array.Copy(pending,previous,Hop);
        previousCount=pendingCount;
        pendingCount=0;
    }
    void Enhance() {
        for(int i=0;i<Hop;i++) {
            real[i]=previous[i]/32768.0*window[i];
            real[i+Hop]=pending[i]/32768.0*window[i+Hop];
        }
        Array.Clear(imaginary,0,Size);
        Transform(false);
        for(int i=0;i<Bins;i++) {spectrum[i*2]=(float)real[i];spectrum[i*2+1]=(float)imaginary[i];}
        runtime.Evaluate(outputs);
        for(int i=0;i<Bins;i++) {real[i]=enhancedSpectrum[i*2];imaginary[i]=enhancedSpectrum[i*2+1];}
        imaginary[0]=imaginary[Hop]=0;
        for(int i=1;i<Hop;i++) {real[Size-i]=real[i];imaginary[Size-i]=-imaginary[i];}
        Transform(true);
        for(int i=0;i<Hop;i++) {
            var sample=(tail[i]+real[i]*window[i]/Size)*32768;
            if(Double.IsNaN(sample)||Double.IsInfinity(sample)) throw new InvalidOperationException("Invalid enhanced audio.");
            result[i]=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,sample));
            tail[i]=real[i+Hop]*window[i+Hop]/Size;
        }
    }
    static double[] Window() {
        var result=new double[Size];
        for(int i=0;i<Size;i++) result[i]=Math.Sin(Math.PI*i/Size);
        return result;
    }
    static double[] Twiddle(bool imaginary) {
        var result=new double[Hop];
        for(int i=0;i<Hop;i++) {
            double angle=2*Math.PI*i/Size;
            result[i]=imaginary?Math.Sin(angle):Math.Cos(angle);
        }
        return result;
    }
    void Transform(bool inverse) {
        for(int i=1,j=0;i<Size;i++) {
            int bit=Hop;
            while((j&bit)!=0) {j^=bit;bit>>=1;}
            j^=bit;
            if(i>=j) continue;
            double x=real[i],y=imaginary[i];
            real[i]=real[j];imaginary[i]=imaginary[j];real[j]=x;imaginary[j]=y;
        }
        for(int span=2;span<=Size;span*=2) {
            int half=span/2,stride=Size/span;
            for(int start=0;start<Size;start+=span) {
                for(int k=0;k<half;k++) {
                    int a=start+k,b=a+half;
                    double c=cosine[k*stride],s=(inverse?1:-1)*sine[k*stride];
                    double x=real[b]*c-imaginary[b]*s,y=real[b]*s+imaginary[b]*c;
                    real[b]=real[a]-x;imaginary[b]=imaginary[a]-y;
                    real[a]+=x;imaginary[a]+=y;
                }
            }
        }
    }
    public void Dispose() {runtime.Dispose();}
}
}
