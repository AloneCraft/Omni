using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

/// <summary>
/// 奥行きの誤差を、座標、頂点、補間、交点、対数、符号化、復元の段階へ分けて求める。
/// シェーダーと同じ単精度の式を CPU で1段ずつ動かし、その段より前を倍精度の値にした結果と比べる。GPU の実測ではない。
/// </summary>
internal static class DepthStageStudy
{
    const float Near = .1f;
    static readonly float Far = MathF.ScaleB(1, 95);
    static readonly double Span = Log((double)Far / Near);

    static int Bits(float v) => BitConverter.SingleToInt32Bits(v);
    static float FromBits(int v) => BitConverter.Int32BitsToSingle(v);
    static (float High, float Low) Split(double v) { float high = (float)v; return (high, (float)(v - high)); }

    readonly record struct Entry(float High, float Whole, float Fraction, float Density, double Exact);

    static Entry[] Table(int codes)
    {
        double density = codes / Span;
        Entry Make(double value)
        {
            double high = Floor(value / 65536), whole = Floor(value);
            return new((float)high, (float)(whole - high * 65536), (float)(value - whole), (float)density, value);
        }
        var table = new Entry[512];
        for (int i = 0; i < 256; i++)
        {
            table[i] = Make(((i - 127) * Log(2) - Log(Near)) * density);
            table[256 + i] = Make(Log(1 + i / 256d) * density);
        }
        return table;
    }

    // RadialDepthEncoding.hlsl の OmniH2EncodeEye から、整数へ丸める直前までの値。
    static double Encode(float eye, float low, Entry[] table, double density, bool exactTable, bool exactLog)
    {
        int bits = Bits(eye), bin = bits >> 15 & 255;
        float mantissa = FromBits(0x3f800000 | bits & 0x7fffff), tail = (float)(low / FromBits(bits & 0x7f800000));
        var power = table[bits >> 23];
        var segment = table[256 + bin];
        int anchor = (int)(float)(power.High + segment.High) * 65536 + (int)(float)(power.Whole + segment.Whole);
        float fraction = (float)(power.Fraction + segment.Fraction);
        float origin = 1f + (float)(bin * (1f / 256f));
        double start = exactTable ? power.Exact + segment.Exact : anchor + (double)fraction;
        if (exactLog)
            return start + density * double.LogP1(((double)mantissa - origin + tail) / origin);
        float t = (float)((float)((float)(mantissa - origin) + tail) / origin);
        float inner = (float)((1f / 3f) - (float)(t * .25f));
        inner = (float)(-.5f + (float)(t * inner));
        inner = (float)(1f + (float)(t * inner));
        float ln = (float)(t * inner), product = (float)(power.Density * ln);
        return exactTable ? start + product : anchor + (double)(float)(fraction + product);
    }

    // RadialFacePlane.hlsl の、視線と平らな面の交点。板は視線に垂直。
    static (float Eye, float Low, float Plain) Intersect(float vertex, float high, float low, float direction, bool residual)
    {
        float first = (float)(vertex - high), nearest = (float)(first - low);
        float t = (float)(nearest / direction);
        float a = FromBits(Bits(t) & unchecked((int)0xfffff000)), b = FromBits(Bits(direction) & unchecked((int)0xfffff000));
        float da = (float)(t - a), db = (float)(direction - b);
        float rem = (float)((float)((float)((float)(nearest - (float)(a * b)) - (float)(a * db)) - (float)(da * b)) - (float)(da * db));
        if (residual)
        {
            float back = (float)(first + high);
            float errorHigh = (float)((float)(vertex - back) + (float)((float)(back - first) - high));
            float up = (float)(nearest + low);
            float errorLow = (float)((float)(first - up) + (float)((float)(up - nearest) - low));
            rem = (float)(rem + (float)(errorHigh + errorLow));
        }
        return (t, (float)(rem / direction), nearest);
    }

