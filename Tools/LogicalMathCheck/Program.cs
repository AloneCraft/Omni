using System;
using System.Numerics;
using Omni.Core;
using Omni.Editor;
using M = Omni.Logic.Math;

// Unityの生成設定を変更せず、実ソースを別精度でコンパイルして検証します。
internal static class Program
{
    private static readonly BigInteger Unit = BigInteger.One << LogicalPrecision.FractionalBits;
    private static int checks;
    private static void Check(bool condition, string message)
    { checks++; if (!condition) throw new Exception(message); }
    private static BigInteger Raw(LogicalScalar value)
    {
        BigInteger r = 0;
        for (int i = LogicalPrecision.LimbCount - 1; i >= 0; i--) r = (r << 64) | value.Raw.GetLimb(i);
        return value.IsNegative ? r - (BigInteger.One << LogicalPrecision.TotalBits) : r;
    }
    private static LogicalScalar L(string text)
    { if (!LogicalScalar.TryParse(text, out var v)) throw new Exception(text); return v; }
    private static LogicalScalar FromRaw(BigInteger raw)
    {
        BigInteger modulus = BigInteger.One << LogicalPrecision.TotalBits;
        if (raw.Sign < 0) raw += modulus;
        Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
        for (int i = 0; i < limbs.Length; i++)
        {
            limbs[i] = (ulong)(raw & ulong.MaxValue);
            raw >>= 64;
        }

        return new LogicalScalar(new LogicalIntRaw(limbs));
    }

    private static BigInteger RoundQuotient(BigInteger numerator, BigInteger denominator)
    {
        bool negative = numerator.Sign < 0 ^ denominator.Sign < 0;
        BigInteger divisor = BigInteger.Abs(denominator);
        BigInteger quotient = BigInteger.DivRem(
            BigInteger.Abs(numerator),
            divisor,
            out BigInteger remainder);
        int comparison = (remainder << 1).CompareTo(divisor);
        if (comparison > 0 || (comparison == 0 && !quotient.IsEven)) quotient++;
        return negative ? -quotient : quotient;
    }

    private static BigInteger RandomSignedRaw(Random random)
    {
        byte[] bytes = new byte[LogicalPrecision.TotalBits / 8];
        random.NextBytes(bytes);
        bytes[bytes.Length - 1] &= 0x7f;
        BigInteger magnitude = new BigInteger(bytes);
        return random.Next(2) == 0 ? magnitude : -magnitude;
    }
    private static BigInteger Root(BigInteger n)
    {
        if (n.IsZero) return BigInteger.Zero;
        int bitLength = checked((int)n.GetBitLength());
        BigInteger current = BigInteger.One << ((bitLength + 1) / 2);
        while (true)
        {
            BigInteger next = (current + n / current) >> 1;
            if (next >= current) return current;
            current = next;
        }
    }

    private static BigInteger RoundRightShift(BigInteger value, int shift)
    {
        BigInteger quotient = value >> shift;
        BigInteger remainder = value - (quotient << shift);
        BigInteger half = BigInteger.One << (shift - 1);
        if (remainder > half || (remainder == half && !quotient.IsEven)) quotient++;
        return quotient;
    }

    private static BigInteger ExpectedLogLerp(
        BigInteger fromRaw,
        BigInteger toRaw,
        BigInteger tRaw)
    {
        if (tRaw.IsZero || fromRaw == toRaw) return fromRaw;
        if (tRaw == Unit) return toRaw;
        if (fromRaw.Sign <= 0 || toRaw.Sign <= 0)
            return RoundQuotient(fromRaw * (Unit - tRaw) + toRaw * tRaw, Unit);

        int guardBits = LogicalPrecision.FractionalBits + 8;
        BigInteger left = fromRaw << guardBits;
        BigInteger right = toRaw << guardBits;
        BigInteger bits = tRaw;
        int lowestSetBit = 0;
        while (!bits.IsZero && bits.IsEven) { bits >>= 1; lowestSetBit++; }
        int iterations = LogicalPrecision.FractionalBits - lowestSetBit;
        for (int i = 1; i <= iterations; i++)
        {
            BigInteger product = left * right;
            BigInteger midpoint = Root(product);
            if (product - midpoint * midpoint > midpoint) midpoint++;
            int bit = LogicalPrecision.FractionalBits - i;
            if ((tRaw & (BigInteger.One << bit)) != 0) left = midpoint;
            else right = midpoint;
        }

        return RoundRightShift(left, guardBits);
    }

