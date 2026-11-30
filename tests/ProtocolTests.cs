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

    static int Main() {
        try {
            Run().GetAwaiter().GetResult();
            Console.WriteLine(checks+" checks passed.");
            return 0;
        } catch(Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    static async Task Run() {
        var settings=new Settings();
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
        await CheckLanguagePair();
        await CheckVrCapture();
        CheckScreenshotLayout();
        await CheckScreenshotRecovery();
        CheckOvrShortcutPreservation();
        CheckIndependentOvrShortcuts();
        await CheckReplyConditions();
        await CheckGlossary();
        await CheckTemporaryConditionsAndRuby();
        await CheckReadingCoverage();
        await CheckIncomingSpeech();
        CheckSpeakerAndVoiceSend();
        CheckListenSignal();
        CheckListeningProcessSelection();
        CheckListeningBoundaries();
        await CheckListeningRecovery();
        CheckVrListeningCaptions();
        CheckVrHistory();
        CheckChatbox();
        await CheckStella();
        CheckScreenshot();
        CheckVrGrip();
        CheckSteamVrQuit();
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
        Check(history.Entries[0].Caption(ui)=="说话人 B"&&history.Entries[1].Caption(ui)=="小林",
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
            handler.Result=new string[0];
            await api.TranslateIncoming(settings,outsidePair,PairLanguage.Get("de"),new InterfaceText("en"),
                CancellationToken.None,PairLanguage.ListenSource("en"));
            Check(handler.Rules.Contains("Expected source: English")&&handler.Rules.Contains("into German"),
                "Selected source is a hint and selected target controls listening translation");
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
        Check(fullScale.Height>fullScale.Width,"Full capture does not lose vertical range to rounded corners");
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
        }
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
        internal bool NeedsHalves,AuthError;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) {
            string body=await request.Content.ReadAsStringAsync();
            string payload;
            if(request.RequestUri.AbsolutePath.EndsWith("/ocr",StringComparison.Ordinal)) {
                int ordinal=Interlocked.Increment(ref OcrCalls);
                if(AuthError) return new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("{}")};
                if(ordinal==1&&!body.Contains("rich_layout_recognition"))
                    throw new InvalidOperationException("Full screenshot must start with layout recognition.");
                string reason=ordinal==1?"length":"stop";
                string text=ordinal==1?"Board A":NeedsHalves?(ordinal==2?"[NO_TEXT]":ordinal==3?"Board A":"Board B"):
                    "<|ref|>text<|/ref|><|det|>[[50,200,450,370]]<|/det|>Board A\n"+
                    "<|ref|>text<|/ref|><|det|>[[550,210,950,390]]<|/det|>Board B";
                payload=Json.Write(new {pages=new[]{new {finish_reason=reason,text=text}}});
            } else {
                int ordinal=++TranslateCalls;
                var fields=Json.Read<Dictionary<string,object>>(body);
                var messages=(System.Collections.IList)fields["messages"];
                string input=Json.Str(Json.Obj(messages[1]),"content");
                string answer=ordinal==1?"{\"translations\":[{\"id\":1,\"text\":\"告示甲\"}]}":
                    Json.Write(new {lines=Json.Read<string[]>(input).Select(item=>item=="Board A"?"告示甲":"告示乙").ToArray()});
                payload=Json.Write(new {choices=new[]{new {finish_reason="stop",message=new {content=answer}}}});
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(payload,Encoding.UTF8,"application/json")};
        }
    }
    static async Task CheckScreenshotRecovery() {
        var ui=new InterfaceText("zh-Hans");
        var config=new Settings {Ocr=QuickPresets.ScreenshotRecognition("test-ocr"),
            Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local","")};
        byte[] png;
        using(var frame=new Bitmap(80,60)) png=VrCaptureImage.Encode(frame);
        using(var handler=new ScreenshotRecoveryHandler())
        using(var api=new Api(handler)) {
            var input=new VrCaptureInput(png,new PointF(.5f,.5f));
            var blocks=await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None);
            Check(handler.OcrCalls==2&&blocks.Length==2&&blocks[0].Box[0]==50&&blocks[1].Box[0]==550,
                "An incomplete full-frame OCR reply retries plain recognition and keeps both detected boards");
            var result=await api.TranslateScreenshotLayout(config,input,blocks,PairLanguage.Get("zh-Hans"),ui,CancellationToken.None);
            Check(handler.TranslateCalls==2&&result.Blocks.Select(row=>row.Translation).SequenceEqual(new[]{"告示甲","告示乙"})&&
                result.Blocks.Select(row=>row.Original).SequenceEqual(new[]{"Board A","Board B"}),
                "A layout translation missing a block falls back without losing either original or translation");
            handler.OcrCalls=0;handler.NeedsHalves=true;
            blocks=await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None);
            Check(handler.OcrCalls==4&&blocks.Select(b=>b.Text).OrderBy(x=>x).SequenceEqual(new[]{"Board A","Board B"}),
                "Blank full-frame OCR retries both halves of the existing image");
            handler.OcrCalls=0;handler.AuthError=true;
            bool unauthorized=false;
            try {await api.RecognizeScreenshotLayout(config,png,ui,CancellationToken.None);}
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
    static async Task CheckReplyConditions() {
        var ui=new InterfaceText("zh-Hans");
        var zh=PairLanguage.Get("zh-Hans");
        var ja=PairLanguage.Get("ja");
        var en=PairLanguage.Get("en");
        var settings=new Settings {
            Translation=Profile("http://127.0.0.1:9000/v1/chat/completions","local",""),
            TranslationConditions="legacy → 旧名"
        };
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
            Check(handler.Rules.Contains("English exception")&&!handler.Rules.Contains("momoi → 桃井"),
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

    sealed class GlossaryHandler : HttpMessageHandler {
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