    public static void Write(string output)
    {
        Directory.CreateDirectory(output);
        using var csv = new StreamWriter(Path.Combine(output, "stages.csv"));
        csv.WriteLine("distanceM,bits,stepM,path,stage,maxErrorSteps,rmsErrorSteps,maxErrorM");
        const int samples = 4096;
        foreach (double distance in new[] { 1, 1e3, 5e4, 6.371e6, 1.495978707e11, 9.4607e15 })
        foreach (var (bits, codes) in new[] { (16, 65534), (24, Intervals24), (32, Codes) })
        {
            double density = codes / Span, step = distance * double.ExpM1(1 / density);
            var table = Table(codes);
            double Index(double d) => Log(d / Near) * density;
            double Decoded(int code)
            {
                float y = (float)(Span / Log(2) / codes), x = (float)Log2(Near);
                float hi = (float)((code >> 16) * (float)(65536f * y)), lo = (float)((code & 65535) * y);
                return (double)(float)((float)(hi + x) + lo);
            }
            foreach (string path in new[] { "BRG", "Renderer" })
            {
                var stages = new Dictionary<string, (double Max, double Sum)>();
                void Add(string stage, double error)
                {
                    stages.TryGetValue(stage, out var old);
                    stages[stage] = (Max(old.Max, Abs(error)), old.Sum + error * error);
                }
                // LargeWorld の板（厚さ 2 cm、50 km）と同じ見かけの形を、各距離で使う。
                double thickness = .02 * distance / 5e4;
                float scale = (float)thickness;
                for (int i = 0; i < samples; i++)
                {
                    // 黄金比で、上位のけたと1刻みの中の位置を分散する。
                    double u = (i + 1) * .6180339887498949 % 1;
                    double d = distance * (1 + u / 256);
                    // 相対値で比べる。差は小さいので、比の対数から番号の差を得る。
                    double Steps(double value) => double.LogP1((value - d) / d) * density;
                    float eye, low, plain, nearest;
                    double transformed, subtracted;
                    if (path == "BRG")
                    {
                        // 視点を物体座標（上位と下位の float）で表す。面は -0.5。
                        double viewpoint = -.5 - d / scale;
                        var (h, l) = Split(viewpoint);
                        transformed = (-.5 - (double)h - l) * scale;
                        float direction = (float)(1f / scale);
                        (eye, low, nearest) = Intersect(-.5f, h, l, direction, bits == 32);
                        subtracted = (double)nearest * scale;
                    }
                    else
                    {
                        // 中心のカメラ相対位置（上位と下位）へ、頂点までの長さを足す。
                        double center = d + thickness / 2;
                        var (c, tail) = Split(center);
                        float local = (float)(-.5f * scale);
                        transformed = (double)c + tail + local;
                        float sum = (float)(c + local), v = (float)(sum - c);
                        float error = (float)((float)(c - (float)(sum - v)) + (float)(local - v));
                        subtracted = sum;
                        eye = sum;
                        low = bits == 32 ? (float)(error + tail) : 0;
                    }
                    plain = eye;
                    var (exactHigh, exactLow) = Split(d);
                    double exact = (double)exactHigh + exactLow;
                    // 三角形の3頂点の距離を重みで混ぜる方式（交点方式を使えない API だけ）。
                    float w1 = (float)(u * .7), w2 = (float)((1 - u) * .3), w0 = (float)(1f - (float)(w1 + w2));
                    float mixed = (float)((float)((float)(w0 * plain) + (float)(w1 * plain)) + (float)(w2 * plain));
                    Add("02 CPU double reference", (double)((decimal)Index(d) - (decimal)(Log2(d / Near) * Log(2) * density)));
                    Add("03 camera table", Encode(exactHigh, exactLow, table, density, false, true) - Encode(exactHigh, exactLow, table, density, true, true));
                    Add("04 coordinates sent to GPU", Steps(transformed));
                    Add("05 vertex subtraction, one float", Steps(subtracted));
                    Add("06 interpolation, one float", Steps(mixed));
                    Add("07 intersection, one float", Steps(plain));
                    Add("07 intersection, with residual", Steps((double)eye + low));
                    Add("08 logarithm", Encode(exactHigh, exactLow, table, density, true, false) - Encode(exactHigh, exactLow, table, density, true, true));
                    double full = Encode(eye, low, table, density, false, false);
                    double ideal = Index(exact) + Steps(exact) * 0;
                    Add("09 before rounding, all stages", full - ideal);
                    int code = (int)Floor(full + .5);
                    Add("09 rounded code", code - ideal);
                    Add("10 storage", Store(code, bits));
                    Add("12 decode for sampling", (Decoded(code) - Log2(Near) - code * (Span / Log(2) / codes)) / (Span / Log(2) / codes));
                }
                foreach (var (stage, error) in stages)
                {
                    string line = FormattableString.Invariant($"{distance:R},{bits},{step:R},{path},{stage.Replace(',', ';')},{error.Max:R},{Sqrt(error.Sum / samples):R},{error.Max * step:R}");
                    csv.WriteLine(line);
                    if (distance == 5e4) Console.WriteLine(line);
                }
            }
        }
    }

    // 保存して読み戻した番号の差。形式の変換は RadialDepthEncoding.hlsl と同じ。
    static int Store(int index, int bits)
    {
        if (bits == 32) return 0x3f800000 - Bits(FromBits(0x3f800000 - index)) - index;
        int maximum = bits == 16 ? 65535 : 16777215, code = maximum - index;
        float raw = bits == 16 ? (float)(code * (1f / 65535f)) : FromBits(Bits((float)(code * (1f / 16777216f))) + 1);
        // 固定小数点の深度へは、最も近い番号で保存される。
        int stored = (int)Floor((double)raw * maximum + .5);
        return maximum - (int)MathF.Round((float)((float)(stored / (double)maximum) * maximum)) - index;
    }
}
