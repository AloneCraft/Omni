using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem
{
    /// <summary>30秒の案内。区分の端点で位置・速度・加速度を共有する。描画・品質から独立した時計を使う。</summary>
    internal static class SolarGasCinematicPath
    {
        internal static double Ease(double t) { t = Math.Clamp(t, 0, 1); return t*t*t*(10+t*(-15+6*t)); }
        internal static double Hermite(double a, double b, double va, double vb, double aa, double ab, double duration, double t)
        {
            t = Math.Clamp(t, 0, 1);
            double v=va*duration, acceleration=aa*duration*duration;
            double d=b-a-v-.5*acceleration, dv=vb*duration-v-acceleration, da=(ab-aa)*duration*duration;
            return a+v*t+.5*acceleration*t*t+(10*d-4*dv+.5*da)*t*t*t+(-15*d+7*dv-da)*Math.Pow(t,4)+(6*d-3*dv+.5*da)*Math.Pow(t,5);
        }
        internal static double Altitude(double seconds)
        {
            if (seconds <= 18) { return Hermite(80000,0,-30000,-4000,0,0,3,(seconds-15)/3); }
            if (seconds <= 26) { return Hermite(0,-40000,-4000,-4000,0,0,8,(seconds-18)/8); }
            return Hermite(-40000,-50000,-4000,0,0,0,4,(seconds-26)/4);
        }
        internal static Double3 AfterEntry(double seconds, double radius, double ringRadius, double startAngle)
        {
            double entryAngle=startAngle+90/ringRadius;
            double angle11=entryAngle+120/ringRadius, angle15=angle11+Math.PI;
            double r, height, angle;
            if (seconds <= 11)
            {
                angle=entryAngle+30*(seconds-7)/ringRadius; r=ringRadius; height=24;
            }
            else if (seconds <= 12)
            {
                angle=angle11+30*(seconds-11)/ringRadius; r=ringRadius; height=24+60000*Ease(seconds-11);
            }
            else if (seconds <= 15)
            {
                double t=(seconds-12)/3;
                angle=Hermite(angle11+30/ringRadius,angle15,30/ringRadius,100/radius,0,0,3,t);
                r=Hermite(ringRadius,radius+80000,0,-30000,0,0,3,t);
                height=60024*(1-Ease(t));
            }
            else
            {
                double t=(seconds-15)/15;
                angle=Hermite(angle15,angle15+750/radius,100/radius,0,0,0,15,t);
                r=radius+Altitude(seconds); height=0;
            }
            return new Double3(Math.Cos(angle)*r,height,Math.Sin(angle)*r);
        }
    }
}
