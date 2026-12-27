using System;
using System.Collections.Generic;
using System.Linq;

namespace VrLanguage {
// Preview the complete candidate map. Never temporarily unbind a live command to swap it.
internal sealed class ShortcutPlan {
    internal static bool SameMap(Dictionary<string,VrBinding> left,Dictionary<string,VrBinding> right) {
        if(ReferenceEquals(left,right))return true;
        if(left==null||right==null||left.Count!=right.Count)return false;
        foreach(var item in left) {
            VrBinding other;
            if(!right.TryGetValue(item.Key,out other))return false;
            var value=item.Value;
            if(ReferenceEquals(value,other))continue;
            if(value==null||other==null||value.Key!=other.Key||value.Gesture!=other.Gesture||
                value.IdleOnly!=other.IdleOnly||value.Threshold!=other.Threshold||
                !(value.Partners??new int[0]).SequenceEqual(other.Partners??new int[0]))return false;
        }
        return true;
    }
    internal Dictionary<string,VrBinding> Save,Exchange,Replace;
    internal string Other;
    internal VrWorkspacePhase Overlap;
    internal bool Multiple;
    internal VrBinding ExchangedBinding {get {return Exchange==null?null:VrWorkspaceRules.Binding(Exchange,Other);}}
    static string Show(string id,bool linked) {return linked&&VrWorkspaceRules.Main.Contains(id)?"main":id;}
    internal static Dictionary<string,VrBinding> Expand(Dictionary<string,VrBinding> current) {
        var map=new Dictionary<string,VrBinding>(current);
        if(!map.ContainsKey("stop")&&VrWorkspaceRules.Binding(map,"record")!=null)map["stop"]=map["record"].Copy();
        return map;
    }
    static void Set(Dictionary<string,VrBinding> map,string id,VrBinding value) {
        foreach(var key in id=="main"?VrWorkspaceRules.Main:new[]{id}) {
            if(value==null)map.Remove(key);
            else {
                var copy=value.Copy();
                if(!VrWorkspaceRules.CanLimit(key))copy.IdleOnly=false;
                map[key]=copy;
            }
        }
    }
    static bool Clear(Dictionary<string,VrBinding> map,string id) {
        foreach(string key in id=="main"?VrWorkspaceRules.Main:new[]{id}) {
            var b=VrWorkspaceRules.Binding(map,key);
            if(b==null||VrWorkspaceRules.Conflict(map,key,b)!=null)return false;
        }
        return true;
    }
    internal static ShortcutPlan Propose(Dictionary<string,VrBinding> current,string action,VrBinding value,bool linked) {
        var plan=new ShortcutPlan();
        if((!VrWorkspaceRules.Actions.Contains(action)&&action!="main")||
            (value==null?(VrWorkspaceRules.Required(action)||action=="stop"):!VrWorkspaceRules.Valid(value)))return plan;
        var next=Expand(current);
        Set(next,action,value);
        if(value==null) {plan.Save=next;return plan;}
        foreach(string target in action=="main"?VrWorkspaceRules.Main:new[]{action}) {
            foreach(var key in VrWorkspaceRules.Actions) {
                var stages=VrWorkspaceRules.Collision(target,next[target],key,VrWorkspaceRules.Binding(next,key));
                if(stages==0)continue;
                string other=Show(key,linked||action=="main");
                if(plan.Other!=null&&other!=plan.Other)plan.Multiple=true;
                plan.Overlap|=stages;
                plan.Other=other;
            }
        }
        if(plan.Other==null){plan.Save=next;return plan;}
        if(plan.Multiple||plan.Other==action)return plan;
        var before=VrWorkspaceRules.Binding(current,action);
        if(action=="main"&&!linked) {
            // On an older split profile X can already record and redo. When X takes
            // over confirmation, the key freed in that phase is the old confirm key.
            var displaced=VrWorkspaceRules.Main.Where(id=>(VrWorkspaceRules.Phase(id,next[id])&plan.Overlap)!=0)
                .Select(id=>VrWorkspaceRules.Binding(current,id)).ToArray();
            before=displaced.FirstOrDefault();
            if(before!=null&&displaced.Any(b=>!before.Same(b)))before=null;
        }
        if(before!=null) {
            var exchange=new Dictionary<string,VrBinding>(next);
            var replacement=before.Copy();
            replacement.IdleOnly=VrWorkspaceRules.Binding(current,plan.Other).IdleOnly;
            Set(exchange,plan.Other,replacement);
            if(Clear(exchange,action)&&Clear(exchange,plan.Other))plan.Exchange=exchange;
        }
        // A missing stop binding means "same as start" for legacy profiles; never erase it by replacement.
        if(!VrWorkspaceRules.Required(plan.Other)&&plan.Other!="stop") {
            var replace=new Dictionary<string,VrBinding>(next);
            Set(replace,plan.Other,null);
            if(Clear(replace,action))plan.Replace=replace;
        }
        return plan;
    }
}

// Learn a shortcut from the same OpenVR samples that execute it. Ignore the opening
// trigger and require a release before arming. Nothing is committed by capture.
internal sealed class ShortcutCapture {
    readonly int[] chord=new int[10];
    long released=-1,pressed=-1,tap=-1;
    int count;
    bool armed;
    internal void Reset() {released=pressed=tap=-1;count=0;armed=false;}
    internal VrBinding Read(VrWorkspaceSample[] samples,long now) {
        bool down=false;
        for(int i=0;i<10;i++)if(samples[i].Click)down=true;
        if(!armed) {
            if(down)released=-1;
            else if(released<0)released=now;
            else if(now-released>=100)armed=true;
            return null;
        }
        if(tap>=0&&now-tap>VrWorkspaceRules.DoublePressMilliseconds)return Finish(2);
        if(down) {
            if(tap>=0) {
                if(samples[chord[0]].Click)return Finish(0);
                count=0;tap=-1;
            }
            if(pressed<0)pressed=now;
            for(int i=0;i<10;i++)
                if(samples[i].Click&&Array.IndexOf(chord,i,0,count)<0)chord[count++]=i;
        } else if(pressed>=0) {
            if(count>1)return Finish(13);
            if(now-pressed>=430)return Finish(3);
            if(now-pressed<=370)tap=pressed;
            else return Finish(1);
            pressed=-1;
        }
        return null;
    }
    VrBinding Finish(int gesture) {
        var result=new VrBinding {Key=chord[0],Gesture=gesture};
        if(gesture==13)result.Partners=chord.Skip(1).Take(count-1).ToArray();
        Reset();
        return result;
    }
}

internal sealed partial class VrPanel {
    readonly ShortcutCapture learnInput=new ShortcutCapture();
    internal bool ReplyKeysLinked { get {return VrWorkspaceRules.Linked(WorkspaceBindings,settings().VrSeparateReplyKeys);} }
    internal bool LearningKeys {get {return keyLearned!=null;}}
    Action<VrBinding> keyLearned;
    long learningUntil;
    internal void LearnKeys(Action<VrBinding> completed) {
        learnInput.Reset();workspaceInput.Reset();
        keyLearned=completed;learningUntil=clock.ElapsedMilliseconds+9000;
        WorkspaceRefresh();
    }
    void PollLearnedKeys(bool dashboard,long now) {
        if(keyLearned==null)return;
        VrBinding value=null;
        if(now<learningUntil) {
            if(dashboard||!runtime.ReadWorkspaceControls(workspaceSamples)){learnInput.Reset();return;}
            value=learnInput.Read(workspaceSamples,now);
            if(value==null)return;
        }
        var done=keyLearned;
        LearnKeys(null);
        done(value);
    }
    internal ShortcutPlan PlanBinding(string id,VrBinding value) {
        return ShortcutPlan.Propose(WorkspaceBindings,id,value,ReplyKeysLinked);
    }
    internal bool SaveBindings(Dictionary<string,VrBinding> next,bool independent) {
        if(next==null)return false;
        bool saved=ChangeWorkspace(s=>{
            s.VrBindings=next;s.VrSeparateReplyKeys=independent;
            s.VrGuidedReplies=0;
        });
        if(saved)workspaceInput.Reset();
        return saved;
    }
    internal bool SplitBindings() {return SaveBindings(ShortcutPlan.Expand(WorkspaceBindings),true);}
    internal bool ResetBindings() {return SaveBindings(VrWorkspaceRules.Defaults(),false);}
}
}
