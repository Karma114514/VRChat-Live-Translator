using System;
using System.Drawing;

namespace VrLanguage {
internal sealed class VrSceneDismissal {
    readonly VrTransform? shutter;
    long shownAt=-1,stickSince=-1,headSince=-1,lastStick=-1,lastHead=-1;
    internal bool Invalidated {get;private set;}
    internal VrSceneDismissal(VrTransform? shutter) {this.shutter=shutter;}
    internal static bool IntentionalStick(float x,float y) {
        return Math.Abs(x)<=1.01f&&Math.Abs(y)<=1.01f&&x*x+y*y>=.42f*.42f;
    }
    internal void Shown(long now) {shownAt=now;headSince=lastHead=-1;}
    internal void Invalidate() {Invalidated=true;}
    internal void Observe(long now,bool stick,VrTransform? current) {
        if(Invalidated) return;
        if(Sustained(stick,now,40,ref stickSince,ref lastStick)) {Invalidate();return;}
        if(shownAt<0||now-shownAt<1000||!current.HasValue||!shutter.HasValue||
            !current.Value.IsValid()||!shutter.Value.IsValid()) {headSince=lastHead=-1;return;}
        var from=shutter.Value;
        var to=current.Value;
        float x=from.X-to.X,y=from.Y-to.Y,z=from.Z-to.Z;
        var rotation=from.Inverse()*to;
        if(Sustained(x*x+y*y+z*z>=.23f*.23f||rotation.XX+rotation.YY+rotation.ZZ<=2.812616f,
            now,110,ref headSince,ref lastHead))
            Invalidate();
    }
    static bool Sustained(bool active,long now,int duration,ref long since,ref long previous) {
        if(!active) {since=previous=-1;return false;}
        if(since<0||now-previous>200) since=now;
        previous=now;
        return now-since>=duration;
    }
}

internal sealed class VrGameSceneWatch {
    internal const int Width=192,Height=112;
    readonly VrCaptureGeometry eye;
    VrTransform referencePose,settlingPose;
    byte[] original;
    long candidate=-1;
    long settledSince=-1,recentLocomotion=-1000;
    static readonly float[] GameTurns={10,15,22.5f,30,45,60,90};
    static readonly int[] GameShifts={8,12,16,20,24,28,32};
    internal long SampleAfter;
    internal long LastObserved=-1;
    internal bool Sampling,Invalidated;
    internal bool MovementSuspected {get {return candidate>=0;}}

    internal VrGameSceneWatch(VrCaptureGeometry eye,VrTransform shutter,byte[] original,long now) {
        this.eye=eye;referencePose=shutter;this.original=original;SampleAfter=now;
    }
    internal void NotifyLocomotion(long now) {recentLocomotion=now;}

    internal bool Observe(byte[] frame,VrTransform head,long now) {
        if(Invalidated) return true;
        LastObserved=now;
        if(!head.IsValid()) {candidate=-1;return false;}
        var movement=eye.EyeMotion(referencePose,head);
        // Monocular samples cannot reliably remove the parallax of a large physical translation.
        if(DistanceSquared(movement)>.065f*.065f) {
            candidate=-1;
            if(settledSince<0||DistanceSquared(settlingPose.Inverse()*head)>.016f*.016f) {
                settlingPose=head;settledSince=now;
            } else if(now-settledSince>=250) {
                referencePose=head;original=frame;settledSince=-1;
            }
            return false;
        }
        settledSince=-1;
        if(!SceneChanged(frame,movement,now-recentLocomotion<=480)) {
            candidate=-1;
            return false;
        }
        if(candidate<0||now-candidate>450) candidate=now;
        else if(now-candidate>=90) Invalidated=true;
        return Invalidated;
    }

