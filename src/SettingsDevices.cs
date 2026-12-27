using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    internal sealed partial class SettingsCenter {
        InputDevice[] microphones=new InputDevice[0];
        ListenCapture.VoiceCableRoute[] routes=new ListenCapture.VoiceCableRoute[0];
        int deviceScan;
        bool scanning,installing;
        CancellationTokenSource sample;
        void Audio(){
            bool ready=!installing&&!scanning&&sample==null;
            var devices=microphones;
            var mic=Recorder.FindDevice(devices,Current.DeviceId,Current.DeviceName);
            var offline=mic==null&&!String.IsNullOrWhiteSpace(Current.DeviceName);
            var names=new[]{offline?Current.DeviceName+" · "+T("listenSavedOutput"):T("chooseMicrophone")}
                .Concat(devices.Select(m=>m.Name)).ToArray();
            var field=Picker(T("microphone"),names,Array.IndexOf(devices,mic)+1,i=>{
                if(i<=0||i>devices.Length||scanning||installing||sample!=null){RefreshSoon();return;}
                var d=devices[i-1];
                InputDevice live;
                try {live=Recorder.FindDevice(wrist.WorkspaceMicrophones(),d.Id,d.Name);}
                catch{live=null;}
                if(live==null||!VoiceSendRules.IsSafeAutomaticInput(live.Name)){notice=T("microphoneUnavailable");RefreshDevices();return;}
                Change(s=>{s.DeviceId=live.Id;s.DeviceName=live.Name;});
                app.RefreshVoiceLabels();app.UpdateActions();
            },"microphone");
            field.Enabled=ready&&devices.Length>0;
            Row(T("microphone"),field,440);
            if(mic==null&&!scanning&&notice.Length==0)Note(T(String.IsNullOrEmpty(Current.DeviceName)?"setupRecordingUnavailable":"microphoneUnavailable"));
            var refresh=KeyButton("listenRefresh",()=>{notice="";RefreshDevices();});refresh.Enabled=ready;
            Line(refresh);
            Group(T("voiceSendTitle"));
            var cables=routes;
            int choice=Array.FindIndex(cables,r=>r.Playback.Id==Current.VoiceSendOutput);
            var options=new[]{T("voiceSendNoDevice")}.Concat(cables.Select(r=>r.Playback.Name)).ToList();
            int initial=choice+1;
            if(choice<0&&app.HasVoiceOutput){initial=options.Count;options.Add(T("listenSavedOutput"));}
            var output=Picker(T("voiceSendRoute"),options.ToArray(),initial,i=>{
                if(i>cables.Length||scanning||installing||sample!=null){RefreshSoon();return;}
                if(i==0){SaveOutput("",null);return;}
                var route=cables[i-1];
                bool connected;
                try {connected=ListenCapture.VoiceRouteAvailable(route.Playback.Id);}
                catch{connected=false;}
                if(!connected){notice=T("voiceSendNoRoute");RefreshDevices();return;}
                if(VoiceSendRules.Conflicts(Current,route.Playback.Id)){notice=T("voiceSendConflict");return;}
                SaveOutput(route.Playback.Id,null);
            },"output");
            output.Enabled=ready&&(routes.Length>0||app.HasVoiceOutput);
            Row(T("voiceSendRoute"),output,440);
            if(choice>=0)Note(ui.Get("voiceCablePickup",routes[choice].Capture.Name));
            else if(app.HasVoiceOutput&&!scanning&&notice.Length==0)Note(T("voiceSendNoRoute"));
            var setup=KeyButton("voiceSendCable",RequestSetup,choice<0);
            var test=KeyButton(sample==null?"voiceSendTest":"cancel",()=>{
                if(sample!=null){sample.Cancel();return;}
                Ask(T("voiceSendHelp"),T("voiceSendTest"),PlayTest);
            });
            setup.Enabled=ready;test.Enabled=sample!=null||ready&&choice>=0&&!app.VoiceSendConflict;
            Line(setup,test);
            if(confirm==PlayTest||confirm==AutoSetup)ConfirmHere();
            if(VoiceCableSetup.HasGameBackup) {
                var undo=KeyButton("voiceCableUndo",()=>Ask(T("voiceCableUndo")+"?",T("voiceCableUndo"),UndoGame));undo.Enabled=ready;
                Line(undo);
            }
        }
        async void RefreshDevices() {
            if(closed||Section!=AudioPage)return;
            int generation=++deviceScan;
            scanning=true;RefreshSoon();
            try {
                var inputs=await Task.Run(()=>wrist.WorkspaceMicrophones().Where(m=>VoiceSendRules.IsSafeAutomaticInput(m.Name)).ToArray());
                if(closed||deviceScan!=generation)return;
                microphones=inputs;
                var outputs=await Task.Run(()=>ListenCapture.VoiceRoutes());
                if(closed||deviceScan!=generation)return;
                routes=outputs;
            } catch {if(!closed&&deviceScan==generation)notice=T("listenListError");}
            finally {if(!closed&&deviceScan==generation){scanning=false;RefreshSoon();}}
        }
        bool SaveOutput(string id,InputDevice mic) {
            if(!app.SaveVoiceOutput(id,mic)){notice=T("saveFailed");return false;}
            app.CancelVoiceSend(false);app.voiceArm++;
            if(!app.HasVoiceOutput)app.SetAutoVoiceSend(false);
            app.RefreshVoiceSend();app.UpdateDesktopShortcuts();app.UpdateActions();wrist.WorkspaceRefresh();
            notice="";return true;
        }
        internal void RequestSetup() {
            if(Section!=AudioPage||closed||installing||sample!=null)return;
            Ask(T("pcSetupAudio"),T("hubAutoConfig"),AutoSetup);
        }
        void LeaveAudio(){
            ++deviceScan;scanning=false;
            if(sample!=null)sample.Cancel();
        }
        void GuardClose(object sender,FormClosingEventArgs e){
            if(installing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;notice=T("voiceCableInstalling");RefreshSoon();}
        }
        async void AutoSetup() {
            if(installing||sample!=null||app.voiceOutputSetupOpen||closed||Section!=AudioPage)return;
            if(ListenCapture.FindVrChat()!=0){notice=T("voiceCableCloseGame");return;}
            installing=true;app.voiceOutputSetupOpen=true;app.FormClosing+=GuardClose;
            app.CancelVoiceSend(false);app.voiceArm++;
            notice=T("voiceCableInstalling");RefreshSoon();
            try{
                var result=await Task.Run(()=>VoiceCableSetup.Install());
                if(closed)return;
                if(result!=VoiceCableSetup.InstallResult.Ready){
                    notice=T(result==VoiceCableSetup.InstallResult.Restart?"voiceCableRestart":
                        result==VoiceCableSetup.InstallResult.Cancelled?"voiceCableCancelled":
                        result==VoiceCableSetup.InstallResult.CloseGame?"voiceCableCloseGame":"voiceCableFailed");return;
                }
                var route=VoiceCableSetup.SelectRoute(Current.VoiceSendOutput);
                if(route==null){notice=T("voiceCableFailed");return;}
                if(!ListenCapture.VoiceRouteIsolated(route)){notice=T("voiceCableDefault");return;}
                if(VoiceSendRules.Conflicts(Current,route.Playback.Id)){notice=T("voiceSendConflict");return;}
                var microphone=VoiceCableSetup.RecordingMic(Current);
                if(microphone==null){notice=T("voiceSendCaptureLoop");return;}
                if(!SaveOutput(route.Playback.Id,microphone))return;
                if(!VoiceCableSetup.ConfigureGame(route.Capture.Name)){
                    notice=T(ListenCapture.FindVrChat()!=0?"voiceCableCloseGame":"voiceCableGameMismatch");return;
                }
                VoiceCableSetup.FinishSetup();
                notice=ui.Get("voiceCableReady",route.Capture.Name,microphone.Name);
            }catch{if(!closed)notice=T("voiceCableFailed");}
            finally{
                installing=false;app.voiceOutputSetupOpen=false;app.FormClosing-=GuardClose;
                if(!closed){app.RefreshVoiceSend();RefreshDevices();}
            }
        }
        void UndoGame(){
            try{notice=T(VoiceCableSetup.UndoGame()?"voiceCableUndone":"voiceCableCloseGame");}
            catch{notice=T("voiceCableFailed");}
        }
        async void PlayTest() {
            if(closed||Section!=AudioPage||installing||sample!=null||app.sending!=null||app.voice!=null||app.voiceOutputSetupOpen)return;
            string route=Current.VoiceSendOutput;
            if(String.IsNullOrEmpty(route)||app.VoiceSendConflict){notice=T("voiceSendConflict");return;}
            using(var token=new CancellationTokenSource(TimeSpan.FromSeconds(12))) {
                sample=token;notice=T("voiceSendPlaying");app.voiceOutputSetupOpen=true;RefreshSoon();
                try{
                    await ListenCapture.PlayToVoiceOutput(route,ListenCapture.MonoVoiceWave(VoiceOutputDialog.VoiceTestTone()),null,token.Token);
                    if(!closed&&Section==AudioPage&&!token.IsCancellationRequested)notice=T("voiceSendTestReady");
                } catch(OperationCanceledException){if(!closed&&Section==AudioPage)notice="";}
                catch(Exception e){if(!closed&&Section==AudioPage)notice=T(e is VoiceIsolationException?"voiceSendIsolation":"voiceSendFailed");}
                finally {sample=null;app.voiceOutputSetupOpen=false;if(!app.resourcesDisposed)app.RefreshVoiceSend();RefreshSoon();}
            }
        }
    }
}
}
