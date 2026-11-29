using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AsyncStatus=Windows.Foundation.AsyncStatus;
using Windows.Foundation;
using Point=System.Drawing.Point;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace VrLanguage {
    internal sealed class JapaneseSpeech {
        string cachedText;
        EndpointSettings cachedEndpoint;
        readonly List<byte[]> cachedAudio=new List<byte[]>();

        public async Task PlayAsync(Api api,Settings settings,string text,CancellationToken token) {
            if(cachedText!=text||cachedEndpoint!=settings.Speech) {
                cachedText=text;
                cachedEndpoint=settings.Speech;
                cachedAudio.Clear();
            }
            int index=0;
            foreach(var part in SplitText(text)) {
                token.ThrowIfCancellationRequested();
                if(index==cachedAudio.Count) {
                    var wave=await api.SynthesizeJapanese(settings,part,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    cachedAudio.Add(wave);
                }
                await WavePlayback.PlayAsync(cachedAudio[index++],token).ConfigureAwait(false);
            }
        }

        internal static IEnumerable<string> SplitText(string text) {
            int offset=0;
            while(offset<text.Length) {
                int count=Math.Min(Api.OnlineSpeechMaxLength,text.Length-offset);
                if(offset+count<text.Length) {
                    int boundary=text.LastIndexOfAny(new[]{'。','？','！','\n','?','!'},offset+count-1,count);
                    if(boundary>=offset) count=boundary-offset+1;
                    else if(Char.IsHighSurrogate(text[offset+count-1])) count--;
                }
                string part=text.Substring(offset,count);
                if(!String.IsNullOrWhiteSpace(part)) yield return part;
                offset+=count;
            }
        }

    }

    internal static class WavePlayback {
        internal static async Task PlayAsync(byte[] wave,CancellationToken token) {
            using(var stream=new InMemoryRandomAccessStream()) {
                using(var output=stream.GetOutputStreamAt(0))
                using(var writer=new DataWriter(output)) {
                    writer.WriteBytes(wave);
                    var store=writer.StoreAsync();
                    try {
                        while(store.Status==AsyncStatus.Started)
                            await Task.Delay(15,token).ConfigureAwait(false);
                        if(store.GetResults()!=(uint)wave.Length)
                            throw new InvalidOperationException("朗读音频未能完整载入。");
                    } finally {
                        if(store.Status==AsyncStatus.Started) store.Cancel();
                        else store.Close();
                        writer.DetachStream();
                    }
                }
                stream.Seek(0);
                using(var source=MediaSource.CreateFromStream(stream,"audio/wav"))
                using(var player=new MediaPlayer()) {
                    player.CommandManager.IsEnabled=false;
                    var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    TypedEventHandler<MediaPlayer,object> ended=(sender,args)=>done.TrySetResult(true);
                    TypedEventHandler<MediaPlayer,MediaPlayerFailedEventArgs> failed=(sender,args)=>
                        done.TrySetException(new InvalidOperationException("音频播放失败，请检查 Windows 播放设备。"));
                    player.MediaEnded+=ended;
                    player.MediaFailed+=failed;
                    try {
                        using(token.Register(()=>done.TrySetCanceled())) {
                            token.ThrowIfCancellationRequested();
                            player.Source=source;
                            token.ThrowIfCancellationRequested();
                            player.Play();
                            await done.Task.ConfigureAwait(false);
                        }
                    } finally {
                        player.MediaEnded-=ended;
                        player.MediaFailed-=failed;
                    }
                }
            }
        }
    }

    internal sealed class SpeechButton : MotionButton {
        bool playing;
        public bool Playing {
            get {return playing;}
            set {
                if(playing==value) return;
                playing=value;
                Invalidate();
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var graphics=e.Graphics;
            var old=graphics.Save();
            try {
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                float unit=Math.Min(ClientSize.Width,ClientSize.Height)*0.025f;
                graphics.TranslateTransform(ClientSize.Width/2f,ClientSize.Height/2f);
                graphics.ScaleTransform(unit,unit);
                Color color=Enabled?Style.Text:Style.Muted;
                using(var pen=new Pen(color,1.55f)) {
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    UiGlyph.Draw(graphics,pen,playing?"stop":"read");
                }
            } finally {graphics.Restore(old);}
        }
    }
}
