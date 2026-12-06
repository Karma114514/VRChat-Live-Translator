using System;
using System.Collections.Concurrent;
using System.Diagnostics;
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
        internal Line(int number,DateTime receivedAt,string original,double decode,PairLanguage target,
            string translation="",double total=0,LineState state=LineState.Pending,int speaker=ListenSpeakers.Disabled,string alias="",string sourceLanguage="") {
            Number=number;ReceivedAt=receivedAt;Original=original;Translation=translation;DecodeSeconds=decode;
            TotalSeconds=total;Target=target;State=state;Speaker=speaker;SpeakerAlias=alias;
            SourceLanguage=sourceLanguage;
        }
        internal Line WithResult(string translation,double total,LineState state) {
            return new Line(Number,ReceivedAt,Original,DecodeSeconds,Target,translation,total,state,Speaker,SpeakerAlias,SourceLanguage);
        }
        internal Line WithSpeaker(int speaker,string alias="") {
            return new Line(Number,ReceivedAt,Original,DecodeSeconds,Target,Translation,TotalSeconds,State,speaker,alias,SourceLanguage);
        }
    }
    sealed class Clip {
        internal readonly byte[] Wave;
        internal readonly bool Overlap;
        internal readonly int Number;
        internal readonly long Time=Stopwatch.GetTimestamp();
        internal readonly DateTime ReceivedAt=DateTime.Now;
        internal Clip(byte[] wave,bool overlap,int number) {Wave=wave;Overlap=overlap;Number=number;}
        internal double Age {get {return (Stopwatch.GetTimestamp()-Time)/(double)Stopwatch.Frequency;}}
    }
    internal readonly ListenSignal Signal=new ListenSignal();
    readonly Settings settings;
    readonly PairLanguage target,source;
    readonly InterfaceText ui;
    readonly Api api;
    readonly Action<string> state;
    readonly Action<Line> display;
    readonly Action<int,string,double> measure;
    readonly Action<int,int> identify;
    readonly ListenCapture.Samples reference;
    ListenSpeakers speakerModel;
    bool speakerFailed;
    Task<int> lastSpeaker=Task.FromResult(ListenSpeakers.Unknown);
    int pendingSpeakers;
    PairCondition[] translationConditions;
    GlossaryCategory[] glossaries;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly BlockingCollection<Clip> queue=new BlockingCollection<Clip>(WaitingCapacity);
    readonly BlockingCollection<TranslationJob> translations=new BlockingCollection<TranslationJob>(WaitingCapacity);
    sealed class TranslationJob {
        internal readonly Clip Clip;
        internal readonly Line Line;
        internal readonly Task<int> Speaker;
        internal TranslationJob(Clip clip,Line line,Task<int> speaker) {Clip=clip;Line=line;Speaker=speaker;}
    }
    readonly object lifetime=new object();
    bool disposed;
    int nextClip;
    internal ListenSession(Settings settings,PairLanguage target,InterfaceText ui,Api api,Action<string> state,Action<Line> display,
        Action<int,string,double> measure=null,Action<int,int> identify=null,ListenCapture.Samples reference=null) {
        this.settings=settings;this.target=target;source=PairLanguage.ListenSource(settings.ListenSourceLanguage);
        this.ui=ui;this.api=api;this.state=state;this.display=display;this.measure=measure;this.identify=identify;
        this.reference=reference;
        translationConditions=PairCondition.Read(settings);
        glossaries=settings.ActiveGlossaries;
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
    internal async Task Run(Action<ListenCapture.Samples,CancellationToken> input,Action<int,double,double,string> boundary) {
        var token=stop.Token;
        try {
            var worker=Task.Run(()=>Recognize(token));
            var translator=Task.Run(()=>Translate(token));
            StopOnWorkerFailure(worker);
            StopOnWorkerFailure(translator);
            Exception captureError=null;
            try {await Task.Run(()=>{
                if(input==null) Capture(token);
                else CaptureSamples(input,token,boundary,true);
            }).ConfigureAwait(false);}
            catch(Exception ex) {captureError=ex;}
            if(input==null||captureError!=null) Stop();
            else queue.CompleteAdding();
            await Task.WhenAll(worker,translator).ConfigureAwait(false);
            if(captureError!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captureError).Throw();
        } finally {
            queue.Dispose();
            translations.Dispose();
            lock(lifetime) {disposed=true;stop.Dispose();}
        }
    }
    void StopOnWorkerFailure(Task worker) {
        worker.ContinueWith(t=>Stop(),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    }
    void Enqueue(byte[] wave,bool overlap) {
        var clip=new Clip(wave,overlap,++nextClip);
        if(queue.TryAdd(clip)) return;
        Clip older;
        if(queue.TryTake(out older)&&measure!=null) measure(older.Number,"recognition_queue_full",older.Age);
        queue.TryAdd(clip);
    }
    internal static void FollowSource(Settings settings,ListenSignal signal,
        Action<int,string,CancellationToken> connect,CancellationToken token) {
        if(settings.ListenMode=="device") {connect(0,settings.ListenDevice,token);return;}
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
                        signal.Reset(ListenSignalPhase.Connecting);
                        connect(pid,null,lost.Token);
                    }
                } catch(Exception) {
                    if(!lost.IsCancellationRequested) throw;
                } finally {process.Exited-=exited;}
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
        Action<int,double,double,string> boundary=null,bool finish=false) {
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
                var splitter=new ListenSegments((wave,overlap)=>{if(!token.IsCancellationRequested) Enqueue(wave,overlap);},vad.Evaluate,
                    boundary==null?(Action<double,double,string>)null:(at,pause,reason)=>boundary(nextClip+1,at,pause,reason),enhancement);
                input(splitter.Feed,token);
                if(finish&&!token.IsCancellationRequested)splitter.Finish();
            }
        }
    }
    async Task Recognize(CancellationToken token) {
        string prior=null;
        int previous=0;
        try {
            foreach(var clip in queue.GetConsumingEnumerable(token)) {
                if(clip.Age>MaxQueueAgeSeconds) {
                    if(measure!=null) measure(clip.Number,"recognition_queue_expired",clip.Age);
                    continue;
                }
                try {
                    string original;
                    double began=clip.Age;
                    if(measure!=null) measure(clip.Number,"recognition_queue",began);
                    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        timeout.CancelAfter(12000);
                        original=await api.Transcribe(settings,clip.Wave,ui,timeout.Token,source,allowEmpty:true).ConfigureAwait(false);
                        if(original.Length==0&&queue.Count==0&&clip.Age<2&&clip.Wave.Length>=WaveHeaderSize+PcmBytesPerSecond)
                            original=await RetryEmptyRecognition(clip,timeout.Token).ConfigureAwait(false);
                    }
                    if(measure!=null) measure(clip.Number,original.Length==0?"recognition_empty":"recognition_request",
                        original.Length==0?clip.Age:clip.Age-began);
                    if(original.Length==0) continue;
                    if(!Api.CouldBeListeningLanguage(original,source)) {
                        if(measure!=null) measure(clip.Number,"language_filtered",clip.Age);
                        continue;
                    }
                    if(clip.Overlap&&previous==clip.Number-1) original=RemoveOverlap(prior,original);
                    prior=original;previous=clip.Number;
                    if(String.IsNullOrWhiteSpace(original)) continue;
                    token.ThrowIfCancellationRequested();
                    var line=new Line(clip.Number,clip.ReceivedAt,original,clip.Age,target,sourceLanguage:source==null?"":source.Code);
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
            lastSpeaker.GetAwaiter().GetResult();
            if(speakerModel!=null) speakerModel.Dispose();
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
                if(token.IsCancellationRequested||speakerFailed) return ListenSpeakers.Unknown;
                if(speakerModel==null) speakerModel=new ListenSpeakers();
                double began=clip.Age;
                int speaker=speakerModel.Identify(clip.Wave);
                if(measure!=null) measure(clip.Number,"speaker_analysis",clip.Age-began);
                return speaker;
            } catch(Exception) {
                speakerFailed=true;
                if(measure!=null) measure(clip.Number,"speaker_unavailable",clip.Age);
                return ListenSpeakers.Unknown;
            } finally {Interlocked.Decrement(ref pendingSpeakers);}
        },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
        return lastSpeaker;
    }
    async void CompleteSpeakerAnalysis(int number,Task<int> result,CancellationToken token) {
        int speaker=await result.ConfigureAwait(false);
        if(speaker!=ListenSpeakers.Unknown&&!token.IsCancellationRequested) identify(number,speaker);
    }
    async Task<string> RetryEmptyRecognition(Clip clip,CancellationToken token) {
        if(measure!=null) measure(clip.Number,"recognition_retry",clip.Age);
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token)) {
            budget.CancelAfter(1500);
            try {
                string result=await api.Transcribe(settings,PadRecognitionWave(clip.Wave),ui,budget.Token,source,
                    allowEmpty:true).ConfigureAwait(false);
                if(result.Length>0&&measure!=null) measure(clip.Number,"recognition_recovered",clip.Age);
                return result;
            } catch(Exception) {
                token.ThrowIfCancellationRequested();
                if(measure!=null) measure(clip.Number,"recognition_retry_failed",clip.Age);
                return "";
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
    async Task Translate(CancellationToken token) {
        try {
            foreach(var job in translations.GetConsumingEnumerable(token)) {
                double began=job.Clip.Age;
                if(began-job.Line.DecodeSeconds>MaxQueueAgeSeconds) {
                    InterruptTranslation(job,"translation_queue_expired");continue;
                }
                try {
                    if(measure!=null) measure(job.Clip.Number,"translation_queue",began-job.Line.DecodeSeconds);
                    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        timeout.CancelAfter(12000);
                        var translation=await api.TranslateIncoming(settings,job.Line.Original,target,ui,timeout.Token,source,
                            Volatile.Read(ref translationConditions),Volatile.Read(ref glossaries)).ConfigureAwait(false);
                        if(translation==null) {
                            if(measure!=null) measure(job.Clip.Number,"language_filtered",job.Clip.Age);
                            continue;
                        }
                        if(measure!=null) measure(job.Clip.Number,"translation_request",job.Clip.Age-began);
                        if(!token.IsCancellationRequested) {
                            var line=job.Line;
                            if(source!=null) line=PublishOriginal(line,job.Speaker,token);
                            display(line.WithResult(translation,job.Clip.Age,String.IsNullOrWhiteSpace(translation)?
                                LineState.NoTranslation:LineState.Translated));
                        }
                    }
                } catch(Exception ex) {
                    if(token.IsCancellationRequested) break;
                    if(source==null) display(job.Line.WithResult("",job.Clip.Age,LineState.Failed));
                    if(ex is ApiResponseException) {
                        state(ui.Get("listenApiFailed",ex.Message));
                        if(token.WaitHandle.WaitOne(2800)) break;
                    } else state(ui.Get("listenApiFailed",ui.Get("listenRequestFailed")));
                }
            }
        } catch(OperationCanceledException) {if(!token.IsCancellationRequested) throw;}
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
