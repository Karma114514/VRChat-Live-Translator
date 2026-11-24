using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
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
    static EndpointSettings Profile(string url,string model,string key) {
        var profile=new EndpointSettings {Url=url,Model=model};
        profile.SetKey(key);return profile;
    }
    static async Task Reject(Func<Task> operation,string message) {
        try {await operation();}
        catch(InvalidOperationException) {Check(true,message);return;}
        throw new Exception(message);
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
