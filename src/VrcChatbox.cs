using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrLanguage {
internal enum ChatboxResult { Ready, Empty, TooLong, Invalid, Duplicate, Submitted, Failed }

internal sealed class VrcChatbox {
    internal const int CharacterLimit=144, LineLimit=9;
    const int DefaultPort=9000;
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static readonly long RepeatInterval=Stopwatch.Frequency*4/5;
    readonly IPEndPoint destination;
    string lastText;
    long lastSubmission;

    internal VrcChatbox(int port=DefaultPort) {destination=new IPEndPoint(IPAddress.Loopback,port);}

    internal static string Normalize(string text) {return (text??"").Replace("\r\n","\n").Replace('\r','\n');}
    internal static ChatboxResult Validate(string text) {
        if(String.IsNullOrWhiteSpace(text)) return ChatboxResult.Empty;
        if(text.Length>CharacterLimit) return ChatboxResult.TooLong;
        int lines=1;
        foreach(char c in text) {
            if(c=='\0') return ChatboxResult.Invalid;
            if(c=='\n'&&++lines>LineLimit) return ChatboxResult.TooLong;
        }
        try {Utf8.GetByteCount(text);}
        catch(EncoderFallbackException) {return ChatboxResult.Invalid;}
        return ChatboxResult.Ready;
    }

    internal ChatboxResult Submit(string text,long now) {
        text=Normalize(text);
        var validation=Validate(text);
        if(validation!=ChatboxResult.Ready) return validation;
        if(String.Equals(lastText,text,StringComparison.Ordinal)&&now-lastSubmission<RepeatInterval)
            return ChatboxResult.Duplicate;
        using(var packet=new MemoryStream()) {
            WriteOscString(packet,"/chatbox/input");
            // Submit immediately and leave the game's usual Chatbox notification enabled.
            WriteOscString(packet,",sTT");
            WriteOscString(packet,text);
            byte[] data=packet.ToArray();
            try {
                using(var socket=new UdpClient(AddressFamily.InterNetwork))
                    socket.Send(data,data.Length,destination);
            } catch(SocketException) {return ChatboxResult.Failed;}
        }
        lastText=text;lastSubmission=now;
        return ChatboxResult.Submitted;
    }

    static void WriteOscString(Stream packet,string value) {
        byte[] bytes=Utf8.GetBytes(value);
        packet.Write(bytes,0,bytes.Length);
        int padding=4-bytes.Length%4;
        for(int i=0;i<padding;i++)packet.WriteByte(0);
    }
}
}
