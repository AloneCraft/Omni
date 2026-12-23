using System;
using System.Collections.Generic;
using System.IO;
using static System.Math;

namespace Omni.Verification
{
    // LargeWorld の中心線。投影行を float に丸めた後の有効範囲を使う。
    public sealed class DepthDistribution
    {
        public const double Ly = 9460730472580800d, Limit = 39614081257132168796771975168d;
        public const int Intervals24 = (1 << 24) - 2;
        public const int Codes = 126 << 23;
        public readonly double N, L, A, B, Near, Far, Scale, Density;
        public DepthDistribution(double n = .3, double l = Limit, double margin = .05)
        {
            N = n;
            L = l;
            Scale = .1 / n;
            double c = 1 / Sqrt(1 + (1 + 256d / 81) / 3);
            double h = (float)(Log(1 + .1 / c, 2) * c * .999999);
            double f = (float)Min(Max(50, Z(l) * (1 + margin)), h * 1048576);
            A = (float)(h * f / (f - h));
            B = ((float)((f + h) / (f - h)) - 1d) / 2;
            Near = (float)(A / (1 + B));
            Far = (float)(A / B);
            Density = Codes / Weight(l);
        }
        public double Z(double d) => Log(1 + Scale * d, 2);
        public double Weight(double d) => Log(d / N) + .025 * (1 - N / d);
        public double Index(double d) => Density * Weight(d);
        // 10 = equal ratio, 11/12 = secants of ln(m) on 1/16 bins.
        public static double Piece(double d,int bins)
        {
            if(bins==0) return Log(d);
            int e=(int)Floor(Log(d,2));
            double u=(d/Pow(2,e)-1)*bins;
            int b=Min(bins-1,Max(0,(int)Floor(u)));
            return e*Log(2)+Log(1+(double)b/bins)+(u-b)*Log(1+1d/(bins+b));
        }
        public double TrialIndex(double d,int mode)
        {
            if(mode<10) return Index(d);
            if(mode>=16) return Intervals24*Log(d/N)/Log(L/N);
            if(mode==15) return BitConverter.SingleToInt32Bits((float)d)-BitConverter.SingleToInt32Bits((float)N);
            int bins=mode==10?0:mode==11 || mode==13?1:16;
            double n=Piece(N,bins);
            return Codes*((Piece(d,bins)-n)/(Piece(L,bins)-n));
        }
        public double Inverse(double i)
        {
            double x = i / Density;
            double t = x;
            for (int j = 0; j < 5; j++)
                t -= (t + .025 * (1 - Exp(-t)) - x) / (1 + .025 * Exp(-t));
            return N * Exp(t);
        }
        public double Boundary(int k) => (Pow(2, A / (B + Pow(2, -k))) - 1) / Scale;
        public static IEnumerable<double> Samples()
        {
            foreach (double d in new[] { .001, .01, .1, .3, 1, 10, 100, 1e3, 1e4, 5e4, 1e5,
                1e6, 1e7, 1e8, 384400000, 1e9, 149597870700d, 1495978707000d, 14959787070000d })
                yield return d;
            foreach (double y in new[] { 1d,10,100,1e3,1e4,1e5,1e6,1e7,1e8,1e9,3.6e9,3.7e9,
                1e10,5e10,9e10,1e11,2e11,4e11,4.1e11,1e12,2e12,4e12 })
                yield return y * Ly;
            yield return Limit * .999;
            var model = new DepthDistribution();
            for (int k = 1; k <= 13; k++)
                foreach (double q in new[] { .9999, 1d, 1.0001 }) yield return model.Boundary(k) * q;
            // D09's 128 ppm sweep crosses a mantissa carry at the middle column.
            foreach (int k in new[] { -9, -7, -5, -1, 0, 1, 10, 23, 24, 31, 32, 53, 63, 64, 90, 94 })
                yield return Pow(2,k)*.999936;
        }
        public double[] Row(double d)
        {
            double z = Z(d), r = A / z - B, slope = A / (z * z * Log(2) * (d + 1 / Scale));
            int bits = BitConverter.SingleToInt32Bits((float)r);
            double raw = BitConverter.Int32BitsToSingle(bits);
            double next = BitConverter.Int32BitsToSingle(bits - 1);
            double ulp = raw - next;
            // Δz は逆数の差を通分し、2^Δz - 1 は小さい引数用に評価。
            double x = Log(2) * A * ulp / ((raw + B) * (next + B));
            double exact = Pow(2, A / (raw + B)) / Scale * x * (1 + x * (.5 + x * (1d / 6 + x / 24)));
            double unit = (Far - Near) * Log(2) * (d + 1 / Scale);
            double linear = (Far - z) / (Far - Near);
            double h = d / (Density * (1 + .025 * N / d));
            int index = (int)Round(Index(d));
            if (Abs(Index(Inverse(index)) - index) > .00001) throw new ArithmeticException();
            return new[] { d, N, L, z, r, bits, (bits >> 23) - 127, bits & 8388607, ulp, -slope,
                unit / 16777215, ulp / slope, exact, linear > 0 ? unit * Pow(2, Floor(Log(linear,2)) - 23) : double.NaN,
                (Z(L)-Z(N))*Log(2)*(d+1/Scale) / Codes, d * Log(L / N) / Codes, h, 1065353216 - index, ((1065353216-index)>>23)-127,
                unit / 16777215 / exact, exact / h, Log(exact / h,2), Far, Near, A, B };
        }
    }
}
