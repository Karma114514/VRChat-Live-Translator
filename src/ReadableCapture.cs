using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;

namespace VrLanguage {
internal static partial class VrCaptureArtwork {
    internal static Bitmap Readable(VrCaptureResult result,Bitmap source,Size size,float px,int scroll) {
        VrCapturePaintReport report;
        return Readable(result,source,size,px,scroll,out report);
    }
    // Measure and paint at the final output resolution, never compress glyphs.
    internal static Bitmap Readable(VrCaptureResult result,Bitmap source,Size size,float px,int scroll,out VrCapturePaintReport report,Rectangle reserved=default(Rectangle)) {
        report=new VrCapturePaintReport(result);
        var image=new Bitmap(Math.Max(1,size.Width),Math.Max(1,size.Height));
        try {
            using(var g=Graphics.FromImage(image))
            using(var font=new Font("Segoe UI",px,GraphicsUnit.Pixel)) {
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                var canvas=new Rectangle(Point.Empty,size);
                if(size==source.Size) g.DrawImageUnscaled(source,0,0);
                else g.DrawImage(source,canvas);
                var boxes=result.Blocks.Select(b=>Positioned(b)?Rectangle.Round(MapBox(PaintBox(b),size)):Rectangle.Empty).ToArray();
                var occupied=new List<Rectangle>();
                var missing=new List<int>();
                for(int i=0;i<boxes.Length;i++) {
                    var block=result.Blocks[i];
                    string text=block.Translation;
                    if(String.IsNullOrWhiteSpace(text)) continue;
                    var origin=boxes[i];
                    if(origin.IsEmpty) {missing.Add(i);continue;}
                    if(text.Trim()==block.Original.Trim()) {report.Regions[i]=VrRegionPaint.Unchanged;occupied.Add(origin);continue;}
                    var patch=Rectangle.Empty;
                    using(var format=ReadingFormat(text)) {
                        foreach(int extra in new[]{0,(int)px*3,(int)px*8}) {
                            int w=Math.Min(size.Width,origin.Width+extra);
                            // OCR boxes may omit punctuation or the last glyph. Extend only across a continuous ink run.
                            if(extra==0&&origin.Width>0) w=Math.Min(size.Width,w+TrailingInk(source,origin,size,px));
                            if(w<px+5) continue;
                            var measured=g.MeasureString(text,font,w-4,format);
                            int h=Math.Max(origin.Height,(int)Math.Ceiling(measured.Height)+4);
                            if(h>Math.Min(size.Height,origin.Height+px*3)||measured.Width>w-3) continue;
                            var candidate=new Rectangle(Math.Max(0,Math.Min(origin.Left,size.Width-w)),
                                Math.Max(0,Math.Min(origin.Top-(h-origin.Height)/2,size.Height-h)),w,h);
                            if(candidate.IntersectsWith(reserved)||occupied.Any(candidate.IntersectsWith)||boxes.Where((b,j)=>j!=i&&!b.IsEmpty).Any(candidate.IntersectsWith)) continue;
                            patch=candidate;break;
                        }
                        if(patch.IsEmpty) {missing.Add(i);continue;}
                        occupied.Add(patch);
                        Color bg=Background(source,patch,size,false);
                        bool light=bg.GetBrightness()>.55;
                        int v=light?255:0;
                        using(var fill=new SolidBrush(Color.FromArgb((bg.R*2+v)/3,(bg.G*2+v)/3,(bg.B*2+v)/3))) g.FillRectangle(fill,patch);
                        format.LineAlignment=StringAlignment.Center;
                        g.DrawString(text,font,light?Brushes.Black:Brushes.White,Rectangle.Inflate(patch,-2,-1),format);
                        report.Regions[i]=VrRegionPaint.Full;
                    }
                }
                if(missing.Count>0) {
                    var area=canvas;
                    string content=result.Translation;
                    if(occupied.Count>0) {
                        int top=occupied.Min(b=>b.Top),bottom=occupied.Max(b=>b.Bottom);
                        var band=top>size.Height-bottom?new Rectangle(0,0,size.Width,top):new Rectangle(0,bottom,size.Width,size.Height-bottom);
                        if(band.Height>px*2.5) {area=band;content=String.Join("\n",missing.Select(i=>result.Blocks[i].Translation));}
                    }
                    if(!reserved.IsEmpty&&reserved.IntersectsWith(area)) {
                        if(area.Bottom-reserved.Bottom<px*2) {area=canvas;content=result.Translation;}
                        area=Rectangle.FromLTRB(area.Left,reserved.Bottom,area.Right,area.Bottom);
                    }
                    int pad=Math.Min(8,Math.Min(area.Width,area.Height)/8);
                    var viewport=Rectangle.Inflate(area,-pad,-pad);
                    using(var format=ReadingFormat(content)) {
                        format.FormatFlags|=StringFormatFlags.NoClip;
                        int width=Math.Max(1,viewport.Width-5);
                        int height=(int)Math.Ceiling(g.MeasureString(content,font,width,format).Height)+3;
                        report.ScrollRange=Math.Max(0,height-viewport.Height);
                        scroll=Math.Max(0,Math.Min(scroll,report.ScrollRange));
                        var panel=new Rectangle(area.Left,area.Top,area.Width,Math.Min(area.Height,height+pad*2));
                        foreach(int index in missing) {
                            if(!boxes[index].IsEmpty) {
                                var mask=Rectangle.Intersect(canvas,Rectangle.Inflate(boxes[index],2,3));
                                using(var cover=new SolidBrush(Background(source,mask,size,false)))g.FillRectangle(cover,mask);
                            }
                        }
                        using(var fill=new SolidBrush(Color.FromArgb(246,20,22,34))) g.FillRectangle(fill,panel);
                        g.SetClip(viewport);
                        g.DrawString(content,font,Brushes.White,new RectangleF(viewport.X,viewport.Y-scroll,width,height),format);
                        if(report.ScrollRange>0) {
                            int thumb=Math.Min(viewport.Height,Math.Max(6,viewport.Height*viewport.Height/height));
                            g.FillRectangle(Brushes.Lavender,viewport.Right-3,viewport.Top+scroll*(viewport.Height-thumb)/report.ScrollRange,3,thumb);
                        }
                    }
                    foreach(int i in missing) report.Regions[i]=VrRegionPaint.Full;
                }
            }
            return image;
        } catch {image.Dispose();throw;}
    }
    static int TrailingInk(Bitmap source,Rectangle box,Size size,float px) {
        if(box.Right>=size.Width||box.Height<3)return 0;
        float sx=(float)source.Width/size.Width,sy=(float)source.Height/size.Height;
        int start=Math.Max(0,(int)(box.Right*sx));
        int last=Math.Min(source.Width,start+(int)(px*2*sx));
        int top=Math.Max(0,(int)(box.Top*sy)),bottom=Math.Min(source.Height,(int)(box.Bottom*sy));
        int end=start;
        for(int x=start;x<last;x+=Math.Max(1,(int)sx)) {
            float lo=1,hi=0;
            for(int y=top;y<bottom;y+=Math.Max(1,(bottom-top)/12)) {
                float value=source.GetPixel(x,y).GetBrightness();lo=Math.Min(lo,value);hi=Math.Max(hi,value);
            }
            if(hi-lo>.38f)end=x+1;
            else if(x-end>px*sx*.56f)break;
        }
        return end==start?0:Math.Min(size.Width-box.Right,(int)Math.Ceiling((end-start)/sx)+2);
    }
    static StringFormat ReadingFormat(string text) {
        var f=new StringFormat {Trimming=StringTrimming.None};
        char first=text.FirstOrDefault(Char.IsLetter);
        if(first>=0x590&&first<=0x8ff) f.FormatFlags|=StringFormatFlags.DirectionRightToLeft;
        return f;
    }
}
}
