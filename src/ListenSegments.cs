using System;
using System.Collections.Generic;

namespace VrLanguage {
internal sealed class ListenOriginalClip {
    internal readonly byte[] Wave;
    internal readonly bool PreferInAuto,NeedsContext;
    internal ListenOriginalClip(byte[] wave,bool preferInAuto,bool needsContext) {
        Wave=wave;PreferInAuto=preferInAuto;NeedsContext=needsContext;
    }
}

internal sealed class ListenSegments {
    internal const int SampleRate=16000, Frame=ListenVad.Frame;
    const int Preroll=6, EndSilence=22, MediumCut=175, MediumPause=14,
        EarlyCut=250, BriefPause=9, HardLimit=375, ValleyLookback=75,
        EnergyFrames=5, ConfirmedPause=8;
    const int TurnEnergyPause=5, ShortTurnEnergyPause=3, TurnSampleFrames=26, TurnMinVoice=14;
    const int RetryMinStrongFrames=8, RetryMaxFrames=62;
    struct TurnPause {
        internal int Start,End;
        internal bool HasSourceSilence;
    }
    readonly Queue<short[]> leading=new Queue<short[]>();
    readonly Queue<byte> leadingFlags=new Queue<byte>();
    readonly List<short[]> phrase=new List<short[]>(HardLimit);
    readonly List<byte> phraseFlags=new List<byte>(HardLimit);
    readonly Queue<TurnPause> turnPauses=new Queue<TurnPause>();
    readonly Action<byte[],bool,ListenOriginalClip> emit;
    readonly Action<double,double,string> boundary;
    readonly Func<short[],float> detector;
    readonly Func<float[],float[],bool> speakerChanged;
    readonly Func<float[],int,bool> sameSpeaker;
    readonly short[] block=new short[Frame];
    readonly ListenSpeechEnhancer enhancer;
    readonly short[] enhanced=new short[Frame];
    // The denoiser emits each frame after a half-frame of lookahead.
    readonly Queue<bool> sourceSilence=new Queue<bool>();
    readonly short[] originalAudio;
    readonly Action<short[],int> acceptEnhanced;
    double sampleSum, sampleWeight;
    int filled, enhancedCount, nativeRate, voiced, quiet, onset;
    int bestBoundary,boundaryQuiet,turnQuiet;
    int energyBoundary;
    double cleanestEnergy,foreground,turnQuietPeak;
    readonly double[] energyHistory=new double[EnergyFrames];
    int energyIndex,energyCount;
    bool overlap,finished,turnDeepQuiet,normalTurnPending;
    long framesRead,originalSamples;
    internal ListenSegments(Action<byte[],bool> emit,Func<short[],float> detector) : this(emit,detector,null) {}
    internal ListenSegments(Action<byte[],bool> emit,Func<short[],float> detector,Action<double,double,string> boundary,
        ListenSpeechEnhancer enhancer=null,Func<float[],float[],bool> speakerChanged=null) :
        this((wave,overlap,original)=>emit(wave,overlap),detector,boundary,enhancer,speakerChanged,false) {}
    internal ListenSegments(Action<byte[],bool,ListenOriginalClip> emit,Func<short[],float> detector,Action<double,double,string> boundary,
        ListenSpeechEnhancer enhancer,Func<float[],float[],bool> speakerChanged,bool captureOriginal,Func<float[],int,bool> sameSpeaker=null) {
        this.emit=emit;this.detector=detector;this.boundary=boundary;this.enhancer=enhancer;this.speakerChanged=speakerChanged;
        this.sameSpeaker=sameSpeaker;
        if(captureOriginal&&enhancer!=null) originalAudio=new short[(HardLimit+Preroll+4)*Frame];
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
                    if(enhancer==null) Classify(block,speakerChanged!=null&&QuietPcmFrame(block,Frame));
                    else FeedEnhancer(Frame);
                }
            }
        }
    }
    static bool QuietPcmFrame(short[] frame,int count) {
        for(int i=0;i<count;i++) if(frame[i]<-2||frame[i]>2) return false;
        return true;
    }
    void FeedEnhancer(int count) {
        if(count>0&&speakerChanged!=null) sourceSilence.Enqueue(QuietPcmFrame(block,count));
        if(originalAudio!=null&&count>0) {
            int offset=(int)(originalSamples%originalAudio.Length);
            Array.Copy(block,0,originalAudio,offset,count);
            originalSamples+=count;
        }
        enhancer.Feed(block,count,acceptEnhanced);
    }
    bool ReadSourceSilence() {return sourceSilence.Count>0&&sourceSilence.Dequeue();}
    void AcceptEnhanced(short[] samples,int count) {
        // The enhancer emits at most half a VAD frame per callback.
        Array.Copy(samples,0,enhanced,enhancedCount,count);
        enhancedCount+=count;
        if(enhancedCount==Frame) {enhancedCount=0;Classify(enhanced,ReadSourceSilence());}
    }
    void Classify(short[] frame,bool sourceIsQuiet) {
        // A lower holding threshold helps keep quiet syllables after the phrase is established.
        float probability=detector(frame);
        double sum=0;
        for(int i=0;i<Frame;i++)sum+=(double)frame[i]*frame[i];
        double rms=Math.Sqrt(sum/Frame);
        PushFrame((short[])frame.Clone(),probability>=SpeechThreshold(HasPhrase,enhancer!=null&&enhancer.Active),rms,probability,sourceIsQuiet);
    }
    internal void Finish() {
        if(finished)return;
        if(enhancer!=null) {
            FeedEnhancer(filled);
            enhancer.Finish(acceptEnhanced);
        }
        finished=true;
        // Flush real audio at the end of file or a test recording. Silence added solely
        // to complete the last detector frame must not become another diagnostic boundary.
        int remaining=enhancer==null?filled:enhancedCount;
        if(remaining>0) {
            var last=enhancer==null?block:enhanced;
            Array.Clear(last,remaining,Frame-remaining);
            Classify(last,false);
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
        emit(Recorder.Wav(pcm,SampleRate),overlap,CreateOriginalClip(count,pcm,reason!="end-of-input"));
    }
    ListenOriginalClip CreateOriginalClip(int count,byte[] enhancedBody,bool observedBoundary) {
        if(originalAudio==null||!enhancer.Active||count>RetryMaxFrames) return null;
        int strong=0;
        for(int i=0;i<count&&strong<RetryMinStrongFrames;i++)
            strong=phraseFlags[i]==2?strong+1:0;
        if(strong<RetryMinStrongFrames) return null;
        // Denoising preserves sample positions, even when the last frame is partial.
        long start=(framesRead-phrase.Count)*Frame;
        int length=enhancedBody.Length/2;
        if(start<0||start+length>originalSamples||originalSamples-start>originalAudio.Length) return null;
        int offset=(int)(start%originalAudio.Length);
        double rawEnergy=0,cleanEnergy=0,cross=0;
        for(int i=0;i<length;i++) {
            double raw=originalAudio[(offset+i)%originalAudio.Length];
            double clean=BitConverter.ToInt16(enhancedBody,i*2);
            rawEnergy+=raw*raw;cleanEnergy+=clean*clean;cross+=raw*clean;
        }
        if(rawEnergy==0||cleanEnergy==0) return null;
        double similarity=cross/Math.Sqrt(rawEnergy*cleanEnergy);
        // A short, complete utterance can benefit from preceding recognized
        // audio. Merely reaching the end of a recording can truncate a word.
        bool needsContext=observedBoundary&&similarity>=.93&&length>=SampleRate/2&&length<=SampleRate*3/2;
        if(!needsContext&&(similarity<.65||similarity>.92)) return null;
        // Preserve the exact detected interval for both forms of recovery.
        var pcm=new byte[enhancedBody.Length];
        int head=Math.Min(length,originalAudio.Length-offset);
        Buffer.BlockCopy(originalAudio,offset*2,pcm,0,head*2);
        if(head<length) Buffer.BlockCopy(originalAudio,0,pcm,head*2,(length-head)*2);
        // Automatic language recognition can use the original directly when it
        // still resembles the confirmed speech and has enough phonetic context.
        bool preferInAuto=!needsContext&&similarity>=.80&&length>SampleRate;
        return new ListenOriginalClip(Recorder.Wav(pcm,SampleRate),preferInAuto,needsContext);
    }
    internal void Push(short[] samples,bool speech) {
        PushFrame(samples,speech,Double.NaN,speech?1:0,false);
    }
    void ResetEnergy() {
        energyBoundary=energyCount=energyIndex=0;
        cleanestEnergy=Double.PositiveInfinity;
        foreground=0;
    }
    float[] TurnSample(int from) {
        var samples=new float[TurnSampleFrames*Frame];
        int voiced=0;
        for(int i=0;i<TurnSampleFrames;i++) {
            int row=from+i;
            if(phraseFlags[row]>0) voiced++;
            for(int j=0;j<Frame;j++) samples[i*Frame+j]=phrase[row][j]/32768f;
        }
        return voiced>=TurnMinVoice?samples:null;
    }
    bool IsSameSpeaker(int cut) {
        if(sameSpeaker==null||originalAudio==null) return false;
        // Review only audio already received while evaluating the prospective cut.
        long end=framesRead*Frame;
        long start=Math.Max(0,end-10*SampleRate);
        if(end>originalSamples||originalSamples-start>originalAudio.Length) return false;
        long split=(framesRead-phrase.Count+cut)*Frame-start;
        var window=new float[(int)(end-start)];
        for(int i=0;i<window.Length;i++) window[i]=originalAudio[(start+i)%originalAudio.Length]/32768f;
        return sameSpeaker(window,(int)split);
    }
    bool SplitOnSpeakerChange(double rms,bool sourceIsQuiet) {
        if(speakerChanged==null||finished) return false;
        bool lowEnergy=!Double.IsNaN(rms)&&foreground>=180&&rms<=Math.Max(25,foreground*.075);
        int pause=0;
        bool hasSourceSilence=false;
        if(lowEnergy) {
            turnQuiet++;
            turnQuietPeak=Math.Max(turnQuietPeak,rms);
            if(sourceIsQuiet) turnDeepQuiet=true;
        } else {
            // Require support from the input for very short gaps. Denoising
            // alone can make background music or part of a word look silent.
            if(turnQuiet>=TurnEnergyPause||turnQuiet>=ShortTurnEnergyPause&&turnDeepQuiet&&turnQuietPeak<=90) {
                pause=turnQuiet;
                hasSourceSilence=turnDeepQuiet;
            }
            turnQuiet=0;turnDeepQuiet=false;turnQuietPeak=0;
        }
        int end=phrase.Count-1,start=end-pause;
        bool normal=pause>=TurnEnergyPause;
        if(pause>0&&start>=TurnSampleFrames&&(!normal||!normalTurnPending)) {
            turnPauses.Enqueue(new TurnPause{Start=start,End=end,HasSourceSilence=hasSourceSilence});
            if(normal) normalTurnPending=true;
        }
        // A speculative short valley must not discard a full pause arriving
        // while the earlier candidate waits for enough speech to compare.
        while(turnPauses.Count>0&&phrase.Count>=turnPauses.Peek().End+TurnSampleFrames) {
            var candidate=turnPauses.Dequeue();
            if(candidate.End-candidate.Start>=TurnEnergyPause) normalTurnPending=false;
            var before=TurnSample(candidate.Start-TurnSampleFrames);
            var after=TurnSample(candidate.End);
            if(before==null||after==null||!speakerChanged(before,after)) continue;
            int cut=(candidate.Start+candidate.End)/2;
            if(!candidate.HasSourceSilence&&IsSameSpeaker(cut)) continue;
            int firstVoiced=0;
            for(int i=0;i<cut;i++) if(phraseFlags[i]>0) firstVoiced++;
            Emit(cut,firstVoiced,"speaker-change",0,framesRead*Frame/(double)SampleRate);
            phrase.RemoveRange(0,cut);
            phraseFlags.RemoveRange(0,cut);
            voiced-=firstVoiced;
            overlap=false;
            bestBoundary=boundaryQuiet=0;
            turnPauses.Clear();
            normalTurnPending=false;
            ResetEnergy();
            return true;
        }
        return false;
    }
    void PushFrame(short[] samples,bool speech,double rms,float probability,bool sourceIsQuiet) {
        framesRead++;
        byte strength=(byte)(!speech?0:probability>=.80f?2:1);
        if(!HasPhrase) {
            leading.Enqueue(samples);
            leadingFlags.Enqueue(strength);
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
        phraseFlags.Add(strength);
        if(speech) {voiced++;quiet=0;} else quiet++;
        if(SplitOnSpeakerChange(rms,sourceIsQuiet)) return;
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
                for(int i=count;i<phraseFlags.Count;i++)if(phraseFlags[i]>0)acceptedVoiced--;
            }
            if(!finished)Emit(count,acceptedVoiced,reason,natural?quiet:0,framesRead*Frame/(double)SampleRate);
            // The final partial frame is handled by Finish() so it uses the actual input time.
            else return;
            leading.Clear();
            leadingFlags.Clear();
            turnPauses.Clear();
            normalTurnPending=false;
            turnQuiet=0;turnDeepQuiet=false;turnQuietPeak=0;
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
                        if(phraseFlags[keep+i]>0) {voiced++;quiet=0;} else quiet++;
                    }
                }
                phraseFlags.RemoveRange(0,keep);
                onset=bestBoundary=boundaryQuiet=0;
                ResetEnergy();
                return;
            } else {
                for(int i=Math.Max(0,phrase.Count-Preroll);i<phrase.Count;i++) {leading.Enqueue(phrase[i]);leadingFlags.Enqueue(0);}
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
