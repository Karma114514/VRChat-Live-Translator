using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal enum VrRegionPaint { Unplaced, Unchanged, Full, Short, Overflow }
internal sealed class VrCapturePaintReport {
    internal readonly VrRegionPaint[] Regions;
    internal readonly int Unread;
    internal int ScrollRange;
    internal VrCapturePaintReport(VrCaptureResult result) {
        Regions=new VrRegionPaint[result.Blocks.Length];
        Unread=result.Capture==null?0:result.Capture.UnreadRegions;
    }
    internal bool Complete {get {return Unread==0&&Regions.All(state=>state==VrRegionPaint.Full||state==VrRegionPaint.Unchanged);}}
    internal bool HasTranslation {get {return Regions.Any(state=>state==VrRegionPaint.Full||state==VrRegionPaint.Short);}}
    internal int Missing {get {return Unread+Regions.Count(state=>state==VrRegionPaint.Unplaced||state==VrRegionPaint.Overflow);}}
}

internal static partial class VrCaptureArtwork {
    internal static Bitmap Open(byte[] png) {
        using(var stream=new MemoryStream(png))
        using(var image=Image.FromStream(stream)) return new Bitmap(image);
    }
    internal static bool Positioned(VrCaptureBlock block) {
        return PaintBox(block)!=null;
    }
    static bool ValidBox(int[] b) {
        return b!=null&&b.Length==4&&b[0]>=0&&b[1]>=0&&b[2]<=1000&&b[3]<=1000&&b[2]>b[0]&&b[3]>b[1];
    }
    internal static int[] PaintBox(VrCaptureBlock block) {
        bool verified=block.InkBox!=null;
        var box=verified?block.InkBox:block.Box;
        if(!ValidBox(box)) return null;
        int width=box[2]-box[0],height=box[3]-box[1];
        // A page/paragraph box is reading context, not permission to paint its entire background.
        if(height>(verified?320:265)||width*height>(verified?210000:135000)) return null;
        return box;
    }
    internal static RectangleF MapBox(int[] box,Size size) {
        return RectangleF.FromLTRB(box[0]*size.Width/1000f,box[1]*size.Height/1000f,
            box[2]*size.Width/1000f,box[3]*size.Height/1000f);
    }
    // Retained only for regression comparisons against the old bounded renderer.
#if VR_LAYOUT_TEST
    internal static Bitmap Render(VrCaptureResult result,Bitmap original,bool transparent,int maxEdge) {
        bool complete;
        return Render(result,original,transparent,maxEdge,out complete);
    }
    internal static Bitmap Render(VrCaptureResult result,Bitmap original,bool transparent,int maxEdge,out bool complete) {
        float scale=Math.Min(1,maxEdge/(float)Math.Max(original.Width,original.Height));
        var size=new Size(Math.Max(1,(int)Math.Round(original.Width*scale)),Math.Max(1,(int)Math.Round(original.Height*scale)));
        return Render(result,original,transparent,size,out complete);
    }
    internal static Bitmap Render(VrCaptureResult result,Bitmap original,bool transparent,Size size) {
        bool complete;
        return Render(result,original,transparent,size,out complete);
    }
    static Bitmap Render(VrCaptureResult result,Bitmap original,bool transparent,Size size,out bool complete) {
        VrCapturePaintReport report;
        var image=RenderRegions(result,original,transparent,size,out report);
        complete=report.Complete;
        return image;
    }
    internal static Bitmap RenderRegions(VrCaptureResult result,Bitmap original,bool transparent,int maxEdge,out VrCapturePaintReport report) {
        double scale=Math.Min(1,maxEdge/(double)Math.Max(original.Width,original.Height));
        var size=new Size(Math.Max(1,(int)Math.Round(original.Width*scale)),Math.Max(1,(int)Math.Round(original.Height*scale)));
        return RenderRegions(result,original,transparent,size,out report);
    }
    static Bitmap RenderRegions(VrCaptureResult result,Bitmap original,bool transparent,Size size,out VrCapturePaintReport report) {
        report=new VrCapturePaintReport(result);
        var states=report.Regions;
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
        try {
            using(var g=Graphics.FromImage(bitmap))
            using(var format=new StringFormat {FormatFlags=StringFormatFlags.LineLimit,Trimming=StringTrimming.None}) {
                g.Clear(Color.Transparent);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                if(!transparent) {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    if(original.Size==size) g.DrawImageUnscaled(original,0,0);
                    else g.DrawImage(original,new Rectangle(Point.Empty,size));
                    g.CompositingMode=CompositingMode.SourceOver;
                }
                var regions=result.Blocks.Select((block,id)=>new {Block=block,Id=id,Box=PaintBox(block)}).Where(row=>row.Box!=null).ToArray();
                foreach(var row in regions)
                    if(String.Equals(row.Block.Original.Trim(),row.Block.Translation.Trim(),StringComparison.Ordinal))
                        states[row.Id]=VrRegionPaint.Unchanged;
                var groups=regions.Where(row=>states[row.Id]!=VrRegionPaint.Unchanged&&!String.IsNullOrWhiteSpace(row.Block.Translation))
                    .GroupBy(row=>String.Join(",",row.Box)).ToArray();
                var patches=DisjointPatches(groups.Select(group=>MapBox(group.First().Box,size)).ToArray());
                long paintedArea=0;
                for(int i=0;i<groups.Length;i++) {
                    var group=groups[i];
                    var bounds=patches[i];
                    bool verified=group.Any(row=>ValidBox(row.Block.InkBox));
                    long area=(long)bounds.Width*bounds.Height;
                    if(bounds.Width<3||bounds.Height<3||(!verified&&paintedArea+area>size.Width*(long)size.Height*.72)) {
                        continue;
                    }
                    string text=String.Join("\n",group.Select(row=>row.Block.Translation));
                    float fontSize=Math.Max(9,Math.Min(size.Height*.066f,bounds.Height*.68f/Math.Max(1,group.Count())));
                    var boxColor=Background(original,bounds,size,transparent);
                    var foreground=boxColor.GetBrightness()<.53f?Color.White:Color.FromArgb(21,26,32);
                    var state=g.Save();
                    try {
                        g.SetClip(bounds);
                        using(var fill=new SolidBrush(boxColor))
                        using(var ink=new SolidBrush(foreground)) {
                            var textArea=Rectangle.Inflate(bounds,-2,-1);
                            float minimum=Math.Max(5,Math.Min(Math.Min(11,size.Width/80f),textArea.Height*.52f));
                            bool fitted=DrawFittedText(g,text,bounds,textArea,fontSize,minimum,fill,ink,format);
                            bool shortened=false;
                            if(!fitted&&group.Any(row=>row.Block.Caption!=null)) {
                                string concise=String.Join("\n",group.Select(row=>row.Block.Caption??row.Block.Translation));
                                fitted=DrawFittedText(g,concise,bounds,textArea,fontSize,minimum,fill,ink,format);
                                shortened=fitted;
                            }
                            foreach(var row in group) states[row.Id]=fitted?(shortened?VrRegionPaint.Short:VrRegionPaint.Full):VrRegionPaint.Overflow;
                            if(!fitted) {
                                var mark=new Rectangle(bounds.X,bounds.Y,Math.Min(28,bounds.Width),Math.Min(18,bounds.Height));
                                g.FillRectangle(fill,mark);
                                using(var font=new Font("Segoe UI",Math.Max(4,Math.Min(mark.Height-2,mark.Width-1)),GraphicsUnit.Pixel))
                                    g.DrawString("…",font,ink,mark.Location);
                                paintedArea+=(long)mark.Width*mark.Height;
                            } else paintedArea+=area;
                        }
                    } finally {g.Restore(state);}
                }
            }
            return bitmap;
        } catch {bitmap.Dispose();throw;}
    }

