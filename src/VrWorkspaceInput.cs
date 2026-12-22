using System;
using System.Collections.Generic;
using System.Linq;

namespace VrLanguage {
public sealed class VrBinding {
    public int Key;
    public int Gesture;
    public int[] Partners=new int[0];
    public int Threshold=65;
    internal IEnumerable<int> Keys {get {return Gesture==13?new[]{Key}.Concat(Partners??new int[0]):new[]{Key};}}
}
[Flags] internal enum VrWorkspacePhase { Idle=1,Recording=2,Working=4,Review=8,Failed=16,RevisionRecording=32,Any=63 }
internal static class VrWorkspaceRules {
    internal const int DoublePressMilliseconds=320;
    internal static readonly string[] Actions={"record","confirm","redo","cancel","revise","conversation","listen","full","region","text","voice","panel","mode"};
    internal static readonly string[] Gestures=OvrRecordingBinding.Gestures;
    internal static Dictionary<string,VrBinding> Defaults() {
        return new Dictionary<string,VrBinding> {
            {"record",new VrBinding {Key=4,Gesture=0}},{"confirm",new VrBinding {Key=4,Gesture=0}},
            {"redo",new VrBinding {Key=0,Gesture=0}},{"cancel",new VrBinding {Key=5,Gesture=1}}
        };
    }
    internal static int Countdown(int value) {return value==0||value==1?value:3;}
    internal static VrWorkspacePhase Phase(string action) {
        switch(action) {
            case "record":return VrWorkspacePhase.Idle|VrWorkspacePhase.Recording;
            case "confirm":return VrWorkspacePhase.Review|VrWorkspacePhase.Failed;
            case "revise":return VrWorkspacePhase.Review|VrWorkspacePhase.RevisionRecording;
            case "redo":return VrWorkspacePhase.Review|VrWorkspacePhase.Failed;
            case "cancel":return VrWorkspacePhase.Recording|VrWorkspacePhase.Working|VrWorkspacePhase.Review|VrWorkspacePhase.Failed|VrWorkspacePhase.RevisionRecording;
            default:return VrWorkspacePhase.Any;
        }
    }
    internal static bool Valid(VrBinding binding) {
        if(binding==null||binding.Gesture<0||binding.Gesture>=Gestures.Length||
            !OvrRecordingBinding.SupportsGesture(binding.Key,Gestures[binding.Gesture])) return false;
        return binding.Gesture!=13||binding.Keys.All(key=>key>=0&&key<10)&&binding.Keys.Distinct().Count()>=2;
    }
    internal static string Conflict(Dictionary<string,VrBinding> values,string action,VrBinding candidate) {
        foreach(var pair in values) {
            if(pair.Key==action||!Valid(pair.Value)||(Phase(pair.Key)&Phase(action))==0) continue;
            if(!candidate.Keys.Intersect(pair.Value.Keys).Any()) continue;
            bool independent=candidate.Gesture>=8&&candidate.Gesture<=12&&pair.Value.Gesture>=8&&pair.Value.Gesture<=12&&
                candidate.Gesture!=pair.Value.Gesture;
            if(candidate.Key==pair.Value.Key&&SharesPress(candidate.Gesture,pair.Value.Gesture)) continue;
            if(!independent) return pair.Key;
        }
        return null;
    }
    static bool SharesPress(int first,int second) {
        return first==0&&second==2||first==2&&second==0;
    }
    internal static bool Ready(Dictionary<string,VrBinding> values) {
        if(values==null) return false;
        foreach(string required in new[]{"confirm","redo","cancel"}) {
            VrBinding binding;
            if(!values.TryGetValue(required,out binding)||!Valid(binding)||Conflict(values,required,binding)!=null) return false;
        }
        return true;
    }
}
internal struct VrWorkspaceSample {
    internal bool Click,Touch;
    internal float Level,X,Y;
}
internal sealed class VrWorkspaceInput {
    sealed class GestureState {
        internal bool Down,Fired;
        internal long At,Tap=-1000,SingleDue=-1;
    }
    readonly Dictionary<string,GestureState> states=new Dictionary<string,GestureState>();
    string[] active=new string[0];
    readonly HashSet<int> doubleKeys=new HashSet<int>();
    Dictionary<string,VrBinding> last;
    VrWorkspacePhase phase;
    bool primed;
    internal void Reset() {primed=false;states.Clear();}
    internal string Read(Dictionary<string,VrBinding> map,VrWorkspaceSample[] input,long now,VrWorkspacePhase changed) {
        if(map==null) {Reset();return null;}
        bool prime=!primed||!ReferenceEquals(map,last)||phase!=changed;
        if(prime) {
            states.Clear();doubleKeys.Clear();
            active=VrWorkspaceRules.Actions.Where(key=>map.ContainsKey(key)&&
                (VrWorkspaceRules.Phase(key)&changed)!=0&&VrWorkspaceRules.Valid(map[key])).ToArray();
            foreach(string key in active) if(map[key].Gesture==0) doubleKeys.Add(map[key].Key);
        }
        primed=true;last=map;phase=changed;
        string action=null,doubleAction=null;
        int doubleKey=-1;
        foreach(string key in active) {
            VrBinding binding=map[key];
            GestureState state;
            bool down=Active(binding,input);
            if(!states.TryGetValue(key,out state)) {
                states[key]=new GestureState {Down=down,At=now,Fired=down};
                continue;
            }
            bool trigger=false;
            if(down&&!state.Down) {
                state.At=now;
                state.Fired=false;
                if(binding.Gesture==0) {
                    bool doublePress=now-state.Tap<=VrWorkspaceRules.DoublePressMilliseconds;
                    state.Tap=doublePress?-1000:now;
                    if(doublePress) {doubleAction=key;doubleKey=binding.Key;}
                } else if(binding.Gesture!=2&&binding.Gesture!=3&&binding.Gesture!=4) trigger=true;
            } else if(down&&!state.Fired&&(binding.Gesture==3||binding.Gesture==4)&&now-state.At>=430) {
                trigger=true;state.Fired=true;
            } else if(!down&&state.Down&&binding.Gesture==2&&!state.Fired&&now-state.At<=370) {
                if(doubleKeys.Contains(binding.Key))
                    state.SingleDue=state.At+VrWorkspaceRules.DoublePressMilliseconds;
                else trigger=true;
            }
            state.Down=down;
            if(trigger&&action==null) action=key;
        }
        foreach(string key in active) {
            if(map[key].Gesture!=2) continue;
            var state=states[key];
            if(map[key].Key==doubleKey) {state.SingleDue=-1;state.Fired=true;}
            if(state.SingleDue>=0&&now>=state.SingleDue) {
                state.SingleDue=-1;
                if(action==null) action=key;
            }
        }
        return doubleAction??action;
    }
    static bool Active(VrBinding b,VrWorkspaceSample[] input) {
        var sample=input[b.Key];
        switch(b.Gesture) {
            case 5:return sample.Touch;
            case 7:return sample.Level>=Math.Max(25,Math.Min(95,b.Threshold))/100f;
            case 8:return sample.Y>=.65f&&Math.Abs(sample.X)<.55f;
            case 9:return sample.X>=.65f&&Math.Abs(sample.Y)<.55f;
            case 10:return sample.Y<=-.65f&&Math.Abs(sample.X)<.55f;
            case 11:return sample.X<=-.65f&&Math.Abs(sample.Y)<.55f;
            case 12:return sample.Touch&&Math.Abs(sample.X)<.22f&&Math.Abs(sample.Y)<.22f;
            case 13:return b.Keys.All(key=>input[key].Click);
            default:return sample.Click;
        }
    }
}
}
