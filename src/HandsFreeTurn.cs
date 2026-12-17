using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace VrLanguage {
// The playback reference is bounded, stays local, and is never sent to speech recognition.
internal sealed class ListeningReference {
    const int Rate=4000;
    readonly float[] samples=new float[Rate/2];
    int count,head;
    long updated;
    double phase;
    readonly object sync=new object();

    internal void Reset() {lock(sync) {count=head=0;updated=0;phase=0;}}
    internal void Observe(float[] mono,int frames,int rate) {
        if(rate<Rate)return;
        lock(sync) {
            long now=Stopwatch.GetTimestamp();
            if(now-updated>Stopwatch.Frequency/4) {count=head=0;phase=0;}
            for(;phase<frames;phase+=rate/(double)Rate) {
                samples[head]=mono[(int)phase];
                head=(head+1)%samples.Length;
                if(count<samples.Length)count++;
            }
            phase-=frames;updated=now;
        }
    }
    internal bool Matches(byte[] pcm) {
        int length=pcm.Length/12;
        if(length<160)return false;
        var signal=new float[length];
        float mean=0,energy=0;
        int measured=(length+1)/2;
        for(int i=0;i<length;i+=2) {signal[i]=BitConverter.ToInt16(pcm,i*12)/32768f;mean+=signal[i];}
        mean/=measured;
        for(int i=0;i<length;i+=2) {signal[i]-=mean;energy+=signal[i]*signal[i];}
        if(energy<.00002f*measured)return false;
        lock(sync) {
            if(Stopwatch.GetTimestamp()-updated>Stopwatch.Frequency/5)return false;
            for(int lag=0;lag<=Math.Min(count-length,Rate/3);lag++) {
                int start=(head-length-lag+samples.Length)%samples.Length;
                float cross=0,total=0,dc=0;
                for(int i=0;i<length;i+=2) {
                    float v=samples[(start+i)%samples.Length];
                    cross+=signal[i]*v;total+=v*v;dc+=v;
                }
                total-=dc*dc/measured;
                if(total>.00002f*measured&&cross*cross>.85f*energy*total)return true;
            }
            return false;
        }
    }
}

internal sealed class HandsFreeTurn {
    readonly object sync=new object();
    readonly ListeningReference reference;
    readonly Queue<byte[]> preRoll=new Queue<byte[]>();
    readonly MemoryStream speech=new MemoryStream();
    int loud,quiet,lastVoice;
    bool complete;
    internal Action Completed;
    internal HandsFreeTurn(ListeningReference reference) {this.reference=reference;}
    internal bool HasSpeech {get {lock(sync) return lastVoice>0;}}
    internal bool Complete {get {lock(sync) return complete;}}
    internal void Observe(byte[] pcm) {
        if(pcm.Length==0)return;
        lock(sync) {
            if(complete)return;
            double energy=0;
            for(int i=0;i+1<pcm.Length;i+=2) {
                double x=BitConverter.ToInt16(pcm,i)/32768d;
                energy+=x*x;
            }
            bool audible=energy>pcm.Length*.5*.008*.008;
            bool echo=audible&&reference.Matches(pcm);
            bool voiced=audible&&!echo;
            var audio=echo?new byte[pcm.Length]:pcm;
            if(lastVoice==0) {
                if(preRoll.Count==3)preRoll.Dequeue();
                preRoll.Enqueue(audio);
                loud=voiced?loud+1:0;
                if(loud<2)return;
                foreach(var block in preRoll)speech.Write(block,0,block.Length);
                preRoll.Clear();
            } else speech.Write(audio,0,audio.Length);
            if(voiced) {lastVoice=(int)speech.Length;quiet=0;}
            else if(++quiet>=7) complete=true;
            if(!complete)return;
        }
        // Only the block that closes this turn signals the UI. Never invoke it under the PCM lock.
        var notify=Completed;
        if(notify!=null) notify();
    }
    internal byte[] Wave() {
        lock(sync) {
            // Keep a very short release so the last consonant has room, but drop the rest of the gap.
            int length=lastVoice==0?0:(int)Math.Min(speech.Length,lastVoice+4800);
            return Recorder.Wav(speech.GetBuffer(),24000,length);
        }
    }
}
}
