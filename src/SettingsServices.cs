using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
// Resolve the same route we will actually use. An inherited key stays inherited.
internal static class ServiceRoutes {
    internal static bool Same(EndpointSettings a,EndpointSettings b) {
        if(ReferenceEquals(a,b))return true;
        if(a==null||b==null||a.Url!=b.Url||a.Model!=b.Model||a.Protocol!=b.Protocol||a.Voice!=b.Voice)return false;
        if(a.EncryptedKey==b.EncryptedKey)return true;
        if(String.IsNullOrEmpty(a.EncryptedKey)||String.IsNullOrEmpty(b.EncryptedKey))return false;
        // Saving the same key twice produces different protected bytes.
        try {return a.Key()==b.Key();}catch(InvalidOperationException){return false;}
    }
    // Null rows are untouched. Build one snapshot so there is just one save and,
    // at most, one reconnect when the user edits multiple services together.
    internal static Settings Merge(Settings current,EndpointSettings[] rows,out bool text,out bool input,out bool voice) {
        Settings next=null;
        text=input=voice=false;
        for(int i=0;i<rows.Length;i++){
            var row=rows[i];
            if(row==null||Same(QuickPresets.Get(current,i),row))continue;
            if(next==null)next=current.Clone();
            QuickPresets.Set(next,i,row);
            if(i==0)text=true;
            if(i==1)input=true;
            if(i==3){voice=true;next.ExplicitSpeechService=row.IsConfigured;}
        }
        return next;
    }
    internal static EndpointSettings Effective(Settings s,int index,string language) {
        if(index==3)return VoiceSendRules.SpeechProfile(s,language);
        var ep=QuickPresets.Get(s,index);
        if(ep.IsConfigured)return ep;
        if(index==0||!QuickPresets.CanReuseDeepSeekKey(s.Translation))return null;
        var inherited=index==1?QuickPresets.DeepSeek(1,""):QuickPresets.ScreenshotRecognition("");
        inherited.EncryptedKey=s.Translation.EncryptedKey;
        return inherited;
    }
    internal static bool CanTestSavedPreset(EndpointSettings route) {
        if(String.IsNullOrEmpty(route.EncryptedKey))return false;
        // The first-run wizard kept unverified keys offline. A legacy unverified
        // draft has no URL, model or protocol. A custom host is never inherited.
        return QuickPresets.CanReuseDeepSeekKey(route)||
            String.IsNullOrEmpty(route.Url)&&String.IsNullOrEmpty(route.Model)&&
            (String.IsNullOrEmpty(route.Protocol)||route.Protocol=="deepseek-pending");
    }
    internal static bool SameServer(string url,string other) {
        Uri a,b;
        return EndpointSettings.TryUrl(url,out a)&&EndpointSettings.TryUrl(other,out b)&&
            a.GetLeftPart(UriPartial.Authority)==b.GetLeftPart(UriPartial.Authority);
    }
    internal static string Complete(string raw,int index){
        Uri u;
        string text=(raw??"").Trim();
        if(!EndpointSettings.TryUrl(text,out u)||!String.IsNullOrEmpty(u.Query))return text;
        string path=u.AbsolutePath.TrimEnd('/');
        if(path!=""&&!path.EndsWith("/v1",StringComparison.OrdinalIgnoreCase))return text;
        return text.TrimEnd('/')+(path==""?"/v1":"")+
            (index==1?"/audio/transcriptions":index==3?"/audio/speech":"/chat/completions");
    }
    internal static Uri Models(string endpoint) {
        Uri uri;
        if(!EndpointSettings.TryUrl(endpoint,out uri)||uri.Query.Length!=0)return null;
        var path=uri.AbsolutePath.TrimEnd('/');
        string[] endings={"/chat/completions","/audio/transcriptions","/audio/speech"};
        foreach(string suffix in endings)
            if(path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))
                return new Uri(uri.GetLeftPart(UriPartial.Authority)+path.Substring(0,path.Length-suffix.Length)+"/models");
        return null;
    }
    internal static EndpointSettings Edit(EndpointSettings saved,int index,string raw,string model,string voice,string secret,bool clear,InterfaceText ui,bool discover=false) {
        string address=raw.Trim()==saved.Url?saved.Url:Complete(raw,index);
        var next=new EndpointSettings{Url=address,Model=model.Trim(),Voice=index==3?voice.Trim():""};
        Uri uri;
        if(!EndpointSettings.TryUrl(next.Url,out uri))throw new InvalidOperationException(ui.Get("endpointRequired"));
        if(!discover&&(next.Model.Length==0||index==3&&next.Voice.Length==0))
            throw new InvalidOperationException(ui.Get(index==3?"modelAndVoiceRequired":"modelRequired"));
        if(String.Equals(saved.Url,next.Url,StringComparison.OrdinalIgnoreCase))next.Protocol=saved.Protocol;
        else if(index==0&&next.Url==QuickPresets.DeepSeekChat)next.Protocol="deepseek-chat";
        else if(index==1&&next.Url==QuickPresets.DeepSeekRecognition)next.Protocol="deepseek-asr";
        else if(index==2&&next.Url==QuickPresets.DeepSeekOcr)next.Protocol="deepseek-ocr";
        else if(index==3&&next.Url==QuickPresets.DeepSeekSpeech)next.Protocol="deepseek-tts";
        if(!String.IsNullOrWhiteSpace(secret))next.SetKey(secret);
        else if(!clear&&SameServer(next.Url,saved.Url))next.EncryptedKey=saved.EncryptedKey;
        return next;
    }
}
public sealed partial class Api {
    internal async Task<string[]> DiscoverModels(EndpointSettings profile,InterfaceText ui,CancellationToken token){
        var uri=ServiceRoutes.Models(profile.Url);
        if(uri==null||!ServiceRoutes.SameServer(profile.Url,uri.AbsoluteUri))throw new InvalidOperationException(ui.Get("pcModelManual"));
        using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){
            string key=profile.Key();
            if(key.Length>0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
            using(var result=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
            using(token.Register(result.Dispose)){
                if(!result.IsSuccessStatusCode)throw new InvalidOperationException(ui.Get("pcModelManual"));
                await result.Content.LoadIntoBufferAsync(1024*1024).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var raw=Json.Read<Dictionary<string,object>>(await result.Content.ReadAsStringAsync().ConfigureAwait(false));
                object array;
                if(!raw.TryGetValue("data",out array)||!(array is System.Collections.IEnumerable))throw new FormatException();
                var ids=new List<string>();
                foreach(object entry in (System.Collections.IEnumerable)array) {
                    var row=entry as Dictionary<string,object>;object id;
                    if(row==null||!row.TryGetValue("id",out id)||!(id is string))continue;
                    string value=((string)id).Trim();
                    if(value.Length>0&&value.Length<=160&&!value.Any(Char.IsControl))ids.Add(value);
                    if(ids.Count>=512)break;
                }
                return ids.Distinct(StringComparer.Ordinal).ToArray();
            }
        }
    }
}

internal sealed partial class PairWindow {
    bool SaveRoute(int index,EndpointSettings route) {
        var rows=new EndpointSettings[4];rows[index]=route;
        return SaveRoutes(rows);
    }
    bool SaveRoutes(EndpointSettings[] rows) {
        bool text,input,output;
        var next=ServiceRoutes.Merge(settings,rows,out text,out input,out output);
        if(next==null)return true;
        try{next.Save();}catch{return false;}
        bool reconnect=(text||input)&&listenSession!=null;
        if(reconnect)StopListening();
        if(text){InvalidatePending();cachedReadAloud=null;}
        if(text||output)CancelVoiceSend(false);
        settings=next;
        UpdateActions();RefreshVoiceLabels();RefreshListenButton();UpdateDesktopShortcuts();
        if(vrPanel!=null)vrPanel.WorkspaceRefresh();
        if((text||input)&&listenWindow!=null&&!listenWindow.IsDisposed) {
            bool expanded=listeningExpanded;listenWindow.Dispose();listenWindow=null;listeningExpanded=false;
            if(expanded)SetListeningExpanded(true);
        }
        if(request==null&&voice==null)ShowIdle();
        if(reconnect&&settings.Translation.IsConfigured&&HasVoiceProvider()){
            if(stoppingListen==null)StartListening();else restartListening=true;
        }
        return true;
    }
    internal sealed partial class SettingsCenter {
        static readonly string[] ServiceKeys={"textTranslation","speechRecognition","imageText","voiceSendTitle"};
        int routeIndex;
        bool custom,clearKey,presetDraft,details;
        readonly string[] secrets={"","","",""},results={"","","",""};
        readonly EndpointSettings[] checkedKeys=new EndpointSettings[4];
        readonly CancellationTokenSource[] checking=new CancellationTokenSource[4];
        int pending=-1;
        bool rowDirty {get{return secrets.Any(v=>v.Length>0);}}
        void CancelRow(int i){
            var old=checking[i];checking[i]=null;
            if(old!=null)old.Cancel();
            results[i]="";checkedKeys[i]=null;
        }
        static EndpointSettings WithSecret(Settings s,int i,string secret){
            var old=QuickPresets.Get(s,i);
            if(old.IsConfigured){
                var clone=Json.Read<EndpointSettings>(Json.Write(old));
                clone.SetKey(secret);return clone;
            }
            return i==2?QuickPresets.ScreenshotRecognition(secret):QuickPresets.DeepSeek(i,secret);
        }
        async void CheckRow(int i){
            if(closed||!custom||details||confirm!=null||checking[i]!=null||checkedKeys[i]!=null||
                String.IsNullOrWhiteSpace(secrets[i])||serviceWork!=null)return;
            using(var token=new CancellationTokenSource(TimeSpan.FromSeconds(18))){
                checking[i]=token;results[i]=T("testing");RefreshSoon();
                try{
                    var s=Current.Clone();
                    var ep=WithSecret(s,i,secrets[i].Trim());QuickPresets.Set(s,i,ep);
                    if(i==3)s.ExplicitSpeechService=true;
                    await PairServiceChecks.CheckAsync(app.api,s,i,ui,token.Token);
                    if(closed||checking[i]!=token||token.IsCancellationRequested)return;
                    checkedKeys[i]=ep;results[i]=T("setupTestPassed");
                } catch(Exception){
                    if(checking[i]==token)results[i]=T(token.IsCancellationRequested?"connectionTimeout":"connectionTestFailed");
                }finally{
                    if(checking[i]==token){
                        checking[i]=null;
                        if(pending==i){pending=-1;CommitRows();}
                        RefreshSoon();
                    }
                }
            }
        }
        void CommitRows(){
            if(closed||confirm!=null)return;
            for(int i=0;i<4;i++){
                if(secrets[i].Length==0)continue;
                if(checkedKeys[i]==null){
                    if(checking[i]!=null){pending=i;return;}
                    if(results[i].Length>0||String.IsNullOrWhiteSpace(secrets[i])){serviceMessage=T("connectionTestFailed");return;}
                    pending=i;CheckRow(i);return;
                }
            }
            if(!app.SaveRoutes(checkedKeys)){serviceMessage=T("saveFailed");return;}
            for(int i=0;i<4;i++){
                if(checkedKeys[i]==null)continue;
                checkedKeys[i]=null;secrets[i]="";results[i]=T("keySaved");
            }
            RefreshSoon();
        }
        void ServiceRows(){
            Note(T("pcKeyHint"));
            for(int i=0;i<4;i++){
                int id=i;
                var saved=QuickPresets.Get(Current,id);
                Uri address;
                string host=saved.IsConfigured&&EndpointSettings.TryUrl(saved.Url,out address)?address.Authority:"api.deepseek.com";
                string label=T(ServiceKeys[i])+"  ·  "+host;
                Field("routeKey"+id,label,secrets[id],v=>{
                    pending=-1;CancelRow(id);secrets[id]=v;serviceMessage="";RefreshSoon();
                },true);
                var line=Title(results[i].Length>0?results[i]:RouteCaption(i),detail,true,"result"+i);
                int h=Math.Max(P(36),InterfaceCaption.WrappedHeight(line.Text,detail,w-P(166))+P(10));
                Put(body,line,x+P(6),top,w-P(158),h);
                var more=ButtonFor(T("keyAdvanced"),()=>ChooseRoute(id,true),false,"more"+i);
                h=Math.Max(h,InterfaceCaption.WrappedHeight(more.Text,Font,P(125))+P(14));
                Put(body,more,x+w-P(144),top,P(144),h);top+=h+P(8);
            }
            ServiceStatus();
            var save=KeyButton("testAndSave",()=>{foreach(int id in Enumerable.Range(0,4))if(checking[id]==null&&checkedKeys[id]==null)results[id]="";CommitRows();RefreshSoon();},true);
            save.Enabled=rowDirty&&pending<0;
            if(checking.Any(c=>c!=null))Line(KeyButton("cancel",()=>{CancelInline();}),save);else Line(save);
        }
        CancellationTokenSource serviceWork;
        string draftUrl,draftModel,draftVoice,draftSecret="",serviceMessage="";
        string[] models=new string[0];
        EndpointSettings Saved {get{return QuickPresets.Get(Current,routeIndex);}}
        bool Quick {get{return presetDraft||!Current.Translation.IsConfigured||Current.Translation.IsPreset("deepseek-chat",QuickPresets.DeepSeekChat);}}
        bool ServiceDirty {get{return rowDirty||!String.IsNullOrEmpty(draftSecret)||clearKey||custom&&draftUrl!=null&&(
            draftUrl!=(Saved.Url??"")||draftModel!=(Saved.Model??"")||draftVoice!=(Saved.Voice??""));}}
        void ClearDraft() {
            pending=-1;for(int i=0;i<4;i++){CancelRow(i);secrets[i]="";}
            CancelCheck();confirm=null;
            clearKey=presetDraft=false;draftSecret="";draftUrl=draftModel=draftVoice=null;
            models=new string[0];serviceMessage="";
        }
        void LeaveServices(){ClearDraft();custom=details=false;routeIndex=0;}
        void CancelCheck() {
            Array.Clear(checks,0,checks.Length);
            var work=serviceWork;serviceWork=null;
            if(work!=null)work.Cancel();
            serviceMessage="";RefreshSoon();
        }
        void ChooseRoute(int index,bool open){
            if(serviceWork!=null)return;
            if(ServiceDirty){
                Ask(T("pcDiscard"),T("pcDiscardAction"),()=>{ClearDraft();ChooseRoute(index,open);});return;
            }
            bool was=custom;ClearDraft();custom=open||details;details=open&&was;routeIndex=index;notice="";RefreshSoon(true);
        }
        void SelectPreset(bool start){
            if(serviceWork!=null)return;
            if(ServiceDirty){Ask(T("pcDiscard"),T("pcDiscardAction"),()=>{ClearDraft();SelectPreset(start);});return;}
            ClearDraft();presetDraft=start;notice="";RefreshSoon(true);
        }
        void Field(string name,string label,string text,Action<string> set,bool password=false) {
            var box=Keep("input/"+name,()=>{
                var input=new InputBox{Name=name,BorderStyle=BorderStyle.None,Font=Font,Margin=Padding.Empty,
                    UseSystemPasswordChar=password,BackColor=Theme.Button,ForeColor=Theme.Text,MaxLength=4096};
                if(name.StartsWith("routeKey",StringComparison.Ordinal)){
                    int id=name[name.Length-1]-'0';
                    input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&!input.Composing){e.SuppressKeyPress=true;CheckRow(id);}};
                    input.Leave+=(s,e)=>{
                        if(!loading&&!closed&&IsHandleCreated)BeginInvoke(new Action(()=>{
                            if(!closed&&ContainsFocus&&!input.IsDisposed&&!input.Focused&&pending<0&&results[id].Length==0)CheckRow(id);
                        }));
                    };
                }
                input.TextChanged+=(s,e)=>{
                    if(loading||closed||input.IsDisposed)return;
                    string value=input.Text;
                    if(name=="url"&&draftSecret.Length>0&&!ServiceRoutes.SameServer(draftUrl,value)){
                        draftSecret="";serviceMessage=T("endpointKeyNote");RefreshSoon();
                    }
                    ((Action<string>)input.Tag)(value);
                    if(confirm!=null||serviceMessage.Length>0&&serviceMessage!=T("endpointKeyNote")){confirm=null;serviceMessage="";RefreshSoon();}
                };return input;
            });
            box.Tag=set;box.AccessibleName=label;
            if(box.Text!=text)box.Text=text;
            box.ReadOnly=serviceWork!=null;
            var host=Keep("host/"+name,()=>{
                var frame=new MotionCard {Name=name+"-field",BackColor=Theme.Button};
                frame.Controls.Add(box);box.Dock=DockStyle.Top;
                box.GotFocus+=(s,e)=>frame.Pulse();frame.MouseDown+=(s,e)=>box.Focus();
                return frame;
            });
            host.Padding=new Padding(P(11),Math.Max(2,(P(40)-box.PreferredHeight)/2),P(11),0);
            Row(label,host,510);
        }
        string RouteCaption(int index) {
            var pair=PairLanguage.Defaults(Current,ui);
            var route=ServiceRoutes.Effective(Current,index,pair[1].Code);
            if(route==null||!PairServiceChecks.IsAvailable(Current,index))return T("keyNone");
            string label=route.Model;
            if(route.Protocol=="deepseek-chat")label="DeepSeek · "+route.Model;
            if(index==3&&!String.IsNullOrEmpty(route.Voice))label+=" · "+route.Voice;
            return label;
        }
        void Services(){
            bool idle=serviceWork==null;
            if(!custom){
                if(Quick){
                    Field("secret",T("deepSeekKey"),draftSecret,v=>draftSecret=v,true);
                    string hint=presetDraft?"pcPendingPreset":QuickPresets.CanReuseDeepSeekKey(Current.Translation)?
                        "keySaved":ServiceRoutes.CanTestSavedPreset(Current.Translation)?"pcUnverified":"keyNotSaved";
                    Note(T(hint)+"  "+T("settingsInstructions"));
                    var save=KeyButton("testAndSave",()=>PrepareCheck(0,true),true);
                    save.Enabled=idle;
                    Line(save,KeyButton("getKey",()=>ProviderPage("https://platform.deepseek.com/api_keys")),
                        KeyButton("setupPricing",()=>ProviderPage(ui.Code.StartsWith("zh-",StringComparison.Ordinal)?
                            "https://api-docs.deepseek.com/zh-cn/quick_start/pricing/":"https://api-docs.deepseek.com/quick_start/pricing/")));
                }else Note(T("pcUsingCustom"));
                if(accept==T("testAndSave"))ConfirmHere();
                ServiceStatus();
                var advancedButton=KeyButton("settingsEndpoints",()=>ChooseRoute(0,true));
                advancedButton.Enabled=idle;
                if(!Quick||presetDraft&&idle){
                    var preset=presetDraft?ButtonFor(T("cancel"),()=>SelectPreset(false),false,"cancel-preset"):KeyButton("pcUsePreset",()=>SelectPreset(true));
                    preset.Enabled=idle;Line(advancedButton,preset);
                }else Line(advancedButton);
                for(int i=0;i<4;i++){
                    var status=Title(RouteCaption(i)+(String.IsNullOrEmpty(checks[i])?"":" · "+checks[i]),detail,true,"service/"+i);status.Name="service-"+i;
                    status.TextAlign=ContentAlignment.MiddleRight;
                    Row(T(ServiceKeys[i]),status,440);
                }
                return;
            }
            if(!details){ServiceRows();return;}
            if(draftUrl==null){draftUrl=Saved.Url??"";draftModel=Saved.Model??"";draftVoice=Saved.Voice??"";}
            Group(T(ServiceKeys[routeIndex]));
            Field("url",T("pcAddress"),draftUrl,v=>{draftUrl=v;if(models.Length>0){models=new string[0];RefreshSoon();}});
            Field("apiSecret",T("apiKey"),draftSecret,v=>{draftSecret=v;if(v.Length>0&&clearKey){clearKey=false;RefreshSoon();}},true);
            if(!String.IsNullOrEmpty(Saved.EncryptedKey))
                Toggle("removeKey",clearKey,()=>{clearKey=!clearKey;if(clearKey)draftSecret="";confirm=null;},idle);
            Note(T("endpointKeyNote"));
            Field("model",T("modelName"),draftModel,v=>draftModel=v);
            if(routeIndex==3)Field("voice",T("voiceName"),draftVoice,v=>draftVoice=v);
            if(models.Length>0) {
                var choices=Picker(T("pcModels"),new[]{T("pcModels")}.Concat(models).ToArray(),
                    Array.IndexOf(models,draftModel)+1,i=>{if(i>0)draftModel=models[i-1];},"models");
                choices.Enabled=idle;Row(T("pcModels"),choices,420);
            }
            ServiceStatus();
            var read=KeyButton("pcDiscover",()=>RunService(false,true,routeIndex));
            read.Enabled=idle;
            var saveCustom=KeyButton("save",SaveCustom,true);saveCustom.Enabled=idle;
            Line(read,saveCustom);
            if(Saved.IsConfigured) {
                var reset=KeyButton(routeIndex==0?"pcDeepSeek":"pcInherit",()=>Ask(T("pcClearService"),T("pcRemove"),()=>{
                    if(!app.SaveRoute(routeIndex,new EndpointSettings())){notice=T("saveFailed");return;}
                    ClearDraft();custom=false;routeIndex=0;RefreshSoon(true);
                }));
                reset.Enabled=idle;Line(reset);
            }
        }
        void ServiceStatus(){
            if(serviceWork!=null){Note(T("testing"));Line(KeyButton("cancel",CancelCheck));}
            else if(serviceMessage.Length>0)Note(serviceMessage,true);
            top+=P(8);
        }
        void ProviderPage(string target) {
            try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}
            catch{serviceMessage=T("browserFailed");RefreshSoon();}
        }
        EndpointSettings CustomRoute(bool discover){
            return ServiceRoutes.Edit(Saved,routeIndex,draftUrl,draftModel,draftVoice,draftSecret,clearKey,ui,discover);
        }
        void SaveCustom(){
            if(serviceWork!=null)return;
            try {
                var next=CustomRoute(false);
                if(!app.SaveRoute(routeIndex,next)){serviceMessage=T("saveFailed");RefreshSoon();return;}
                ClearDraft();notice="";custom=false;routeIndex=0;RefreshSoon(true);
            }catch(InvalidOperationException ex){serviceMessage=ex.Message;RefreshSoon();}
            catch{serviceMessage=T("saveFailed");RefreshSoon();}
        }
        readonly string[] checks=new string[4];
        async Task CheckInherited(Settings snapshot,CancellationToken token){
            for(int i=1;i<4;i++){
                if(token.IsCancellationRequested||closed)return;
                var route=ServiceRoutes.Effective(snapshot,i,PairLanguage.Defaults(snapshot,ui)[1].Code);
                if(route==null||route.EncryptedKey!=snapshot.Translation.EncryptedKey||!PairServiceChecks.IsAvailable(snapshot,i))continue;
                checks[i]=T("testing");RefreshSoon();
                try{
                    await PairServiceChecks.CheckAsync(app.api,snapshot,i,ui,token);
                    if(!token.IsCancellationRequested)checks[i]=T("setupTestPassed");
                }catch{if(!token.IsCancellationRequested)checks[i]=T("connectionTestFailed");}
                RefreshSoon();
            }
        }
        void PrepareCheck(int index,bool save) {
            if(serviceWork!=null)return;
            if(save&&String.IsNullOrWhiteSpace(draftSecret)&&(presetDraft||!ServiceRoutes.CanTestSavedPreset(Current.Translation))){
                serviceMessage=T("keyNotSaved");RefreshSoon();return;
            }

            Ask(T("pcCheckChanged"),T("testAndSave"),()=>RunService(true,false,index));
        }
        async void RunService(bool save,bool discover,int selected) {
            if(serviceWork!=null||closed||Section!=ServicesPage)return;
            using(var token=new CancellationTokenSource(TimeSpan.FromSeconds(18))){
                serviceWork=token;serviceMessage="";RefreshSoon();
                try{
                    if(discover){
                        var result=await app.api.DiscoverModels(CustomRoute(true),ui,token.Token);
                        if(serviceWork!=token||closed)return;
                        models=result;serviceMessage=result.Length>0?"":T("pcModelManual");return;
                    }
                    var snapshot=Current.Clone();
                    if(save) {
                        if(presetDraft||!snapshot.Translation.IsPreset("deepseek-chat",QuickPresets.DeepSeekChat)){
                            string credential=draftSecret;
                            if(String.IsNullOrWhiteSpace(credential)&&!presetDraft&&ServiceRoutes.CanTestSavedPreset(snapshot.Translation))credential=snapshot.Translation.Key();
                            if(String.IsNullOrWhiteSpace(credential)){serviceMessage=T("keyNotSaved");return;}
                            snapshot.Translation=QuickPresets.DeepSeek(0,credential);
                        }else if(!String.IsNullOrWhiteSpace(draftSecret))snapshot.Translation.SetKey(draftSecret);
                    }
                    await PairServiceChecks.CheckAsync(app.api,snapshot,selected,ui,token.Token);
                    if(serviceWork!=token||closed||token.IsCancellationRequested)return;
                    if(save){
                        bool changed=!ServiceRoutes.Same(snapshot.Translation,Current.Translation);
                        if(changed){
                            await CheckInherited(snapshot,token.Token);
                            if(serviceWork!=token||closed)return;
                            token.Token.ThrowIfCancellationRequested();
                        }
                        if(!app.SaveRoute(0,snapshot.Translation)){serviceMessage=T("saveFailed");return;}
                        draftSecret="";presetDraft=false;notice="";
                        checkedKeys[0]=null;

                    }
                    serviceMessage=T(ServiceKeys[selected])+" · "+T("setupTestPassed");
                }catch(OperationCanceledException){if(serviceWork==token)serviceMessage=T("connectionTimeout");}
                catch(ApiResponseException ex){if(serviceWork==token)serviceMessage=ex.Message;}
                catch(HttpRequestException){if(serviceWork==token)serviceMessage=T("serviceCheckNetwork");}
                catch(InvalidOperationException ex){if(serviceWork==token)serviceMessage=ex.Message;}
                catch{if(serviceWork==token)serviceMessage=T(discover?"pcModelManual":"connectionTestFailed");}
                finally{if(serviceWork==token){if(token.IsCancellationRequested)Array.Clear(checks,0,checks.Length);serviceWork=null;RefreshSoon();}}
            }
        }
    }
}
}
