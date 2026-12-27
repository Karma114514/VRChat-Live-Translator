using System;
using System.Threading;
using System.Threading.Tasks;

namespace VrLanguage {
internal static class PairServiceChecks {
    static string OutputLanguage(Settings settings){return PairLanguage.Defaults(settings,new InterfaceText(settings.InterfaceLanguage))[1].Code;}
    internal static bool IsAvailable(Settings settings,int service) {
        if(service<0||service>3)return false;
        var ep=ServiceRoutes.Effective(settings,service,service==3?OutputLanguage(settings):null);
        Uri url;
        return ep!=null&&EndpointSettings.TryUrl(ep.Url,out url)&&(service!=3||!String.IsNullOrWhiteSpace(ep.Voice))&&
            (!(ep.Protocol??"").StartsWith("deepseek-",StringComparison.Ordinal)||!String.IsNullOrWhiteSpace(ep.EncryptedKey));
    }
    internal static async Task CheckAsync(Api api,Settings settings,int service,InterfaceText ui,CancellationToken token) {
        var sample=new Settings {Translation=settings.Translation,Ocr=settings.Ocr,Recognition=settings.Recognition};
        if(!IsAvailable(settings,service)) throw new InvalidOperationException(ui.Get("serviceCheckMissing"));
        switch(service) {
            case 0:
                CheckAddress(sample.Translation,ui);
                await api.TranslatePair(sample,"Hello!",PairLanguage.Get("en"),PairLanguage.Get("es"),ui,token).ConfigureAwait(false);
                break;
            case 1:
                sample.Recognition=ServiceRoutes.Effective(settings,1,null);
                CheckAddress(sample.Recognition,ui);
                await api.Transcribe(sample,QuickPresets.Fixture("wav"),ui,token).ConfigureAwait(false);
                break;
            case 2:
                sample.Ocr=ServiceRoutes.Effective(settings,2,null);
                CheckAddress(sample.Ocr,ui);
                await api.RecognizeScreenshot(sample,QuickPresets.Fixture("png"),ui,token).ConfigureAwait(false);
                break;
            case 3:
                var speech=ServiceRoutes.Effective(settings,3,OutputLanguage(settings));
                CheckAddress(speech,ui);
                await api.SynthesizeSpeech(speech,OutputLanguage(settings)=="ja"?QuickPresets.SampleText:ui.Get("setupTrialSample"),ui,token).ConfigureAwait(false);
                break;
            default: throw new ArgumentOutOfRangeException("service");
        }
        token.ThrowIfCancellationRequested();
    }
    static void CheckAddress(EndpointSettings endpoint,InterfaceText ui) {
        Uri address;
        if(!EndpointSettings.TryUrl(endpoint.Url,out address))
            throw new InvalidOperationException(ui.Get("endpointRequired"));
    }
}
}
