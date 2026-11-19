using System;

namespace Omni.Earth.Demo{
    /// <summary>
    /// 決まった飛行の道筋(R5)。宇宙からベルニナの峰をかすめ、尾根沿いに北へ降り、谷の森の目の高さまで。
    /// 点は「時刻 s、緯度、経度、足元の地面からの高さ m、向き(0 = 北)、俯角(0 = 水平)」。点の間は Catmull-Rom でなめらかにつなぎ、
    /// 高さは対数でつなぐ(宇宙から目の高さまで、同じ割合で降りる)。向きは近い回り方でつなぐ。
    /// 再生(<see cref="EarthFlight"/>)と撮影(EarthCapture の flight:)が同じ道筋を使う。
    /// </summary>
    public static class EarthFlightPath{
        public readonly struct Pose{
            public readonly double Latitude,Longitude,AltitudeMeters,Heading,Pitch;
            public Pose(double latitude,double longitude,double altitudeMeters,double heading,double pitch){
                this.Latitude=latitude;this.Longitude=longitude;this.AltitudeMeters=altitudeMeters;this.Heading=heading;this.Pitch=pitch;
            }
        }

        /// <summary>点(時刻 s、緯度、経度、高さ m、向き、俯角)。向きは前の点との差が 180 度以内になるように書く。</summary>
        public static readonly double[][] Keys={
            new[]{ 0.0, 45.80, 9.20, 2.0e7, 30.0, -90.0},  // 宇宙(地球の全体)
            new[]{ 8.0, 46.20, 9.70, 4.0e5, 30.0, -60.0},  // アルプスの上 400 km
            new[]{16.0, 46.31, 9.84, 4.0e4, 20.0, -25.0},  // 40 km。ベルニナが見えてくる
            new[]{24.0, 46.35, 9.87, 5.0e3, 15.0, -12.0},  // 5 km。峰へ近づく
            new[]{32.0, 46.38, 9.89, 1.2e3, 10.0, -8.0},   // 雲の海の上で峰をかすめる(実在の雲が谷を覆う。この後 5 秒ほどで雲を突き抜けて降りる)
            new[]{42.0, 46.41, 9.90, 3.0e2, -10.0, -10.0}, // 尾根沿いに北へ
            new[]{52.0, 46.445, 9.89, 1.5e2, 5.0, -6.0},   // 谷へ降りる
            new[]{62.0, 46.478, 9.900, 4.0e1, 20.0, -3.0},
            new[]{70.0, 46.488, 9.905, 1.7, 20.0, 0.0},    // ポントレジーナの森(海抜 約 1,815 m)の目の高さ
        };

        public static double Duration=>Keys[Keys.Length-1][0];

        /// <summary>時刻 t(秒。範囲の外は端の姿勢)の姿勢。</summary>
        public static Pose Evaluate(double t){
            t=Math.Clamp(t,0.0,Duration);
            int i=0;
            while(i<Keys.Length-2&&t>Keys[i+1][0]){i++;}
            double t0=Keys[i][0],t1=Keys[i+1][0];
            double u=(t-t0)/(t1-t0);
            double[] a=Keys[Math.Max(i-1,0)],b=Keys[i],c=Keys[i+1],d=Keys[Math.Min(i+2,Keys.Length-1)];
            double lat=CatmullRom(a[1],b[1],c[1],d[1],u);
            double lon=CatmullRom(a[2],b[2],c[2],d[2],u);
            // 高さは対数で、行き過ぎない単調な 3 次でつなぐ(Catmull-Rom では、350 m → 300 m の区間で 300.2 m まで戻って上がった)
            double altitude=Math.Exp(Monotone(Math.Log(a[3]),Math.Log(b[3]),Math.Log(c[3]),Math.Log(d[3]),a[0],b[0],c[0],d[0],u));
            double heading=CatmullRom(a[4],b[4],c[4],d[4],u);
            double pitch=Math.Clamp(CatmullRom(a[5],b[5],c[5],d[5],u),-90.0,89.0);
            return new Pose(lat,lon,altitude,heading,pitch);
        }

        // 単調な 3 次 Hermite(Fritsch-Carlson)。点の傾きは、両側の区間の傾きの向きが違えば 0、同じなら調和平均。区間の中で値は両端の間に収まる。
        private static double Monotone(double p0,double p1,double p2,double p3,double t0,double t1,double t2,double t3,double u){
            double h=t2-t1;
            double d0=t1>t0?(p1-p0)/(t1-t0):(p2-p1)/h,d1=(p2-p1)/h,d2=t3>t2?(p3-p2)/(t3-t2):d1;
            double m1=Tangent(d0,d1),m2=Tangent(d1,d2);
            double u2=u*u,u3=u2*u;
            return (2*u3-3*u2+1)*p1+(u3-2*u2+u)*h*m1+(-2*u3+3*u2)*p2+(u3-u2)*h*m2;
        }

        private static double Tangent(double a,double b)=>a*b<=0?0:2*a*b/(a+b);

        private static double CatmullRom(double p0,double p1,double p2,double p3,double u){
            double u2=u*u,u3=u2*u;
            return 0.5*(2*p1+(-p0+p2)*u+(2*p0-5*p1+4*p2-p3)*u2+(-p0+3*p1-3*p2+p3)*u3);
        }
    }
}
