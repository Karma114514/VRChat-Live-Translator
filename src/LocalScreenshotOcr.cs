using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Foundation;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Size=System.Drawing.Size;

namespace VrLanguage {
internal static class LocalScreenshotOcr {
    internal static async Task<ScreenOcrBlock[]> Recognize(byte[] png,IEnumerable<string> preferred,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        try {
            var available=OcrEngine.AvailableRecognizerLanguages;
            var requested=preferred.Where(code=>!String.IsNullOrEmpty(code)&&code!="auto").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var installed=requested.Select(code=>available.FirstOrDefault(lang=>MatchesPack(lang.LanguageTag,code))).ToArray();
            if(installed.Any(lang=>lang==null)) return new ScreenOcrBlock[0];
            var choices=installed.Concat(new[]{available.FirstOrDefault(lang=>MatchesPack(lang.LanguageTag,"en"))})
                .Where(lang=>lang!=null).GroupBy(lang=>lang.LanguageTag).Select(group=>group.First()).Take(3).ToArray();
            if(choices.Length==0) return new ScreenOcrBlock[0];
            using(var stream=new InMemoryRandomAccessStream()) {
                using(var writer=new DataWriter(stream)) {
                    writer.WriteBytes(png);
                    await Finish<uint>(writer.StoreAsync(),token).ConfigureAwait(false);
                    writer.DetachStream();
                }
                stream.Seek(0);
                var decoder=await Finish(BitmapDecoder.CreateAsync(stream),token).ConfigureAwait(false);
                var scale=Math.Min(1,Math.Min(2400,OcrEngine.MaxImageDimension)/(double)Math.Max(decoder.PixelWidth,decoder.PixelHeight));
                var transform=new BitmapTransform {ScaledWidth=Math.Max(1,(uint)(decoder.PixelWidth*scale)),
                    ScaledHeight=Math.Max(1,(uint)(decoder.PixelHeight*scale))};
                using(var bitmap=await Finish(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
                    transform,ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage),token).ConfigureAwait(false)) {
                    var result=new List<ScreenOcrBlock>();
                    foreach(var language in choices) {
                        var engine=OcrEngine.TryCreateFromLanguage(language);
                        if(engine==null) continue;
                        var recognized=await Finish(engine.RecognizeAsync(bitmap),token).ConfigureAwait(false);
                        if(recognized.TextAngle.HasValue&&Math.Abs(recognized.TextAngle.Value)>3) continue;
                        foreach(var line in recognized.Lines) {
                            var words=line.Words;
                            int start=0;
                            for(int i=1;i<=words.Count;i++) {
                                if(i<words.Count&&words[i].BoundingRect.Left-words[i-1].BoundingRect.Right<
                                    Math.Max(words[i].BoundingRect.Height,words[i-1].BoundingRect.Height)*2.2) continue;
                                var part=words.Skip(start).Take(i-start).ToArray();
                                string separator=language.LanguageTag.StartsWith("ja")||language.LanguageTag.StartsWith("zh")?"":" ";
                                string text=part.Length==words.Count?line.Text:String.Join(separator,part.Select(word=>word.Text));
                                var box=new[]{part.Min(w=>w.BoundingRect.Left)*1000/bitmap.PixelWidth,
                                    part.Min(w=>w.BoundingRect.Top)*1000/bitmap.PixelHeight,
                                    part.Max(w=>w.BoundingRect.Right)*1000/bitmap.PixelWidth,
                                    part.Max(w=>w.BoundingRect.Bottom)*1000/bitmap.PixelHeight};
                                var norm=new[]{Math.Max(0,(int)Math.Floor(box[0])),Math.Max(0,(int)Math.Floor(box[1])),
                                    Math.Min(1000,(int)Math.Ceiling(box[2])),Math.Min(1000,(int)Math.Ceiling(box[3]))};
                                if(text.Any(Char.IsLetter)&&norm[2]>norm[0]&&norm[3]>norm[1])
                                    Merge(result,new ScreenOcrBlock(text,norm));
                                start=i;
                            }
                        }
                    }
                    // A guessed A/B/C/D label or a mangled sign is worse than falling back.
                    if(result.Any(block=>(block.Box[3]-block.Box[1])*bitmap.PixelHeight<17000||
                        block.Text.IndexOfAny(new[]{'\ufffd','\u2103','\u25a0'})>=0)) return new ScreenOcrBlock[0];
                    return result.OrderBy(block=>block.Box[1]).ThenBy(block=>block.Box[0]).ToArray();
                }
            }
        } catch(OperationCanceledException) {throw;}
        catch(Exception) {return new ScreenOcrBlock[0];}
    }
    static bool MatchesPack(string installed,string requested) {
        if(requested.StartsWith("zh-",StringComparison.OrdinalIgnoreCase)) {
            if(!installed.StartsWith("zh",StringComparison.OrdinalIgnoreCase)) return false;
            bool traditional=installed.IndexOf("Hant",StringComparison.OrdinalIgnoreCase)>=0||
                installed.EndsWith("-TW",StringComparison.OrdinalIgnoreCase)||installed.EndsWith("-HK",StringComparison.OrdinalIgnoreCase)||
                installed.EndsWith("-MO",StringComparison.OrdinalIgnoreCase);
            return traditional==requested.EndsWith("Hant",StringComparison.OrdinalIgnoreCase);
        }
        return String.Equals(installed.Split('-')[0],requested.Split('-')[0],StringComparison.OrdinalIgnoreCase);
    }
    static async Task<T> Finish<T>(IAsyncOperation<T> operation,CancellationToken token) {
        try {
            if(operation.Status==AsyncStatus.Started) {
                var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using(token.Register(()=>ready.TrySetCanceled())) {
                    operation.Completed=(result,status)=>ready.TrySetResult(true);
                    await ready.Task.ConfigureAwait(false);
                }
            }
            token.ThrowIfCancellationRequested();
            return operation.GetResults();
        } finally {
            if(operation.Status==AsyncStatus.Started) operation.Cancel();
            else operation.Close();
        }
    }
    static void Merge(List<ScreenOcrBlock> result,ScreenOcrBlock block) {
        var box=VrCaptureArtwork.MapBox(block.Box,new Size(1000,1000));
        foreach(var prior in result) {
            var previous=VrCaptureArtwork.MapBox(prior.Box,new Size(1000,1000));
            var shared=RectangleF.Intersect(box,previous);
            if(shared.Width*shared.Height>.55f*Math.Min(box.Width*box.Height,previous.Width*previous.Height)) return;
        }
        result.Add(block);
    }
    internal static bool Usable(ScreenOcrBlock[] blocks,bool full) {
        if(blocks.Length==0||blocks.Length>180) return false;
        var text=String.Concat(blocks.Select(block=>block.Text));
        return !text.Contains("\ufffd")&&text.Length<=12000&&
            (full?blocks.Length>=2&&text.Count(Char.IsLetterOrDigit)>=12:text.Count(Char.IsLetterOrDigit)>=3);
    }
}
}
