using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
internal sealed class VoiceIsolationException : InvalidOperationException {
    internal VoiceIsolationException() : base("The dedicated audio cable could not be reserved.") {}
    internal VoiceIsolationException(Exception inner) : base("The dedicated audio cable could not be reserved.",inner) {}
}
internal static partial class ListenCapture {
    internal static bool IsVirtualSendName(string name) {
        return new[]{"VB-Audio","Voicemeeter","Virtual Audio Cable","CABLE Input","CABLE Output","CABLE-A","CABLE-B","CABLE-C","CABLE-D",
                     "Stereo Mix","Waveout Mix","What U Hear","立体声混音","立體聲混音","ステレオ ミキサー","Sonar","Scream"}
            .Any(brand=>(name??"").IndexOf(brand,StringComparison.OrdinalIgnoreCase)>=0);
    }
    internal sealed class VoiceCableRoute {
        internal readonly Output Playback,Capture;
        internal readonly string Cable;
        internal VoiceCableRoute(Output playback,Output capture,string cable) {Playback=playback;Capture=capture;Cable=cable;}
    }
    internal static string CableKind(string name) {
        var marker=(name??"").LastIndexOf(" (VB-Audio ",StringComparison.OrdinalIgnoreCase);
        if(marker<0||!name.EndsWith(")",StringComparison.Ordinal)) return null;
        var adapter=name.Substring(marker+11,name.Length-marker-12);
        if(adapter.Equals("Virtual Cable",StringComparison.OrdinalIgnoreCase)) return "";
        for(char letter='A';letter<='D';letter++)
            if(adapter.Equals("Cable "+letter,StringComparison.OrdinalIgnoreCase)) return letter.ToString();
        return null;
    }
    internal static VoiceCableRoute[] VoiceRoutes() {
        var inputs=Endpoints(1,false);
        return Endpoints(0,false).GroupBy(output=>CableKind(output.Name))
            .Where(group=>group.Key!=null&&group.Count()==1).Select(group=>{
                var matches=inputs.Where(input=>CableKind(input.Name)==group.Key).ToArray();
                return matches.Length==1?new VoiceCableRoute(group.Single(),matches[0],group.Key):null;
            }).Where(route=>route!=null).ToArray();
    }
    internal static Output[] VoiceOutputs() {return VoiceRoutes().Select(route=>route.Playback).ToArray();}
    internal static string[] AudioDefaults() {
        var defaults=new string[6];
        var enumerator=NewEnumerator();
        try {
            for(int i=0;i<defaults.Length;i++) {
                IMMDevice device=null;
                try {
                    var result=enumerator.GetDefaultAudioEndpoint(i/3,i%3,out device);
                    if(result==unchecked((int)0x80070490)) continue; // No default for this role.
                    Check(result);
                    Check(device.GetId(out defaults[i]));
                } finally {Release(device);}
            }
        } finally {Release(enumerator);}
        return defaults;
    }
    internal static string EndpointName(string id) {
        if(String.IsNullOrEmpty(id)) return null;
        var enumerator=NewEnumerator();
        IMMDevice device=null;
        try {return enumerator.GetDevice(id,out device)>=0?DeviceName(device):null;}
        finally {Release(device);Release(enumerator);}
    }
    internal static void RestoreCableDefaults(string[] previous,VoiceCableRoute standard) {
        if(previous==null||previous.Length!=6) return;
        var current=AudioDefaults();
        IPolicyConfig policy=null;
        try {
            for(int i=0;i<current.Length;i++) {
                string cable=i<3?standard.Playback.Id:standard.Capture.Id;
                if(current[i]!=cable||String.IsNullOrEmpty(previous[i])||previous[i]==cable) continue;
                if(!Endpoints(i/3,false).Any(endpoint=>endpoint.Id==previous[i])) continue;
                if(policy==null) policy=(IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(
                    new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"),true));
                Check(policy.SetDefaultEndpoint(previous[i],i%3));
            }
        } finally {Release(policy);}
    }
    internal static bool VoiceRouteIsolated(VoiceCableRoute route) {
        // The recording end may already be someone's chosen system microphone;
        // it is the playback default that would feed unrelated PC audio into it.
        return !AudioDefaults().Take(3).Contains(route.Playback.Id);
    }
    internal static bool VoiceRouteAvailable(string id) {
        if(String.IsNullOrEmpty(id)) return false;
        try {return VoiceOutputs().Any(output=>output.Id==id);}
        catch(COMException) {return false;}
    }
    internal static Task PlayToVoiceOutput(string id,byte[] wave,Action playing,CancellationToken token) {
        return Task.Run(()=>RenderVoice(id,wave,playing,token),token);
    }
    static void RenderVoice(string id,byte[] wave,Action playing,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var route=VoiceRoutes().FirstOrDefault(candidate=>candidate.Playback.Id==id);
        if(route==null||!VoiceRouteIsolated(route)) throw new InvalidOperationException("The cable is unavailable or is a Windows default.");
        int rate,offset,length;
        ReadVoiceWave(wave,out rate,out offset,out length);
        IAudioClient client=null;
        IAudioRenderClient render=null;
        bool started=false;
        using(var ready=new AutoResetEvent(false)) {
            try {
                WaveFormat format;
                client=OpenExclusiveVoice(id,rate,out format);
                var pcm=VoicePcm(wave,offset,length,rate,format.Rate,format.Channels);
                token.ThrowIfCancellationRequested();
                uint capacity;
                Check(client.GetBufferSize(out capacity));
                if(capacity==0) throw new InvalidOperationException("No audio output buffer.");
                Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
                object service;
                var iid=typeof(IAudioRenderClient).GUID;
                Check(client.GetService(ref iid,out service));
                render=(IAudioRenderClient)service;
                var packet=new byte[checked((int)capacity*format.Align)];
                var waits=new WaitHandle[]{token.WaitHandle,ready};
                int cursor=0;
                int period=(int)Math.Ceiling(capacity*1000.0/format.Rate);
                var scopeCheck=Stopwatch.StartNew();
                while(cursor<pcm.Length) {
                    token.ThrowIfCancellationRequested();
                    if(started) WaitForVoiceBuffer(waits,token);
                    if(!started||scopeCheck.ElapsedMilliseconds>=350) {
                        if(!VoiceRouteIsolated(route)) throw new VoiceIsolationException();
                        scopeCheck.Restart();
                    }
                    int copied=Math.Min(packet.Length,pcm.Length-cursor);
                    Buffer.BlockCopy(pcm,cursor,packet,0,copied);
                    if(copied<packet.Length) Array.Clear(packet,copied,packet.Length-copied);
                    WriteVoicePacket(render,capacity,packet);
                    cursor+=copied;
                    if(!started) {
                        token.ThrowIfCancellationRequested();
                        Check(client.Start());started=true;
                        if(playing!=null) playing();
                    }
                }
                WaitForVoiceBuffer(waits,token);
                WriteVoicePacket(render,capacity,null);
                if(token.WaitHandle.WaitOne(period)) token.ThrowIfCancellationRequested();
            } finally {
                if(started) client.Stop();
                Release(render);Release(client);
            }
        }
    }

    static void WaitForVoiceBuffer(WaitHandle[] waits,CancellationToken token) {
        if(WaitHandle.WaitAny(waits,1800)!=1) {
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("The audio cable stopped accepting playback buffers.");
        }
    }

    static void WriteVoicePacket(IAudioRenderClient render,uint capacity,byte[] packet) {
        IntPtr data;
        Check(render.GetBuffer(capacity,out data));
        try {if(packet!=null) Marshal.Copy(packet,0,data,packet.Length);}
        finally {Check(render.ReleaseBuffer(capacity,packet==null?2u:0u));}
    }

    static IAudioClient OpenExclusiveVoice(string id,int sourceRate,out WaveFormat format) {
        const int exclusive=1;
        const int unsupportedFormat=unchecked((int)0x88890008);
        format=default(WaveFormat);
        IAudioClient client=null;
        IntPtr pointer=Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WaveFormat)));
        try {
            CheckVoiceCableSessions(id);
            client=OpenOutput(id);
            foreach(int rate in new[]{sourceRate,48000,44100}.Distinct()) {
                foreach(ushort channels in new ushort[]{1,2}) {
                    ushort align=(ushort)(channels*2);
                    format=new WaveFormat {Tag=1,Channels=channels,Rate=rate,BytesPerSecond=rate*align,Align=align,Bits=16};
                    Marshal.StructureToPtr(format,pointer,false);
                    IntPtr closest;
                    int result=client.IsFormatSupported(exclusive,pointer,out closest);
                    if(closest!=IntPtr.Zero) Marshal.FreeCoTaskMem(closest);
                    if(result!=0) {
                        if(result!=unsupportedFormat) Check(result);
                        continue;
                    }
                    long normal,minimum;
                    Check(client.GetDevicePeriod(out normal,out minimum));
                    long period=Math.Max(400000,minimum);
                    const uint events=0x40000;
                    result=client.Initialize(exclusive,events,period,period,pointer,IntPtr.Zero);
                    if(result==unchecked((int)0x88890019)) {
                        uint aligned;
                        Check(client.GetBufferSize(out aligned));
                        period=(long)Math.Round(aligned*10000000.0/rate);
                        Release(client);client=null;
                        client=OpenOutput(id);
                        result=client.Initialize(exclusive,events,period,period,pointer,IntPtr.Zero);
                    }
                    Check(result);
                    var reserved=client;client=null;
                    return reserved;
                }
            }
            throw new VoiceIsolationException();
        } catch(COMException error) {throw new VoiceIsolationException(error);}
        finally {Release(client);Marshal.FreeCoTaskMem(pointer);}
    }

    internal static byte[] VoicePcm(byte[] wave,int offset,int length,int sourceRate,int rate,int channels) {
        int sourceFrames=length/2;
        int frames=checked((int)Math.Ceiling(sourceFrames*(double)rate/sourceRate));
        var pcm=new byte[checked(frames*channels*2)];
        if(rate==sourceRate&&channels==1) {Buffer.BlockCopy(wave,offset,pcm,0,length);return pcm;}
        for(int i=0,write=0;i<frames;i++) {
            double position=i*(double)sourceRate/rate;
            int current=(int)position,next=Math.Min(current+1,sourceFrames-1);
            int first=BitConverter.ToInt16(wave,offset+current*2);
            int second=BitConverter.ToInt16(wave,offset+next*2);
            int sample=(int)Math.Round(first+(second-first)*(position-current));
            for(int channel=0;channel<channels;channel++) {
                pcm[write++]=(byte)sample;
                pcm[write++]=(byte)(sample>>8);
            }
        }
        return pcm;
    }

    static void CheckVoiceCableSessions(string id) {
        var enumerator=NewEnumerator();
        IMMDevice device=null;
        IAudioSessionManager2 manager=null;
        IAudioSessionEnumerator sessions=null;
        try {
            Check(enumerator.GetDevice(id,out device));
            var iid=typeof(IAudioSessionManager2).GUID;
            object service;
            Check(device.Activate(ref iid,23,IntPtr.Zero,out service));
            manager=(IAudioSessionManager2)service;
            Check(manager.GetSessionEnumerator(out sessions));
            int count;
            Check(sessions.GetCount(out count));
            for(int i=0;i<count;i++) {
                IAudioSessionControl session=null;
                try {
                    Check(sessions.GetSession(i,out session));
                    int state;
                    Check(session.GetState(out state));
                    if(state==1) throw new VoiceIsolationException();
                } finally {Release(session);}
            }
        } finally {Release(sessions);Release(manager);Release(device);Release(enumerator);}
    }

    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index,out IAudioSessionControl session);
    }
    [ComImport,Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl {
        [PreserveSig] int GetState(out int state);
    }
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }
    // Windows uses this COM interface to set a default endpoint by role.
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig {
        void GetMixFormat();void GetDeviceFormat();void ResetDeviceFormat();void SetDeviceFormat();
        void GetProcessingPeriod();void SetProcessingPeriod();void GetShareMode();void SetShareMode();
        void GetPropertyValue();void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);
    }

    // Normalize interleaved PCM16 WAVs to mono without changing the provider's sample rate.
    internal static byte[] MonoVoiceWave(byte[] wave) {
        int rate,offset,length;
        int channels=ReadVoiceWave(wave,out rate,out offset,out length,false);
        if(channels==1) return wave;
        var mono=new byte[length/2];
        for(int source=offset,target=0;target<mono.Length;source+=4,target+=2) {
            int sample=(BitConverter.ToInt16(wave,source)+BitConverter.ToInt16(wave,source+2))/2;
            mono[target]=(byte)sample;mono[target+1]=(byte)(sample>>8);
        }
        return Recorder.Wav(mono,rate);
    }
    static int ReadVoiceWave(byte[] wave,out int rate,out int offset,out int length,bool monoOnly=true) {
        rate=offset=length=0;
        if(wave==null||wave.Length<44||Encoding.ASCII.GetString(wave,0,4)!="RIFF"||
            Encoding.ASCII.GetString(wave,8,4)!="WAVE") throw new FormatException("Invalid voice WAV.");
        int channels=0;
        for(int index=12;index<=wave.Length-8;) {
            string name=Encoding.ASCII.GetString(wave,index,4);
            int size=BitConverter.ToInt32(wave,index+4);
            int data=index+8;
            if(size<0||size>wave.Length-data) throw new FormatException("Truncated voice WAV.");
            if(name=="fmt "&&size>=16) {
                int tag=BitConverter.ToUInt16(wave,data);
                channels=BitConverter.ToUInt16(wave,data+2);
                rate=BitConverter.ToInt32(wave,data+4);
                bool pcm=tag==1||tag==0xfffe&&size>=40&&new Guid(wave.Skip(data+24).Take(16).ToArray())==PcmId;
                if(!pcm||BitConverter.ToUInt16(wave,data+14)!=16||channels<1||channels>(monoOnly?1:2)||
                    rate<8000||rate>192000) throw new NotSupportedException("Expected 16-bit PCM voice output.");
            } else if(name=="data"&&size>0) {offset=data;length=size;}
            if(channels!=0&&length!=0) break;
            if(size==wave.Length-data) break;
            index=data+size+(size&1);
        }
        if(channels==0||length==0||length%(channels*2)!=0) throw new FormatException("Incomplete voice WAV.");
        return channels;
    }
    [ComImport,Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient {
        [PreserveSig] int GetBuffer(uint frames,out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames,uint flags);
    }
}
}
