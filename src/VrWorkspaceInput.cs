using System;
using System.Collections.Generic;
using System.Linq;

namespace VrLanguage {
public sealed class VrBinding {
    public int Key;
    public int Gesture;
    public int[] Partners=new int[0];
    public int Threshold=65;
    public bool IdleOnly;
    internal VrBinding Copy() {
        return new VrBinding {Key=Key,Gesture=Gesture,Threshold=Threshold,IdleOnly=IdleOnly,
            Partners=(Partners??new int[0]).ToArray()};
    }
    internal bool Same(VrBinding other) {
        return other!=null&&Gesture==other.Gesture&&IdleOnly==other.IdleOnly&&
            (Gesture!=7||Threshold==other.Threshold)&&Keys.OrderBy(k=>k).SequenceEqual(other.Keys.OrderBy(k=>k));
    }
    internal IEnumerable<int> Keys {get {return Gesture==13?new[]{Key}.Concat(Partners??new int[0]):new[]{Key};}}
}
[Flags] internal enum VrWorkspacePhase { Idle=1,Recording=2,Working=4,Review=8,Failed=16,RevisionRecording=32,Retry=64,Any=127 }
internal static class VrWorkspaceRules {
    internal const int DoublePressMilliseconds=320;
    internal static readonly string[] Actions={"record","stop","confirm","redo","cancel","revise","conversation","listen","full","region","text","voice","panel","mode"};
    internal static readonly string[] Gestures=OvrRecordingBinding.Gestures;
    internal static Dictionary<string,VrBinding> Defaults() {
        return new Dictionary<string,VrBinding> {
            {"record",new VrBinding {Key=4,Gesture=0}},{"confirm",new VrBinding {Key=4,Gesture=0}},
            {"redo",new VrBinding {Key=0,Gesture=0}},{"cancel",new VrBinding {Key=5,Gesture=1}}
        };
    }
    internal static int Countdown(int value) {return value==0||value==1?value:3;}
    internal static readonly string[] Main={"record","stop","confirm"};
    internal static bool Required(string id) {return id=="main"||id=="confirm"||id=="redo"||id=="cancel";}
    internal static bool CanLimit(string id) {return id=="full"||id=="region"||id=="listen"||id=="panel";}
    internal static VrBinding Binding(Dictionary<string,VrBinding> map,string id) {
        if(id=="main"||id=="stop"&&!map.ContainsKey("stop"))id="record";
        VrBinding b;
        return map.TryGetValue(id,out b)&&Valid(b)?b:null;
    }
    internal static bool Linked(Dictionary<string,VrBinding> map,bool separate) {
        var b=Binding(map,"record");
        return !separate&&b!=null&&b.Same(Binding(map,"stop"))&&b.Same(Binding(map,"confirm"));
    }
    internal static VrWorkspacePhase Phase(string action,VrBinding b) {
        if(b!=null&&b.IdleOnly&&CanLimit(action))return VrWorkspacePhase.Idle;
        switch(action) {
            case "record":return VrWorkspacePhase.Idle;
            case "stop":return VrWorkspacePhase.Recording;
            case "confirm":return VrWorkspacePhase.Review|VrWorkspacePhase.Failed|VrWorkspacePhase.Retry;
            case "revise":return VrWorkspacePhase.Review|VrWorkspacePhase.RevisionRecording;
            case "redo":return VrWorkspacePhase.Review|VrWorkspacePhase.Failed|VrWorkspacePhase.Retry;
            case "cancel":return VrWorkspacePhase.Recording|VrWorkspacePhase.Working|VrWorkspacePhase.Review|VrWorkspacePhase.Failed|VrWorkspacePhase.Retry|VrWorkspacePhase.RevisionRecording;
            default:return VrWorkspacePhase.Any;
        }
    }
    internal static bool Valid(VrBinding binding) {
        if(binding==null||binding.Gesture<0||binding.Gesture>=Gestures.Length||
            !OvrRecordingBinding.SupportsGesture(binding.Key,Gestures[binding.Gesture])) return false;
        return binding.Gesture!=13||binding.Keys.All(key=>key>=0&&key<10)&&binding.Keys.Distinct().Count()>=2;
    }
    internal static VrWorkspacePhase Collision(string a,VrBinding first,string b,VrBinding second) {
        if(!Valid(first)||!Valid(second)||a==b)return 0;
        var stages=Phase(a,first)&Phase(b,second);
        if(stages==0||!first.Keys.Intersect(second.Keys).Any())return 0;
        if(first.Key==second.Key&&SharesPress(first.Gesture,second.Gesture))return 0;
        if(first.Gesture>=8&&first.Gesture<=12&&second.Gesture>=8&&second.Gesture<=12&&
            first.Gesture!=second.Gesture)return 0;
        return stages;
    }
    internal static string Conflict(Dictionary<string,VrBinding> map,string action,VrBinding candidate) {
        return Actions.FirstOrDefault(id=>Collision(action,candidate,id,Binding(map,id))!=0);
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
        internal bool Down,Fired,AwaitRelease;
        internal long At,Tap=-1000,SingleDue=-1;
    }
    readonly Dictionary<string,GestureState> states=new Dictionary<string,GestureState>();
    string[] active=new string[0];
    readonly Dictionary<string,VrBinding> assigned=new Dictionary<string,VrBinding>();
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
            assigned.Clear();
            foreach(string key in VrWorkspaceRules.Actions) {
                var b=VrWorkspaceRules.Binding(map,key);
                if(b==null||(VrWorkspaceRules.Phase(key,b)&changed)==0)continue;
                assigned[key]=b;
                if(b.Gesture==0)doubleKeys.Add(b.Key);
            }
            active=VrWorkspaceRules.Actions.Where(assigned.ContainsKey).ToArray();
        }
        primed=true;last=map;phase=changed;
        string action=null,doubleAction=null;
        int doubleKey=-1;
        foreach(string key in active) {
            VrBinding binding=assigned[key];
            GestureState state;
            bool down=Active(binding,input);
            if(!states.TryGetValue(key,out state)) {
                // A held half of a chord must not turn into a send when a new reply arrives.
                states[key]=new GestureState {Down=down,At=now,Fired=down,
                    AwaitRelease=binding.Gesture==13&&binding.Keys.Any(k=>input[k].Click)};
                continue;
            }
            if(state.AwaitRelease) {
                if(!binding.Keys.Any(k=>input[k].Click))state.AwaitRelease=state.Down=false;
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
            if(assigned[key].Gesture!=2) continue;
            var state=states[key];
            if(assigned[key].Key==doubleKey) {state.SingleDue=-1;state.Fired=true;}
            if(state.SingleDue>=0&&now>=state.SingleDue) {
                state.SingleDue=-1;
                if(action==null) action=key;
            }
        }
        return doubleAction??action;
    }
    internal static bool Active(VrBinding b,VrWorkspaceSample[] input) {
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
