using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace VrLanguage {
internal sealed class VrCaptureGeometry {
    internal const int GuideWidth=960;
    readonly VrTransform headToEye;
    readonly float left,top,width,height;
    readonly PointF[] boundary;
    internal readonly PointF Focus;

    internal VrCaptureGeometry(VrTransform eye,float left,float right,float top,float bottom,PointF[] boundary=null) {
        float width=right-left,height=bottom-top;
        if(!eye.IsValid()||!(width>.2f&&width<8&&height>.2f&&height<8)||
            !(Math.Abs(left)<4&&Math.Abs(right)<4&&Math.Abs(top)<4&&Math.Abs(bottom)<4))
            throw new InvalidOperationException("SteamVR returned an invalid eye projection.");
        this.left=left;this.top=top;this.width=width;this.height=height;
        headToEye=eye.Inverse();this.boundary=boundary;
        // Project the head's forward direction into the asymmetric left-eye texture.
        Focus=eye.ZZ>.1f?new PointF(Unit((-eye.ZX/eye.ZZ-left)/width),Unit((eye.ZY/eye.ZZ-top)/height)):
            new PointF(.5f,.5f);
    }
    internal static float Unit(float value) {return Math.Max(0,Math.Min(1,value));}
    internal VrTransform EyeMotion(VrTransform first,VrTransform next) {
        return headToEye*next.Inverse()*first*headToEye.Inverse();
    }
    internal PointF Reproject(PointF reference,VrTransform direction) {
        float x=left+reference.X*width,y=-(top+reference.Y*height);
        float depth=direction.ZZ-direction.ZX*x-direction.ZY*y;
        if(depth<=.001f) return new PointF(-1,-1);
        return new PointF(((direction.XX*x+direction.XY*y-direction.XZ)/depth-left)/width,
            (-(direction.YX*x+direction.YY*y-direction.YZ)/depth-top)/height);
    }

    internal static RectangleF Whole {get {return new RectangleF(0,0,1,1);}}
    // Coordinates on the flat viewfinder are metres from the head axis, with Y up.
    internal PointF Project(VrTransform planeInHead,float x,float y,out float depth) {
        return ProjectEye(headToEye*planeInHead,x,y,out depth);
    }
    PointF ProjectEye(VrTransform plane,float x,float y,out float depth) {
        depth=-(plane.Z+plane.ZX*x+plane.ZY*y);
        if(!(depth>.02f)) return new PointF(-10,-10);
        return new PointF(((plane.X+plane.XX*x+plane.XY*y)/depth-left)/width,
            (-(plane.Y+plane.YX*x+plane.YY*y)/depth-top)/height);
    }
    internal const float Distance=1.15f;
    internal static VrTransform Front {get{return VrTransform.At(0,0,-Distance);}}
    PointF OnFront(float u,float v) {
        var eye=headToEye.Inverse();
        float x=left+u*width,y=-(top+v*height);
        float z=eye.ZX*x+eye.ZY*y-eye.ZZ;
        if(z>=-.05f) throw new InvalidOperationException("Capture projection cannot be displayed on the view plane.");
        float k=(-Distance-eye.Z)/z;
        return new PointF(eye.X+k*(eye.XX*x+eye.XY*y-eye.XZ),eye.Y+k*(eye.YX*x+eye.YY*y-eye.YZ));
    }
    internal RectangleF FrontBounds(Rectangle crop,Size mirror) {
        var a=OnFront(crop.Left/(float)mirror.Width,crop.Top/(float)mirror.Height);
        var b=OnFront(crop.Right/(float)mirror.Width,crop.Bottom/(float)mirror.Height);
        return RectangleF.FromLTRB(a.X,b.Y,b.X,a.Y);
    }
    internal bool Visible(float x,float y,bool optical) {
        return Visible(Front,x,y,optical);
    }
    internal bool Visible(VrTransform plane,float x,float y,bool optical) {
        float depth;
        var p=Project(plane,x,y,out depth);
        if(!Whole.Contains(p)) return false;
        if(!optical||boundary==null) return true;
        bool inside=false;
        for(int i=0,j=boundary.Length-1;i<boundary.Length;j=i++) {
            var a=boundary[i];var b=boundary[j];
            if((a.Y>p.Y)!=(b.Y>p.Y)&&p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
        }
        return inside;
    }
    static float Largest(float upper,Func<float,bool> fits) {
        float lower=0;
        for(int i=0;i<16;i++) {float mid=(lower+upper)/2;if(fits(mid)) lower=mid;else upper=mid;}
        return lower;
    }
    internal static SizeF CommonFrame(VrCaptureGeometry a,VrCaptureGeometry b,bool optical=true) {
        Func<float,float,bool> visible=(x,y)=>a.Visible(x,y,optical)&&b.Visible(x,y,optical);
        if(!visible(0,0)) throw new InvalidOperationException("No common forward field of view.");
        float w=Largest(4,x=>visible(x,0)&&visible(-x,0));
        float h=Largest(4,y=>visible(0,y)&&visible(0,-y));
        float scale=Largest(1,k=>{
            for(int i=-4;i<=4;i++) {
                float t=i/4f;
                if(!visible(k*w*t,k*h)||!visible(k*w*t,-k*h)||
                    !visible(k*w,k*h*t)||!visible(-k*w,k*h*t)) return false;
            }
            return true;
        });
        if(w*scale<.1f||h*scale<.1f) throw new InvalidOperationException("Invalid common field of view.");
        return new SizeF(2*w*scale,2*h*scale);
    }

    internal static Size DefaultFullScale(VrCaptureGeometry a,VrCaptureGeometry b) {
        var optical=CommonFrame(a,b);
        var available=CommonFrame(a,b,false);
        // A rounded lens contour shouldn't reduce the height of the entire image. Use the
        // centre column for vertical framing and retain the more selective horizontal default.
        float vertical=Largest(available.Height/2,y=>a.Visible(0,y,true)&&a.Visible(0,-y,true)&&
            b.Visible(0,y,true)&&b.Visible(0,-y,true));
        return new Size(Math.Max(50,(int)Math.Round(94*optical.Width/available.Width)),
            Math.Max(50,(int)Math.Round(196*vertical/available.Height)));
    }

    internal static Rectangle FitImage(Rectangle area,Size image) {
        float scale=Math.Min(area.Width/(float)image.Width,area.Height/(float)image.Height);
        var size=new Size(Math.Max(1,(int)Math.Round(image.Width*scale)),Math.Max(1,(int)Math.Round(image.Height*scale)));
        return new Rectangle(area.X+(area.Width-size.Width)/2,area.Y+(area.Height-size.Height)/2,size.Width,size.Height);
    }
    internal static Rectangle Normalize(Point first,Point last,Rectangle bounds) {
        var a=Clamp(first,bounds);
        var b=Clamp(last,bounds);
        return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
    }
    internal static Point Clamp(Point point,Rectangle bounds) {
        return new Point(Math.Max(bounds.Left,Math.Min(bounds.Right,point.X)),Math.Max(bounds.Top,Math.Min(bounds.Bottom,point.Y)));
    }
    internal static Rectangle PixelCrop(RectangleF region,int width,int height) {
        var crop=RectangleF.Intersect(Whole,region);
        return Rectangle.FromLTRB((int)Math.Floor(crop.Left*width),(int)Math.Floor(crop.Top*height),
            Math.Min(width,(int)Math.Ceiling(crop.Right*width)),Math.Min(height,(int)Math.Ceiling(crop.Bottom*height)));
    }
}
internal struct VrCapturePlacement {
    internal readonly VrTransform World;
    internal readonly SizeF Meters;
    internal VrCapturePlacement(VrTransform worldPlane,RectangleF area) {
        World=worldPlane*VrTransform.At(area.X+area.Width/2,-(area.Y+area.Height/2),0);
        Meters=area.Size;
    }
    internal static VrCapturePlacement Full(VrTransform head,RectangleF up) {
        return new VrCapturePlacement(head*VrCaptureGeometry.Front,new RectangleF(up.X,-up.Bottom,up.Width,up.Height));
    }
    internal bool Valid {get {return Meters.Width>0&&Meters.Height>0&&World.IsValid();}}
    internal Size TextureSize {
        get {
            float scale=1440f/Math.Max(Meters.Width,Meters.Height);
            return new Size(Math.Max(1,(int)Math.Round(scale*Meters.Width)),Math.Max(1,(int)Math.Round(scale*Meters.Height)));
        }
    }
}

// Four corners carry eye-space depth so a tilted selection can be sampled in perspective.
internal sealed class VrProjectedCrop {
    readonly PointF[] uv=new PointF[4];
    readonly float[] z=new float[4];
    internal readonly Rectangle Pixels;
    readonly Size eyeSize;
    internal VrProjectedCrop(VrCaptureGeometry eye,VrTransform plane,RectangleF meters,Size size,int moveX=0,int moveY=0) {
        eyeSize=size;
        for(int i=0;i<4;i++) {
            uv[i]=eye.Project(plane,(i%2==0)?meters.Left:meters.Right,i<2?-meters.Top:-meters.Bottom,out z[i]);
            if(z[i]<.02f||uv[i].X<-.12f||uv[i].Y<-.12f||uv[i].X>1.12f||uv[i].Y>1.12f)
                throw new InvalidOperationException("Selection outside the captured eye.");
            uv[i]=new PointF(VrCaptureGeometry.Unit(uv[i].X+moveX/100f),VrCaptureGeometry.Unit(uv[i].Y+moveY/100f));
        }
        float x=1,y=1,r=0,b=0;
        foreach(var p in uv) {x=Math.Min(x,p.X);y=Math.Min(y,p.Y);r=Math.Max(r,p.X);b=Math.Max(b,p.Y);}
        Pixels=VrCaptureGeometry.PixelCrop(RectangleF.FromLTRB(x,y,r,b),size.Width,size.Height);
        if(Pixels.Width<8||Pixels.Height<8) throw new InvalidOperationException("Selection too small.");
    }
    internal Bitmap Rectify(Bitmap image,CancellationToken token) {
        if(image.Size!=Pixels.Size) throw new InvalidOperationException("Mirror readback dimensions changed.");
        // The usual case is a front-facing, axis-aligned rectangle. Keep its original pixels.
        if(Math.Abs(uv[0].Y-uv[1].Y)*eyeSize.Height<.5f&&Math.Abs(uv[0].X-uv[2].X)*eyeSize.Width<.5f&&
            Math.Abs(uv[2].Y-uv[3].Y)*eyeSize.Height<.5f&&Math.Abs(uv[1].X-uv[3].X)*eyeSize.Width<.5f&&
            uv[1].X>uv[0].X&&uv[2].Y>uv[0].Y) return image;
        int w=Math.Max(1,(int)Math.Round((Length(0,1)+Length(2,3))/2));
        int h=Math.Max(1,(int)Math.Round((Length(0,2)+Length(1,3))/2));
        var output=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        try {
            var src=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try {
                int stride=src.Stride/4,lastX=image.Width-1,lastY=image.Height-1;
                var data=new int[stride*image.Height];
                Marshal.Copy(src.Scan0,data,0,data.Length);
                var dst=output.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
                try {
                    var row=new int[w];
                    for(int j=0;j<h;j++) {
                        token.ThrowIfCancellationRequested();
                        double v=(j+.5)/h;
                        double d=z[0]+v*(z[2]-z[0]), dx=(z[1]-z[0])/(double)w;
                        double ax=uv[0].X*z[0],ay=uv[0].Y*z[0];
                        double sx=(uv[1].X*z[1]-ax)/w,sy=(uv[1].Y*z[1]-ay)/w;
                        ax+=v*(uv[2].X*z[2]-ax)+.5*sx;ay+=v*(uv[2].Y*z[2]-ay)+.5*sy;d+=.5*dx;
                        for(int i=0;i<w;i++,d+=dx,ax+=sx,ay+=sy) {
                            int px=Math.Max(0,Math.Min(lastX,(int)(ax/d*eyeSize.Width)-Pixels.X));
                            int py=Math.Max(0,Math.Min(lastY,(int)(ay/d*eyeSize.Height)-Pixels.Y));
                            row[i]=data[py*stride+px];
                        }
                        Marshal.Copy(row,0,IntPtr.Add(dst.Scan0,j*dst.Stride),w);
                    }
                } finally {output.UnlockBits(dst);}
            } finally {image.UnlockBits(src);}
            return output;
        } catch {output.Dispose();throw;}
    }
    double Length(int a,int b) {
        double x=(uv[a].X-uv[b].X)*eyeSize.Width,y=(uv[a].Y-uv[b].Y)*eyeSize.Height;
        return Math.Sqrt(x*x+y*y);
    }
}

}