    static float DistanceSquared(VrTransform pose) {return pose.X*pose.X+pose.Y*pose.Y+pose.Z*pose.Z;}
    bool SceneChanged(byte[] frame,VrTransform rotation,bool usedStick) {
        int available,changed,quadrants;
        Compare(frame,rotation,out available,out changed,out quadrants);
        if(usedStick&&available>=8&&changed*100>=available*58&&ThreeQuadrants(quadrants)) return true;
        if(available>=12&&changed*100>=available*58&&ThreeQuadrants(quadrants)) {
            foreach(float degrees in GameTurns)
                if(AlignedYaw(frame,rotation,degrees)||AlignedYaw(frame,rotation,-degrees)) return true;
        }
        if(rotation.XX+rotation.YY+rotation.ZZ<2.99998f||DistanceSquared(rotation)>.01f*.01f) return false;
        foreach(int distance in GameShifts) {
            if(SharedShift(frame,distance,0)||SharedShift(frame,-distance,0)||
                SharedShift(frame,0,distance/2)||SharedShift(frame,0,-distance/2)||
                SharedShift(frame,distance,distance/2)||SharedShift(frame,-distance,-distance/2)) return true;
        }
        return false;
    }
    bool AlignedYaw(byte[] frame,VrTransform rotation,float degrees) {
        double angle=degrees*Math.PI/180;
        float cos=(float)Math.Cos(angle),sin=(float)Math.Sin(angle);
        var yaw=new VrTransform {XX=cos,YY=1,ZZ=cos,XZ=sin,ZX=-sin};
        int available,changed,quadrants;
        Compare(frame,rotation*yaw,out available,out changed,out quadrants);
        return available>=8&&changed*100<=available*17;
    }
    static bool ThreeQuadrants(int quadrants) {
        return quadrants==7||quadrants==11||quadrants==13||quadrants==14||quadrants==15;
    }
    void Compare(byte[] frame,VrTransform rotation,out int available,out int changed,out int quadrants) {
        available=changed=quadrants=0;
        // Multiple independent background patches are required. Blank walls, particles and
        // foreground occlusion alone cannot provide a reliable camera-motion vote.
        for(int y=19;y<=93;y+=18) for(int x=24;x<=168;x+=24) {
            int originalSum=0,currentSum=0,contrast=0,delta=0;
            for(int oy=-4;oy<=4;oy+=2) for(int ox=-4;ox<=4;ox+=2) {
                int first=original[(y+oy)*Width+x+ox];
                var uv=eye.Reproject(new PointF((x+ox+.5f)/Width,(y+oy+.5f)/Height),rotation);
                float u=uv.X*Width-.5f,v=uv.Y*Height-.5f;
                if(u<1||v<1||u>=Width-2||v>=Height-2) goto NextPatch;
                int second=Interpolate(frame,u,v);
                originalSum+=first;currentSum+=second;
                if(ox>-4) contrast+=Math.Abs(first-original[(y+oy)*Width+x+ox-2]);
                if(oy>-4) contrast+=Math.Abs(first-original[(y+oy-2)*Width+x+ox]);
                delta+=Math.Abs(first-second);
            }
            if(contrast<270||originalSum<200||currentSum<200) continue;
            available++;
            if(delta-Math.Abs(originalSum-currentSum)*.85>Math.Max(210,contrast*.29)) {
                changed++;
                quadrants|=1<<((x<96?0:1)+(y<56?0:2));
            }
            NextPatch:;
        }
    }

    bool SharedShift(byte[] frame,int dx,int dy) {
        int votes=0,quadrants=0,textured=0;
        for(int y=22;y<=92;y+=14) for(int x=26;x<=166;x+=20) {
            int u=x+dx,v=y+dy;
            if(u<5||v<5||u>=Width-5||v>=Height-5) continue;
            int energy=0,still=0,shifted=0;
            for(int oy=-4;oy<=4;oy+=2) for(int ox=-4;ox<=2;ox+=2) {
                int at=(y+oy)*Width+x+ox,next=(v+oy)*Width+u+ox;
                int edge=original[at+2]-original[at];
                energy+=Math.Abs(edge);
                still+=Math.Abs(edge-(frame[at+2]-frame[at]));
                shifted+=Math.Abs(edge-(frame[next+2]-frame[next]));
            }
            if(energy<82) continue;
            textured++;
            if(still<80||shifted*100>still*51||shifted*100>energy*72) continue;
            votes++;
            quadrants|=1<<((x<96?0:1)+(y<56?0:2));
        }
        return votes>=6&&votes*100>=textured*67&&ThreeQuadrants(quadrants);
    }

    static int Interpolate(byte[] frame,float u,float v) {
        int x=(int)u,y=(int)v,at=y*Width+x;
        u-=x;v-=y;
        return (int)((frame[at]*(1-u)+frame[at+1]*u)*(1-v)+
            (frame[at+Width]*(1-u)+frame[at+Width+1]*u)*v+.5f);
    }
}
}
