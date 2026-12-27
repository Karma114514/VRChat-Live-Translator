using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
internal enum ListenSignalPhase { Connecting, Waiting, Connected }

internal sealed class ListenSignal {
    int phase,level;
    long lastPacket,lastAudible;
    internal void Reset(ListenSignalPhase next) {
        Interlocked.Exchange(ref lastPacket,0);
        Interlocked.Exchange(ref lastAudible,0);
        Volatile.Write(ref level,0);
        Volatile.Write(ref phase,(int)next);
    }
    internal void Observe(float[] mono,int frames) {
        if(frames<=0) return;
        double sum=0;
        int count=0;
        for(int i=0;i<frames;i+=4) {double sample=mono[i];sum+=sample*sample;count++;}
        double rms=Math.Sqrt(sum/count);
        int next=rms>=.0025?(int)Math.Max(1,Math.Min(100,(20*Math.Log10(rms)+52)*100/52)):0;
        long now=Stopwatch.GetTimestamp();
        if(next>0) Interlocked.Exchange(ref lastAudible,now);
        Volatile.Write(ref level,next==0?0:Math.Max(next,Volatile.Read(ref level)*3/4));
        Interlocked.Exchange(ref lastPacket,now);
    }
    internal ListenSignalPhase Read(out int current,out bool heard) {
        long now=Stopwatch.GetTimestamp();
        var state=(ListenSignalPhase)Volatile.Read(ref phase);
        long packet=Interlocked.Read(ref lastPacket),audible=Interlocked.Read(ref lastAudible);
        current=state==ListenSignalPhase.Connected&&packet!=0&&now-packet<Stopwatch.Frequency/3?
            Volatile.Read(ref level):0;
        heard=state==ListenSignalPhase.Connected&&audible!=0&&now-audible<Stopwatch.Frequency*3/2;
        return state;
    }
}
internal sealed class ListenSession {
    // Absorb a short burst of turns during one slow request. Queued work still
    // expires so live captions can catch up after a sustained slowdown.
    const int WaitingCapacity=6, MaxQueueAgeSeconds=8;
    const int WaveHeaderSize=44, PcmBytesPerSecond=ListenSegments.SampleRate*2;
    static readonly Regex contextualWords=new Regex(@"[\p{L}\p{Nd}]+(?:'[\p{L}]+)*",RegexOptions.CultureInvariant);
    internal enum LineState { Pending, Translated, NoTranslation, Failed, Interrupted }
    internal sealed class Line {
        internal readonly string Original,Translation;
        internal readonly string SourceLanguage;
        internal readonly double DecodeSeconds,TotalSeconds;
        internal readonly PairLanguage Target;
        internal readonly int Number;
        internal readonly int Speaker;
        internal readonly string SpeakerAlias;
        internal readonly DateTime ReceivedAt;
        internal readonly LineState State;
        internal readonly bool Recovered,HistoryOnly;
        internal Line(int number,DateTime receivedAt,string original,double decode,PairLanguage target,
            string translation="",double total=0,LineState state=LineState.Pending,int speaker=ListenSpeakers.Disabled,string alias="",string sourceLanguage="",
            bool recovered=false,bool historyOnly=false) {
            Number=number;ReceivedAt=receivedAt;Original=original;Translation=translation;DecodeSeconds=decode;
            TotalSeconds=total;Target=target;State=state;Speaker=speaker;SpeakerAlias=alias;
            SourceLanguage=sourceLanguage;Recovered=recovered;HistoryOnly=historyOnly;
        }
        internal Line WithResult(string translation,double total,LineState state) {
            return new Line(Number,ReceivedAt,Original,DecodeSeconds,Target,translation,total,state,Speaker,SpeakerAlias,SourceLanguage,Recovered,HistoryOnly);
        }
        internal Line ForHistory() {
            return new Line(Number,ReceivedAt,Original,DecodeSeconds,Target,Translation,TotalSeconds,State,Speaker,SpeakerAlias,SourceLanguage,Recovered,true);
        }
        internal Line WithSpeaker(int speaker,string alias="") {
            return new Line(Number,ReceivedAt,Original,DecodeSeconds,Target,Translation,TotalSeconds,State,speaker,alias,SourceLanguage,Recovered,HistoryOnly);
        }
    }
    sealed class Clip {
        internal readonly byte[] Wave;
        internal readonly ListenOriginalClip Original;
        internal readonly bool Overlap;
        internal readonly PairLanguage Target;
        internal readonly int Number,Stream;
        internal readonly long Time=Stopwatch.GetTimestamp();
        internal readonly DateTime ReceivedAt=DateTime.Now;
        internal Clip(byte[] wave,bool overlap,int number,int stream,ListenOriginalClip original,PairLanguage target) {
            Target=target;
            Wave=wave;Overlap=overlap;Number=number;Stream=stream;Original=original;
        }
        internal double Age {get {return (Stopwatch.GetTimestamp()-Time)/(double)Stopwatch.Frequency;}}
    }
    internal readonly ListenSignal Signal=new ListenSignal();
    readonly Settings settings;
    readonly PairLanguage source;
    PairLanguage target;
    readonly InterfaceText ui;
    readonly Api api;
    readonly Api contextApiOverride;
    Api contextApi,overflowApi;
    int lastLiveTranslation;
    long translationResumeAt;
    readonly Action<string> state;
    readonly Action<Line> display;
    readonly Action<int,string,double> measure;
    readonly Action<int,int> identify;
    readonly ListenCapture.Samples reference;
    readonly object speakerLifetime=new object();
    readonly ListenTurnReview turnReview;
    ListenSpeakers speakerModel;
    bool speakerFailed;
    Task<int> lastSpeaker=Task.FromResult(ListenSpeakers.Unknown);
    int pendingSpeakers;
    PairCondition[] translationConditions;
    GlossaryCategory[] glossaries;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly BlockingCollection<Clip> queue=new BlockingCollection<Clip>(WaitingCapacity);
    readonly BlockingCollection<TranslationJob> translations=new BlockingCollection<TranslationJob>(WaitingCapacity);
    readonly object retryGate=new object();
    CancellationTokenSource idleRetry;
    sealed class TranslationJob {
        internal readonly Clip Clip;
        internal readonly Line Line;
        internal readonly Task<int> Speaker;
        internal TranslationJob(Clip clip,Line line,Task<int> speaker) {Clip=clip;Line=line;Speaker=speaker;}
    }
    readonly object lifetime=new object();
    bool disposed;
    int nextClip,captureStream;
    internal ListenSession(Settings settings,PairLanguage target,InterfaceText ui,Api api,Action<string> state,Action<Line> display,
        Action<int,string,double> measure=null,Action<int,int> identify=null,ListenCapture.Samples reference=null,Api contextApiOverride=null) {
        this.settings=settings;this.target=target;source=PairLanguage.ListenSource(settings.ListenSourceLanguage);
        this.ui=ui;this.api=api;this.state=state;this.display=display;this.measure=measure;this.identify=identify;
        this.reference=reference;this.contextApiOverride=contextApiOverride;
        if(settings.ListenSpeakers)turnReview=new ListenTurnReview();
        translationConditions=PairCondition.Effective(settings);
        glossaries=settings.ActiveGlossaries;
    }
    // Switching a display language must not stop capture or relabel an older
    // line while its translation (including a deferred retry) is still pending.
    internal void UpdateTarget(PairLanguage value) {
        if(value!=null&&value!=PairLanguage.Auto)Volatile.Write(ref target,value);
    }
    internal void UpdateTranslationConditions(PairCondition[] conditions) {
        Volatile.Write(ref translationConditions,conditions);
    }
    internal void UpdateGlossaries(GlossaryCategory[] categories) {
        Volatile.Write(ref glossaries,categories);
    }
    internal void Stop() {
        lock(lifetime) if(!disposed) stop.Cancel();
    }
    internal async Task Run() {
        await Run(null,null).ConfigureAwait(false);
    }
    // Replay feeds decoded audio through the same detector, recognition, and translation.
    // On a finite input, finish work already queued instead of treating EOF as a user stop.
    internal async Task Run(Action<ListenCapture.Samples,CancellationToken> input,Action<int,double,double,string> boundary,
        Action<int,byte[]> replayClip=null) {
        var token=stop.Token;
        try {
            var worker=Task.Run(()=>Recognize(token));
            var translator=Task.Run(()=>Translate(token));
            StopOnWorkerFailure(worker);
            StopOnWorkerFailure(translator);
            Exception captureError=null;
            try {await Task.Run(()=>{
                if(input==null) Capture(token);
                else CaptureSamples(input,token,boundary,true,replayClip);
            }).ConfigureAwait(false);}
            catch(Exception ex) {captureError=ex;}
            if(input==null||captureError!=null) Stop();
            else queue.CompleteAdding();
            await Task.WhenAll(worker,translator).ConfigureAwait(false);
            if(captureError!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captureError).Throw();
        } finally {
            if(turnReview!=null) turnReview.Dispose();
            lock(speakerLifetime) if(speakerModel!=null) speakerModel.Dispose();
            if(contextApi!=null) contextApi.Dispose();
            if(overflowApi!=null) overflowApi.Dispose();
            queue.Dispose();
            translations.Dispose();
            lock(lifetime) {disposed=true;stop.Dispose();}
        }
    }
    void StopOnWorkerFailure(Task worker) {
        worker.ContinueWith(t=>Stop(),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    }
    void Enqueue(byte[] wave,bool overlap,int stream,ListenOriginalClip original) {
        lock(retryGate) {
            var clip=new Clip(wave,overlap,++nextClip,stream,original,Volatile.Read(ref target));
            if(!queue.TryAdd(clip)) {
                Clip older;
                if(queue.TryTake(out older)&&measure!=null) measure(older.Number,"recognition_queue_full",older.Age);
                queue.TryAdd(clip);
            }
            // A blank result can be retried during a gap. Once new audio is
            // waiting, the next real utterance needs the recognition slot.
            if(idleRetry!=null) idleRetry.Cancel();
        }
    }
    internal static void FollowSource(Settings settings,ListenSignal signal,
        Action<int,string,CancellationToken> connect,CancellationToken token) {
        if(settings.ListenMode=="device") {ConnectSource(0,settings.ListenDevice,signal,connect,token);return;}
        string name=settings.ListenMode=="vrchat"?"VRChat":settings.ListenProcess;
        while(!token.IsCancellationRequested) {
            int pid=ListenCapture.FindProcess(name);
            if(pid==0) {
                signal.Reset(ListenSignalPhase.Waiting);
                token.WaitHandle.WaitOne(600);
                continue;
            }
            Process process;
            try {process=Process.GetProcessById(pid);} catch(ArgumentException) {continue;}
            using(process)
            using(var lost=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                EventHandler exited=(s,e)=>{try {lost.Cancel();}catch(ObjectDisposedException) {}};
                process.Exited+=exited;
                try {
                    process.EnableRaisingEvents=true;
                    if(!process.HasExited) {
                        ConnectSource(pid,null,signal,connect,lost.Token);
                    }
                } catch(Exception) {
                    if(!lost.IsCancellationRequested) throw;
                } finally {process.Exited-=exited;}
            }
        }
    }
    // Reopen only the original endpoint or the still-running process. Never
    // substitute the default device, and never retry a permission failure.
    static readonly int[] ReopenDelay={250,750,1500,2500};
    static bool AudioSourceInterrupted(int error) {
        return error==unchecked((int)0x88890004)|| // AUDCLNT_E_DEVICE_INVALIDATED
            error==unchecked((int)0x88890026)||    // AUDCLNT_E_RESOURCES_INVALIDATED
            error==unchecked((int)0x88890010)||    // AUDCLNT_E_SERVICE_NOT_RUNNING
            error==unchecked((int)0x80070490);     // endpoint temporarily missing
    }
    static void ConnectSource(int pid,string device,ListenSignal signal,Action<int,string,CancellationToken> connect,CancellationToken token) {
        int attempt=0;
        while(!token.IsCancellationRequested) {
            signal.Reset(ListenSignalPhase.Connecting);
            long start=Stopwatch.GetTimestamp();
            try {connect(pid,device,token);return;}
            catch(Exception error) {
                if(token.IsCancellationRequested)return;
                if(!AudioSourceInterrupted(error.HResult))throw;
                int level;bool heard;
                bool connected=signal.Read(out level,out heard)==ListenSignalPhase.Connected;
                // A stale device selected at startup should report immediately. During
                // a reset Windows may temporarily remove a previously active endpoint.
                if(!connected&&attempt==0&&error.HResult==unchecked((int)0x80070490))throw;
                if(connected&&Stopwatch.GetTimestamp()-start>=10L*Stopwatch.Frequency)attempt=0;
                if(attempt>=ReopenDelay.Length)throw;
                signal.Reset(ListenSignalPhase.Connecting);
                if(token.WaitHandle.WaitOne(ReopenDelay[attempt++]))return;
            }
        }
    }
    void Capture(CancellationToken token) {
        FollowSource(settings,Signal,(pid,device,ct)=>CaptureSamples(
            (samples,end)=>ListenCapture.Run(pid,device,(buffer,frames,rate)=>{
                Signal.Observe(buffer,frames);
                if(reference!=null)reference(buffer,frames,rate);
                samples(buffer,frames,rate);
            },()=>Signal.Reset(ListenSignalPhase.Connected),end),ct),token);
    }
    void CaptureSamples(Action<ListenCapture.Samples,CancellationToken> input,CancellationToken token,
        Action<int,double,double,string> boundary=null,bool finish=false,Action<int,byte[]> replayClip=null) {
        ListenVad detector;
        try {detector=new ListenVad();}
        catch(Exception ex) {throw new InvalidOperationException(ui.Get("listenDetectorError"),ex);}
        using(var vad=detector) {
            ListenSpeechEnhancer enhancement=null;
            try {enhancement=new ListenSpeechEnhancer();}
            catch(InvalidOperationException) {}
            catch(System.ComponentModel.Win32Exception) {}
            catch(System.IO.IOException) {}
            using(enhancement) {
                int stream=Interlocked.Increment(ref captureStream);
                var splitter=new ListenSegments((wave,overlap,originalWave)=>{
                    if(token.IsCancellationRequested) return;
                    if(replayClip!=null) replayClip(nextClip+1,wave);
                    Enqueue(wave,overlap,stream,originalWave);
                },vad.Evaluate,
                    boundary==null?(Action<double,double,string>)null:(at,pause,reason)=>boundary(nextClip+1,at,pause,reason),enhancement,
                    settings.ListenSpeakers?(Func<float[],float[],bool>)ChangesSpeaker:null,true,
                    turnReview==null?(Func<float[],int,bool>)null:turnReview.SameSpeaker);
                input(splitter.Feed,token);
                if(finish&&!token.IsCancellationRequested)splitter.Finish();
            }
        }
    }
    async Task Recognize(CancellationToken token) {
        string prior=null;
        Clip previous=null;
        byte[] previousInput=null;
        Task contextWork=Task.FromResult(0);
        try {
            foreach(var clip in queue.GetConsumingEnumerable(token)) {
                if(clip.Age>MaxQueueAgeSeconds) {
                    if(measure!=null) measure(clip.Number,"recognition_queue_expired",clip.Age);
                    continue;
                }
                try {
                    string original;
                    byte[] primary=clip.Wave;
                    bool firstPass=false;
                    double began=clip.Age;
                    if(measure!=null) measure(clip.Number,"recognition_queue",began);
                    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        timeout.CancelAfter(12000);
                        var raw=clip.Original==null||clip.Original.NeedsContext?null:clip.Original.Wave;
                        bool originalFirst=source==null&&clip.Original!=null&&clip.Original.PreferInAuto;
                        if(originalFirst&&measure!=null) measure(clip.Number,"recognition_original_input",clip.Age);
                        if(originalFirst) primary=raw;
                        original=await api.Transcribe(settings,primary,ui,timeout.Token,source,allowEmpty:true).ConfigureAwait(false);
                        bool mismatch=original.Length!=0&&source!=null&&!Api.CouldBeListeningLanguage(original,source);
                        firstPass=original.Length!=0&&!mismatch;
                        if(queue.Count==0&&clip.Age<2) {
                            if(contextWork.IsCompleted&&source==null&&original.Length==0&&
                                CanUseContext(clip,previous,previousInput,prior)) {
                                await contextWork.ConfigureAwait(false);
                                var context=prior;
                                var input=previousInput;
                                contextWork=Task.Run(()=>RecoverWithContext(clip,input,context,token));
                                continue;
                            }
                            var retry=RecognitionRetryWave(clip.Wave,raw,original.Length==0,mismatch);
                            if(retry!=null) {
                                string recovered=await RetryRecognition(clip,retry,retry==raw,timeout.Token).ConfigureAwait(false);
                                if(recovered.Length>0) original=recovered;
                            }
                        }
                    }
                    if(measure!=null) measure(clip.Number,original.Length==0?"recognition_empty":"recognition_request",
                        original.Length==0?clip.Age:clip.Age-began);
                    if(original.Length==0) continue;
                    if(!Api.CouldBeListeningLanguage(original,source)) {
                        if(measure!=null) measure(clip.Number,"language_script_mismatch",clip.Age);
                        if(measure!=null) measure(clip.Number,"language_filtered",clip.Age);
                        continue;
                    }
                    if(clip.Overlap&&previous!=null&&previous.Number==clip.Number-1) original=RemoveOverlap(prior,original);
                    prior=original;previous=clip;previousInput=firstPass&&!clip.Overlap?primary:null;
                    if(String.IsNullOrWhiteSpace(original)) continue;
                    token.ThrowIfCancellationRequested();
                    var line=new Line(clip.Number,clip.ReceivedAt,original,clip.Age,clip.Target,sourceLanguage:source==null?"":source.Code);
                    var speaker=StartSpeakerAnalysis(clip,token);
                    if(source==null) line=PublishOriginal(line,speaker,token);
                    var job=new TranslationJob(clip,line,speaker);
                    if(!translations.TryAdd(job)) {
                        TranslationJob old;
                        if(translations.TryTake(out old)) InterruptTranslation(old,"translation_queue_full");
                        translations.TryAdd(job);
                    }
                } catch(Exception ex) {
                    if(token.IsCancellationRequested) break;
                    bool empty=ex is InvalidOperationException&&ex.Message==ui.Get("noTranscript");
                    if(measure!=null) measure(clip.Number,empty?"recognition_empty":"recognition_failed",clip.Age);
                    if(ex is ApiResponseException) {
                        state(ui.Get("listenApiFailed",ex.Message));
                        if(token.WaitHandle.WaitOne(2800)) break;
                    } else if(!empty) state(ui.Get("listenApiFailed",ui.Get("listenRequestFailed")));
                }
            }
        } catch(OperationCanceledException) {if(!token.IsCancellationRequested) throw;}
        finally {
            translations.CompleteAdding();
            contextWork.GetAwaiter().GetResult();
            lastSpeaker.GetAwaiter().GetResult();
        }
    }
    Line PublishOriginal(Line line,Task<int> speaker,CancellationToken token) {
        bool ready=speaker.IsCompleted;
        line=line.WithSpeaker(ready?speaker.Result:ListenSpeakers.Unknown);
        display(line);
        if(!ready&&identify!=null) CompleteSpeakerAnalysis(line.Number,speaker,token);
        return line;
    }
    Task<int> StartSpeakerAnalysis(Clip clip,CancellationToken token) {
        if(!settings.ListenSpeakers||identify==null) return Task.FromResult(ListenSpeakers.Disabled);
        if(Interlocked.Increment(ref pendingSpeakers)>4) {
            Interlocked.Decrement(ref pendingSpeakers);
            return Task.FromResult(ListenSpeakers.Unknown);
        }
        lastSpeaker=lastSpeaker.ContinueWith(previous=>{
            try {
                if(token.IsCancellationRequested) return ListenSpeakers.Unknown;
                var model=GetSpeakerModel();
                if(model==null) return ListenSpeakers.Unknown;
                double began=clip.Age;
                int speaker=model.IdentifyTurn(clip.Wave,turnReview);
                if(measure!=null) measure(clip.Number,"speaker_analysis",clip.Age-began);
                return speaker;
            } catch(Exception) {
                lock(speakerLifetime) speakerFailed=true;
                if(measure!=null) measure(clip.Number,"speaker_unavailable",clip.Age);
                return ListenSpeakers.Unknown;
            } finally {Interlocked.Decrement(ref pendingSpeakers);}
        },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
        return lastSpeaker;
    }
    ListenSpeakers GetSpeakerModel() {
        lock(speakerLifetime) {
            if(speakerFailed) return null;
            try {
                if(speakerModel==null) speakerModel=new ListenSpeakers();
                return speakerModel;
            } catch(Exception) {
                speakerFailed=true;
                return null;
            }
        }
    }
    bool ChangesSpeaker(float[] before,float[] after) {
        try {
            var model=GetSpeakerModel();
            return model!=null&&model.Changes(before,after);
        } catch(Exception) {
            lock(speakerLifetime) speakerFailed=true;
            return false;
        }
    }
    async void CompleteSpeakerAnalysis(int number,Task<int> result,CancellationToken token) {
        int speaker=await result.ConfigureAwait(false);
        if(speaker!=ListenSpeakers.Unknown&&!token.IsCancellationRequested) identify(number,speaker);
    }
    internal static byte[] RecognitionRetryWave(byte[] enhanced,byte[] original,bool empty,bool mismatch) {
        if(mismatch) return original;
        if(!empty) return null;
        return enhanced.Length>=WaveHeaderSize+PcmBytesPerSecond?enhanced:original;
    }
    static bool CanUseContext(Clip clip,Clip previous,byte[] previousInput,string text) {
        return clip.Original!=null&&clip.Original.NeedsContext&&!clip.Overlap&&previous!=null&&
            clip.Number==previous.Number+1&&clip.Stream==previous.Stream&&
            (clip.Time-previous.Time)/(double)Stopwatch.Frequency<=2.25&&previousInput!=null&&
            previousInput.Length<=WaveHeaderSize+PcmBytesPerSecond*9/2&&
            IsLatinContext(text)&&contextualWords.Matches(text).Count>=4;
    }
    static bool IsLatinContext(string text) {
        if(String.IsNullOrWhiteSpace(text)) return false;
        foreach(char c in text) if(c>127&&Char.IsLetter(c)) return false;
        return true;
    }
    internal static byte[] JoinRecognitionContext(byte[] previous,byte[] current) {
        const int pause=PcmBytesPerSecond*280/1000,tail=PcmBytesPerSecond/2;
        int left=previous.Length-WaveHeaderSize,right=current.Length-WaveHeaderSize;
        var pcm=new byte[left+pause+right+tail];
        Buffer.BlockCopy(previous,WaveHeaderSize,pcm,0,left);
        Buffer.BlockCopy(current,WaveHeaderSize,pcm,left+pause,right);
        return Recorder.Wav(pcm,ListenSegments.SampleRate);
    }
    internal static string ReadNewContextText(string previous,string result) {
        if(!IsLatinContext(previous)||!IsLatinContext(result)) return "";
        var expected=contextualWords.Matches(previous.Replace('’','\''));
        var actual=contextualWords.Matches(result.Replace('’','\''));
        if(expected.Count<4||actual.Count<=expected.Count||actual.Count-expected.Count>12) return "";
        for(int i=0;i<expected.Count;i++)
            if(!String.Equals(expected[i].Value,actual[i].Value,StringComparison.OrdinalIgnoreCase)) return "";
        return result.Substring(actual[expected.Count].Index).Trim();
    }
    async Task RecoverWithContext(Clip clip,byte[] previousInput,string context,CancellationToken token) {
        double began=clip.Age;
        string original="";
        double decoded=0;
        try {
            if(token.IsCancellationRequested||clip.Stream!=Volatile.Read(ref captureStream)) return;
            // Use a separate connection pool so this retry cannot occupy a live request slot.
            var service=contextApiOverride??(api.DefaultTransport?(contextApi??(contextApi=new Api())):api);
            using(var recognition=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                recognition.CancelAfter(1500);
                if(measure!=null) measure(clip.Number,"recognition_retry_context",clip.Age);
                var wave=JoinRecognitionContext(previousInput,clip.Original.Wave);
                var combined=await service.Transcribe(settings,wave,ui,recognition.Token,allowEmpty:true).ConfigureAwait(false);
                original=ReadNewContextText(context,combined);
            }
            if(original.Length==0) return;
            decoded=clip.Age;
            if(measure!=null) measure(clip.Number,"recognition_recovered",decoded);
            string translation="";
            LineState lineState=LineState.Failed;
            try {
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    deadline.CancelAfter(4000);
                    translation=await service.TranslateIncoming(settings,original,clip.Target,ui,deadline.Token,null,
                        Volatile.Read(ref translationConditions),Volatile.Read(ref glossaries)).ConfigureAwait(false)??"";
                    lineState=String.IsNullOrWhiteSpace(translation)?LineState.NoTranslation:LineState.Translated;
                }
            } catch(Exception) {if(token.IsCancellationRequested) return;}
            lock(retryGate) {
                if(token.IsCancellationRequested||clip.Stream!=Volatile.Read(ref captureStream)) return;
                bool historyOnly=clip.Number<nextClip;
                if(!historyOnly) lastLiveTranslation=Math.Max(lastLiveTranslation,clip.Number);
                if(measure!=null) measure(clip.Number,historyOnly?"recognition_context_history":"recognition_context_live",clip.Age);
                display(new Line(clip.Number,clip.ReceivedAt,original,decoded,clip.Target,translation,clip.Age,lineState,
                    settings.ListenSpeakers?ListenSpeakers.Unknown:ListenSpeakers.Disabled,recovered:true,historyOnly:historyOnly));
            }
        } catch(Exception) {
            if(!token.IsCancellationRequested&&measure!=null) measure(clip.Number,"recognition_retry_failed",clip.Age);
        } finally {
            if(!token.IsCancellationRequested&&measure!=null) measure(clip.Number,
                original.Length==0?"recognition_empty":"recognition_request",original.Length==0?clip.Age:decoded-began);
        }
    }
    async Task<string> RetryRecognition(Clip clip,byte[] wave,bool usingOriginal,CancellationToken token) {
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token)) {
            lock(retryGate) {
                if(queue.Count!=0||token.IsCancellationRequested) return "";
                idleRetry=budget;
            }
            try {
                if(measure!=null) measure(clip.Number,"recognition_retry",clip.Age);
                if(usingOriginal&&measure!=null) measure(clip.Number,"recognition_retry_original",clip.Age);
                budget.CancelAfter(1500);
                string result=await api.Transcribe(settings,PadRecognitionWave(wave),ui,budget.Token,source,
                    allowEmpty:true).ConfigureAwait(false);
                if(result.Length!=0&&!Api.CouldBeListeningLanguage(result,source)) return "";
                if(result.Length>0&&measure!=null) measure(clip.Number,"recognition_recovered",clip.Age);
                return result;
            } catch(OperationCanceledException) {
                token.ThrowIfCancellationRequested();
                if(measure!=null) measure(clip.Number,queue.Count==0?"recognition_retry_failed":"recognition_retry_yielded",clip.Age);
                return "";
            } catch(Exception) {
                token.ThrowIfCancellationRequested();
                if(measure!=null) measure(clip.Number,"recognition_retry_failed",clip.Age);
                return "";
            } finally {
                lock(retryGate) idleRetry=null;
            }
        }
    }
    internal static byte[] PadRecognitionWave(byte[] wave) {
        const int leading=PcmBytesPerSecond*300/1000, trailing=PcmBytesPerSecond*500/1000;
        int size=wave.Length-WaveHeaderSize;
        var pcm=new byte[leading+size+trailing];
        Buffer.BlockCopy(wave,WaveHeaderSize,pcm,leading,size);
        return Recorder.Wav(pcm,ListenSegments.SampleRate);
    }
    void InterruptTranslation(TranslationJob job,string reason) {
        double age=job.Clip.Age;
        if(measure!=null) measure(job.Clip.Number,reason,age-job.Line.DecodeSeconds);
        if(source==null) display(job.Line.WithResult("",age,LineState.Interrupted));
    }
    // Keep the normal path serial. Only a stalled incoming translation can open a
    // second slot. Recognition, retries and outgoing replies retain their own order.
    const int SlowTranslationMs=500;
    async Task Translate(CancellationToken token) {
        Task done=Task.FromResult(0);
        var slots=new[]{done,done};
        var starts=new long[2];
        try {
            foreach(var job in translations.GetConsumingEnumerable(token)) {
                int busy=slots[0].IsCompleted?1:0;
                if(!slots[busy].IsCompleted) {
                    int remaining=SlowTranslationMs-(int)((Stopwatch.GetTimestamp()-starts[busy])*1000/Stopwatch.Frequency);
                    if(remaining>0) await Task.WhenAny(slots[busy],Task.Delay(remaining,token)).ConfigureAwait(false);
                }
                // A rate-limit response pauses dispatch for both slots, including a
                // queued job that was already waiting for the other request.
                long pause;
                while((pause=Interlocked.Read(ref translationResumeAt)-Stopwatch.GetTimestamp())>0)
                    await Task.Delay((int)(pause*1000/Stopwatch.Frequency)+1,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(job.Clip.Age-job.Line.DecodeSeconds>MaxQueueAgeSeconds||job.Clip.Stream!=Volatile.Read(ref captureStream)) {
                    InterruptTranslation(job,"translation_queue_expired");continue;
                }
                int slot=slots[0].IsCompleted?0:1;
                await slots[slot].ConfigureAwait(false);
                // Separate connection group on Framework so a slow request and its
                // successor cannot both occupy the recognizer's two HTTP connections.
                Api client=slot==0||!api.DefaultTransport?api:(overflowApi??(overflowApi=new Api()));
                starts[slot]=Stopwatch.GetTimestamp();
                slots[slot]=TranslateOne(job,client,token);
                if(!slots[0].IsCompleted&&!slots[1].IsCompleted)
                    await Task.WhenAny(slots).ConfigureAwait(false);
            }
        } catch(OperationCanceledException) {if(!token.IsCancellationRequested) throw;}
        await Task.WhenAll(slots).ConfigureAwait(false);
    }
    async Task TranslateOne(TranslationJob job,Api client,CancellationToken token) {
        double began=job.Clip.Age;
        try {
            if(measure!=null) measure(job.Clip.Number,"translation_queue",began-job.Line.DecodeSeconds);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(12000);
                var translation=await client.TranslateIncomingChecked(settings,job.Line.Original,job.Line.Target,ui,timeout.Token,source,
                    Volatile.Read(ref translationConditions),Volatile.Read(ref glossaries),
                    measure==null?null:(Action<string>)(reason=>measure(job.Clip.Number,reason,job.Clip.Age))).ConfigureAwait(false);
                if(translation==null) {
                    if(measure!=null) measure(job.Clip.Number,"language_filtered",job.Clip.Age);
                    return;
                }
                if(measure!=null) measure(job.Clip.Number,"translation_request",job.Clip.Age-began);
                if(measure!=null&&String.IsNullOrWhiteSpace(translation)) measure(job.Clip.Number,"translation_empty",job.Clip.Age);
                lock(retryGate) {
                    if(token.IsCancellationRequested) return;
                    var line=job.Line;
                    if(line.Number<lastLiveTranslation||job.Clip.Stream!=Volatile.Read(ref captureStream)) line=line.ForHistory();
                    else lastLiveTranslation=line.Number;
                    if(source!=null) line=PublishOriginal(line,job.Speaker,token);
                    if(!token.IsCancellationRequested) display(line.WithResult(translation,job.Clip.Age,String.IsNullOrWhiteSpace(translation)?
                        LineState.NoTranslation:LineState.Translated));
                }
            }
        } catch(Exception ex) {
            if(token.IsCancellationRequested) return;
            if(ex is ApiResponseException)
                Interlocked.Exchange(ref translationResumeAt,Stopwatch.GetTimestamp()+Stopwatch.Frequency*28/10);
            lock(retryGate) {
                if(token.IsCancellationRequested) return;
                var line=job.Line;
                if(line.Number<lastLiveTranslation||job.Clip.Stream!=Volatile.Read(ref captureStream)) line=line.ForHistory();
                if(source==null) display(line.WithResult("",job.Clip.Age,LineState.Failed));
                if(!line.HistoryOnly) state(ui.Get("listenApiFailed",ex is ApiResponseException?ex.Message:ui.Get("listenRequestFailed")));
            }
        }
    }
    internal static string RemoveOverlap(string prior,string next) {
        if(String.IsNullOrEmpty(prior)||String.IsNullOrEmpty(next)) return next;
        string tail=prior.TrimEnd(' ','.',',','?','!','。','、','？','！');
        for(int size=Math.Min(9,Math.Min(tail.Length,next.Length-1));size>=2;size--) {
            if(String.Compare(tail,tail.Length-size,next,0,size,StringComparison.OrdinalIgnoreCase)!=0) continue;
            bool latin=Char.IsLetterOrDigit(next[0])&&next[0]<0x0250;
            if(latin&&(tail.Length>size&&Char.IsLetterOrDigit(tail[tail.Length-size-1])||Char.IsLetterOrDigit(next[size]))) continue;
            return next.Substring(size).TrimStart(' ','.',',','?','!','。','、','？','！');
        }
        return next;
    }
}
}
