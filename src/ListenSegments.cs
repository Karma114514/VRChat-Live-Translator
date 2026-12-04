using System;
using System.Collections.Generic;

namespace VrLanguage {
internal sealed class ListenSegments {
    internal const int SampleRate=16000, Frame=ListenVad.Frame;
    const int Preroll=6, EndSilence=22, MediumCut=175, MediumPause=14,
        EarlyCut=250, BriefPause=9, HardLimit=375, ValleyLookback=75,
        EnergyFrames=5, ConfirmedPause=8;
    readonly Queue<short[]> leading=new Queue<short[]>();
    readonly Queue<bool> leadingFlags=new Queue<bool>();
    readonly List<short[]> phrase=new List<short[]>(HardLimit);
    readonly List<bool> phraseFlags=new List<bool>(HardLimit);
    readonly Action<byte[],bool> emit;
    readonly Action<double,double,string> boundary;
    readonly Func<short[],float> detector;
    readonly short[] block=new short[Frame];
    readonly ListenSpeechEnhancer enhancer;
    readonly short[] enhanced=new short[Frame];
    readonly Action<short[],int> acceptEnhanced;
    double sampleSum, sampleWeight;
    int filled, enhancedCount, nativeRate, voiced, quiet, onset;
    int bestBoundary, boundaryQuiet;
    int energyBoundary;
    double cleanestEnergy,foreground;
    readonly double[] energyHistory=new double[EnergyFrames];
    int energyIndex,energyCount;
    bool overlap,finished;
    long framesRead;
    internal ListenSegments(Action<byte[],bool> emit,Func<short[],float> detector) : this(emit,detector,null) {}
    internal ListenSegments(Action<byte[],bool> emit,Func<short[],float> detector,Action<double,double,string> boundary,
        ListenSpeechEnhancer enhancer=null) {
        this.emit=emit;this.detector=detector;this.boundary=boundary;this.enhancer=enhancer;
        acceptEnhanced=AcceptEnhanced;
    }
    internal bool HasPhrase {get {return phrase.Count>0;}}
    internal static float SpeechThreshold(bool continuing,bool enhanced) {
        // Musical transients can leave short speech-like artifacts after enhancement.
        // Require a stronger onset, then retain the usual quiet-syllable threshold.
        return continuing?.40f:enhanced?.80f:.53f;
    }
    // A weighted average of input samples also attenuates frequencies above the new Nyquist limit.
    internal void Feed(float[] samples,int count,int rate) {
        if(finished) throw new InvalidOperationException("This audio stream has already ended.");
        if(nativeRate!=rate) {sampleWeight=sampleSum=0;nativeRate=rate;}
        for(int i=0;i<count;i++) {
            double left=SampleRate;
            double sample=samples[i];
            while(left>0) {
                double available=rate-sampleWeight;
                double take=Math.Min(available,left);
                left-=take;
                sampleWeight+=take;
                sampleSum+=take*sample;
                if(sampleWeight<rate) continue;
                block[filled++]=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,sampleSum/sampleWeight*32768));
                sampleSum=sampleWeight=0;
                if(filled==Frame) {
                    filled=0;
                    if(enhancer==null) Classify(block);
                    else enhancer.Feed(block,Frame,acceptEnhanced);
                }
            }
        }
    }
    void AcceptEnhanced(short[] samples,int count) {
        // The enhancer emits at most half a VAD frame per callback.
        Array.Copy(samples,0,enhanced,enhancedCount,count);
        enhancedCount+=count;
        if(enhancedCount==Frame) {enhancedCount=0;Classify(enhanced);}
    }
    void Classify(short[] frame) {
        // A lower holding threshold helps keep quiet syllables after the phrase is established.
        float probability=detector(frame);
        double sum=0;
        for(int i=0;i<Frame;i++)sum+=(double)frame[i]*frame[i];
        double rms=Math.Sqrt(sum/Frame);
        PushFrame((short[])frame.Clone(),probability>=SpeechThreshold(HasPhrase,enhancer!=null&&enhancer.Active),rms,probability);
    }
    internal void Finish() {
        if(finished)return;
        if(enhancer!=null) {
            enhancer.Feed(block,filled,acceptEnhanced);
            enhancer.Finish(acceptEnhanced);
        }
        finished=true;
        // Flush real audio at the end of file or a test recording. Silence added solely
        // to complete the last detector frame must not become another diagnostic boundary.
        int remaining=enhancer==null?filled:enhancedCount;
        if(remaining>0) {
            var last=enhancer==null?block:enhanced;
            Array.Clear(last,remaining,Frame-remaining);
            Classify(last);
        }
        if(!HasPhrase)return;
        int samples=remaining==0?Frame:remaining;
        int count=phrase.Count-quiet+Math.Min(quiet,3);
        if(overlap&&phrase.Count<=3&&voiced<=3) {phrase.Clear();phraseFlags.Clear();return;}
        Emit(count,voiced,"end-of-input",quiet,
            (framesRead*Frame-(remaining==0?0:Frame-samples))/(double)SampleRate,
            count==phrase.Count?samples:Frame);
        phrase.Clear();phraseFlags.Clear();
    }
    internal static string BoundaryKind(int count,int silence) {
        if(silence>=EndSilence)return "pause";
        if(count>=EarlyCut&&silence>=BriefPause)return "long-pause";
        if(count>=MediumCut&&silence>=MediumPause)return "medium-pause";
        return count>=HardLimit?"limit":null;
    }
    void Emit(int count,int voiceFrames,string reason,int trailing,double endpoint,int lastSamples=Frame) {
        if(voiceFrames<5||count<1)return;
        if(boundary!=null)boundary(endpoint,trailing*Frame/(double)SampleRate,reason);
        var pcm=new byte[((count-1)*Frame+lastSamples)*2];
        for(int i=0;i<count;i++) Buffer.BlockCopy(phrase[i],0,pcm,i*Frame*2,(i==count-1?lastSamples:Frame)*2);
        emit(Recorder.Wav(pcm,SampleRate),overlap);
    }
    internal void Push(short[] samples,bool speech) {
        PushFrame(samples,speech,Double.NaN,speech?1:0);
    }
    void ResetEnergy() {
        energyBoundary=energyCount=energyIndex=0;
        cleanestEnergy=Double.PositiveInfinity;
        foreground=0;
    }
    void PushFrame(short[] samples,bool speech,double rms,float probability) {
        framesRead++;
        if(!HasPhrase) {
            leading.Enqueue(samples);
            leadingFlags.Enqueue(speech);
            if(leading.Count>Preroll) {leading.Dequeue();leadingFlags.Dequeue();}
            onset=speech?onset+1:0;
            if(onset<3) return;
            phrase.AddRange(leading);
            phraseFlags.AddRange(leadingFlags);
            leading.Clear();leadingFlags.Clear();voiced=onset;quiet=0;
            ResetEnergy();
            return;
        }
        phrase.Add(samples);
        phraseFlags.Add(speech);
        if(speech) {voiced++;quiet=0;} else quiet++;
        if(phrase.Count>=HardLimit-ValleyLookback&&quiet>=2&&quiet>=boundaryQuiet) {
            bestBoundary=phrase.Count;
            boundaryQuiet=quiet;
        }
        string reason=BoundaryKind(phrase.Count,quiet);
        if(!Double.IsNaN(rms)) {
            // Keep the original VAD thresholds for short/quiet talk. Only in longer
            // clips can a deep low-energy valley corroborate an earlier break.
            foreground=Math.Max(rms,foreground*.993);
            energyHistory[energyIndex++%EnergyFrames]=rms;
            energyCount=Math.Min(EnergyFrames,energyCount+1);
            double trough=0;
            for(int i=0;i<energyCount;i++)trough=Math.Max(trough,energyHistory[i]);
            bool energyDip=energyCount==EnergyFrames&&foreground>=180&&trough<=Math.Min(28,foreground*.07);
            if(phrase.Count>=HardLimit-ValleyLookback&&energyDip&&trough<cleanestEnergy) {
                // Take the middle of the confirmed valley and retain its tail for the next clip.
                cleanestEnergy=trough;
                energyBoundary=phrase.Count-EnergyFrames/2;
            }
            if(reason==null&&phrase.Count>=MediumCut&&quiet>=ConfirmedPause&&probability<=.25f&&energyDip)
                reason="confirmed-pause";
        }
        if(reason!=null) {
            bool natural=reason!="limit";
            if(!natural&&bestBoundary==0&&energyBoundary>0)bestBoundary=energyBoundary;
            int count=natural?phrase.Count-quiet+Math.Min(quiet,3):bestBoundary>0?bestBoundary:phrase.Count;
            int acceptedVoiced=voiced;
            if(!natural&&bestBoundary>0) {
                reason="limit-valley";
                for(int i=count;i<phraseFlags.Count;i++)if(phraseFlags[i])acceptedVoiced--;
            }
            if(!finished)Emit(count,acceptedVoiced,reason,natural?quiet:0,framesRead*Frame/(double)SampleRate);
            // The final partial frame is handled by Finish() so it uses the actual input time.
            else return;
            leading.Clear();
            leadingFlags.Clear();
            if(!natural) {
                // Carry any unsubmitted audio over to the next segment, plus a short overlap
                // only when there was no reliable valley in which to make the split.
                int keep=bestBoundary>0?count:Math.Max(0,count-3);
                overlap=bestBoundary==0;
                phrase.RemoveRange(0,keep);
                voiced=0;
                quiet=0;
                if(phrase.Count>0) {
                    for(int i=0;i<phrase.Count;i++) {
                        if(phraseFlags[keep+i]) {voiced++;quiet=0;} else quiet++;
                    }
                }
                phraseFlags.RemoveRange(0,keep);
                onset=bestBoundary=boundaryQuiet=0;
                ResetEnergy();
                return;
            } else {
                for(int i=Math.Max(0,phrase.Count-Preroll);i<phrase.Count;i++) {leading.Enqueue(phrase[i]);leadingFlags.Enqueue(false);}
            }
            phrase.Clear();
            phraseFlags.Clear();
            overlap=false;
            onset=voiced=quiet=bestBoundary=boundaryQuiet=0;
            ResetEnergy();
        }
    }
}
}
