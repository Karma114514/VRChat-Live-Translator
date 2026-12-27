using System;
using System.Drawing;
using System.Linq;

namespace VrLanguage {
internal sealed partial class VrPanel {
    bool keyAdvanced,keyResetPrompt,keyReplacePrompt,keyManual,keyListen;
    int keyOffset,keyFilter=-1;
    internal void StopDesktopCapture() {
        if(BindingDialog)LearnKeys(null);
        BindingDialog=false;
        workspaceInput.Reset();
    }
    void EndShortcutEdit() {
        if(keyListen)LearnKeys(null);
        keyListen=false;keyResetPrompt=false;keyReplacePrompt=false;
        workspaceEditAction=null;workspaceBinding=null;workspaceProblem="";
        workspaceInput.Reset();WorkspaceRefresh();
    }
    void BeginShortcutEdit(string action,bool listen) {
        if(BindingDialog||DesktopEditingKeys!=null&&DesktopEditingKeys())return;
        EndShortcutEdit();
        workspaceEditAction=action;
        var current=GetWorkspaceBinding(action);
        workspaceBinding=current!=null?current.Copy():new VrBinding {Gesture=2};
        keyManual=!listen;keyListen=listen;
        if(listen)ListenForKey();
    }
    void ListenForKey() {
        keyListen=true;keyManual=false;workspaceProblem="";keyReplacePrompt=false;
        LearnKeys(value=>{
            keyListen=false;
            if(value==null) {workspaceProblem=locale().Get("keyLearnOff");keyManual=true;}
            else {value.IdleOnly=workspaceBinding.IdleOnly;workspaceBinding=value;}
            WorkspaceRefresh();
        });
    }
    internal string ConflictMessage(ShortcutPlan plan) {
        var lang=locale();
        if(plan.Other==null)return "";
        if(plan.Multiple)return lang.Get("keyMany");
        var phase=plan.Overlap;
        string where=(phase&VrWorkspacePhase.Review)!=0?"keyStageReview":(phase&VrWorkspacePhase.Idle)!=0?
            "keyStageIdle":(phase&VrWorkspacePhase.Recording)!=0?"recordTool":"keyStageWorking";
        return lang.Get(where)+" · "+lang.Get("keyConflict",WorkspaceActionName(plan.Other));
    }
    internal string ShareMessage(string action,VrBinding value) {
        if(!VrWorkspaceRules.Valid(value))return "";
        foreach(string key in VrWorkspaceRules.Actions) {
            if(key==action||action=="main"&&VrWorkspaceRules.Main.Contains(key))continue;
            var other=GetWorkspaceBinding(key);
            if(other==null||!other.Keys.Intersect(value.Keys).Any())continue;
            if(other.Key==value.Key&&(other.Gesture==0&&value.Gesture==2||other.Gesture==2&&value.Gesture==0))
                return locale().Get("keyWait");
            if(other.Gesture==value.Gesture)
                return locale().Get("keyShared")+" · "+WorkspaceActionName(ReplyKeysLinked&&VrWorkspaceRules.Main.Contains(key)?"main":key);
        }
        return "";
    }
    internal string[] KeyActions(bool setup) {
        var actions=ReplyKeysLinked?new[]{"main"}.Concat(VrWorkspaceRules.Actions.Skip(3)):VrWorkspaceRules.Actions.AsEnumerable();
        if(setup)return actions.TakeWhile(a=>a!="conversation").ToArray();
        var ordered=actions.Where(a=>a!="mode").ToList();
        ordered.Insert(ordered.IndexOf("listen")+1,"mode");
        return ordered.ToArray();
    }
    internal string[] ButtonNames() {
        return Enumerable.Range(0,OvrRecordingBinding.Buttons.Length).Select(WorkspaceKeyName).ToArray();
    }
    internal static int[] AllowedGestures(int key) {
        return Enumerable.Range(0,VrWorkspaceRules.Gestures.Length)
            .Where(i=>OvrRecordingBinding.SupportsGesture(key,VrWorkspaceRules.Gestures[i])).ToArray();
    }
    internal static void ChangeKey(VrBinding value,int key) {
        value.Key=key;
        value.Partners=(value.Partners??new int[0]).Where(k=>k!=key).ToArray();
        if(!OvrRecordingBinding.SupportsGesture(key,VrWorkspaceRules.Gestures[value.Gesture]))
            value.Gesture=key>=10?5:2;
    }
    internal static void TogglePartner(VrBinding value,int key) {
        value.Partners=value.Partners.Contains(key)?value.Partners.Where(k=>k!=key).ToArray():value.Partners.Concat(new[]{key}).ToArray();
    }
    void ChoosePartners(Rectangle anchor) {
        var b=workspaceBinding;
        var keys=Enumerable.Range(0,10).Where(i=>i!=b.Key).ToArray();
        OpenWorkspaceChoices(keys.Select(k=>(b.Partners.Contains(k)?"✓  ":"＋  ")+WorkspaceKeyName(k))
            .Concat(new[]{locale().Get("done")}).ToArray(),i=>{
                if(i==keys.Length)return;
                int offset=workspaceChoiceOffset;
                TogglePartner(b,keys[i]);ChoosePartners(anchor);workspaceChoiceOffset=offset;
            },anchor);
    }
    void AcceptWorkspaceKey(int choice) {
        if(keyListen||workspaceEditAction==null)return;
        var action=workspaceEditAction;
        var plan=PlanBinding(action,choice==3?null:workspaceBinding);
        var next=choice==2?plan.Replace:choice==1?plan.Exchange:plan.Save;
        if(next!=null&&SaveBindings(next,action!="main"&&!ReplyKeysLinked))EndShortcutEdit();
        else {workspaceProblem=locale().Get(next==null?"keyChoose":"saveFailed");WorkspaceRefresh();}
    }
    void DrawWorkspaceShortcutEditor(Graphics g,DesktopTheme theme,int x,int width) {
        var lang=locale();
        var b=workspaceBinding;
        string action=workspaceEditAction;
        if(b==null)return;
        bool canClear=!VrWorkspaceRules.Required(action)&&action!="stop";
        int y=92,right=x+width;
        Label(g,WorkspaceActionName(action),labelFont,theme.Text,new Rectangle(x,y,width-338,44),false);
        WorkspaceButton(g,new Rectangle(right-333,y,160,44),lang.Get("keyLearn"),null,theme,ListenForKey,primary:!keyManual);
        WorkspaceButton(g,new Rectangle(right-165,y,165,44),lang.Get("keyManual"),null,theme,()=>{
            keyManual=true;keyListen=false;keyReplacePrompt=false;workspaceProblem="";LearnKeys(null);
        },primary:keyManual);
        y+=54;
        if(keyManual) {
            WorkspacePickerRow(g,x,y,width,lang.Get("ovrButton"),WorkspaceKeyName(b.Key),theme,anchor=>
                OpenWorkspaceChoices(ButtonNames(),i=>{ChangeKey(b,i);workspaceProblem="";keyReplacePrompt=false;},anchor));
            WorkspacePickerRow(g,x,y+54,width,lang.Get("ovrGesture"),lang.Get("ovrGesture_"+VrWorkspaceRules.Gestures[b.Gesture]),theme,anchor=>{
                var gestures=AllowedGestures(b.Key);
                OpenWorkspaceChoices(gestures.Select(i=>lang.Get("ovrGesture_"+VrWorkspaceRules.Gestures[i])).ToArray(),
                    i=>{b.Gesture=gestures[i];workspaceProblem="";keyReplacePrompt=false;},anchor);
            });
            if(b.Gesture==13)WorkspacePickerRow(g,x,y+108,width,lang.Get("ovrGesture_chord"),b.Partners.Length==0?
                lang.Get("keyManual"):String.Join(" + ",b.Partners.Select(WorkspaceKeyName)),theme,ChoosePartners);
            if(b.Gesture==7)WorkspaceRange(g,x,y+108,width,lang.Get("keyStrength"),theme,b.Threshold,25,95,65,
                i=>{b.Threshold=i;WorkspaceRefresh();});
        } else {
            var area=new Rectangle(x,y,width,98);
            Surface(g,area,theme.Result,theme.Border,12);
            Label(g,keyListen?lang.Get("keyWaiting"):BindingLabel(b),labelFont,theme.Text,Rectangle.Inflate(area,-14,-7),true);
            Label(g,lang.Get(keyListen?"keyLearnHelp":"keyManualHint"),rubyFont,theme.Muted,new Rectangle(x,y+104,width,45),true);
        }
        if(!keyListen&&VrWorkspaceRules.CanLimit(action)&&(keyAdvanced||b.IdleOnly))
            WorkspaceSwitchRow(g,x,310,width,lang.Get("keyIdle"),theme,b.IdleOnly,()=>{b.IdleOnly=!b.IdleOnly;keyReplacePrompt=false;WorkspaceRefresh();});
        var plan=PlanBinding(action,b);
        string problem=workspaceProblem;
        if(problem.Length==0&&!keyListen)problem=plan.Other!=null?ConflictMessage(plan):
            plan.Save==null?lang.Get("keyChoose"):ShareMessage(action,b);
        if(problem.Length>0)Label(g,problem,labelFont,theme.Text,new Rectangle(x,364,width,43),false);
        if(!keyListen&&plan.Exchange!=null)Label(g,WorkspaceActionName(plan.Other)+"   →   "+BindingLabel(plan.ExchangedBinding),
            rubyFont,theme.Muted,new Rectangle(x,407,width,40),false);
        if(!keyListen&&keyReplacePrompt&&plan.Replace!=null)Label(g,lang.Get("keyClear")+" · "+WorkspaceActionName(plan.Other),
            rubyFont,theme.Text,new Rectangle(x,445,width,40),false);
        WorkspaceButton(g,new Rectangle(x,489,102,46),lang.Get("cancel"),null,theme,EndShortcutEdit);
        if(keyListen)return;
        int left=x+110;
        if(canClear) {
            WorkspaceButton(g,new Rectangle(left,489,142,46),lang.Get("keyClear"),null,theme,()=>AcceptWorkspaceKey(3));
            left+=149;
        }
        if(plan.Replace!=null) WorkspaceButton(g,new Rectangle(left,489,166,46),lang.Get(keyReplacePrompt?"keyClear":"keyReplace"),null,theme,
            ()=>{if(keyReplacePrompt)AcceptWorkspaceKey(2);else {keyReplacePrompt=true;WorkspaceRefresh();}});
        bool swap=plan.Exchange!=null;
        if(plan.Save!=null||swap||plan.Replace==null)WorkspaceButton(g,new Rectangle(right-202,489,202,46),
            lang.Get(swap?"keyExchange":"save"),swap?"swap":null,theme,()=>AcceptWorkspaceKey(swap?1:0),
            plan.Save!=null||swap,true);
    }
    void DrawWorkspaceShortcuts(Graphics g,DesktopTheme theme,int x,int width,int y,bool setup) {
        var lang=locale();
        if(BindingDialog||DesktopEditingKeys!=null&&DesktopEditingKeys()) {
            Label(g,lang.Get("keyBusy"),labelFont,theme.Muted,new Rectangle(x,y,width,94),true);
            return;
        }
        if(workspaceEditAction!=null){DrawWorkspaceShortcutEditor(g,theme,x,width);return;}
        if(keyResetPrompt) {
            Label(g,lang.Get("keyResetAsk"),labelFont,theme.Text,new Rectangle(x,y,width,76),false);
            WorkspaceButton(g,new Rectangle(x,y+98,148,48),lang.Get("cancel"),null,theme,EndShortcutEdit);
            WorkspaceButton(g,new Rectangle(x+width-244,y+98,244,48),lang.Get("keyReset"),"undo",theme,
                ()=>{if(ResetBindings()){keyOffset=0;keyFilter=-1;EndShortcutEdit();}},primary:true);
            return;
        }
        if(!setup) {
            WorkspaceButton(g,new Rectangle(x,y,218,43),keyFilter<0?lang.Get("keySearchButton"):WorkspaceKeyName(keyFilter),"optionsDown",theme,
                ()=>OpenWorkspaceChoices(new[]{lang.Get("keyAllButtons")}.Concat(ButtonNames()).ToArray(),i=>{keyFilter=i-1;keyOffset=0;},
                    new Rectangle(x,y,218,43)));
            WorkspaceButton(g,new Rectangle(x+228,y,196,43),lang.Get("keyAdvanced"),"settings",theme,()=>{keyAdvanced=!keyAdvanced;keyOffset=0;WorkspaceRefresh();},primary:keyAdvanced);
            WorkspaceButton(g,new Rectangle(x+width-205,y,205,43),lang.Get("keyReset"),"undo",theme,()=>{keyResetPrompt=true;WorkspaceRefresh();});
            y+=51;
            if(keyAdvanced) {
                WorkspaceSwitchRow(g,x,y,width,lang.Get("keyLinked"),theme,ReplyKeysLinked,()=>{
                    if(ReplyKeysLinked)SplitBindings();else BeginShortcutEdit("main",false);
                });
                y+=56;
            }
        } else {
            WorkspaceButton(g,new Rectangle(x+width-306,21,179,45),lang.Get("keyReset"),"undo",theme,()=>{keyResetPrompt=true;WorkspaceRefresh();});
        }
        var actions=KeyActions(setup);
        if(!setup&&keyFilter>=0)actions=actions.Where(a=>{var v=GetWorkspaceBinding(a);return v!=null&&v.Keys.Contains(keyFilter);}).ToArray();
        const int row=57;
        int pageSize=setup?6:keyAdvanced?5:6;
        int offset=setup?0:Math.Min(keyOffset,Math.Max(0,(actions.Length-1)/pageSize*pageSize));
        if(!setup)keyOffset=offset;
        for(int index=offset;index<Math.Min(actions.Length,offset+pageSize);index++) {
            string id=actions[index];
            var b=GetWorkspaceBinding(id);
            bool main=id=="main";
            var area=new Rectangle(x,y,width,row-4);
            Surface(g,area,main?theme.Result:theme.Panel,theme.Border,9);
            var text=new Rectangle(x+13,y,width-295,main||b!=null&&b.IdleOnly?27:area.Height);
            Label(g,WorkspaceActionName(id),labelFont,theme.Text,text,false);
            if(text.Height==27)Label(g,lang.Get(main?"keySteps":"keyIdle"),rubyFont,theme.Muted,new Rectangle(text.X,y+26,text.Width,26),false);
            var trigger=new Rectangle(area.Right-276,y+4,270,45);
            string desc=BindingLabel(b);
            if(b!=null&&!VrText.CaptionFits(g,desc,labelFont,Rectangle.Inflate(trigger,-10,0)))desc=b.Gesture==13?
                lang.Get("ovrGesture_chord")+" ×"+b.Keys.Count():lang.Get("ovrButton")+" "+(b.Key+1)+" · "+lang.Get("ovrGesture_"+VrWorkspaceRules.Gestures[b.Gesture]);
            WorkspaceButton(g,trigger,desc,"optionsDown",theme,null,primary:main);
            workspaceControls.Add(new WorkspaceControl {Area=area,Invoke=()=>BeginShortcutEdit(id,true),Hint=BindingLabel(b)});
            y+=row;
        }
        if(!setup&&actions.Length==0)Label(g,lang.Get("keyNone"),labelFont,theme.Muted,new Rectangle(x,y,width,54),true);
        if(!setup&&actions.Length>pageSize) {
            int bar=485;
            WorkspaceButton(g,new Rectangle(x,bar,62,47),"","optionsLeft",theme,()=>{keyOffset=offset-pageSize;WorkspaceRefresh();},offset>0);
            Label(g,(offset/pageSize+1)+" / "+((actions.Length+pageSize-1)/pageSize),labelFont,theme.Muted,new Rectangle(x+62,bar,width-124,47),true);
            WorkspaceButton(g,new Rectangle(x+width-62,bar,62,47),"","optionsRight",theme,()=>{keyOffset=offset+pageSize;WorkspaceRefresh();},offset+pageSize<actions.Length);
        }
    }
}
}
