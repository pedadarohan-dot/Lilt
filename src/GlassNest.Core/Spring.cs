// Adapted from Smooth motion, https://github.com/fursonek/smooth
// commit 0b93af734ee2cc3ff02f89d10e24eb874bd22107, crates/motion/src/lib.rs.
// Copyright (c) 2026 Smooth contributors. MIT license (see third-party/smooth-motion).
using System.Diagnostics;
namespace GlassNest.Core;
public readonly record struct Spring(double Omega,double Zeta)
{
    public (double X,double V) Sample(double x0,double v0,double target,double t)
    {
        double w=Omega,z=Zeta,d=x0-target;
        if(t<=0)return(x0,v0);
        if(Math.Abs(z-1)<.001){double c=v0+w*d,e=Math.Exp(-w*t);return(target+(d+c*t)*e,(c-w*(d+c*t))*e);}
        if(z<1){double wd=w*Math.Sqrt(1-z*z),e=Math.Exp(-z*w*t),b=(v0+z*w*d)/wd,s=Math.Sin(wd*t),c=Math.Cos(wd*t);double x=e*(d*c+b*s),v=-z*w*x+e*wd*(b*c-d*s);return(target+x,v);}
        double q=w*Math.Sqrt(z*z-1),r1=-z*w+q,r2=-z*w-q,c2=(v0-r1*d)/(r2-r1),c1=d-c2,e1=Math.Exp(r1*t),e2=Math.Exp(r2*t);
        return(target+c1*e1+c2*e2,c1*r1*e1+c2*r2*e2);
    }
    public double Settle(double eps)=>-Math.Log(eps)/(Zeta<=1?Zeta*Omega:Omega*(Zeta-Math.Sqrt(Zeta*Zeta-1)));
}
public static class Motion
{
    public static Spring Panel=new(15,.78),Retreat=new(19,1),Follow=new(22,.82),Feedback=new(32,1),Bounce=new(25,.42);
    public const double ContentInMs=150,ContentOutMs=80,HopMs=520,BloomMs=420;
}
public sealed class Animated(double initial)
{
    double from=initial, velocity=0,target=initial,start=0;
    bool instant=true;
    Spring spring=Motion.Panel;
    public double Target=>target;
    public (double X,double V) At(double now)=>instant||Settled(now)?(target,0):spring.Sample(from,velocity,target,now-start);
    public bool Settled(double now)=>instant||now-start>spring.Settle(.0005);
    public void Go(double now,double value,Spring next,bool reduced=false)
    {
        var (x,v)=At(now);from=reduced?value:x;velocity=reduced?0:v;target=value;start=now;spring=next;instant=reduced||(Math.Abs(x-value)<.0001&&Math.Abs(v)<.001);
    }
    public static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
}

// Pure geometry shared by the native renderer and unit tests. Compact and
// expanded use one tile size; extra rows are clipped instead of reflowing.
public static class FolderMotionGeometry
{
    public static (double W,double H) Size(int columns,int rows,int iconSize,int count,bool expanded,double workWidth,double workHeight)
    {
        int visibleRows=expanded?Math.Max(rows,(int)Math.Ceiling(count/(double)columns)):rows;
        double tile=iconSize+26;
        return (Math.Min(44+columns*tile,Math.Max(200,workWidth-24)),Math.Min(84+visibleRows*tile,Math.Max(180,workHeight-32)));
    }
}
