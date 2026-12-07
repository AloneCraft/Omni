using System;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の決まった飛行の道筋(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「カメラ」)。宇宙(インドの上)から、ヒマラヤの上空 → チベット高原の西 → カイラス山の近くの地上(目の高さ)まで。
    /// 雲の画像で雲の薄い所(低い区間で 6〜17%)を通る(雲の層の中を通ると画面が真っ白になる。エベレストの南は 50〜70% だった)。
    /// 点は「時刻 s、緯度、経度、足元の地面からの高さ m、向き(0 = 北)、俯角(0 = 水平)」。点の間は Catmull-Rom でつなぎ、高さは対数で単調につなぐ
    /// (今の Earth の EarthFlightPath と同じつなぎ方)。再生(<see cref="Earth2Flight"/>)と撮影・測定(Earth2Capture の flight)が同じ道筋を使う。
    /// </summary>
    public static class Earth2FlightPath{
        public readonly struct Pose{
            public readonly double Latitude,Longitude,AltitudeMeters,Heading,Pitch;
            public Pose(double latitude,double longitude,double altitudeMeters,double heading,double pitch){
                this.Latitude=latitude;this.Longitude=longitude;this.AltitudeMeters=altitudeMeters;this.Heading=heading;this.Pitch=pitch;
            }
        }

        /// <summary>点(時刻 s、緯度、経度、高さ m、向き、俯角)。向きは前の点との差が 180 度以内になるように書く。</summary>
        public static readonly double[][] Keys={
            new[]{ 0.0, 22.0, 80.0, 2.0e7, 10.0, -90.0},   // 宇宙(地球の全体。インドとヒマラヤ)
            new[]{ 8.0, 27.0, 81.0, 4.0e5, 10.0, -55.0},   // 400 km。ヒマラヤの山並みが見えてくる
            new[]{16.0, 30.0, 81.3, 4.0e4, 10.0, -20.0},   // 40 km。チベット高原の西へ
            new[]{24.0, 30.6, 81.3, 8.0e3, 15.0, -12.0},   // 8 km。雲の薄い所(雲の画像で 17%)から降りる
            new[]{32.0, 30.85, 81.35, 1.5e3, 20.0, -8.0},  // 1.5 km(13%)
            new[]{42.0, 31.0, 81.42, 3.0e2, 0.0, -6.0},    // 高原の上を北へ
            new[]{52.0, 31.12, 81.47, 6.0e1, -60.0, -3.0}, // カイラス山の方へ向きを変える
            new[]{60.0, 31.18, 81.5, 1.7, -124.0, 3.0},    // 高原の地上(雲 6%)の目の高さから、南西のカイラス山を見上げる
        };

        public static double Duration=>Keys[Keys.Length-1][0];

        /// <summary>時刻 t(秒。範囲の外は端の姿勢)の姿勢。</summary>
        public static Pose Evaluate(double t)=>Evaluate(Keys,t);

        /// <summary>点の列(最初の 6 列は <see cref="Keys"/> と同じ。後ろに列があっても無視する)の時刻 t の姿勢。脚本(<see cref="Earth2Cinematic"/>)も同じつなぎ方を使う。</summary>
        public static Pose Evaluate(double[][] keys,double t){
            t=Math.Clamp(t,0.0,keys[keys.Length-1][0]);
            int i=0;
            while(i<keys.Length-2&&t>keys[i+1][0]){i++;}
            double t0=keys[i][0],t1=keys[i+1][0];
            double u=(t-t0)/(t1-t0);
            double[] a=keys[Math.Max(i-1,0)],b=keys[i],c=keys[i+1],d=keys[Math.Min(i+2,keys.Length-1)];
            double lat=CatmullRom(a[1],b[1],c[1],d[1],u);
            double lon=CatmullRom(a[2],b[2],c[2],d[2],u);
            double altitude=Math.Exp(Monotone(Math.Log(a[3]),Math.Log(b[3]),Math.Log(c[3]),Math.Log(d[3]),a[0],b[0],c[0],d[0],u));
            double heading=CatmullRom(a[4],b[4],c[4],d[4],u);
            double pitch=Math.Clamp(CatmullRom(a[5],b[5],c[5],d[5],u),-90.0,89.0);
            return new Pose(lat,lon,altitude,heading,pitch);
        }

        // 単調な 3 次 Hermite(Fritsch-Carlson)。区間の中で値は両端の間に収まる(高さが行き過ぎて戻らない)。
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