    static bool DrawFittedText(Graphics g,string text,Rectangle bounds,Rectangle area,float preferred,float minimum,
        Brush fill,Brush ink,StringFormat format) {
        if(area.Width<=0||area.Height<=0) return false;
        minimum=Math.Min(preferred,minimum);
        for(float scale=1;scale>=.72f;scale-=.24f) {
            var layout=new SizeF(area.Width/scale,area.Height);
            int steps=(int)Math.Ceiling(preferred-minimum);
            for(int step=0;step<=steps;step++) {
                float candidate=Math.Max(minimum,preferred-step);
                using(var font=new Font("Segoe UI",candidate,FontStyle.Regular,GraphicsUnit.Pixel)) {
                    int characters,lines;
                    g.MeasureString(text,font,layout,format,out characters,out lines);
                    if(characters<text.Length) continue;
                    g.FillRectangle(fill,bounds);
                    var state=g.Save();
                    try {
                        g.TranslateTransform(area.X,area.Y);
                        g.ScaleTransform(scale,1);
                        g.DrawString(text,font,ink,new RectangleF(PointF.Empty,layout),format);
                    } finally {g.Restore(state);}
                    return true;
                }
            }
        }
        return false;
    }

    static Rectangle[] DisjointPatches(RectangleF[] zones) {
        // Assign shared pixels by splitting along the line between the two anchors.
        // Each patch remains inside its original region and neither line depends on paint order.
        var patches=zones.Select(zone=>Rectangle.FromLTRB((int)Math.Ceiling(zone.Left),(int)Math.Ceiling(zone.Top),
            (int)Math.Floor(zone.Right),(int)Math.Floor(zone.Bottom))).ToArray();
        for(int i=0;i<patches.Length;i++) for(int j=i+1;j<patches.Length;j++) {
            var a=patches[i];var b=patches[j];
            var shared=Rectangle.Intersect(a,b);
            if(shared.Width<1||shared.Height<1) continue;
            float ax=zones[i].Left+zones[i].Width/2,ay=zones[i].Top+zones[i].Height/2;
            float bx=zones[j].Left+zones[j].Width/2,by=zones[j].Top+zones[j].Height/2;
            if(Math.Abs(ax-bx)/(a.Width+b.Width)>Math.Abs(ay-by)/(a.Height+b.Height)) {
                int cut=Math.Max(shared.Left,Math.Min(shared.Right,(int)Math.Round((ax+bx)/2)));
                patches[i]=ax<=bx?Rectangle.FromLTRB(a.Left,a.Top,cut,a.Bottom):Rectangle.FromLTRB(cut,a.Top,a.Right,a.Bottom);
                patches[j]=ax<=bx?Rectangle.FromLTRB(cut,b.Top,b.Right,b.Bottom):Rectangle.FromLTRB(b.Left,b.Top,cut,b.Bottom);
            } else {
                int cut=Math.Max(shared.Top,Math.Min(shared.Bottom,(int)Math.Round((ay+by)/2)));
                patches[i]=ay<=by?Rectangle.FromLTRB(a.Left,a.Top,a.Right,cut):Rectangle.FromLTRB(a.Left,cut,a.Right,a.Bottom);
                patches[j]=ay<=by?Rectangle.FromLTRB(b.Left,cut,b.Right,b.Bottom):Rectangle.FromLTRB(b.Left,b.Top,b.Right,cut);
            }
        }
        return patches;
    }
#endif
    static Color Background(Bitmap original,RectangleF area,Size size,bool transparent) {
        float inset=Math.Max(2,area.Height*.19f);
        var samples=new List<Color>(12);
        for(int i=0;i<3;i++) {
            float x=area.Left+area.Width*(i+1)/4, y=area.Top+area.Height*(i+1)/4;
            foreach(var point in new[]{new PointF(x,area.Top-inset),new PointF(x,area.Bottom+inset),
                new PointF(area.Left-inset,y),new PointF(area.Right+inset,y)}) {
                samples.Add(original.GetPixel(Math.Max(0,Math.Min(original.Width-1,(int)(point.X*original.Width/size.Width))),
                    Math.Max(0,Math.Min(original.Height-1,(int)(point.Y*original.Height/size.Height)))));
            }
        }
        return Color.FromArgb(transparent?237:255,samples.OrderBy(value=>value.GetBrightness()).ElementAt(samples.Count/2));
    }
    internal static string Save(VrCaptureResult result,string folder) {
        if(result.Png==null) throw new InvalidOperationException("Screenshot image is unavailable.");
        using(var original=Open(result.Png))
        using(var translated=Readable(result,original,original.Size,16,0)) {
            string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture);
            string path=Path.Combine(folder,stamp+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            string draft=path+".pending";
            var files=new[]{"original.png","translation.png","text.txt"};
            Directory.CreateDirectory(draft);
            try {
                File.WriteAllBytes(Path.Combine(draft,files[0]),result.Png);
                translated.Save(Path.Combine(draft,files[1]),ImageFormat.Png);
                File.WriteAllText(Path.Combine(draft,files[2]),result.Original+Environment.NewLine+Environment.NewLine+result.Translation);
                Directory.Move(draft,path);
                return path;
            } finally {
                if(Directory.Exists(draft)) {
                    foreach(string file in files) File.Delete(Path.Combine(draft,file));
                    Directory.Delete(draft);
                }
            }
        }
    }
}

}
