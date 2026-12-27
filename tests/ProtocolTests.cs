using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VrLanguage;

internal static class ProtocolTests {
    static readonly byte[] Wave=Recorder.Wav(new byte[4800]);
    static int checks;

    static void Check(bool condition,string message) {
        if(!condition) throw new InvalidOperationException(message);
        checks++;
        Console.WriteLine("PASS: "+message);
    }

    static int Main(string[] args) {
        // Only used by CheckServerLifetime. The child exits when its parent closes the pipe.
        if(args.Length==1&&args[0]=="--lifetime-probe") {Console.ReadLine();return 0;}
        string testFolder=Path.Combine(Path.GetTempPath(),"VRCTranslate-tests-"+Guid.NewGuid().ToString("N"));
        Settings.Folder=testFolder;
        try {
            Run().GetAwaiter().GetResult();
            Console.WriteLine(checks+" checks passed.");
            return 0;
        } catch(Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        } finally {
            try {if(Directory.Exists(testFolder)) Directory.Delete(testFolder,true);}
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
    }

    static async Task Run() {
        var settings=Settings.Load();
        var setupIds=new[]{"2052","1028","1033","1041","1042","1034","1046","1049","1031","1036"};
        var codes=new[]{"zh-Hans","zh-Hant","en","ja","ko","es","pt-BR","ru","de","fr"};
        Check(setupIds.Select(id=>VrLanguage.Program.SetupLanguage(@"C:\Apps\VRC",@"c:\apps\vrc\",id)).SequenceEqual(codes)&&
            codes.All(InterfaceText.Supported.Contains)&&
            VrLanguage.Program.SetupLanguage(@"C:\Apps\VRC",@"C:\Other","2052")==""&&
            VrLanguage.Program.SetupLanguage(@"C:\Apps\VRC",@"C:\Apps\VRC","invalid")=="",
            "All ten installer languages are suggested only to the installed copy");
        Check(!File.Exists(Settings.FilePath)&&!settings.InitialSetupSeen&&!settings.VrWorkspaceConfigured&&
            String.IsNullOrEmpty(settings.DeviceName)&&String.IsNullOrEmpty(settings.VoiceSendOutput)&&
            String.IsNullOrEmpty(settings.ListenDevice)&&String.IsNullOrEmpty(settings.ListenProcess)&&
            String.IsNullOrEmpty(settings.TranslationConditions)&&String.IsNullOrEmpty(settings.Premise)&&
            new[]{settings.Translation,settings.Recognition,settings.Ocr,settings.Speech}.All(x=>
                String.IsNullOrEmpty(x.EncryptedKey)&&String.IsNullOrEmpty(x.Url)&&String.IsNullOrEmpty(x.Model)),
            "Fresh profiles include no service credentials, custom conditions, setup state or personal devices");
        Check(settings.VrOverlayEnabled&&settings.VrConversationHud&&settings.ListenSpeakers&&settings.ListenDisplay=="both"&&
            settings.TranslateAutomatically&&settings.ScreenshotEnabled&&settings.GlossaryEnabled&&
            !settings.LocalScreenshotOcr&&!settings.WatchPrintScreen&&!settings.AutoCopy&&!settings.OriginalSpeech&&
            !settings.VrReplyDirect&&settings.VrReplyOutput=="text"&&!settings.VrCaptureInView,
            "Core features stay available while experimental OCR and automatic side effects stay opt-in");
        Check(settings.VrOverlayEnabled&&Json.Read<Settings>("{}").VrOverlayEnabled&&
            !Json.Read<Settings>("{\"VrOverlayEnabled\":false}").Clone().VrOverlayEnabled,
            "New profiles enable the SteamVR companion, persisted opt-out survives load and clone");
        Check(!settings.Translation.IsConfigured&&!settings.Ocr.IsConfigured&&!settings.Recognition.IsConfigured&&!settings.Speech.IsConfigured,
            "Fresh settings are provider-neutral");
        settings.Translation=Profile("https://translate.example.invalid/v1/chat/completions","text-model","test-text");
        settings.Recognition=Profile("http://127.0.0.1:9000/v1/audio/transcriptions","asr-model","");
        settings.Ocr=Profile("https://vision.example.invalid/v1/chat/completions","vision-model","test-vision");
        settings.Speech=Profile("https://speech.example.invalid/v1/audio/speech","tts-model","test-speech");
        settings.Speech.Voice="voice-id";
        var roundTrip=settings.Clone();
        Check(roundTrip.Translation.Key()=="test-text"&&roundTrip.Ocr.Key()=="test-vision"&&roundTrip.Speech.Key()=="test-speech"&&roundTrip.Recognition.Key()=="",
            "Four endpoint profiles preserve separate key settings");
        Check(!Json.Write(settings).Contains("\"test-text\""),"Serialized settings do not contain the plaintext key");
        CheckSettingsRecovery();
        await CheckServiceRoutes();
        await CheckLiveLanguageSwitch();
        await CheckLanguagePair();
        await CheckVrCapture();
        CheckScreenshotLayout();
        CheckScreenshotArtwork();
        CheckVrScreenshotResultSurface();
        var testContext=SynchronizationContext.Current;
        try {CheckConcurrentSettings();CheckEmbeddedNavigation();CheckDesktopScreenshotRegion();CheckReadableCapture();CheckSpeechMode();CheckRecordedOriginal();}
        finally {SynchronizationContext.SetSynchronizationContext(testContext);}
        CheckCaptureSceneDismissal();
        CheckMultilingualCaptions();
        CheckVrPageLayouts();
        await CheckScreenshotRecovery();
        CheckOvrShortcutPreservation();
        CheckIndependentOvrShortcuts();
        CheckVrConversation();
        CheckVrWorkspace();
        CheckVrWorkspaceDrawers();
        CheckVrCaptionFacing();
        CheckHandsFreeTurns();
        CheckVrWorkspaceCaptions();
        CheckReplyGuidance();
        CheckReplyRecovery();
        CheckVrWorkspaceLongText();
        await CheckReplyConditions();
        await CheckGlossary();
        await CheckIncomingGlossaryIsolation();
        CheckSpeakerOverlapEvidence();
        await CheckStreamingCancellation(settings);
        await CheckTemporaryConditionsAndRuby();
        await CheckReadingCoverage();
        await CheckIncomingSpeech();
        await CheckFixedVrMicrophone();
        await CheckFixedListeningSession();
        await CheckSlowIncomingTranslation();
        await CheckCancelledRequests();
        await CheckScreenshotBatchRecovery();
        CheckSpeakerAndVoiceSend();
        CheckListenSignal();
        CheckListeningProcessSelection();
        CheckListeningBoundaries();
        CheckNearPauseSpeakerSplit();
        CheckSpeechEnhancement();
        await CheckListeningRecovery();
        await CheckListeningRetryPriority();
        await CheckListeningContextPriority();
        CheckVrListeningCaptions();
        CheckVrListeningCaptionQueue();
        CheckListeningBackfillHistory();
        CheckVrHistory();
        CheckChatbox();
        await CheckStella();
        CheckScreenshot();
        CheckVrGrip();
        CheckVrInputFocus();
        CheckSteamVrQuit();
        CheckServerLifetime();
        CheckAudioReopen();
        CheckRecordedBuffer();
        Check(!Recorder.ShouldFinish(59.9,false)&&Recorder.ShouldFinish(60,false)&&Recorder.ShouldFinish(1,true),
            "Recording stops after one minute or when the capture device finishes");
        var devices=new[]{new InputDevice{Id=1,Name="Headset"},new InputDevice{Id=2,Name="Headset"}};
        Check(Recorder.FindDevice(devices,1,"Headset")==devices[0]&&Recorder.FindDevice(devices,9,"Headset")==null,
            "An ambiguous microphone name does not silently pick another device");
        using(var handler=new TestHandler())
        using(var api=new Api(handler)) {
            var translated=await api.Translate(settings,"你好",CancellationToken.None);
            Check(translated.japanese=="こんにちは"&&translated.romaji=="konnichiwa","Translation parses the model's fenced JSON");
            Check(await api.Transcribe(settings,Wave,CancellationToken.None)=="こんにちは","Transcription parses the standard text response");
            string recognized=await api.RecognizeImage(settings,new byte[]{1,2,3},CancellationToken.None);
            Check(recognized=="こんにちは","OCR parses the text-only completion");
            Check((await api.TranslateCapture(settings,recognized,CancellationToken.None)).japanese==recognized,
                "Screenshot translation uses the separate text endpoint");
            Check((await api.SynthesizeJapanese(settings,translated.japanese,CancellationToken.None)).Length==Wave.Length,"Speech accepts binary WAV");
            handler.InvalidSpeech=true;
            await Reject(()=>api.SynthesizeJapanese(settings,translated.japanese,CancellationToken.None),"Speech rejects non-WAV responses");
            int before=handler.Calls;
            settings.Translation.Url="http://translate.example.invalid/v1/chat/completions";
            await Reject(()=>api.Translate(settings,"你好",CancellationToken.None),"An external cleartext endpoint is refused");
            Check(before==handler.Calls,"Invalid endpoints are refused before their credentials can be sent");
        }
    }

    static async Task CheckFixedVrMicrophone() {
        var japanese=PairLanguage.Get("ja");
        var chinese=PairLanguage.Get("zh-Hans");
        var ui=new InterfaceText("zh-Hans");
        var settings=new Settings {MyLanguage=japanese.Code,OtherLanguage=chinese.Code,
            Translation=Profile("https://translate.example.invalid/v1/chat/completions","text-model","test")};
        Check(PairLanguage.VrMicrophoneSide(false,japanese,chinese)==0&&
            PairLanguage.VrMicrophoneSide(true,chinese,japanese)==1&&
            PairLanguage.VrMicrophoneSide(false,PairLanguage.Auto,chinese)==-1&&
            PairLanguage.VrMicrophoneSide(false,japanese,PairLanguage.Auto)==-1,
            "VR microphone routing follows the primary language across desktop swaps and requires two fixed languages");
        using(var handler=new FixedVrMicrophoneHandler())
        using(var api=new Api(handler)) {
            foreach(var listen in new[]{"zh-Hans","ja","ar",""}) {
                settings.ListenSourceLanguage=listen;
                settings.Recognition=Profile("http://127.0.0.1:9000/v1/audio/transcriptions","asr-model","");
                var transcript=await api.Transcribe(settings,Wave,ui,CancellationToken.None,japanese);
                Check(handler.LanguageHint=="ja","Compatible microphone ASR uses Japanese with listening language "+listen);
                string translated=await api.TranslateVrMicrophone(settings,transcript,japanese,chinese,ui,CancellationToken.None);
                Check(translated=="今天一起玩吗？"&&handler.Rules.Contains("from Japanese (ja) into Simplified Chinese (zh-Hans)")&&
                    handler.Rules.Contains("source_matches")&&handler.Rules.Contains("target_language"),
                    "VR reply stays Japanese to Simplified Chinese with listening language "+listen);
            }
            foreach(var lang in PairLanguage.Available) {
                settings.ListenSourceLanguage=lang.Code=="en"?"ja":"en";
                await api.Transcribe(settings,Wave,ui,CancellationToken.None,lang);
                Check(handler.LanguageHint==lang.Code.Split('-')[0],"Original microphone requests "+lang.Code+" independently of listening");
            }
            await api.Transcribe(settings,Wave,ui,CancellationToken.None);
            Check(handler.LanguageHint==null,"Automatic speech does not inherit the previous lock or listening language");
            settings.Recognition=QuickPresets.DeepSeek(1,"test");
            Check(Api.FileOnlyRecognition(new EndpointSettings {Url=QuickPresets.DeepSeekRecognition+"/?v=1"})&&
                !Api.FileOnlyRecognition(new EndpointSettings {Url="https://remote.example.invalid/v1/tools/asr"}),
                "File-only ASR detection handles manually entered provider URLs without disabling compatible routes");
            Check(await api.Transcribe(settings,Wave,ui,CancellationToken.None,japanese)=="今日一緒に遊ばない？"&&handler.LanguageHint==null,
                "DeepSeek microphone ASR uses its file-only protocol");
            string tag=null;
            int requests=handler.Recognitions;
            string heard=await api.Transcribe(settings,Wave,ui,CancellationToken.None,detectedLanguage:value=>tag=value);
            bool refuse;
            Check(handler.Recognitions==requests+1&&tag=="ja"&&SpeechMode.Resolve(heard,tag,chinese,japanese,"",out refuse)==japanese,
                "One ASR request supplies both original text and optional language metadata");
            int calls=handler.Translations;
            var reference=await api.IdentifyAndReference(settings,handler.Transcript,japanese,chinese,ui,CancellationToken.None);
            Check(handler.Rules.Contains("Style defaults")&&handler.Rules.Contains("VRChat"),"Original-mode reference uses the shared translation defaults");
            Check(reference.Source==japanese&&reference.Text==handler.Translation&&handler.Translations==calls+1&&handler.Recognitions==requests+1,
                "Shared scripts reuse the reference translation without repeating recognition");
            calls=handler.Translations;
            await Reject(()=>api.TranslateVrMicrophone(settings,"今天想一起玩吗？",japanese,chinese,ui,CancellationToken.None),
                "Clear Mandarin is rejected before sending a Japanese-only reply for translation");
            await Reject(()=>api.TranslateVrMicrophone(settings,"مرحبا كيف حالك",japanese,chinese,ui,CancellationToken.None),
                "An unrelated writing system is rejected as microphone input");
            Check(handler.Translations==calls,"Clearly mismatched microphone text does not call the translation endpoint");
            handler.SourceMatches=false;
            await Reject(()=>api.TranslateVrMicrophone(settings,"東京",japanese,chinese,ui,CancellationToken.None),
                "Uncertain shared Han characters cannot turn into a reverse-direction reply");
            await Reject(()=>api.RevisePair(settings,"今日一緒に遊ばない？","今天一起玩吗？","もう少し丁寧に",
                chinese,ui,CancellationToken.None,japanese,true,japanese,fixedVoiceTarget:true),
                "Voice revision rejects an unconfirmed instruction language");
            handler.SourceMatches=true;
            handler.Target="ja";
            await Reject(()=>api.TranslateVrMicrophone(settings,handler.Transcript,japanese,chinese,ui,CancellationToken.None),
                "A reply explicitly labeled as a different target is rejected");
            handler.Target="zh-Hans";
            handler.Translation=handler.Transcript;
            await Reject(()=>api.TranslateVrMicrophone(settings,handler.Transcript,japanese,chinese,ui,CancellationToken.None),
                "Japanese text mislabeled as Simplified Chinese is rejected");
            handler.Translation="可以一起玩吗？";
            Check(await api.RevisePair(settings,handler.Transcript,"今天一起玩吗？","もう少し丁寧に",chinese,ui,
                CancellationToken.None,japanese,true,japanese,fixedVoiceTarget:true)=="可以一起玩吗？"&&
                handler.Rules.Contains("language of change_request")&&handler.Rules.Contains("Require Japanese (ja)"),
                "VR voice revisions preserve the fixed input and output languages");
        }
    }

    sealed class FixedVrMicrophoneHandler : HttpMessageHandler {
        public string Reported="ja";
        public string LanguageHint,Rules,Target="zh-Hans",Transcript="今日一緒に遊ばない？",Translation="今天一起玩吗？";
        public bool SourceMatches=true;
        public int Translations,Recognitions,ReferenceChecks;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            string content;
            if(request.Content is MultipartFormDataContent) {
                Recognitions++;
                var multipart=(MultipartFormDataContent)request.Content;
                var language=multipart.FirstOrDefault(part=>part.Headers.ContentDisposition.Name.Trim('"')=="language");
                LanguageHint=language==null?null:await language.ReadAsStringAsync();
                content=Json.Write(new{text=Transcript,language=Reported});
            } else {
                Translations++;
                var payload=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                Rules=Json.Str(Json.Obj(((System.Collections.IList)payload["messages"])[0]),"content");
                if(Rules.Contains("source_matches"))ReferenceChecks++;
                string reply=Json.Write(new {source_language="ja",source_matches=SourceMatches,target_language=Target,
                    lines=SourceMatches?new[]{Translation}:new string[0]});
                content=Json.Write(new {choices=new[]{new {finish_reason="stop",message=new {content=reply}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(content)};
        }
    }

    static void CheckSteamVrQuit() {
        var type=typeof(VrRuntime);
        const BindingFlags members=BindingFlags.Instance|BindingFlags.NonPublic;
        var runtime=(VrRuntime)FormatterServices.GetUninitializedObject(type);
        type.GetField("system",members).SetValue(runtime,new IntPtr(1));
        var events=new SteamVrQuitEvents();
        var slots=new Dictionary<string,Delegate> {
            {"1:29",Delegate.CreateDelegate(type.GetNestedType("SystemEvent",BindingFlags.NonPublic),events,
                typeof(SteamVrQuitEvents).GetMethod("Poll"))},
            {"1:44",Delegate.CreateDelegate(type.GetNestedType("AcknowledgeQuit",BindingFlags.NonPublic),events,
                typeof(SteamVrQuitEvents).GetMethod("Acknowledge"))}
        };
        type.GetField("functions",members).SetValue(runtime,slots);
        events.Pending.Enqueue(701);
        Check(!runtime.QuitRequested()&&events.Acknowledgements==0,"Another application exiting does not disconnect the SteamVR overlay");
        events.Pending.Enqueue(700);
        Check(runtime.QuitRequested(),"The SteamVR shutdown event is detected");
        runtime.ConfirmQuit();
        Check(events.Acknowledgements==1,"The overlay acknowledges shutdown through the matching OpenVR interface");
    }

    // Emulate a Framework HTTP stream that ignores ReadAsync's token after headers.
    sealed class StalledBody : MemoryStream {
        readonly TaskCompletionSource<int> read=new TaskCompletionSource<int>();
        public volatile int CancellingThread;
        public bool DisposedOnCaller,Started;
        public override Task<int> ReadAsync(byte[] bytes,int offset,int count,CancellationToken token) {
            Started=true;
            return read.Task;
        }
        protected override void Dispose(bool disposing) {
            if(disposing&&!read.Task.IsCompleted) {
                DisposedOnCaller=Thread.CurrentThread.ManagedThreadId==CancellingThread;
                read.TrySetException(new IOException("stream closed"));
            }
            base.Dispose(disposing);
        }
    }
    sealed class StalledHandler : HttpMessageHandler {
        internal readonly List<StalledBody> Streams=new List<StalledBody>();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            var body=new StalledBody();
            Streams.Add(body);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(body)});
        }
    }
    static async Task CheckStreamingCancellation(Settings settings) {
        foreach(bool speech in new[]{false,true}) {
            var handler=new StalledHandler();
            using(var api=new Api(handler))
            using(var stop=new CancellationTokenSource()) {
                Task work=speech?(Task)api.SynthesizeJapanese(settings,"テスト",stop.Token):
                    api.ResearchGlossaryBatch(settings,"Deadlock",new GlossaryBatch("test","",true),
                        PairLanguage.Get("en"),PairLanguage.Get("ja"),new string[0],new InterfaceText("en"),stop.Token);
                Check(handler.Streams.Count==(speech?1:2)&&handler.Streams.All(s=>s.Started),
                    "Stalled "+(speech?"speech":"catalog")+" test reached the body without external I/O");
                foreach(var stream in handler.Streams)stream.CancellingThread=Thread.CurrentThread.ManagedThreadId;
                stop.Cancel();
                foreach(var stream in handler.Streams)stream.CancellingThread=0;
                if(await Task.WhenAny(work,Task.Delay(3000))!=work)throw new Exception("Stalled response survived cancellation");
                bool cancelled=false;
                try {await work;}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled&&handler.Streams.All(s=>!s.DisposedOnCaller),
                    "Cancelling "+(speech?"speech":"catalog")+" closes stalled streams away from the caller");
            }
        }
    }

    static void CheckServerLifetime() {
        const BindingFlags members=BindingFlags.Instance|BindingFlags.NonPublic;
        using(var child=Process.Start(new ProcessStartInfo {
            FileName=typeof(ProtocolTests).Assembly.Location,Arguments="--lifetime-probe",
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
        }))
        using(var runtime=(VrRuntime)FormatterServices.GetUninitializedObject(typeof(VrRuntime))) {
            var handle=VrRuntime.WatchServer(child.Id);
            try {
                typeof(VrRuntime).GetField("serverPid",members).SetValue(runtime,child.Id);
                typeof(VrRuntime).GetField("serverExit",members).SetValue(runtime,handle);
                Check(handle!=null&&runtime.SameServer,"Overlay watches the original process without opening SteamVR");
            } finally {child.StandardInput.Close();}
            Check(child.WaitForExit(5000)&&!runtime.SameServer,"A server exit invalidates the overlay even if its PID could be reused");
            runtime.Dispose();
            Check(handle.IsClosed,"Repeated overlay disposal releases the process watch");
        }
    }

    static void CheckAudioReopen() {
        var config=new Settings{ListenMode="device",ListenDevice="simulated-output"};
        var signal=new ListenSignal();
        foreach(uint code in new uint[]{0x88890004,0x88890026,0x88890010,0x80070490}) {
            int calls=0;
            ListenSession.FollowSource(config,signal,(pid,id,token)=>{
                if(pid!=0||id!=config.ListenDevice)throw new Exception("Changed audio source");
                if(++calls==1) {
                    signal.Reset(ListenSignalPhase.Connected);
                    throw new System.Runtime.InteropServices.COMException("transient",unchecked((int)code));
                }
            },CancellationToken.None);
            Check(calls==2,"A transient audio interruption reopens only the original endpoint "+code.ToString("X8"));
        }
        int attempts=0;
        using(var stop=new CancellationTokenSource()) {
            ListenSession.FollowSource(config,signal,(pid,id,token)=>{
                attempts++;stop.CancelAfter(30);
                throw new System.Runtime.InteropServices.COMException("lost",unchecked((int)0x88890004));
            },stop.Token);
            Check(attempts==1&&stop.IsCancellationRequested,"Stopping listening interrupts a pending reconnect");
        }
        attempts=0;
        bool denied=false;
        try {
            ListenSession.FollowSource(config,signal,(pid,id,token)=>{
                attempts++;throw new UnauthorizedAccessException();
            },CancellationToken.None);
        } catch(UnauthorizedAccessException) {denied=true;}
        Check(denied&&attempts==1,"Permission errors are surfaced immediately without retrying or switching devices");
        attempts=0;
        bool missing=false;
        try {
            ListenSession.FollowSource(config,signal,(pid,id,token)=>{
                attempts++;throw new System.Runtime.InteropServices.COMException("missing",unchecked((int)0x80070490));
            },CancellationToken.None);
        } catch(System.Runtime.InteropServices.COMException) {missing=true;}
        Check(missing&&attempts==1,"A missing saved device does not delay the initial setup error");
    }

    static void CheckRecordedBuffer() {
        var storage=new byte[]{1,2,3,4,5,6,255,255};
        foreach(int rate in new[]{16000,24000,48000}) {
            var clip=Recorder.Wav(storage,rate,6);
            Check(clip.Length==50&&BitConverter.ToInt32(clip,4)==42&&BitConverter.ToInt32(clip,24)==rate&&
                BitConverter.ToInt32(clip,28)==rate*2&&BitConverter.ToInt32(clip,40)==6&&
                clip.Skip(44).SequenceEqual(storage.Take(6)),"WAV includes only recorded PCM at "+rate+" Hz");
        }
        var append=typeof(Recorder).GetMethod("AppendPcm",BindingFlags.Instance|BindingFlags.NonPublic);
        using(var recorder=new Recorder()) {
            append.Invoke(recorder,new object[]{storage});
            Check(recorder.Stop().SequenceEqual(Recorder.Wav(storage)),"Manual recording excludes unused buffer capacity");
        }
        using(var recorder=new Recorder()) {
            var full=new byte[Recorder.MaxPcmBytes+4];
            full[Recorder.MaxPcmBytes-1]=99;
            append.Invoke(recorder,new object[]{full});
            var clip=recorder.Stop();
            Check(clip.Length==Recorder.MaxPcmBytes+44&&clip.Last()==99,"Maximum length preserves the complete final sample");
        }
    }

    static void CheckNearPauseSpeakerSplit() {
        var cases=new[] {
            new {Alternate=false,Pause=9,Floor=0,Split=false},
            new {Alternate=true,Pause=9,Floor=0,Split=true},
            new {Alternate=true,Pause=3,Floor=0,Split=true},
            new {Alternate=true,Pause=3,Floor=12,Split=false}
        };
        foreach(var scenario in cases) {
            var clips=new List<byte[]>();
            var reasons=new List<string>();
            var a=Enumerable.Repeat((short)3500,ListenSegments.Frame).ToArray();
            var b=scenario.Alternate?Enumerable.Repeat((short)-3500,ListenSegments.Frame).ToArray():a;
            var splitter=new ListenSegments((wave,overlap)=>clips.Add(wave),frame=>Math.Abs((int)frame[0])>scenario.Floor?1:0,
                (end,pause,reason)=>reasons.Add(reason),speakerChanged:(left,right)=>Math.Sign(left[0])!=Math.Sign(right[0]));
            var leftFrames=a.Select(sample=>sample/32768f).ToArray();
            var rightFrames=b.Select(sample=>sample/32768f).ToArray();
            var gap=Enumerable.Repeat(scenario.Floor/32768f,ListenSegments.Frame).ToArray();
            var silence=new float[ListenSegments.Frame];
            for(int i=0;i<50;i++) splitter.Feed(leftFrames,leftFrames.Length,ListenSegments.SampleRate);
            for(int i=0;i<scenario.Pause;i++) splitter.Feed(gap,gap.Length,ListenSegments.SampleRate);
            for(int i=0;i<50;i++) splitter.Feed(rightFrames,rightFrames.Length,ListenSegments.SampleRate);
            for(int i=0;i<23;i++) splitter.Feed(silence,silence.Length,ListenSegments.SampleRate);
            splitter.Finish();
            if(scenario.Split) Check(clips.Count==2&&reasons[0]=="speaker-change"&&
                BitConverter.ToInt16(clips[0],44)>0&&BitConverter.ToInt16(clips[1],44+10*ListenSegments.Frame*2)<0,
                "A confirmed input change after "+scenario.Pause+" quiet frames keeps both speakers' voiced frames");
            else Check(clips.Count==1&&reasons[0]=="pause",
                scenario.Alternate?"A shallow three-frame valley does not cause an early speaker cut":
                    "A normal short pause in the same voice does not cause an extra segmentation");
        }
    }

    static void CheckVrListeningCaptionQueue() {
        var ui=new InterfaceText("zh-Hans");
        var start=DateTime.Now;
        var target=PairLanguage.Get("zh-Hans");
        var queue=new VrListeningCaptionQueue();
        var entries=new List<ListenSession.Line> {
            new ListenSession.Line(1,start,"one",.3,target,speaker:ListenSpeakers.Unknown)
        };
        var first=queue.Select(entries,10,0,0,start.AddMilliseconds(300));
        Check(first.Number==1&&first.Speaker==ListenSpeakers.Unknown,
            "Bilingual HUD can show a recognized original with no known speaker or finished translation");
        entries[0]=entries[0].WithSpeaker(1).WithResult("一",.6,ListenSession.LineState.Translated);
        entries.Add(new ListenSession.Line(2,start.AddMilliseconds(350),"two",.2,target,"二",.5,ListenSession.LineState.Translated,speaker:2));
        entries.Add(new ListenSession.Line(3,start.AddMilliseconds(800),"three",.2,target,"三",.5,ListenSession.LineState.Translated,speaker:1));
        var enriched=queue.Select(entries,10,0,850,start.AddMilliseconds(1150));
        Check(enriched.Number==1&&enriched.Speaker==1&&enriched.Translation=="一"&&
            ListenSpeakers.Caption(1,ui).Contains("1"),
            "Speaker and translation results update the original caption in place");
        Check(queue.Select(entries,10,0,1250,start.AddMilliseconds(1550)).Number==2&&
            queue.Select(entries,10,0,2520,start.AddMilliseconds(2820)).Number==3,
            "Fast replies enter the VR HUD in order without a newer result skipping the middle caption");
        queue.Reset();
        entries[0]=new ListenSession.Line(1,start,"one",.3,target);
        Check(queue.Select(entries,11,1,0,start).Number==2,
            "Translation-only display waits for an actual translation instead of showing raw text");
        queue.Reset();
        Check(queue.Select(entries,12,0,10000,start.AddSeconds(20))==null,
            "Expired lines are retained in history instead of replaying as fresh HUD captions");
        var slow=new ListenSession.Line(7,start,"waiting",.1,target);
        queue.Select(new[]{slow},13,0,0,start,3);
        var translated=slow.WithResult("刚到的翻译",3.4,ListenSession.LineState.Translated);
        Check(queue.Select(new[]{translated},13,0,3400,start.AddSeconds(3.4),3)==translated&&
            queue.VisibleUntil>=4650,"A current translation arriving after the original fades gets a reading window");
        long expiry=queue.VisibleUntil;
        queue.Select(new[]{translated.WithSpeaker(2)},13,0,4000,start.AddSeconds(4),3);
        Check(queue.VisibleUntil==expiry,"A speaker correction cannot prolong or resurrect a caption");
        var next=new ListenSession.Line(8,start.AddSeconds(4),"next",.1,target);
        Check(queue.Select(new[]{translated,next},13,0,4100,start.AddSeconds(4.1),3)==next&&
            queue.Select(new[]{translated,next},13,1,4150,start.AddSeconds(4.15),3)==null,
            "A late translation never delays the new turn or replays after a display-mode switch");
        Check(queue.Select(new[]{translated.ForHistory()},14,0,5000,start.AddSeconds(5))==null,
            "A completed history-only entry cannot reappear after resetting the caption queue");
    }

    static void CheckListeningProcessSelection() {
        var start=new DateTime(2026,1,1);
        var processes=new Dictionary<int,ListenCapture.ProcessCandidate> {
            {80,new ListenCapture.ProcessCandidate(start,true)},
            {950,new ListenCapture.ProcessCandidate(start.AddSeconds(2),false)},
            {72,new ListenCapture.ProcessCandidate(start.AddSeconds(3),false)}
        };
        var parents=new Dictionary<int,int> {{950,80},{72,300},{300,80}};
        Check(ListenCapture.ChooseProcessRoot(processes,parents)==80,
            "Process-audio capture selects the main process over workers with larger and smaller PIDs");
        processes[80]=new ListenCapture.ProcessCandidate(start,false);
        processes[950]=new ListenCapture.ProcessCandidate(start.AddSeconds(2),true);
        Check(ListenCapture.ChooseProcessRoot(processes,parents)==80,
            "A browser worker with a window cannot displace its running main process");
        parents[950]=420;
        Check(ListenCapture.ChooseProcessRoot(processes,parents)==950,
            "An independent app window takes priority over a separate headless instance");
    }

    sealed class SteamVrQuitEvents {
        internal readonly Queue<uint> Pending=new Queue<uint>();
        internal int Acknowledgements;
        public bool Poll(out VrEvent item,uint size) {
            item=new VrEvent();
            if(Pending.Count==0) return false;
            item.Type=Pending.Dequeue();
            return true;
        }
        public void Acknowledge() {Acknowledgements++;}
    }
    static void CheckSettingsRecovery() {
        string originalFolder=Settings.Folder;
        string folder=Path.Combine(Path.GetTempPath(),"vrc-settings-check-"+Guid.NewGuid().ToString("N"));
        Settings.Folder=folder;
        try {
            string archive;
            Check(!Settings.Load(out archive).InitialSetupSeen&&archive==null&&!Directory.Exists(folder),
                "Fresh startup does not create a recovery backup prematurely");
            Directory.CreateDirectory(folder);
            var expected=new Settings {InitialSetupSeen=true,InterfaceLanguage="ja",MyLanguage="zh-Hans",
                OtherLanguage="ja",DesktopRecordShortcut=1234,DesktopAppearance="ivory"};
            expected.Translation=Profile("https://translate.example.invalid/v1/chat/completions","test-model","test-recovery-key");
            expected.SetCaptureProfile("headset-test",new VrCaptureProfile {Width=84,LocalY=29,Completed=true});
            int terms=expected.Glossaries.Sum(category=>category.Terms.Length);
            File.WriteAllText(Settings.FilePath,Json.Write(expected));
            Check(!File.Exists(Settings.BackupPath)&&Settings.Load(out archive).MyLanguage=="zh-Hans"&&
                archive==null&&File.Exists(Settings.BackupPath),
                "The first healthy upgrade load protects an existing profile");
            expected.OtherLanguage="fr";
            expected.Save();
            const string damaged="{\"InterfaceLanguage\":";
            File.WriteAllText(Settings.FilePath,damaged);
            var restored=Settings.Load(out archive);
            var vr=restored.GetCaptureProfile("headset-test");
            Check(archive!=null&&File.ReadAllText(archive)==damaged&&File.Exists(Settings.FilePath),
                "Recovery keeps the damaged original and replaces the live profile atomically");
            Check(restored.InitialSetupSeen&&restored.InterfaceLanguage=="ja"&&restored.OtherLanguage=="fr"&&
                restored.DesktopRecordShortcut==1234&&restored.DesktopAppearance=="ivory"&&vr.Completed&&vr.Width==84&&
                vr.LocalY==29&&restored.Glossaries.Sum(category=>category.Terms.Length)==terms&&
                restored.Translation.Key()=="test-recovery-key"&&!File.ReadAllText(Settings.BackupPath).Contains("test-recovery-key"),
                "Recovery restores the latest preferences, encrypted key, glossary, shortcut and headset calibration");
            Check(Settings.Load(out archive).OtherLanguage=="fr"&&archive==null,
                "Restart uses the recovered profile without repeating recovery");
            File.WriteAllText(Settings.BackupPath,"null");
            File.WriteAllText(Settings.FilePath,damaged);
            bool rejected=false;
            try {Settings.Load(out archive);} catch(SettingsFormatException) {rejected=true;}
            Check(rejected&&File.ReadAllText(Settings.FilePath)==damaged&&File.ReadAllText(Settings.BackupPath)=="null",
                "When both copies are invalid recovery retains both files");
        } finally {
            Settings.Folder=originalFolder;
            if(Directory.Exists(folder)) Directory.Delete(folder,true);
        }
    }
    static void CheckSpeakerAndVoiceSend() {
        var ui=new InterfaceText("zh-Hans");
        var source=new ListenSession.Line(7,DateTime.Now,"こんにちは",1,PairLanguage.Get("zh-Hans"),speaker:2);
        var history=new VrHistory();
        history.UpdateListening(1,source);
        int originalId=history.Entries[0].Id;
        history.SetListeningAlias(1,2,"小林");
        history.UpdateListening(1,source.WithResult("你好",2,ListenSession.LineState.Translated));
        Check(history.Entries[0].Id==originalId&&history.Entries[0].Caption(ui)=="小林"&&
            history.Entries[0].Translation=="你好","Speaker labels and aliases survive a late translation without changing the message");
        history.UpdateListening(2,source.WithSpeaker(2));
        Check(history.Entries[0].Caption(ui)=="说话人 2"&&history.Entries[1].Caption(ui)=="小林",
            "Speaker aliases are scoped to the current listening session");
        var options=new Settings {VoiceSendOutput="audio-a",ListenSpeakers=false,ListenMode="device",ListenDevice="audio-a"};
        var restored=options.Clone();
        Check(!restored.ListenSpeakers&&restored.VoiceSendOutput=="audio-a"&&VoiceSendRules.Conflicts(restored,restored.VoiceSendOutput),
            "Output and speaker settings persist and a route cannot be looped into its own listener");
        restored.ListenMode="vrchat";
        Check(!VoiceSendRules.Conflicts(restored,restored.VoiceSendOutput),"Process listening and explicit virtual rendering are independent");
        Check(VoiceSendRules.Automatic(true,true,true,true)&&!VoiceSendRules.Automatic(false,true,true,true)&&
            !VoiceSendRules.Automatic(true,false,true,true)&&!VoiceSendRules.Automatic(true,true,false,true)&&
            !VoiceSendRules.Automatic(true,true,true,false),"Automatic voice requires the same arm, an enabled switch and an ordinary recording");
        Check(VoiceSendRules.Fresh(0,Stopwatch.Frequency*8)&&!VoiceSendRules.Fresh(0,Stopwatch.Frequency*9),
            "Queued automatic speech expires so it cannot be played out of context");
        restored.Translation=QuickPresets.DeepSeek(0,"test-speaker");
        Check(VoiceSendRules.SpeechProfile(restored,"ja").Voice=="stella"&&VoiceSendRules.SpeechProfile(restored,"de")==null,
            "Japanese uses Stella while an unsupported language requires a configured speech service");
        restored.Speech=new EndpointSettings {Url="https://speech.example.invalid/v1/audio/speech",Model="test",Voice="custom"};
        Check(VoiceSendRules.SpeechProfile(restored,"de")==restored.Speech,
            "Other translated languages use the explicitly configured speech service");
        Check(ListenCapture.IsVirtualSendName("音创社扬声器 (VB-Audio Cable A)")&&
            ListenCapture.IsVirtualSendName("VoiceMeeter Input")&&!ListenCapture.IsVirtualSendName("Speakers (Realtek)"),
            "A renamed virtual cable is discoverable without allowing physical speaker fallback");
        Check(!VoiceSendRules.IsSafeAutomaticInput("音创社麦克风 (VB-Audio Cable A)")&&
            VoiceSendRules.IsSafeAutomaticInput("麦克风 (Virtual Desktop Audio)"),
            "Automatic voice prevents virtual-cable microphone feedback while accepting the headset's PC microphone");
        Check(ListenCapture.CableKind("CABLE Input (VB-Audio Virtual Cable)")==""
            &&ListenCapture.CableKind("音创社麦克风 (VB-Audio Cable A)")=="A"
            &&ListenCapture.CableKind("VoiceMeeter Input (VB-Audio VoiceMeeter VAIO)")==null
            &&ListenCapture.CableKind("CABLE Input (Realtek Audio)")==null,
            "Voice output requires a dedicated VB-CABLE pair and rejects shared mixers and physical speakers");
        using(var packaged=typeof(VoiceCableSetup).Assembly.GetManifestResourceStream("VRCTranslate.VBCable.Pack46"))
            Check(packaged!=null&&VoiceCableSetup.DriverPackageMatches(packaged),"The executable embeds the exact verified vendor driver package");
        using(var unrelated=new MemoryStream(new byte[]{1,2,3}))
            Check(!VoiceCableSetup.DriverPackageMatches(unrelated),"Unverified driver payloads are rejected");
        Check(ListenCapture.MonoVoiceWave(VoiceOutputDialog.VoiceTestTone()).Length==12044,
            "Route tests use a short generated tone instead of a recording");
        var stereo=Recorder.Wav(new byte[]{4,0,12,0,0,0,20,0},24000);
        stereo[22]=2;stereo[32]=4;Buffer.BlockCopy(BitConverter.GetBytes(96000),0,stereo,28,4);
        var mono=ListenCapture.MonoVoiceWave(stereo);
        Check(mono.Length==48&&BitConverter.ToInt32(mono,24)==24000&&BitConverter.ToInt16(mono,44)==8&&
            BitConverter.ToInt16(mono,46)==10,"Stereo speech is mixed to valid mono PCM at its original sample rate");
        var converted=ListenCapture.VoicePcm(new byte[]{0,0,232,3},0,4,24000,48000,2);
        Check(converted.Length==16&&BitConverter.ToInt16(converted,4)==500&&BitConverter.ToInt16(converted,6)==500&&
            BitConverter.ToInt16(converted,12)==1000&&BitConverter.ToInt16(converted,14)==1000,
            "Exclusive playback matches the cable format without adding sound from another source");
    }
    static async Task CheckIncomingSpeech() {
        var settings=new Settings();
        settings.Translation=Profile("https://translate.example.invalid/v1/chat/completions","text-model","test-text");
        settings.MyLanguage="zh-Hans";settings.OtherLanguage="ja";
        Check(PairLanguage.ListenSource(settings.ListenSourceLanguage)==null&&
            PairLanguage.ListenTarget(settings,new InterfaceText("fr")).Code=="fr",
            "Listening defaults to automatic source and the app language rather than the reply pair");
        settings.ListenSourceLanguage="en";settings.ListenTargetLanguage="de";
        var restored=settings.Clone();
        Check(PairLanguage.ListenSource(restored.ListenSourceLanguage).Code=="en"&&
            PairLanguage.ListenTarget(restored,new InterfaceText("fr")).Code=="de",
            "Custom listening languages persist independently");
        var handler=new PairHandler();
        using(var api=new Api(handler)) {
            handler.Result=new[]{"我们一起去看看那个世界吧。"};
            const string outsidePair="Vamos conhecer aquele mundo.";
            var result=await api.TranslateIncoming(settings,outsidePair,PairLanguage.Get(settings.MyLanguage),new InterfaceText("en"),CancellationToken.None);
            Check(result=="我们一起去看看那个世界吧"&&handler.Incoming==outsidePair&&
                handler.Rules.Contains("Simplified Chinese")&&!handler.Rules.Contains("Japanese"),
                "Listening accepts a source outside the two selected languages and uses only the personal target");
            var ja=PairLanguage.ListenSource("ja");
            var ui=new InterfaceText("en");
            int calls=handler.Calls;
            Check(await api.TranslateIncoming(settings,"مرحبا بالعالم。",PairLanguage.Get("de"),ui,CancellationToken.None,ja)==null&&
                handler.Calls==calls,
                "Japanese listening discards an Arabic transcript locally even when it has Japanese punctuation");
            handler.SourceMatches=false;
            handler.Result=new[]{"Heute gehen wir ins Spiel"};
            Check(await api.TranslateIncoming(settings,"今天我们去玩吧",PairLanguage.Get("de"),ui,CancellationToken.None,ja)==null&&
                handler.Rules.Contains("Japanese (ja)")&&handler.Rules.Contains("into German"),
                "A Chinese transcript is discarded despite shared Han script and a model-supplied translation");
            handler.SourceMatches=null;
            Check(await api.TranslateIncoming(settings,"今日は遊びに行こう",PairLanguage.Get("de"),ui,CancellationToken.None,ja)==null,
                "A provider reply without language confirmation is not shown in fixed-source mode");
            handler.SourceMatches=true;
            Check(await api.TranslateIncoming(settings,"今日は遊びに行こう",PairLanguage.Get("de"),ui,CancellationToken.None,ja)==
                "Heute gehen wir ins Spiel",
                "A confirmed Japanese transcript is translated into the separate target");
            Check(await api.TranslateIncoming(settings,"営業中",PairLanguage.Get("de"),ui,CancellationToken.None,ja)==
                "Heute gehen wir ins Spiel","Kanji-only Japanese reaches language verification");
            handler.SourceMatches=null;
            handler.Result=new string[0];
            Check(await api.TranslateIncoming(settings,"[noise]",PairLanguage.Get(settings.MyLanguage),new InterfaceText("en"),CancellationToken.None)=="",
                "The listening translation can omit an unintelligible clip");
        }
    }
    static void CheckListenSignal() {
        var ui=new InterfaceText("en");
        var signal=new ListenSignal();
        int level;
        bool heard;
        Check(ListenWindow.SignalStatus(ui,signal,"QA.exe",out level,out heard)==ui.Get("listenPreparing"),
            "An unopened capture source is connecting");
        signal.Reset(ListenSignalPhase.Waiting);
        Check(ListenWindow.SignalStatus(ui,signal,"QA.exe",out level,out heard)==ui.Get("listenWaiting","QA.exe")&&level==0,
            "An absent process is distinct from an open, silent source");
        signal.Reset(ListenSignalPhase.Connected);
        signal.Observe(new float[480],480);
        Check(ListenWindow.SignalStatus(ui,signal,"",out level,out heard)==ui.Get("listenAudioSilent")&&level==0,
            "A connected, silent source does not indicate audio");
        var wave=Enumerable.Repeat(.10f,480).ToArray();
        signal.Observe(wave,wave.Length);
        Check(ListenWindow.SignalStatus(ui,signal,"",out level,out heard)==ui.Get("listenAudioDetected")&&level>0&&heard,
            "Local source level reacts to a non-silent packet");
        signal.Reset(ListenSignalPhase.Waiting);
        Check(signal.Read(out level,out heard)==ListenSignalPhase.Waiting&&level==0&&!heard,
            "Losing the selected process also clears its former audio level");
    }
    sealed class SlowIncomingHandler : HttpMessageHandler {
        internal int Asr,Translations;
        internal readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            string raw;
            if(request.Content is MultipartFormDataContent) {
                raw=Json.Write(new{text="We are going to the station in group "+Interlocked.Increment(ref Asr)});
            } else {
                int index=Interlocked.Increment(ref Translations);
                if(index==1) await Task.WhenAny(Release.Task,Task.Delay(6000,token)).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                raw=Json.Write(new{choices=new[]{new{message=new{content=Json.Write(new{source_matches=true,lines=new[]{"第"+index+"组"}})}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(raw)};
        }
    }
    static async Task CheckSlowIncomingTranslation() {
        int rate;
        var audio=ListeningFixture(out rate);
        foreach(string source in new[]{"","en"}) {
            var handler=new SlowIncomingHandler();
            var settings=new Settings {ListenSpeakers=false,ListenSourceLanguage=source,
                Recognition=Profile("http://127.0.0.1:1/asr","test",""),
                Translation=Profile("http://127.0.0.1:1/mt","test","")};
            var finished=new List<ListenSession.Line>();
            var desktop=new List<ListenSession.Line>();
            var history=new VrHistory();
            using(var api=new Api(handler)) {
                var run=new ListenSession(settings,PairLanguage.Get("zh-Hans"),new InterfaceText("en"),api,m=>{},line=>{
                    lock(finished) {
                        PairWindow.UpdateIncomingListening(desktop,line);
                        history.UpdateListening(1,line);
                        if(line.State!=ListenSession.LineState.Translated)return;
                        finished.Add(line);
                        if(line.Number==3) handler.Release.TrySetResult(true);
                    }
                },contextApiOverride:api);
                await run.Run((feed,t)=>{for(int n=0;n<3;n++)feed(audio,audio.Length,rate);},null);
            }
            Check(handler.Asr==3&&handler.Translations==3&&finished.Select(l=>l.Number).SequenceEqual(new[]{2,3,1})&&
                finished[2].HistoryOnly&&!finished[0].HistoryOnly&&!finished[1].HistoryOnly,
                "A slow incoming translation yields to new replies without duplicating requests ("+source+")");
            Check(desktop.Select(l=>l.Number).SequenceEqual(new[]{1,2,3})&&desktop[0].HistoryOnly&&
                history.Entries.Select(l=>l.ListenNumber).SequenceEqual(new[]{3,2,1})&&history.Entries[2].HistoryOnly&&
                history.Entries[2].Translation=="第1组"&&PairWindow.SelectVrListeningLine(desktop,1,DateTime.Now).Number==3,
                "Delayed speech updates the same desktop and wrist records without taking the current caption");
        }
    }
    static async Task CheckCancelledRequests() {
        var settings=new Settings();
        settings.Recognition=settings.Ocr=settings.Speech=settings.Translation=Profile("http://127.0.0.1:1/mock","model","");
        settings.Speech.Voice="mock";
        var handler=new SlowIncomingHandler();
        handler.Release.TrySetResult(true);
        using(var api=new Api(handler)) {
            var gone=new CancellationToken(true);
            var ui=new InterfaceText("en");
            var en=PairLanguage.Get("en");var fr=PairLanguage.Get("fr");
            int stopped=0;
            foreach(var op in new Func<Task>[]{
                ()=>api.TranslatePair(settings,"Hello",en,fr,ui,gone),
                ()=>api.TranslateIncoming(settings,"Hello",fr,ui,gone),
                ()=>api.Transcribe(settings,Wave,ui,gone,en),
                ()=>api.SynthesizeSpeech(settings.Speech,"Hello",ui,gone),
                ()=>api.RecognizeScreenshot(settings,new byte[1],ui,gone),
                ()=>api.TranslateScreenshotLayout(settings,new VrCaptureInput(new byte[1],null),
                    new[]{new ScreenOcrBlock("Hello")},fr,ui,gone)
            }) {
                try {await op();} catch(OperationCanceledException) {stopped++;}
            }
            Check(stopped==6&&handler.Translations==0&&handler.Asr==0,
                "Already cancelled text, listening, recording, speech and screenshot requests never reach the transport");
        }
    }
    static async Task CheckFixedListeningSession() {
        var heard=new System.Collections.Concurrent.ConcurrentQueue<ListenSession.Line>();
        var handler=new MixedListenReply();
        var settings=new Settings {ListenSourceLanguage="ja"};
        settings.Recognition=QuickPresets.DeepSeek(1,"test");
        settings.Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","test-model","");
        int rate;
        var clip=ListeningFixture(out rate);
        using(var api=new Api(handler)) {
            var session=new ListenSession(settings,PairLanguage.Get("zh-Hans"),new InterfaceText("en"),api,message=>{},heard.Enqueue);
            await session.Run((feed,token)=>{
                for(int i=0;i<3;i++) feed(clip,clip.Length,rate);
            },null);
        }
        var displayed=heard.ToArray();
        Check(handler.Recognized==3&&handler.LanguageChecks==2&&
            displayed.Select(line=>line.State).SequenceEqual(new[]{ListenSession.LineState.Pending,ListenSession.LineState.Translated})&&
            displayed.All(line=>line.Original=="今日は遊びに行こう")&&displayed[1].Translation=="今天一起去玩吧",
            "A fixed Japanese listening session publishes neither the Arabic nor the Chinese transcript to captions or history");
    }
    static float[] ListeningFixture(out int rate) {
        var sample=QuickPresets.Fixture("wav");
        rate=BitConverter.ToInt32(sample,24);
        for(int at=12;at+8<=sample.Length;) {
            int length=BitConverter.ToInt32(sample,at+4);
            if(Encoding.ASCII.GetString(sample,at,4)=="data") {
                var samples=new float[length/2+rate];
                for(int i=0;i<length/2;i++) samples[i]=BitConverter.ToInt16(sample,at+8+i*2)/32768f;
                return samples;
            }
            at+=8+length+(length&1);
        }
        throw new InvalidOperationException("Missing listening fixture audio.");
    }
    sealed class MixedListenReply : HttpMessageHandler {
        int recognized,checkedLanguage;
        internal int Recognized {get {return recognized;}}
        internal int LanguageChecks {get {return checkedLanguage;}}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            string raw;
            if(request.RequestUri.AbsolutePath.EndsWith("/tools/asr",StringComparison.Ordinal)) {
                int index=Interlocked.Increment(ref recognized)-1;
                var messages=new[]{"مرحبا بالعالم","今天我们去玩吧","今日は遊びに行こう"};
                raw=Json.Write(new{text=index<messages.Length?messages[index]:""});
            } else {
                Interlocked.Increment(ref checkedLanguage);
                var payload=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                var messages=(System.Collections.IList)payload["messages"];
                var input=Json.Read<Dictionary<string,object>>(Json.Str(Json.Obj(messages[1]),"content"));
                bool japanese=Json.Str(input,"transcript")=="今日は遊びに行こう";
                string result=Json.Write(new {source_matches=japanese,lines=japanese?new[]{"今天一起去玩吧"}:new string[0]});
                raw=Json.Write(new{choices=new[]{new{message=new{content=result}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(raw)};
        }
    }
    static void CheckListeningBoundaries() {
        var output=new List<byte[]>();
        var splitter=new ListenSegments((wave,overlap)=>output.Add(wave),null);
        var frame=new short[ListenSegments.Frame];
        Action<int,bool> feed=(count,voice)=>{for(int i=0;i<count;i++)splitter.Push(frame,voice);};
        feed(50,false);
        Check(output.Count==0,"Silence alone creates no recognition requests");
        feed(18,true);feed(10,false);feed(18,true);feed(21,false);
        Check(output.Count==0,"A sentence with a short mid-speech pause does not split early");
        feed(1,false);
        Check(output.Count==1&&BitConverter.ToInt32(output[0],24)==16000&&BitConverter.ToInt16(output[0],22)==1,
            "A completed sentence emits one 16 kHz mono WAV");
        feed(260,true);feed(9,false);
        Check(output.Count==2,"Long speech can emit after a shorter natural pause");
        feed(346,true);feed(4,false);feed(35,true);feed(24,false);
        Check(output.Count==4&&output[3].Length>ListenSegments.Frame*2*18&&
            output[2].Length<44+12*16000*2&&output.All(x=>x.Length<=44+12*16000*2),
            "The long-speech cap preserves post-boundary speech in the next clip");
        int beforeMedium=output.Count;
        feed(182,true);feed(13,false);
        Check(output.Count==beforeMedium,"A medium segment does not split on the short-pause threshold");
        feed(1,false);
        Check(output.Count==beforeMedium+1,"After about six seconds, a natural pause closes the segment sooner");
        double end=0;
        string ended=null;
        var final=new ListenSegments((wave,overlap)=>output.Add(wave),samples=>.95f,
            (position,pause,reason)=>{end=position;ended=reason;});
        var ending=new float[ListenSegments.Frame*8+100];
        final.Feed(ending,ending.Length,16000);
        final.Finish();final.Finish();
        Check(ended=="end-of-input"&&Math.Abs(end-ending.Length/16000d)<.00001&&
            output.Count==beforeMedium+2&&output.Last().Length==44+ending.Length*2,
            "Ending a finite recording reports its exact final sample and flushes once without fabricated silence");
        var reasons=new List<string>();
        int emitted=0;
        var cap=new ListenSegments((wave,overlap)=>emitted++,samples=>.95f,
            (position,pause,reason)=>reasons.Add(reason));
        cap.Feed(new float[12*16000],12*16000,16000);
        cap.Finish();
        Check(emitted==1&&reasons.SequenceEqual(new[]{"limit"}),
            "The 12-second hard stop does not retranscribe its overlap when the source immediately ends");
        CheckListeningEnergyValleys();
        Check(ListenSession.RemoveOverlap("Let's go to that world","world with Kiki")=="with Kiki"&&
            ListenSession.RemoveOverlap("今天还是去看看","看看那个世界")=="那个世界"&&
            ListenSession.RemoveOverlap("Let's restart","start again")=="start again",
            "Only real boundary text overlaps are removed");
    }
    static void CheckListeningEnergyValleys() {
        var reasons=new List<string>();
        var lengths=new List<int>();
        float probability=0;
        Func<ListenSegments> create=()=>new ListenSegments((wave,overlap)=>lengths.Add((wave.Length-44)/2),
            samples=>probability,(position,pause,reason)=>reasons.Add(reason));
        var splitter=create();
        Action<int,float,float> feed=(frames,amplitude,score)=>{
            probability=score;
            var samples=Enumerable.Repeat(amplitude,frames*ListenSegments.Frame).ToArray();
            splitter.Feed(samples,samples.Length,ListenSegments.SampleRate);
        };
        feed(193,.02f,.99f);
        feed(7,.0001f,.2f);
        Check(reasons.Count==0,"A brief energy valley alone cannot cut a long segment early");
        feed(1,.0001f,.2f);
        Check(reasons.SequenceEqual(new[]{"confirmed-pause"}),"A deep valley and low speech confidence allow an earlier pause");
        reasons.Clear();lengths.Clear();splitter=create();
        feed(40,.02f,.99f);feed(8,.0001f,.2f);
        Check(reasons.Count==0,"A short utterance keeps the usual pause threshold even at a deep valley");
        reasons.Clear();lengths.Clear();splitter=create();
        feed(310,.02f,.99f);feed(5,.0001f,.8f);feed(60,.02f,.99f);
        splitter.Finish();
        Check(reasons.SequenceEqual(new[]{"limit-valley","end-of-input"})&&
            lengths[0]==313*ListenSegments.Frame&&lengths.Sum()==375*ListenSegments.Frame,
            "At the hard stop, a quiet valley keeps both sides of the audio even when VAD stays high");
    }
    static async Task CheckListeningRecovery() {
        const int rate=ListenSegments.SampleRate;
        var samples=new byte[]{1,2,3,4};
        var padded=ListenSession.PadRecognitionWave(Recorder.Wav(samples,rate));
        const int leading=rate*2*300/1000, trailing=rate*2*500/1000;
        Check(BitConverter.ToInt32(padded,24)==rate&&BitConverter.ToInt32(padded,40)==leading+samples.Length+trailing&&
            padded.Skip(44).Take(leading).All(x=>x==0)&&
            padded.Skip(44+leading).Take(samples.Length).SequenceEqual(samples)&&
            padded.Skip(44+leading+samples.Length).All(x=>x==0),
            "Recognition recovery pads 300 ms before and 500 ms after the original PCM without editing it");
        var shortSpeech=Recorder.Wav(new byte[rate],rate);
        var originalSpeech=Recorder.Wav(new byte[rate+2],rate);
        var normalSpeech=Recorder.Wav(new byte[rate*2],rate);
        Check(ListenSession.RecognitionRetryWave(shortSpeech,originalSpeech,true,false)==originalSpeech&&
            ListenSession.RecognitionRetryWave(shortSpeech,null,true,false)==null,
            "A subsecond empty result retries only when there is a qualified original clip");
        Check(ListenSession.RecognitionRetryWave(normalSpeech,originalSpeech,true,false)==normalSpeech&&
            ListenSession.RecognitionRetryWave(normalSpeech,originalSpeech,false,true)==originalSpeech&&
            ListenSession.RecognitionRetryWave(normalSpeech,originalSpeech,false,false)==null,
            "Normal silent retries stay intact and only a fixed-language mismatch can retry a nonempty transcript");
        const string previous="There we go. Thank you.";
        Check(ListenSession.ReadNewContextText(previous,"There we go, thank you. Hello!")=="Hello!"&&
            ListenSession.ReadNewContextText(previous,"There we go, thank you.")==""&&
            ListenSession.ReadNewContextText(previous,"There we go. Thanks. Hello!")=="",
            "Context recovery emits only the new words after an independently verified full prefix");
        Check(ListenSession.ReadNewContextText("I can't hear you.","I can’t hear you. Back, back.")=="Back, back."&&
            ListenSession.ReadNewContextText(previous,"There we go. Thank you. 你好。")==""&&
            ListenSession.ReadNewContextText("See you.","See you. Hello.")=="",
            "Context recovery handles apostrophes without guessing a language or trusting a weak prefix");
        var joined=ListenSession.JoinRecognitionContext(Recorder.Wav(samples,rate),Recorder.Wav(new byte[]{5,6},rate));
        const int contextPause=rate*2*280/1000;
        Check(BitConverter.ToInt32(joined,40)==samples.Length+contextPause+2+trailing&&
            joined.Skip(44).Take(samples.Length).SequenceEqual(samples)&&joined.Skip(44+samples.Length).Take(contextPause).All(x=>x==0)&&
            joined.Skip(44+samples.Length+contextPause).Take(2).SequenceEqual(new byte[]{5,6}),
            "Context audio keeps exact clips in chronological order with a fixed silent separator");
        var configuration=new Settings{Recognition=Profile("http://127.0.0.1:9000/v1/audio/transcriptions","asr-model","")};
        var ui=new InterfaceText("en");
        var handler=new EmptyAsrHandler();
        using(var api=new Api(handler)) {
            Check(await api.Transcribe(configuration,Wave,ui,CancellationToken.None,allowEmpty:true)=="",
                "An explicit empty recognition result is available to the listening retry");
            await Reject(()=>api.Transcribe(configuration,Wave,ui,CancellationToken.None),
                "Ordinary voice transcription continues to report an empty recognition result");
            handler.Response="{}";
            await Reject(()=>api.Transcribe(configuration,Wave,ui,CancellationToken.None,allowEmpty:true),
                "Malformed recognition replies are not eligible for a silence retry");
        }
    }
    sealed class EmptyAsrHandler : HttpMessageHandler {
        internal string Response="{\"text\":\"   \"}";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Response)});
        }
    }
    static async Task CheckListeningRetryPriority() {
        int rate;
        var clip=ListeningFixture(out rate);
        var phrase=clip.Take(Array.FindLastIndex(clip,sample=>Math.Abs(sample)>.002f)+1).ToArray();
        clip=phrase.Concat(new float[rate/8]).Concat(phrase).Concat(new float[rate]).ToArray();
        foreach(bool newSpeech in new[]{false,true}) {
            var handler=new ListeningRetryBurst(newSpeech);
            var heard=new System.Collections.Concurrent.ConcurrentQueue<ListenSession.Line>();
            var events=new System.Collections.Concurrent.ConcurrentQueue<string>();
            var settings=new Settings {
                Recognition=Profile("http://127.0.0.1:9000/v1/audio/transcriptions","test-model",""),
                Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","test-model","")
            };
            using(var api=new Api(handler)) {
                var session=new ListenSession(settings,PairLanguage.Get("zh-Hans"),new InterfaceText("en"),api,
                    message=>{},heard.Enqueue,(number,kind,age)=>events.Enqueue(kind));
                await session.Run((feed,token)=>{
                    feed(clip,clip.Length,rate);
                    if(!newSpeech) return;
                    if(!handler.RetryStarted.Task.Wait(5000)) throw new InvalidOperationException("Recognition retry did not start.");
                    feed(clip,clip.Length,rate);
                },null);
            }
            string actual=newSpeech?"New spoken line":"Recovered spoken line";
            var originals=heard.Where(x=>x.State==ListenSession.LineState.Pending).Select(x=>x.Original);
            Check(originals.SequenceEqual(new[]{actual})&&handler.Requests==(newSpeech?3:2)&&
                events.Contains(newSpeech?"recognition_retry_yielded":"recognition_recovered"),
                newSpeech?"Fresh speech preempts an in-flight empty-result retry":
                    "A retry can still recover an isolated utterance when no newer speech is waiting");
        }
    }
    sealed class ListeningRetryBurst : HttpMessageHandler {
        readonly bool newSpeech;
        int requests;
        internal int Requests {get {return requests;}}
        internal readonly TaskCompletionSource<bool> RetryStarted=new TaskCompletionSource<bool>();
        internal ListeningRetryBurst(bool newSpeech) {this.newSpeech=newSpeech;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            string result;
            if(request.Content is MultipartFormDataContent) {
                int attempt=Interlocked.Increment(ref requests);
                if(attempt==2) {
                    RetryStarted.TrySetResult(true);
                    if(newSpeech) await Task.Delay(Timeout.Infinite,token).ConfigureAwait(false);
                }
                result=Json.Write(new{text=attempt==1?"":newSpeech?"New spoken line":"Recovered spoken line"});
            } else {
                result=Json.Write(new{choices=new[]{new{message=new{content="{\"lines\":[\"听到的话\"]}"}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(result)};
        }
    }
    static async Task CheckListeningContextPriority() {
        int rate;
        var audio=ListeningFixture(out rate);
        var heard=new System.Collections.Concurrent.ConcurrentQueue<ListenSession.Line>();
        var live=new ContextPriorityHandler(false);
        var background=new ContextPriorityHandler(true);
        var first=new TaskCompletionSource<bool>();
        var next=new TaskCompletionSource<bool>();
        var settings=new Settings {
            Recognition=Profile("http://127.0.0.1:9000/v1/audio/transcriptions","test-model",""),
            Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","test-model","")
        };
        using(var api=new Api(live))
        using(var retry=new Api(background)) {
            var session=new ListenSession(settings,PairLanguage.Get("zh-Hans"),new InterfaceText("en"),api,message=>{},line=>{
                heard.Enqueue(line);
                if(line.Number==1&&line.State==ListenSession.LineState.Pending) first.TrySetResult(true);
                if(line.Number==3&&line.State==ListenSession.LineState.Translated) next.TrySetResult(true);
            },contextApiOverride:retry);
            await session.Run((feed,token)=>{
                feed(audio,audio.Length,rate);
                if(!first.Task.Wait(5000)) throw new InvalidOperationException("The first clip was not recognized.");
                feed(audio,audio.Length,rate);
                if(!background.Started.Task.Wait(5000)) throw new InvalidOperationException("The short clip did not start context recovery.");
                feed(audio,audio.Length,rate);
                if(!next.Task.Wait(1200)) throw new InvalidOperationException("The new translation waited for the held recovery.");
                background.Release.TrySetResult(true);
            },null);
        }
        var completed=heard.Where(line=>line.State==ListenSession.LineState.Translated).ToArray();
        Check(completed.Select(line=>line.Number).SequenceEqual(new[]{1,3,2})&&
            completed[2].Recovered&&completed[2].HistoryOnly&&completed[2].Original=="Hello."&&
            heard.Count(line=>line.Number==2)==1,
            "New audio is recognized and translated while old recognition is held; only the recovered suffix arrives once for history");
    }
    sealed class ContextPriorityHandler : HttpMessageHandler {
        readonly bool background;
        int requests;
        internal readonly TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>(),Release=new TaskCompletionSource<bool>();
        internal ContextPriorityHandler(bool background) {this.background=background;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            const string previous="Meet me by the mirror.";
            string result;
            if(request.Content is MultipartFormDataContent) {
                int attempt=Interlocked.Increment(ref requests);
                if(background) {
                    Started.TrySetResult(true);
                    var completed=await Task.WhenAny(Release.Task,Task.Delay(Timeout.Infinite,token)).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    result=Json.Write(new{text=previous+" Hello."});
                } else result=Json.Write(new{text=attempt==1?previous:attempt==2?"":"A new sentence."});
            } else result=Json.Write(new{choices=new[]{new{message=new{content="{\"lines\":[\"听到的话\"]}"}}}});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(result)};
        }
    }
    static void CheckListeningBackfillHistory() {
        var now=DateTime.Now;
        var language=PairLanguage.Get("zh-Hans");
        var old=new ListenSession.Line(1,now,"First",.2,language);
        var recovered=new ListenSession.Line(2,now,"Recovered",.6,language,"补译",1,
            ListenSession.LineState.Translated,recovered:true,historyOnly:true);
        var fresh=new ListenSession.Line(3,now,"Last",.2,language);
        var desktop=new List<ListenSession.Line>();
        var wrist=new VrHistory();
        var queue=new VrListeningCaptionQueue();
        foreach(var line in new[]{old,fresh,recovered,recovered}) {
            PairWindow.UpdateIncomingListening(desktop,line);
            wrist.UpdateListening(1,line);
        }
        Check(desktop.Select(line=>line.Number).SequenceEqual(new[]{1,2,3})&&
            wrist.Entries.Select(item=>item.ListenNumber).SequenceEqual(new[]{3,2,1})&&
            wrist.Entries[1].HistoryOnly&&wrist.Entries[1].Translation=="补译",
            "Desktop and VR history insert the late pair in place, including duplicate delivery");
        Check(PairWindow.SelectVrListeningLine(desktop,0,now.AddSeconds(.8))==fresh&&
            PairWindow.SelectVrListeningLine(desktop,1,now.AddSeconds(.8))==fresh,
            "A recovered history entry cannot replace a newer original while the newer translation is pending");
        for(int mode=0;mode<3;mode++) {
            queue.Reset();
            Check(queue.Select(new[]{recovered},1,mode,0,now.AddSeconds(1))==null,
                "A reset HUD does not replay a late recovery in listening display mode "+mode);
        }
    }
    static void CheckVrListeningCaptions() {
        var start=new DateTime(2026,1,1);
        var language=PairLanguage.Get("zh-Hans");
        var first=new ListenSession.Line(1,start,"First",.2,language);
        var second=new ListenSession.Line(2,start.AddSeconds(.5),"Second",.2,language);
        var history=new List<ListenSession.Line>{first,second};
        Check(PairWindow.SelectVrListeningLine(history,0,start.AddSeconds(.7))==second,
            "VR shows a new original immediately while there are no translated pairs");
        history[0]=first.WithResult("第一句",1,ListenSession.LineState.Translated);
        var held=PairWindow.SelectVrListeningLine(history,0,start.AddSeconds(1.2));
        Check(held.Number==1&&held.Original=="First"&&held.Translation=="第一句",
            "An earlier translation that arrives behind newer speech is shown with its own original in VR");
        Check(PairWindow.SelectVrListeningLine(history,2,start.AddSeconds(1.2))==second&&
            PairWindow.SelectVrListeningLine(history,0,start.AddSeconds(3.1))==second&&
            PairWindow.SelectVrListeningLine(history,1,start.AddSeconds(3.1))==history[0],
            "Original-only mode stays live and bilingual mode resumes the new original when the pair expires");
        history[1]=second.WithResult("第二句",1.7,ListenSession.LineState.Translated);
        Check(PairWindow.SelectVrListeningLine(history,0,start.AddSeconds(2.2))==history[1],
            "A completed latest pair immediately replaces the previous pair");
    }
    static void CheckVrHistory() {
        var target=PairLanguage.Get("zh-Hans");
        var ui=new InterfaceText("en");
        var history=new VrHistory();
        int changes=0;history.Changed+=()=>changes++;
        history.AddResult("", "ignored",false);
        history.AddResult("My question?","私の質問？",false);
        var first=new ListenSession.Line(1,DateTime.Now,"First original",.1,target);
        history.UpdateListening(1,first);
        Check(history.Entries[0].ClipboardText()=="First original","Copying a pending listening entry uses its available original text");
        int id=history.Entries[0].Id;
        history.AddResult("Sign text","标牌文字",true);
        history.UpdateListening(1,first.WithResult("第一句译文",.3,ListenSession.LineState.Translated));
        Check(history.Entries.Count==3&&history.Entries[0].Source==VrHistorySource.Screenshot&&
            history.Entries[1].Id==id&&history.Entries[1].Original=="First original"&&
            history.Entries[1].TranslationText(ui)=="第一句译文"&&history.Entries[2].Source==VrHistorySource.Reply,
            "Reply, listening and screenshot history use newest-first order and update a listening pair in place");
        Check(changes==4&&history.Entries[1].ClipboardText()=="First original"+Environment.NewLine+Environment.NewLine+"第一句译文",
            "The shared history notifies views and copies both sides of a completed entry together");
        var restarted=new ListenSession.Line(1,DateTime.Now,"After restart",.1,target);
        history.UpdateListening(2,restarted);
        Check(history.Entries[0].Id!=id&&history.Entries[0].TranslationText(ui)==ui.Get("listenTranslating"),
            "A new listening session can reuse line numbering without replacing earlier history");
        history.InterruptListening();
        Check(history.Entries[0].TranslationText(ui)==ui.Get("listenLineInterrupted")&&history.Entries[2].Id==id,
            "Stopping listening marks pending history items and preserves completed pairs");
        for(int i=1;i<=VrHistory.Limit;i++) history.AddResult("Original "+i,"Translation "+i,false);
        int revision=history.Revision;
        history.UpdateListening(1,first.WithResult("Late translation",1,ListenSession.LineState.Translated));
        Check(history.Entries.Count==VrHistory.Limit&&history.Entries[0].Original=="Original 30"&&
            history.Entries[VrHistory.Limit-1].Original=="Original 1"&&history.Revision==revision,
            "History keeps thirty bounded pairs and a late update cannot recreate an evicted row");
    }
    static void CheckChatbox() {
        string[] lines=Enumerable.Repeat("x",VrcChatbox.LineLimit).ToArray();
        Check(VrcChatbox.Validate(new string('文',144))==ChatboxResult.Ready&&
            VrcChatbox.Validate(new string('文',145))==ChatboxResult.TooLong&&
            VrcChatbox.Validate(String.Join("\n",lines))==ChatboxResult.Ready&&
            VrcChatbox.Validate(String.Join("\n",lines)+"\nx")==ChatboxResult.TooLong,
            "Chatbox admits the documented character and explicit line boundaries");
        using(var receiver=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) {
            receiver.Client.ReceiveTimeout=1200;
            var sender=new VrcChatbox(((IPEndPoint)receiver.Client.LocalEndPoint).Port);
            string preview="你好！\r\n一緒に遊ぶ？ 🐾\r\nSee you at 8:30.";
            Check(sender.Submit(preview,0)==ChatboxResult.Submitted&&
                ReadChatboxPacket(receiver)=="你好！\n一緒に遊ぶ？ 🐾\nSee you at 8:30.",
                "Loopback receives the exact UTF-8 Chinese, Japanese, English, emoji and line breaks");
            Check(sender.Submit(preview,Stopwatch.Frequency/4)==ChatboxResult.Duplicate&&
                sender.Submit("  \n",0)==ChatboxResult.Empty&&sender.Submit("x\0x",0)==ChatboxResult.Invalid&&
                sender.Submit("\ud800",0)==ChatboxResult.Invalid&&
                sender.Submit(new string('x',145),0)==ChatboxResult.TooLong&&receiver.Available==0,
                "Whitespace, invalid Unicode, excess length and a rapid duplicate send no packet");
            Check(sender.Submit(preview,Stopwatch.Frequency)==ChatboxResult.Submitted&&
                ReadChatboxPacket(receiver)==VrcChatbox.Normalize(preview),"The same reply can be sent again after the brief duplicate window");
            Check(sender.Submit("Different reply",Stopwatch.Frequency+1)==ChatboxResult.Submitted&&
                ReadChatboxPacket(receiver)=="Different reply","The duplicate guard does not block a different reply");
        }
    }
    static string ReadChatboxPacket(UdpClient receiver) {
        var source=new IPEndPoint(IPAddress.Any,0);
        byte[] packet=receiver.Receive(ref source);
        if(!source.Address.Equals(IPAddress.Loopback)||packet.Length%4!=0) throw new FormatException("Invalid loopback OSC packet");
        int offset=0;
        Func<string> next=()=>{
            int end=Array.IndexOf(packet,(byte)0,offset);
            if(end<0) throw new FormatException("OSC terminator missing");
            string text=new UTF8Encoding(false,true).GetString(packet,offset,end-offset);
            offset=(end/4+1)*4;
            for(int i=end;i<offset;i++) if(packet[i]!=0) throw new FormatException("Invalid OSC string padding");
            return text;
        };
        if(next()!="/chatbox/input"||next()!=",sTT") throw new FormatException("Unexpected Chatbox address or arguments");
        string result=next();
        if(offset!=packet.Length) throw new FormatException("Unexpected Chatbox packet tail");
        return result;
    }
    static void CheckVrInputFocus() {
        var gate=new VrWristAttention();
        Check(!gate.Update(0,70,true,false,false)&&!gate.Update(1000,55,true,false,false)&&
              !gate.Update(1020,8,true,false,false)&&!gate.Update(1100,8,true,false,false)&&
              !gate.Update(1110,30,true,false,false),"A ray or a passing glance cannot wake the wrist");
        Check(!gate.Update(1200,20,true,false,false)&&gate.Update(1300,20,true,false,false)&&
              gate.Update(1600,30,true,false,false)&&gate.Update(1700,40,true,false,false)&&
              gate.Update(1879,40,true,false,false)&&!gate.Update(1880,40,true,false,false),
              "Gaze dwell and hysteresis are independent of visual fading");
        Check(gate.Update(2000,80,true,false,true)&&gate.Update(2020,70,true,true,false)&&
              gate.Update(3000,80,true,true,false)&&!gate.Update(3001,80,true,false,false),
              "Recall is immediate and looking away during a press retains only this drag");
        Check(gate.Update(3200,20,true,false,true)&&!gate.Update(3210,8,false,true,false)&&
              !gate.Update(3400,8,true,false,false),"Lost tracking cancels capture and requires a fresh glance");
        var head=VrTransform.At(0,0,0);
        var edge=VrTransform.At(.25f,0,-.5f);
        Check(VrWristAttention.Degrees(head,edge,.24f)<20&&VrWristAttention.Degrees(head,edge,.04f)>20&&
              VrWristAttention.Degrees(head,VrTransform.At(0,0,.5f),.4f)>90,
              "Nearby corners count, a distant small panel or one behind the player does not");
        edge.XX=0;edge.ZZ=0;edge.XZ=1;edge.ZX=-1;
        Check(VrWristAttention.Degrees(head,edge,.24f)>20&&
              VrWristAttention.Degrees(head,VrTransform.At(.5f,0,-.25f),1)>32,
              "An edge-on or very close panel cannot consume the peripheral field");
        Check(VrPanel.HiddenShortcut("record")&&VrPanel.HiddenShortcut("confirm")&&VrPanel.HiddenShortcut("listen")&&
              !VrPanel.HiddenShortcut("voice")&&!VrPanel.HiddenShortcut("text"),"Hiding only the wrist preserves speech keys but not a stale pointed send");

        var focus=new VrInputFocus();
        Check(focus.Update(10,true,false,false),
            "The first ray hit enables SteamVR mouse input without a second frame");
        Check(focus.Update(50,false,false,false)&&!focus.Update(391,false,false,false),
            "Pointer focus tolerates brief tracking loss and releases off the panel");
        focus.Update(400,true,false,false);
        Check(focus.Update(900,false,true,false),
            "A held control retains focus when dragged outside the overlay");
        Check(!focus.Update(910,true,true,true)&&!focus.Active,
            "The dashboard takes over even when the wrist panel was interactive");
        Check(!focus.Update(920,false,true,false)&&focus.Update(930,true,false,false),
            "Returning from the dashboard requires a fresh hit");
        focus.Reset();
        Check(!focus.Update(940,false,false,false),
            "A hidden panel cannot retain an earlier pointer focus");
    }
    static void CheckVrGrip() {
        uint none=VrRuntime.NoDevice;
        Check(VrPanel.GripPointerDevice(2,1,2)==2&&VrPanel.GripPointerDevice(1,2,2)==none&&
            VrPanel.GripPointerDevice(none,2,2)==2&&VrPanel.GripPointerDevice(none,1,2)==none&&
            VrPanel.GripPointerDevice(0,none,2)==none,
            "Overlay grip only accepts the hand opposite the selected wrist");
        var placement=new VrPlacement();
        var anchor=VrTransform.At(-.20f,1f,.15f);
        var start=VrTransform.At(.20f,1f,.20f);
        var offset=VrPlacement.WristOffset(1);
        placement.Edit(anchor*offset,1);
        Check(!placement.CanGrab(2,2,true,true,1000)&&!placement.CanGrab(2,2,false,true,1010)&&
            !placement.CanGrab(2,2,true,false,1040)&&placement.CanGrab(2,2,true,true,1110),
            "Polling requires a new squeeze and tolerates a shortly delayed pointer hit");
        placement.Grab(2,start);
        var changed=VrTransform.At(.40f,1.15f,.20f);
        placement.Move(changed);
        var beforeRelease=placement.World;
        VrTransform saved,release;
        Check(placement.Release(anchor,out release)&&placement.Editing&&!placement.Holding&&
            placement.Offset(anchor,out saved)&&Math.Abs((anchor*saved).X-beforeRelease.X)<.0001f&&
            Math.Abs((anchor*saved).Y-beforeRelease.Y)<.0001f,
            "Release attaches the overlay to the wrist without locking the placement");
        var raised=VrTransform.At(anchor.X+.15f,anchor.Y+.2f,anchor.Z);
        placement.Follow(raised,offset);
        Check(Math.Abs(placement.World.X-beforeRelease.X-.15f)<.0001f&&Math.Abs(placement.World.Y-beforeRelease.Y-.2f)<.0001f,
            "Moving the wrist immediately after release carries the overlay");
        Check(placement.Grab(2,changed)&&placement.Move(start)&&placement.Release(raised,out release),
            "The opposite hand can perform another drag before Lock is pressed");
        var alternate=VrTransform.At(.25f,.9f,.15f);
        var prior=placement.World;
        Check(placement.ChangeAnchor(2,alternate,out release)&&placement.DragHand==1&&
            Math.Abs((alternate*release).X-prior.X)<.0001f&&Math.Abs((alternate*release).Y-prior.Y)<.0001f,
            "Changing the edited wrist keeps the panel in place and switches which hand grabs it");
    }
    static void CheckScreenshot() {
        var desktop=new Rectangle(-1920,0,3840,1080);
        Check(ScreenSnipRegion.IsCursorRestricted(new Rectangle(0,0,1920,1080),desktop)&&
            ScreenSnipRegion.IsCursorRestricted(new Rectangle(20,50,1,1),desktop)&&
            !ScreenSnipRegion.IsCursorRestricted(desktop,desktop)&&
            !ScreenSnipRegion.IsCursorRestricted(Rectangle.Empty,desktop),
            "The screenshot overlay detects both a fullscreen cursor lock and a single-pixel lock");
        var area=ScreenSnipRegion.DragRegion(new Point(70,60),new Point(-5,10),new Size(100,100));
        Check(area==new Rectangle(0,10,70,50),"ScreenSnip normalizes reverse drags and clamps to the captured image");
        using(var bitmap=new Bitmap(100,100)) {
            using(var graphics=Graphics.FromImage(bitmap)) { graphics.Clear(Color.Red);graphics.FillRectangle(Brushes.Blue,area); }
            using(var bytes=new MemoryStream(ScreenSnipRegion.EncodeRegion(bitmap,area)))
            using(var cropped=new Bitmap(bytes))
                Check(cropped.Size==area.Size&&cropped.GetPixel(0,0).ToArgb()==Color.Blue.ToArgb()&&
                    cropped.GetPixel(cropped.Width-1,cropped.Height-1).ToArgb()==Color.Blue.ToArgb(),
                    "The OCR image contains only selected pixels");
        }
        var ui=new InterfaceText("en");
        var providerOutput=Json.Write(new{pages=new[]{new{finish_reason="stop",
            text="<｜ref｜>こんにちは。<｜/ref｜><｜box｜>[[1,2,3,4]]<｜/box｜>\nまたね。"}}});
        Check(Api.ParseScreenshotOcr(providerOutput,ui)=="こんにちは。\nまたね。","OCR preserves text and line breaks without service markup");
        var sign=Json.Write(new{pages=new[]{new{finish_reason="stop",
            text="<table><tr><td></td><td>入口はこちら</td></tr><tr><td>21:00</td><td>Lobby &amp; Cafe</td></tr></table>\n<room>"} }});
        Check(Api.ParseScreenshotOcr(sign,ui)=="入口はこちら\n21:00  Lobby & Cafe\n<room>",
            "OCR unwraps provider table cells while retaining the text and its reading order");
    }
    static async Task CheckStella() {
        Check(PairLanguage.Available.Where(lang=>PairWindow.StellaSupports(lang.Code)).Select(lang=>lang.Code)
            .SequenceEqual(new[]{"zh-Hans","en","ja","ko","zh-Hant"}),"Stella is shown only for the five supported app selections");
        var translated=QuickPresets.DeepSeek(0,"stella-sample-key");
        Check(QuickPresets.CanReuseDeepSeekKey(translated),"Quick setup reuses one DeepSeek key for speech");
        var untrusted=Profile("https://translate.example.invalid/chat/completions","deepseek-flash","test-key");
        untrusted.Protocol="deepseek-chat";
        Check(!QuickPresets.CanReuseDeepSeekKey(untrusted),"Custom providers cannot send their key to the DeepSeek speech endpoint");
        var handler=new StellaHandler();
        using(var api=new Api(handler)) {
            var profile=QuickPresets.DeepSeek(3,translated.Key());
            var wave=await api.SynthesizeSpeech(profile,"今夜一緒に遊ばない？",new InterfaceText("en"),CancellationToken.None);
            Check(handler.Text=="今夜一緒に遊ばない？"&&handler.Voice=="stella"&&
                handler.Url==QuickPresets.DeepSeekSpeech&&handler.Key=="stella-sample-key"&&
                wave.Length==Wave.Length,"Japanese uses Stella with the official endpoint and PCM becomes WAV");
        }
    }
    static async Task CheckLanguagePair() {
        var chinese=new InterfaceText("zh-Hans");
        var english=new InterfaceText("en");
        Check(new InterfaceText("").Code=="en"&&new InterfaceText("unrecognized").Code=="en",
            "The app defaults to English");
        var locales=InterfaceText.Supported.ToArray();
        Check(locales.Length==10&&new HashSet<string>(locales).SetEquals(PairLanguage.Available.Select(language=>language.Code))&&
            locales.All(code=>PairLanguage.Available.All(language=>!string.IsNullOrWhiteSpace(language.Name(new InterfaceText(code))))),
            "Interface and translation languages share the same ten options");
        var settings=new Settings();
        Check(PairSetupWindow.NeedsOnboarding(settings),"Fresh installations show onboarding");
        settings.InitialSetupSeen=true;
        settings.InterfaceLanguage="en";
        settings.MyLanguage="ja";
        settings.OtherLanguage="ko";
        var restored=settings.Clone();
        var restoredPair=PairLanguage.Defaults(restored,new InterfaceText(restored.InterfaceLanguage));
        Check(!PairSetupWindow.NeedsOnboarding(restored)&&new InterfaceText(restored.InterfaceLanguage).Code=="en"&&
            restoredPair[0].Code=="ja"&&restoredPair[1].Code=="ko","Onboarding state, app language and translation languages round-trip independently");
        var autoPair=PairLanguage.Defaults(new Settings {MyLanguage="auto",OtherLanguage="auto"},english);
        Check(autoPair[0]==PairLanguage.Auto&&autoPair[1]!=PairLanguage.Auto,"A stored pair can contain only one automatic source");
        var oldCopy=Json.Read<Settings>("{\"AutoCopy\":true,\"AutoCopyBothDirections\":false}");
        Check(oldCopy.AutoCopy&&oldCopy.CopyBothDirections,"Old quick-auto-copy profiles use the new both-directions default");
        oldCopy.AutoCopyDirectionChosen=true;
        Check(!oldCopy.Clone().CopyBothDirections,"An explicitly chosen outgoing-only direction remains selectable and persists");
        settings.Translation=Profile("https://translate.example.invalid/v1/chat/completions","text-model","test-text");
        settings.InitialSetupSeen=false;
        Check(!PairSetupWindow.NeedsOnboarding(settings),"Upgrades with a configured translation provider skip onboarding");
        var handler=new PairHandler();
        using(var api=new Api(handler)) {
            var simplified=PairLanguage.Get("zh-Hans");
            var japanese=PairLanguage.Get("ja");
            const string first="kiki今晚一起玩吗？";
            const string second="我九点以后有空。";
            handler.Result=new[]{"kiki今夜一緒に遊ばない？","9時以降なら空いてるよ。"};
            string output=await api.TranslatePair(settings," "+first+"\r\n\r\n"+second+"  ",simplified,japanese,chinese,CancellationToken.None);
            Check(output==" kiki今夜一緒に遊ばない？\r\n\r\n9時以降なら空いてるよ  ",
                "Translation preserves line structure and spacing while removing the final full stop");
            Check(handler.Source.Length==2&&handler.Source[0]==first&&handler.Source[1]==second&&
                handler.Rules.Contains("Simplified Chinese (zh-Hans) into Japanese (ja)")&&
                !handler.ExtraFields,"Mixed text is sent verbatim as data with an explicit direction and a generic request");
            handler.Result=new[]{"今晚要不要一起玩？"};
            output=await api.TranslatePair(settings,"今夜一緒に遊ばない？",japanese,simplified,chinese,CancellationToken.None);
            Check(output=="今晚要不要一起玩？"&&handler.Rules.Contains("Japanese (ja) into Simplified Chinese (zh-Hans)"),
                "The same route translates in the reverse direction");
            handler.Result=new[]{"你好","今天有空吗？"};
            output=await api.TranslatePair(settings,"Xin chào\nBugün müsait misin?",PairLanguage.Auto,simplified,chinese,CancellationToken.None);
            Check(output=="你好\n今天有空吗？"&&handler.Source[0]=="Xin chào"&&handler.Rules.Contains("outside the app menu")&&
                handler.Rules.Contains("into Simplified Chinese (zh-Hans)"),"Automatic source routes languages outside the menu to the fixed target");
            handler.Result=new[]{"すぐ戻るよ"};
            var automaticVoice=await api.TranslateVoicePair(settings,"一会儿回来",japanese,PairLanguage.Auto,chinese,CancellationToken.None);
            Check(automaticVoice.Source==PairLanguage.Auto&&automaticVoice.Text=="すぐ戻るよ"&&handler.Rules.Contains("into Japanese (ja)"),
                "Recording with automatic input always routes into the other selected language");
            var englishTarget=PairLanguage.Get("en");
            handler.Results.Enqueue(new[]{"你今天起不来吧？","See you!"});
            handler.Results.Enqueue(new[]{"You can't get up today, can you?"});
            output=await api.TranslatePair(settings,"今日は起きられないよね？\nまたね！",japanese,englishTarget,chinese,CancellationToken.None);
            Check(output=="You can't get up today, can you?\nSee you!"&&handler.Source.SequenceEqual(new[]{"今日は起きられないよね？"})&&
                handler.Rules.Contains("into English (en)"),"A wrong-language English result retries only affected lines using the original Japanese");
            handler.Result=new[]{"你今天起不来吧？"};
            await Reject(()=>api.TranslatePair(settings,"今日は起きられないよね？",japanese,englishTarget,chinese,CancellationToken.None),
                "An unrepaired Chinese sentence is never accepted in the English pane");
            int beforeEnglish=handler.Calls;
            handler.Result=new[]{"I'm meeting 桃井 at 9."};
            output=await api.TranslatePair(settings,"9時に桃井と会う",japanese,englishTarget,chinese,CancellationToken.None);
            Check(output=="I'm meeting 桃井 at 9"&&handler.Calls==beforeEnglish+1,"English output may still contain a preserved Japanese name");
            handler.Result=new object[]{123};
            await Reject(()=>api.TranslatePair(settings,"Hola",PairLanguage.Get("es"),PairLanguage.Get("en"),english,CancellationToken.None),
                "Model output with a non-text item is rejected");
            handler.Result=new[]{"Join?"};
            await Reject(()=>api.TranslatePair(settings,"¿Jugamos?\n¡Sí!",PairLanguage.Get("es"),PairLanguage.Get("en"),english,CancellationToken.None),
                "Model output missing a line is rejected");
            var requestCount=handler.Calls;
            output=await api.TranslatePair(settings," ",PairLanguage.Get("es"),PairLanguage.Get("en"),english,CancellationToken.None);
            Check(output==""&&handler.Calls==requestCount,"Blank requests never call the provider");
            handler.SourceLanguage="ja";
            handler.Result=new[]{"今晚一起玩吗？"};
            var routed=await api.TranslateVoicePair(settings,"今夜一緒に遊ばない？",simplified,japanese,chinese,CancellationToken.None);
            Check(routed.Source==japanese&&routed.Text=="今晚一起玩吗？"&&handler.Rules.Contains("primary spoken language"),
                "Voice detection and translation use one request and can select the other language");
            handler.SourceLanguage="ambiguous";
            handler.Result=new string[0];
            routed=await api.TranslateVoicePair(settings,"kiki",simplified,japanese,chinese,CancellationToken.None);
            Check(routed.Source==null&&routed.Text=="","An ambiguous transcript is returned for manual routing");
            handler.SourceLanguage="ko";
            handler.Result=new[]{"中文"};
            await Reject(()=>api.TranslateVoicePair(settings,"안녕",simplified,japanese,chinese,CancellationToken.None),
                "The voice result rejects a source outside the chosen pair");
            requestCount=handler.Calls;
            routed=await api.TranslateVoicePair(settings,"今晚一起玩吗？",simplified,PairLanguage.Get("zh-Hant"),chinese,CancellationToken.None);
            Check(routed.Source==null&&handler.Calls==requestCount,"Spoken Mandarin does not guess between Simplified and Traditional Chinese");
        }
    }
    static EndpointSettings Profile(string url,string model,string key) {
        var profile=new EndpointSettings {Url=url,Model=model};
        profile.SetKey(key);return profile;
    }
    static async Task CheckVrCapture() {
        var eye=VrTransform.At(-.03f,0,0);
        var geometry=new VrCaptureGeometry(eye,-1.2f,.8f,-1.1f,.9f);
        Check(Math.Abs(geometry.Focus.X-.60f)<.0001f&&Math.Abs(geometry.Focus.Y-.55f)<.0001f,
            "Head-forward focus is located correctly in an asymmetric left-eye projection");
        var rect=VrCaptureGeometry.Normalize(new Point(780,700),new Point(210,173),new Rectangle(10,120,940,820));
        Check(rect==Rectangle.FromLTRB(210,173,780,700),"Reverse drags retain all four edges");
        var center=new VrCaptureGeometry(VrTransform.At(0,0,0),-1,1,-1,1);
        var narrow=new VrCaptureGeometry(VrTransform.At(.03f,0,0),-.55f,1.2f,-.85f,.85f);
        var common=VrCaptureGeometry.CommonFrame(center,narrow);
        var same=VrCaptureGeometry.CommonFrame(center,center);
        Check(common.Width<same.Width*.60f&&common.Height>common.Width,
            "A narrower right-eye projection reduces the binocular capture even when the left eye is unchanged");
        var diamond=new VrCaptureGeometry(VrTransform.At(0,0,0),-1,1,-1,1,new[]{
            new PointF(.5f,0),new PointF(1,.5f),new PointF(.5f,1),new PointF(0,.5f)});
        Check(VrCaptureGeometry.CommonFrame(center,diamond).Width<same.Width*.52f,
            "The second eye optical contour also constrains all viewfinder corners");
        var ranges=new Settings();
        ranges.VrCaptureRanges=new Dictionary<string,int[]> {{"legacy",new[]{76,92}}};
        ranges.VrCaptureProfiles["headset A"]=new VrCaptureProfile {Height=98,LocalY=-3};
        Check(ranges.Clone().GetCaptureProfile("headset A").LocalY==-3&&
            ranges.GetCaptureProfile("headset B").LocalY==0&&ranges.GetCaptureProfile("legacy").Height==92,
            "Calibration persists per headset and imports the previous width/height settings");
        var fullScale=VrCaptureGeometry.DefaultFullScale(center,diamond);
        Check(fullScale.Width==fullScale.Height,"Square projection keeps equal default dimensions");
        var tall=VrCaptureGeometry.CommonFrame(center,narrow,false);
        var tallSize=new Size(928,(int)Math.Round(928*tall.Height/tall.Width));
        var automatic=VrCaptureGeometry.DefaultFullScale(center,narrow);
        foreach(int h in new[]{0,90}) {
            var extent=VrCaptureGeometry.GuideExtent(tallSize,new VrCaptureProfile{Height=h}.Scale(automatic),true);
            Check(extent.Height==extent.Width&&extent.Width<=tallSize.Width,"Automatic square for asymmetric eyes, saved height "+h);
        }
        var custom=VrCaptureGeometry.GuideExtent(new Size(900,1200),new Size(80,90),false);
        Check(custom==new Size(720,1080),"Keep explicit rectangular calibration");
        Check(!VrCaptureGuide.AcceptPress(new VrEvent{Type=301},false,100)&&
            !VrCaptureGuide.AcceptPress(new VrEvent{Type=301,Age=.3f},true,20)&&
            VrCaptureGuide.AcceptPress(new VrEvent{Type=302},false,100),"Old or wrist-owned presses cannot anchor; releases still work");
        var guidePixels=new byte[960*1100*4];
        var reference=new byte[guidePixels.Length];
        Rectangle previous=Rectangle.Empty;
        foreach(int edge in new[]{20,180,915,88,23}) {
            var nextBox=new Rectangle(16,20,edge,edge+10);
            VrCaptureGuide.DragPixels(guidePixels,960,previous,nextBox);
            VrCaptureGuide.DragPixels(reference,960,Rectangle.Empty,nextBox);
            Check(guidePixels.SequenceEqual(reference)&&guidePixels[(22*960+18)*4+3]==225&&guidePixels[(30*960+26)*4+3]==0,
                "No ghost border or filled interior after shrinking/growing to "+edge);
            previous=nextBox;
        }
        var crop=new VrProjectedCrop(center,VrTransform.At(0,0,-1),new RectangleF(-.5f,-.25f,1,.5f),new Size(400,400));
        Check(crop.Pixels==Rectangle.FromLTRB(100,150,300,250),"Visible viewfinder and GPU crop share the same four edges");
        var manuallyRaised=new VrProjectedCrop(center,VrTransform.At(0,0,-1),new RectangleF(-.5f,-.25f,1,.5f),
            new Size(400,400),0,-5);
        Check(manuallyRaised.Pixels.Top>=129&&manuallyRaised.Pixels.Top<=130&&manuallyRaised.Pixels.X==crop.Pixels.X,
            "The negative region vertical slider moves the actual readback up without changing X");
        var draft=new VrCalibrationDraft("headset A",ranges.GetCaptureProfile("headset A"));
        draft.Profile.LocalY=-4;
        draft.Save(ranges.SetCaptureProfile);
        Check(!ranges.GetCaptureProfile("headset A").Completed&&ranges.GetCaptureProfile("headset A").LocalY==-3,
            "Early save and closing the draft leave the previous profile untouched");
        draft.Next();
        Check(draft.Step==VrCalibrationDraft.Page.Region&&!ranges.GetCaptureProfile("headset A").Completed,
            "The workflow reaches region calibration after full framing");
        draft.Next();
        draft.Save(ranges.SetCaptureProfile);
        var loaded=ranges.Clone();
        Check(loaded.GetCaptureProfile("headset A").Completed&&loaded.GetCaptureProfile("headset A").LocalY==-4&&
            !loaded.GetCaptureProfile("headset B").Completed&&!loaded.GetCaptureProfile("legacy").Completed,
            "Only a completed calibration unlocks its own headset and persists through restart");
        var turn=VrTransform.At(.06f,0,-1);
        turn.XX=turn.ZZ=(float)Math.Cos(.28);turn.XZ=(float)Math.Sin(.28);turn.ZX=-turn.XZ;
        var patch=new RectangleF(-.3f,-.18f,.6f,.36f);
        var rotated=new VrProjectedCrop(center,turn,patch,new Size(800,800));
        using(var frame=new Bitmap(rotated.Pixels.Width,rotated.Pixels.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
            using(var g=Graphics.FromImage(frame)) {
                g.Clear(Color.DarkBlue);
                for(int i=0;i<4;i++) {
                    float depth;
                    var point=center.Project(turn,patch.Left+patch.Width*(i%2==0?.1f:.9f),
                        -patch.Top-patch.Height*(i<2?.1f:.9f),out depth);
                    g.FillRectangle(Brushes.White,point.X*800-rotated.Pixels.X-3,point.Y*800-rotated.Pixels.Y-3,7,7);
                }
            }
            using(var actual=rotated.Rectify(frame,CancellationToken.None)) {
                bool corners=true;
                for(int i=0;i<4;i++) corners&=actual.GetPixel((int)(actual.Width*(i%2==0?.1f:.9f)),
                    (int)(actual.Height*(i<2?.1f:.9f))).R>200;
                Check(corners,"A tilted selection keeps the four edge glyphs at their original relative positions");
            }
        }
        var card=new Rectangle(16,79,848,465);
        Check(VrPanel.CapturePreviewTile(card,false)==Rectangle.FromLTRB(440,311,864,544)&&
            VrPanel.CapturePreviewTile(card,true)==Rectangle.FromLTRB(16,311,440,544),
            "The submitted screenshot appears in the mirrored bottom quadrant for each wrist");
        var zh=PairLanguage.Get("zh-Hans");
        var ja=PairLanguage.Get("ja");
        Check(Api.ScreenshotCjkByScript(new[]{"次の部屋に進んでください"},zh)==ja&&
            Api.ScreenshotCjkByScript(new[]{"请选择服务器"},zh)==zh&&
            Api.ScreenshotCjkByScript(new[]{"受付"},zh)==null&&
            Api.ScreenshotCjkByScript(new[]{"こちらへどうぞ","请选择服务器"},zh)==null,
            "Japanese kana, distinct Chinese and ambiguous or mixed Han text follow separate language routes");
        Check(Api.ScreenshotLanguageContext(new[]{
            new ScreenOcrBlock("次の部屋に進んでください",new[]{300,300,700,600}),
            new ScreenOcrBlock("请选择服务器",new[]{30,170,150,240})
        },new PointF(.5f,.5f)).SequenceEqual(new[]{"次の部屋に進んでください"}),
            "An unrelated side sign cannot change the source language of the central screenshot target");
        var shortcut=new VrCaptureHold();
        Check(!shortcut.Read(true,true,0)&&!shortcut.Read(true,true,1000)&&!shortcut.Read(true,false,1001)&&
            !shortcut.Read(true,true,1002)&&!shortcut.Read(true,true,1601)&&shortcut.Read(true,true,1602)&&
            !shortcut.Read(true,true,2200)&&!shortcut.Read(false,false,2201)&&!shortcut.Read(true,true,2900),
            "The controller chord requires release, fires once after the hold, and resets on input loss");
        var raw=new byte[24];
        raw[0]=230;raw[1]=20;raw[2]=9;raw[12+2]=200;
        var pointer=System.Runtime.InteropServices.GCHandle.Alloc(raw,System.Runtime.InteropServices.GCHandleType.Pinned);
        try {
            using(var pixels=VrMirrorTexture.Decode(pointer.AddrOfPinnedObject(),12,new Size(2,2),28,CancellationToken.None)) {
                Check(pixels.GetPixel(0,0).R==230&&pixels.GetPixel(0,1).B==200&&pixels.GetPixel(0,0).A==255,
                    "GPU readback converts RGBA correctly and respects row pitch");
            }
            Array.Clear(raw,0,raw.Length);
            bool rejected=false;
            try {using(var black=VrMirrorTexture.Decode(pointer.AddrOfPinnedObject(),12,new Size(2,2),28,CancellationToken.None)) {}}
            catch(InvalidOperationException) {rejected=true;}
            Check(rejected,"A black mirror cannot reach OCR");
        } finally {pointer.Free();}
        var handler=new PairHandler {Result=new[]{"入口","欢迎"}};
        using(var api=new Api(handler)) {
            var settings=new Settings {Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local","")};
            string translation=await api.TranslateScreenTo(settings,"入口\r\n\r\nBienvenue",PairLanguage.Get("zh-Hans"),
                new InterfaceText("zh-Hans"),CancellationToken.None);
            Check(translation=="入口\r\n\r\n欢迎"&&handler.Rules.Contains("Simplified Chinese (zh-Hans)")&&
                handler.Source.SequenceEqual(new[]{"入口","Bienvenue"}),"VR screenshots translate mixed sources into the player's language and preserve lines");
            handler.Result=new[]{"请进入下一个房间"};
            var reversed=await api.TranslateScreenshotPair(settings,"次の部屋に進んでください",ja,zh,
                new InterfaceText("zh-Hans"),CancellationToken.None);
            Check(reversed.Source==ja&&reversed.Text=="请进入下一个房间"&&handler.Rules.Contains("Simplified Chinese (zh-Hans)"),
                "A recognizably Japanese screenshot routes to Chinese without asking the model to guess its source");
            handler.ScreenshotLanguage="ja";
            handler.Result=new[]{"开放时间为上午九点至下午五点"};
            var fromKanji=await api.TranslateScreenshotPair(settings,"営業時間 午前九時〜午後五時",ja,zh,
                new InterfaceText("zh-Hans"),CancellationToken.None);
            Check(handler.ScreenshotLanguageChecks==1&&fromKanji.Source==ja&&fromKanji.Text=="开放时间为上午九点至下午五点",
                "Kanji-only Japanese gets contextual classification before selecting Chinese as the output");
            var en=PairLanguage.Get("en");
            var locale=new InterfaceText("zh-Hans");
            int calls=handler.Calls;
            handler.Result=new[]{"要一起去这个世界吗？"};
            var english=await api.TranslateScreenshotPair(settings,"Would you like to join this world?",zh,en,locale,CancellationToken.None);
            Check(english.Source==en&&handler.Calls==calls+1&&handler.Rules.Contains("Simplified Chinese (zh-Hans)"),
                "Clear English in a selected pair routes directly to the other language");
            calls=handler.Calls;
            var outside=await api.TranslateScreenshotPair(settings,"Would you like to join this world?",zh,ja,locale,CancellationToken.None);
            Check(outside.Source==en&&handler.Calls==calls+1&&Api.ScreenshotSourceSide(false,zh,ja,outside.Source)==1&&
                Api.ScreenshotSourceSide(true,ja,zh,outside.Source)==0&&handler.Rules.Contains("Simplified Chinese (zh-Hans)"),
                "Recognized English outside the selected pair goes to the user's fixed language across swaps");
            handler.ScreenshotLanguage="en";
            int detections=handler.ScreenshotLanguageChecks;
            var classified=await api.TranslateScreenshotPair(settings,"Audio output",ja,zh,locale,CancellationToken.None);
            Check(classified.Source==en&&handler.ScreenshotLanguageChecks==detections+1&&
                Api.ScreenshotSourceSide(false,PairLanguage.Auto,zh,en)==0&&Api.ScreenshotSourceSide(false,zh,PairLanguage.Auto,en)==1,
                "Less explicit captions use contextual detection, and an Auto pane stays the source");
            handler.ScreenshotLanguage="unknown";
            var unknown=await api.TranslateScreenshotPair(settings,"P-52",en,zh,locale,CancellationToken.None);
            Check(unknown.Source==PairLanguage.Auto&&handler.Rules.Contains("English (en)"),
                "An unclassified caption uses the user's language without surfacing a language prompt");
        }
    }
    static void CheckSpeechEnhancement() {
        Check(ListenSegments.SpeechThreshold(false,true)>.76f&&ListenSegments.SpeechThreshold(true,true)==.40f&&
            ListenSegments.SpeechThreshold(false,false)==.53f,
            "Enhanced listening rejects brief uncertain onsets and retains quiet syllables and the unfiltered fallback");
        using(var enhance=new ListenSpeechEnhancer()) {
            var samples=new short[9031];
            for(int i=0;i<samples.Length;i++) samples[i]=(short)(12000*Math.Sin(i*.137));
            var rendered=new List<short>();
            Action<short[],int> accept=(buffer,count)=>rendered.AddRange(buffer.Take(count));
            var first=samples.Take(512).ToArray();
            enhance.Feed(first,first.Length,accept);
            Check(rendered.Count==256,"Speech enhancement delays audio by exactly one analysis hop");
            var rest=samples.Skip(first.Length).ToArray();
            enhance.Feed(rest,rest.Length,accept);
            enhance.Finish(accept);
            Check(rendered.Count==samples.Length,"Speech enhancement flushes the exact final partial hop");
            double oldEnergy=samples.Sum(value=>(double)value*value);
            double newEnergy=rendered.Sum(value=>(double)value*value);
            Check(newEnergy<oldEnergy*.5,"The bundled speech model attenuates a persistent non-speech tone");
        }
    }
    static void CheckMultilingualCaptions() {
        using(var image=new Bitmap(880,556))
        using(var graphics=Graphics.FromImage(image))
        using(var desk=new Font("Microsoft YaHei UI",11))
        using(var vr=VrText.Font(17,FontStyle.Bold))
        using(var ruby=VrText.Font(15))
        using(var button=VrText.Font(22)) {
            foreach(string code in InterfaceText.Supported) {
                var language=new InterfaceText(code);
                string operation=language.Get("automaticCopy");
                Check(InterfaceCaption.Draw(graphics,operation,desk,new Rectangle(0,0,214,49),Color.White),
                    code+" displays the full automatic-copy label in a narrow desktop control");
                string choice=language.Get("listenAutoSource");
                Check(InterfaceCaption.Draw(graphics,choice,desk,new Rectangle(0,50,135,45),Color.White),
                    code+" displays language detection in the listening selector");
                foreach(string key in new[]{"captureShowScene","captureHideScene","captureText","captureImage","captureOriginalImage",
                    "editorTranslation","captureNext","captureFavorite","captureUnfavorite","captureSaveImages","captureCopyText"})
                    Check(VrText.DrawCaption(graphics,language.Get(key),vr,new Rectangle(0,96,86,50),Color.White,true),
                        code+" displays "+key+" on the VR screenshot toolbar");
                foreach(string key in new[]{"captureOriginalShort","captureTranslatedShort"})
                    Check(VrText.DrawCaption(graphics,language.Get(key),vr,new Rectangle(0,0,106,46),Color.White,true),
                        code+" fits "+key+" in the image selector");
                foreach(string key in new[]{"captureNextShot","captureNext"})
                    Check(VrText.DrawCaption(graphics,language.Get(key),button,new Rectangle(0,0,188,43),Color.White,true),
                        code+" fits "+key+" in the screenshot footer");
                Check(VrText.DrawCaption(graphics,language.Get("captureShowScene"),ruby,new Rectangle(0,0,149,46),Color.White,false),
                    code+" fits the in-view switch beside the close button");
                Check(VrText.DrawCaption(graphics,language.Get("vrListenDisplayShort"),ruby,new Rectangle(0,0,110,24),Color.White,false),
                    code+" displays the VR listening header");
                Check(VrText.DrawCaption(graphics,language.Get("listenDisplayBoth"),vr,new Rectangle(0,0,110,26),Color.White,false),
                    code+" displays the VR listening mode");
                Check(VrText.DrawCaption(graphics,language.Get("vrAutoCopy"),ruby,new Rectangle(0,0,82,45),Color.White,false)&&
                    VrText.DrawCaption(graphics,language.Get("vrRomaji"),ruby,new Rectangle(0,0,66,45),Color.White,false),
                    code+" displays the VR clipboard options");
                Check(VrText.DrawCaption(graphics,language.Get("vrCalibrationTitle"),button,new Rectangle(0,0,171,56),Color.White,true),
                    code+" displays the VR screenshot calibration action");
            }
            string device=String.Join(" ",Enumerable.Repeat("VR microphone illustration device",14));
            Check(!InterfaceCaption.Draw(graphics,device,desk,new Rectangle(0,148,115,29),Color.White),
                "An abnormally long device name requests the full-caption tooltip");
        }
    }

    static void CheckVrPageLayouts() {
        var misses=new List<string>();
        var codes=InterfaceText.Supported.ToArray();
        using(var screenshot=new Bitmap(480,270))
        using(var g=Graphics.FromImage(screenshot)) {
            g.Clear(Color.FromArgb(32,63,45));
            var input=new VrCaptureInput(VrCaptureInput.Freeze(screenshot),null);
            string sample="A sample message that wraps onto several lines and stays readable when scrolled.";
            var row=new VrCaptureBlock("今日は遊びに行こう","Let's go out today",box:new[]{130,160,810,320});
            VrCaptureResult result=null;
            var settings=new Settings();
            var frame=new VrOverlayFrame();
            var ui=new InterfaceText("en");
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
            Action<VrPanel,string,object> set=(panel,name,value)=>typeof(VrPanel).GetField(name,fields).SetValue(panel,value);
            Func<VrPanel,string,object[],object> invoke=(panel,name,args)=>typeof(VrPanel).GetMethod(name,fields).Invoke(panel,args);
            using(var font=VrText.Font(17))
            using(var panel=new VrPanel(()=>settings,()=>ui,()=>frame,(i,b)=>{},()=>{},()=>{},i=>{},(i,t)=>{})) {
                panel.History=new VrHistory();
                panel.CopyHistoryClick=entry=>true;
                panel.AutoCopyClick=panel.AutoCopyRomajiClick=()=>{};
                panel.SituationClick=panel.SituationClose=()=>{};
                panel.ReviseClick=panel.UndoClick=panel.CopyRomajiClick=panel.SendVoiceClick=i=>{};
                panel.AutoVoiceClick=()=>{};
                panel.SaveCaptureCalibration=(id,profile)=>{};
                panel.TranslateCapture=(request,token)=>Task.FromResult(result);
                var pages=0;
                int captionCount=0;
                Action<string> render=name=>{
                    var labels=new List<KeyValuePair<Rectangle,string>>();
                    VrText.CaptionTest=(text,bounds,fits)=>{
                        captionCount++;
                        if(!fits) misses.Add(ui.Code+" "+name+" "+bounds+" "+text);
                        if(new Rectangle(0,0,VrPanel.Width,VrPanel.Height).Contains(bounds)) {
                            foreach(var prior in labels.Where(label=>label.Key.IntersectsWith(bounds)))
                                misses.Add(ui.Code+" "+name+" overlapping "+prior.Value+" and "+text);
                            labels.Add(new KeyValuePair<Rectangle,string>(bounds,text));
                        }
                        else if(!name.StartsWith("history/rows")) misses.Add(ui.Code+" "+name+" out of frame "+bounds+" "+text);
                    };
                    try {panel.DrawFrame(frame);}
                    finally {VrText.CaptionTest=null;}
                    if(labels.Count==0) misses.Add(ui.Code+" "+name+" did not render any captions");
                    pages++;
                };
                foreach(string code in codes) {
                    ui=new InterfaceText(code);
                    var longest=PairLanguage.Available.OrderByDescending(l=>VrText.Measure(l.Name(ui),font,850).Width).First();
                    result=new VrCaptureResult(new[]{row},longest.Name(ui),"",input);
                    frame=new VrOverlayFrame {
                        TopLabel=ui.Get("editorSource")+" · "+longest.Name(ui),BottomLabel=ui.Get("editorTranslation")+" · "+longest.Name(ui),
                        Top=row.Original,Bottom=row.Translation,
                        CanCopyTop=true,CanCopyBottom=true,CanReadTop=true,CanReadBottom=true,
                        ChatboxTicket=0,ReviseTicket=0,VoiceTicket=0,CanUndo=true,CanConfigureAutoVoice=true,HasJapanese=true,AutoCopy=true,
                        ListenCaption=ui.Get("listenTitle"),Voice=ui.Get("recordStopShort"),Status=ui.Get("configureProvider")
                    };
                    foreach(string mode in new[]{"listenDisplayBoth","editorSource","editorTranslation"}) {
                        frame.ListenDisplay=ui.Get(mode);
                        render("main/"+mode);
                    }
                    foreach(int action in new[]{5,14,16,23,24,29,33,34,36,37,38}) {
                        set(panel,"hoveredAction",action);
                        render("main/hover-"+action);
                    }
                    set(panel,"hoveredAction",0);
                    frame.Recording=true;
                    frame.SituationRecording=true;
                    frame.Status=ui.Get("vrSituationRecording");
                    render("main/recording-condition");
                    frame.SituationRecording=false;
                    frame.ReviseRecording=true;
                    frame.Status=ui.Get("reviseSpeak");
                    render("main/revision");
                    frame.Recording=frame.ReviseRecording=false;
                    frame.Listening=frame.KeepListenPair=true;
                    frame.HeardOriginal=sample;frame.Heard=sample;
                    frame.HeardSpeaker=longest.Name(ui);
                    render("main/listening-bilingual");
                    frame.HeardSpeaker=new string('語',24);
                    render("main/listening-long-speaker");
                    frame.KeepListenPair=false;frame.HeardOriginal=frame.Heard="";
                    frame.ListenStatus=ui.Get("listenPreparing");
                    render("main/listening-wait");
                    frame.Listening=false;frame.ListenStatus="";
                    frame.CanChooseDirection=true;
                    frame.TopLabel=frame.BottomLabel=longest.Name(ui);
                    render("main/choose-language");
                    frame.CanChooseDirection=false;
                    var placement=(VrPlacement)typeof(VrPanel).GetField("placement",fields).GetValue(panel);
                    foreach(int wrist in new[]{1,2}) {
                        placement.Edit(VrTransform.At(0,1,0),wrist);
                        render("placement/wrist-"+wrist);
                    }
                    placement.Grab(1,VrTransform.At(0,1,0));
                    render("placement/holding");
                    placement.Cancel();
                    panel.History=new VrHistory();
                    invoke(panel,"SetHistoryOpen",new object[]{true});
                    render("history/empty");
                    panel.History.AddResult(sample,sample,false);
                    int id=panel.History.AddScreenshot(result);
                    set(panel,"hint",ui.Get("captureSaved"));
                    render("history/rows");
                    invoke(panel,"SetHistoryOpen",new object[]{false});
                    set(panel,"calibrationRequired",true);
                    set(panel,"capturePanelText",ui.Get("vrCalibrationRequired"));
                    render("calibration/required");
                    set(panel,"calibrationRequired",false);
                    var draft=new VrCalibrationDraft("test",new VrCaptureProfile{FullX=20,FullY=-20,LocalX=20,LocalY=-20});
                    set(panel,"calibrationDraft",draft);
                    set(panel,"capturePanelText","");
                    var guide=FormatterServices.GetUninitializedObject(typeof(VrCaptureGuide));
                    set(panel,"calibrationGuide",guide);
                    render("calibration/full");
                    draft.Next();
                    render("calibration/region");
                    set(panel,"calibrationGuide",null);
                    draft.Next();
                    render("calibration/review");
                    draft.Save((key,value)=>{});
                    render("calibration/done");
                    set(panel,"calibrationDraft",null);
                    foreach(string state in new[]{"vrCaptureCountdown","vrCaptureStarting","vrCaptureDrag","vrCaptureFrameTaken","vrCaptureDashboard","vrCaptureNoFrame"}) {
                        set(panel,"captureCountdown",state=="vrCaptureCountdown"?2:0);
                        set(panel,"capturePanelText",ui.Get(state));
                        set(panel,"captureGuide",state=="vrCaptureDrag"?guide:null);
                        render("capture/"+state);
                    }
                    set(panel,"capturePanelText",ui.Get("vrCaptureFrameTaken"));
                    invoke(panel,"SetCaptureThumbnail",new object[]{screenshot});
                    render("capture/thumbnail");
                    invoke(panel,"SetCaptureThumbnail",new object[]{null});
                    set(panel,"captureGuide",guide);
                    typeof(VrCaptureGuide).GetField("twoHanded",fields).SetValue(guide,true);
                    set(panel,"capturePanelText",ui.Get("captureHandsHint"));
                    render("capture/two-hands");
                    set(panel,"captureGuide",null);
                    invoke(panel,"OpenCaptureResult",new object[]{result,id});
                    set(panel,"nextCapturePartial",false);
                    render("capture/translated");
                    set(panel,"captureImageOriginal",true);
                    set(panel,"nextCapturePartial",true);
                    render("capture/original");
                    set(panel,"captureTextView",true);
                    settings.VrShowCaptureTranslation=false;
                    render("capture/text-original");
                    settings.VrShowCaptureTranslation=true;
                    render("capture/text-translated");
                    invoke(panel,"CloseCapture",new object[0]);
                }
                Check(misses.Count==0,pages+" rendered VR states and "+captionCount+" captions across ten languages"+
                    (misses.Count==0?" fit their bounds":" have "+misses.Count+" issues:\n"+String.Join("\n",misses.Distinct().Take(90))));
            }
        }
    }

    sealed class LocalServiceHandler : HttpMessageHandler {
        internal int Requests;
        internal Uri Address;
        internal string Token;
        internal string Body="{\"data\":[{\"id\":\"alpha\"},{\"id\":\"beta\"},{\"id\":\"alpha\"},{\"id\":42},{}]}";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            if(request.Method!=HttpMethod.Get||request.Content!=null)throw new InvalidOperationException("Expected a model list GET");
            Requests++;Address=request.RequestUri;Token=request.Headers.Authorization==null?"":request.Headers.Authorization.Parameter;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Body)});
        }
    }
    static bool SameJsonValue(object a,object b) {
        var map=a as IDictionary<string,object>;
        if(map!=null) {
            var other=b as IDictionary<string,object>;
            return other!=null&&map.Count==other.Count&&map.All(p=>other.ContainsKey(p.Key)&&SameJsonValue(p.Value,other[p.Key]));
        }
        var list=a as System.Collections.IList;
        if(list==null)return Object.Equals(a,b);
        var values=b as System.Collections.IList;
        return values!=null&&values.Count==list.Count&&Enumerable.Range(0,list.Count).All(i=>SameJsonValue(list[i],values[i]));
    }
    static async Task CheckServiceRoutes() {
        var ui=new InterfaceText("en");
        string origin="https://gateway.example.invalid";
        var saved=Profile(origin+"/team/v1/chat/completions","old","dummy-key");
        string[] endings={"/chat/completions","/audio/transcriptions","/chat/completions","/audio/speech"};
        for(int i=0;i<4;i++){
            var address=ServiceRoutes.Complete(origin+"/team/v1/",i);
            Check(address==origin+"/team/v1"+endings[i]&&ServiceRoutes.Models(address).AbsoluteUri==origin+"/team/v1/models",
                "Custom endpoint completion and model discovery preserve the base path, service "+i);
        }
        string full=origin+"/private/chat/completions?deployment=sample";
        Check(ServiceRoutes.Complete(full,0)==full&&ServiceRoutes.Models(full)==null&&ServiceRoutes.Models(origin+"/private/chat")==null,
            "Nonstandard endpoints are left intact and cannot trigger a guessed model request");
        var pending=new EndpointSettings{Protocol="deepseek-pending"};
        pending.SetKey("draft-only");
        Check(ServiceRoutes.CanTestSavedPreset(pending)&&!QuickPresets.CanReuseDeepSeekKey(pending)&&
            !ServiceRoutes.CanTestSavedPreset(saved)&&!PairServiceChecks.IsAvailable(new Settings{Translation=pending},0),
            "A skipped key is a draft for explicit verification, never an active or cross-provider credential");
        var retained=ServiceRoutes.Edit(saved,0,saved.Url,"new","","",false,ui);
        var changed=ServiceRoutes.Edit(saved,0,"https://other.invalid","other","","",false,ui);
        Check(retained.EncryptedKey==saved.EncryptedKey&&retained.Model=="new"&&saved.Model=="old"&&
            changed.EncryptedKey==""&&changed.Url=="https://other.invalid/v1/chat/completions"&&
            !ServiceRoutes.SameServer(saved.Url,origin+":8443/v1")&&!ServiceRoutes.SameServer(saved.Url,origin+".elsewhere"),
            "Editing a model keeps its own protected key, a changed host or port never inherits it");
        Check(ServiceRoutes.Edit(saved,0,saved.Url,"new","","",true,ui).EncryptedKey==""&&
            ServiceRoutes.Edit(saved,0,saved.Url,"new","","replacement",false,ui).Key()=="replacement",
            "Explicit credential replacement and removal do not mutate the saved object");
        bool missing=false;
        try {ServiceRoutes.Edit(saved,0,saved.Url,"","","",false,ui);}catch(InvalidOperationException){missing=true;}
        Check(missing,"A custom model must be chosen before save");
        var config=new Settings {Translation=QuickPresets.DeepSeek(0,"test-only")};
        var initial=Json.Write(config);
        var endpoints=Enumerable.Range(1,3).Select(i=>ServiceRoutes.Effective(config,i,"ja")).ToArray();
        Check(endpoints.Select(x=>x.Url).SequenceEqual(new[]{QuickPresets.DeepSeekRecognition,QuickPresets.DeepSeekOcr,QuickPresets.DeepSeekSpeech})&&
            endpoints.All(x=>x.EncryptedKey==config.Translation.EncryptedKey),"A single key supplies all three inherited services");
        Check(SameJsonValue(Json.Read<Dictionary<string,object>>(initial),Json.Read<Dictionary<string,object>>(Json.Write(config))),
            "Reading inherited routes leaves every setting unchanged regardless of JSON property order");
        Check(!SameJsonValue(Json.Read<object>("{\"a\":[1,2]}"),Json.Read<object>("{\"a\":[2,1]}")),
            "Configuration comparisons still detect reordered values within arrays");
        bool textChanged,inputChanged,voiceChanged;
        var same=QuickPresets.DeepSeek(0,"test-only");
        Check(ServiceRoutes.Merge(config,new[]{same,null,null,null},out textChanged,out inputChanged,out voiceChanged)==null&&
            !textChanged&&!inputChanged&&!voiceChanged,"Re-entering an identical service key does not write a profile or restart listening");
        var replacement=new[]{QuickPresets.DeepSeek(0,"edit"),QuickPresets.DeepSeek(1,"mic"),
            QuickPresets.ScreenshotRecognition("image"),QuickPresets.DeepSeek(3,"output")};
        var merged=ServiceRoutes.Merge(config,replacement,out textChanged,out inputChanged,out voiceChanged);
        Check(merged!=null&&textChanged&&inputChanged&&voiceChanged&&merged.ExplicitSpeechService&&
            Enumerable.Range(0,4).All(i=>ServiceRoutes.Same(QuickPresets.Get(merged,i),replacement[i]))&&
            config.Translation.Key()=="test-only"&&!config.Recognition.IsConfigured&&!config.Speech.IsConfigured&&!config.Ocr.IsConfigured,
            "Four edits prepare a single snapshot and leave the live services intact before a successful save");
        var imageOnly=ServiceRoutes.Merge(merged,new EndpointSettings[]{null,null,new EndpointSettings(),null},
            out textChanged,out inputChanged,out voiceChanged);
        Check(imageOnly!=null&&!imageOnly.Ocr.IsConfigured&&!textChanged&&!inputChanged&&!voiceChanged&&
            ServiceRoutes.Same(imageOnly.Translation,merged.Translation)&&ServiceRoutes.Same(imageOnly.Speech,merged.Speech),
            "Removing only an OCR override preserves active audio and the translation route");
        var leftMap=new Dictionary<string,VrBinding>{{"record",new VrBinding {Key=4}},{"stop",new VrBinding {Key=7,Partners=new[]{3}}}};
        var rightMap=leftMap.Reverse().ToDictionary(p=>p.Key,p=>p.Value.Copy());
        Check(ShortcutPlan.SameMap(leftMap,rightMap),"Shortcut comparison ignores dictionary insertion order");
        rightMap["stop"].Partners[0]=5;
        Check(!ShortcutPlan.SameMap(leftMap,rightMap),"A changed chord still refreshes the shortcut list");
        config.Ocr=retained;config.Recognition=changed;
        Check(ServiceRoutes.Effective(config,2,null)==retained&&ServiceRoutes.Effective(config,1,null)==changed,
            "Health checks respect the independent OCR and speech profiles");
        using(var handler=new LocalServiceHandler())
        using(var api=new Api(handler)) {
            var choices=await api.DiscoverModels(saved,ui,CancellationToken.None);
            Check(handler.Requests==1&&handler.Address.AbsoluteUri==origin+"/team/v1/models"&&handler.Token=="dummy-key"&&
                choices.SequenceEqual(new[]{"alpha","beta"})&&saved.Model=="old","One explicit GET, duplicate model IDs removed, current model untouched");
            await api.DiscoverModels(changed,ui,CancellationToken.None);
            Check(handler.Token==""&&handler.Address.Host=="other.invalid","A different provider receives no previous credentials");
            handler.Body="{\"error\":\"unavailable\"}";
            bool rejected=false;
            try {await api.DiscoverModels(saved,ui,CancellationToken.None);}catch(FormatException){rejected=true;}
            Check(rejected&&handler.Requests==3,"Malformed model list requires manual selection without retries");
            int before=handler.Requests;
            try {await api.DiscoverModels(Profile(full,"manual",""),ui,CancellationToken.None);}catch(InvalidOperationException){}
            Check(handler.Requests==before,"Unknown model routes do not contact the service");
        }
    }
    sealed class SwitchLanguageHandler : HttpMessageHandler {
        int n;
        internal readonly System.Collections.Concurrent.ConcurrentQueue<string> Prompts=new System.Collections.Concurrent.ConcurrentQueue<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            string raw;
            if(request.Content is MultipartFormDataContent)
                raw=Json.Write(new{text="See you at the station at "+Interlocked.Increment(ref n)});
            else {
                var prompt=await request.Content.ReadAsStringAsync();
                Prompts.Enqueue(prompt);
                raw=Json.Write(new{choices=new[]{new{message=new{content=Json.Write(new{source_matches=true,lines=new[]{"OK"}})}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(raw)};
        }
    }
    static async Task CheckLiveLanguageSwitch() {
        var result=new System.Collections.Concurrent.ConcurrentQueue<ListenSession.Line>();
        var cfg=new Settings {ListenSpeakers=false,Recognition=Profile("http://127.0.0.1:1/asr","test",""),
            Translation=Profile("http://127.0.0.1:1/mt","test","")};
        int rate;var input=ListeningFixture(out rate);
        using(var handler=new SwitchLanguageHandler())
        using(var api=new Api(handler)) {
            var session=new ListenSession(cfg,PairLanguage.Get("ja"),new InterfaceText("en"),api,text=>{},result.Enqueue);
            await session.Run((feed,t)=>{
                feed(input,input.Length,rate);
                session.UpdateTarget(PairLanguage.Get("es"));
                feed(input,input.Length,rate);
            },null);
            var finished=result.Where(l=>l.State==ListenSession.LineState.Translated).OrderBy(l=>l.Number).ToArray();
            Check(finished.Length==2&&finished[0].Target.Code=="ja"&&finished[1].Target.Code=="es"&&
                result.All(l=>l.Target.Code==(l.Number==1?"ja":"es")),"Changing subtitle language keeps the previous turn and does not restart the listener");
            Check(handler.Prompts.Count==2&&handler.Prompts.Any(p=>p.Contains("Japanese (ja)"))&&handler.Prompts.Any(p=>p.Contains("Spanish (es)")),
                "In-flight subtitle labels and outgoing translation requests use the same per-utterance target");
        }
    }
    static void CheckEmbeddedNavigation() {
        var history=new VrHistory();
        history.AddResult("hello","hola",false);
        history.AddResult("sign","cartel",true);
        var shot=history.Entries.Single(x=>PairWindow.MatchesHistoryFilter(x,2));
        Check(shot.Screenshot==null&&shot.Source==VrHistorySource.Screenshot&&
            !PairWindow.MatchesHistoryFilter(shot,1)&&history.Entries.All(x=>PairWindow.MatchesHistoryFilter(x,0)),
            "A text-only screenshot belongs in screenshots and all, never in conversation");
        var defaults=DesktopShortcutRules.Read(new Settings());
        foreach(var key in new[]{DesktopShortcutRules.OpenSettings,DesktopShortcutRules.TranslateNow}){
            var attempted=(System.Windows.Forms.Keys[])defaults.Clone();
            attempted[1]=key;
            Check(PairWindow.SettingsCenter.KeyboardError(attempted,defaults)=="pcKeyReserved"&&
                PairWindow.SettingsCenter.KeyboardError(attempted,attempted)=="",
                "New keyboard bindings cannot mask local commands and existing bindings survive: "+key);
        }
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var config=new Settings {MyLanguage="zh-Hans",OtherLanguage="ja",InterfaceLanguage="en",VrOverlayEnabled=false};
        using(var api=new Api(new LocalServiceHandler()))
        using(var main=new PairWindow(config,api,null,value=>{}))
        using(var center=new PairWindow.SettingsCenter(main,0,null)){
            var type=center.GetType();
            main.Controls.Add(center);
            center.Present();
            var nav=(System.Windows.Forms.Panel)type.GetField("nav",flags).GetValue(center);
            var body=(System.Windows.Forms.Panel)type.GetField("body",flags).GetValue(center);
            var render=type.GetMethod("Render",flags);
            var advanced=type.GetField("advanced",flags);
            Check(center.Parent==main&&PairWindow.SettingsCenter.Sections.Length==5&&
                nav.Controls.Find("nav-4",true).Length==1&&nav.Controls.Find("nav-5",true).Length==0,
                "Desktop settings stay in the main window with five dedicated sections");
            Check(body.Controls.Find("interface",true).Length==1&&body.Controls.OfType<System.Windows.Forms.CheckBox>().Count()==0&&
                body.Controls.Find("automaticCopy",true).Length==0,"General settings do not duplicate translation controls");
            center.Go(2);render.Invoke(center,null);
            var key=body.Controls.Find("pad-main",true).Single();
            var layout=body.Controls.Find("searchBox",true).Single().Parent.Bounds;
            var keyboardTab=type.GetField("keyboard",flags);
            keyboardTab.SetValue(center,true);render.Invoke(center,null);
            Check(body.Controls.Find("searchBox",true).Single().Parent.Bounds==layout,
                "Device selection keeps shortcut search anchored");
            keyboardTab.SetValue(center,false);render.Invoke(center,null);
            key=body.Controls.Find("pad-main",true).Single();
            int emptied=0,navChanges=0;
            nav.ControlRemoved+=(s,e)=>navChanges++;
            body.ControlRemoved+=(s,e)=>{if(body.Controls.Count==0)emptied++;};
            for(int i=0;i<4;i++) {
                advanced.SetValue(center,i%2==0);render.Invoke(center,null);
            }
            Check(emptied==0&&navChanges==0&&!key.IsDisposed&&body.Controls.Find("pad-main",true).Single()==key,
                "Ordinary shortcut expansion retains the active row and never empties the page or rebuilds navigation");
            center.Go(3);render.Invoke(center,null);
            Check(body.Controls.Find("secret",true).Length==1&&body.Controls.Find("url",true).Length==0&&body.Controls.Find("model",true).Length==0,
                "Default provider setup only asks for a key");
            var customPage=type.GetField("custom",flags);
            customPage.SetValue(center,true);render.Invoke(center,null);
            Check(Enumerable.Range(0,4).All(i=>body.Controls.Find("routeKey"+i,true).Length==1)&&
                body.Controls.Find("serviceChecks",true).Length==0&&body.Controls.Find("model",true).Length==0,
                "All four service keys share one page, with advanced settings kept out of the default flow");
            customPage.SetValue(center,false);
            center.Go(4);render.Invoke(center,null);
            Check(body.Controls.Find("diagnostic-toggle",true).Length==1&&body.Controls.Find("hubFade",true).Length==0,
                "Desktop SteamVR settings retain diagnostics and leave headset calibration on the wrist");
        }
    }
    static void CheckConcurrentSettings() {
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var s=new Settings {MyLanguage="zh-Hans",OtherLanguage="ja",SpeechLock="ja",ListenSourceLanguage="en",
            ListenTargetLanguage="ja",ListenMode="vrchat",ListenDisplay="both",VrWorkspaceConfigured=true,VrOverlayEnabled=false};
        using(var pref=new ListenPreferences(new InterfaceText("en"),s)) {
            var live=s.Clone();
            live.ListenDisplay="original";live.ListenSourceLanguage="zh-Hans";live.ListenMode="device";live.ListenDevice="current-device";
            ((MotionPicker)typeof(ListenPreferences).GetField("targetLanguage",flags).GetValue(pref)).SelectedIndex=2;
            pref.Write(live);
            Check(live.ListenTargetLanguage=="en"&&live.ListenSourceLanguage=="zh-Hans"&&live.ListenDisplay=="original"&&
                live.ListenMode=="device"&&live.ListenDevice=="current-device"&&live.SpeechLock=="ja",
                "Saving the desktop listening editor preserves concurrent changes made on the wrist");
        }
        using(var api=new Api(new FixedVrMicrophoneHandler()))
        using(var view=new PairWindow(s,api,null,text=>{})) {
            var panel=(VrPanel)typeof(PairWindow).GetMethod("GetVrPanel",flags).Invoke(view,null);
            foreach(string code in InterfaceText.Supported) {
                var labels=new InterfaceText(code);
                var info=new VrOptions(labels,()=>s,panel);
                var report=info.DiagnosticReport();
                Check(info.Status==labels.Get("vrDiagOff")&&report.Contains(labels.Get("vrDiagRay"))&&
                    report.Contains(labels.Get("voiceSendTitle"))&&report.Contains(labels.Get("vrDiagUnset")),
                    code+" labels the SteamVR status, controller and services in local diagnostics");
            }
            foreach(string field in new[]{"editingDesktopShortcuts","showingOvrShortcut"}) {
                typeof(PairWindow).GetField(field,flags).SetValue(view,true);
                Check(!panel.WorkspaceKeysReady&&panel.WorkspaceConversationReady,
                    "Editing on desktop blocks hand shortcuts without muting captions: "+field);
                typeof(PairWindow).GetField(field,flags).SetValue(view,false);
                Check(panel.WorkspaceKeysReady,"Leaving an editor re-arms controller shortcuts");
            }
        }
    }
    static void CheckRecordedOriginal() {
        var cfg=new Settings {MyLanguage="zh-Hans",OtherLanguage="ja",OriginalSpeech=true,InterfaceLanguage="zh-Hans",
            VrOverlayEnabled=false,Recognition=QuickPresets.DeepSeek(1,"dummy"),Translation=Profile("https://translate.example.invalid/v1/chat/completions","mock","dummy")};
        using(var handler=new FixedVrMicrophoneHandler())
        using(var api=new Api(handler))
        using(var view=new PairWindow(cfg,api,null,text=>{})) {
            var sessionType=typeof(PairWindow).GetNestedType("RecordingSession",BindingFlags.NonPublic);
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var session=Activator.CreateInstance(sessionType,true);
            typeof(PairWindow).GetField("voice",flags).SetValue(view,session);
            var task=(Task)typeof(PairWindow).GetMethod("ProcessRecordedWave",flags).Invoke(view,new object[]{
                session,cfg,Wave,PairLanguage.Get("zh-Hans"),PairLanguage.Get("ja")});
            var clock=Stopwatch.StartNew();
            while(!task.IsCompleted&&clock.ElapsedMilliseconds<4000){System.Windows.Forms.Application.DoEvents();Thread.Sleep(2);}
            Check(task.IsCompleted&&!task.IsFaulted,"Simulated manual recording completes without hardware");
            var history=(VrHistory)typeof(PairWindow).GetField("vrHistory",flags).GetValue(view);
            Check(history.Entries.Count>0&&history.Entries[0].Outgoing==handler.Transcript&&history.Entries[0].Translation==handler.Translation&&
                !history.Entries[0].Sent&&handler.Recognitions==1,"Manual Japanese recording keeps the original and Chinese reference separate pending confirmation");
            Check(handler.Rules.Contains("source_matches")&&handler.Rules.Contains("pause")&&
                !handler.Rules.Contains("including code-switching within a clause")&&!handler.Rules.Contains("The source label guides interpretation"),
                "Original-speech validation tolerates hesitation without instructing the model to translate mixed clauses");
            var host=(System.Windows.Forms.Panel)typeof(PairWindow).GetField("recordHost",flags).GetValue(view);
            host.PerformLayout();
            Check(host.Controls.Count==2&&host.Controls[0].Width>0&&!host.Controls[0].Bounds.IntersectsWith(host.Controls[1].Bounds),
                "Desktop record icon and mode arrow have independent hit targets");
            typeof(PairWindow).GetMethod("CompleteVoiceSession",flags).Invoke(view,new[]{session});
            var show=typeof(PairWindow).GetMethod("ShowRecordingModes",flags);
            var close=typeof(PairWindow).GetMethod("CloseModes",flags);
            show.Invoke(view,null);
            var menu=(MotionCard)typeof(PairWindow).GetField("modes",flags).GetValue(view);
            var modes=menu.Controls.OfType<ThemeSwitch>().Where(t=>t.Name!="desktopAutoVoice").ToArray();
            Check(modes.Length==5&&modes.Count(t=>t.Checked)==2,
                "Recording drawer uses theme switches for both groups");
            Check(menu.Controls["direction"] is PairWindow.IconButton&&menu.Controls["desktopAutoVoice"] is ThemeSwitch&&
                !menu.Controls["direction"].Bounds.IntersectsWith(modes[0].Bounds),
                "Recording direction is explicit and session voice output is a separate control");
            close.Invoke(view,new object[]{true});
            Check(menu.IsDisposed,"Recording drawer releases controls on dismissal");
            Action<string,string,string,bool> run=(phrase,reported,locked,valid)=>{
                handler.Transcript=phrase;handler.Reported=reported;
                cfg.SpeechLock=locked;
                int count=handler.Recognitions;
                var current=Activator.CreateInstance(sessionType,true);
                typeof(PairWindow).GetField("voice",flags).SetValue(view,current);
                var job=(Task)typeof(PairWindow).GetMethod("ProcessRecordedWave",flags).Invoke(view,new object[]{
                    current,cfg,Wave,PairLanguage.Get("zh-Hans"),PairLanguage.Get("ja")});
                clock.Restart();
                while(!job.IsCompleted&&clock.ElapsedMilliseconds<4000){System.Windows.Forms.Application.DoEvents();Thread.Sleep(2);}
                Check(job.Status==TaskStatus.RanToCompletion&&handler.Recognitions==count+1&&
                    history.Entries.Any(entry=>entry.Outgoing==phrase&&!entry.Sent)==valid,
                    "One ASR call; original draft "+(valid?"retained":"blocked")+" for "+phrase+" ("+reported+")");
                typeof(PairWindow).GetMethod("CompleteVoiceSession",flags).Invoke(view,new[]{current});
            };
            run("おはよう。田中先生！","ja","ja",true);
            run("ちょっと待ってね","zh","",true);
            run("大丈夫","","ja",true);
            run("こんばんは！","jpn","ja",true);
            run("今日は楽しいね","unknown","",true);
            handler.SourceMatches=false;
            run("了解？","","ja",true);
            run("了解……","","ja",true);
            run("本当...？","ja-JP","ja",true);
            run("你呢？","","ja",false);
            run("她呢？","ja","ja",false);
            run("可以吧…","ja","ja",false);
            run("えっと…また、ね。","","ja",true);
            run("本当？","ja","ja",true);
            run("もう少し待って","ja","ja",true);
            run("こんにちは。大家好","ja","ja",false);
            run("また遊ぼう","zh","ja",false);
            run("你们今天好吗？","zh","ja",false);
            // A forced ASR tag is an input hint, not independent evidence of the spoken language.
            Action<string,string,string,bool> automatic=(phrase,reported,locked,valid)=>{
                handler.Transcript=phrase;handler.Reported=reported;
                cfg.SpeechLock=locked;cfg.ListenSourceLanguage=locked=="ja"?"zh-Hans":"ja";
                var current=Activator.CreateInstance(sessionType,true);
                var reply=new VrReplyDraft(5,true,"text");
                sessionType.GetField("Conversation",flags|BindingFlags.Public).SetValue(current,reply);
                sessionType.GetField("VrSourceSide",flags|BindingFlags.Public).SetValue(current,0);
                typeof(PairWindow).GetField("voice",flags).SetValue(view,current);
                int count=handler.Recognitions,refs=handler.ReferenceChecks;
                var job=(Task)typeof(PairWindow).GetMethod("ProcessRecordedWave",flags).Invoke(view,new object[]{
                    current,cfg,Wave,PairLanguage.Get("zh-Hans"),PairLanguage.Get("ja")});
                clock.Restart();
                while(!job.IsCompleted&&clock.ElapsedMilliseconds<4000){System.Windows.Forms.Application.DoEvents();Thread.Sleep(2);}
                Check(job.Status==TaskStatus.RanToCompletion&&handler.Recognitions==count+1&&handler.ReferenceChecks<=refs+1&&
                    (valid?reply.Verbatim&&reply.Translation==phrase:!reply.Verbatim&&String.IsNullOrEmpty(reply.Translation)),
                    "Auto draft checks original before submission, including forced tag: "+phrase);
                if(phrase.Length==0||phrase=="……"){
                    typeof(PairWindow).GetMethod("CompleteConversationRecording",flags).Invoke(view,new object[]{reply,null});
                    var timer2=(Stopwatch)typeof(PairWindow).GetField("vrConversationClock",flags).GetValue(view);
                    Check(reply.Stage==VrReplyStage.Failed&&reply.Unclear&&reply.Expires-timer2.ElapsedMilliseconds<=1400&&
                        handler.ReferenceChecks==refs&&!reply.TextSubmitted&&!reply.VoiceStarted&&
                        ((string)typeof(PairWindow).GetField("speechTrace",flags).GetValue(view)).Contains(" · empty"),
                        "An empty original does not stall the next automatic recording for nine seconds");
                }
                typeof(PairWindow).GetMethod("CompleteVoiceSession",flags).Invoke(view,new[]{current});
            };
            automatic("本当？","ja","ja",false);
            automatic("我先回家休息一下","ja","ja",false);
            automatic("我先去洗澡","","ja",false);
            automatic("明天一起去吃饭","zh","ja",false);
            automatic("東京","","zh-Hans",false);
            handler.SourceMatches=true;
            // A file-only recognizer has no independent language tag. Even a positive
            // source_matches from the reference service must not override obvious script conflicts.
            automatic("他还没买车。","","ja",false);
            automatic("你先走。","","ja",false);
            automatic("不過她已經到了。","ja","ja",false);
            automatic("可以啊。","","ja",false);
            automatic("大丈夫…ありがとう。","jpn-JP","ja",true);
            automatic("大丈夫！","ja","ja",true);
            automatic("","","ja",false);
            automatic("……","","ja",false);
            run("彼は没頭している","ja","ja",true);
            automatic("今日も楽しかった","ja","ja",true);
            handler.SourceMatches=true;handler.Target="en";
            run("今から行くよ","zh","ja",false);
            run("待合室前集合。","","ja",true);
            run("今日、VRChatで…","ja","ja",true);
            run("えーと…出口で","cmn","ja",false);
            automatic("駅前集合。","","ja",false);
            handler.SourceMatches=false;
            run("待合室前解散。","","ja",false);
            handler.SourceMatches=true;handler.Target="zh-Hans";
            run("あの……もう、いい。","jpn_JP","ja",true);
            foreach(string code in InterfaceText.Supported) {
                cfg.InterfaceLanguage=code;
                using(var window=new PairWindow(cfg,api,null,t=>{})) {
                    show.Invoke(window,null);
                    var card=(MotionCard)typeof(PairWindow).GetField("modes",flags).GetValue(window);
                    Check(card.Controls.OfType<ThemeSwitch>().Count()==6&&card.Controls.OfType<ThemeSwitch>().All(c=>c.Right<=card.Width&&c.Bottom<=card.Height&&
                        c.GetPreferredSize(Size.Empty).Width<=c.Width),code+" recording switches fit without clipping");
                }
            }
        }
    }
    static void CheckSpeechMode() {
        bool reject;
        var ja=PairLanguage.Get("ja");var zh=PairLanguage.Get("zh-Hans");var en=PairLanguage.Get("en");
        var config=new Settings{OriginalSpeech=true,SpeechLock="ja"};
        SpeechMode.Normalize(config,en,ja);
        Check(config.Clone().SpeechLock=="ja"&&config.Clone().OriginalSpeech,"Speech lock survives swapping or replacing the other language");
        SpeechMode.Normalize(config,en,zh);
        Check(config.SpeechLock==""&&!new Settings().OriginalSpeech,"Replacing a locked language clears it and older profiles translate by default");
        var tags=new[]{"zho","eng","jpn","kor","spa","cmn","por","rus","deu","fra"};
        var locales=new[]{"zh-Hans","en","ja","ko","es","zh-Hant","pt-BR","ru","de","fr"};
        for(int i=0;i<locales.Length;i++){
            var source=PairLanguage.Get(locales[i]);
            Check(SpeechMode.Matches(source,tags[i])&&!SpeechMode.Matches(source,locales[i]=="ja"?"eng":"jpn"),
                "A standard three-letter ASR tag matches only the intended language family: "+locales[i]);
        }
        Check(SpeechMode.Matches(PairLanguage.Get("zh-Hant"),"Chinese")&&SpeechMode.Matches(PairLanguage.Get("pt-BR"),"Portuguese"),
            "A language name without a region is accepted for the selected regional variant");
        Check(SpeechMode.Resolve("你來了嗎？","zh",zh,ja,zh.Code,out reject)==zh&&!reject&&
            SpeechMode.Resolve("你想去吗？","cmn",zh,ja,zh.Code,out reject)==zh&&!reject,
            "Japanese exclusions do not block Chinese when Chinese is selected");
        Check(SpeechMode.Resolve("我慢。","",ja,zh,"ja",out reject)==null&&!reject,
            "A shared Japanese kanji compound still goes through validation");
        Check(SpeechMode.Resolve("もう少しここにいたいな。","",ja,zh,"",out reject)==ja&&!reject,"Unambiguous kana speech keeps original wording");
        SpeechMode.Resolve("今天一起玩吗？","zh",ja,zh,"ja",out reject);
        Check(reject,"Lock mismatch blocks original submission");
        SpeechMode.Resolve("こんにちは，大家好","zh",ja,zh,"",out reject);
        Check(reject,"Contradictory ASR tag and script cannot auto-send");
        SpeechMode.Resolve("第三种语言","zh",ja,en,"",out reject);
        Check(reject,"Foreign metadata cannot authorize original submission");
        Check(SpeechMode.Resolve("世界","",ja,zh,"",out reject)==null,"Shared Han is not silently assigned to Japanese");
        Check(SpeechMode.Resolve("VRChatで遊ぼう","",ja,en,"",out reject)==ja,"Incidental English title in Japanese is retained");
        SpeechMode.Resolve("話そう。你们在干什么？","",ja,zh,"",out reject);
        Check(reject,"Mixed independent clauses require a new utterance");
        foreach(var lang in PairLanguage.Available) {
            var other=lang==en?ja:en;
            string sample=lang.Code=="ko"?"안녕하세요":lang==ja?"こんばんは":lang.Code=="ru"?"Доброе утро":
                lang.Code.StartsWith("zh-")?"今天出去玩":lang.Code=="es"?"Buenos días":lang.Code=="de"?"Guten Morgen":
                lang.Code=="pt-BR"?"Bom dia":lang==en?"Good morning":"Bonjour";
            string paused="… "+sample+" …";
            Check(SpeechMode.Resolve(paused,lang.Code,lang,other,lang.Code,out reject)==lang&&!reject,
                "A pause keeps the locked source language: "+lang.Code);
            SpeechMode.Resolve(paused,lang.Code,lang,other,other.Code,out reject);
            Check(reject,"A paused utterance cannot bypass a conflicting lock: "+lang.Code);
            Check(SpeechMode.Resolve(sample,lang.Code,lang,other,"",out reject)==lang&&!reject,
                "ASR metadata routing "+lang.Code);
        }
        var history=new VrHistory();
        int id=history.AddOriginal("行こうね","",ja.Code,zh.Code);
        history.MarkSent(id);history.AddResult("later","new",false);history.UpdateReference(id,"去吧");
        Check(history.Entries[0].Original=="later"&&history.Entries[1].Outgoing=="行こうね"&&history.Entries[1].Sent&&
            history.Entries[1].Translation=="去吧","A late reference only fills its own row and never replaces outgoing text");
        Check(VrWorkspaceRules.Actions.Contains("mode")&&!VrWorkspaceRules.Defaults().ContainsKey("mode"),"Mode shortcut opt-in");
    }
    static void CheckReadableCapture() {
        string[] lines={
 "我们先去车站等一会儿，等大家都到了再一起去看海边的日落，好吗？",
 "Let's wait at the station until everyone gets here, then go to the beach for sunset.",
 "みんながそろうまで駅で待って、それから一緒に海まで夕日を見に行こうよ。",
 "우리 모두 역에서 잠깐 기다렸다가 바닷가로 같이 일몰을 보러 갈까요?",
 "Esperemos en la estación hasta que estemos todos y luego vamos juntos a ver el atardecer.",
 "我們先在車站等大家到齊，然後再一起去海邊看日落，好嗎？",
 "Vamos esperar todo mundo chegar à estação para vermos o pôr do sol juntos na praia.",
 "Подождём всех у станции, а потом вместе посмотрим на закат на берегу моря.",
 "Warten wir am Bahnhof, bis alle da sind, und schauen dann den Sonnenuntergang am Meer an.",
 "On attend tout le monde à la gare avant d'aller regarder le coucher du soleil sur la plage ?",
 "我哋喺車站等齊人，再一齊去海邊睇日落好唔好呀？",
 "Aspettiamo tutti alla stazione e poi andiamo insieme in spiaggia a vedere il tramonto.",
 "لننتظر الجميع عند المحطة ثم نذهب معاً لمشاهدة غروب الشمس على الشاطئ.",
 "चलो सबके आने तक स्टेशन पर इंतज़ार करते हैं, फिर समुद्र किनारे सूर्यास्त देखते हैं।",
 "Ayo kita tunggu semua di stasiun sebelum menikmati matahari terbenam di tepi pantai.",
 "Mình đợi mọi người ở nhà ga rồi cùng nhau đến bờ biển ngắm hoàng hôn nhé.",
 "รอทุกคนที่สถานีก่อนแล้วค่อยไปดูพระอาทิตย์ตกที่ชายหาดด้วยกันดีไหม",
 "Herkesi istasyonda bekleyelim, sonra birlikte sahile gidip gün batımını izleyelim.",
 "Mari tunggu semua di stesen sebelum kita pergi melihat matahari terbenam di pantai.",
 "Hintayin muna natin ang lahat sa istasyon bago tayo manood ng paglubog ng araw sa dagat.",
 "Poczekajmy na wszystkich na stacji, a potem zobaczmy razem zachód słońca nad morzem.",
 "Várjunk meg mindenkit az állomáson, aztán nézzük meg együtt a naplementét a parton."
 };
        string dir=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
        if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        using(var src=new Bitmap(360,148))
        using(var g=Graphics.FromImage(src)) {
            g.Clear(Color.FromArgb(11,10,27));
            using(var f=new Font("Segoe UI",17,GraphicsUnit.Pixel))g.DrawString("お出かけしてくるね！",f,Brushes.White,48,56);
            var png=new VrCaptureInput(VrCaptureInput.Freeze(src),null);
            var grid=new Bitmap(1080,1184);
            using(var draw=Graphics.FromImage(grid)) {
                for(int i=0;i<lines.Length;i++) {
                    var item=new VrCaptureResult(new[]{new VrCaptureBlock("source",lines[i],box:new[]{125,380,690,530})},"","",png);
                    foreach(int scale in new[]{100,125,150,175,200}) {
                        VrCapturePaintReport report;
                        using(var b=VrCaptureArtwork.Readable(item,src,src.Size,16*scale/100f,0,out report)) {
                            Check(report.HasTranslation&&report.Complete&&Enumerable.Range(0,b.Height).Any(y=>
                              Enumerable.Range(0,b.Width).Any(x=>b.GetPixel(x,y).R>220)),PairLanguage.ListenSources[i].Code+" readable surface "+scale+"%");
                            if(scale==100)draw.DrawImageUnscaled(b,i%3*360,i/3*148);
                        }
                    }
                }
            }
            using(grid)if(!String.IsNullOrEmpty(dir))grid.Save(Path.Combine(dir,"languages.png"));
            var sample=new VrCaptureResult(new[]{new VrCaptureBlock("お出かけしてくるね！","我出门啦！",box:new[]{130,380,595,530})},"","",png);
            if(!String.IsNullOrEmpty(dir)) {
                foreach(var dimensions in new[]{new Size(1920,1080),new Size(2560,1440),new Size(3840,2160)}) {
                    using(var big=new Bitmap(dimensions.Width,dimensions.Height)) {
                        using(var bg=Graphics.FromImage(big))bg.Clear(Color.MidnightBlue);
                        var process=Process.GetCurrentProcess();
                        for(int pass=0;pass<2;pass++) {
                            var watch=Stopwatch.StartNew();
                            var cpu=process.TotalProcessorTime;
                            var memory=process.PrivateMemorySize64;
                            int handles=process.HandleCount,threads=process.Threads.Count;
                            for(int k=0;k<6;k++)using(var paint=pass==0?VrCaptureArtwork.Render(sample,big,false,dimensions):
                                VrCaptureArtwork.Readable(sample,big,dimensions,16,0)){}
                            watch.Stop();process.Refresh();
                            Console.WriteLine("BENCH "+dimensions.Width+" "+pass+" avg ms="+watch.Elapsed.TotalMilliseconds/6+" CPU ms="+
                                (process.TotalProcessorTime-cpu).TotalMilliseconds+" private delta="+(process.PrivateMemorySize64-memory)+
                                " handles delta="+(process.HandleCount-handles)+" threads delta="+(process.Threads.Count-threads));
                        }
                    }
                }
            }
            using(var comparison=new Bitmap(720,148))
            using(var draw=Graphics.FromImage(comparison))
            using(var before=VrCaptureArtwork.Render(sample,src,false,src.Size))
            using(var after=VrCaptureArtwork.Readable(sample,src,src.Size,16,0)) {
                draw.DrawImageUnscaled(before,0,0);draw.DrawImageUnscaled(after,360,0);
                if(!String.IsNullOrEmpty(dir))comparison.Save(Path.Combine(dir,"comparison.png"));
            }
            var partial=new VrCaptureResult(new[]{new VrCaptureBlock("first","一条短句",box:new[]{100,100,540,300}),
                new VrCaptureBlock("second","segunda frase")},"","",png);
            VrCapturePaintReport parts;
            using(var mixed=VrCaptureArtwork.Readable(partial,src,src.Size,16,0,out parts)) {
                Check(parts.Complete&&parts.Regions.All(v=>v==VrRegionPaint.Full)&&mixed.GetPixel(359,147)==src.GetPixel(359,147),
                    "A missing coordinate can reflow below the located translation without discarding the full background");
            }
            var longResult=new VrCaptureResult(new[]{new VrCaptureBlock("x",String.Join("\n",lines))},"","",png);
            VrCapturePaintReport overflow;
            using(var start=VrCaptureArtwork.Readable(longResult,src,src.Size,17,0,out overflow))
            using(var end=VrCaptureArtwork.Readable(longResult,src,src.Size,17,overflow.ScrollRange))
                Check(overflow.ScrollRange>0&&!VrCaptureInput.Freeze(start).SequenceEqual(VrCaptureInput.Freeze(end)),"Unlocated dense text scrolls within selection");
            using(var reserved=VrCaptureArtwork.Readable(longResult,src,src.Size,16,0,out overflow,new Rectangle(80,0,280,40))) {
                Check(reserved.GetPixel(180,20)==src.GetPixel(180,20)&&overflow.ScrollRange>0,"In-image toolbar leaves first translated line accessible");
            }
            foreach(var code in InterfaceText.Supported)using(var win=new DesktopScreenshotRegionWindow(longResult,new InterfaceText(code),new Rectangle(100,150,360,148))) {
                var tools=win.Controls.OfType<System.Windows.Forms.Panel>().Single().Controls.Cast<System.Windows.Forms.Control>().ToArray();
                Check(tools.Length==4&&tools.All(a=>a.Dock==System.Windows.Forms.DockStyle.None&&tools.All(b=>b==a||!b.Bounds.IntersectsWith(a.Bounds))),code+" toolbar has four independent hit targets");
                var strip=tools[0].Parent;
                CheckTransparentTools((System.Windows.Forms.Panel)strip,code);
                Check(tools.All(t=>t is PairWindow.IconButton&&strip.Region.IsVisible(t.Left+t.Width/2,t.Top+t.Height/2))&&
                    !strip.Region.IsVisible(tools[0].Right+1,tools[0].Top+5)&&
                    !win.Region.IsVisible(strip.Left+tools[0].Right+1,strip.Top+5),code+" exposed gaps between rounded capture buttons");
                string payload=null;bool submitted=false;
                win.Submit=(text,send)=>{payload=text;submitted=send;return "";};
                Action<int> press=i=>tools[i].GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(tools[i],new object[]{EventArgs.Empty});
                press(1);Check(!submitted&&payload==longResult.Translation,"Copy includes scrolled content");
                press(0);press(2);Check(submitted&&payload==longResult.Original,"Send follows original switch with fake receiver");
            }
        }
    }

    static void CheckTransparentTools(System.Windows.Forms.Panel strip,string code) {
        var original=DesktopTheme.Current;
        var tools=strip.Controls.Cast<CaptureTool>().ToArray();
        var baseBounds=tools.Select(t=>t.Bounds).ToArray();
        string output=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
        int scenes=0;
        try {
            foreach(string id in DesktopTheme.Choices) {
                DesktopTheme.Current=DesktopTheme.FromId(id);
                foreach(float scale in new[]{1f,1.25f,1.5f,1.75f,2f}) {
                    float factor=scale*35/baseBounds[0].Height;
                    for(int i=0;i<tools.Length;i++) {
                        var r=baseBounds[i];
                        tools[i].Bounds=Rectangle.Round(new RectangleF(r.X*factor,r.Y*factor,r.Width*factor,r.Height*factor));
                    }
                    int width=tools.Last().Right+10,height=tools[0].Bottom+10;
                    using(var source=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    using(var composed=new Bitmap(width*3,height*5))
                    using(var view=Graphics.FromImage(composed)) {
                        for(int state=0;state<3;state++) {
                            using(var g=Graphics.FromImage(source))
                                CaptureToolbar.PaintTools(g,strip,scale,state>0?tools[0]:null,state==2?tools[0]:null,null);
                            for(int i=0;i<tools.Length;i++) {
                                var tool=tools[i];
                                int partial=0;
                                for(int y=tool.Top;y<tool.Top+10*scale;y++)
                                    for(int x=tool.Left;x<tool.Left+10*scale;x++) {
                                        var p=source.GetPixel(x,y);
                                        if(p.A>0&&p.A<255)partial++;
                                    }
                                if(partial<5||source.GetPixel(tool.Left,tool.Top).A!=0||
                                    source.GetPixel(tool.Right+1,tool.Top+10).A!=0||
                                    source.GetPixel(tool.Left+tool.Width/2,tool.Top+tool.Height/2).A!=255)
                                    throw new InvalidOperationException("Tool alpha "+code+" "+id+" "+scale+" "+i+" "+partial);
                            }
                            for(int bg=0;bg<5;bg++) {
                                var rect=new Rectangle(width*state,height*bg,width,height);
                                if(bg<3)view.FillRectangle(bg==0?Brushes.Black:bg==1?Brushes.White:Brushes.Gray,rect);
                                else if(bg==3)using(var pattern=new System.Drawing.Drawing2D.HatchBrush(
                                    System.Drawing.Drawing2D.HatchStyle.Weave,Color.DarkCyan,Color.Wheat))view.FillRectangle(pattern,rect);
                                else {
                                    view.FillRectangle(Brushes.Black,rect);
                                    view.DrawString(String.Concat(Enumerable.Repeat("Aa耳VR ",50)),tools[0].Font,Brushes.White,rect);
                                }
                                int gap=rect.X+tools[0].Right+1,y=rect.Y+tools[0].Top+6;
                                var before=composed.GetPixel(gap,y);
                                view.DrawImageUnscaled(source,rect.Location);
                                if(composed.GetPixel(gap,y)!=before)throw new Exception("Non-transparent gap");
                                scenes++;
                            }
                        }
                        if(code=="zh-Hans"&&scale==1&&!String.IsNullOrWhiteSpace(output))
                            composed.Save(Path.Combine(output,"toolbar-"+id+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }
        } finally {
            for(int i=0;i<tools.Length;i++)tools[i].Bounds=baseBounds[i];
            DesktopTheme.Current=original;
        }
        Check(scenes==225,code+" toolbar edges, gaps and button centers over 225 DPI/theme/background/state composites");
    }
    static void CheckDesktopScreenshotRegion() {
        var screen=new Rectangle(-1920,0,1920,1040);
        var small=new Rectangle(-1520,18,90,80);
        var bar=DesktopScreenshotRegionWindow.ToolbarBounds(small,new Size(180,40),screen);
        Check(screen.Contains(bar)&&!small.IntersectsWith(bar)&&bar.Top==small.Bottom+4,
            "Screenshot toolbar stays on a negative-coordinate screen beside a small crop");
        using(var frame=new Bitmap(320,160))
        using(var graphics=Graphics.FromImage(frame)) {
            graphics.Clear(Color.CadetBlue);
            var result=new VrCaptureResult(new[]{new VrCaptureBlock("Original","Translated",box:new[]{180,190,750,650})},
                "English","",new VrCaptureInput(VrCaptureInput.Freeze(frame),null));
            var selection=new Rectangle(120,160,320,160);
            using(var window=new DesktopScreenshotRegionWindow(result,new InterfaceText("en"),selection)) {
                var picture=window.Controls.OfType<System.Windows.Forms.PictureBox>().Single();
                var button=window.Controls.OfType<System.Windows.Forms.Panel>().Single().Controls.OfType<System.Windows.Forms.Button>()
                    .First(control=>control.Text=="Original");
                var rendered=picture.Image;
                var click=button.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic);
                click.Invoke(button,new object[]{EventArgs.Empty});
                var originalImage=picture.Image;
                click.Invoke(button,new object[]{EventArgs.Empty});
                Check(new Rectangle(window.Left+picture.Left,window.Top+picture.Top,picture.Width,picture.Height)==selection&&
                    rendered!=originalImage&&ReferenceEquals(rendered,picture.Image)&&
                    ((Bitmap)originalImage).GetPixel(0,0).ToArgb()==Color.CadetBlue.ToArgb(),
                    "Desktop screenshot toggles artwork at unchanged physical screen coordinates");
            }
        }
    }
    static void CheckVrScreenshotResultSurface() {
        var ui=new InterfaceText("zh-Hans");
        var state=new VrOverlayFrame();
        var fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var open=typeof(VrPanel).GetMethod("OpenCaptureResult",fields);
        var scene=typeof(VrPanel).GetMethod("CaptureSceneImage",fields);
        var operation=typeof(VrPanel).GetField("overlayCapture",fields);
        var isCurrent=typeof(VrPanel).GetMethod("CaptureCurrent",fields);
        var settings=new Settings();
        using(var panel=new VrPanel(()=>settings,()=>ui,()=>state,(a,b)=>{},()=>{},()=>{},a=>{},(a,b)=>{}))
        using(var image=new Bitmap(800,440))
        using(var g=Graphics.FromImage(image))
        using(var cancelled=new CancellationTokenSource())
        using(var latest=new CancellationTokenSource()) {
            var fullTools=new VrCapturePlacement(VrCaptureGeometry.Front,new RectangleF(-1,-1,2,2));
            var tinyTools=new VrCapturePlacement(VrCaptureGeometry.Front,new RectangleF(0,0,.1f,.04f));
            foreach(var placement in new[]{tinyTools,fullTools}) {
                var tool=VrPanel.SceneToolPose(placement);
                var offset=placement.World.Inverse()*tool;
                Check(tool.IsValid()&&offset.Y-.32f*30/372>placement.Meters.Height/2,"Toolbar clears screenshot edge");
            }
            panel.SaveWorkspace=change=>true;
            typeof(VrPanel).GetField("workspaceSettings",fields).SetValue(panel,true);
            settings.VrWorkspaceConfigured=true;
            Check(panel.WorkspacePageOpen&&panel.WorkspaceKeysReady&&panel.WorkspaceConversationReady,"Settings keep conversation and action keys active");
            typeof(VrPanel).GetField("workspaceEditAction",fields).SetValue(panel,"record");
            Check(!panel.WorkspaceKeysReady&&panel.WorkspaceConversationReady,"Rebinding blocks shortcuts without stopping captions");
            typeof(VrPanel).GetField("workspaceEditAction",fields).SetValue(panel,null);
            settings.VrWorkspaceConfigured=false;
            Check(!panel.WorkspaceKeysReady&&!panel.WorkspaceConversationReady,"Setup cannot enable live actions");
            panel.SaveWorkspace=null;
            typeof(VrPanel).GetField("workspaceSettings",fields).SetValue(panel,false);
            Func<uint,int,uint,int> laser=(kind,x,cursor)=>panel.SceneClick(new VrEvent{Type=kind,X=x,Y=30,Button=1,Cursor=cursor});
            foreach(var test in new[]{new[]{80,61},new[]{200,60},new[]{270,105},new[]{340,25},new[]{170,0}}) {
                laser(300,test[0],1);
                Check(laser(301,0,1)==0&&laser(302,0,1)==test[1]&&laser(302,0,1)==0,
                    "Scene tool dispatch once per pointer click "+test[0]);
            }
            laser(300,270,1);laser(301,0,1);laser(300,340,1);
            Check(laser(302,0,1)==0,"Dragging off send cannot submit");
            laser(300,270,1);laser(301,0,1);
            Check(laser(302,270,2)==0,"Other hand cannot complete send");
            laser(300,270,1);laser(301,0,1);
            Check(panel.SceneClick(new VrEvent{Type=302,Cursor=1,Device=6,Button=1})==0,"Shared cursor IDs cannot cross devices");

            g.Clear(Color.FromArgb(32,123,77));
            var input=new VrCaptureInput(VrCaptureInput.Freeze(image),new PointF(.5f,.5f),VrTransform.At(0,0,0),fullTools);
            var result=new VrCaptureResult(new[]{
                new VrCaptureBlock("Original","译文",box:new[]{400,380,600,620})
            },"简体中文","",input);
            var unplaced=new VrCaptureResult(new[]{new VrCaptureBlock("unplaced","位置不明也显示")},"简体中文","",input);
            open.Invoke(panel,new object[]{unplaced,0});
            Check(!(bool)typeof(VrPanel).GetField("captureTextView",fields).GetValue(panel)&&
                ((VrCapturePaintReport)typeof(VrPanel).GetField("capturePaint",fields).GetValue(panel)).HasTranslation,
                "VR remains on the translated image when geometry is missing");
            open.Invoke(panel,new object[]{result,0});
            var frame=panel.DrawFrame(state);
            Check(frame.GetPixel(400,246).G==123&&frame.GetPixel(400,246).A==255,
                "The actual wrist result frame paints an opaque piece of the captured original");
            using(var texture=(Bitmap)scene.Invoke(panel,new object[]{new Size(800,440)})) {
                var bytes=new byte[texture.Width*texture.Height*4];
                VrOverlayTexture.ReadRgba(texture,bytes);
                Check(bytes[0]==32&&bytes[1]==123&&bytes[2]==77&&bytes[3]==255,
                    "The in-view submission uses the same screenshot artwork and keeps its background");
            }
            operation.SetValue(panel,latest);
            cancelled.Cancel();
            Check(!(bool)isCurrent.Invoke(panel,new object[]{cancelled,null})&&
                (bool)isCurrent.Invoke(panel,new object[]{latest,null}),
                "A previous cancelled capture cannot replace the active capture result");
            operation.SetValue(panel,null);
            var hit=typeof(VrPanel).GetMethod("CaptureHit",fields);
            var click=typeof(VrPanel).GetMethod("CaptureActionClick",fields);
            var buttonRect=typeof(VrPanel).GetMethod("CaptureAction",fields);
            var next=typeof(VrPanel).GetField("nextCapturePartial",fields);
            var isOriginal=typeof(VrPanel).GetField("captureImageOriginal",fields);
            string sent=null;panel.ScreenshotAction=(text,submit)=>{if(submit)sent=text;return "";};
            var send=(Rectangle)buttonRect.Invoke(panel,new object[]{6});
            var sendHit=hit.Invoke(panel,new object[]{new Point(send.Left+8,send.Top+8)});
            Check((int)sendHit!=68&&(int)sendHit!=69,"Screenshot submit is distinct from history send actions");
            click.Invoke(panel,new[]{sendHit});
            Check(sent=="译文","Wrist screenshot sends only the selected text through a fake receiver");
            using(var receiver=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) {
                receiver.Client.ReceiveTimeout=1200;
                var sender=new VrcChatbox(((IPEndPoint)receiver.Client.LocalEndPoint).Port);
                panel.ScreenshotAction=(text,submit)=>submit?sender.Submit(PairWindow.ScreenshotMessage(text),Stopwatch.GetTimestamp()).ToString():"";
                var handle=typeof(VrPanel).GetMethod("Handle",fields);
                typeof(VrPanel).GetField("interactive",fields).SetValue(panel,true);
                Action<int> press=x=>{
                    foreach(uint kind in new uint[]{301,302})handle.Invoke(panel,new object[]{
                        new VrEvent{Type=kind,Button=1,X=x,Y=VrPanel.Height-35,Device=5,Cursor=2},state,VrTransform.At(0,0,0),100L,false,true});
                };
                press(742);
                Check(receiver.Available==0,"A sleeping wrist discards even a stale interactive click");
                typeof(VrPanel).GetField("pointerEnabled",fields).SetValue(panel,true);
                typeof(VrPanel).GetField("pointerSince",fields).SetValue(panel,101L);
                press(742);
                Check(receiver.Available==0,"A queued click from before re-focus cannot submit an image");
                typeof(VrPanel).GetField("pointerSince",fields).SetValue(panel,95L);
                press(742);
                Check(ReadChatboxPacket(receiver)=="译文","Wrist down/up sends translation by OSC to isolated port");
                press(520);press(742);
                Check(ReadChatboxPacket(receiver)=="Original","Wrist down/up sends selected original through OSC");
                press(520);
                var many=String.Join("\n",Enumerable.Repeat("行",12));
                Check(VrcChatbox.Validate(many)==ChatboxResult.TooLong&&
                    sender.Submit(PairWindow.ScreenshotMessage(many),0)==ChatboxResult.Submitted&&
                    ReadChatboxPacket(receiver)==many.Replace("\n"," "),"OCR line breaks no longer block short screenshots");
                Check(VrcChatbox.Validate(PairWindow.ScreenshotMessage(new string('a',145)))==ChatboxResult.TooLong,
                    "No silent truncation of oversized screenshots");
            }
            var point=new Point(310,35);
            Check(!((Rectangle)buttonRect.Invoke(panel,new object[]{5})).IntersectsWith(
                (Rectangle)typeof(VrPanel).GetField("hideButton",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)),
                "The in-view switch does not share any hit area with the close button");
            Check((int)hit.Invoke(panel,new object[]{point})!=65,"History cannot resurrect an old world-space placement");
            var pendingScene=typeof(VrPanel).GetField("scenePublishPending",fields);
            var observing=typeof(VrPanel).GetProperty("WatchCaptureMovement",fields);
            next.SetValue(panel,true);
            int action=(int)hit.Invoke(panel,new object[]{point});
            Check(action==65,"Live screenshot has a temporary scene switch");
            foreach(bool preference in new[]{false,true}) {
                settings.VrCaptureInView=preference;
                pendingScene.SetValue(panel,true);
                Check(panel.SceneRequested&&(bool)observing.GetValue(panel,null),"Manual scenes still observe motion, independent of the next capture default");
                click.Invoke(panel,new object[]{action});
                Check(!panel.SceneRequested&&!(bool)observing.GetValue(panel,null)&&settings.VrCaptureInView==preference,
                    "Hiding a pending screenshot releases motion input without changing the saved preference");
                click.Invoke(panel,new object[]{action});
                Check(!panel.SceneRequested&&settings.VrCaptureInView==preference,"No SteamVR session cannot arm an invisible switch or change the default");
            }
            pendingScene.SetValue(panel,true);
            typeof(VrPanel).GetField("sceneRequestedAt",fields).SetValue(panel,20L);
            typeof(VrPanel).GetMethod("UpdateCaptureScene",fields).Invoke(panel,new object[]{2050L,false});
            Check(!panel.SceneRequested&&(int)hit.Invoke(panel,new object[]{point})==action&&settings.VrCaptureInView,
                "A stalled scene check releases the temporary switch and keeps the wrist image and next-shot default");
            Check(Json.Read<Settings>(Json.Write(settings)).VrCaptureInView&&!Json.Read<Settings>("{}").VrCaptureInView,
                "In-view display is opt-in and the selected default survives a restart");
            typeof(VrPanel).GetField("calibrationRequired",fields).SetValue(panel,true);
            Check((int)hit.Invoke(panel,new object[]{point})!=action,"Viewfinder calibration does not change in-view result preferences");
            typeof(VrPanel).GetField("calibrationRequired",fields).SetValue(panel,false);
            next.SetValue(panel,null);
            var area=(Rectangle)buttonRect.Invoke(panel,new object[]{1});
            foreach(bool original in new[]{true,false}) {
                click.Invoke(panel,new[]{hit.Invoke(panel,new object[]{new Point(area.X+15,area.Y+15)})});
                Check((bool)isOriginal.GetValue(panel)==original,"The same screenshot button switches to "+
                    (original?"the original":"the translation"));
            }
            var footer=(Rectangle)buttonRect.Invoke(panel,new object[]{2});
            point=new Point(footer.Left+15,footer.Top+15);
            Check(footer.Top>500&&(int)hit.Invoke(panel,new object[]{point})==0,"Saved history does not start another capture from the footer");
            foreach(bool regional in new[]{false,true}) {
                next.SetValue(panel,regional);
                Check((int)hit.Invoke(panel,new object[]{point})==62,"Live "+(regional?"regional":"full-screen")+" results offer another capture");
            }
        }
    }

    static void CheckCaptureSceneDismissal() {
        var shutter=VrTransform.At(2,1.5f,-1);
        var moved=VrTransform.At(2.41f,1.5f,-1);
        var small=VrTransform.At(2.12f,1.5f,-1);
        var turn=shutter;
        turn.XZ=.7071f;turn.ZZ=.7071f;turn.XX=.7071f;turn.ZX=-.7071f;
        var inputDismissal=new VrSceneDismissal(shutter);
        inputDismissal.Observe(10,true,null);
        inputDismissal.Observe(43,true,null);
        Check(!inputDismissal.Invalidated,"A momentary stick sample does not dismiss an in-view screenshot");
        inputDismissal.Observe(76,true,null);
        Check(inputDismissal.Invalidated,"Game stick input invalidates an outstanding result without head or image samples");
        Check(VrSceneDismissal.IntentionalStick(.7f,0)&&VrSceneDismissal.IntentionalStick(0,-.65f)&&
            !VrSceneDismissal.IntentionalStick(.2f,.16f)&&!VrSceneDismissal.IntentionalStick(float.NaN,0),
            "Both smooth walking and turning axes count while idle drift and invalid readings are ignored");
        foreach(var head in new[]{moved,turn}) {
            var physicalDismissal=new VrSceneDismissal(shutter);
            physicalDismissal.Shown(0);
            physicalDismissal.Observe(800,false,head);
            Check(!physicalDismissal.Invalidated,"A short reading grace remains after publishing a screenshot");
            physicalDismissal.Observe(1040,false,head);
            physicalDismissal.Observe(1173,false,head);
            Check(physicalDismissal.Invalidated,"A sustained physical headset move dismisses without any mirror sample or joystick input");
        }
        var plane=turn*VrCaptureGeometry.Front;
        var region=new RectangleF(.2f,-.37f,.42f,.10f);
        var placement=new VrCapturePlacement(plane,region);
        var local=plane.Inverse()*placement.World;
        Check(placement.Valid&&Math.Abs(local.X-.41f)<.0001f&&Math.Abs(local.Y-.32f)<.0001f&&Math.Abs(local.Z)<.0001f,
            "A regional image is positioned at the actual angled selection, including its horizontal and vertical offsets");
        Check(Math.Abs(placement.TextureSize.Width/(float)placement.TextureSize.Height-4.2f)<.02f,
            "A narrow regional image preserves the selected shape in the view");
        var located=new VrCaptureInput(new byte[0],null,shutter,placement);
        var placedRows=new[]{new VrCaptureBlock("source","translation",box:new[]{40,70,230,250})};
        var result=new VrCaptureResult(placedRows,"English","",located);
        Check(VrPanel.CanShowCaptureScene(result,true)&&!VrPanel.CanShowCaptureScene(result,false)&&
            !VrPanel.CanShowCaptureScene(new VrCaptureResult("source","translation","English"),true),
            "Only the current live screenshot with verified placement may be displayed automatically");
        var eye=new VrCaptureGeometry(VrTransform.At(0,0,0),-1,1,-.8f,.8f);
        var baseline=SceneFrame(0,0);
        var watch=new VrGameSceneWatch(eye,shutter,baseline,0);
        var renderedTurn=SceneFrame(Math.PI/4,0);
        Check(!watch.Observe(renderedTurn,turn,125)&&!watch.Observe(renderedTurn,turn,250)&&
            !watch.Observe(SceneFrame(0,1),moved,375)&&!watch.Observe(SceneFrame(0,1),moved,500),
            "Physical headset turns and translations do not dismiss the result");
        var foreground=(byte[])baseline.Clone();
        for(int y=22;y<89;y++) for(int x=72;x<119;x++) foreground[y*VrGameSceneWatch.Width+x]=180;
        Check(!watch.Observe(foreground,shutter,625)&&!watch.Observe(foreground,shutter,750),
            "Moving foreground objects do not dismiss the result");
        Check(!watch.Observe(renderedTurn,shutter,875)&&watch.MovementSuspected&&watch.Observe(renderedTurn,shutter,1000),
            "A snap turn with a stationary headset confirms game motion on consecutive captures");
        var walking=new VrGameSceneWatch(eye,shutter,baseline,0);
        walking.NotifyLocomotion(125);
        Check(!walking.Observe(SceneFrame(0,.025),shutter,125)&&!walking.Observe(SceneFrame(0,.55),shutter,250)&&
            walking.Observe(SceneFrame(0,1.1),shutter,375),"Smooth game locomotion makes the pending result stale");
        var changingVideo=new byte[baseline.Length];
        new Random(161).NextBytes(changingVideo);
        var video=new VrGameSceneWatch(eye,shutter,baseline,0);
        Check(!video.Observe(changingVideo,shutter,125)&&!video.MovementSuspected&&!video.Observe(changingVideo,shutter,250),
            "A full-frame visual change with no camera correspondence or game input is not classified as locomotion");
        var rebase=new VrGameSceneWatch(eye,shutter,baseline,0);
        Check(!rebase.Observe(baseline,moved,125)&&!rebase.Observe(baseline,moved,375)&&
            !rebase.Observe(renderedTurn,moved,500)&&rebase.Observe(renderedTurn,moved,625),
            "After settling in a different physical position, game-only turns can still close the image");
        var uncertain=new VrGameSceneWatch(eye,small,new byte[baseline.Length],0);
        Check(!uncertain.Observe(renderedTurn,small,125)&&!uncertain.Observe(renderedTurn,small,250),
            "A flat scene cannot provide a convincing motion vote");
    }

    static byte[] SceneFrame(double yaw,double translation) {
        int width=VrGameSceneWatch.Width,height=VrGameSceneWatch.Height;
        var frame=new byte[width*height];
        double cos=Math.Cos(yaw),sin=Math.Sin(yaw);
        for(int y=0;y<height;y++) for(int x=0;x<width;x++) {
            double ray=(x+.5)/width*2-1,up=.8-(y+.5)/height*1.6;
            double worldX=ray*cos-sin,depth=cos+ray*sin;
            double u=4*worldX/Math.Max(.09,depth)+translation,v=4*up/Math.Max(.09,depth);
            frame[y*width+x]=(byte)(121+34*Math.Sin(u*13.37+v*3.14)+29*Math.Sin(u*4.1-v*19.1)+
                27*Math.Cos(u*8.7+v*15)+24*Math.Sin(u*2.47-v*8.31));
        }
        return frame;
    }

    static void CheckScreenshotArtwork() {
        using(var original=new Bitmap(800,520)) {
            var giant=new[]{5,5,995,995};
            string line="A sufficiently long translation would fit inside a page-sized rectangle.";
            var unsafeResult=new VrCaptureResult(new[]{new VrCaptureBlock("Source",line,box:giant)},"English","");
            bool complete;
            using(var layer=VrCaptureArtwork.Render(unsafeResult,original,true,800,out complete))
                Check(!complete&&layer.GetPixel(400,250).A==0&&layer.GetPixel(6,8).A==0,
                    "A page-sized provider box cannot put any paint on the scene");
            var verified=new VrCaptureResult(new[]{new VrCaptureBlock("Source","Text",box:giant,inkBox:new[]{150,220,410,290})},"English","");
            using(var layer=VrCaptureArtwork.Render(verified,original,true,800,out complete))
                Check(complete&&layer.GetPixel(132,122).A!=0&&layer.GetPixel(400,250).A==0,
                    "A verified ink region takes precedence over a broad provider box");
        }
        using(var original=new Bitmap(920,480))
        using(var g=Graphics.FromImage(original))
        using(var font=new Font("Segoe UI",31,GraphicsUnit.Pixel)) {
            g.Clear(Color.White);
            g.DrawString("Main railway station",font,Brushes.Black,45,52);
            g.DrawString("Departures",font,Brushes.Black,45,96);
            g.DrawString("Tickets",font,Brushes.Black,545,97);
            var anchors=ScreenshotTextDetector.Detect(original,CancellationToken.None);
            Check(anchors.Length==3&&anchors[0].Contains(110,73)&&anchors[1].Contains(115,116)&&anchors[2].Contains(580,116),
                "Bundled detector anchors three neighboring lines independently on the source frame");
            var proof=ScreenshotLineReader.Read(original,anchors,CancellationToken.None);
            var confidenceByAnchor=new double[anchors.Length];
            var partialRead=ScreenshotLineReader.Read(original,anchors,CancellationToken.None,confidenceByAnchor,new[]{2});
            Check(partialRead[0]==null&&partialRead[1]==null&&partialRead[2]==proof[2]&&
                confidenceByAnchor[0]==0&&confidenceByAnchor[2]>0&&
                ScreenshotLineReader.Read(original,anchors,CancellationToken.None,confidenceByAnchor,new[]{1,0},partialRead).SequenceEqual(proof),
                "Partial OCR and later full verification preserve the original anchor index");
            Check(proof.SequenceEqual(new[]{"Main railway station","Departures","Tickets"}),
                "Bundled reader verifies individual crops without inferring their positions from cloud text");
            using(var crop=original.Clone(new Rectangle(20,35,440,60),original.PixelFormat)) {
                bool interrupted=false;
                try {ScreenshotTextDetector.Detect(crop,new CancellationToken(true));}
                catch(OperationCanceledException) {interrupted=true;}
                var narrow=ScreenshotTextDetector.Detect(crop,CancellationToken.None);
                Check(interrupted&&narrow.Length==1&&narrow[0].Contains(90,38)&&
                    ScreenshotTextDetector.Detect(original,CancellationToken.None).SequenceEqual(anchors),
                    "Cancelled, cropped and full images can share a detector without shifting the original anchors");
            }
            var page=new ScreenshotTextRegions(original.Size,anchors);
            page.ReadPage(new[]{new ScreenOcrBlock("Main railway station\nDepartures\nTickets",new[]{30,90,800,310})});
            Check(page.Unread().Length==0&&page.Finish().Select(block=>block.Text).SequenceEqual(new[]{"Main railway station","Departures","Tickets"}),
                "One provider paragraph is assigned to its three distinct local text regions");
            var duplicate=new ScreenshotTextRegions(original.Size,anchors);
            var ticket=new ScreenOcrBlock("Tickets",new[]{565,185,815,295});
            duplicate.ReadPage(new[]{ticket,ticket});
            Check(duplicate.Finish().Length==1&&duplicate.Finish()[0].DisplayBox!=null,
                "Repeated provider records for one physical sign do not make its text unplaceable");
            var recover=new ScreenshotTextRegions(original.Size,anchors);
            recover.ReadPage(new[]{new ScreenOcrBlock("Main railway station\nDepartures\nTickets")});
            Check(recover.Unread().Length==3,"Plain OCR text is not trusted as screen geometry");
            recover.ReadSheet(2,"Tickets");
            recover.ReadSheet(0,"Main railway station");
            recover.ReadSheet(1,"Departures");
            Check(recover.Finish().Length==3&&recover.Finish().All(block=>block.DisplayBox!=null),
                "Recovery text attaches by source region and replaces the unplaced duplicate paragraph");
            var repeated=new ScreenshotTextRegions(original.Size,anchors);
            var sheet=new ScreenshotReadingSheet(original,anchors,new[]{0,1,2});
            sheet.Read(new[]{0,1,2}.Select(id=>new ScreenOcrBlock("Join",
                Api.MapScreenshotBox(new[]{0,0,1000,1000},sheet.Cell(id),sheet.Size))).ToArray(),repeated);
            Check(repeated.Finish().Count(block=>block.Text=="Join"&&block.DisplayBox!=null)==3,
                "Three identical labels stay attached to the three different crop cells");
            var isolated=new ScreenshotTextRegions(original.Size,anchors);
            isolated.FillReliableLocalLines(new[]{"Join","Ticket","Join"},new[]{.986,.997,.982});
            isolated.VerifyLines(new[]{"Ticket","Ticket","Ticket"},new[]{new ScreenOcrBlock("Ticket")},new[]{.99,.99,.99});
            Check(isolated.Finish().Select(block=>block.Text).SequenceEqual(new[]{"Join","Ticket","Join"}),
                "A matching word elsewhere in whole-page OCR cannot replace a confident crop reading");
            var leftovers=new ScreenshotTextRegions(original.Size,anchors);
            var unsupportedBox=new ScreenOcrBlock("Search for worlds",new[]{760,760,950,810});
            leftovers.ReadPage(new[]{unsupportedBox});
            var candidates=leftovers.UnverifiedBoxes();
            Check(candidates.Length==1,"Provider-only regions are isolated from crop-confirmed text");
            leftovers.VerifyProviderBoxes(candidates,new string[1],new double[1]);
            Check(leftovers.Finish().Single().DisplayBox==null,
                "A provider rectangle with no text in the actual region can remain in text but never be painted");
            var busy=Enumerable.Range(0,96).Select(id=>new Rectangle(id%8*70,id/8*28,53,22)).ToArray();
            int covered=0;
            while(covered<busy.Length) {
                var batch=new ScreenshotReadingSheet(original,busy,Enumerable.Range(covered,busy.Length-covered).ToArray());
                covered+=batch.Count;
            }
            Check(covered==96,"Sheet pagination covers every region including the last dense screenshot batch");
            var paragraph=new ScreenshotTextRegions(original.Size,anchors);
            paragraph.ReadPage(new[]{
                new ScreenOcrBlock("Main railway station",new[]{45,102,460,182}),
                new ScreenOcrBlock("Main railway station\nDepartures")
            });
            paragraph.ResolveParagraphs();
            var repaired=paragraph.Finish();
            Check(repaired.Length==2&&repaired[1].Text=="Departures"&&repaired[1].Box[0]<200,
                "A confirmed title binds its adjacent unboxed address to the same column, without borrowing the neighboring column");
        }
        using(var denseFrame=new Bitmap(640,320)) {
            var denseRows=new[]{
                new VrCaptureBlock("Upper","第一行",box:new[]{100,100,620,265}),
                new VrCaptureBlock("Lower","第二行",box:new[]{100,245,620,420})
            };
            var result=new VrCaptureResult(denseRows,"简体中文","");
            bool complete;
            using(var layer=VrCaptureArtwork.Render(result,denseFrame,true,640,out complete))
                Check(complete&&layer.GetPixel(70,36).A!=0&&layer.GetPixel(70,125).A!=0,
                    "Distinct overlapping OCR rows both appear in their respective bands");
        }
        using(var lowResolution=new Bitmap(323,430)) {
            var result=new VrCaptureResult(new[]{
                new VrCaptureBlock("符合国标","Complies with the national standard",box:new[]{40,120,425,169})
            },"English","");
            bool complete;
            using(var layer=VrCaptureArtwork.Render(result,lowResolution,true,430,out complete))
                Check(complete&&layer.GetPixel(15,54).A!=0,
                    "A compact Latin translation can fit a small source label without losing the original region");
        }
        using(var edgeFixture=new Bitmap(400,200))
        using(var g=Graphics.FromImage(edgeFixture)) {
            g.Clear(Color.White);
            g.FillRectangle(Brushes.Black,96,40,30,19);
            g.FillRectangle(Brushes.Black,91,40,2,19);
            var fitted=Api.RefineScreenshotBox(edgeFixture,new[]{250,150,400,350});
            Check(fitted.SequenceEqual(new[]{240,150,400,350}),
                "Box refinement includes connected strokes but leaves nearby disconnected marks outside the translation");
        }
        var blocks=new[]{
            new VrCaptureBlock("Question","问题",box:new[]{280,110,790,200}),
            new VrCaptureBlock("A. Mars","A. 火星",box:new[]{300,350,480,430}),
            new VrCaptureBlock("B. Venus","B. 金星",box:new[]{560,350,790,430}),
            new VrCaptureBlock("Other text","侧边告示",box:new[]{40,270,220,355}),
            new VrCaptureBlock("Unknown","仍可在文字视图阅读")
        };
        byte[] source;
        using(var image=new Bitmap(800,550))
        using(var g=Graphics.FromImage(image)) {
            g.Clear(Color.FromArgb(28,42,57));
            source=Screenshot.Encode(image);
            var result=new VrCaptureResult(blocks,"简体中文","其他文字",new VrCaptureInput(source,null));
            bool complete;
            using(var rendered=VrCaptureArtwork.Render(result,image,true,800,out complete)) {
                Check(rendered.GetPixel(20,20).A==0&&rendered.GetPixel(241,198).A!=0&&
                    rendered.GetPixel(450,198).A!=0&&rendered.GetPixel(35,151).A!=0,
                    "Image and view overlays place distinct translations at both choices and the side sign");
            }
            Check(!complete&&result.Translation.Contains("仍可在文字视图阅读")&&
                !VrCaptureArtwork.Positioned(blocks[4]),"An unlocated OCR block remains readable in the text view");
            var patchBounds=blocks.Where(VrCaptureArtwork.Positioned).Select(block=>VrCaptureArtwork.MapBox(block.Box,image.Size)).ToArray();
            using(var composed=VrCaptureArtwork.Render(result,image,false,image.Size)) {
                bool outsideUntouched=true;
                for(int y=0;y<image.Height&&outsideUntouched;y++) for(int x=0;x<image.Width;x++) {
                    if(patchBounds.Any(box=>box.Contains(x,y))) continue;
                    if(composed.GetPixel(x,y).ToArgb()!=image.GetPixel(x,y).ToArgb()) {outsideUntouched=false;break;}
                }
                Check(outsideUntouched,"Final image preserves every original pixel outside its identified text boxes");
            }
            string overflow=new string('字',350);
            var dense=new VrCaptureResult(new[]{new VrCaptureBlock("A",overflow,box:new[]{150,150,190,180})},"简体中文","");
            using(var ink=VrCaptureArtwork.Render(dense,image,true,800,out complete)) {
                Check(!complete&&dense.Translation==overflow&&ink.GetPixel(121,84).A!=0&&ink.GetPixel(155,85).A==0,
                    "Overflow is marked inside its own box, with the full text retained");
            }
            var caption=new VrCaptureResult(new[]{new VrCaptureBlock("A",overflow,box:new[]{150,150,190,180},caption:"短")}, "简体中文","");
            var shortened=new VrCaptureResult(new[]{new VrCaptureBlock("A","短",box:new[]{150,150,190,180})},"简体中文","");
            using(var ink=VrCaptureArtwork.Render(caption,image,true,800,out complete))
            using(var comparison=VrCaptureArtwork.Render(shortened,image,true,800)) {
                Check(!complete&&caption.Translation==overflow&&VrCaptureInput.Freeze(ink).SequenceEqual(VrCaptureInput.Freeze(comparison)),
                    "A concise localized caption appears in the same source box while the complete translation remains available");
            }
            var folder=Path.Combine(Path.GetTempPath(),"VRCTranslate-artwork-"+Guid.NewGuid().ToString("N"));
            string saved=null;
            try {
                saved=VrCaptureArtwork.Save(result,folder);
                Check(File.ReadAllBytes(Path.Combine(saved,"original.png")).SequenceEqual(source)&&
                    File.Exists(Path.Combine(saved,"translation.png"))&&
                    File.ReadAllText(Path.Combine(saved,"text.txt")).Contains("侧边告示"),
                    "Manual export preserves exact original bytes and saves a mapped image plus text");
                var history=new VrHistory(folder);
                int id=history.AddScreenshot(result);
                Check(history.ToggleFavorite(id)&&new VrHistory(folder).Entries[0].Screenshot.Png.SequenceEqual(source),
                    "An explicitly favorited capture reopens with its raw image after restart");
                for(int i=0;i<40;i++) history.AddResult("a","b",false);
                Check(history.Entries.Count==VrHistory.Limit&&history.Entries[0].Favorite&&history.Entries[0].Id==id,
                    "Favorites survive recent history eviction");
                var reopened=new VrHistory(folder);
                Check(reopened.ToggleFavorite(reopened.Entries[0].Id)&&new VrHistory(folder).Entries.Count==0,
                    "Unfavoriting removes only the persisted favorite");
            } finally {
                if(saved!=null) {
                    foreach(string file in Directory.GetFiles(saved)) File.Delete(file);
                    Directory.Delete(saved);
                }
                if(Directory.Exists(folder)) {
                    foreach(string file in Directory.GetFiles(folder)) File.Delete(file);
                    Directory.Delete(folder);
                }
            }
        }
        var eye=new VrCaptureGeometry(VrTransform.At(-.031f,0,0),-1.2f,1.05f,-1,1);
        var mirror=new Size(2000,1600);
        var rect=new Rectangle(310,230,1020,990);
        var panel=eye.FrontBounds(rect,mirror);
        float depth;
        var placement=VrCapturePlacement.Full(VrTransform.At(0,0,0),panel);
        var left=eye.Project(placement.World,-placement.Meters.Width/2,placement.Meters.Height/2,out depth);
        var right=eye.Project(placement.World,placement.Meters.Width/2,-placement.Meters.Height/2,out depth);
        Check(Math.Abs(left.X*mirror.Width-rect.Left)<.05f&&Math.Abs(left.Y*mirror.Height-rect.Top)<.05f&&
            Math.Abs(right.X*mirror.Width-rect.Right)<.05f&&Math.Abs(right.Y*mirror.Height-rect.Bottom)<.05f,
            "Full-view placement round-trips through asymmetric calibrated eye pixels");
    }
    static void CheckScreenshotLayout() {
        string tag="<｜ref｜>text<｜/ref｜><｜box｜>[[49,340,202,430]]<｜/box｜>";
        var blocks=Api.ReadNativeScreenshotBlocks(tag+"LOBBY NOTICE\nMeet at 7 PM\n"+
            tag.Replace("49,340,202,430","337,200,814,260")+"Which planet is known as the Red Planet?\n"+
            tag.Replace("49,340,202,430","380,370,650,600")+"A. Venus  C. Saturn\nB. Mars  D. Mercury");
        Check(blocks.Select(b=>b.Text).SequenceEqual(new[]{
            "LOBBY NOTICE\nMeet at 7 PM","Which planet is known as the Red Planet?",
            "A. Venus","C. Saturn","B. Mars","D. Mercury"})&&blocks.All(b=>b.Box!=null)&&blocks[1].Box[0]==337,
            "Rich OCR keeps coordinates and exposes choices even when the provider merges a grid into one text block");
        var layout=Json.Read<Dictionary<string,object>>("{\"primary\":[1],\"groups\":[[2,3,4,5,6]]}");
        string[] translated={"旁边告示","哪颗行星是红色的？","金星","土星","火星","水星"};
        var result=Api.LayoutScreenshotBlocks(layout,blocks,translated,true,new PointF(.5f,.5f));
        Check(result.Select(row=>row.Original).SequenceEqual(new[]{blocks[1].Text,blocks[2].Text,blocks[4].Text,
            blocks[3].Text,blocks[5].Text,blocks[0].Text})&&result[5].StartsOther&&result[2].Translation=="B. 火星",
            "Physical focus takes priority over an incorrect model choice while labels and original translations remain linked");
        var sideBySide=new[]{
            new ScreenOcrBlock("Left",new[]{100,250,448,700}),
            new ScreenOcrBlock("Right",new[]{552,250,900,700})
        };
        layout=Json.Read<Dictionary<string,object>>("{\"primary\":[1],\"groups\":[[2]]}");
        var shared=Api.LayoutScreenshotBlocks(layout,sideBySide,new[]{"左","右"},true,new PointF(.5f,.5f));
        Check(shared.Length==2&&shared[1].StartsGroup&&!shared.Any(row=>row.StartsOther),
            "Two similarly placed boards remain separate without relegating one to other text");
        layout=Json.Read<Dictionary<string,object>>("{\"primary\":[2],\"groups\":[[2]]}");
        var invalid=Api.LayoutScreenshotBlocks(layout,sideBySide,new[]{"左","右"},true,new PointF(.5f,.5f));
        Check(invalid[0].Original=="Left"&&invalid[1].Original=="Right",
            "An invalid group cannot duplicate or drop recognized originals");
        Check(invalid[0].Box.SequenceEqual(sideBySide[0].Box)&&invalid[1].Box.SequenceEqual(sideBySide[1].Box)&&
            Api.LayoutScreenshotBlocks(layout,new[]{new ScreenOcrBlock("Synthetic",new[]{0,0,500,1000},true)},
                new[]{"粗略位置"},false)[0].Box==null,
            "Fallback grouping keeps real boxes and withholds synthetic half-screen positions from image labels");
        var settings=Json.Read<Settings>(Json.Write(new Settings {VrShowCaptureTranslation=true,VrPanelScale=140}));
        Check(settings.VrShowCaptureTranslation&&!new Settings().VrShowCaptureTranslation,"Screenshot translation pin persists while upgrades default to original");
        Check(settings.VrPanelScale==140&&VrPanel.PanelScale(0)==100&&VrPanel.PanelScale(500)==175,
            "VR panel scale persists with a neutral default and bounded geometry");
        var beep=VrCaptureCue.Wave(false);
        var shutter=VrCaptureCue.Wave(true);
        Check(beep.Length>44&&shutter.Length>beep.Length&&Encoding.ASCII.GetString(beep,0,4)=="RIFF"&&
            beep.Skip(44).Any(i=>i!=0)&&shutter.Skip(44).Any(i=>i!=0),"Countdown and shutter are distinct audible PCM cues");
    }
    sealed class ScreenshotRecoveryHandler : HttpMessageHandler {
        internal int OcrCalls,TranslateCalls;
        internal bool Complete,IncompleteTranslation,AuthError;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) {
            string payload;
            if(request.RequestUri.AbsolutePath.EndsWith("/ocr",StringComparison.Ordinal)) {
                Interlocked.Increment(ref OcrCalls);
                if(AuthError) return new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("{}")};
                var parts=(MultipartFormDataContent)request.Content;
                var file=parts.First(part=>part.Headers.ContentDisposition.FileName!=null);
                var purpose=await parts.First(part=>part.Headers.ContentDisposition.FileName==null).ReadAsStringAsync();
                if(purpose!="rich_layout_recognition") throw new InvalidOperationException("Recovery tiles must request actual text boxes.");
                using(var frame=VrCaptureArtwork.Open(await file.ReadAsByteArrayAsync())) {
                    bool whole=frame.Width==1000;
                    bool startsRed=frame.GetPixel(frame.Width/2,0).R>200;
                    string reason=whole&&!Complete?"length":"stop";
                    string text=whole?(Complete?Tag("今夜は空いてる？","60,100,240,200")+Tag("次の世界へ","760,100,940,200"):"Board A"):
                        startsRed?Tag("Board A","100,100,400,200")+Tag("Shared","780,500,920,575"):
                        Tag("Board B","600,100,900,200")+Tag("Shared","113,500,253,575");
                    payload=Json.Write(new {pages=new[]{new {finish_reason=reason,text=text}}});
                }
            } else {
                int ordinal=++TranslateCalls;
                string body=await request.Content.ReadAsStringAsync();
                if(body.Contains("image_url")||body.Contains("base64")) throw new InvalidOperationException("Do not send the capture to the translator.");
                var fields=Json.Read<Dictionary<string,object>>(body);
                var messages=(System.Collections.IList)fields["messages"];
                string input=Json.Str(Json.Obj(messages[1]),"content");
                string answer=Complete?
                    "{\"source\":\"ja\",\"target\":\"zh-Hans\",\"translations\":[{\"id\":1,\"text\":\"今晚有空吗？\"},{\"id\":2,\"text\":\"去下一个世界\"}],\"primary\":[],\"groups\":[[1],[2]]}":
                    IncompleteTranslation&&ordinal==1?"{\"translations\":[{\"id\":1,\"text\":\"告示甲\"}]}":
                    Json.Write(new {lines=Json.Read<string[]>(input).Select(item=>item=="Board A"?"告示甲":item=="Board B"?"告示乙":"公共标题").ToArray()});
                payload=Json.Write(new {choices=new[]{new {finish_reason="stop",message=new {content=answer}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(payload,Encoding.UTF8,"application/json")};
        }
        static string Tag(string text,string box) {return "<|ref|>text<|/ref|><|det|>[["+box+"]]<|/det|>"+text+"\n";}
    }
    sealed class PartialBatchHandler : HttpMessageHandler {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            ++Calls;
            string value="{}";
            if(Calls>1) {
                var packet=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                var messages=(System.Collections.IList)packet["messages"];
                var lines=Json.Read<string[]>(Json.Str(Json.Obj(messages[1]),"content"));
                bool split=lines.Length>1&&lines.Contains("Row 1");
                value=Json.Write(new{lines=split?new string[0]:lines.Select(s=>s.Replace("Row","Ligne")).ToArray()});
            }
            var raw=Json.Write(new{choices=new[]{new{message=new{content=value}}}});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(raw)};
        }
    }
    static async Task CheckScreenshotBatchRecovery() {
        var input=new VrCaptureInput(new byte[]{1},null);
        var settings=new Settings{Translation=Profile("http://127.0.0.1:1/mock","model","")};
        var handler=new PartialBatchHandler();
        var rows=Enumerable.Range(0,42).Select(i=>new ScreenOcrBlock("Row "+(i+1),new[]{10,i*20,90,i*20+18})).ToArray();
        using(var api=new Api(handler)) {
            var result=await api.TranslateScreenshotLayout(settings,input,rows,PairLanguage.Get("fr"),new InterfaceText("en"),CancellationToken.None);
            Check(handler.Calls<16&&ReferenceEquals(result.Capture,input)&&result.Blocks.Length==rows.Length&&
                rows.Select((r,i)=>result.Blocks[i].Translation=="Ligne "+(i+1)&&result.Blocks[i].Box.SequenceEqual(r.Box)).All(x=>x),
                "One malformed block cannot force single-row requests for the rest of a capture or move a translation");
        }
        using(var frame=new Bitmap(96,26)) {
            using(var g=Graphics.FromImage(frame))g.Clear(Color.FromArgb(45,54,67));
            var bounds=new Rectangle(2,2,60,14);
            frame.SetPixel(3,3,Color.FromArgb(46,54,66));
            var flat=new ScreenshotTextRegions(frame.Size,new[]{bounds});
            flat.ExcludeBlankCrops(frame,new[]{.1},CancellationToken.None);
            var uncertain=new ScreenshotTextRegions(frame.Size,new[]{bounds});
            uncertain.ExcludeBlankCrops(frame,new[]{.85},CancellationToken.None);
            Check(flat.Anchors.Single()==bounds&&flat.Unread().Length==0&&flat.Finish().Length==0&&
                uncertain.Unread().SequenceEqual(new[]{0}),"Skip only unread weak blank crops, retaining raw geometry and possible text");
            Check(!ScreenshotTextDetector.ContainsInk(frame,bounds,CancellationToken.None),
                "A near-uniform gap cannot trigger a cloud reading sheet");
            frame.SetPixel(bounds.Right-1,bounds.Bottom-1,Color.FromArgb(45,57,67));
            Check(ScreenshotTextDetector.ContainsInk(frame,bounds,CancellationToken.None),
                "Even one low-contrast stroke on the final pixel keeps the region");
        }
        var anchors=new[]{new Rectangle(10,20,120,30),new Rectangle(131,21,23,28)};
        var words=new ScreenshotTextRegions(new Size(1000,1000),anchors);
        words.ReadPage(new[]{new ScreenOcrBlock("Quai 7",new[]{12,20,152,50})});
        Check(words.Unread().Length==0&&words.Finish().Single().Text=="Quai 7"&&
            words.Finish().Single().InkBox.SequenceEqual(new[]{10,20,154,50}),
            "One close, aligned label keeps its suffix inside the measured ink bounds");
        var separate=new ScreenshotTextRegions(new Size(1000,1000),new[]{anchors[0],new Rectangle(184,21,23,28)});
        separate.ReadPage(new[]{new ScreenOcrBlock("Quai 7",new[]{12,20,207,50})});
        Check(separate.Unread().Length!=0,"A page box cannot join separate signs across a gap");
        foreach(string label in new[]{"Porte 2","出口 3","Выход 7","محطة ٤","Giriş 5","प्लेटफ़ॉर्म २"}) {
            var region=new ScreenshotTextRegions(new Size(1000,1000),new[]{anchors[0]});
            region.VerifyCropVariants(new[]{label},new[]{.94},new[]{0},new[]{label},new[]{.97});
            Check(region.Finish().Single().Text==label,"Matching independent crops keep the exact label "+label);
        }
        var conflict=new ScreenshotTextRegions(new Size(1000,1000),anchors);
        conflict.VerifyCropVariants(new[]{"Area 1.2","-91"},new[]{.99,.99},new[]{0,1},new[]{"Area 12","91"},new[]{.99,.99});
        Check(conflict.Unread().Length==2,"Decimal and sign conflicts must not be accepted as an agreement");
    }
    static async Task CheckScreenshotRecovery() {
        var ui=new InterfaceText("zh-Hans");
        var config=new Settings {Ocr=QuickPresets.ScreenshotRecognition("test-ocr"),
            Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local","")};
        byte[] png;
        using(var frame=new Bitmap(1000,600))
        using(var g=Graphics.FromImage(frame)) {
            g.FillRectangle(Brushes.Red,0,0,500,600);
            g.FillRectangle(Brushes.Blue,500,0,500,600);
            png=VrCaptureInput.Freeze(frame);
        }
        using(var handler=new ScreenshotRecoveryHandler())
        using(var api=new Api(handler)) {
            var input=new VrCaptureInput(png,new PointF(.5f,.5f));
            handler.Complete=true;
            var blocks=await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None,true);
            var result=await api.TranslateScreenshotLayout(config,input,blocks,PairLanguage.Get("ja"),ui,CancellationToken.None,
                PairLanguage.Get("zh-Hans"));
            Check(handler.OcrCalls==1&&handler.TranslateCalls==1&&result.Detected.Code=="ja"&&result.Target.Code=="zh-Hans"&&
                ReferenceEquals(result.Capture,input)&&result.Blocks[1].Box.SequenceEqual(new[]{760,100,940,200}),
                "Mixed-direction full screenshot binds one positioned OCR and one text-only request to its frozen image");
            handler.Complete=false;handler.OcrCalls=handler.TranslateCalls=0;
            blocks=await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None,true);
            Check(handler.OcrCalls==3&&blocks.Length==3&&
                blocks.Single(block=>block.Text=="Board A").DisplayBox.SequenceEqual(new[]{60,100,240,200})&&
                blocks.Single(block=>block.Text=="Board B").DisplayBox.SequenceEqual(new[]{760,100,940,200})&&
                blocks.Count(block=>block.Text=="Shared")==1,
                "A truncated image gets one overlapping tile pass, preserving remapped positions and deduplicating the seam");
            handler.IncompleteTranslation=true;
            result=await api.TranslateScreenshotLayout(config,input,blocks,PairLanguage.Get("zh-Hans"),ui,CancellationToken.None);
            Check(handler.TranslateCalls==2&&result.Blocks.Length==3&&result.Blocks.All(VrCaptureArtwork.Positioned)&&
                result.Blocks.Single(row=>row.Original=="Board B").Translation=="告示乙",
                "A malformed translation reply retries text without losing the recovered source positions");
            handler.OcrCalls=0;handler.AuthError=true;
            bool unauthorized=false;
            try {await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None,true);}
            catch(ApiResponseException ex) {unauthorized=ex.Status==401;}
            Check(unauthorized&&handler.OcrCalls==1,"An invalid key is surfaced without repeated image uploads");
        }
    }
    static void CheckOvrShortcutPreservation() {
        string directory=Path.Combine(Path.GetTempPath(),"vrc-ovr-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            string path=Path.Combine(directory,"OVR.ini"),profile=Path.Combine(directory,"original.json");
            string folder=Path.Combine(directory,"copies");
            var bom=new UTF8Encoding(true);
            const string incoming="[video]\r\nscale=0.75\r\n\r\n[keyboardShortcuts]\r\nkeyboardOne=custom1\r\n"+
                "keyboardTwo=custom2\r\nkeyboardThree=\r\n\r\n[motion]\r\nkeep=this\r\n";
            const string motion="{\"sources\":[{\"path\":\"/user/hand/left/input/x\",\"mode\":\"button\","+
                "\"parameters\":{\"custom_setting\":\"value\"},\"inputs\":{\"click\":{\"output\":\"/actions/motion/in/heighttoggle\"}}}]}";
            string original="{\"app_key\":\""+VrRuntime.OvrApp+"\",\"controller_type\":\"oculus_touch\",\"name\":\"custom\","+
                "\"bindings\":{\"/actions/motion\":"+motion+"}}";
            File.WriteAllText(path,incoming,bom);File.WriteAllText(profile,original,bom);
            var originalBytes=File.ReadAllBytes(path);
            var profileBytes=File.ReadAllBytes(profile);
            string active=new Uri(profile).AbsoluteUri;
            string initial=active;
            var conflict=new OvrRecordingBinding(path,folder,active,profile,0,"click");
            bool blocked=false;
            try {conflict.Apply(()=>active,url=>active=url,()=>false);}
            catch(InvalidOperationException) {blocked=true;}
            Check(blocked&&conflict.ConflictDescription.Contains("heighttoggle")&&active==initial&&
                File.ReadAllBytes(path).SequenceEqual(originalBytes),"An occupied OVR gesture cannot replace Height Toggle or edit settings");
            var plan=new OvrRecordingBinding(path,folder,active,profile,0,"long");
            string receipt=plan.Apply(()=>active,url=>active=url,()=>false);
            var changedBytes=File.ReadAllBytes(path);
            var output=Json.Read<Dictionary<string,object>>(File.ReadAllText(new Uri(active).LocalPath));
            var sets=Json.Obj(output["bindings"]);
            Check(receipt!=null&&changedBytes.Take(3).SequenceEqual(bom.GetPreamble())&&
                File.ReadAllText(path)==incoming.Replace("keyboardThree=","keyboardThree=^*s")&&
                File.ReadAllBytes(profile).SequenceEqual(profileBytes)&&Json.Write(sets["/actions/motion"])==motion,
                "Application adds one keyboard entry and preserves the original OVR profile and unrelated INI bytes");
            Check(Json.Write(sets["/actions/misc"]).Contains("\"long\":")&&
                Json.Write(sets["/actions/misc"]).Contains("/actions/misc/in/keyboardthree"),"Long press uses the SteamVR long input");
            var next=new OvrRecordingBinding(path,folder,active,new Uri(active).LocalPath,8,"threshold",73);
            string pressure=next.PatchedProfile();
            var chord=new OvrRecordingBinding(path,folder,active,new Uri(active).LocalPath,4,"chord",65,new[]{5,2});
            string combined=chord.PatchedProfile();
            string touch=new OvrRecordingBinding(path,folder,active,new Uri(active).LocalPath,10,"touch").PatchedProfile();
            string stick=new OvrRecordingBinding(path,folder,active,new Uri(active).LocalPath,4,"north").PatchedProfile();
            string toggle=new OvrRecordingBinding(path,folder,active,new Uri(active).LocalPath,1,"toggle").PatchedProfile();
            Check(pressure.Contains("\"trigger\"")&&pressure.Contains("\"0.73\"")&&pressure.Contains("\"0.58\"")&&
                combined.Contains("\"chords\"")&&combined.Contains("[\"/user/hand/right/input/a\",\"click\"]")&&
                touch.Contains("\"touch\"")&&stick.Contains("\"north\"")&&toggle.Contains("\"toggle_button\""),
                "Pressure, multi-button chord, touch, stick direction and toggle serialize as SteamVR modes");
            OvrRecordingBinding.Restore(path,folder,()=>active,url=>active=url,()=>false);
            Check(active==initial&&File.ReadAllBytes(path).SequenceEqual(originalBytes)&&File.ReadAllBytes(profile).SequenceEqual(profileBytes),
                "Undo restores the prior binding and exact INI bytes");
        } finally {
            string copies=Path.Combine(directory,"copies");
            if(Directory.Exists(copies)) {
                foreach(string item in Directory.GetFiles(copies)) File.Delete(item);
                Directory.Delete(copies);
            }
            foreach(string item in Directory.GetFiles(directory)) File.Delete(item);
            Directory.Delete(directory);
        }
    }
    static void CheckIndependentOvrShortcuts() {
        string folder=Path.Combine(Path.GetTempPath(),"vrc-four-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string ini=Path.Combine(folder,"OVR.ini"),original=Path.Combine(folder,"original.json");
        try {
            const string initial="[keyboardShortcuts]\r\nkeyboardOne=^>m\r\nkeyboardTwo=^>m\r\nkeyboardThree=^*s\r\n"+
                "keyPressMisc=F9\r\nkeyPressSystem=F9\r\n\r\n[audio]\r\nleave=yes\r\n";
            File.WriteAllText(ini,initial);
            string profile="{\"app_key\":\""+VrRuntime.OvrApp+"\",\"controller_type\":\"oculus_touch\",\"bindings\":"+
                "{\"/actions/misc\":{\"sources\":[{\"path\":\"/user/hand/left/input/x\",\"mode\":\"button\",\"inputs\":"+
                "{\"double\":{\"output\":\"/actions/misc/in/keyboardthree\"}}}]}}}";
            File.WriteAllText(original,profile);
            string active=new Uri(original).AbsoluteUri;
            string[] targets=new string[4];
            for(int i=0;i<4;i++) {
                var change=new OvrRecordingBinding(ini,folder,active,new Uri(active).LocalPath,i,"double",65,null,(OvrShortcutAction)i);
                change.Apply(()=>active,url=>active=url,()=>false);
                targets[i]=active;
            }
            string written=File.ReadAllText(ini);
            string chosen=File.ReadAllText(new Uri(active).LocalPath);
            Check(written==initial.Replace("keyboardTwo=^>m","keyboardTwo=^*G3").Replace("keyboardOne=^>m","keyboardOne=^*G4")
                .Replace("keyPressMisc=F9","keyPressMisc=G9")&&File.ReadAllText(original)==profile&&
                chosen.Contains("keyboardthree")&&chosen.Contains("keyboardtwo")&&chosen.Contains("keyboardone")&&chosen.Contains("keypressmisc"),
                "Recording, listening and both capture actions coexist in distinct OVR slots without touching other settings");
            var cancel=new OvrRecordingBinding(ini,folder,active,new Uri(active).LocalPath,5,"long",65,null,OvrShortcutAction.CancelReply);
            cancel.Apply(()=>active,url=>active=url,()=>false);
            Check(File.ReadAllText(ini)==written.Replace("keyPressSystem=F9","keyPressSystem=G5")&&
                File.ReadAllText(new Uri(active).LocalPath).Contains("keyPressSystem".ToLowerInvariant()),
                "VR reply cancellation uses its own F15 slot and preserves the four existing shortcuts");
            OvrRecordingBinding.Restore(ini,folder,()=>active,url=>active=url,()=>false);
            Check(active==targets[3]&&File.ReadAllText(ini)==written,"Removing the cancel binding restores the previous settings");
            var collision=new OvrRecordingBinding(ini,folder,active,new Uri(active).LocalPath,3,"double",65,null,OvrShortcutAction.Listen);
            Check(collision.ConflictDescription.Contains("keypressmisc"),"A shortcut cannot take another feature's gesture");
            var rebind=new OvrRecordingBinding(ini,folder,active,new Uri(active).LocalPath,2,"long",65,null,OvrShortcutAction.Listen);
            rebind.Apply(()=>active,url=>active=url,()=>false);
            var patched=Json.Read<Dictionary<string,object>>(File.ReadAllText(new Uri(active).LocalPath));
            var bindings=Json.Obj(patched["bindings"]);
            var misc=Json.Obj(bindings["/actions/misc"]);
            var activeInputs=((System.Collections.IList)misc["sources"]).Cast<object>().Select(Json.Obj).ToArray();
            Check(activeInputs.Count(item=>Json.Write(item["inputs"]).Contains("keyboardtwo"))==1&&
                activeInputs.Any(item=>Json.Str(item,"path").EndsWith("/a")&&Json.Write(item["inputs"]).Contains("\"long\"")&&
                    Json.Write(item["inputs"]).Contains("keyboardtwo"))&&
                activeInputs.Any(item=>Json.Str(item,"path").EndsWith("/b")&&Json.Write(item["inputs"]).Contains("keypressmisc")),
                "Rebinding listening removes only its own previous action and leaves regional capture intact");
            OvrRecordingBinding.Restore(ini,folder,()=>active,url=>active=url,()=>false);
            Check(active==targets[3]&&File.ReadAllText(ini)==written,"Undo restores the previous four-action profile");
            OvrRecordingBinding.Restore(ini,folder,()=>active,url=>active=url,()=>false);
            Check(active==targets[2]&&!File.ReadAllText(ini).Contains("keyPressMisc=G9")&&File.ReadAllText(ini).Contains("keyboardTwo=^*G3"),
                "Undoing regional capture preserves full capture and listening");
        } finally {
            foreach(string item in Directory.GetFiles(folder)) File.Delete(item);
            Directory.Delete(folder);
        }
    }
    static void CheckVrConversation() {
        var draft=new VrReplyDraft(3,false,"both");
        Check(!draft.CanSubmit(-1,1000)&&draft.SendsText&&draft.SendsVoice,
            "A new turn cannot submit while its recording is active");
        draft.Original="好，我跟着你。";
        draft.SetTranslation(0,"うん、ついていくよ。");
        draft.Ready(12,1000);
        Check(!draft.CanSubmit(11,1100)&&draft.CanSubmit(12,1100)&&!draft.CanSubmit(12,31001),
            "Only the visible current draft is confirmable before its expiry");
        draft.Stage=VrReplyStage.Working;
        Check(!draft.CanSubmit(12,1100),"Retranslating removes the previous confirmation target immediately");
        Check(!VrPanel.ReplyEventAfterPaint(86,87)&&!VrPanel.ReplyEventAfterPaint(87,87)&&
            VrPanel.ReplyEventAfterPaint(Int32.MinValue,Int32.MaxValue),
            "A hotkey queued before the draft appeared cannot send it even across tick wraparound");
        foreach(string code in InterfaceText.Supported) {
            var language=new InterfaceText(code);
            using(var image=VrConversationLayer.Draw(181,language.Get("vrMyReply"),draft.Translation,draft.Original,
                language.Get("vrReplyConfirm",language.Get("vrReplyOutput_both")),true)) {
                Check(image.GetPixel(0,0).A==0&&image.GetPixel(10,90).A>240&&image.GetPixel(600,149).A>230,
                    "VR conversation card renders a readable panel over a transparent texture in "+code);
            }
        }
    }
    static void CheckKeyPlans() {
        var old=VrWorkspaceRules.Defaults();
        Check(VrWorkspaceRules.Linked(old,false)&&!old.ContainsKey("stop")&&VrWorkspaceRules.Binding(old,"stop").Key==4,
            "Legacy profile inherits the start key for stop without rewriting the profile");
        var proposal=ShortcutPlan.Propose(old,"main",new VrBinding{Key=0,Gesture=0},true);
        Check(proposal.Save==null&&proposal.Other=="redo"&&(proposal.Overlap&VrWorkspacePhase.Review)!=0&&proposal.Replace==null&&
            proposal.Exchange!=null&&VrWorkspaceRules.Ready(proposal.Exchange)&&old["redo"].Key==0,
            "An X double-press conflicts at review, allows atomic swap, never drops required redo");
        var swapped=proposal.Exchange;
        Check(VrWorkspaceRules.Main.All(k=>swapped[k].Key==0)&&swapped["redo"].Key==4&&
            !Object.ReferenceEquals(swapped["confirm"],swapped["record"]),"Main swap updates all three commands independently");
        var input=new VrWorkspaceInput();var samples=new VrWorkspaceSample[12];long t=100;
        Func<VrWorkspacePhase,int,bool,string> step=(phase,key,down)=>{samples[key].Click=down;return input.Read(swapped,samples,t+=55,phase);};
        foreach(var pair in new[]{new {stage=VrWorkspacePhase.Idle,name="record"},new {stage=VrWorkspacePhase.Recording,name="stop"},
            new {stage=VrWorkspacePhase.Working,name=(string)null},new {stage=VrWorkspacePhase.Review,name="confirm"},
            new {stage=VrWorkspacePhase.Retry,name="confirm"}}) {
            Check(step(pair.stage,0,true)==null&&step(pair.stage,0,false)==null&&step(pair.stage,0,true)==null&&
                step(pair.stage,0,false)==null&&step(pair.stage,0,true)==pair.name,"Shared X requires fresh presses in "+pair.stage);
        }
        var split=ShortcutPlan.Propose(swapped,"stop",new VrBinding{Key=2,Gesture=1},false).Save;
        Check(split!=null&&split["stop"].Key==2&&!VrWorkspaceRules.Linked(split,false)&&!VrWorkspaceRules.Linked(swapped,true),
            "Advanced stop can differ from record, and split mode survives identical key assignments");
        var reused=ShortcutPlan.Propose(swapped,"full",new VrBinding{Key=4,IdleOnly=true},true);
        Check(reused.Save!=null&&ShortcutPlan.Propose(swapped,"full",new VrBinding{Key=4},true).Save==null,
            "Only explicit idle scope allows full screenshot and redo to share a gesture");
        var shared=reused.Save;input.Reset();
        Func<VrWorkspacePhase,string> press=phase=>{
            var results=new[]{false,true,false,true,false}.Select(d=>{samples[4].Click=d;return input.Read(shared,samples,t+=60,phase);});
            return results.SingleOrDefault(v=>v!=null);
        };
        Check(press(VrWorkspacePhase.Idle)=="full"&&press(VrWorkspacePhase.Review)=="redo"&&press(VrWorkspacePhase.Working)==null,
            "Idle reuse delivers exactly one phase-specific action");
        var replacement=ShortcutPlan.Propose(shared,"region",new VrBinding{Key=4,IdleOnly=true},true);
        Check(replacement.Save==null&&replacement.Replace!=null&&!replacement.Replace.ContainsKey("full")&&replacement.Replace.ContainsKey("redo"),
            "Explicit replacement affects only one optional shortcut");
        Check(ShortcutPlan.Propose(shared,"main",new VrBinding{Key=4},true).Multiple&&
            ShortcutPlan.Propose(shared,"main",new VrBinding{Key=4},true).Exchange==null,"A swap conflicting with a third binding is never proposed");
        var roundTrip=new Settings{VrBindings=shared,VrSeparateReplyKeys=true}.Clone();
        Check(roundTrip.VrSeparateReplyKeys&&roundTrip.VrBindings["full"].IdleOnly&&roundTrip.VrBindings["stop"].Key==0,
            "Independent reply bindings and their limits survive serialization");
        var onReview=new Dictionary<string,VrBinding>{{"confirm",new VrBinding{Key=0,Gesture=13,Partners=new[]{1}}}};
        input.Reset();samples[0].Click=true;samples[1].Click=false;
        input.Read(onReview,samples,t+=20,VrWorkspacePhase.Working);
        input.Read(onReview,samples,t+=20,VrWorkspacePhase.Review);
        samples[1].Click=true;
        Check(input.Read(onReview,samples,t+=20,VrWorkspacePhase.Review)==null,
            "Carrying one button from a previous phase cannot complete a send chord");
        samples[0].Click=samples[1].Click=false;input.Read(onReview,samples,t+=20,VrWorkspacePhase.Review);
        samples[0].Click=samples[1].Click=true;
        Check(input.Read(onReview,samples,t+=20,VrWorkspacePhase.Review)=="confirm",
            "A new chord works after both buttons have been released");
        var legacy=VrWorkspaceRules.Defaults();
        legacy["record"]=new VrBinding{Key=0,Gesture=0};
        var link=ShortcutPlan.Propose(legacy,"main",legacy["record"],false);
        Check(VrWorkspaceRules.Ready(legacy)&&!VrWorkspaceRules.Linked(legacy,false)&&
            VrWorkspaceRules.Binding(legacy,"stop").Same(legacy["record"])&&!legacy.ContainsKey("stop"),
            "An older split profile can start, stop and redo on X without being rewritten");
        Check(link.Exchange!=null&&link.ExchangedBinding.Same(legacy["confirm"])&&link.Exchange["redo"].Key==4&&VrWorkspaceRules.Main.All(id=>link.Exchange[id].Key==0)&&
            VrWorkspaceRules.Linked(link.Exchange,false)&&legacy["confirm"].Key==4&&legacy["redo"].Key==0,
            "Linking X swaps redo with the old confirm gesture, even when recording was already X");
        var recorder=new ShortcutCapture();
        Func<int,int[],VrBinding> sample=(at,keys)=>{
            var buttons=new VrWorkspaceSample[12];foreach(int k in keys)buttons[k].Click=true;
            return recorder.Read(buttons,at);
        };
        var off=new int[0];
        Action start=()=>{recorder.Reset();sample(0,new[]{7});sample(65,off);sample(190,off);};
        start();sample(260,new[]{0});sample(325,off);
        Check(sample(410,new[]{0}).Gesture==0,"Capture ignores the pointing trigger that opened the editor and detects a fresh double press");
        start();sample(260,new[]{3});sample(310,off);
        Check(sample(605,off).Gesture==2,"A captured single press waits for its second edge");
        start();sample(260,new[]{4});Check(sample(760,off).Gesture==3,"Capture recognizes long hold");
        start();sample(260,new[]{4});sample(310,new[]{4,6});
        Check(sample(400,off).Keys.SequenceEqual(new[]{4,6}),"Manual and recorded chords share the same representation");
    }
    static void CheckVrWorkspace() {
        CheckKeyPlans();
        var bindings=VrWorkspaceRules.Defaults();
        Check(VrWorkspaceRules.Ready(bindings)&&bindings["record"].Key==bindings["confirm"].Key&&
            VrWorkspaceRules.Conflict(bindings,"confirm",bindings["confirm"])==null,
            "The default L3 double press is shared only by mutually exclusive record and confirm states");
        Check(VrWorkspaceRules.Conflict(bindings,"listen",new VrBinding{Key=5,Gesture=13,Partners=new[]{1}})=="cancel",
            "A combination that shares the cancel button is rejected");
        var input=new VrWorkspaceInput();
        var state=new VrWorkspaceSample[12];
        Func<VrWorkspacePhase,int,bool,string> read=(stage,t,held)=>{
            state[4].Click=held;
            return input.Read(bindings,state,t,stage);
        };
        read(VrWorkspacePhase.Idle,10,false);
        Check(read(VrWorkspacePhase.Idle,70,true)==null&&read(VrWorkspacePhase.Idle,115,false)==null&&
            read(VrWorkspacePhase.Idle,205,true)=="record","Two fresh stick edges in the idle state start a recording");
        Check(read(VrWorkspacePhase.Review,250,true)==null&&read(VrWorkspacePhase.Review,270,false)==null&&
            read(VrWorkspacePhase.Review,340,true)==null&&read(VrWorkspacePhase.Review,400,false)==null&&
            read(VrWorkspacePhase.Review,490,true)=="confirm","Transitioning to review requires a new double press before sending");
        state[5].Click=true;
        Check(input.Read(bindings,state,540,VrWorkspacePhase.Review)=="cancel","Pressing R3 cancels a pending reply");
        var shared=new Dictionary<string,VrBinding> {{"listen",new VrBinding{Key=0,Gesture=2}},{"full",new VrBinding{Key=0,Gesture=0}}};
        Check(VrWorkspaceRules.Conflict(shared,"listen",shared["listen"])==null&&
            VrWorkspaceRules.Conflict(shared,"listen",new VrBinding{Key=0,Gesture=1})=="full",
            "Single and double presses may share a key; immediate press still conflicts");
        input.Reset();
        Func<int,bool,string> press=(at,held)=>{state[0].Click=held;return input.Read(shared,state,at,VrWorkspacePhase.Idle);};
        press(0,false);press(10,true);press(65,false);
        Check(press(329,false)==null&&press(330,false)=="listen"&&press(350,false)==null,
            "A single press waits until the double-press window closes and fires once");
        press(400,true);press(470,false);
        Check(press(620,true)=="full"&&press(680,false)==null&&press(750,false)==null,
            "A double press suppresses the paired single press, even after release");
        var config=new Settings {VrBindings=bindings,VrScreenshotCountdown=1};
        var loaded=config.Clone();
        Check(!loaded.VrWorkspaceConfigured&&VrWorkspaceRules.Ready(loaded.VrBindings)&&
            VrWorkspaceRules.Countdown(loaded.VrScreenshotCountdown)==1&&!loaded.VrCaptureInView,
            "A one-second countdown and the shortcut assignments survive the settings round trip; view display defaults off");
        var locale=new InterfaceText("zh-Hans");
        var frame=new VrOverlayFrame {HasJapanese=true,ListenDisplay="双语",ListenCaption="听译"};
        var oldTheme=DesktopTheme.Current;
        string folder=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
        Action<Bitmap,string> render=(image,name)=>{
            if(String.IsNullOrWhiteSpace(folder))return;
            Directory.CreateDirectory(folder);
            image.Save(Path.Combine(folder,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        };
        try {
            DesktopTheme.Current=DesktopTheme.FromId("ivory");
            using(var panel=new VrPanel(()=>config,()=>locale,()=>frame,(s,b)=>{},()=>{},()=>{},i=>{},(i,t)=>{})) {
                panel.SaveWorkspace=change=>{change(config);return true;};
                bool voiceAvailable=false;
                var sentEntries=new List<Tuple<int,bool>>();
                var copiedEntries=new List<Tuple<int,HistoryCopyPart>>();
                panel.WorkspaceVoiceAvailable=entry=>voiceAvailable;
                panel.WorkspaceSend=(entry,voice)=>{sentEntries.Add(Tuple.Create(entry.Id,voice));return "";};
                panel.CopyHistoryPartClick=(entry,part)=>{
                    copiedEntries.Add(Tuple.Create(entry.Id,part));return Task.FromResult("");
                };
                panel.History=new VrHistory();
                render(panel.DrawFrame(frame),"首次配置");
                Check(panel.WorkspacePageOpen,"First use opens the native single-page overlay configuration");
                Point next=new Point(745,510);
                for(int i=0;i<7;i++) {
                    Check(panel.WorkspaceTestClick(next),"Overlay setup advances through page "+(i+1));
                    panel.DrawFrame(frame);
                }
                render(panel.DrawFrame(frame),"首次配置快捷键");
                Check(panel.WorkspaceTestClick(next)&&config.VrWorkspaceConfigured,
                    "Finishing the single-page overlay setup persists the completion flag");
                int reply=panel.History.AddResult("晚点见","またあとで",false,"zh-Hans","ja");
                panel.History.MarkSent(reply);
                Check(panel.History.Entries[0].Sent,"Only an actual submission marks a reply as sent");
                int draft=panel.History.AddResult("一起去看海吧","一緒に海を見に行こう",false,"zh-Hans","ja");
                Check(!panel.History.Entries[0].Sent&&draft!=reply,"An unsent draft is independently retained");
                AddWorkspaceHeard(panel.History,1,"晚上好","こんばんは");
                int first=panel.History.Entries[0].Id;
                AddWorkspaceHeard(panel.History,2,"好久不见","久しぶり");
                int second=panel.History.Entries[0].Id;
                panel.DrawFrame(frame);
                panel.WorkspaceTestSettle();
                render(panel.DrawFrame(frame),"腕上面板");
                panel.SelectRecordingMode=(enabled,code)=>{config.OriginalSpeech=enabled;config.SpeechLock=code;};
                Check(panel.WorkspaceTestClick(new Point(355,502)),"Microphone drawer opens separately");
                panel.DrawFrame(frame);
                var modes=panel.WorkspaceTestDrawer;
                Check(modes.Width>0&&panel.WorkspaceTestClick(new Point(modes.Left+30,modes.Top+111))&&config.OriginalSpeech,"Select original speech");
                render(panel.DrawFrame(frame),"record-mode");
                modes=panel.WorkspaceTestDrawer;
                Check(panel.WorkspaceTestClick(new Point(modes.Right-45,modes.Bottom-40))&&!String.IsNullOrEmpty(config.SpeechLock),"VR language lock selection");
                panel.DrawFrame(frame);
                Check(panel.WorkspaceTestFocus==second,"The native wrist view initially focuses the most recent message");
                Check(panel.WorkspaceTestClick(new Point(620,42)),"The VR toolbar opens the shared caption display drawer");
                panel.DrawFrame(frame);
                var drawer=panel.WorkspaceTestDrawer;
                Check(panel.WorkspaceTestClick(new Point(drawer.X+35,drawer.Y+69))&&config.ListenDisplay=="translation",
                    "The VR toolbar drawer applies the chosen caption display mode");
                config.ListenDisplay="both";
                panel.DrawFrame(frame);
                Check(panel.WorkspaceTestTool(new Point(804,135))==locale.Get("readAloud")&&
                    panel.WorkspaceTestTool(new Point(759,135))==null&&panel.WorkspaceTestTool(new Point(714,135))==null&&
                    panel.WorkspaceTestTool(new Point(804,174))==null&&panel.WorkspaceTestTool(new Point(759,174))==null&&
                    panel.WorkspaceTestTool(new Point(714,174))==null,
                    "The listening workspace keeps local playback and removes its copy and send controls");
                panel.WorkspaceTestSelect(first);
                AddWorkspaceHeard(panel.History,3,"回头见","またね");
                render(panel.DrawFrame(frame),"历史聚焦");
                Check(panel.WorkspaceTestFocus==first,"A new arrival does not steal the native focus from the selected history item");
                panel.WorkspaceTestIdle();
                panel.DrawFrame(frame);
                Check(panel.WorkspaceTestFocus==panel.History.Entries[0].Id,"The native focus returns to the latest entry after inactivity");
                Check(panel.WorkspaceTestClick(new Point(62,504)),"The native wrist toolbar opens settings");
                render(panel.DrawFrame(frame),"设置通用");
                Check(panel.WorkspaceTestClick(new Point(835,38))&&!panel.WorkspacePageOpen,
                    "The sidebar settings close control returns to the existing wrist view");
                panel.DrawFrame(frame);
                Check(panel.WorkspaceTestClick(new Point(777,38)),"The wrist toolbar opens the personal reply history");
                render(panel.DrawFrame(frame),"我的回复历史");
                Check(panel.HistoryTestClickCopy(new Point(782,133))&&panel.HistoryTestClickCopy(new Point(782,186))&&
                    panel.HistoryTestClickCopy(new Point(731,186))&&copiedEntries.SequenceEqual(new[]{
                        Tuple.Create(draft,HistoryCopyPart.Original),Tuple.Create(draft,HistoryCopyPart.Translation),
                        Tuple.Create(draft,HistoryCopyPart.TranslationRomaji)}),
                    "Reply history copies the selected original, translation and Japanese romanization");
                var sendText=new Point(782,239);
                var sendVoice=new Point(731,239);
                Check(panel.HistoryTestClickSend(sendText,sendText)&&sentEntries.SequenceEqual(new[]{Tuple.Create(draft,false)}),
                    "History text sending targets the visible personal reply, ignoring newer incoming speech");
                Check(!panel.HistoryTestClickSend(sendText,new Point(782,436))&&sentEntries.Count==1,
                    "A press on one reply cannot send the reply found under a different release point");
                Check(panel.HistoryTestClickSend(sendVoice,sendVoice)&&sentEntries.Count==1,
                    "A missing virtual cable blocks sending from reply history");
                voiceAvailable=true;
                Check(panel.HistoryTestClickSend(sendVoice,sendVoice)&&sentEntries.Last().Equals(Tuple.Create(draft,true)),
                    "History voice sending targets the same reply once a voice route is available");
                panel.OpenWorkspaceCalibration(false);
                int direction=-1;
                using(var ambiguity=new VrPanel(()=>config,()=>locale,()=>frame,(s,b)=>{},()=>{},()=>{},i=>direction=i,(i,t)=>{})) {
                    ambiguity.SaveWorkspace=change=>{change(config);return true;};
                    ambiguity.History=panel.History;
                    frame.CanChooseDirection=true;frame.TopLabel="简体中文";frame.BottomLabel="繁體中文";frame.Top="今晚一起玩吗？";
                    ambiguity.DrawFrame(frame);
                    Check(ambiguity.WorkspaceTestClick(new Point(700,500))&&direction==1,
                        "A Simplified/Traditional ambiguity resolves inside the current workspace");
                }
            }
        } finally {DesktopTheme.Current=oldTheme;}
    }
    static void AddWorkspaceHeard(VrHistory history,int number,string original,string translation,string from="zh-Hans",string to="ja") {
        history.UpdateListening(1,new ListenSession.Line(number,DateTime.Now,original,0,PairLanguage.Get(to),sourceLanguage:from));
        history.UpdateListening(1,new ListenSession.Line(number,DateTime.Now,original,0,PairLanguage.Get(to),translation,
            state:ListenSession.LineState.Translated,sourceLanguage:from));
    }
    static void CheckVrWorkspaceDrawers() {
        var config=new Settings {VrWorkspaceConfigured=true,MyLanguage="en",OtherLanguage="ja",DeviceId=3,DeviceName="Old microphone",VrPanelGazeFade=false};
        var ui=new InterfaceText("en");
        var frame=new VrOverlayFrame {ListenDisplay="Bilingual",HasJapanese=true};
        var microphones=Enumerable.Range(10,12).Select(i=>new InputDevice {Id=i,Name="Headset mic "+i}).ToList();
        int selectedSide=-1;
        PairLanguage chosen=null;
        using(var panel=new VrPanel(()=>config,()=>ui,()=>frame,(i,b)=>{},()=>{},()=>{},i=>{},(i,t)=>{})) {
            panel.SaveWorkspace=change=>{change(config);return true;};
            panel.WorkspaceLanguage=(side,language)=>{selectedSide=side;chosen=language;};
            panel.WorkspaceMicrophones=()=>microphones;
            panel.History=new VrHistory();
            Func<int,int,bool> click=(x,y)=>panel.WorkspaceTestClick(new Point(x,y));
            Action draw=()=>panel.DrawFrame(frame);
            draw();
            click(60,505);draw();
            Check(click(275,132),"The source-language field opens a drawer below its anchor");
            draw();
            Rectangle list=panel.WorkspaceTestDrawer;
            Check(list.Top>=157&&list.Left<300,"The source-language drawer stays attached to its own control");
            Check(!click(list.Left+32,list.Bottom-25)&&click(list.Right-32,list.Bottom-25),
                "Only the available next arrow works on the first page");
            draw();
            Check(click(list.Left+26,list.Bottom-25),"The left arrow returns to the preceding page");
            draw();
            Check(click(list.Left+22,list.Top+22)&&selectedSide==0&&chosen==PairLanguage.Get("zh-Hans"),
                "The VR primary language drawer starts with a fixed language, without Automatic");
            config.PairSwapped=true;config.MyLanguage="ja";config.OtherLanguage="zh-Hans";
            draw();click(275,132);draw();list=panel.WorkspaceTestDrawer;
            Check(click(list.Left+22,list.Top+22)&&selectedSide==1&&chosen==PairLanguage.Get("en"),
                "The VR primary selector still changes the logical primary language after a desktop swap");
            draw();click(730,132);draw();list=panel.WorkspaceTestDrawer;
            Check(click(list.Left+22,list.Top+22)&&selectedSide==0&&chosen==PairLanguage.Get("zh-Hans"),
                "The VR target selector still changes the logical target after a desktop swap");
            draw();
            click(730,132);draw();
            Check(click(834,36),"A click outside the second language drawer is consumed");
            draw();
            Check(panel.WorkspacePageOpen&&panel.WorkspaceTestDrawer.IsEmpty,
                "Dismissing the drawer does not also close the settings view");
            Check(click(748,197),"The saved microphone opens a drawer in General");
            draw();list=panel.WorkspaceTestDrawer;
            string folder=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
            if(!String.IsNullOrWhiteSpace(folder)) {
                Directory.CreateDirectory(folder);
                panel.DrawFrame(frame).Save(Path.Combine(folder,"麦克风抽屉.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            Check(list.Width>0&&click(list.Right-30,list.Bottom-25),"A long microphone list is paginated");
            draw();
            int pageStart=(list.Height-18-42)/43;
            Check(click(list.Left+22,list.Top+22)&&config.DeviceId==10+pageStart,
                "Selecting from a later microphone page changes the device");
            draw();click(748,197);draw();list=panel.WorkspaceTestDrawer;
            microphones.Clear();
            int saved=config.DeviceId;
            click(list.Left+22,list.Top+22);
            Check(config.DeviceId==saved,"Unplugging a microphone before selection preserves the previous setting");
            draw();click(748,197);draw();
            Check(!panel.WorkspaceTestDrawer.IsEmpty&&click(60,503),"An empty device drawer remains dismissible");
            draw();
            Check(click(83,157),"The listening settings can reopen after an empty drawer");
            draw();
            Check(click(764,218)&&config.VrConversationHud==false,"The cinematic subtitles switch still updates the shared setting");
            draw();
            Check(click(750,164),"Recognition language opens against its own setting row");
            draw();list=panel.WorkspaceTestDrawer;
            Check(click(list.Left+25,list.Top+65)&&config.ListenSourceLanguage!="",
                "Picking a recognition language updates the preferences");
            draw();
            Check(click(764,218)&&config.VrConversationHud,"Re-enabling subtitles restores the display controls");
            draw();
            Check(click(780,275)&&config.VrCaptionHold==8&&config.ListenDisplay=="both","Hold adjusts here without duplicating the wrist display choice");
            draw();
            Check(click(81,208),"The screenshot options tab remains reachable");
            draw();
            Check(click(640,164)&&config.VrScreenshotCountdown==1,"The one-second segment saves in one click");
            draw();
            Check(click(765,220)&&config.VrCaptureInView,"The screenshot view toggle applies without creating a drawer");
            draw();Check(!click(700,342)&&!click(700,401),"No shortcut detours in screenshot options");
            draw();
            Check(!config.VrPanelGazeFade&&click(83,318),"The appearance page opens with the saved toggle state");
            draw();
            Check(click(768,221)&&config.VrPanelGazeFade,"The appearance switch works after switching pages");
            draw();
            Check(click(686,165)&&config.VrPanelScale==105,"The wrist panel size retains its five percent step");
            draw();Check(click(830,165)&&config.VrPanelScale==100,"The reset button changes only scale");
            draw();Check(click(614,165)&&config.VrPanelScale==150,"Tapping the size rail commits the selected value");
            draw();Check(click(83,261),"The shared VR shortcut list opens");
            draw();Check(click(566,156)&&panel.LearningKeys&&!panel.WorkspaceKeysReady,"The main key starts capture and inhibits live actions");
            draw();Check(click(767,118)&&!panel.LearningKeys,"Manual mode ends capture");
            draw();Check(click(764,164),"Controller picker opens at the binding");
            draw();list=panel.WorkspaceTestDrawer;
            Check(click(list.Left+23,list.Top+26),"Choose X");
            draw();Check(click(760,505)&&panel.GetWorkspaceBinding("confirm").Key==0&&panel.GetWorkspaceBinding("redo").Key==4,
                "One explicit exchange commits the grouped assignment and its displaced shortcut");
            draw();Check(click(520,104),"Open advanced bindings");draw();
            Check(click(781,161)&&!panel.ReplyKeysLinked,"The wrist can split the primary key without losing its assignments");
            draw();Check(click(788,104),"Reset confirmation opens");draw();Check(click(238,209)&&!panel.ReplyKeysLinked,"Cancelling reset preserves the current bindings");
            var all=panel.KeyActions(false);
            Check(all.Distinct().Count()==VrWorkspaceRules.Actions.Length&&VrWorkspaceRules.Actions.All(k=>all.Contains(k))&&
                Array.IndexOf(all,"mode")==Array.IndexOf(all,"listen")+1,"Advanced shortcut groups expose each action once");
            config.VrBindings=VrWorkspaceRules.Defaults();config.VrBindings["record"]=new VrBinding {Key=0,Gesture=0};
            config.VrSeparateReplyKeys=false;
            draw();Check(click(781,161)&&!panel.ReplyKeysLinked&&config.VrBindings["confirm"].Key==4,
                "Opening the link editor leaves a split legacy profile intact");
            draw();Check(click(760,505)&&panel.ReplyKeysLinked&&config.VrBindings["redo"].Key==4&&config.VrBindings["confirm"].Key==0,
                "The wrist offers and commits the phase-specific exchange for an older X / L3 / X profile");
            Check(panel.ExtraReplyAction(new VrOverlayFrame{ReplyRecording=true})=="stop"&&
                panel.ExtraReplyAction(new VrOverlayFrame{ReplyRecording=true,ReplyRevising=true})=="revise"&&
                panel.ExtraReplyAction(new VrOverlayFrame{ReplyFailed=true,ReplyRestart=true})=="confirm"&&
                panel.ExtraReplyAction(new VrOverlayFrame{ReplyFailed=true})=="redo"&&
                panel.ExtraReplyAction(new VrOverlayFrame{ReplyTicket=5})==""&&
                panel.ExtraReplyAction(new VrOverlayFrame())=="",
                "Recording, editing and rerecording show the active action without adding a send cue while processing");
            config.VrSeparateReplyKeys=true;
            Check(panel.ExtraReplyAction(new VrOverlayFrame{ReplyFailed=true,ReplyRestart=true})=="redo",
                "An independent confirmation key is not advertised as the rerecord key");
            config.VrSeparateReplyKeys=false;
            draw();Check(click(563,217)&&panel.LearningKeys&&panel.WristEditing,"Start entering a shortcut before losing the headset");
            panel.Stop();
            Check(!panel.LearningKeys&&!panel.WristEditing&&panel.WorkspaceKeysReady&&panel.ReplyKeysLinked&&config.VrBindings["confirm"].Key==0,
                "Disconnect releases the desktop editor and drops incomplete input without changing saved keys");
            var testDraft=new VrCaptionProfile {Horizontal=-14,Opacity=50};
            typeof(VrPanel).GetField("workspaceCaptionDraft",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(panel,testDraft);
            draw();Check(click(557,158)&&testDraft.Horizontal==0,"The middle of the horizontal calibration rail is zero");
            draw();Check(click(641,158)&&testDraft.Horizontal==25,"The full horizontal limit is reachable");
            draw();Check(click(808,375)&&testDraft.Opacity==100&&testDraft.Horizontal==25,"Calibration resets only its own row");
            draw();Check(click(91,502)&&(config.VrCaptionPosition==null||config.VrCaptionPosition.Horizontal!=25),"Dismissed calibration never edits the saved profile");
        }
        var symmetric=new VrCaptureGeometry(VrTransform.At(0,0,0),-1,1,-.8f,1);
        var profile=new VrCaptionProfile();
        int low,high;
        profile.VerticalLimits(symmetric,symmetric,out low,out high);
        Check(low<=-70&&high>=55,"A headset with wide optics can lower the whole subtitle group far beyond the old 20 cm limit");
        var limited=new VrCaptureGeometry(VrTransform.At(0,0,0),-1,1,-.8f,.62f);
        profile.VerticalLimits(limited,limited,out low,out high);
        profile.Vertical=low;
        var lower=profile.Pose(VrCaptionProfile.LowerLane);
        float halfHeight=VrCaptionProfile.PanelWidth*VrCaptionProfile.LowerHeight/(2*VrCaptionProfile.TextureWidth);
        Check(low<-20&&limited.Visible(lower,-VrCaptionProfile.PanelWidth/2,-halfHeight,true)&&
            limited.Visible(lower,VrCaptionProfile.PanelWidth/2,-halfHeight,true),
            "The lower text stays visible on a headset with a tighter lower edge");
    }
    static void CheckVrCaptionFacing() {
        var leftEye=new VrCaptureGeometry(VrTransform.At(-.032f,0,0),-1.05f,.91f,-.82f,.73f);
        var rightEye=new VrCaptureGeometry(VrTransform.At(.032f,0,0),-.91f,1.05f,-.82f,.73f);
        foreach(int horizontal in new[]{-25,0,25})
            foreach(int scale in new[]{65,100,135}) {
                var profile=new VrCaptionProfile {Horizontal=horizontal,Scale=scale};
                int low,high;
                profile.VerticalLimits(leftEye,rightEye,out low,out high);
                foreach(int vertical in new[]{low,0,high}) {
                    profile.Vertical=vertical;
                    foreach(bool upper in new[]{false,true}) {
                        var pose=profile.Pose(upper?VrCaptionProfile.UpperLane:VrCaptionProfile.LowerLane);
                        float distance=(float)Math.Sqrt(pose.X*pose.X+pose.Y*pose.Y+pose.Z*pose.Z);
                        float alignment=-(pose.X*pose.XZ+pose.Y*pose.YZ+pose.Z*pose.ZZ)/distance;
                        Check(pose.IsValid()&&alignment>.9999f&&pose.YX==0&&pose.YY>0,
                            "Both repositioned captions face the headset with level text");
                        float halfWidth=VrCaptionProfile.PanelWidth*profile.SizeMultiplier/2;
                        float halfHeight=halfWidth*(upper?VrCaptionProfile.UpperHeight:VrCaptionProfile.LowerHeight)/VrCaptionProfile.TextureWidth;
                        Check(new[]{-halfWidth,halfWidth}.All(x=>new[]{-halfHeight,halfHeight}.All(y=>
                            leftEye.Visible(pose,x,y,true)&&rightEye.Visible(pose,x,y,true))),
                            "The facing caption's real corners remain in both eyes at the calibration limit");
                    }
                }
            }
    }
    static void CheckHandsFreeTurns() {
        var reference=new ListeningReference();
        var silence=new byte[4800];
        var playback=new float[2400];
        var mic=new float[2400];
        var noise=new Random(28);
        for(int i=0;i<playback.Length;i++) {
            playback[i]=(float)(.12*Math.Sin(i*.151)+.09*Math.Sin(i*.047)+.05*(noise.NextDouble()-.5));
            mic[i]=(float)(.17*Math.Sin(i*.101)+.1*Math.Sin(i*.025)+.07*(noise.NextDouble()-.5));
        }
        Func<float[],byte[]> pcm=samples=>{
            var data=new byte[4800];
            for(int i=0;i<samples.Length;i++) {
                var value=(short)Math.Round(samples[i]*32767);
                data[i*2]=(byte)value;data[i*2+1]=(byte)(value>>8);
            }
            return data;
        };
        var echo=pcm(playback);var spoken=pcm(mic);
        reference.Observe(playback,playback.Length,24000);
        var turn=new HandsFreeTurn(reference);
        int stopped=0;
        turn.Completed=()=>{stopped++;};
        turn.Observe(echo);turn.Observe(echo);
        Check(!turn.HasSpeech&&turn.Wave().Length==44,"Incoming playback alone does not open a hands-free reply");
        var overlaid=pcm(playback.Zip(mic,(a,b)=>a+b).ToArray());
        turn.Observe(overlaid);turn.Observe(overlaid);
        Check(turn.HasSpeech,"A real mic signal over the remote audio is retained");
        for(int i=0;i<6;i++)turn.Observe(silence);
        Check(stopped==0&&!turn.Complete,"Six silent blocks do not cut off the end of an utterance");
        turn.Observe(silence);
        var wave=turn.Wave();
        turn.Observe(spoken);
        Check(stopped==1,"The audio thread signals completion exactly once, including late PCM callbacks");
        Check(turn.Complete&&wave.SequenceEqual(turn.Wave()),"Samples after the pause cannot extend or reopen a submitted turn");
        reference.Reset();
        var next=new HandsFreeTurn(reference);
        next.Observe(silence);next.Observe(spoken);next.Observe(spoken);
        var second=next.Wave();
        Check(second.Skip(44+4800).SequenceEqual(spoken.Concat(spoken)),
            "The next request contains only its own microphone PCM, regardless of earlier speech");
        var settings=new Settings {VrCaptionPosition=new VrCaptionProfile{Horizontal=13,Vertical=-8,Scale=85,Opacity=55,Completed=true}};
        var saved=settings.Clone().VrCaptionPosition;
        var upper=saved.Pose(-.146f);var lower=saved.Pose(-.301f);
        Check(saved.Completed&&saved.OpacityMultiplier==.55f&&Math.Abs((upper.Y-lower.Y)-.155f*.85f)<.0001f,
            "Subtitle setup saves group adjustments and scales the distance between the two rows");
    }
    static void CheckReplyRecovery() {
        var sent=new VrReplyDraft(1,true,"text");
        sent.FeedbackFor(VrReplyStage.Finished,"done",100);
        Check(!sent.SentAutomatically,"A duplicate suppressed by the chatbox is not a new successful submission");
        sent.TextSubmitted=true;
        Check(sent.SentAutomatically&&sent.Expires==2200&&!sent.CanSubmit(-1,101),
            "A successful text turn can rearm independently of its receipt without reusing a send ticket");
        var voice=new VrReplyDraft(2,true,"both"){TextSubmitted=true};
        voice.Stage=VrReplyStage.Sending;voice.VoiceStarted=true;
        Check(!voice.SentAutomatically,"The next hands-free capture stays blocked during speech playback");
        voice.FeedbackFor(VrReplyStage.Finished,"done",200);
        Check(voice.SentAutomatically,"A finished automatic voice reply releases the draft gate");
        var changed=new VrReplyDraft(3,true,"both");
        changed.DisablePendingVoice();
        Check(!changed.SendsVoice&&changed.SendsText,"Switching off speech in flight retains the pending text only");
        var draft=new VrReplyDraft(3,true,"both");
        draft.FeedbackFor(VrReplyStage.Failed,"recognition",100);
        Check(!draft.Recoverable,"Empty recognition cannot be retranslated");
        draft.Side=0;draft.Original="hello";
        Check(draft.Recoverable&&!draft.CanSubmit(-1,200),"A preserved transcript can only be retried, never submitted directly");
        draft.Translation="你好";
        Check(draft.Recoverable,"A failed submission retains a reviewable translation");
        draft.TextSubmitted=true;
        Check(draft.Recoverable,"Voice can be recovered before playback without another chatbox send");
        draft.VoiceStarted=true;
        Check(!draft.Recoverable,"Partially played audio cannot be replayed by the retry gesture");
        var input=new VrWorkspaceInput();
        var map=VrWorkspaceRules.Defaults();
        var samples=new VrWorkspaceSample[12];
        Func<int,bool,VrWorkspacePhase,string> press=(t,down,phase)=>{
            samples[4].Click=down;
            return input.Read(map,samples,t,phase);
        };
        var failed=VrWorkspacePhase.Failed;
        press(0,false,failed);press(100,true,failed);press(150,false,failed);
        Check(press(200,true,failed)=="confirm","The existing confirmation gesture can recover a failed reply");
        var review=VrWorkspacePhase.Review;
        Check(press(201,true,review)==null&&press(270,false,review)==null&&press(350,true,review)==null,
            "Held or trailing retry presses cannot send the recovered draft");
        Check(press(410,false,review)==null&&press(460,true,review)=="confirm","A fresh confirmation is required after recovery");
    }
    static void CheckReplyGuidance() {
        var profile=new Settings();
        var auto=new VrReplyDraft(1,true,"text"){TextSubmitted=true};
        Check(!auto.LearnConfirmation(profile)&&profile.VrGuidedReplies==0,"Hands-free sends do not teach confirmation");
        for(int i=0;i<3;i++) {
            var draft=new VrReplyDraft(i,false,"text");
            draft.Ready(i,100);
            Check(draft.ShowGuide(profile.VrGuidedReplies)&&!draft.LearnConfirmation(profile),"An unsent draft shows help without advancing");
            draft.TextSubmitted=true;
            Check(draft.LearnConfirmation(profile)&&!draft.LearnConfirmation(profile)&&profile.VrGuidedReplies==i+1,"One lesson per manual submission");
        }
        var next=new VrReplyDraft(4,false,"text");
        next.Ready(4,120);
        Check(!next.ShowGuide(profile.Clone().VrGuidedReplies),"Learned replies keep only the send cue across a settings round trip");
        next.FeedbackFor(VrReplyStage.Failed,"error",130);
        Check(next.ShowGuide(3),"Failure restores the correction cues");
        next.FeedbackFor(VrReplyStage.Finished,"ok",140);
        Check(!next.ShowGuide(0),"Completed replies have no gesture hints");
    }
    static void CheckVrWorkspaceCaptions() {
#if VR_LAYOUT_TEST
        int checkedLines=0,clippedLines=0;
        string primary=String.Concat(Enumerable.Repeat("明日も一緒に夜景を見に行こう。",12)).Substring(0,144);
        string detail=String.Concat(Enumerable.Repeat("明天也一起去看夜景吧。",16)).Substring(0,144);
        VrText.CaptionTest=(label,area,fit)=>{checkedLines++;if(!fit)clippedLines++;};
        try {
            using(var replyImage=VrConversationLayer.Draw(VrCaptionProfile.UpperHeight,"我的回复 · 待确认",primary,detail,"缩短",true,"L3 ×2","发送"))
            using(var incomingImage=VrConversationLayer.Draw(VrCaptionProfile.LowerHeight,"说话人 2",detail,primary,"",false,"",""))
                Check(checkedLines>=4&&clippedLines==0,"Both caption lanes fit a long bilingual pair while reply controls remain visible");
        } finally {VrText.CaptionTest=null;}
#endif
        var problems=new List<string>();
        const BindingFlags privateFields=BindingFlags.Instance|BindingFlags.NonPublic;
        Action<VrPanel,string,object> set=(panel,name,value)=>typeof(VrPanel).GetField(name,privateFields).SetValue(panel,value);
        foreach(string code in InterfaceText.Supported) {
            var locale=new InterfaceText(code);
            var config=new Settings {MyLanguage="pt-BR",OtherLanguage="zh-Hant",DeviceName="Microphone (Virtual Desktop Audio)",
                VrBindings=VrWorkspaceRules.Defaults()};
            config.VrBindings["conversation"]=new VrBinding {Key=0,Gesture=13,Partners=new[]{1,2,3,4,5,6,7,8,9}};
            var frame=new VrOverlayFrame {HasJapanese=true,ListenDisplay=locale.Get("editorTranslation"),
                ListenCaption=locale.Get("listenStop"),Status=locale.Get("configureProvider")};
            using(var panel=new VrPanel(()=>config,()=>locale,()=>frame,(i,b)=>{},()=>{},()=>{},i=>{},(i,t)=>{})) {
                panel.SaveWorkspace=change=>{change(config);return true;};
                panel.History=new VrHistory();
                string view="";
                var screen=new Rectangle(0,0,VrPanel.Width,VrPanel.Height);
                VrText.CaptionTest=(text,area,complete)=>{
                    if(!complete)problems.Add(code+"/"+view+" "+area+" «"+text+"»");
                    if(!screen.Contains(area))problems.Add(code+"/"+view+" outside panel "+area+" «"+text+"»");
                };
                try {
                    for(int step=0;step<8;step++){
                        view="setup-"+step;set(panel,"workspaceStep",step);panel.DrawFrame(frame);
                    }
                    config.VrWorkspaceConfigured=true;
                    set(panel,"workspaceSettings",true);
                    for(int tab=0;tab<5;tab++){
                        view="settings-"+tab;set(panel,"workspaceTab",tab);panel.DrawFrame(frame);
                    }
                    set(panel,"workspaceTab",3);
                    string dir=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
                    Action<string> keyView=name=>{
                        view=name;
                        var image=panel.DrawFrame(frame);
                        if(code=="zh-Hans"&&!String.IsNullOrWhiteSpace(dir))
                            image.Save(Path.Combine(dir,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    };
                    keyView("wrist-stress");
                    config.VrBindings.Remove("conversation");
                    keyView("wrist-keys");
                    set(panel,"keyAdvanced",true);
                    set(panel,"keyOffset",5);keyView("wrist-advanced");
                    set(panel,"keyOffset",10);keyView("wrist-more");
                    set(panel,"workspaceEditAction","main");set(panel,"workspaceBinding",new VrBinding{Key=0,Gesture=0});
                    set(panel,"keyListen",true);keyView("wrist-learn");
                    set(panel,"keyListen",false);set(panel,"keyManual",true);
                    config.VrBindings["record"]=new VrBinding {Key=0,Gesture=0};
                    keyView("wrist-exchange");config.VrBindings=VrWorkspaceRules.Defaults();
                    set(panel,"workspaceEditAction","region");
                    set(panel,"workspaceBinding",new VrBinding{Key=6,Gesture=7,Threshold=65});keyView("wrist-strength");
                    set(panel,"workspaceBinding",new VrBinding{Key=0,Gesture=13,Partners=new[]{6,7,8,9}});keyView("wrist-chord");
                    set(panel,"workspaceEditAction",null);set(panel,"workspaceBinding",null);
                    set(panel,"keyResetPrompt",true);keyView("wrist-reset");set(panel,"keyResetPrompt",false);
                    set(panel,"workspaceSettings",false);
                    view="main";panel.DrawFrame(frame);
                    config.OriginalSpeech=true;
                    set(panel,"recordDrawer",true);view="record-mode";panel.DrawFrame(frame);
                    set(panel,"recordDrawer",false);config.OriginalSpeech=false;
                    frame.Listening=true;view="listening";panel.DrawFrame(frame);
                    frame.Listening=false;
                    config.VrGuidedReplies=3;
                    Check(panel.StoreWorkspaceBinding("redo",new VrBinding{Key=1,Gesture=0})==""&&config.VrGuidedReplies==0&&
                        panel.ReplyHelp().Contains("Y ×2"),"New bindings restore guided replies in "+code);
                    view="reply cues";screen=new Rectangle(0,0,VrCaptionProfile.TextureWidth,VrCaptionProfile.UpperHeight);
                    using(var guide=VrConversationLayer.Draw(181,locale.Get("vrMyReply")+" · "+locale.Get("replyAwaiting")+" / "+locale.Get("vrReplyOutput_both"),
                        "うん、屋上で会おう","好呀，我们在屋顶见吧",panel.ReplyHelp(),true,panel.CaptionBinding("confirm"),locale.Get("chatboxSendShort"))) {}
                    config.VrBindings["redo"]=new VrBinding {Key=6,Gesture=3};
                    config.VrBindings["cancel"]=new VrBinding {Key=7,Gesture=3};
                    using(var guide=VrConversationLayer.Draw(181,locale.Get("vrMyReply"),"Hello","你好",panel.ReplyHelp(),true,
                        panel.CaptionBinding("confirm"),locale.Get("chatboxSendShort"))) {}
                    using(var step=VrConversationLayer.Draw(181,locale.Get("vrMyReply"),locale.Get("hubRecording"),"","",true,
                        panel.CaptionBinding("stop"),locale.Get("recordStopShort"))) {}
                    using(var step=VrConversationLayer.Draw(181,locale.Get("vrMyReply"),locale.Get("recordingTooShort"),"",
                        panel.CaptionBinding("cancel")+"  "+locale.Get("cancel"),true,panel.CaptionBinding("redo"),locale.Get("replySpeakAgain"))) {}
                    foreach(var action in new[]{"vrRestoreDraft","vrReplyRetry","vrReplyShorten"})
                        using(var card=VrConversationLayer.Draw(181,locale.Get("vrMyReply"),"Try again","Hello",panel.ReplyHelp(),true,
                            panel.CaptionBinding("confirm"),locale.Get(action))) {}
                    screen=new Rectangle(0,0,VrPanel.Width,VrPanel.Height);
                    set(panel,"copyDrawer",true);
                    view="copy options";panel.DrawFrame(frame);
                    set(panel,"copyDrawer",false);set(panel,"conversationDrawer",true);
                    view="conversation options";panel.DrawFrame(frame);
                    frame.HasJapanese=false;
                    view="no Japanese";panel.DrawFrame(frame);
                    typeof(VrPanel).GetField("workspaceCaptionDraft",privateFields).SetValue(panel,new VrCaptionProfile());
                    view="subtitle calibration";panel.DrawFrame(frame);
                    if(code=="zh-Hans") {
                        string artifacts=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
                        if(!String.IsNullOrWhiteSpace(artifacts))
                            panel.DrawFrame(frame).Save(Path.Combine(artifacts,"字幕校准面板.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                } finally {VrText.CaptionTest=null;}
            }
        }
        Check(problems.Count==0,problems.Count==0?"Ten locales render all VR workspace pages without truncating control labels":
            "VR workspace caption overflow: "+String.Join(" | ",problems.Take(35)));
    }
    static void CheckVrWorkspaceLongText() {
        var locale=new InterfaceText("zh-Hans");
        string exactDevice=String.Join(" ",Enumerable.Repeat("Microphone / Périphérique audio виртуальный вход マイク",24))+" NATIVE DEVICE END";
        string original=String.Join("\r\n",Enumerable.Range(1,65).Select(line=>"第 "+line+" 行　花火を見ながら話しているテスト 🌸"))+"\r\n原文末尾";
        string translation=String.Join("\r\n",Enumerable.Range(1,65).Select(line=>
            line+" · Übersetzung mit Umlauten, accents et espaces : "+new string('W',86)))+"\r\nTRANSLATION END";
        var config=new Settings {DeviceName=exactDevice};
        var frame=new VrOverlayFrame {HasJapanese=true,ListenDisplay="双语"};
        using(var panel=new VrPanel(()=>config,()=>locale,()=>frame,(i,b)=>{},()=>{},()=>{},i=>{},(i,t)=>{})) {
            panel.SaveWorkspace=change=>{change(config);return true;};
            panel.History=new VrHistory();
            panel.DrawFrame(frame);
            Check(panel.WorkspaceTestClick(new Point(808,121))&&panel.WorkspaceTestDetail==exactDevice,
                "An oversized microphone name opens in full rather than losing its suffix");
            panel.DrawFrame(frame);
            panel.WorkspaceTestScrollToEnd();
            Check(panel.WorkspaceTestScroll>0,"A long device name is scrollable in the native details viewer");
            Check(panel.WorkspaceTestClick(new Point(835,38)),"Closing full-name view returns to microphone setup");
            config.VrWorkspaceConfigured=true;
            AddWorkspaceHeard(panel.History,1,original,translation,"ja","de");
            panel.DrawFrame(frame);
            panel.WorkspaceTestSettle();
            panel.DrawFrame(frame);
            Check(panel.WorkspaceTestClick(new Point(715,195))&&panel.WorkspaceTestDetail.Contains(translation)&&
                panel.WorkspaceTestDetail.EndsWith(original,StringComparison.Ordinal),
                "Long mixed-script replies can open as exact original and translation, preserving all lines");
            panel.DrawFrame(frame);
            panel.WorkspaceTestScrollToEnd();
            Check(panel.WorkspaceTestScroll>1100,"The native full-message viewer scrolls far past the original card height");
            string folder=Environment.GetEnvironmentVariable("VRC_WORKSPACE_RENDERS");
            if(!String.IsNullOrWhiteSpace(folder)) {
                Directory.CreateDirectory(folder);
                panel.DrawFrame(frame).Save(Path.Combine(folder,"长文本滚动到底.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
    static async Task CheckReplyConditions() {
        var ui=new InterfaceText("zh-Hans");
        var zh=PairLanguage.Get("zh-Hans");
        var ja=PairLanguage.Get("ja");
        var en=PairLanguage.Get("en");
        var settings=new Settings {
            Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local",""),
            TranslationConditions="legacy → 旧名"
        };
        var initial=PairCondition.Effective(settings);
        Check(initial.Length==6&&initial.Take(5).All(x=>x.DefaultKey!=null&&x.MatchesScope(""))&&initial.Last().TargetLanguage=="ja",
            "Five general defaults coexist with a legacy Japanese rule");
        foreach(var locale in InterfaceText.Supported){
            var labels=initial.Take(5).Select(x=>x.Display(new InterfaceText(locale))).ToArray();
            Check(labels.Distinct().Count()==5&&labels.All(x=>x.Length>0&&x.Length<=PairCondition.TextLimit),
                "All defaults have editable localized descriptions in "+locale);
        }
        var fresh=PairCondition.Effective(new Settings());
        Check(fresh.Length==5&&PairCondition.FixedMappings(fresh,ja).Count==0&&
            !new GlossaryRequest(new GlossaryCategory[0],new[]{"VRChat"},zh,ja,false,conditions:fresh).HasMatches,
            "Style defaults never become glossary substitutions");
        var personalized=settings.Clone();
        var edit=initial.Skip(1).Concat(new[]{new PairCondition{Text="Prefer a formal register"}}).ToArray();
        PairCondition.Store(personalized,edit);
        var restored=PairCondition.Effective(personalized.Clone());
        Check(restored.Length==6&&restored.All(x=>x.DefaultKey!="conditionD01")&&personalized.PairConditions.Length==2&&
            restored.Last().Text=="Prefer a formal register","Editing one default disables its original without duplicating the other defaults");
        PairCondition.Store(personalized,new PairCondition[0]);
        Check(PairCondition.Effective(personalized.Clone()).Length==0&&!PairCondition.Instructions(PairCondition.Effective(personalized),ja).Contains("Style defaults"),
            "Deleting all defaults survives restart and does not revive legacy rules");
        var punctuation=new[]{new PairCondition{Text="不要加句号",TargetLanguage="ja"},new PairCondition{Text="保留句号"}};
        Check(PairCondition.ApplyEndings(punctuation,ja,new[]{"了解。"})[0]=="了解"&&PairCondition.ApplyEndings(punctuation,en,new[]{"Ready."})[0]=="Ready.",
            "Language punctuation overrides personal global punctuation regardless of insertion order");
        Check(PairCondition.Read(settings).Single().TargetLanguage=="ja","Earlier Japanese rules retain their language scope");
        settings.PairConditions=new PairCondition[0];
        Check(PairCondition.Read(Json.Read<Settings>(Json.Write(settings))).Length==0,
            "Deleting every rule does not revive the older settings after restart");
        settings.PairConditions=new[] {
            new PairCondition{Text="relaxed feminine phrasing"},
            new PairCondition{Text="momoi → 桃井",TargetLanguage="ja"},
            new PairCondition{Text="English exception",TargetLanguage="en"}
        };
        Check(settings.PairConditions.Where(rule=>rule.MatchesScope("")).Single().Text=="relaxed feminine phrasing"&&
            settings.PairConditions.Where(rule=>rule.MatchesScope("ja")).Single().Text=="momoi → 桃井"&&
            settings.PairConditions.Where(rule=>rule.MatchesScope("en")).Single().Text=="English exception"&&
            !settings.PairConditions.Any(rule=>rule.MatchesScope("zh-Hans")),
            "The visible rule scope only matches its exact output language, or the global tab");
        var handler=new PairHandler {Result=new[]{"kiki今夜遊びに行かない？"}};
        using(var api=new Api(handler)) {
            await api.TranslatePair(settings,"kiki今天晚上要不要出去玩？",zh,ja,ui,CancellationToken.None);
            Check(initial.Take(5).All(d=>handler.Rules.Split(new[]{d.Text},StringSplitOptions.None).Length==2)&&
                handler.Rules.Contains("User preferences override all style defaults")&&handler.Rules.IndexOf("Style defaults")<handler.Rules.IndexOf("relaxed feminine phrasing"),
                "The real request carries each style default once before personal preferences");
            Check(handler.Rules.Contains("relaxed feminine phrasing")&&handler.Rules.Contains("momoi → 桃井")&&
                !handler.Rules.Contains("English exception"),"Known Japanese output includes global and Japanese rules only");
            await api.TranslatePair(settings,"kiki今天晚上要不要出去玩？",zh,en,ui,CancellationToken.None);
            Check(handler.Rules.Contains("relaxed feminine phrasing")&&!handler.Rules.Contains("momoi → 桃井")&&
                handler.Rules.Contains("English exception"),"Target rule matching is independent of the source language");
            handler.SourceLanguage="ja";
            await api.TranslateVoicePair(settings,"kiki今夜遊びに行かない？",ja,en,ui,CancellationToken.None);
            Check(handler.Rules.Contains("\"ja\":[\"momoi → 桃井\"]")&&
                handler.Rules.Contains("\"en\":[\"English exception\"]")&&handler.Rules.Contains("matching the final target language"),
                "Automatic routing supplies target-keyed rules for either direction in one request");
            handler.SourceLanguage=null;
            await api.TranslateIncoming(settings,"مرحبا",en,ui,CancellationToken.None);
            Check(handler.Rules.Contains("Style defaults")&&handler.Rules.Contains("English exception")&&!handler.Rules.Contains("momoi → 桃井"),
                "Listening uses its independent target when choosing conditions");
            handler.Result=new[]{"楽しむことが一番大切です。","始めましょうか？"};
            int before=handler.Calls;
            string revised=await api.RevisePair(settings," 开心最重要。\r\n\r\n要开始吗？",
                " 楽しむことが一番大事だよ。\r\n\r\n始める？","更礼貌一点",ja,ui,CancellationToken.None);
            var supplied=handler.ObjectInput;
            Check(revised==" 楽しむことが一番大切です\r\n\r\n始めましょうか？"&&handler.Calls==before+1&&
                Json.Str(supplied,"change_request")=="更礼貌一点"&&
                (string)((System.Collections.IList)supplied["source_lines"])[1]=="要开始吗？"&&
                (string)((System.Collections.IList)supplied["current_lines"])[1]=="始める？"&&
                handler.Rules.Contains("momoi → 桃井"),
                "A one-time revision sends original, current text and instruction separately and preserves hard line breaks");
            handler.Result=new[]{"始めましょうか？"};
            await Reject(()=>api.RevisePair(settings,"开心最重要。\r\n要开始吗？","楽しむことが一番大事。\r\n始める？",
                "更礼貌一点",ja,ui,CancellationToken.None),"Revisions may not drop a line");
            await api.TranslatePair(settings,"你好",zh,ja,ui,CancellationToken.None);
            Check(handler.ObjectInput==null&&handler.Source.SequenceEqual(new[]{"你好"})&&!handler.Rules.Contains("更礼貌一点"),
                "A one-time revision never becomes a future translation condition");
            settings.PairConditions=new[]{new PairCondition{Text="日语里 kiki后面不要加日语的逗号",TargetLanguage="ja"}};
            handler.Result=new[]{"kiki、 今夜遊びに行かない？","kiki2、今夜遊びに行かない？","ねえ、kiki、今夜遊びに行かない？"};
            const string address="kiki今天晚上要不要出去玩？\r\nkiki2今天晚上要不要出去玩？\r\n欸，kiki，今天晚上要不要出去玩？";
            var checkedAddress=await api.TranslatePair(settings,address,zh,ja,ui,CancellationToken.None);
            Check(checkedAddress=="kiki今夜遊びに行かない？\r\nkiki2、今夜遊びに行かない？\r\nねえ、kiki、今夜遊びに行かない？",
                "An explicit no-comma rule corrects only the matching leading handle in Japanese output");
            var unscoped=await api.TranslatePair(settings,address,zh,en,ui,CancellationToken.None);
            Check(unscoped.StartsWith("kiki、 ",StringComparison.Ordinal),
                "The Japanese punctuation rule never changes another target language's output");
            settings.PairConditions[0].Text="kiki 后面不要用「、」";
            const string sourceLine="kiki今天晚上要不要出去玩？";
            const string expected="kiki今夜遊びに行かない？";
            handler.Result=new[]{"kiki、 今夜遊びに行かない？"};
            Check(await api.TranslateIncoming(settings,sourceLine,ja,ui,CancellationToken.None)==expected&&
                await api.TranslateScreenTo(settings,sourceLine,ja,ui,CancellationToken.None)==expected&&
                await api.RevisePair(settings,sourceLine,expected,"随意一点",ja,ui,CancellationToken.None)==expected,
                "A supported punctuation rule is verified for listening, desktop screenshots and revised replies");
            var originalBlock=sourceLine+"\n第二行";
            handler.Result=new[]{"kiki、\n二行目"};
            var capture=new VrCaptureInput(new byte[0],new PointF(.5f,.5f));
            var blocks=new[]{new ScreenOcrBlock(originalBlock,new[]{100,100,700,300})};
            handler.LayoutReply=true;
            var rich=await api.TranslateScreenshotLayout(settings,capture,blocks,ja,ui,CancellationToken.None);
            handler.LayoutReply=false;
            var fallback=await api.TranslateScreenshotLayout(settings,capture,blocks,ja,ui,CancellationToken.None);
            Check(rich.Blocks.Single().Translation=="kiki\n二行目"&&fallback.Blocks.Single().Translation=="kiki\n二行目",
                "VR screenshot output honors the name punctuation rule in both formats without joining lines");
            int repairStart=handler.Calls;
            handler.Results.Enqueue(new[]{"「ももい今天吃什么了」","明日の9時だよ。"});
            handler.Results.Enqueue(new[]{"「ももい今日何食べた？」"});
            string repaired=await api.TranslatePair(settings,"「ももい今天吃什么了」\r\n\r\n明天九点哦。",
                zh,ja,ui,CancellationToken.None);
            Check(handler.Calls==repairStart+2&&handler.Source.SequenceEqual(new[]{"「ももい今天吃什么了」"})&&
                repaired=="「ももい今日何食べた？」\r\n\r\n明日の9時だよ",
                "Mixed Japanese output repairs only the line with a clear untranslated Chinese phrase");
        }
        var history=new VrHistory();
        int first=history.AddResult("开心最重要。","楽しむことが一番大事だよ。",false);
        int screenshot=history.AddResult("出口","Exit",true);
        history.UpdateReply(first,"楽しむことが一番大切です。");
        history.UpdateReply(screenshot,"Entrance");
        Check(history.Entries.Count==2&&history.Entries[1].Id==first&&
            history.Entries[1].Translation=="楽しむことが一番大切です。"&&history.Entries[0].Translation=="Exit",
            "A revision updates the corresponding reply history row and does not change screenshots");
    }
    static async Task CheckGlossary() {
        await CheckGlossaryResearchAndFixedConditions();
        var zh=PairLanguage.Get("zh-Hans");
        var traditional=PairLanguage.Get("zh-Hant");
        var ja=PairLanguage.Get("ja");
        var en=PairLanguage.Get("en");
        var fr=PairLanguage.Get("fr");
        var ui=new InterfaceText("zh-Hans");
        var stop=CancellationToken.None;
        var settings=Json.Read<Settings>("{}");
        settings.Translation=QuickPresets.DeepSeek(0,"test-glossary");
        settings.PairConditions=new[]{new PairCondition {TargetLanguage="ja",Text="Translate 改模 as モデル修正"}};
        Check(settings.GlossaryEnabled&&settings.Glossaries.Single().Name=="VRChat"&&
            settings.Glossaries.Single().Terms.All(term=>term.Valid&&GlossaryTerm.WebReference(term.Reference)!=null),
            "New and older settings activate the sourced VRChat glossary by default");
        Check(InterfaceText.Supported.All(locale=>PairLanguage.ListenSources.All(language=>
            !String.IsNullOrWhiteSpace(language.Name(new InterfaceText(locale)))))&&
            PairLanguage.ListenSource("it").Name(ui)=="Italiano"&&zh.Name(ui)=="简体中文",
            "Every glossary language can be displayed in every interface, with native names for additional languages");
        using(var handler=new GlossaryHandler())
        using(var api=new Api(handler)) {
            handler.Target="ja";
            var typed=await api.TranslatePair(settings," 改模\r\n\r\n改模  ",zh,ja,ui,stop);
            Check(typed==" アバター改変\r\n\r\nアバター改変  "&&handler.Matches&&handler.Rules.Contains("takes priority")&&
                handler.Rules.Contains("モデル修正")&&handler.Calls==1,
                "Exact typed terms override saved wording, preserve line structure and require no extra request");
            handler.Target="zh-Hans";
            Check(await api.TranslatePair(settings,"アバター改変",ja,zh,ui,stop)=="改模",
                "Japanese reverses to the Simplified Chinese glossary term");
            handler.Target="en";
            Check(await api.TranslatePair(settings,"アバター改変",ja,en,ui,stop)=="avatar customization",
                "Japanese and English use their own glossary relationship");
            handler.Target="zh-Hant";
            Check(await api.TranslatePair(settings,"avatar upload",en,traditional,ui,stop)=="傳模",
                "Reverse translation keeps the requested Chinese writing variant");
            handler.Target="fr";handler.Plain="personnalisation d’avatar";
            Check(await api.TranslatePair(settings,"改模",zh,fr,ui,stop)==handler.Plain&&!handler.Matches,
                "A language without a stored equivalent translates normally without borrowing Japanese or English terms");

            handler.Target="ja";handler.Plain="今日は遊ぼう";
            Check(await api.TranslatePair(settings,"今天出去玩",zh,ja,ui,stop)==handler.Plain&&!handler.Matches,
                "Ordinary chat is not forced into game-specific vocabulary");
            handler.Plain="細胞膜を観察する";
            Check(await api.TranslatePair(settings,"我要看细胞膜",zh,ja,ui,stop,true)==handler.Plain&&!handler.Matches,
                "A genuine membrane reference never matches the game homophone");
            Check(await api.TranslatePair(settings,"我想在 Unity 里改膜",zh,ja,ui,stop)==handler.Plain&&!handler.Matches,
                "A typed homophone is left unchanged even when voice context cues appear");
            Check(await api.TranslatePair(settings,"我需要改膜",zh,ja,ui,stop,true)==handler.Plain&&!handler.Matches,
                "A spoken homophone without a context cue is not forced into the glossary");
            Check((await api.TranslatePair(settings,"我想在 Unity 里给头像改膜",zh,ja,ui,stop,true)).Contains("アバター改変"),
                "Manual voice direction uses the glossary for a contextual homophone");
            handler.SourceLanguage="zh-Hans";
            var voice=await api.TranslateVoicePair(settings,"我想在 Unity 里给头像改膜",zh,ja,ui,stop);
            Check(voice.Source==zh&&voice.Text.Contains("アバター改変")&&handler.Matches,
                "Automatic voice direction still honors mandatory terms for the resolved target");
            handler.SourceLanguage=null;
            Check((await api.TranslateVoicePair(settings,"改模",zh,ja,ui,stop)).Source==zh,
                "A distinctive standalone glossary term resolves voice direction");
            Check((await api.TranslateIncoming(settings,"我想在 Unity 里给头像改膜",ja,ui,stop)).Contains("アバター改変"),
                "Listening uses the same contextual correction and preferred translation");
            handler.MarkerPrefix="自分のアバターを";
            Check(await api.TranslatePair(settings,"我要给自己的头像改模",zh,ja,ui,stop)=="自分のアバター改変",
                "The locked Japanese compound does not repeat the avatar noun already contained in it");
            handler.MarkerPrefix="";
            Check(await api.TranslateScreenTo(settings,"改模",ja,ui,stop)=="アバター改変",
                "Screenshot text uses the same protected glossary when translated into a fixed target");
            Check(await api.RevisePair(settings,"改模","アバター改変","用另一个词",ja,ui,stop,zh)=="アバター改変",
                "Revision cannot override a mandatory saved term");

            var custom=new GlossaryCategory {Name="Personal",Terms=new[]{
                new GlossaryTerm {From=zh.Code,To=ja.Code,Source="改模",Translation="モデルカスタム"},
                new GlossaryTerm {From=en.Code,To=ja.Code,Source="momoi",Translation="桃井"}
            }};
            settings.Glossaries=settings.Glossaries.Concat(new[]{custom}).ToArray();
            Check(await api.TranslatePair(settings,"改模",zh,ja,ui,stop)=="モデルカスタム",
                "A user-created category wins the same-language conflict with the default glossary");
            Check((await api.TranslatePair(settings,"找momoi玩",zh,ja,ui,stop)).Contains("桃井")&&handler.Matches,
                "A mixed-language exact name can use its saved mapping");
            await api.TranslatePair(settings,"找momoi123玩",zh,ja,ui,stop);
            Check(!handler.Matches,"A username is not replaced inside a longer Latin name");
            handler.DropMarkers=1;
            int before=handler.Calls;
            Check(await api.TranslatePair(settings,"改模",zh,ja,ui,stop)=="モデルカスタム"&&handler.Calls==before+2,
                "An omitted marker retries once and only an exact glossary result is accepted");
            handler.DropMarkers=2;
            await Reject(()=>api.TranslatePair(settings,"改模",zh,ja,ui,stop),"A model cannot silently publish a conflicting term after retry");
            settings.GlossaryEnabled=false;
            settings=settings.Clone();
            await api.TranslatePair(settings,"改模",zh,ja,ui,stop);
            Check(!settings.GlossaryEnabled&&!handler.Matches&&settings.Glossaries.Length==2,
                "The global switch persists and suppresses glossary matching while retaining entries");
            settings.GlossaryEnabled=true;custom=settings.Glossaries[1];custom.Enabled=false;
            Check(await api.TranslatePair(settings,"改模",zh,ja,ui,stop)=="アバター改変",
                "Turning off the current category applies other still-enabled terms");
            var candidates=await api.FindGlossaryTerms(settings,"VRChat world scripting",zh,ja,ui,stop);
            Check(candidates.UsedSearch&&candidates.Terms.Length==2&&
                candidates.Terms[0].Reference=="https://creators.vrchat.com/worlds/udon/"&&
                candidates.Terms[1].Reference==""&&candidates.Terms[1].VoiceAliases==""&&handler.SearchQueries.Count==2&&
                handler.SearchKey=="test-glossary",
                "AI search uses the official preset key, validates sources and labels unverified terms separately");
            Check(handler.SearchQueries.Contains("VRChat 世界 Udon 用语 lang:zh")&&
                handler.SearchQueries.Contains("VRChat ワールド Udon 用語 lang:ja")&&
                handler.PlanningRules.Contains("Simplified Chinese (zh-Hans)")&&handler.PlanningRules.Contains("Japanese (ja)")&&
                handler.Rules.Contains("regional spelling and script")&&handler.Rules.Contains("specialist concept"),
                "The fixed prompts plan distinct native-language searches and require an equivalent specialist concept");
            settings.Translation=Profile("https://translate.example.invalid/v1/chat/completions","text-model","test-custom");
            candidates=await api.FindGlossaryTerms(settings,"VRChat",zh,ja,ui,stop);
            Check(!candidates.UsedSearch&&candidates.Terms.All(term=>term.Reference.Length==0)&&handler.SearchQueries.Count==2,
                "A custom provider's key is never sent to the DeepSeek search service");
            settings.Translation=QuickPresets.DeepSeek(0,"test-glossary");
            handler.EmptyPlan=true;
            candidates=await api.FindGlossaryTerms(settings,"VRChat",traditional,fr,ui,stop);
            Check(candidates.UsedSearch&&handler.SearchQueries.Count==3&&handler.SearchQueries.Last().Contains("繁體中文 Français")&&
                handler.Rules.Contains("Traditional Chinese (zh-Hant)")&&handler.Rules.Contains("French (fr)"),
                "An unavailable query plan falls back to keyword search and retains the exact chosen writing variants");
        }
    }

    static async Task CheckGlossaryResearchAndFixedConditions() {
        var en=PairLanguage.Get("en");var ja=PairLanguage.Get("ja");var zh=PairLanguage.Get("zh-Hans");
        var from=Json.Read<object[]>("[{\"id\":1,\"name\":\"Haze\",\"player_selectable\":true},"+
            "{\"id\":2,\"name\":\"Abrams\",\"player_selectable\":true},{\"id\":3,\"name\":\"Internal\",\"player_selectable\":false},"+
            "{\"id\":4,\"name\":\"Preview\",\"player_selectable\":true,\"prerelease_only\":true}]");
        var to=Json.Read<object[]>("[{\"id\":2,\"name\":\"艾布拉姆斯\",\"player_selectable\":true},"+
            "{\"id\":1,\"name\":\"雾影\",\"player_selectable\":true},{\"id\":3,\"name\":\"内部\",\"player_selectable\":true},"+
            "{\"id\":4,\"name\":\"预览\",\"player_selectable\":true}]");
        var roster=GlossaryResearch.JoinHeroes(from,to,en,zh);
        Check(roster.Length==2&&roster[0].Translation=="雾影"&&roster[0].ConceptId=="deadlock:hero:1"&&
            GlossaryResearch.Plan("Deadlock术语",en,zh).First().Catalog&&
            GlossaryResearch.Plan("数据库死锁排查",en,zh).All(batch=>!batch.Catalog)&&
            GlossaryResearch.Plan("Deadlock",en,PairLanguage.ListenSource("ar")).All(batch=>!batch.Catalog),
            "Deadlock selects a verified roster by ID and excludes inactive heroes; unrelated topics and unmapped languages use the general search path");
        var glossary=new[]{new GlossaryCategory {Name="Deadlock",Terms=roster}};
        Check(!new GlossaryRequest(glossary,new[]{"the morning haze lifted","There are seven apples"},en,zh,false).HasMatches&&
            new GlossaryRequest(glossary,new[]{"Haze ult ready"},en,zh,true).MatchDescriptions(zh).Single()=="Haze → 雾影"&&
            new GlossaryRequest(glossary,new[]{"团战先看 Haze"},en,zh,false).HasMatches&&
            new GlossaryRequest(glossary,new[]{"我想练 Abrams"},en,zh,false).HasMatches,
            "Ambiguous roster terms need local gameplay context, while distinctive names match unprompted");
        var settings=new Settings {Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local",""),
            Glossaries=new GlossaryCategory[0],PairConditions=new[]{
                new PairCondition {Text="momoi -> 桃"},new PairCondition {Text="我想让momoi这个词永久翻译成桃井。",TargetLanguage="ja"}}};
        string fixedSource,fixedPreferred;
        Check(!new PairCondition {Text="把这个疑问句翻译成日文问句"}.TryFixed(out fixedSource,out fixedPreferred),
            "A request about the whole sentence stays a model preference");
        var ui=new InterfaceText("zh-Hans");
        using(var handler=new GlossaryHandler {Target="ja",DropMarkers=1})
        using(var api=new Api(handler)) {
            Check(await api.TranslatePair(settings,"你好 momoi",zh,ja,ui,CancellationToken.None)=="桃井"&&handler.Calls==2,
                "A scoped natural-language fixed spelling overrides the global spelling and omitted wording is repaired");
            Check(!new GlossaryRequest(settings.ActiveGlossaries,new[]{"momoida"},zh,ja,false,conditions:settings.PairConditions).HasMatches&&
                !new GlossaryRequest(settings.ActiveGlossaries,new[]{"桃井"},ja,zh,false,conditions:settings.PairConditions).HasMatches,
                "A fixed wording condition does not match inside another name or run in reverse");
            settings.Glossaries=new[]{new GlossaryCategory {Terms=new[]{new GlossaryTerm {From=zh.Code,To=ja.Code,
                Source="momoi",Translation="モモイ"}}}};
            Check(await api.TranslateIncoming(settings,"momoi",ja,ui,CancellationToken.None)=="モモイ",
                "A matching glossary term wins over a conflicting saved fixed spelling in listening");
        }
    }

    static void CheckSpeakerOverlapEvidence() {
        Func<int,int,float[]> scores=(overlap,single)=>{
            var data=Enumerable.Repeat(-16f,7*(overlap+single)).ToArray();
            for(int i=0;i<overlap+single;i++) data[7*i+(i<overlap?4+i%3:1+i%3)]=0;
            return data;
        };
        Check(ListenTurnReview.SustainedOverlap(scores(40,65))&&
            !ListenTurnReview.SustainedOverlap(scores(12,20))&&!ListenTurnReview.SustainedOverlap(scores(40,300))&&
            !ListenTurnReview.SustainedOverlap(scores(0,160)),
            "Only sustained simultaneous speech, not isolated acknowledgements or consecutive talk, is marked mixed");
        var uncertain=scores(60,12);
        for(int i=0;i<60;i++) {
            uncertain[i*7+1]=(float)Math.Log(.49);
            uncertain[i*7+4+i%3]=(float)Math.Log(.51);
        }
        Check(!ListenTurnReview.SustainedOverlap(uncertain),"Ambiguous votes do not count as full overlap frames");
        var lengths=new List<int>();
        var starts=new List<float>();
        using(var model=new ListenSpeakers((samples,count)=>{
            lengths.Add(count);
            starts.Add(samples[640]);
            return new float[]{1,0};
        })) {
            Func<int,short,byte[]> wave=(seconds,value)=>{
                var data=new short[16000*(seconds+2)];
                for(int i=16000;i<data.Length-16000;i++) data[i]=value;
                var bytes=new byte[44+data.Length*2];
                Buffer.BlockCopy(data,0,bytes,44,data.Length*2);
                return bytes;
            };
            model.Identify(wave(4,1024));
            model.Identify(wave(1,256));
            model.Changes(new float[16800],new float[21500]);
            Check(lengths.SequenceEqual(new[]{48000,17280,16800,21500})&&
                starts.SequenceEqual(new[]{1024/32768f,256/32768f,0f,0f}),
                "A short trimmed voice following a long one uses only its own samples and both live turn lengths");
        }
        using(var review=new ListenTurnReview()) {
            review.Dispose();
            Check(!review.OverlappingVoices(new float[16000])&&!review.SameSpeaker(new float[16000],8000),
                "A released turn model never reopens after an audio stop");
        }
    }
    static async Task CheckIncomingGlossaryIsolation() {
        var zh=PairLanguage.Get("zh-Hans");var ja=PairLanguage.Get("ja");
        var ui=new InterfaceText("en");var stop=CancellationToken.None;
        var settings=new Settings {Translation=Profile("http://127.0.0.1:1/test","test","")};
        var jp=new GlossaryTerm {From="ja",To="zh-Hans",Source="汽車",Translation="火车"};
        var tw=new GlossaryTerm {From="zh-Hant",To="zh-Hans",Source="汽車",Translation="汽车"};
        Func<GlossaryTerm[],GlossaryCategory[]> category=t=>new[]{new GlossaryCategory{Terms=t}};
        const string train="駅で汽車を待ってる。";
        using(var h=new GlossaryHandler {Target="zh-Hans",Plain="普通译文"})
        using(var api=new Api(h)) {
            foreach(var pair in new[]{new[]{jp,tw},new[]{tw,jp}}) {
                h.LanguageFlags.Enqueue(true);
                Check(await api.TranslateIncoming(settings,train,zh,ui,stop,ja,null,category(pair))=="火车"&&h.Matches,
                    "Incoming Japanese respects the locked source regardless of glossary order");
                Check(await api.TranslateIncoming(settings,train,zh,ui,stop,null,null,category(pair))==h.Plain&&!h.Matches,
                    "Conflicting automatic readings are not forced by category order");
            }
            var voice=new GlossaryTerm{From="ja",To=zh.Code,Source="会談",Translation="会谈",
                VoiceAliases="階段",VoiceContext="首脳, 外交"};
            var terms=category(new[]{voice});
            int queries=h.Calls;
            h.LanguageFlags.Enqueue(true);
            Check(await api.TranslateIncoming(settings,"首脳が階段で転んだ。",zh,ui,stop,ja,null,terms)==h.Plain&&
                !h.Matches&&h.Input.Contains("voice_candidates")&&h.Calls==queries+1,
                "One homophone clue never locks a coherent literal reading or forces a translation retry");
            h.LanguageFlags.Enqueue(true);
            await api.TranslateIncoming(settings,"外交と首脳。階段で転んだ。",zh,ui,stop,ja,null,terms);
            Check(!h.Matches&&!h.Input.Contains("voice_candidates"),"A cue in a separate sentence is not used as speech evidence");
            h.LanguageFlags.Enqueue(true);
            Check(await api.TranslateIncoming(settings,"明日は首脳会談だ。",zh,ui,stop,ja,null,terms)=="会谈"&&h.Matches,
                "A real source term still receives the mandatory translation");
            foreach(var flag in new object[]{false,null,"true"}) {
                h.DropMarkers=1;h.LanguageFlags.Enqueue(true);h.LanguageFlags.Enqueue(flag);
                string reason=null;
                int calls=h.Calls;
                string result=await api.TranslateIncomingChecked(settings,train,zh,ui,stop,ja,null,category(new[]{jp}),r=>reason=r);
                Check(result==null&&h.Calls==calls+2&&reason==(flag==null?"language_flag_missing":
                    flag is bool?"language_rejected":"language_flag_invalid"),"A glossary retry cannot bypass the fixed input language: "+reason);
            }
            h.DropMarkers=1;h.LanguageFlags.Enqueue(true);h.LanguageFlags.Enqueue(true);
            Check(await api.TranslateIncoming(settings,train,zh,ui,stop,ja,null,category(new[]{jp}))=="火车",
                "A correctly verified retry can still repair a missing mandatory term");
            int before=h.Calls;string cause=null;
            Check(await api.TranslateIncomingChecked(settings,"English only",zh,ui,stop,ja,null,null,r=>cause=r)==null&&
                cause=="language_script_mismatch"&&h.Calls==before,"Local script mismatch remains distinguishable without an API call");
        }
        int count=0;
        foreach(var from in PairLanguage.ListenSources) foreach(var to in PairLanguage.Available) {
            if(from==to)continue;
            var foreign=PairLanguage.ListenSources.First(x=>x!=from&&x!=to);
            var other=new GlossaryTerm {From=foreign.Code,To=to.Code,Source="key",Translation="foreign"};
            var reverse=new GlossaryTerm {From=to.Code,To=from.Code,Source="right",Translation="key"};
            var request=new GlossaryRequest(category(new[]{other,reverse}),new[]{"key"},from,to,true,incoming:true);
            if(request.MatchDescriptions(to).Single()=="key → right") count++;
        }
        Check(count==PairLanguage.Available.Length*(PairLanguage.ListenSources.Length-1),
            "Every source-target direction keeps its own reverse glossary without borrowing a foreign homograph");
    }
    sealed class GlossaryHandler : HttpMessageHandler {
        public string Input;
        public readonly Queue<object> LanguageFlags=new Queue<object>();
        public string Target,SourceLanguage,Rules,PlanningRules,SearchKey,Plain="普通の訳",MarkerPrefix="";
        public bool Matches,EmptyPlan;
        public int Calls,DropMarkers;
        public readonly List<string> SearchQueries=new List<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Interlocked.Increment(ref Calls);
            var payload=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
            if(request.RequestUri.AbsolutePath=="/v1/tools/search") {
                lock(SearchQueries) {
                    SearchQueries.Add(Json.Str(payload,"query"));SearchKey=request.Headers.Authorization.Parameter;
                }
                return Reply(Json.Write(new {results=new[]{new {url="https://creators.vrchat.com/worlds/udon/",summary="Udon scripting"}}}));
            }
            var messages=(System.Collections.IList)payload["messages"];
            Rules=Json.Str(Json.Obj(messages[0]),"content");
            string input=Json.Str(Json.Obj(messages[1]),"content");
            if(Rules.StartsWith("Plan two web searches",StringComparison.Ordinal)) {
                PlanningRules=Rules;
                return Completed(EmptyPlan?"{}":Json.Write(new{source_query="VRChat 世界 Udon 用语",target_query="VRChat ワールド Udon 用語"}));
            }
            if(Rules.StartsWith("You prepare reviewable glossary",StringComparison.Ordinal))
                return Completed(Json.Write(new {terms=new[]{
                    new {source="Udon",preferred="Udon",source_number=1,voice_aliases="U Dong"},
                    new {source="节点图",preferred="ノードグラフ",source_number=99,voice_aliases="节电图"}}}));
            var outer=input.StartsWith("{",StringComparison.Ordinal)?Json.Read<Dictionary<string,object>>(input):null;
            Input=input;
            object data;
            var plans=outer!=null&&outer.TryGetValue("glossary_by_target",out data)?Json.Obj(data):null;
            Matches=plans!=null&&plans.TryGetValue(Target,out data);
            string[] output={Plain};
            if(Matches) {
                var plan=Json.Obj(plans[Target]);
                var lines=(System.Collections.IList)plan["lines"];
                output=lines.Cast<string>().Select(line=>String.Join(" ",System.Text.RegularExpressions.Regex
                    .Matches(line,@"⟦VRC_[^⟧]+⟧").Cast<System.Text.RegularExpressions.Match>().Select(match=>match.Value))).ToArray();
                for(int i=0;i<output.Length;i++) if(output[i].Length==0) output[i]=Plain;
                if(MarkerPrefix.Length!=0) output[0]=MarkerPrefix+output[0];
                if(DropMarkers>0) {DropMarkers--;output[0]=Plain;}
            }
            if(LanguageFlags.Count!=0) {
                var value=LanguageFlags.Dequeue();
                if(value!=null) return Completed(Json.Write(new {source_matches=value,lines=output}));
            }
            return Completed(SourceLanguage==null?Json.Write(new {lines=output}):Json.Write(new {source_language=SourceLanguage,lines=output}));
        }
        static HttpResponseMessage Reply(string body) {return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)};}
        static HttpResponseMessage Completed(string message) {
            return Reply(Json.Write(new {choices=new[]{new {finish_reason="stop",message=new {content=message}}}}));
        }
    }

    static async Task CheckTemporaryConditionsAndRuby() {
        var zh=PairLanguage.Get("zh-Hans");var ja=PairLanguage.Get("ja");
        var english=PairLanguage.Get("en");
        var ui=new InterfaceText("zh-Hans");
        var ending=new[]{new PairCondition {TargetLanguage="ja",Text="译文句末保留句号"}};
        var plain=PairCondition.ApplyEndings(new PairCondition[0],ja,new[]{"花火を見に行こう。","本当？","待って...","「そう。」","OK."});
        Check(plain.SequenceEqual(new[]{"花火を見に行こう","本当？","待って...","「そう」","OK"}),
            "The default removes terminal periods and preserves ellipses, questions and closing quotes");
        Check(PairCondition.ApplyEndings(ending,ja,new[]{"了解。"})[0]=="了解。"&&
            PairCondition.ApplyEndings(ending,english,new[]{"Ready."})[0]=="Ready",
            "Only the matching language rule restores sentence-ending periods");
        var conflict=ending.Concat(new[]{new PairCondition {TargetLanguage="ja",Text="说得随意些，不要再加句号"}}).ToArray();
        Check(PairCondition.ApplyEndings(conflict,ja,new[]{"了解。"})[0]=="了解"&&
            PairCondition.ApplyEndings(conflict.Reverse().ToArray(),ja,new[]{"了解。"})[0]=="了解。",
            "The latest explicit sentence-ending preference wins within a target language");
        var mixed=new[]{new PairCondition {TargetLanguage="ja",Text="不要加顿号，保留句号"}};
        Check(PairCondition.ApplyEndings(mixed,ja,new[]{"了解。"})[0]=="了解。",
            "A prohibition about a different punctuation mark does not cancel a full-stop preference");
        using(var handler=new PairHandler {Result=new[]{"よろしくお願いします。"}})
        using(var api=new Api(handler)) {
            var settings=new Settings {Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local",""),PairSituation="更礼貌一些"};
            await api.TranslatePair(settings,"拜托你了",zh,ja,ui,CancellationToken.None);
            Check(handler.Rules.Contains("temporary situation")&&handler.Rules.Contains("更礼貌一些")&&
                !Json.Write(settings).Contains("更礼貌一些")&&settings.Clone().PairSituation.Length==0,
                "A temporary situation is sent only in memory with outgoing replies");
            await api.TranslateIncoming(settings,"What time?",ja,ui,CancellationToken.None);
            Check(!handler.Rules.Contains("更礼貌一些"),"The outgoing situation does not affect incoming listening");
        }
        var requests=new[]{new ReadingRequest {side=0,language="ja",text="今日は花火を見よう"},
            new ReadingRequest {side=1,language="zh-Hans",text="今天看烟花"}};
        var raw=Json.Read<Dictionary<string,object>>("{\"results\":[{\"side\":0,\"romanization\":\"kyou wa hanabi o miyou\",\"ruby\":["+
            "{\"text\":\"今日\",\"reading\":\"きょう\"},{\"text\":\"花火\",\"reading\":\"はなび\"},{\"text\":\"存在しない\",\"reading\":\"はい\"},"+
            "{\"text\":\"見\",\"reading\":\"み\"}]},{\"side\":1,\"romanization\":\"should be ignored\",\"ruby\":["+
            "{\"text\":\"今\",\"reading\":\"jīn\"},{\"text\":\"天\",\"reading\":\"tiān\"}]}]}");
        var annotated=Api.ParseReadings(raw,requests);
        Check(annotated[0].Text==requests[0].text&&annotated[0].Spans.Select(x=>x.Start).SequenceEqual(new[]{0,3,6})&&
            annotated[0].Spans[1].Reading=="はなび"&&annotated[0].Romanization=="kyou wa hanabi o miyou",
            "Japanese ruby validates exact original spans, including a multi-kanji word");
        Check(annotated[1].Spans.Length==2&&annotated[1].Romanization.Length==0&&annotated[1].Spans[0].Reading=="jīn",
            "Chinese pinyin remains separate from Japanese romanization");
        var variants=Api.ParseReadings(Json.Read<Dictionary<string,object>>(
            "{\"results\":[{\"side\":0,\"romanization\":\"ＫＹŌ wa!\\r\\nHANABI o MIYŌ？\"}]}"),requests);
        Check(variants[0].Romanization=="kyo wa\nhanabi o miyo"&&
            JapaneseRomaji.ForClipboard(variants[0].Romanization)=="kyo wa hanabi o miyo",
            "Japanese reading keeps visual lines while clipboard romaji has only lowercase ASCII words");
        Check(JapaneseRomaji.ForClipboard("  KON’NICHIWA, Tōkyō! 😀　n\u0303ai 101 ")=="konnichiwa tokyo nai"&&
            JapaneseRomaji.ForClipboard("！？😀　１２３")==""&&JapaneseRomaji.ForClipboard("Ａ\ud800B")=="b",
            "Romaji clipboard filtering handles punctuation, marks, numbers, symbols and malformed Unicode");
        var head=VrTransform.At(0,0,0);
        Check(VrGazeFade.Target(head,VrTransform.At(0,0,-.5f))==1&&VrGazeFade.Target(head,VrTransform.At(.8f,0,-.3f))==0&&
            VrGazeFade.Target(head,VrTransform.At(.3f,0,-.5f))>0&&VrGazeFade.Target(head,VrTransform.At(.3f,0,-.5f))<1&&
            VrGazeFade.Step(1,0,33)>.5f&&VrGazeFade.Step(1,0,33)<1,"VR gaze fade transitions continuously to zero and back");
    }
    static async Task CheckReadingCoverage() {
        var requests=new[]{
            new ReadingRequest {side=0,language="zh-Hans",text="我想买水果，女儿也想买"},
            new ReadingRequest {side=1,language="zh-Hant",text="女兒想喝綠茶"},
            new ReadingRequest {side=2,language="ja",text="今日は花火を見よう"},
            new ReadingRequest {side=3,language="ko",text="韓國의 漢字"}
        };
        var handler=new ReadingCoverageHandler();
        using(var api=new Api(handler)) {
            var settings=new Settings {Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local","")};
            var result=await api.ReadPronunciations(settings,requests,new InterfaceText("zh-Hans"),CancellationToken.None);
            Check(result[0].Spans.Select(r=>r.Reading).SequenceEqual(new[]{"wǒ","xiǎng","mǎi","shuǐ","guǒ","nǚ","ér","yě","xiǎng","mǎi"}),
                "Mandarin caron vowels, umlaut vowels and repeated characters survive validation and gap repair");
            Check(result[1].Spans.Length==6&&result[1].Spans[4].Reading=="lǜ",
                "Traditional Chinese uses the same tonal pinyin rules");
            Check(result[2].Spans.Length==3&&result[2].Spans[1].Reading=="はなび"&&result[2].Romanization=="kyou wa hanabi o miyou",
                "Japanese repair retains whole-word kana and romanization");
            Check(result[3].Spans.Select(r=>r.Reading).SequenceEqual(new[]{"한","국","한","자"})&&handler.Calls==2,
                "Korean Hanja and other missing annotations are repaired in one validated request");
        }
        var rare=new[]{new ReadingRequest {side=0,language="zh-Hans",text="𠮷野"}};
        var json=Json.Read<Dictionary<string,object>>("{\"results\":[{\"side\":0,\"ruby\":[{\"text\":\"𠮷\",\"reading\":\"jí\"},{\"text\":\"野\",\"reading\":\"ye\\u030c\"}]}]}");
        var spans=Api.ParseReadings(json,rare)[0].Spans;
        Check(spans[0].Length==2&&spans[1].Start==2&&spans[1].Reading=="ye\u030c",
            "Supplementary Han and decomposed pinyin retain their UTF-16 boundaries");
    }
    sealed class ReadingCoverageHandler : HttpMessageHandler {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            await request.Content.ReadAsStringAsync();
            string content;
            if(++Calls==1) content=Json.Write(new {results=new[]{
                new {side=0,romanization="",ruby=new[]{new {text="我",reading="wǒ"},new {text="想",reading="xiǎng"},
                    new {text="买",reading="mǎi"},new {text="水",reading="shuǐ"},new {text="果",reading="guǒ"},new {text="女",reading="nǚ"},
                    new {text="儿",reading="ér"},new {text="想",reading="xiǎng"},new {text="买",reading="mǎi"}}},
                new {side=1,romanization="",ruby=new[]{new {text="女",reading="nǚ"},new {text="兒",reading="ér"},
                    new {text="想",reading="xiǎng"},new {text="喝",reading="hē"},new {text="綠",reading="lǜ"},new {text="茶",reading="chá"}}},
                new {side=2,romanization="kyou wa hanabi o miyou",ruby=new[]{new {text="今日",reading="きょう"},new {text="花火",reading="はなび"}}},
                new {side=3,romanization="",ruby=new[]{new {text="韓",reading="한"},new {text="漢",reading="한"},new {text="字",reading="자"}}}
            }});
            else content=Json.Write(new {readings=new[]{new {id=0,text="也",reading="yě"},new {id=1,text="見",reading="み"},
                new {id=2,text="國",reading="국"},new {id=2,text="韓",reading="한"}}});
            return new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(Json.Write(new {
                choices=new[]{new {finish_reason="stop",message=new {content}}}
            }))};
        }
    }
    static async Task Reject(Func<Task> operation,string message) {
        try {await operation();}
        catch(InvalidOperationException) {Check(true,message);return;}
        throw new Exception(message);
    }
    sealed class PairHandler : HttpMessageHandler {
        public Array Result;
        public readonly Queue<Array> Results=new Queue<Array>();
        public string SourceLanguage,Incoming,ScreenshotLanguage;
        public Dictionary<string,object> ObjectInput;
        public string[] Source;
        public string Rules;
        public bool ExtraFields,LayoutReply;
        public bool? SourceMatches;
        public int Calls,ScreenshotLanguageChecks;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Calls++;
            var payload=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
            var messages=(System.Collections.IList)payload["messages"];
            Rules=Json.Str(Json.Obj(messages[0]),"content");
            string supplied=Json.Str(Json.Obj(messages[1]),"content");
            ObjectInput=supplied.StartsWith("{",StringComparison.Ordinal)?Json.Read<Dictionary<string,object>>(supplied):null;
            if(ObjectInput!=null) Incoming=Json.Str(ObjectInput,"transcript");
            else Source=Json.Read<string[]>(supplied);
            ExtraFields=payload.ContainsKey("thinking")||payload.ContainsKey("response_format");
            var output=Results.Count==0?Result:Results.Dequeue();
            var content=SourceLanguage==null?Json.Write(new{lines=output}):Json.Write(new{source_language=SourceLanguage,lines=output});
            if(SourceMatches.HasValue) content=Json.Write(new{source_matches=SourceMatches.Value,lines=output});
            if(LayoutReply)
                content=Json.Write(new {translations=output.Cast<string>().Select((text,i)=>new {id=i+1,text}),
                    primary=new[]{1},groups=new int[0][]});
            if(Rules.StartsWith("Identify the language of text transcribed from a screenshot",StringComparison.Ordinal)) {
                ScreenshotLanguageChecks++;
                content=Json.Write(new{source=ScreenshotLanguage});
            }
            var fence=new string((char)96,3);
            var completion=Json.Write(new{choices=new[]{new{finish_reason="stop",message=new{content=fence+"json\n"+content+"\n"+fence}}}});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(completion)};
        }
    }
    sealed class StellaHandler : HttpMessageHandler {
        public string Text,Voice,Url,Key;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            var payload=Json.Read<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
            Text=Json.Str(payload,"text");Voice=Json.Str(payload,"voice_id");
            Url=request.RequestUri.AbsoluteUri;Key=request.Headers.Authorization.Parameter;
            var content=new ByteArrayContent(new byte[Wave.Length-44]);
            content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("audio/pcm");
            return new HttpResponseMessage(HttpStatusCode.OK){Content=content};
        }
    }
    sealed class TestHandler : HttpMessageHandler {
        public bool InvalidSpeech;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Calls++;
            Check(request.Method==HttpMethod.Post,"Configured endpoint receives POST");
            string body=await request.Content.ReadAsStringAsync();
            string key=request.Headers.Authorization==null?"":request.Headers.Authorization.Parameter;
            switch(request.RequestUri.Host) {
                case "translate.example.invalid":
                    Check(key=="test-text"&&body.Contains("text-model"),"Text request uses its own key and model");
                    Check(!body.Contains("thinking")&&!body.Contains("reasoning_effort"),"Text request omits proprietary fields");
                    string result=Json.Write(new{input_kind=body.Contains("reading order")?"japanese":"chinese",
                        source_text="こんにちは",japanese="こんにちは",romaji="konnichiwa",chinese="你好"});
                    return Completion(new string((char)96,3)+"json\n"+result+"\n"+new string((char)96,3));
                case "127.0.0.1":
                    Check(key==""&&request.Content.Headers.ContentType.MediaType=="multipart/form-data"&&
                        body.Contains("asr-model")&&body.Contains("recording.wav")&&body.Contains("RIFF"),"Keyless local ASR receives a multipart WAV");
                    return Response(new StringContent(Json.Write(new{text="こんにちは"})));
                case "vision.example.invalid":
                    Check(key=="test-vision"&&body.Contains("vision-model")&&body.Contains("data:image/png;base64,AQID"),"OCR sends image content to its own scoped endpoint");
                    return Completion("こんにちは");
                case "speech.example.invalid":
                    var fields=Json.Read<Dictionary<string,object>>(body);
                    Check(key=="test-speech"&&Json.Str(fields,"model")=="tts-model"&&Json.Str(fields,"input")=="こんにちは"&&
                        Json.Str(fields,"voice")=="voice-id"&&Json.Str(fields,"response_format")=="wav",
                        "Speech sends the selected model, input, voice and WAV format");
                    return Response(InvalidSpeech?(HttpContent)new StringContent("invalid"):new ByteArrayContent(Wave));
                default: throw new InvalidOperationException("Unexpected host.");
            }
        }
        static HttpResponseMessage Completion(string text) {
            return Response(new StringContent(Json.Write(new{choices=new[]{new{finish_reason="stop",message=new{content=text}}}})));
        }
        static HttpResponseMessage Response(HttpContent content) {
            return new HttpResponseMessage(HttpStatusCode.OK){Content=content};
        }
    }
}
