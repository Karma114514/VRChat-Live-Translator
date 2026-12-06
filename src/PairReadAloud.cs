using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    const long ReadAloudCacheLimit=8*1024*1024;
    readonly Func<byte[],CancellationToken,Task> playWave;
    readonly SpeechButton[] speakers=new SpeechButton[2];
    readonly ColumnStyle[] speechColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    ReadAloudSession reading;
    ReadAloudCache cachedReadAloud;
    Task readingTail=Task.FromResult(false);

    sealed class ReadAloudSession {
        public readonly int Side;
        public readonly string Text;
        public readonly string Language;
        public readonly CancellationTokenSource Cancel=new CancellationTokenSource();

        public ReadAloudSession(int side,string text,string language) { Side=side; Text=text; Language=language; }
    }
    sealed class ReadAloudCache {
        public readonly string Text;
        public readonly string Language;
        public readonly List<byte[]> Audio;

        public ReadAloudCache(ReadAloudSession session,List<byte[]> audio) {
            Text=session.Text;
            Language=session.Language;
            Audio=audio;
        }
    }

    Button CreateSpeechButton(int side) {
        var button=new SpeechButton { Dock=DockStyle.Fill,Margin=new Padding(4,3,4,5),BackColor=Style.Panel,
            CornerRadius=8,
            ForeColor=Style.Text,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand };
        button.FlatAppearance.BorderColor=DesktopTheme.Current.Border;
        button.FlatAppearance.MouseOverBackColor=DesktopTheme.Current.Highlight;
        button.Click+=(s,e)=>ToggleReadAloud(side);
        speakers[side]=button;
        return button;
    }
    internal static bool StellaSupports(string code) {
        return code=="zh-Hans"||code=="zh-Hant"||code=="en"||code=="ja"||code=="ko";
    }
    void RefreshReadAloudActions() {
        if(resourcesDisposed) return;
        bool configured=QuickPresets.CanReuseDeepSeekKey(settings.Translation);
        for(int side=0;side<speakers.Length;side++) {
            var speaker=speakers[side];
            var language=EditorLanguage(side);
            bool available=configured&&StellaSupports(language.Code);
            bool active=reading!=null&&reading.Side==side;
            speaker.Visible=available;
            speechColumns[side].Width=available?48:0;
            speaker.Enabled=active||available&&!IsComposing()&&!String.IsNullOrWhiteSpace(editors[side].Text);
            speaker.Playing=active;
            Tooltip(speaker,active?ui.Get("stopReadAloud"):ui.Get("readLanguage",language.Name(ui)));
        }
    }
    void StopReadAloud() {
        var previous=reading;
        if(previous==null) return;
        reading=null;
        previous.Cancel.Cancel();
        RefreshReadAloudActions();
    }
    void ToggleReadAloud(int side) {
        if(reading!=null&&reading.Side==side) { StopReadAloud(); return; }
        var language=EditorLanguage(side);
        if(!speakers[side].Enabled||!StellaSupports(language.Code)||
            !QuickPresets.CanReuseDeepSeekKey(settings.Translation)) return;
        StopReadAloud();
        var next=new ReadAloudSession(side,editors[side].Text,language.Code);
        reading=next;
        RefreshReadAloudActions();
        readingTail=ReadAfter(readingTail,next,settings.Translation,ui);
    }
    async Task ReadAfter(Task previous,ReadAloudSession session,EndpointSettings translation,InterfaceText locale) {
        var token=session.Cancel.Token;
        try {
            // Wait for the previous player to release its audio before starting another.
            await previous;
            token.ThrowIfCancellationRequested();
            var cached=cachedReadAloud;
            if(cached!=null&&cached.Text==session.Text&&cached.Language==session.Language) {
                foreach(byte[] wave in cached.Audio) {
                    token.ThrowIfCancellationRequested();
                    await playWave(wave,token);
                }
                return;
            }
            string key;
            try { key=translation.Key(); }
            catch(InvalidOperationException) { ReportReadError(session,locale.Get("keyReadFailed")); return; }
            var profile=QuickPresets.DeepSeek(3,key);
            var audio=new List<byte[]>();
            long cachedBytes=0;
            foreach(string part in JapaneseSpeech.SplitText(session.Text)) {
                token.ThrowIfCancellationRequested();
                var wave=await api.SynthesizeSpeech(profile,part,locale,token);
                token.ThrowIfCancellationRequested();
                cachedBytes+=wave.Length;
                if(cachedBytes<=ReadAloudCacheLimit) audio.Add(wave);
                await playWave(wave,token);
            }
            token.ThrowIfCancellationRequested();
            if(cachedBytes<=ReadAloudCacheLimit) cachedReadAloud=new ReadAloudCache(session,audio);
        } catch(OperationCanceledException) {
        } catch(ApiResponseException ex) {
            ReportReadError(session,ex.Message);
        } catch(TimeoutException ex) {
            ReportReadError(session,ex.Message);
        } catch {
            ReportReadError(session,locale.Get("readFailed"));
        } finally {
            if(ReferenceEquals(reading,session)) {
                workspaceOutputQuietAt=vrConversationClock.ElapsedMilliseconds+350;
                reading=null;
                RefreshReadAloudActions();
            }
            session.Cancel.Dispose();
        }
    }
    void ReportReadError(ReadAloudSession session,string message) {
        if(!resourcesDisposed&&!IsDisposed&&ReferenceEquals(reading,session)) status.Text=message;
    }
}
}
