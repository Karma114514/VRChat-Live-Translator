using System;
using System.ComponentModel;
using System.IO;

namespace VrLanguage {
internal sealed class ListenTurnReview : IDisposable {
    const int Rate=ListenSegments.SampleRate, ModelStep=270, Classes=7, ReceptiveSamples=991;
    const int NearCut=Rate*70/1000, FarFromCut=Rate*780/1000;
    const int MinimumSpeech=Rate*280/1000, OverlapLimit=Rate*120/1000;
    ListenOrt runtime;
    bool unavailable;

    internal bool SameSpeaker(float[] audio,int cut) {
        if(unavailable||audio.Length<Rate||audio.Length>10*Rate||cut<=0||cut>=audio.Length) return false;
        try {
            if(runtime==null) runtime=new ListenOrt("VRCTranslate.Listen.TurnModel",1,"y");
            runtime.SetInput(0,"x",audio,audio.Length*4,new long[]{1,1,audio.Length},1);
            int expected=(1+(audio.Length-ReceptiveSamples)/ModelStep)*Classes;
            var scores=runtime.EvaluateSingle(expected);
            if(scores.Length!=expected) throw new InvalidOperationException("Unexpected speaker segmentation output.");
            int left=DominantSpeaker(scores,cut-FarFromCut,cut-NearCut);
            int right=DominantSpeaker(scores,cut+NearCut,cut+FarFromCut);
            return left>0&&left==right;
        } catch(InvalidOperationException) {unavailable=true;}
        catch(IOException) {unavailable=true;}
        catch(Win32Exception) {unavailable=true;}
        catch(UnauthorizedAccessException) {unavailable=true;}
        Dispose();
        return false;
    }
    static int DominantSpeaker(float[] scores,int start,int end) {
        int[] counts=new int[4];
        int voices=0,overlap=0;
        for(int row=0,center=ReceptiveSamples/2;row<scores.Length;row+=Classes,center+=ModelStep) {
            if(center<start||center>=end) continue;
            int label=0;
            for(int i=1;i<Classes;i++) if(scores[row+i]>scores[row+label]) label=i;
            if(label>=4) overlap++;
            else if(label>0) {counts[label]++;voices++;}
        }
        // The powerset labels 4–6 encode simultaneous speakers. A veto needs
        // sustained, unambiguous single-speaker evidence on both sides.
        if(overlap*ModelStep>=OverlapLimit||voices*ModelStep<MinimumSpeech) return 0;
        for(int label=1;label<counts.Length;label++) if(counts[label]*5>=voices*4) return label;
        return 0;
    }
    public void Dispose() {if(runtime!=null) {runtime.Dispose();runtime=null;}}
}
}
