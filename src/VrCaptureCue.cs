using System;

namespace VrLanguage {
internal static class VrCaptureCue {
    static readonly byte[] tick=MakeWave(false),shutter=MakeWave(true);
    internal static byte[] Wave(bool captured) {return captured?shutter:tick;}

    static byte[] MakeWave(bool captured) {
        const int rate=24000;
        int frames=captured?3300:1680;
        var pcm=new byte[frames*2];
        var noise=new Random(133);
        double previous=0;
        for(int i=0;i<frames;i++) {
            double t=i/(double)rate;
            double value;
            if(captured) {
                double grain=noise.NextDouble()*2-1;
                double a=Math.Min(1,t/.001)*Math.Exp(-t*106);
                double b=t>.048?Math.Min(1,(t-.048)/.001)*Math.Exp(-(t-.048)*120):0;
                value=(grain-.5*previous+.35*Math.Sin(2*Math.PI*260*t))*(a+b*.7)*.28;
                previous=grain;
            } else {
                double envelope=Math.Max(0,Math.Min(1,Math.Min(t/.005,(.07-t)/.029)));
                value=Math.Sin(2*Math.PI*920*t)*envelope*.22;
            }
            short sample=(short)(value*short.MaxValue);
            pcm[2*i]=(byte)sample;
            pcm[2*i+1]=(byte)(sample>>8);
        }
        return Recorder.Wav(pcm,rate);
    }
}
}
