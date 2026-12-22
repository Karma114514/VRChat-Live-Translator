using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace VrLanguage {
internal sealed partial class VrPanel {
    const int WorkspaceStart=200,WorkspaceFeed=580;
    static readonly Rectangle feedView=new Rectangle(19,77,826,394),feedRail=new Rectangle(851,79,9,391);
    static readonly Rectangle workspaceClose=new Rectangle(807,15,49,46);
    readonly VrWorkspaceInput workspaceInput=new VrWorkspaceInput();
    readonly VrWorkspaceSample[] workspaceSamples=new VrWorkspaceSample[12];
    readonly List<WorkspaceControl> workspaceControls=new List<WorkspaceControl>();
    readonly List<WorkspaceLine> workspaceLines=new List<WorkspaceLine>();
    internal Func<Action<Settings>,bool> SaveWorkspace;
    internal Action<int,PairLanguage> WorkspaceLanguage;
    internal Action WorkspaceSwap,WorkspaceVoiceCable,WorkspaceToggleConversation;
    internal Action<bool> WorkspaceHandsFree;
    internal Func<VrWorkspacePhase> WorkspacePhase;
    internal Action<string> WorkspaceShortcut;
    internal Func<VrHistoryEntry,bool,string> WorkspaceSend;
    internal Func<VrHistoryEntry,bool> WorkspaceVoiceAvailable;
    internal Action<VrHistoryEntry> WorkspaceRead;
    internal Func<List<InputDevice>> WorkspaceMicrophones=Recorder.Devices;
    internal bool WorkspacePageOpen {get {return SaveWorkspace!=null&&(!settings().VrWorkspaceConfigured||workspaceSettings||workspaceDetail!=null);}}
    // Browsing settings does not suspend a conversation. Calibration owns the preview.
    internal bool WorkspaceConversationReady {
        get {return (SaveWorkspace==null||settings().VrWorkspaceConfigured)&&workspaceCaptionDraft==null&&calibrationDraft==null;}
    }
    internal bool WorkspaceKeysReady {
        get {return WorkspaceConversationReady&&workspaceEditAction==null&&!placement.Editing;}
    }
    bool UsesWorkspace(VrOverlayFrame frame) {
        return SaveWorkspace!=null;
    }
    bool workspaceSettings,workspaceBrowsing,workspaceDrag,workspaceTrackDrag,workspaceHidden;
    int workspaceStep,workspaceTab,workspaceSelected=-1,workspaceRevision=-1,workspaceTopEntry=-1,workspaceHeight;
    int workspacePointerY,workspacePressEntry=-1,workspaceDragDistance,workspacePressedSerial=-1,workspaceSerial;
    bool copyDrawer,conversationDrawer,recordDrawer;
    long recordOpened=-300;
    void SetRecordDrawer(bool show) {
        recordDrawer=show;
        if(show){copyDrawer=conversationDrawer=false;recordOpened=MotionTween.Enabled?clock.ElapsedMilliseconds:-300;}
        workspaceControls.Clear();WorkspaceRefresh();
    }
    internal Action<bool,string> SelectRecordingMode;
    long workspaceAccess,workspaceAnimationAt=-300;
    float workspaceScroll;
    string workspaceEditAction;
    VrBinding workspaceBinding;
    string workspaceProblem="";
    string[] workspaceChoices;
    Action<int> workspaceChoose;
    int workspaceChoiceOffset;
    Rectangle workspaceChoiceAnchor,workspaceDrawerBounds;
    VrCaptionProfile workspaceCaptionDraft;
    VrCaptureGeometry captionLeftEye,captionRightEye;
    VrCaptionProfile CaptureCaptionPosition {get {return settings().VrCaptionPosition??defaultCaptionPosition;}}
    static readonly VrCaptionProfile defaultCaptionPosition=new VrCaptionProfile();
    string workspaceDetail,workspaceDetailTitle;
    float workspaceDetailScroll;
    int workspaceDetailHeight;
    bool workspaceDetailCanCopy;
    static readonly string[,] WorkspaceTabs={{"General","通用"},{"Listening","听译"},{"Screenshots","截图"},{"Shortcuts","快捷键"},{"Appearance","外观"}};
    static readonly string[] WorkspaceTabIcons={"settings","listen","capture","controller","appearance"};
    static readonly string[,] WorkspaceSteps={{"Microphone","录音设备"},{"Listening","听译"},
        {"Subtitle position","字幕校准"},{"Subtitle options","字幕选项"},{"Voice output","语音译文"},
        {"Screenshot framing","截图校准"},{"Screenshot options","截图选项"},{"Shortcuts","快捷键"}};
    const int SetupMic=0,SetupListen=1,SetupCaptionPosition=2,SetupCaptions=3,SetupVoice=4,SetupFraming=5,SetupScreenshots=6,SetupKeys=7;
    sealed class WorkspaceControl {
        internal Rectangle Area;
        internal Action Invoke;
        internal string Hint;
        internal int Entry;
    }
    sealed class WorkspaceLine {
        internal VrHistoryEntry Entry;
        internal int Top,Height;
        internal bool Focused;
    }
    Dictionary<string,VrBinding> WorkspaceBindings {get {return settings().VrBindings??workspaceDefaultBindings;}}
    static readonly Dictionary<string,VrBinding> workspaceDefaultBindings=VrWorkspaceRules.Defaults();
    internal void WorkspaceRefresh() {workspaceSerial++;updateNeeded=true;}
    bool ChangeWorkspace(Action<Settings> change) {
        bool saved=SaveWorkspace!=null&&SaveWorkspace(change);
        if(!saved) {hint=locale().Get("saveFailed");hintUntil=clock.ElapsedMilliseconds+2500;}
        WorkspaceRefresh();
        return saved;
    }
    internal void OpenWorkspaceSetup() {
        workspaceSettings=true;workspaceStep=0;workspaceTab=0;
        ChangeWorkspace(s=>s.VrWorkspaceConfigured=false);
    }
    void OpenWorkspaceSettings() {
        workspaceSettings=true;workspaceTab=0;workspaceEditAction=null;workspaceChoices=null;workspaceCaptionDraft=null;WorkspaceRefresh();
    }
    void CloseWorkspaceSettings() {
        if(!settings().VrWorkspaceConfigured)return;
        workspaceSettings=false;workspaceEditAction=null;workspaceChoices=null;workspaceCaptionDraft=null;WorkspaceRefresh();
    }
    void OpenWorkspaceDetail(string title,string text,bool canCopy=false) {
        workspaceDetailTitle=title;
        workspaceDetail=text;
        workspaceDetailCanCopy=canCopy;
        workspaceDetailScroll=0;workspaceDetailHeight=0;pressed=0;
        WorkspaceRefresh();
    }
    void DrawWorkspaceDetail(Graphics g,DesktopTheme theme) {
        Label(g,workspaceDetailTitle,titleFont,theme.Text,new Rectangle(21,15,745,46),false);
        WorkspaceButton(g,workspaceClose,"","clear",theme,()=>{
            workspaceDetail=null;workspaceAccess=clock.ElapsedMilliseconds;WorkspaceRefresh();
        },tooltip:Word("Back","返回"));
        Surface(g,feedView,theme.Panel,theme.Border,11);
        var content=Rectangle.Inflate(feedView,-14,-10);
        workspaceDetailHeight=VrText.Measure(g,workspaceDetail,buttonFont,content.Width).Height+20;
        workspaceDetailScroll=Math.Max(0,Math.Min(WorkspaceScrollMax,workspaceDetailScroll));
        var clip=g.Save();g.SetClip(content);
        VrText.Draw(g,workspaceDetail,buttonFont,new Rectangle(content.X,content.Y-(int)workspaceDetailScroll,
            content.Width,VrText.MaxTextHeight),theme.Text,VrText.Wrapped);
        g.Restore(clip);
        DrawWorkspaceRail(g,theme);
        if(workspaceDetailCanCopy) {
            WorkspaceButton(g,new Rectangle(19,485,156,43),Word("Copy full text","复制全文"),"copy",theme,()=>{
                try {System.Windows.Forms.Clipboard.SetText(workspaceDetail);}
                catch(System.Runtime.InteropServices.ExternalException){WorkspaceFeedback(locale().Get("autoCopyBusy"));}
            });
        }
   }
    string WorkspaceSnippet(Graphics g,string value,Font font,Rectangle area) {
        if(String.IsNullOrEmpty(value))return "";
        string line=value.Replace("\r"," ").Replace("\n"," ");
        if(VrText.CaptionFits(g,line,font,area))return line;
        int[] elements=System.Globalization.StringInfo.ParseCombiningCharacters(line);
        int low=0,high=elements.Length-1;
        while(low<high) {
            int next=(low+high+1)/2;
            if(VrText.CaptionFits(g,line.Substring(0,elements[next]),font,area))low=next;
            else high=next-1;
        }
        return line.Substring(0,elements[low]).TrimEnd();
    }
    void OpenWorkspaceChoices(string[] values,Action<int> select,Rectangle anchor=default(Rectangle)) {
        workspaceChoiceAnchor=anchor;
        workspaceChoices=values;workspaceChoose=select;workspaceChoiceOffset=0;WorkspaceRefresh();
    }
    void CloseWorkspaceChoices() {
        workspaceChoices=null;workspaceChoose=null;workspaceControls.Clear();WorkspaceRefresh();
    }
    void DrawWorkspaceDismiss(Rectangle area,Action dismiss) {
        workspaceDrawerBounds=area;
        workspaceControls.Clear();
        workspaceControls.Add(new WorkspaceControl {Invoke=dismiss});
    }
    static Rectangle WorkspaceDrawerArea(Rectangle anchor,int count,out int pageSize) {
        const int padding=9,row=43,pager=42,maxRows=5;
        int below=Height-anchor.Bottom-12,above=anchor.Top-12;
        int desired=Math.Max(1,Math.Min(maxRows,count));
        int needed=padding*2+row*desired+(count>desired?pager:0);
        int minimum=Math.Min(2,desired);
        int minimumHeight=padding*2+row*minimum+(count>minimum?pager:0);
        bool downward=below>=minimumHeight||below>=above;
        int available=downward?below:above;
        pageSize=available>=needed?desired:Math.Max(1,Math.Min(desired,(available-padding*2-pager)/row));
        int height=padding*2+pageSize*row+(count>pageSize?pager:0);
        int width=Math.Max(304,anchor.Width);
        int left=Math.Max(8,Math.Min(Width-width-8,anchor.Right-width));
        return new Rectangle(left,downward?anchor.Bottom+4:anchor.Top-height-4,width,height);
    }
    void DrawWorkspaceChoices(Graphics g,DesktopTheme theme) {
        bool anchored=!workspaceChoiceAnchor.IsEmpty;
        int pageSize=7;
        Rectangle menuArea=anchored?WorkspaceDrawerArea(workspaceChoiceAnchor,workspaceChoices.Length,out pageSize):new Rectangle(189,80,502,408);
        if(anchored) DrawWorkspaceDismiss(menuArea,CloseWorkspaceChoices);
        Surface(g,menuArea,theme.Panel,theme.Border,14);
        int inset=anchored?9:15,left=menuArea.X+inset,right=menuArea.Right-inset,footer=menuArea.Bottom-43;
        if(workspaceChoices.Length==0) {
            Label(g,locale().Get("vrDrawerEmpty"),labelFont,theme.Muted,Rectangle.Inflate(menuArea,-inset,0),true);
            if(anchored)return;
        }
        for(int i=0;i<Math.Min(pageSize,workspaceChoices.Length-workspaceChoiceOffset);i++) {
            int index=workspaceChoiceOffset+i;
            string caption=workspaceChoices[index];
            int y=menuArea.Y+(anchored?9:12)+i*(anchored?43:48);
            var area=new Rectangle(left,y,right-left,anchored?38:43);
            bool longCaption=!VrText.CaptionFits(g,caption,labelFont,Rectangle.Inflate(area,-6,0));
            if(longCaption)area.Width-=48;
            WorkspaceButton(g,area,longCaption?WorkspaceSnippet(g,caption,labelFont,Rectangle.Inflate(area,-6,0)):caption,null,theme,()=>{
                var action=workspaceChoose;
                CloseWorkspaceChoices();
                action(index);WorkspaceRefresh();
            });
            if(longCaption)WorkspaceButton(g,new Rectangle(right-44,y,44,area.Height),"","shotText",theme,
                ()=>OpenWorkspaceDetail(Word("Full name","完整名称"),caption),tooltip:Word("Show full name","查看完整名称"));
        }
        if(anchored) {
            if(workspaceChoices.Length<=pageSize)return;
            int current=workspaceChoiceOffset/pageSize+1,total=(workspaceChoices.Length+pageSize-1)/pageSize;
            WorkspaceButton(g,new Rectangle(left,footer,56,33),"","optionsLeft",theme,
                ()=>{workspaceChoiceOffset-=pageSize;WorkspaceRefresh();},current>1,tooltip:locale().Get("vrDrawerPrevious"));
            Label(g,current+" / "+total,rubyFont,theme.Muted,new Rectangle(left+65,footer,right-left-130,33),true);
            WorkspaceButton(g,new Rectangle(right-56,footer,56,33),"","optionsRight",theme,
                ()=>{workspaceChoiceOffset+=pageSize;WorkspaceRefresh();},current<total,tooltip:locale().Get("vrDrawerNext"));
            return;
        }
        int nav=Math.Min(115,(right-left-14)/3);
        WorkspaceButton(g,new Rectangle(left,footer,nav,36),Word("Previous","上一页"),null,theme,
            ()=>{workspaceChoiceOffset=Math.Max(0,workspaceChoiceOffset-pageSize);WorkspaceRefresh();},workspaceChoiceOffset>0);
        WorkspaceButton(g,new Rectangle(left+nav+7,footer,nav,36),Word("Next","下一页"),null,theme,
            ()=>{workspaceChoiceOffset+=pageSize;WorkspaceRefresh();},workspaceChoiceOffset+pageSize<workspaceChoices.Length);
        WorkspaceButton(g,new Rectangle(right-nav,footer,nav,36),locale().Get("cancel"),null,theme,CloseWorkspaceChoices);
    }
    internal string WorkspaceActionName(string name) {
        switch(name) {
            case "mode":return locale().Get("recordMode");
            case "record":return locale().Get("recordTool");
            case "confirm":return Word("Confirm send","确认发送");
            case "redo":return locale().Get("replySpeakAgain");
            case "revise":return locale().Get("vrReplyRevise");
            case "cancel":return locale().Get("vrReplyCancel");
            case "conversation":return Word("Toggle conversation","切换对话模式");
            case "listen":return locale().Get("listenTitle");
            case "full":return locale().Get("vrCaptureFull");
            case "region":return locale().Get("vrCapturePartial");
            case "text":return Word("Send focused translation","发送聚焦译文");
            case "voice":return Word("Send focused voice","发送聚焦语音");
            default:return Word("Show / hide panel","显示 / 隐藏面板");
        }
    }
    internal string WorkspaceKeyName(int key) {
        string name=OvrRecordingBinding.Buttons[key];
        return key<6?name:locale().Get(name);
    }
    internal string WorkspaceBindingLabel(string action) {
        VrBinding binding;
        if(!WorkspaceBindings.TryGetValue(action,out binding)||!VrWorkspaceRules.Valid(binding)) return Word("Unassigned","未设置");
        string keys=String.Join(" + ",binding.Keys.Distinct().Select(WorkspaceKeyName));
        return keys+(binding.Gesture==0?" ×2":binding.Gesture==1?"": " · "+locale().Get("ovrGesture_"+VrWorkspaceRules.Gestures[binding.Gesture]));
    }
    void WorkspaceButton(Graphics g,Rectangle area,string caption,string icon,DesktopTheme theme,Action action,
        bool enabled=true,bool primary=false,string tooltip=null,int entry=0,bool quiet=false,Font captionFont=null) {
        Color fill=primary&&enabled?theme.Primary:theme.Button;
        Color color=enabled?(primary?theme.OnPrimary:quiet?theme.Muted:theme.Text):theme.Disabled;
        var font=captionFont??labelFont;
        if(!quiet||primary) Surface(g,area,fill,theme.Border,9);
        if(icon!=null&&caption.Length>0&&!VrText.CaptionFits(g,caption,font,
            Rectangle.FromLTRB(area.Left+43,area.Top,area.Right-6,area.Bottom))) icon=null;
        bool trailing=icon=="optionsDown"&&caption.Length>0;
        if(icon!=null) {
            var image=caption.Length==0?area:new Rectangle(trailing?area.Right-37:area.X+5,area.Y,34,area.Height);
            var pose=g.Save();
            g.TranslateTransform(image.Left+image.Width/2f,image.Top+image.Height/2f);
            g.ScaleTransform(1.45f,1.45f);
            using(var pen=new Pen(color,1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
                UiGlyph.Draw(g,pen,icon);
            g.Restore(pose);
        }
        if(caption.Length!=0) {
            var text=Rectangle.FromLTRB(area.Left+(trailing?12:icon==null?6:43),area.Top,area.Right-(trailing?37:6),area.Bottom);
            Label(g,caption,font,color,text,icon==null);
        }
        if(action!=null||tooltip!=null) workspaceControls.Add(new WorkspaceControl {Area=area,Invoke=enabled?action:null,Hint=tooltip,Entry=entry});
    }
    void WorkspaceRow(Graphics g,int x,int y,int width,string name,string value,DesktopTheme theme,Action action,string glyph=null) {
        Surface(g,new Rectangle(x,y,width,50),theme.Panel,theme.Border,8);
        Label(g,name,labelFont,theme.Text,new Rectangle(x+12,y,Math.Max(60,width-247),50),false);
        var area=new Rectangle(x+width-228,y+5,216,40);
        if(VrText.CaptionFits(g,value,labelFont,Rectangle.Inflate(area,-6,0))) WorkspaceButton(g,area,value,glyph,theme,action);
        else {
            area.Width-=47;
            WorkspaceButton(g,area,WorkspaceSnippet(g,value,labelFont,Rectangle.Inflate(area,-6,0)),null,theme,action);
            WorkspaceButton(g,new Rectangle(area.Right+5,area.Y,42,area.Height),"","shotText",theme,
                ()=>OpenWorkspaceDetail(name,value),tooltip:Word("Show full value","查看完整内容"));
        }
    }
    void WorkspacePickerRow(Graphics g,int x,int y,int width,string name,string value,DesktopTheme theme,Action<Rectangle> open) {
        var anchor=new Rectangle(x+width-228,y+5,216,40);
        WorkspaceRow(g,x,y,width,name,value,theme,()=>open(anchor),"optionsDown");
    }
    void WorkspaceSwitchRow(Graphics g,int x,int y,int width,string label,DesktopTheme theme,bool enabled,Action action) {
        Surface(g,new Rectangle(x,y,width,50),theme.Panel,theme.Border,8);
        Label(g,label,labelFont,theme.Text,new Rectangle(x+12,y,width-145,50),false);
        var area=new Rectangle(x+width-120,y+5,108,40);
        SwitchButton(g,area,enabled?Word("On","开"):Word("Off","关"),enabled,theme,compact:true);
        workspaceControls.Add(new WorkspaceControl {Area=area,Invoke=action,Hint=label});
    }
    void DrawWorkspaceShortcutEditor(Graphics g,DesktopTheme theme,int x,int width) {
        int y=123;
        Label(g,WorkspaceActionName(workspaceEditAction),titleFont,theme.Text,new Rectangle(x,y-42,width,40),false);
        WorkspaceRow(g,x,y,width,locale().Get("ovrButton"),WorkspaceKeyName(workspaceBinding.Key),theme,
            ()=>OpenWorkspaceChoices(OvrRecordingBinding.Buttons.Select((_,i)=>WorkspaceKeyName(i)).ToArray(),i=>{
                workspaceBinding.Key=i;
                if(!OvrRecordingBinding.SupportsGesture(i,VrWorkspaceRules.Gestures[workspaceBinding.Gesture]))
                    workspaceBinding.Gesture=i>=10?5:1;
                workspaceBinding.Partners=new int[0];workspaceProblem="";
            }));
        WorkspaceRow(g,x,y+56,width,locale().Get("ovrGesture"),locale().Get("ovrGesture_"+VrWorkspaceRules.Gestures[workspaceBinding.Gesture]),theme,()=>{
            var actions=Enumerable.Range(0,VrWorkspaceRules.Gestures.Length).Where(i=>
                OvrRecordingBinding.SupportsGesture(workspaceBinding.Key,VrWorkspaceRules.Gestures[i])).ToArray();
            OpenWorkspaceChoices(actions.Select(i=>locale().Get("ovrGesture_"+VrWorkspaceRules.Gestures[i])).ToArray(),i=>{
                workspaceBinding.Gesture=actions[i];workspaceProblem="";
            });
        });
        if(workspaceBinding.Gesture==13) WorkspaceRow(g,x,y+112,width,Word("Combination keys","组合键"),
            (workspaceBinding.Partners??new int[0]).Length==0?Word("Choose keys","选择按键"):
                String.Join(" + ",workspaceBinding.Partners.Select(WorkspaceKeyName)),theme,()=>{
            var keys=Enumerable.Range(0,10).Where(i=>i!=workspaceBinding.Key).ToArray();
            Action show=null;
            show=()=>OpenWorkspaceChoices(keys.Select(i=>(workspaceBinding.Partners.Contains(i)?"✓   ":"＋   ")+WorkspaceKeyName(i))
                .Concat(new[]{locale().Get("done")}).ToArray(),i=>{
                    if(i==keys.Length)return;
                    int k=keys[i];
                    workspaceBinding.Partners=workspaceBinding.Partners.Contains(k)?workspaceBinding.Partners.Where(p=>p!=k).ToArray():
                        workspaceBinding.Partners.Concat(new[]{k}).ToArray();
                    show();
                });
            show();
        });
        if(workspaceBinding.Gesture==7) WorkspaceRow(g,x,y+112,width,Word("Trigger threshold","触发力度"),
            workspaceBinding.Threshold+"%",theme,()=>OpenWorkspaceChoices(Enumerable.Range(5,15).Select(i=>i*5+"%").ToArray(),
                i=>workspaceBinding.Threshold=25+i*5));
        if(workspaceProblem.Length>0) Label(g,workspaceProblem,labelFont,theme.Text,new Rectangle(x,299,width,45),false);
        WorkspaceButton(g,new Rectangle(x,388,117,43),Word("Back","返回"),null,theme,()=>{workspaceEditAction=null;WorkspaceRefresh();});
        WorkspaceButton(g,new Rectangle(x+125,388,122,43),Word("Clear binding","清除绑定"),null,theme,()=>SaveWorkspaceBinding(null));
        WorkspaceButton(g,new Rectangle(x+width-168,388,168,43),locale().Get("save"),null,theme,()=>SaveWorkspaceBinding(workspaceBinding),primary:true);
    }
    void SaveWorkspaceBinding(VrBinding value) {
        workspaceProblem=StoreWorkspaceBinding(workspaceEditAction,value);
        if(workspaceProblem.Length==0)workspaceEditAction=null;
    }
    internal VrBinding GetWorkspaceBinding(string action) {
        VrBinding binding;
        return WorkspaceBindings.TryGetValue(action,out binding)&&VrWorkspaceRules.Valid(binding)?binding:null;
    }
    internal string StoreWorkspaceBinding(string action,VrBinding value) {
        if(value==null&&(action=="confirm"||action=="redo"||action=="cancel"))
            return Word("This shortcut is required. Choose another key.","此快捷键必须保留，请选择另一个键位。");
        if(value!=null&&!VrWorkspaceRules.Valid(value))
            return Word("Choose a supported key and action.","请选择有效的按键和动作，组合键至少需要两个键。");
        string conflict=value==null?null:VrWorkspaceRules.Conflict(WorkspaceBindings,action,value);
        if(conflict!=null) return Word("Conflicts with ","此键与「")+WorkspaceActionName(conflict)+Word(".","」冲突。");
        return ChangeWorkspace(config=>{
            var values=new Dictionary<string,VrBinding>(config.VrBindings??VrWorkspaceRules.Defaults());
            if(value==null) values.Remove(action);
            else values[action]=value;
            if(action=="redo"||action=="confirm"||action=="cancel"||action=="record")
                config.VrGuidedReplies=0;
            config.VrBindings=values;
        })?"":locale().Get("saveFailed");
    }
    void DrawWorkspaceShortcuts(Graphics g,DesktopTheme theme,int x,int width,int y,bool setup) {
        if(workspaceEditAction!=null) {DrawWorkspaceShortcutEditor(g,theme,x,width);return;}
        var actions=setup?new[]{"record","confirm","redo","cancel","revise"}:VrWorkspaceRules.Actions;
        int columns=setup?1:2,cell=(width-(columns-1)*10)/columns;
        for(int i=0;i<actions.Length;i++) {
            string action=actions[i];
            int left=x+(i%columns)*(cell+10),top=y+(i/columns)*(setup?53:52);
            var area=new Rectangle(left,top,cell,48);
            Surface(g,area,theme.Panel,theme.Border,8);
            int buttonWidth=setup?175:106;
            Label(g,WorkspaceActionName(action),labelFont,theme.Text,new Rectangle(left+10,top,cell-buttonWidth-17,48),false);
            var buttonArea=new Rectangle(area.Right-buttonWidth-5,top+4,buttonWidth,40);
            string shortcut=WorkspaceBindingLabel(action);
            VrBinding assigned;
            string trigger=shortcut;
            if(!VrText.CaptionFits(g,shortcut,labelFont,Rectangle.Inflate(buttonArea,-6,0))&&
                WorkspaceBindings.TryGetValue(action,out assigned)&&VrWorkspaceRules.Valid(assigned)) {
                trigger=assigned.Gesture==13?assigned.Keys.Distinct().Count()+Word(" keys"," 键组合"):
                    Word("Assigned","已设置");
            }
            WorkspaceButton(g,buttonArea,trigger,null,theme,()=>{
                VrBinding binding=GetWorkspaceBinding(action);
                workspaceBinding=binding!=null?new VrBinding {Key=binding.Key,
                    Gesture=binding.Gesture,Partners=(binding.Partners??new int[0]).ToArray(),Threshold=binding.Threshold}:new VrBinding {Gesture=1};
                workspaceEditAction=action;workspaceProblem="";WorkspaceRefresh();
            },tooltip:shortcut);
        }
        int footer=y+(int)Math.Ceiling(actions.Length/(double)columns)*(setup?53:52)+4;
        if(!setup) WorkspaceSwitchRow(g,x,footer,width,Word("Conversation mode","对话模式"),theme,settings().VrReplyDirect,WorkspaceToggleConversation);
    }
    string CountLabel(int value) {return value==0?Word("Immediately","立即截图"):value+Word(" s"," 秒");}
    void PickWorkspaceMicrophone(Rectangle anchor) {
        var devices=WorkspaceMicrophones().Where(d=>VoiceSendRules.IsSafeAutomaticInput(d.Name)).ToArray();
        OpenWorkspaceChoices(devices.Select(device=>device.Name).ToArray(),i=>{
            var selected=devices[i];
            var current=Recorder.FindDevice(WorkspaceMicrophones(),selected.Id,selected.Name);
            if(current==null) {WorkspaceFeedback(locale().Get("microphoneUnavailable"));return;}
            ChangeWorkspace(s=>{s.DeviceId=current.Id;s.DeviceName=current.Name;});
        },anchor);
    }
    void PickWorkspaceDisplay(Rectangle anchor) {
        OpenWorkspaceChoices(ListenPreferences.DisplayKeys.Select(key=>locale().Get(key)).ToArray(),
            i=>ChangeWorkspace(s=>s.ListenDisplay=ListenPreferences.Displays[i]),anchor);
    }
    void PickWorkspaceListenSource(Rectangle anchor) {
        bool isolated=ListenCapture.WindowsBuild>=ListenCapture.MinProcessBuild;
        var options=isolated?new[]{"VRChat",locale().Get("listenProgram"),locale().Get("listenDevice")}:
            new[]{locale().Get("listenDevice")};
        OpenWorkspaceChoices(options,index=>{
            int mode=isolated?index:2;
            if(mode==0) ChangeWorkspace(s=>{s.ListenMode="vrchat";s.ListenProcess=s.ListenDevice="";});
            else if(mode==1) {
                var values=ListenCapture.Processes();
                OpenWorkspaceChoices(values,i=>ChangeWorkspace(s=>{
                    s.ListenMode="process";s.ListenProcess=System.IO.Path.GetFileNameWithoutExtension(values[i]);s.ListenDevice="";
                }),anchor);
            } else {
                var values=ListenCapture.Outputs();
                OpenWorkspaceChoices(values.Select(item=>item.Name).ToArray(),i=>ChangeWorkspace(s=>{
                    s.ListenMode="device";s.ListenProcess="";s.ListenDevice=values[i].Id;
                }),anchor);
            }
        },anchor);
    }
    internal void OpenWorkspaceCalibration(bool screenshots) {
        CloseWorkspaceChoices();
        if(historyOpen) SetHistoryOpen(false);
        workspaceHidden=false;
        if(!settings().VrWorkspaceConfigured) {
            workspaceStep=screenshots?SetupFraming:SetupCaptionPosition;
        } else {
            OpenWorkspaceSettings();
            workspaceTab=screenshots?2:1;
        }
        if(screenshots) OpenCalibration();
        else {
            if(capturePanelText!=null) CloseCapture();
            workspaceCaptionDraft=CaptureCaptionPosition.Copy();
            captionLeftEye=captionRightEye=null;
            if(runtime!=null) try {
                captionLeftEye=runtime.CaptureGeometry(0);captionRightEye=runtime.CaptureGeometry(1);
            } catch(InvalidOperationException) {captionLeftEye=captionRightEye=null;}
            catch(System.Runtime.InteropServices.ExternalException) {captionLeftEye=captionRightEye=null;}
            FitCaptionVertical(workspaceCaptionDraft,0);
        }
        WorkspaceRefresh();
    }
    void FitCaptionVertical(VrCaptionProfile profile,int change) {
        int minimum,maximum;
        profile.VerticalLimits(captionLeftEye,captionRightEye,out minimum,out maximum);
        profile.Vertical=VrCaptionProfile.Clamp(profile.Vertical+change,minimum,maximum);
    }
    void DrawCaptionCalibration(Graphics g,DesktopTheme theme) {
        var draft=workspaceCaptionDraft;
        Label(g,locale().Get("vrCaptionAlign"),titleFont,theme.Text,new Rectangle(38,25,720,52),false);
        Label(g,locale().Get("vrCaptionSampleHelp"),
            labelFont,theme.Muted,new Rectangle(38,77,802,48),false);
        var labels=new[]{Word("Horizontal","水平位置"),Word("Vertical","竖直位置"),Word("Size","大小"),Word("Opacity","不透明度")};
        var values=new[]{draft.Horizontal,draft.Vertical,draft.Scale,draft.Opacity};
        var edits=new Action<int>[] {
            delta=>{draft.Horizontal=VrCaptionProfile.Clamp(draft.Horizontal+delta*2,-25,25);FitCaptionVertical(draft,0);},
            delta=>FitCaptionVertical(draft,delta*5),
            delta=>{draft.Scale=VrCaptionProfile.Clamp(draft.Scale+delta*5,65,135);FitCaptionVertical(draft,0);},
            delta=>draft.Opacity=VrCaptionProfile.Clamp(draft.Opacity+delta*5,25,100)
        };
        for(int i=0;i<labels.Length;i++) {
            int top=134+i*71;
            var adjust=edits[i];
            Surface(g,new Rectangle(38,top,802,58),theme.Panel,theme.Border,8);
            Label(g,labels[i],labelFont,theme.Text,new Rectangle(52,top,480,58),false);
            Label(g,values[i]+(i<2?" cm":"%"),labelFont,theme.Text,new Rectangle(627,top,104,58),true);
            WorkspaceButton(g,new Rectangle(561,top+6,62,46),"−",null,theme,()=>{adjust(-1);WorkspaceRefresh();});
            WorkspaceButton(g,new Rectangle(733,top+6,91,46),"+",null,theme,()=>{adjust(1);WorkspaceRefresh();});
        }
        WorkspaceButton(g,new Rectangle(38,484,140,45),locale().Get("cancel"),null,theme,()=>{workspaceCaptionDraft=null;WorkspaceRefresh();});
        WorkspaceButton(g,new Rectangle(184,484,170,45),locale().Get("vrCalibrationReset"),null,theme,
            ()=>{workspaceCaptionDraft=new VrCaptionProfile();WorkspaceRefresh();});
        WorkspaceButton(g,new Rectangle(676,484,164,45),locale().Get("save"),null,theme,()=>{
            var saved=draft.Copy();saved.Completed=true;
            if(ChangeWorkspace(s=>s.VrCaptionPosition=saved)) workspaceCaptionDraft=null;
        },enabled:runtime!=null,primary:true);
    }
    bool WorkspaceCaptureCalibrated {
        get {return runtime==null?false:settings().GetCaptureProfile(runtime.CaptureDevice).Completed;}
    }
    bool WorkspaceSetupNeedsConfiguration(VrOverlayFrame frame) {
        switch(workspaceStep) {
            case SetupMic:return settings().DeviceId<0||String.IsNullOrWhiteSpace(settings().DeviceName);
            case SetupCaptionPosition:return !CaptureCaptionPosition.Completed;
            case SetupVoice:return !frame.CanConfigureAutoVoice;
            case SetupFraming:return !WorkspaceCaptureCalibrated;
            default:return false;
        }
    }
    void DrawWorkspacePage(Graphics g,DesktopTheme theme,VrOverlayFrame frame) {
        bool setup=!settings().VrWorkspaceConfigured;
        var config=settings();
        int x=setup?38:188,width=setup?804:671;
        int titleY=setup?25:13;
        string title=setup?Word(WorkspaceSteps[workspaceStep,0],WorkspaceSteps[workspaceStep,1]):Word(WorkspaceTabs[workspaceTab,0],WorkspaceTabs[workspaceTab,1]);
        if(!setup) {
            Surface(g,new Rectangle(14,14,152,532),theme.Panel,theme.Border,12);
            var heading=new Rectangle(26,21,128,48);
            string settingsTitle=locale().Get("settings");
            Label(g,settingsTitle,VrText.CaptionFits(g,settingsTitle,titleFont,heading)?titleFont:labelFont,theme.Text,heading,false);
            for(int i=0;i<5;i++) {
                int index=i;
                string name=Word(WorkspaceTabs[i,0],WorkspaceTabs[i,1]);
                var area=new Rectangle(24,79+i*53,132,46);
                var font=VrText.Measure(g,name,labelFont,400,System.Windows.Forms.TextFormatFlags.SingleLine).Width<=area.Width-49?labelFont:rubyFont;
                string glyph=VrText.Measure(g,name,font,400,System.Windows.Forms.TextFormatFlags.SingleLine).Width<=area.Width-49?WorkspaceTabIcons[i]:null;
                WorkspaceButton(g,area,name,glyph,theme,()=>{workspaceTab=index;workspaceEditAction=null;WorkspaceRefresh();},
                    primary:workspaceTab==i,captionFont:font);
            }
            WorkspaceButton(g,workspaceClose,"","clear",theme,CloseWorkspaceSettings);
        } else Label(g,(workspaceStep+1)+" / "+WorkspaceSteps.GetLength(0),labelFont,theme.Muted,new Rectangle(719,28,120,45),true);
        Label(g,title,titleFont,theme.Text,new Rectangle(x,titleY,width-100,50),false);
        int y=setup?97:84;
        Action<int> timerChoice=selected=>ChangeWorkspace(value=>value.VrScreenshotCountdown=new[]{0,1,3}[selected]);
        Action<bool> showInView=enabled=>ChangeWorkspace(value=>value.VrCaptureInView=enabled);
        if(setup&&workspaceStep==SetupMic) {
            WorkspacePickerRow(g,x,y,width,Word("Microphone","麦克风"),String.IsNullOrEmpty(config.DeviceName)?Word("Choose device","选择设备"):config.DeviceName,
                theme,PickWorkspaceMicrophone);
            Label(g,Word("Pick the microphone you speak into. You can return here later.","请选择你说话用的麦克风。稍后也可以回来设置。"),labelFont,theme.Muted,
                new Rectangle(x,y+60,width,48),false);
        } else if((setup&&workspaceStep==SetupListen)||!setup&&workspaceTab==1) {
            string source=config.ListenMode=="vrchat"?"VRChat":config.ListenMode=="process"?config.ListenProcess:
                config.ListenMode=="device"?locale().Get("listenDevice"):Word("Choose source","选择来源");
            WorkspacePickerRow(g,x,y,width,Word("Listen source","听译来源"),source,theme,PickWorkspaceListenSource);
            var sources=ListenPreferences.SourceNames(locale());
            var selectedSource=PairLanguage.ListenSource(config.ListenSourceLanguage);
            WorkspacePickerRow(g,x,y+57,width,locale().Get("listenRecognitionLanguage"),selectedSource==null?sources[0]:selectedSource.Name(locale()),
                theme,anchor=>OpenWorkspaceChoices(sources,i=>{
                    var selected=ListenPreferences.SourceAt(i);
                    ChangeWorkspace(s=>s.ListenSourceLanguage=selected==null?"":selected.Code);
                },anchor));
            if(!setup) WorkspaceSwitchRow(g,x,y+114,width,Word("Cinematic subtitles","电影式字幕"),theme,config.VrConversationHud,
                ()=>ChangeWorkspace(s=>s.VrConversationHud=!s.VrConversationHud));
            if(!setup) {
                WorkspacePickerRow(g,x,y+171,width,Word("Text shown","字幕内容"),frame.ListenDisplay,theme,PickWorkspaceDisplay);
                WorkspacePickerRow(g,x,y+228,width,Word("Subtitle display time","字幕停留"),config.VrCaptionHold+Word(" s"," 秒"),theme,
                    anchor=>OpenWorkspaceChoices(new[]{"3","5","8"},i=>ChangeWorkspace(s=>s.VrCaptionHold=new[]{3,5,8}[i]),anchor));
                WorkspaceRow(g,x,y+285,width,Word("Subtitle position","字幕校准"),locale().Get("vrCalibrationStart"),
                    theme,()=>OpenWorkspaceCalibration(false));
            }
        } else if(setup&&workspaceStep==SetupCaptionPosition) {
            WorkspaceRow(g,x,y,width,Word("Position, size and opacity","位置、大小和不透明度"),locale().Get("vrCalibrationStart"),
                theme,()=>OpenWorkspaceCalibration(false));
        } else if(setup&&workspaceStep==SetupCaptions) {
            WorkspaceSwitchRow(g,x,y,width,title,theme,config.VrConversationHud,
                ()=>ChangeWorkspace(s=>s.VrConversationHud=!s.VrConversationHud));
            WorkspacePickerRow(g,x,y+57,width,Word("Text shown","字幕内容"),frame.ListenDisplay,theme,PickWorkspaceDisplay);
            WorkspacePickerRow(g,x,y+114,width,Word("Subtitle display time","字幕停留"),config.VrCaptionHold+Word(" s"," 秒"),theme,
                anchor=>OpenWorkspaceChoices(new[]{"3","5","8"},i=>ChangeWorkspace(s=>s.VrCaptionHold=new[]{3,5,8}[i]),anchor));
        } else if(setup&&workspaceStep==SetupVoice) {
            WorkspaceRow(g,x,y,width,Word("Virtual microphone","虚拟麦克风"),Word("Auto configure","自动配置"),theme,WorkspaceVoiceCable,"voiceSend");
            Label(g,frame.CanConfigureAutoVoice?Word("Voice output is available.","语音译文已可用。"):locale().Get("voiceSendNoRoute"),
                labelFont,theme.Muted,new Rectangle(x,y+61,width,44),false);
        } else if(setup&&workspaceStep==SetupFraming) {
            WorkspaceRow(g,x,y,width,locale().Get("vrCalibrationTitle"),locale().Get("vrCalibrationStart"),theme,OpenCalibration,"capture");
        } else if((setup&&workspaceStep==SetupScreenshots)||!setup&&workspaceTab==2) {
            if(!setup) WorkspaceRow(g,x,y,width,locale().Get("vrCalibrationTitle"),locale().Get("vrCalibrationStart"),theme,OpenCalibration,"capture");
            int optionsY=setup?y:y+57;
            WorkspacePickerRow(g,x,optionsY,width,Word("Full screenshot countdown","全屏倒计时"),CountLabel(VrWorkspaceRules.Countdown(config.VrScreenshotCountdown)),theme,
                anchor=>OpenWorkspaceChoices(new[]{CountLabel(0),CountLabel(1),CountLabel(3)},timerChoice,anchor));
            WorkspaceSwitchRow(g,x,optionsY+57,width,Word("Show in view","在视野中显示"),theme,config.VrCaptureInView,
                ()=>showInView(!config.VrCaptureInView));
            if(!setup) WorkspaceRow(g,x,optionsY+114,width,Word("Screenshot history","截图历史"),Word("Open","打开"),theme,
                ()=>SetHistoryView(true,true),"history");
        } else if((setup&&workspaceStep==SetupKeys)||!setup&&workspaceTab==3) {
            DrawWorkspaceShortcuts(g,theme,x,width,y,setup);
        } else if(workspaceTab==4) {
            WorkspacePickerRow(g,x,y,width,locale().Get("appearance"),locale().Get("theme."+DesktopTheme.Current.Id),theme,
                anchor=>OpenWorkspaceChoices(DesktopTheme.Choices.Select(key=>locale().Get("theme."+key)).ToArray(),
                    i=>ChangeWorkspace(s=>s.DesktopAppearance=DesktopTheme.Choices[i]),anchor));
            WorkspacePickerRow(g,x,y+57,width,locale().Get("vrPanelSize"),PanelScale(config.VrPanelScale)+"%",theme,
                anchor=>OpenWorkspaceChoices(new[]{"75%","100%","125%","150%","175%"},i=>ChangeWorkspace(s=>s.VrPanelScale=75+i*25),anchor));
            WorkspaceSwitchRow(g,x,y+114,width,Word("Fade when looking away","视线移开时渐隐"),theme,config.VrPanelGazeFade,
                ()=>ChangeWorkspace(s=>s.VrPanelGazeFade=!s.VrPanelGazeFade));
        } else {
            var pair=PairLanguage.Defaults(config,locale());
            int own=config.PairSwapped?1:0;
            Label(g,Word("My language","主语言"),labelFont,theme.Muted,new Rectangle(x,y,width/2,26),false);
            Label(g,Word("Translation language","翻译语言"),labelFont,theme.Muted,new Rectangle(x+width/2+31,y,width/2-31,26),false);
            var first=new Rectangle(x,y+30,(width-62)/2,43);
            var second=new Rectangle(x+width-(width-62)/2,y+30,(width-62)/2,43);
            Action<int,int,Rectangle> choose=(role,side,anchor)=>{
                var choices=PairLanguage.Available.Where(language=>language!=pair[1-role]).ToArray();
                OpenWorkspaceChoices(choices.Select(language=>language.Name(locale())).ToArray(),i=>WorkspaceLanguage(side,choices[i]),anchor);
            };
            WorkspaceButton(g,first,pair[0].Name(locale()),"optionsDown",theme,()=>choose(0,own,first));
            WorkspaceButton(g,new Rectangle(x+(width-50)/2,y+30,50,43),"","swap",theme,WorkspaceSwap);
            WorkspaceButton(g,second,pair[1].Name(locale()),"optionsDown",theme,()=>choose(1,1-own,second));
            WorkspaceRow(g,x,y+82,width,Word("Virtual microphone","虚拟麦克风"),Word("Auto configure","自动配置"),theme,WorkspaceVoiceCable,"voiceSend");
            WorkspaceRow(g,x,y+139,width,Word("First-time setup","首次配置"),Word("Open setup","重新配置"),theme,OpenWorkspaceSetup,"settings");
            WorkspacePickerRow(g,x,y+196,width,Word("Microphone","麦克风"),String.IsNullOrEmpty(config.DeviceName)?Word("Choose device","选择设备"):config.DeviceName,
                theme,PickWorkspaceMicrophone);
        }
        if(setup&&workspaceEditAction==null) {
            if(workspaceStep>0) WorkspaceButton(g,new Rectangle(535,489,128,46),Word("Back","上一步"),null,theme,()=>{workspaceStep--;WorkspaceRefresh();});
            bool last=workspaceStep==SetupKeys;
            if(WorkspaceSetupNeedsConfiguration(frame)) {
                Label(g,locale().Get("vrSetupFeatureUnavailable"),
                    labelFont,theme.Muted,new Rectangle(38,431,805,44),false);
                WorkspaceButton(g,new Rectangle(673,489,167,46),Word("Skip","跳过"),null,theme,()=>{workspaceStep++;WorkspaceRefresh();});
                return;
            }
            WorkspaceButton(g,new Rectangle(673,489,167,46),last?Word("Finish setup","完成配置"):Word("Next","下一步"),null,theme,()=>{
                if(last) {
                    if(ChangeWorkspace(s=>{if(s.VrBindings==null)s.VrBindings=VrWorkspaceRules.Defaults();s.VrWorkspaceConfigured=true;}))
                        CloseWorkspaceSettings();
                } else {workspaceStep++;WorkspaceRefresh();}
            },!last||VrWorkspaceRules.Ready(WorkspaceBindings),true,last&&!VrWorkspaceRules.Ready(WorkspaceBindings)?
                Word("Assign confirm, speak again and cancel first.","请先设置确认发送、重说和取消回复。"):null);
        }
    }
    void BuildWorkspaceLines(long now) {
        if(History==null)return;
        if(workspaceBrowsing&&!workspaceDrag&&!workspaceTrackDrag&&now-workspaceAccess>=10000) {
            workspaceBrowsing=false;workspaceSelected=-1;workspaceScroll=0;workspaceRevision=-1;
        }
        if(workspaceRevision==History.Revision)return;
        var anchor=workspaceBrowsing?workspaceLines.FirstOrDefault(row=>row.Top+row.Height>workspaceScroll):null;
        var entries=History.Entries.Where(entry=>entry.Source==VrHistorySource.Listening).ToArray();
        var live=Array.Find(entries,entry=>!entry.HistoryOnly);
        int newest=live==null?-1:live.Id;
        if(workspaceSelected>=0&&!entries.Any(entry=>entry.Id==workspaceSelected)) workspaceSelected=-1;
        int active=workspaceSelected>=0?workspaceSelected:newest;
        if(newest!=workspaceTopEntry&&!workspaceBrowsing&&MotionTween.Enabled)workspaceAnimationAt=now;
        workspaceTopEntry=newest;
        workspaceLines.Clear();
        int y=0;
        for(int i=0;i<entries.Length;i++) {
            bool focused=entries[i].Id==active;
            int height=focused?146:99;
            workspaceLines.Add(new WorkspaceLine {Entry=entries[i],Top=y,Height=height,Focused=focused});
            y+=height+7;
        }
        workspaceHeight=Math.Max(0,y-7);
        if(anchor!=null) {
            var same=workspaceLines.Find(row=>row.Entry.Id==anchor.Entry.Id);
            if(same!=null)workspaceScroll+=same.Top-anchor.Top;
        }
        workspaceScroll=Math.Max(0,Math.Min(WorkspaceScrollMax,workspaceScroll));
        workspaceRevision=History.Revision;
    }
    int WorkspaceScrollMax {get{return Math.Max(0,(workspaceDetail==null?workspaceHeight:workspaceDetailHeight)-feedView.Height);}}
    float WorkspaceScrollOffset {get{return workspaceDetail==null?workspaceScroll:workspaceDetailScroll;}}
    void ScrollWorkspace(float value) {
        if(WorkspaceScrollMax==0||value==0)return;
        if(workspaceDetail!=null) {
            workspaceDetailScroll=Math.Max(0,Math.Min(WorkspaceScrollMax,workspaceDetailScroll+value));WorkspaceRefresh();return;
        }
        workspaceBrowsing=true;workspaceAccess=clock.ElapsedMilliseconds;
        workspaceScroll=Math.Max(0,Math.Min(WorkspaceScrollMax,workspaceScroll+value));
        workspaceRevision=-1;WorkspaceRefresh();
    }
    void SelectWorkspaceLine(int id) {
        if(id==workspaceTopEntry) {workspaceBrowsing=false;workspaceSelected=-1;workspaceScroll=0;}
        else {
            workspaceBrowsing=true;workspaceSelected=workspaceSelected==id?-1:id;
            workspaceAccess=clock.ElapsedMilliseconds;
        }
        workspaceRevision=-1;BuildWorkspaceLines(clock.ElapsedMilliseconds);
        var row=workspaceLines.Find(item=>item.Entry.Id==workspaceSelected);
        if(row!=null&&row.Top+row.Height>workspaceScroll+feedView.Height)
            workspaceScroll=Math.Min(WorkspaceScrollMax,Math.Max(workspaceScroll,row.Top+row.Height-feedView.Height));
        WorkspaceRefresh();
    }
    void WorkspaceFeedback(string text) {
        if(String.IsNullOrEmpty(text))return;
        hint=text;hintUntil=clock.ElapsedMilliseconds+2400;updateNeeded=true;
    }
    static Color BlendWorkspace(Color front,Color back,float alpha) {
        return Color.FromArgb((int)(front.R*alpha+back.R*(1-alpha)),(int)(front.G*alpha+back.G*(1-alpha)),
            (int)(front.B*alpha+back.B*(1-alpha)));
    }
    void DrawWorkspaceRail(Graphics g,DesktopTheme theme) {
        if(WorkspaceScrollMax==0)return;
        Surface(g,feedRail,theme.Panel,theme.Border,4);
        int thumb=Math.Max(29,feedRail.Height*feedView.Height/(feedView.Height+WorkspaceScrollMax));
        int offset=(int)((feedRail.Height-thumb)*WorkspaceScrollOffset/WorkspaceScrollMax);
        using(var brush=new SolidBrush(theme.Muted))g.FillRectangle(brush,feedRail.X+2,feedRail.Y+offset,5,thumb);
    }
    void DrawWorkspaceTimeline(Graphics g,DesktopTheme theme) {
        long now=clock.ElapsedMilliseconds;
        BuildWorkspaceLines(now);
        var clip=g.Save();g.SetClip(feedView);
        for(int i=0;i<workspaceLines.Count;i++) {
            var row=workspaceLines[i];
            float remaining=Math.Max(0,1-(now-workspaceAnimationAt)/190f);
            int offset=i==0&&!workspaceBrowsing&&row.Focused?-(int)Math.Round(8*remaining*remaining):0;
            var area=new Rectangle(feedView.Left,feedView.Top+row.Top-(int)workspaceScroll+offset,feedView.Width,row.Height);
            if(!feedView.IntersectsWith(area))continue;
            var entry=row.Entry;
            float alpha=row.Focused?1:workspaceBrowsing?.71f:i==1?.89f:i==2?.79f:.71f;
            if(row.Focused) Surface(g,area,theme.Result,theme.Border,11);
            else if(i>0&&!workspaceLines[i-1].Focused) {
                using(var line=new Pen(theme.Border)) g.DrawLine(line,area.X+16,area.Top-3,area.Right-16,area.Top-3);
            }
            Label(g,entry.Caption(locale()),rubyFont,BlendWorkspace(theme.Muted,theme.Background,alpha),
                new Rectangle(area.X+16,area.Top+7,area.Width-35,25),false);
            bool originalOnly=settings().ListenDisplay==ListenPreferences.Displays[2]&&entry.Source==VrHistorySource.Listening;
            bool bilingual=settings().ListenDisplay==ListenPreferences.Displays[0]||entry.Source!=VrHistorySource.Listening;
            string text=originalOnly?entry.Original:entry.TranslationText(locale());
            int right=row.Focused?62:14;
            var main=new Rectangle(area.X+16,area.Top+(row.Focused?38:30),area.Width-right-16,row.Focused?66:31);
            int bodyHeight=row.Focused?VrText.Measure(g,text,resultFont,main.Width).Height:0;
            var original=new Rectangle(main.X,area.Top+(row.Focused?(bodyHeight>48?107:89):62),main.Width,28);
            bool needDetail=row.Focused&&(bodyHeight>main.Height||
                bilingual&&!VrText.CaptionFits(g,entry.Original,labelFont,original));
            if(needDetail) {original.Y=area.Top+107;original.Width-=129;}
            if(row.Focused) VrText.Draw(g,text,resultFont,main,theme.Text,VrText.Wrapped);
            else VrText.Draw(g,text,labelFont,main,BlendWorkspace(theme.Text,theme.Background,alpha),System.Windows.Forms.TextFormatFlags.SingleLine);
            if(bilingual) {
                var font=row.Focused?labelFont:rubyFont;
                Label(g,WorkspaceSnippet(g,entry.Original,font,original),font,BlendWorkspace(theme.Muted,theme.Background,alpha),original,false);
            }
            if(row.Focused) {
                if(needDetail) WorkspaceButton(g,new Rectangle(original.Right+7,area.Top+103,115,35),
                    Word("Full text","查看全文"),null,theme,()=>{
                        var value=locale().Get("editorTranslation")+Environment.NewLine+entry.TranslationText(locale())+
                            Environment.NewLine+Environment.NewLine+locale().Get("editorSource")+Environment.NewLine+entry.Original;
                        OpenWorkspaceDetail(Word("Full message","完整消息"),value,true);
                    },entry:entry.Id);
                bool translated=!String.IsNullOrWhiteSpace(entry.CopyBody(HistoryCopyPart.Translation));
                int left=area.Right-53,top=area.Top+38;
                WorkspaceButton(g,new Rectangle(left,top,39,38),"","read",theme,()=>WorkspaceRead(entry),WorkspaceRead!=null&&translated,
                    tooltip:locale().Get("readAloud"),entry:entry.Id);
            }
        }
        if(workspaceLines.Count==0) Label(g,locale().Get("vrHistoryEmpty"),buttonFont,theme.Muted,feedView,true);
        g.Restore(clip);
        DrawWorkspaceRail(g,theme);
    }
    void DrawWorkspace(Graphics g,DesktopTheme theme,VrOverlayFrame frame) {
        workspaceControls.Clear();
        workspaceDrawerBounds=Rectangle.Empty;
        if(workspaceDetail!=null) {DrawWorkspaceDetail(g,theme);return;}
        if(workspaceCaptionDraft!=null) {DrawCaptionCalibration(g,theme);return;}
        if(WorkspacePageOpen) DrawWorkspacePage(g,theme,frame);
        else {
            if(!frame.HasJapanese) copyDrawer=false;
            Label(g,"VRC "+Word("Translate","翻译"),titleFont,theme.Text,new Rectangle(21,13,215,53),false);
            var listeningDisplay=new Rectangle(585,16,108,44);
            WorkspaceButton(g,listeningDisplay,frame.ListenDisplay,"listen",theme,()=>PickWorkspaceDisplay(listeningDisplay));
            WorkspaceButton(g,new Rectangle(700,16,44,44),"",placement.Editing?"unlock":recalled?"vr":"lock",theme,()=>{
                if(placement.Editing) CommitPlacement();
                else if(recalled)ToggleRecall();
                else if(runtime!=null) {
                    int hand=settings().VrAnchorHand==2?2:1;
                    VrTransform pose;
                    if(runtime.Pose(runtime.Device(hand),out pose)) {
                        placement.Edit(pose*boundOffset,hand);WorkspaceRefresh();
                    }
                }
            });
            WorkspaceButton(g,new Rectangle(752,16,44,44),"","history",theme,()=>SetHistoryOpen(true));
            WorkspaceButton(g,workspaceClose,"","clear",theme,hide);
            DrawWorkspaceTimeline(g,theme);
            if(workspaceBrowsing&&!placement.Editing&&!frame.CanChooseDirection) {
                var area=new Rectangle(feedView.Right-44,feedView.Top+2,39,30);
                WorkspaceButton(g,area,"","optionsUp",theme,()=>SelectWorkspaceLine(workspaceTopEntry),
                    primary:hoveredAction==WorkspaceStart+workspaceControls.Count,tooltip:Word("Latest","回到最新"),quiet:true);
            }
            if(placement.Editing||frame.CanChooseDirection) {
                // These interactions share the current panel and never fall back to the former two-card view.
                if(placement.Editing) {
                    WorkspaceButton(g,new Rectangle(19,483,190,43),Word("Switch wrist","切换手腕"),null,theme,ChangePlacementWrist);
                    WorkspaceButton(g,new Rectangle(219,483,120,43),locale().Get("cancel"),null,theme,CancelPlacement);
                    if(!placement.Holding) WorkspaceButton(g,triggerDragButton,Word("Hold trigger here","按住扳机拖动"),null,theme,()=>{});
                } else {
                    Surface(g,new Rectangle(19,327,826,144),theme.Panel,theme.Border,12);
                    VrText.Draw(g,frame.Top,resultFont,new Rectangle(35,345,789,103),theme.Text,VrText.Wrapped);
                    Label(g,locale().Get("vrDirectionPrompt"),labelFont,theme.Muted,new Rectangle(20,483,420,43),false);
                    WorkspaceButton(g,new Rectangle(454,483,190,43),frame.TopLabel,null,theme,()=>chooseDirection(0));
                    WorkspaceButton(g,new Rectangle(656,483,190,43),frame.BottomLabel,null,theme,()=>chooseDirection(1));
                }
                workspaceControls.RemoveAll(control=>control.Entry!=0);
                return;
            }
            string settingsCaption=locale().Get("settings");
            int settingsWidth=Math.Max(98,Math.Min(175,50+VrText.Measure(g,settingsCaption,labelFont,700).Width));
            int shift=settingsWidth-98;
            WorkspaceButton(g,new Rectangle(19,483,settingsWidth,43),settingsCaption,"settings",theme,OpenWorkspaceSettings);
            WorkspaceButton(g,new Rectangle(126+shift,483,120,43),locale().Get("vrAutoCopy"),"copy",theme,()=>{
                if(AutoCopyClick!=null)AutoCopyClick();
                copyDrawer=frame.HasJapanese&&!frame.AutoCopy;conversationDrawer=false;WorkspaceRefresh();
            },primary:frame.AutoCopy);
            if(frame.HasJapanese) WorkspaceButton(g,new Rectangle(248+shift,483,37,43),"","optionsDown",theme,
                ()=>{copyDrawer=!copyDrawer;conversationDrawer=false;WorkspaceRefresh();});
            if(!frame.HasJapanese) shift-=43;
            int micX=293+shift;
            WorkspaceButton(g,new Rectangle(micX,483,46,43),"","microphone",theme,
                ()=>{if(WorkspaceShortcut!=null)WorkspaceShortcut("record");},tooltip:locale().Get("recordTool"));
            WorkspaceButton(g,new Rectangle(micX+48,483,37,43),"",recordDrawer?"optionsUp":"optionsDown",theme,
                ()=>SetRecordDrawer(!recordDrawer),
                primary:settings().OriginalSpeech,tooltip:locale().Get("recordMode"));
            shift+=91;
            WorkspaceButton(g,new Rectangle(293+shift,483,139,43),Word("Conversation mode","对话模式"),null,theme,()=>{
                if(WorkspaceToggleConversation!=null)WorkspaceToggleConversation();
                conversationDrawer=settings().VrReplyDirect;copyDrawer=false;WorkspaceRefresh();
            },primary:settings().VrReplyDirect);
            WorkspaceButton(g,new Rectangle(435+shift,483,37,43),"","optionsDown",theme,
                ()=>{conversationDrawer=!conversationDrawer;copyDrawer=false;WorkspaceRefresh();});
            string listeningLabel=locale().Get(frame.Listening?"listenStop":"listenStart");
            int listenWidth=Math.Min(752-10-482-shift,Math.Max(123,50+VrText.Measure(g,listeningLabel,labelFont,500).Width));
            if(listenWidth<120)listeningLabel="";
            WorkspaceButton(g,new Rectangle(482+shift,483,listenWidth,43),listeningLabel,frame.Listening?"stop":"listen",theme,ListenClick,primary:frame.Listening,
                tooltip:frame.ListenCaption);
            WorkspaceButton(g,new Rectangle(752,483,46,43),"","capture",theme,()=>BeginOverlayCapture(false),CanStartCapture(frame),
                tooltip:locale().Get("vrCaptureFull"));
            WorkspaceButton(g,new Rectangle(806,483,46,43),"","captureRegion",theme,()=>BeginOverlayCapture(true),CanStartCapture(frame),
                tooltip:locale().Get("vrCapturePartial"));
            if(recordDrawer)DrawRecordDrawer(g,theme,micX);
            else if(copyDrawer&&frame.HasJapanese)
                WorkspaceOptionDrawer(g,theme,new Rectangle(126+shift-91,423,232,54),locale().Get("vrRomaji"),
                    frame.AutoCopyRomaji,frame.AutoCopy,AutoCopyRomajiClick);
            else if(conversationDrawer)
                WorkspaceOptionDrawer(g,theme,new Rectangle(293+shift,423,243,54),Word("Auto-send voice","自动发送语音"),
                    settings().VrReplyOutput=="both",settings().VrReplyDirect&&frame.CanConfigureAutoVoice,
                    ()=>ChangeWorkspace(s=>s.VrReplyOutput=s.VrReplyOutput=="both"?"text":"both"),
                    frame.CanConfigureAutoVoice?locale().Get(settings().OriginalSpeech?"sameVoice":"translatedVoice"):locale().Get("voiceSendNoRoute"));
            int hovered=hoveredAction-WorkspaceStart;
            string tooltip=hovered>=0&&hovered<workspaceControls.Count?workspaceControls[hovered].Hint:null;
            string text=hint.Length>0?hint:!String.IsNullOrEmpty(tooltip)?tooltip:settings().VrReplyDirect&&CaptureCaptionPosition.Completed?
                (settings().OriginalSpeech?locale().Get("recordTool")+" · "+locale().Get("sendOriginal"):Word("Microphone active · automatic text reply","麦克风常开 · 自动发送译文")):
                frame.Listening?"":frame.Status;
            Label(g,text,rubyFont,theme.Muted,new Rectangle(23,532,821,25),false);
        }
        if(workspaceChoices!=null) {
            workspaceControls.Clear();
            DrawWorkspaceChoices(g,theme);
        }
    }
    void DrawRecordDrawer(Graphics g,DesktopTheme theme,int x) {
        var profile=settings();
        var pair=PairLanguage.Defaults(profile,locale());
        int h=profile.OriginalSpeech?233:161;
        float rest=Math.Max(0,1-(clock.ElapsedMilliseconds-recordOpened)/180f);
        var area=new Rectangle(Math.Min(x,343),475-h+(int)Math.Round(8*rest*rest*rest),510,h);
        DrawWorkspaceDismiss(area,()=>SetRecordDrawer(false));
        Surface(g,area,theme.Panel,theme.Border,12);
        int left=area.Left+10,top=area.Top+6;
        Label(g,locale().Get("recordMode"),labelFont,theme.Muted,new Rectangle(left,top,490,29),false);
        Action<bool,string> choose=(original,code)=>{
            SetRecordDrawer(original&&!profile.OriginalSpeech);
            if(SelectRecordingMode!=null)SelectRecordingMode(original,code);
            WorkspaceRefresh();
        };
        WorkspaceButton(g,new Rectangle(left,top+32,490,47),locale().Get("sendTranslated")+"   "+
            pair[0].Name(locale())+" → "+pair[1].Name(locale()),null,theme,()=>choose(false,profile.SpeechLock),primary:!profile.OriginalSpeech);
        WorkspaceButton(g,new Rectangle(left,top+86,490,47),locale().Get("sendOriginal"),null,theme,
            ()=>choose(true,profile.SpeechLock),primary:profile.OriginalSpeech);
        if(!profile.OriginalSpeech)return;
        int dx=left;
        foreach(var language in new[]{PairLanguage.Auto,pair[0],pair[1]}) {
            var lang=language;
            string code=lang==PairLanguage.Auto?"":lang.Code;
            int width=lang==PairLanguage.Auto?95:190;
            WorkspaceButton(g,new Rectangle(dx,top+145,width,65),lang==PairLanguage.Auto?locale().Get("speechAuto"):lang.Name(locale()),
                null,theme,()=>choose(true,code),primary:(profile.SpeechLock??"")==code);
            dx+=width+6;
        }
    }
    void WorkspaceOptionDrawer(Graphics g,DesktopTheme theme,Rectangle area,string label,bool active,bool enabled,Action toggle,string hint=null) {
        DrawWorkspaceDismiss(area,()=>{copyDrawer=conversationDrawer=false;workspaceControls.Clear();WorkspaceRefresh();});
        Surface(g,area,theme.Panel,theme.Border,12);
        var option=Rectangle.Inflate(area,-7,-6);
        SwitchButton(g,option,label,active,theme,compact:true,enabled:enabled);
        workspaceControls.Add(new WorkspaceControl {Area=option,Invoke=enabled?toggle:null,Hint=hint??label});
    }
    int WorkspaceHit(Point point) {
        if(!workspaceDrawerBounds.IsEmpty&&!workspaceDrawerBounds.Contains(point))
            return point.X>=0&&point.Y>=0&&point.X<Width&&point.Y<Height&&workspaceControls.Count>0?WorkspaceStart:0;
        for(int i=workspaceControls.Count-1;i>=0;i--)
            if(workspaceControls[i].Area.Contains(point)&&(workspaceControls[i].Entry==0||feedView.Contains(point)))
                return WorkspaceStart+i;
        bool feedVisible=workspaceDetail!=null||workspaceDrawerBounds.IsEmpty&&workspaceChoices==null&&!WorkspacePageOpen&&!placement.Editing;
        return feedVisible&&(feedView.Contains(point)||Rectangle.Inflate(feedRail,5,0).Contains(point))?WorkspaceFeed:0;
    }
    int WorkspaceEntryAt(Point point) {
        var line=workspaceLines.Find(row=>point.Y-feedView.Y+workspaceScroll>=row.Top&&
            point.Y-feedView.Y+workspaceScroll<row.Top+row.Height);
        return line==null?-1:line.Entry.Id;
    }
    void TickWorkspace(VrOverlayFrame frame,bool dashboard,long now) {
        if(SaveWorkspace==null)return;
        bool ready=WorkspaceKeysReady&&!dashboard;
        bool handsFree=WorkspaceConversationReady&&!dashboard&&!placement.Editing&&capturePanelText==null&&!historyOpen&&!workspaceHidden;
        if(WorkspaceHandsFree!=null)WorkspaceHandsFree(handsFree);
        if(ready) {
            if(runtime.ReadWorkspaceControls(workspaceSamples)) {
                string action=workspaceInput.Read(WorkspaceBindings,workspaceSamples,now,WorkspacePhase());
                if(action=="panel") {
                    workspaceHidden=!workspaceHidden;
                    if(workspaceHidden) {
                        if(interactive) runtime.Interactive(handle,false);
                        interactive=false;inputFocus.Reset();
                        mousePosition.Clear();pressed=0;
                        PointerState=VrPointerState.Waiting;
                        runtime.Hide(handle);
                    } else runtime.Show(handle);
                    WorkspaceRefresh();
                }
                else if(!workspaceHidden&&action!=null) {
                    if(action=="full"||action=="region") TriggerScreenshotShortcut(action=="region");
                    else if(action=="text"||action=="voice") SendPointedHistory(action=="voice");
                    else if(WorkspaceShortcut!=null)WorkspaceShortcut(action);
                }
            } else workspaceInput.Reset();
        } else {workspaceInput.Reset();if(settings().VrWorkspaceConfigured)runtime.ReleaseCaptureInput();}
        if(!WorkspacePageOpen&&capturePanelText==null&&!historyOpen) {
            int before=workspaceRevision,selected=workspaceSelected;
            BuildWorkspaceLines(now);
            if(recordDrawer&&now-recordOpened<200||before!=workspaceRevision||selected!=workspaceSelected||now-workspaceAnimationAt<190)updateNeeded=true;
        }
    }
#if VR_LAYOUT_TEST
    internal bool WorkspaceTestClick(Point target) {
        int index=WorkspaceHit(target)-WorkspaceStart;
        if(index<0||index>=workspaceControls.Count||workspaceControls[index].Invoke==null)return false;
        workspaceControls[index].Invoke();return true;
    }
    internal int WorkspaceTestFocus {get{return workspaceLines.Where(row=>row.Focused).Select(row=>row.Entry.Id).DefaultIfEmpty(-1).Single();}}
    internal void WorkspaceTestSelect(int id){SelectWorkspaceLine(id);}
    internal string WorkspaceTestTool(Point point) {
        int index=WorkspaceHit(point)-WorkspaceStart;
        return index>=0&&index<workspaceControls.Count?workspaceControls[index].Hint:null;
    }
    internal void WorkspaceTestIdle() {workspaceAccess=clock.ElapsedMilliseconds-10001;}
    internal void WorkspaceTestSettle() {workspaceAnimationAt=-300;}
    internal string WorkspaceTestDetail {get{return workspaceDetail;}}
    internal Rectangle WorkspaceTestDrawer {get{return workspaceDrawerBounds;}}
    internal float WorkspaceTestScroll {get{return WorkspaceScrollOffset;}}
    internal void WorkspaceTestScrollToEnd(){ScrollWorkspace(WorkspaceScrollMax);}
#endif
}
}
