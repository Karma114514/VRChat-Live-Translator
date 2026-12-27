using System;
using System.ComponentModel;
using System.IO;
using System.Threading;

namespace VrLanguage {
internal sealed class ListenTurnReview : IDisposable {
    const int Rate=ListenSegments.SampleRate, ModelStep=270, Classes=7, ReceptiveSamples=991;
    const int NearCut=Rate*70/1000, FarFromCut=Rate*780/1000;
    const int MinimumSpeech=Rate*280/1000, OverlapLimit=Rate*120/1000;
    ListenOrt runtime;
    bool unavailable;
    readonly object inference=new object();

    // Capture and the asynchronous speaker job share one native session. Only inference
    // mutates its input buffers. Skip the optional check while a live boundary is being read.
    float[] Evaluate(float[] audio) {
        if(unavailable||audio.Length<Rate||audio.Length>10*Rate) return null;
        try {
            if(runtime==null) runtime=new ListenOrt("VRCTranslate.Listen.TurnModel",1,"y");
            runtime.SetInput(0,"x",audio,audio.Length*4,new long[]{1,1,audio.Length},1);
            int expected=(1+(audio.Length-ReceptiveSamples)/ModelStep)*Classes;
            float[] scores;
            try {scores=runtime.EvaluateSingle(expected);}
            finally {runtime.ClearInput(0);}
            if(scores.Length!=expected) throw new InvalidOperationException("Unexpected speaker segmentation output.");
            return scores;
        } catch(InvalidOperationException) {unavailable=true;}
        catch(IOException) {unavailable=true;}
        catch(Win32Exception) {unavailable=true;}
        catch(UnauthorizedAccessException) {unavailable=true;}
        Dispose();
        return null;
    }
    internal bool SameSpeaker(float[] audio,int cut) {
        if(cut<=0||cut>=audio.Length) return false;
        float[] scores;
        lock(inference) scores=Evaluate(audio);
        if(scores==null) return false;
        int left=DominantSpeaker(scores,cut-FarFromCut,cut-NearCut);
        int right=DominantSpeaker(scores,cut+NearCut,cut+FarFromCut);
        return left>0&&left==right;
    }
    internal bool OverlappingVoices(float[] audio) {
        if(audio.Length<Rate||!Monitor.TryEnter(inference)) return false;
        float[] scores;
        try {
            if(audio.Length>10*Rate) {
                var tail=new float[10*Rate];
                Array.Copy(audio,audio.Length-tail.Length,tail,0,tail.Length);
                audio=tail;
            }
            scores=Evaluate(audio);
        } finally {Monitor.Exit(inference);}
        return scores!=null&&SustainedOverlap(scores);
    }
    internal static bool SustainedOverlap(float[] scores) {
        int overlap=0,speech=0;
        double evidence=0;
        for(int row=0;row<scores.Length;row+=Classes) {
            int label=Label(scores,row);
            if(label>0) speech++;
            if(label>=4) {
                // The bundled powerset model emits log probabilities. A close vote
                // between one and two voices should not count as a full overlap frame.
                evidence+=Math.Exp(scores[row+4])+Math.Exp(scores[row+5])+Math.Exp(scores[row+6]);
                overlap++;
            }
        }
        // Brief acknowledgements under a long monologue must not take away its owner.
        return evidence*ModelStep>=Rate*65/100&&overlap*6>=speech;
    }
    static int Label(float[] scores,int row) {
        int label=0;
        for(int i=1;i<Classes;i++) if(scores[row+i]>scores[row+label]) label=i;
        return label;
    }
    static int DominantSpeaker(float[] scores,int start,int end) {
        int[] counts=new int[4];
        int voices=0,overlap=0;
        for(int row=0,center=ReceptiveSamples/2;row<scores.Length;row+=Classes,center+=ModelStep) {
            if(center<start||center>=end) continue;
            int label=Label(scores,row);
            if(label>=4) overlap++;
            else if(label>0) {counts[label]++;voices++;}
        }
        // The powerset labels 4–6 encode simultaneous speakers. A veto needs
        // sustained, unambiguous single-speaker evidence on both sides.
        if(overlap*ModelStep>=OverlapLimit||voices*ModelStep<MinimumSpeech) return 0;
        for(int label=1;label<counts.Length;label++) if(counts[label]*5>=voices*4) return label;
        return 0;
    }
    public void Dispose() {
        lock(inference) {
            unavailable=true;
            if(runtime!=null) {runtime.Dispose();runtime=null;}
        }
    }
}
}