    private static BigInteger ExpectedDecimalRaw(
        BigInteger coefficient,
        int decimalExponent)
    {
        BigInteger numerator = coefficient * Unit;
        if (decimalExponent >= 0)
            return numerator * BigInteger.Pow(10, decimalExponent);
        return RoundQuotient(numerator, BigInteger.Pow(10, -decimalExponent));
    }
    private static void Constant(Func<LogicalScalar> get, BigInteger reference, BigInteger scale, string name)
    {
        BigInteger expected = reference * Unit / scale;
        if (expected >= (BigInteger.One << (LogicalPrecision.TotalBits - 1)))
        {
            bool rejected = false; try { get(); } catch (OverflowException) { rejected = true; }
            Check(rejected, name + " must reject overflow"); return;
        }
        Check(BigInteger.Abs(Raw(get()) - expected) <= 1, name + " precision");
    }
    private static void Main()
    {
        BigInteger scale = BigInteger.One << (LogicalPrecision.FractionalBits + 96);
        // Piは製品のMachin公式とは別のBBP級数、eは階乗の直接計算で照合します。
        BigInteger pi = 0, termScale = scale;
        for (int k = 0; termScale > 0; k++, termScale /= 16)
            pi += 4*termScale/(8*k+1) - 2*termScale/(8*k+4) - termScale/(8*k+5) - termScale/(8*k+6);
        BigInteger e = scale, factorial = 1;
        for (int k = 1; k < 1000; k++)
        { factorial *= k; BigInteger t = scale/factorial; if (t.IsZero) break; e += t; }
        Constant(() => M.Pi, pi, scale, "Pi");
        Constant(() => M.Tau, 2*pi, scale, "Tau");
        Constant(() => M.E, e, scale, "E");
        Constant(() => M.Phi, (scale+Root(5*scale*scale))/2, scale, "Phi");
        Constant(() => M.Sqrt2, Root(2*scale*scale), scale, "Sqrt2");
        var q = new LogicalScalar(LogicalIntRaw.One);
        Check(M.TryDivideRounded(q,q,out var one) && one == LogicalScalar.One, "quantum / quantum");
        Check(M.TryDivideRounded(LogicalScalar.MaxValue,LogicalScalar.MaxValue,out one) && one == LogicalScalar.One, "max / max");
        Check(!M.TryDivideRounded(LogicalScalar.MinValue,L("-1"),out _), "min / -1 overflow");
        Check(M.TryPowInteger(L("-1"),long.MinValue,out one) && one == LogicalScalar.One, "long.MinValue exponent");
        foreach (var x in new[] { LogicalScalar.Zero, q, LogicalScalar.One, LogicalScalar.MaxValue })
        {
            Check(M.TrySqrt(x,out var r), "sqrt success");
            BigInteger n = Raw(x)*Unit, expected = Root(n);
            if (4*n > (2*expected+1)*(2*expected+1)) expected++;
            Check(Raw(r)==expected, "sqrt nearest");
        }
        var random = new Random(0x4f4d4e49);
        BigInteger limit = BigInteger.One << (LogicalPrecision.TotalBits - 1);
        for (int i = 0; i < 1000; i++)
        {
            BigInteger numeratorRaw = RandomSignedRaw(random);
            BigInteger denominatorRaw;
            do denominatorRaw = RandomSignedRaw(random);
            while (denominatorRaw.IsZero);

            bool succeeded = M.TryDivideRounded(
                FromRaw(numeratorRaw),
                FromRaw(denominatorRaw),
                out var actual);
            BigInteger expected = RoundQuotient(
                numeratorRaw << LogicalPrecision.FractionalBits,
                denominatorRaw);
            bool representable = expected >= -limit && expected < limit;
            Check(succeeded == representable, "random divide success");
            if (representable)
                Check(Raw(actual) == expected, "random divide raw");
        }

        for (int i = 0; i < 64; i++)
        {
            BigInteger raw = BigInteger.Abs(RandomSignedRaw(random));
            var input = FromRaw(raw);
            Check(M.TrySqrt(input, out var actual), "random sqrt success");
            BigInteger scaled = raw << LogicalPrecision.FractionalBits;
            BigInteger expected = Root(scaled);
            int midpoint = (scaled << 2).CompareTo((expected * 2 + 1) * (expected * 2 + 1));
            if (midpoint > 0 || (midpoint == 0 && !expected.IsEven)) expected++;
            Check(Raw(actual) == expected, "random sqrt raw");
        }
        BigInteger[] logFrom = { Unit / 4, Unit, Unit * 16, Unit * 100 };
        BigInteger[] logTo = { Unit * 32, Unit * 100, Unit / 2, Unit * 10000 };
        BigInteger[] logT = { Unit >> 1, Unit >> 2, Unit - (Unit >> 3), Unit >> 1 };
        for (int i = 0; i < logFrom.Length; i++)
        {
            bool representable = logFrom[i] < limit && logTo[i] < limit;
            if (!representable) continue;
            Check(LogicalScalar.TryLerpLog2(
                FromRaw(logFrom[i]), FromRaw(logTo[i]), FromRaw(logT[i]), out var actual),
                "log lerp success");
            Check(Raw(actual) == ExpectedLogLerp(logFrom[i], logTo[i], logT[i]),
                "log lerp raw");
        }
        if (Unit * 100 < limit)
        {
            Check(LogicalScalar.TryLerpLog2(
                FromRaw(-Unit * 100), FromRaw(Unit * 100), FromRaw(Unit >> 1), out var actual),
                "signed lerp success");
            Check(Raw(actual) == ExpectedLogLerp(-Unit * 100, Unit * 100, Unit >> 1),
                "signed lerp raw");
        }

        foreach (var sample in new (string Text, BigInteger Coefficient, int Exponent)[]
        {
            ("0.1", 1, -1), ("-0.5", -5, -1), ("123.456", 123456, -3),
            ("1e-30", 1, -30), ("-7.5e12", -75, 11), ("1e30", 1, 30),
            ("1e-1000", 1, -1000)
        })
        {
            BigInteger expected = ExpectedDecimalRaw(sample.Coefficient, sample.Exponent);
            bool representable = expected >= -limit && expected < limit;
            bool parsed = LogicalScalar.TryParse(sample.Text, out var actual);
            Check(parsed == representable, "decimal parse success: " + sample.Text);
            if (representable) Check(Raw(actual) == expected, "decimal parse raw: " + sample.Text);
        }

        for (int i = 0; i < 32; i++)
        {
            BigInteger raw = RandomSignedRaw(random);
            LogicalScalar source = FromRaw(raw);
            string text = source.ToString();
            Check(LogicalScalar.TryParse(text, out var roundTrip), "decimal round-trip parse");
            Check(Raw(roundTrip) == raw, "decimal round-trip raw");
        }
        foreach (LogicalScalar source in new[] { LogicalScalar.MinValue, LogicalScalar.MaxValue, q })
        {
            Check(LogicalScalar.TryParse(source.ToString(), out var roundTrip), "boundary round-trip parse");
            Check(roundTrip == source, "boundary round-trip raw");
        }

        bool fractionOk = LogicalScalarExpression.TryEvaluate("1/1024",out var fraction,out _);
        Check(LogicalPrecision.IntegerBits >= 11 ? fractionOk && Raw(fraction)==(Unit>>10) : !fractionOk,
            "fraction expression / literal range");
        bool nanoOk = LogicalScalarExpression.TryEvaluate("2^-30",out fraction,out _);
        Check(LogicalPrecision.IntegerBits >= 5 ? nanoOk && Raw(fraction)==(Unit>>30) : !nanoOk,
            "nano expression / exponent literal range");
        // 小数部が大きく整数部が小さい構成では、2^-30は中間値の正のべき乗を作らず評価できます。
        var negative = L("-1"); M.TryAbs(negative,out _);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) M.TryAbs(negative,out _);
        Check(GC.GetAllocatedBytesForCurrentThread()==before,"Abs allocations");
        Console.WriteLine($"PASS bits={LogicalPrecision.TotalBits} fractional={LogicalPrecision.FractionalBits} checks={checks}");
        var divisor = L("3");
        M.TryDivideRounded(LogicalScalar.One,divisor,out _);
        M.TrySqrt(LogicalScalar.MaxValue,out _);
        M.TryFloor(divisor,out _);
        M.TryCeiling(divisor,out _);
        M.TryRound(divisor,out _);
        before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<100;i++)
        {
            M.TryDivideRounded(LogicalScalar.One,divisor,out _);
            M.TrySqrt(LogicalScalar.MaxValue,out _);
            M.TryFloor(divisor,out _);
            M.TryCeiling(divisor,out _);
            M.TryRound(divisor,out _);
        }
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Check(allocated==0,"Core math allocations: "+allocated);
        Console.WriteLine("Managed core allocation /100: "+allocated+" bytes");
    }
}
