using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    internal sealed partial class SettingsCenter {
        bool keyboard,advanced,resetAsk,showFilter,filterFocused,keyLearning,manual,replaceAsk,capturingKeyboard;
        int keyStarted,editReveal=-1,filterCaret=-1,kIndex=-1;
        string filter="",action;
        VrBinding candidate;
        Keys kCandidate;
        bool EditingKeys {get {return action!=null||kIndex>=0||resetAsk;}}
        readonly string[] keyboardNames={"recordTool","screenshotTranslate","listenTitle"};
        static readonly string[] symbolsKb={"microphone","capture","listen"};
        static readonly string[] actionIcons={"microphone","stop","send","undo","clear","editDraft","voiceSend","listen","capture","captureRegion","send","voiceSend","vr","swap"};
        static readonly Keys[] keyboardButtons=Enumerable.Range((int)Keys.F1,24).Concat(Enumerable.Range((int)Keys.A,26)).
            Concat(Enumerable.Range((int)Keys.D0,10)).Select(k=>(Keys)k).Concat(new[]{Keys.Space,Keys.Enter,Keys.Home,Keys.End,Keys.Insert,
                Keys.Delete,Keys.Left,Keys.Right,Keys.Up,Keys.Down,Keys.PageUp,Keys.PageDown}).ToArray();
        bool AllowKeys() {
            if(!wrist.WristEditing&&!app.showingOvrShortcut)return true;
            notice=T("keyBusy");RefreshSoon(true);return false;
        }
        void StartEdit() {
            animateRows=true;
            notice="";replaceAsk=false;manual=false;wrist.BindingDialog=true;wrist.WorkspaceRefresh();
            if(keyboard&&!app.editingDesktopShortcuts){app.editingDesktopShortcuts=true;app.ReleaseDesktopHotkeys();}
        }
        void StopEditing() {
            if(Section==KeysPage&&EditingKeys)animateRows=true;
            if(EditingKeys&&wrist.BindingDialog)wrist.StopDesktopCapture();
            if(EditingKeys&&app.editingDesktopShortcuts) {
                app.editingDesktopShortcuts=false;
                if(!app.resourcesDisposed&&!app.IsDisposed)app.UpdateDesktopShortcuts();
            }
            notice="";action=null;candidate=null;kIndex=-1;keyLearning=false;resetAsk=false;
            capturingKeyboard=false;replaceAsk=false;manual=false;
        }
        void Abort() {StopEditing();RefreshSoon();}
        void OpenPad(string id) {
            if(!AllowKeys())return;
            if(action==id){Abort();return;}
            StopEditing();keyboard=false;StartEdit();action=id;
            var saved=wrist.GetWorkspaceBinding(id);
            candidate=saved!=null?saved.Copy():new VrBinding {Gesture=2};
            if(wrist.Connected&&(id!="main"||wrist.ReplyKeysLinked))BeginLearning();else manual=true;
            editReveal=-2;RefreshSoon();
        }
        void BeginLearning() {
            if(!wrist.Connected) {notice=T("hubNeedsVR");manual=true;RefreshSoon();return;}
            notice="";keyLearning=true;manual=false;replaceAsk=false;keyStarted=Environment.TickCount;
            wrist.LearnKeys(Learned);RefreshSoon();
        }
        void Learned(VrBinding value) {
            if(closed||candidate==null||!keyLearning)return;
            keyLearning=false;
            if(value==null){manual=true;notice=T("keyLearnOff");}
            else {value.IdleOnly=candidate.IdleOnly;candidate=value;}
            RefreshSoon();
        }
        void SavePad(int choice) {
            if(action==null||keyLearning||!AllowKeys())return;
            var plan=wrist.PlanBinding(action,choice==3?null:candidate);
            var map=choice==1?plan.Exchange:choice==2?plan.Replace:plan.Save;
            if(map==null)notice=T("keyChoose");
            else if(!wrist.SaveBindings(map,action!="main"&&!wrist.ReplyKeysLinked))notice=T("saveFailed");
            else StopEditing();
            RefreshSoon();
        }
        Button KeyButton(string key,Action click,bool active=false) {
            var b=ButtonFor(T(key),click,active,key);b.Name=key;return b;
        }
        void ActionsWithCancel(params Button[] commands) {
            Line(new[]{KeyButton("cancel",Abort)}.Concat(commands).ToArray());
        }
        void KeyEditor() {
            entering=editReveal==-2;editorStart=Math.Max(0,top-P(82));editReveal=-1;
            var learn=KeyButton("keyLearn",BeginLearning,!manual);
            learn.Enabled=wrist.Connected;
            Line(learn,KeyButton("keyManual",()=>{wrist.LearnKeys(null);keyLearning=false;manual=true;replaceAsk=false;notice="";RefreshSoon();},manual));
            if(!wrist.Connected)Note(T("hubNeedsVR"));
            if(keyLearning){Note(T("keyWaiting"),true);Note(T("keyLearnHelp"));ActionsWithCancel();return;}
            var b=candidate;
            if(manual) {
                Row(T("ovrButton"),Picker(T("ovrButton"),wrist.ButtonNames(),b.Key,i=>{VrPanel.ChangeKey(b,i);replaceAsk=false;notice="";}));
                var gestures=VrPanel.AllowedGestures(b.Key);
                Row(T("ovrGesture"),Picker(T("ovrGesture"),gestures.Select(i=>T("ovrGesture_"+VrWorkspaceRules.Gestures[i])).ToArray(),
                    Array.IndexOf(gestures,b.Gesture),i=>{b.Gesture=gestures[i];replaceAsk=false;notice="";}));
                if(b.Gesture==7)Range(T("keyStrength"),b.Threshold,25,95,65,n=>b.Threshold=n);
                if(b.Gesture==13) {
                    var partners=Enumerable.Range(0,10).Where(n=>n!=b.Key).ToArray();
                    for(int row=0;row<3;row++)
                        Line(partners.Skip(row*3).Take(3).Select(n=>ButtonFor(wrist.WorkspaceKeyName(n),
                            ()=>{VrPanel.TogglePartner(b,n);replaceAsk=false;RefreshSoon();},b.Partners.Contains(n))).ToArray());
                    if(b.Partners.Length==0)Note(T("ovrChordHelp"));
                }
            } else {
                Note(wrist.BindingLabel(b),true);
                Note(T("keyManualHint"));
            }
            if(VrWorkspaceRules.CanLimit(action)&&(advanced||b.IdleOnly))
                Toggle("keyIdle",b.IdleOnly,()=>{b.IdleOnly=!b.IdleOnly;replaceAsk=false;});
            var plan=wrist.PlanBinding(action,b);
            if(notice.Length>0)Note(notice,true);
            if(plan.Other!=null) {
                Note(wrist.ConflictMessage(plan),true);
                if(plan.Exchange!=null)Note(wrist.WorkspaceActionName(plan.Other)+"   "+wrist.WorkspaceBindingLabel(plan.Other)+"   →   "+wrist.BindingLabel(plan.ExchangedBinding));
            } else if(plan.Save!=null)Note(wrist.ShareMessage(action,b));
            else Note(T("keyChoose"));
            if(replaceAsk&&plan.Replace!=null) {
                Note(T("keyClear")+" · "+wrist.WorkspaceActionName(plan.Other),true);
                ActionsWithCancel(KeyButton("keyReplace",()=>SavePad(2),true));return;
            }
            var commands=new System.Collections.Generic.List<Button>();
            if(!VrWorkspaceRules.Required(action)&&action!="stop"&&wrist.GetWorkspaceBinding(action)!=null)
                commands.Add(KeyButton("keyClear",()=>SavePad(3)));
            if(plan.Replace!=null)commands.Add(KeyButton("keyReplace",()=>{replaceAsk=true;RefreshSoon();}));
            if(plan.Exchange!=null)commands.Add(KeyButton("keyExchange",()=>SavePad(1),true));
            if(plan.Save!=null)commands.Add(KeyButton("save",()=>SavePad(0),true));
            ActionsWithCancel(commands.ToArray());
            top+=P(10);
        }
        void OpenKey(int index) {
            if(!AllowKeys())return;
            if(index==kIndex){Abort();return;}
            StopEditing();StartEdit();kIndex=index;kCandidate=DesktopShortcutRules.Read(Current)[index];
            capturingKeyboard=true;editReveal=-2;RefreshSoon();
        }
        string KeyName(Keys k) {return k==Keys.None?T("keyNone"):DesktopShortcutRules.Display(k);}
        internal static string KeyboardError(Keys[] values,Keys[] previous) {
            var assigned=values.Where(k=>k!=Keys.None).ToArray();
            if(assigned.Any(k=>!DesktopShortcutRules.IsAssignable(k)))return "desktopShortcutInvalid";
            if(assigned.Distinct().Count()!=assigned.Length)return "desktopShortcutDuplicate";
            // Preserve existing bindings, but never register a new global hotkey
            // that masks a command from the text editor or the settings page.
            for(int i=0;i<values.Length;i++)
                if(values[i]!=previous[i]&&(values[i]==DesktopShortcutRules.OpenSettings||
                    values[i]==DesktopShortcutRules.TranslateNow))return "pcKeyReserved";
            if(values.Skip(1).Contains(DesktopShortcutRules.OvrRecord)||assigned.Any(DesktopShortcutRules.IsOvrReserved))
                return "desktopShortcutReserved";
            return "";
        }
        void SetKeyboard(Keys[] next) {
            string problem=KeyboardError(next,DesktopShortcutRules.Read(Current));
            if(problem.Length>0)notice=T(problem);
            else {
                notice=app.SaveDesktopShortcuts(next)??"";
                if(notice.Length==0)StopEditing();
            }
            RefreshSoon();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            var query=body.Controls.Find("searchBox",true).FirstOrDefault() as InputBox;
            if(query!=null&&query.Composing)return false;
            if(keyData==Keys.Escape) {
                if(MotionPicker.DismissPopup(this))return true;
                if(CancelInline())return true;
                if(EditingKeys)Abort();
                else if(filter.Length>0){filter="";query.Text="";RefreshSoon();}
                else Back();
                return true;
            }
            if(kIndex>=0&&capturingKeyboard&&keyData!=Keys.Tab&&keyData!=(Keys.Shift|Keys.Tab)&&keyData!=(Keys.Alt|Keys.F4)) {
                Keys key=keyData&Keys.KeyCode;
                if(key==Keys.ControlKey||key==Keys.Menu||key==Keys.ShiftKey)return true;
                if(!DesktopShortcutRules.IsAssignable(keyData)){notice=T("desktopShortcutInvalid");RefreshSoon();return true;}
                kCandidate=keyData;notice="";replaceAsk=false;capturingKeyboard=false;RefreshSoon();return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void KeyboardEditor(Keys[] map) {
            int index=kIndex;
            entering=editReveal==-2;editorStart=Math.Max(0,top-P(82));editReveal=-1;
            var learn=KeyButton("keyLearn",()=>{capturingKeyboard=true;manual=false;notice="";RefreshSoon();},!manual);
            learn.Enabled=true;
            Line(learn,
                KeyButton("keyManual",()=>{capturingKeyboard=false;manual=true;RefreshSoon();},manual));
            if(capturingKeyboard) Note(T("keyHold"),true);
            if(manual) {
                Keys code=kCandidate&Keys.KeyCode;
                var all=code==Keys.None||keyboardButtons.Contains(code)?keyboardButtons:keyboardButtons.Concat(new[]{code}).ToArray();
                Row(T("ovrButton"),Picker(T("ovrButton"),new[]{T("keyNone")}.Concat(all.Select(KeyName)).ToArray(),
                    Array.IndexOf(all,code)+1,i=>{kCandidate=(kCandidate&Keys.Modifiers)|(i==0?Keys.None:all[i-1]);notice="";replaceAsk=false;}));
                Line(new[]{Keys.Control,Keys.Alt,Keys.Shift}.Select(m=>ButtonFor(m==Keys.Control?"Ctrl":m.ToString(),
                    ()=>{kCandidate^=m;notice="";replaceAsk=false;RefreshSoon();},(kCandidate&m)!=0)).ToArray());
            }
            var proposed=(Keys[])map.Clone();proposed[index]=kCandidate;
            int other=kCandidate==Keys.None?-1:Array.FindIndex(map,k=>k==kCandidate);
            string error=KeyboardError(proposed,map);
            if(notice.Length>0)Note(notice,true);
            var commands=new System.Collections.Generic.List<Button>();
            if(map[index]!=Keys.None)commands.Add(KeyButton("keyClear",()=>{
                var cleared=(Keys[])map.Clone();cleared[index]=Keys.None;SetKeyboard(cleared);
            }));
            if(other>=0&&other!=index) {
                Note(ui.Get("keyConflict",T(keyboardNames[other])),true);
                var swapped=(Keys[])proposed.Clone();
                swapped[other]=map[index];
                if(map[index]!=Keys.None&&KeyboardError(swapped,map)=="") {
                    Note(T(keyboardNames[other])+"   "+KeyName(map[other])+"   →   "+KeyName(map[index]));
                    commands.Add(KeyButton("keyExchange",()=>SetKeyboard(swapped),true));
                }
                var replacement=(Keys[])proposed.Clone();replacement[other]=Keys.None;
                if(KeyboardError(replacement,map)=="") {
                    if(replaceAsk)Note(T("keyClear")+" · "+T(keyboardNames[other]),true);
                    commands.Add(KeyButton("keyReplace",()=>{if(!replaceAsk){replaceAsk=true;RefreshSoon();}else SetKeyboard(replacement);},replaceAsk));
                }
            } else if(error!="") Note(T(error),true);
            else if(!capturingKeyboard&&kCandidate!=Keys.None)commands.Add(KeyButton("save",()=>SetKeyboard(proposed),true));
            ActionsWithCancel(commands.ToArray());
        }
        void RestoreFilter() {
            if(!showFilter)filterFocused=false;
            if(filterCaret<0)return;
            var search=body.Controls.Find("searchBox",true).FirstOrDefault() as TextBox;
            if(search!=null){search.Focus();search.SelectionStart=Math.Min(filterCaret,filter.Length);}
            filterCaret=-1;
        }
        void SwitchDevice(bool kb) {
            if(kb==keyboard)return;
            StopEditing();keyboard=kb;advanced=false;animateRows=false;RefreshSoon(true);
        }
        void Shortcuts() {
            if(wrist.WristEditing){Note(T("keyBusy"),true);return;}
            Line(KeyButton("keyKeyboard",()=>SwitchDevice(true),keyboard),KeyButton("keyPad",()=>SwitchDevice(false),!keyboard));
            showFilter=true;
            if(showFilter) {
                var box=Keep("searchBox",()=>{
                    var search=new InputBox{Name="searchBox",Text=filter,Font=Font,ForeColor=Theme.Text,BackColor=Theme.Button,
                        BorderStyle=BorderStyle.FixedSingle,AccessibleName=T("keySearch")};
                    search.GotFocus+=(s,e)=>filterFocused=true;search.LostFocus+=(s,e)=>filterFocused=false;
                    EventHandler updateFilter=(s,e)=>{
                        if(search.Composing||loading||filter==search.Text)return;
                        filter=search.Text;RefreshSoon();
                    };
                    search.TextChanged+=updateFilter;search.CompositionEnded+=updateFilter;
                    return search;
                });
                if(box.Text!=filter)box.Text=filter;
                var frame=Keep("searchFrame",()=>{
                    var card=new MotionCard{BackColor=Theme.Button};
                    box.BorderStyle=BorderStyle.None;box.Dock=DockStyle.Top;card.Controls.Add(box);
                    card.MouseDown+=(s,e)=>box.Focus();
                    return card;
                });
                int caption=Math.Min(w/2,InterfaceCaption.Width(T("keySearch"),detail)+P(26));
                int sh=Math.Max(P(42),InterfaceCaption.WrappedHeight(T("keySearch"),detail,caption-P(16))+P(12));
                frame.Padding=new Padding(caption,(sh-box.PreferredHeight)/2,P(10),0);
                Put(body,frame,x,top,w,sh);
                Put(frame,Title(T("keySearch"),detail,true,"search-label"),P(11),0,caption-P(14),sh);
                top+=sh+P(10);
            }
            if(notice.Length>0&&!EditingKeys)Note(notice,true);
            if(keyboard){
                Group(T("desktopShortcuts"));
                var map=DesktopShortcutRules.Read(Current);var defaults=DesktopShortcutRules.Read(new Settings());
                int shown=0;
                for(int n=0;n<map.Length;n++){
                    int index=n;string label=T(keyboardNames[n]),value=KeyName(n==kIndex?kCandidate:map[n]);
                    if(n!=kIndex&&!MatchesFilter(label+" "+value))continue;
                    shown++;
                    Link(label,symbolsKb[n],()=>OpenKey(index),value,"","kb-"+n,n==kIndex,map[n]==defaults[n]?null:(Action)(()=>{
                        if(!AllowKeys())return;
                        StopEditing();StartEdit();kIndex=index;kCandidate=defaults[index];capturingKeyboard=false;
                        var reset=(Keys[])map.Clone();reset[index]=kCandidate;
                        if(KeyboardError(reset,map)=="")SetKeyboard(reset);else RefreshSoon();
                    }));
                    if(n==kIndex){KeyboardEditor(map);RevealEditor();}
                }
                if(shown==0)Note(T("keyNone"));else Note(T("desktopShortcutHelp"));
                AdvancedOptions();return;
            }
            var originals=VrWorkspaceRules.Defaults();
            int lastGroup=-1;
            foreach(string id in wrist.KeyActions(false)) {
                string key=id,label=wrist.WorkspaceActionName(id),value=wrist.WorkspaceBindingLabel(id);
                var binding=wrist.GetWorkspaceBinding(id);
                string sub=id=="main"?T("keySteps"):binding!=null&&binding.IdleOnly?T("keyIdle"):"";
                if(filter.Length!=0&&id!=action&&!MatchesFilter(label+" "+value+" "+sub))continue;
                int order=id=="main"?0:Array.IndexOf(VrWorkspaceRules.Actions,id);
                int group=order<6?0:order<8||id=="mode"?1:order<=9?2:3;
                if(lastGroup!=group)Group(T(new[]{"hubCommon","hubModes","hubShot","hubMisc"}[group]));
                lastGroup=group;
                VrBinding initial;
                originals.TryGetValue(id=="main"||id=="stop"?"record":id,out initial);
                bool changed=initial==null?binding!=null:!initial.Same(binding);
                Link(label,actionIcons[order],()=>OpenPad(key),action==id&&!keyLearning?wrist.BindingLabel(candidate):value,sub,"pad-"+id,id=="main"||action==id,!changed?null:(Action)(()=>{
                    if(!AllowKeys())return;
                    StopEditing();StartEdit();action=key;manual=true;candidate=initial==null?new VrBinding():initial.Copy();
                    SavePad(initial==null?3:0);
                }));
                if(action==id){KeyEditor();RevealEditor();}
            }
            if(lastGroup<0)Note(T("keyNone"));
            AdvancedOptions();
        }
        bool MatchesFilter(string text) {
            return text.Replace(" ","").Replace('×','x').IndexOf(filter.Replace(" ","").Replace('×','x'),StringComparison.OrdinalIgnoreCase)>=0;
        }
        void RevealEditor(){
            if(entering){editReveal=Math.Max(scroll.Offset,Math.Min(editorStart,top+P(5)-scroll.Height));entering=false;}
        }
        int editorStart;
        bool entering;
        void AdvancedOptions(){
            top+=P(10);
            Link(T("keyAdvanced"),"settings",()=>{StopEditing();advanced=!advanced;animateRows=true;RefreshSoon();},
                advanced?T("pcFold"):T("hubOpen"),"","keyAdvanced");
            if(!advanced)return;
            if(!keyboard){
                bool linked=wrist.ReplyKeysLinked;
                Toggle("keyLinked",linked||action=="main",()=>{
                    if(!AllowKeys())return;
                    if(linked){StopEditing();if(!wrist.SplitBindings())notice=T("saveFailed");}
                    else OpenPad("main");
                });
                if(!linked&&action=="main"){Note(T("keySteps"));KeyEditor();RevealEditor();}
                Link("OVR Advanced Settings","controller",()=>{StopEditing();app.OpenOvrAdvancedShortcuts();RefreshSoon();},T("hubOpen"));
            }
            if(resetAsk){
                Note(T("keyResetAsk"),true);
                ActionsWithCancel(KeyButton("keyReset",()=>{
                    if(keyboard)SetKeyboard(DesktopShortcutRules.Read(new Settings()));
                    else if(wrist.ResetBindings())Abort();
                    else{notice=T("saveFailed");RefreshSoon();}
                },true));
            }else Line(ButtonFor(T("keyReset"),()=>{if(!AllowKeys())return;StopEditing();StartEdit();resetAsk=true;RefreshSoon();},false,"reset"));
        }
    }
}
}
