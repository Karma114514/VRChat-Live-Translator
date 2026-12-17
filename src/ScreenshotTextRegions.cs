using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace VrLanguage {
internal static class ScreenshotTextDetector {
    // Fullscreen and cropped images have different shapes. Reuse the CPU arena
    // without reserving extra peak-sized buffers for shape-specific patterns.
    static readonly Lazy<ListenOrt> model=new Lazy<ListenOrt>(()=>
        new ListenOrt("VRCTranslate.Screenshot.Detector",1,cacheMemoryPattern:false,outputNames:new[]{"fetch_name_0"}));
    static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    static readonly float[] mean={.485f,.456f,.406f},deviation={.229f,.224f,.225f};

    internal static Rectangle[] Detect(Bitmap source,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        // Run on the original image's aspect ratio. The model accepts dimensions divisible by 32.
        double scale=Math.Min(1.6,Math.Min(1536d/Math.Max(source.Width,source.Height),
            Math.Sqrt(1500000d/((double)source.Width*source.Height))));
        int width=Math.Max(32,(int)Math.Round(source.Width*scale/32)*32);
        int height=Math.Max(32,(int)Math.Round(source.Height*scale/32)*32);
        using(var input=new Bitmap(width,height,PixelFormat.Format24bppRgb)) {
            using(var g=Graphics.FromImage(input)) {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(source,new Rectangle(0,0,width,height));
            }
            var data=Pixels(input,token,mean,deviation);
            var scores=new float[width*height];
            gate.Wait(token);
            try {
                token.ThrowIfCancellationRequested();
                var net=model.Value;
                try {
                    net.SetInput(0,"x",data,data.Length*sizeof(float),new long[]{1,3,height,width},1);
                    net.Evaluate(new[]{scores},true);
                } finally {net.ClearInput(0);}
            } finally {gate.Release();}
            return Regions(scores,width,height,source.Size,token);
        }
    }

    // A tiny detector island in a flat gap can trigger an entire extra page
    // request. Reject only boxes with no visible variation over ALL their pixels.
    internal static bool ContainsInk(Bitmap frame,Rectangle box,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if((long)box.Width*box.Height>4096)return true;
        int r0=255,g0=255,b0=255,r1=0,g1=0,b1=0;
        for(int y=box.Top;y<box.Bottom;y++) for(int x=box.Left;x<box.Right;x++) {
            var pixel=frame.GetPixel(x,y);
            r0=Math.Min(r0,pixel.R);r1=Math.Max(r1,pixel.R);
            g0=Math.Min(g0,pixel.G);g1=Math.Max(g1,pixel.G);
            b0=Math.Min(b0,pixel.B);b1=Math.Max(b1,pixel.B);
            if(r1-r0>1||g1-g0>1||b1-b0>1)return true;
        }
        return false;
    }
    internal static float[] Pixels(Bitmap image,CancellationToken token,float[] mean,float[] deviation) {
        token.ThrowIfCancellationRequested();
        // Evaluate the exact original expression once per possible byte value.
        var table=new float[3*256];
        for(int c=0;c<3;c++) for(int i=0;i<256;i++)
            table[256*c+i]=(i/255f-mean[c])/deviation[c];
        int w=image.Width,h=image.Height,plane=w*h;
        var data=new float[3*plane];
        var bitmap=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        try {
            var row=new byte[w*3];
            for(int y=0;y<h;y++) {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(IntPtr.Add(bitmap.Scan0,bitmap.Stride*y),row,0,row.Length);
                for(int x=0,index=y*w;x<w;x++,index++) {
                    data[index]=table[row[3*x]];
                    data[plane+index]=table[256+row[3*x+1]];
                    data[2*plane+index]=table[512+row[3*x+2]];
                }
            }
            return data;
        } finally {image.UnlockBits(bitmap);}
    }

    static Rectangle[] Regions(float[] scores,int w,int h,Size source,CancellationToken token) {
        var queue=new int[scores.Length];
        var regions=new List<Rectangle>();
        for(int i=0;i<scores.Length;i++) {
            if(i%4096==0) token.ThrowIfCancellationRequested();
            if(!(scores[i]>=.3f)) continue;
            float confidence=scores[i];scores[i]=0;
            int first=0,last=1;queue[0]=i;
            int left=i%w,right=left,top=i/w,bottom=top;
            while(first<last) {
                int at=queue[first++],x=at%w,y=at/w;
                left=Math.Min(left,x);right=Math.Max(right,x);
                top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                if(x>0) confidence+=Enqueue(scores,queue,at-1,ref last);
                if(x+1<w) confidence+=Enqueue(scores,queue,at+1,ref last);
                if(y>0) confidence+=Enqueue(scores,queue,at-w,ref last);
                if(y+1<h) confidence+=Enqueue(scores,queue,at+w,ref last);
            }
            if(last<10||confidence/last<.57f||right-left<2||bottom-top<2) continue;
            // DB's contracted mask excludes character edges. Extend each component locally.
            int pad=Math.Max(2,(int)Math.Ceiling(Math.Min(right-left+1,bottom-top+1)*.45));
            var box=Rectangle.FromLTRB(
                Math.Max(0,(left-pad)*source.Width/w),Math.Max(0,(top-pad)*source.Height/h),
                Math.Min(source.Width,(int)Math.Ceiling((right+pad+1d)*source.Width/w)),
                Math.Min(source.Height,(int)Math.Ceiling((bottom+pad+1d)*source.Height/h)));
            if(box.Width>=4&&box.Height>=4) regions.Add(box);
        }
        return ScreenshotTextRegions.ReadingOrder(regions.Distinct().Take(240)).ToArray();
    }
    static float Enqueue(float[] scores,int[] queue,int at,ref int last) {
        float value=scores[at];
        if(!(value>=.3f)) return 0;
        scores[at]=0;queue[last++]=at;
        return value;
    }
}

internal static class ScreenshotLineReader {
    static readonly Lazy<ListenOrt> model=new Lazy<ListenOrt>(()=>
        new ListenOrt("VRCTranslate.Screenshot.Reader",1,"fetch_name_0"));
    static readonly Lazy<string[]> dictionary=new Lazy<string[]>(LoadDictionary);
    static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    static readonly float[] normalize={.5f,.5f,.5f};

    internal static string[] Read(Bitmap frame,Rectangle[] anchors,CancellationToken token,double[] confidence=null,
        int[] indices=null,string[] existing=null) {
        var text=existing??new string[anchors.Length];
        if(anchors.Length==0)return text;
        gate.Wait(token);
        try {
            token.ThrowIfCancellationRequested();
            var net=model.Value;
            var symbols=dictionary.Value;
            int count=indices==null?anchors.Length:indices.Length;
            for(int n=0;n<count;n++) {
                token.ThrowIfCancellationRequested();
                int i=indices==null?n:indices[n];
                var box=anchors[i];
                int visualWidth=Math.Max(24,Math.Min(1024,(int)Math.Ceiling(48d*box.Width/box.Height)));
                int width=Math.Max(48,(visualWidth+7)/8*8);
                using(var line=new Bitmap(width,48,PixelFormat.Format24bppRgb)) {
                    using(var g=Graphics.FromImage(line)) {
                        g.Clear(Color.FromArgb(128,128,128));
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(frame,new Rectangle(0,0,visualWidth,48),box,GraphicsUnit.Pixel);
                    }
                    var values=ScreenshotTextDetector.Pixels(line,token,normalize,normalize);
                    try {
                        net.SetInput(0,"x",values,values.Length*sizeof(float),new long[]{1,3,48,width},1);
                        double score;
                        text[i]=Decode(net.EvaluateSingle(6800000),symbols,out score);
                        if(confidence!=null) confidence[i]=score;
                    } finally {net.ClearInput(0);}
                }
            }
        } finally {gate.Release();}
        return text;
    }
    static string[] LoadDictionary() {
        using(var stream=typeof(ScreenshotLineReader).Assembly.GetManifestResourceStream("VRCTranslate.Screenshot.Dictionary"))
        using(var reader=new StreamReader(stream,Encoding.UTF8)) {
            var entries=new List<string>{""};
            string line;
            while((line=reader.ReadLine())!=null) entries.Add(line);
            entries.Add(" ");
            return entries.ToArray();
        }
    }
    static string Decode(float[] values,string[] symbols,out double confidence) {
        int classes=symbols.Length;
        if(values.Length%classes!=0) throw new InvalidOperationException("Unexpected screenshot reader output dimensions.");
        int previous=0,count=0;
        double total=0;
        var text=new StringBuilder();
        for(int row=0;row<values.Length;row+=classes) {
            int best=0;
            for(int i=1;i<classes;i++) if(values[row+i]>values[row+best]) best=i;
            if(best!=0&&best!=previous) {
                text.Append(symbols[best]);
                total+=values[row+best];count++;
            }
            previous=best;
        }
        string result=text.ToString().Trim();
        confidence=count>0?total/count:0;
        return confidence>=.87&&result.Any(Char.IsLetterOrDigit)?result:null;
    }
}

internal sealed class ScreenshotTextRegions {
    internal readonly Size Size;
    internal readonly Rectangle[] Anchors;
    readonly string[] lines;
    readonly bool[] readByRegion;
    readonly Rectangle[] bounds;
    readonly Dictionary<int,Rectangle> joinedInk=new Dictionary<int,Rectangle>();
    readonly List<ScreenOcrBlock> remaining=new List<ScreenOcrBlock>();

    internal ScreenshotTextRegions(Size size,Rectangle[] anchors) {
        Size=size;Anchors=anchors;lines=new string[anchors.Length];readByRegion=new bool[anchors.Length];
        bounds=(Rectangle[])anchors.Clone();
    }
    internal void ReadPage(IEnumerable<ScreenOcrBlock> blocks) {
        foreach(var group in blocks.GroupBy(block=>block.DisplayBox==null?null:String.Join(",",block.DisplayBox))) {
            // Some providers emit the same physical region twice in a single response.
            // Keep genuine repeated text at different positions.
            var pageBlocks=group.Key==null?group.ToArray():group.GroupBy(block=>block.Text,StringComparer.Ordinal)
                .Select(duplicate=>duplicate.First()).ToArray();
            if(group.Key!=null) {
                var located=pageBlocks[0].DisplayBox;
                var box=VrCaptureArtwork.MapBox(located,Size);
                var candidates=Enumerable.Range(0,Anchors.Length).Where(id=>SpatialMatch(Anchors[id],box,.53)).ToArray();
                var text=pageBlocks.SelectMany(block=>block.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                    .Select(line=>line.Trim()).Where(line=>line.Length>0).ToArray();
                if(text.Length==1) {
                    if(TryReadJoinedLabel(candidates,box,text[0])) continue;
                    var nearby=Enumerable.Range(0,Anchors.Length).Where(id=>NearLine(Anchors[id],box))
                        .OrderByDescending(id=>LineScore(Anchors[id],box)).ToArray();
                    bool unique=nearby.Length>0&&(nearby.Length==1||
                        LineScore(Anchors[nearby[0]],box)-LineScore(Anchors[nearby[1]],box)>.23);
                    if(unique) {
                        int best=nearby[0];
                        if(lines[best]!=null&&Flat(lines[best])==Flat(text[0])) continue;
                        if(lines[best]==null) candidates=new[]{best};
                    }
                }
                if(candidates.Length>0&&candidates.Length==text.Length&&candidates.Select((id,i)=>
                    lines[id]==null||Flat(lines[id])==Flat(text[i])).All(same=>same)) {
                    for(int i=0;i<candidates.Length;i++) if(lines[candidates[i]]==null) lines[candidates[i]]=text[i];
                    if(candidates.Length==1) {
                        int id=candidates[0];
                        var anchor=Anchors[id];
                        if(box.Width<=anchor.Width*1.5&&box.Height<=anchor.Height*1.5)
                            bounds[id]=Rectangle.Intersect(new Rectangle(Point.Empty,Size),Rectangle.Union(anchor,Rectangle.Ceiling(box)));
                    }
                    continue;
                }
                if(candidates.Length==0&&pageBlocks.Length==1&&text.Length==1&&!Anchors.Any(anchor=>NearLine(anchor,box))&&
                    box.Width<Size.Width*.96&&box.Height<Size.Height*.16) {
                    // A small unique provider box can recover a line the local detector missed.
                    remaining.Add(pageBlocks[0]);
                    continue;
                }
            }
            // A shared or missing provider box can't be used as a location for multiple lines.
            remaining.AddRange(pageBlocks.Select(block=>new ScreenOcrBlock(block.Text)));
        }
    }
    // A short word, suffix or number is sometimes detected as a second island
    // touching the same line. Only bind it when an independent OCR box encloses
    // both centres, the baselines agree, and neither verified crop disagrees.
    bool TryReadJoinedLabel(int[] ids,RectangleF box,string text) {
        if(ids.Length!=2||!text.Any(Char.IsWhiteSpace))return false;
        int a=ids[0],b=ids[1];
        var left=Anchors[a];var right=Anchors[b];
        int h=Math.Min(left.Height,right.Height);
        if(left.X>=right.X||Math.Abs(left.Bottom-right.Bottom)>h*.3||
            Math.Max(left.Height,right.Height)>h*1.4||Math.Abs(right.Left-left.Right)>h*.45||
            Math.Min(left.Width,right.Width)>h*1.5||Math.Max(left.Width,right.Width)<h*2||
            !box.Contains(left.Left+left.Width*.5f,left.Top+left.Height*.5f)||
            !box.Contains(right.Left+right.Width*.5f,right.Top+right.Height*.5f)) return false;
        var area=Rectangle.Union(left,right);
        if(box.Width>area.Width*1.15||box.Height>area.Height*1.35||joinedInk.ContainsKey(a)||joinedInk.ContainsKey(b))return false;
        var words=text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        if(words.Length!=2||!words.All(word=>word.Any(Char.IsLetterOrDigit)))return false;
        if((lines[a]!=null&&lines[a]!=words[0])||(lines[b]!=null&&lines[b]!=words[1]))return false;
        lines[a]=text;
        lines[b]=""; // Already represented by the first row. Never request it again.
        readByRegion[a]=readByRegion[b]=true;
        bounds[a]=joinedInk[a]=area;
        return true;
    }
    internal int[] Unread() {return Enumerable.Range(0,lines.Length).Where(id=>lines[id]==null).ToArray();}
    internal bool NeedsProof() {
        return Anchors.Length<=36&&(remaining.Count!=0||lines.Any(line=>line==null)||
            Anchors.Any(anchor=>Anchors.Any(other=>anchor!=other&&NearLine(anchor,RectangleF.Inflate(other,0,other.Height*.25f)))));
    }
    internal void VerifyLines(string[] proof,ScreenOcrBlock[] page,double[] confidence=null) {
        string evidence=Flat(String.Join("\n",page.Select(block=>block.Text)));
        bool latin=evidence.Any(c=>c>='a'&&c<='z'),eastAsian=evidence.Any(IsCjk);
        for(int i=0;i<lines.Length;i++) {
            if(proof[i]==null) continue;
            string key=Flat(proof[i]);
            if(key.Length==0) continue;
            string visible=proof[i];
            bool verifiedByPage=evidence.Contains(key);
            // Bullet art can look like a single Latin O in a Han label.
            if(!verifiedByPage&&key.Length>=5&&key[0]=='o'&&key.Skip(1).All(IsCjk)&&evidence.Contains(key.Substring(1))) {
                visible=key.Substring(1);verifiedByPage=true;
            }
            bool verifiedByCrop=lines[i]==null&&confidence!=null&&confidence[i]>=.97&&key.Length>=4&&
                key.Any(Char.IsLetter)&&key.All(c=>Char.IsDigit(c)||c>='a'&&c<='z'&&latin||eastAsian&&IsCjk(c));
            if(readByRegion[i]||!verifiedByPage&&!verifiedByCrop) continue;
            lines[i]=visible;
            bounds[i]=Anchors[i];
        }
    }
    internal void ExcludeBlankCrops(Bitmap frame,double[] confidence,CancellationToken token) {
        for(int i=0;i<lines.Length;i++) {
            if(lines[i]!=null||confidence[i]>=.75||ScreenshotTextDetector.ContainsInk(frame,Anchors[i],token)) continue;
            // Keep raw detector geometry and any existing read. Do not ask the
            // provider to read a crop that contains only a flat background.
            lines[i]="";readByRegion[i]=true;
        }
    }
    internal void FillReliableLocalLines(string[] proof,double[] confidence) {
        if(proof==null) return;
        for(int i=0;i<lines.Length;i++) {
            if(lines[i]!=null||confidence[i]<.965||proof[i]==null) continue;
            string key=Flat(proof[i]);
            if(key.Length<2||!key.All(c=>Char.IsDigit(c)||c>='a'&&c<='z'||IsCjk(c))) continue;
            lines[i]=proof[i];
            readByRegion[i]=true;
        }
    }
    internal void VerifyCropVariants(string[] first,double[] confidence,int[] ids,string[] second,double[] secondConfidence) {
        if(second==null) return;
        for(int n=0;n<ids.Length;n++) {
            int id=ids[n];
            if(lines[id]!=null||second[n]==null||secondConfidence[n]<.90) continue;
            string key=Flat(second[n]);
            if(key.Length<3) continue;
            if(!key.All(c=>c>='a'&&c<='z'||IsCjk(c))) {
                // Mixed-script labels and numbered signs need two complete reads.
                // Flat() would erase a decimal point, a sign or a unit separator.
                if(confidence[id]>=.90&&key.Any(Char.IsLetter)&&
                    String.Equals(first[id],second[n],StringComparison.Ordinal)) ReadSheet(id,second[n]);
                continue;
            }
            if(first[id]==null) {
                if(secondConfidence[n]>=.965) ReadSheet(id,second[n]);
                continue;
            }
            if(key==Flat(first[id])&&(confidence[id]>=.90||secondConfidence[n]>=.965))
                ReadSheet(id,secondConfidence[n]>confidence[id]?second[n]:first[id]);
        }
    }
    internal ScreenOcrBlock[] UnverifiedBoxes() {
        return remaining.Where(block=>block.DisplayBox!=null).ToArray();
    }
    internal void VerifyProviderBoxes(ScreenOcrBlock[] candidates,string[] local,double[] confidence) {
        for(int i=0;i<candidates.Length;i++) {
            if(local!=null&&local[i]!=null&&confidence[i]>=.88&&Flat(local[i])==Flat(candidates[i].Text)) continue;
            int entry=remaining.IndexOf(candidates[i]);
            remaining[entry]=new ScreenOcrBlock(candidates[i].Text);
        }
    }
    static bool IsCjk(char c) {return c>=0x3041&&c<=0x30ff||c>=0x3400&&c<=0x9fff;}
    internal void ResolveParagraphs() {
        for(int index=remaining.Count-1;index>=0;index--) {
            var paragraph=remaining[index];
            if(paragraph.DisplayBox!=null) continue;
            var text=paragraph.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>line.Trim()).Where(line=>Flat(line).Length>0).ToArray();
            if(text.Length<2||text.Length>8) continue;
            var matches=new int[text.Length];
            for(int i=0;i<text.Length;i++) {
                string key=Flat(text[i]);
                var known=Enumerable.Range(0,lines.Length).Where(id=>lines[id]!=null&&Flat(lines[id])==key).ToArray();
                matches[i]=known.Length==1?known[0]:-1;
            }
            int seed=Array.FindIndex(matches,id=>id>=0);
            if(seed<0) continue;
            bool valid=true;
            for(int i=seed+1;i<text.Length&&valid;i++) valid=FindAdjacent(matches,text,i,matches[i-1],true);
            for(int i=seed-1;i>=0&&valid;i--) valid=FindAdjacent(matches,text,i,matches[i+1],false);
            if(!valid) continue;
            for(int i=0;i<text.Length;i++) if(lines[matches[i]]==null) lines[matches[i]]=text[i];
            remaining.RemoveAt(index);
        }
    }
    bool FindAdjacent(int[] matches,string[] text,int index,int previous,bool below) {
        var reference=Anchors[previous];
        var next=Enumerable.Range(0,Anchors.Length).Where(id=>{
            var other=Anchors[id];
            int distance=(other.Top+other.Height/2-reference.Top-reference.Height/2)*(below?1:-1);
            int shared=Math.Min(reference.Right,other.Right)-Math.Max(reference.Left,other.Left);
            return id!=previous&&distance>Math.Min(reference.Height,other.Height)*.55&&
                distance<=Math.Max(reference.Height,other.Height)*2.35&&shared>=Math.Min(reference.Width,other.Width)*.45;
        }).OrderBy(id=>Math.Abs(Anchors[id].Top-reference.Top)).ToArray();
        if(next.Length==0||next.Length>1&&Math.Abs(Anchors[next[0]].Top-Anchors[next[1]].Top)<
            Math.Min(Anchors[next[0]].Height,Anchors[next[1]].Height)*.7) return false;
        int candidate=next[0];
        if(matches[index]>=0&&matches[index]!=candidate||lines[candidate]!=null&&Flat(lines[candidate])!=Flat(text[index]))
            return false;
        matches[index]=candidate;
        return true;
    }
    internal void ReadSheet(int id,string text) {
        string key=Flat(text);
        if(lines[id]==null&&key.Length!=0) {lines[id]=text.Trim();readByRegion[id]=true;}
    }
    internal ScreenOcrBlock[] Finish() {
        var output=new List<ScreenOcrBlock>();
        for(int id=0;id<lines.Length;id++) if(!String.IsNullOrEmpty(lines[id])) {
            Rectangle ink;
            if(!joinedInk.TryGetValue(id,out ink)) ink=Anchors[id];
            output.Add(new ScreenOcrBlock(lines[id],Api.MapScreenshotBox(new[]{0,0,1000,1000},bounds[id],Size),
                inkBox:InsetToSourcePixels(ink,Size)));
        }
        foreach(var block in remaining) {
            if(block.DisplayBox==null&&CoveredText(block.Text,output)) continue;
            if(block.DisplayBox!=null&&output.Any(existing=>existing.DisplayBox!=null&&Flat(existing.Text)==Flat(block.Text)&&
                NearLine(Rectangle.Ceiling(VrCaptureArtwork.MapBox(existing.DisplayBox,Size)),
                    VrCaptureArtwork.MapBox(block.DisplayBox,Size)))) continue;
            output.Add(block);
        }
        return output.ToArray();
    }
    static int[] InsetToSourcePixels(Rectangle area,Size frame) {
        // Round toward the detected text so normalized coordinates never expand the paint area.
        return new[]{
            (int)Math.Ceiling(area.Left*1000d/frame.Width),(int)Math.Ceiling(area.Top*1000d/frame.Height),
            (int)Math.Floor(area.Right*1000d/frame.Width),(int)Math.Floor(area.Bottom*1000d/frame.Height)
        };
    }
    static bool CoveredText(string text,List<ScreenOcrBlock> output) {
        string combined=Flat(text);
        if(combined.Length==0) return true;
        var parts=output.Where(block=>block.DisplayBox!=null).Select(block=>Flat(block.Text)).Where(value=>value.Length>0).ToArray();
        if(parts.Any(value=>value==combined)) return true;
        foreach(var value in parts.OrderByDescending(value=>value.Length)) {
            int at=combined.IndexOf(value,StringComparison.Ordinal);
            if(at>=0) combined=combined.Remove(at,value.Length);
            if(combined.Length==0) return true;
        }
        return false;
    }
    static string Flat(string text) {
        return new string(text.Where(Char.IsLetterOrDigit).Select(Char.ToLowerInvariant).ToArray());
    }
    internal static double Coverage(Rectangle anchor,RectangleF box) {
        var overlap=RectangleF.Intersect(anchor,box);
        return overlap.Width*overlap.Height/Math.Max(1,(double)anchor.Width*anchor.Height);
    }
    static bool SpatialMatch(Rectangle anchor,RectangleF box,double coverage) {
        if(Coverage(anchor,box)>=coverage) return true;
        var overlap=RectangleF.Intersect(anchor,box);
        return overlap.Width*overlap.Height>=box.Width*box.Height*.72&&
            anchor.Contains((int)(box.Left+box.Width/2),(int)(box.Top+box.Height/2));
    }
    static bool NearLine(Rectangle anchor,RectangleF box) {
        return box.Height<=anchor.Height*1.9&&box.Width<=anchor.Width*2.2&&
            Math.Abs((box.Top+box.Bottom-anchor.Top-anchor.Bottom)/2)<=Math.Max(box.Height,anchor.Height)*.62&&
            Math.Min(anchor.Right,box.Right)-Math.Max(anchor.Left,box.Left)>=Math.Min(anchor.Width,box.Width)*.35;
    }
    static double LineScore(Rectangle anchor,RectangleF box) {
        double center=Math.Abs((box.Top+box.Bottom-anchor.Top-anchor.Bottom)/2);
        return Coverage(anchor,box)-center/Math.Max(anchor.Height,box.Height);
    }
    internal static IEnumerable<Rectangle> ReadingOrder(IEnumerable<Rectangle> input) {
        var pending=input.OrderBy(box=>box.Top+box.Height/2).ToList();
        while(pending.Count!=0) {
            int center=pending[0].Top+pending[0].Height/2;
            var band=pending.TakeWhile(box=>box.Top+box.Height/2-center<=Math.Max(3,pending[0].Height/3))
                .OrderBy(box=>box.Left).ToArray();
            foreach(var box in band) {pending.Remove(box);yield return box;}
        }
    }
}

internal sealed class ScreenshotReadingSheet {
    readonly Size size;
    readonly Dictionary<int,Rectangle> cells=new Dictionary<int,Rectangle>();
    internal readonly byte[] Png;
    internal int Count {get {return cells.Count;}}
    internal Rectangle Cell(int id) {return cells[id];}
    internal Size Size {get {return size;}}
    internal ScreenshotReadingSheet(Bitmap source,Rectangle[] anchors,int[] unread) {
        const int width=1720, maxHeight=2140,gap=24;
        int y=gap,x=gap,rowHeight=0;
        foreach(int id in unread) {
            var anchor=anchors[id];
            double scale=Math.Min(2.5,Math.Min((width-2d*gap)/anchor.Width,
                Math.Min(300d/anchor.Height,Math.Max(1,45d/anchor.Height))));
            int w=Math.Max(1,(int)Math.Round(anchor.Width*scale)), h=Math.Max(1,(int)Math.Round(anchor.Height*scale));
            if(x+w+gap>width) {x=gap;y+=rowHeight+gap;rowHeight=0;}
            if(y+h+gap>maxHeight||cells.Count==42) break;
            cells.Add(id,new Rectangle(x,y,w,h));
            x+=w+gap;rowHeight=Math.Max(rowHeight,h);
        }
        size=new Size(Math.Max(32,cells.Values.Max(cell=>cell.Right)+gap),y+rowHeight+gap);
        using(var sheet=new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb))
        using(var g=Graphics.FromImage(sheet)) {
            g.Clear(Color.White);
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            foreach(var cell in cells) g.DrawImage(source,cell.Value,anchors[cell.Key],GraphicsUnit.Pixel);
            Png=VrCaptureImage.Encode(sheet);
        }
    }
    internal void Read(ScreenOcrBlock[] recognized,ScreenshotTextRegions regions) {
        if(cells.Count==1&&recognized.Length!=0&&recognized.All(block=>block.DisplayBox==null)) {
            regions.ReadSheet(cells.Keys.Single(),String.Join(" ",recognized.Select(block=>block.Text)));
            return;
        }
        var textByCell=new Dictionary<int,List<ScreenOcrBlock>>();
        foreach(var block in recognized) {
            if(block.DisplayBox==null) continue;
            var box=VrCaptureArtwork.MapBox(block.DisplayBox,size);
            var candidates=cells.Where(cell=>cell.Value.Contains((int)(box.Left+box.Width/2),(int)(box.Top+box.Height/2))&&
                ScreenshotTextRegions.Coverage(Rectangle.Ceiling(box),cell.Value)>=.63).ToArray();
            if(candidates.Length!=1) continue;
            int id=candidates[0].Key;
            List<ScreenOcrBlock> text;
            if(!textByCell.TryGetValue(id,out text)) textByCell[id]=text=new List<ScreenOcrBlock>();
            text.Add(block);
        }
        foreach(var entry in textByCell) regions.ReadSheet(entry.Key,String.Join(" ",entry.Value
            .GroupBy(part=>String.Join(",",part.DisplayBox)+"#"+part.Text,StringComparer.Ordinal).Select(parts=>parts.First())
            .OrderBy(part=>part.DisplayBox[1]/24).ThenBy(part=>part.DisplayBox[0]).Select(part=>part.Text)));
    }
}
}
