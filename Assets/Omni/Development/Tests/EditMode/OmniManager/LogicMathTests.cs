using Omni.Editor.Viewport;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Omni.Core;
using Unity.Burst;
using LogicMath = Omni.Logical.Math;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>共通Mathを独立した整数参照計算と移行前のグリッド実装で検証します。</summary>
    public sealed class LogicMathTests
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int DivideBurstDelegate(
            Omni.Logical.Scalar numerator,
            Omni.Logical.Scalar denominator,
            out Omni.Logical.Scalar result);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SqrtBurstDelegate(
            Omni.Logical.Scalar value,
            out Omni.Logical.Scalar result);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int MultiplyBurstDelegate(
            Omni.Logical.Scalar left,
            Omni.Logical.Scalar right,
            out Omni.Logical.Scalar result);

        [BurstCompile(CompileSynchronously = true)]
        private static int DivideBurst(
            Omni.Logical.Scalar numerator,
            Omni.Logical.Scalar denominator,
            out Omni.Logical.Scalar result)
        {
            return LogicMath.TryDivideRounded(
                numerator,
                denominator,
                out result) ? 1 : 0;
        }

        [BurstCompile(CompileSynchronously = true)]
        private static int SqrtBurst(
            Omni.Logical.Scalar value,
            out Omni.Logical.Scalar result)
        {
            return LogicMath.TrySqrt(value, out result) ? 1 : 0;
        }


        [BurstCompile(CompileSynchronously = true)]
        private static int MultiplyBurst(
            Omni.Logical.Scalar left,
            Omni.Logical.Scalar right,
            out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Scalar.TryMultiply(left, right, out result) ? 1 : 0;
        }
        private static Omni.Logical.Scalar L(string text) => Omni.Logical.ScalarField.FromString(text);
        private static BigInteger Unit => BigInteger.One << Omni.Logical.Scalar.FractionalBits;
        private static BigInteger Raw(Omni.Logical.Scalar value)
        {
            BigInteger n = 0;
            for (int i = Omni.Logical.Precision.LimbCount - 1; i >= 0; i--) n = (n << 64) + value.Raw.GetLimb(i);
            return value.IsNegative ? n - (BigInteger.One << Omni.Logical.Precision.TotalBits) : n;
        }
        private static Omni.Logical.Scalar FromRaw(BigInteger raw)
        {
            if (raw.Sign < 0) raw += BigInteger.One << Omni.Logical.Precision.TotalBits;
            ulong[] limbs = new ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < limbs.Length; i++) { limbs[i] = (ulong)(raw & ulong.MaxValue); raw >>= 64; }
            return new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromLimbArray(limbs));
        }
        [TestCase("1", "1024", "0.0009765625")]
        [TestCase("-1", "8", "-0.125")]
        [TestCase("0", "2", "0")]
        public void Division(string a, string b, string expected)
        {
            Assert.That(LogicMath.TryDivideRounded(L(a), L(b), out var result), Is.True);
            Assert.That(result, Is.EqualTo(L(expected)));
        }
        [Test]
        public void DivisionExtremesAndTies()
        {
            var quantum = new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);
            Assert.That(LogicMath.TryDivideRounded(quantum, quantum, out var one), Is.True);
            Assert.That(one, Is.EqualTo(Omni.Logical.Scalar.One));
            Assert.That(LogicMath.TryDivideRounded(Omni.Logical.Scalar.MaxValue, Omni.Logical.Scalar.MaxValue, out one), Is.True);
            Assert.That(one, Is.EqualTo(Omni.Logical.Scalar.One));
            foreach (int n in new[] { -7, -5, -3, -1, 1, 3, 5, 7 })
            {
                Assert.That(LogicMath.TryDivideRounded(FromRaw(n), L("2"), out var r), Is.True);
                Assert.That(Raw(r), Is.EqualTo(new BigInteger(decimal.Round(n / 2m, MidpointRounding.ToEven))));
            }
            Assert.That(LogicMath.TryDivideRounded(one, Omni.Logical.Scalar.Zero, out _), Is.False);
            Assert.That(LogicMath.TryDivideRounded(one, quantum, out _), Is.EqualTo(Omni.Logical.Precision.IntegerBits > Omni.Logical.Scalar.FractionalBits));
            Assert.That(LogicMath.TryDivideRounded(Omni.Logical.Scalar.MinValue, L("-1"), out _), Is.False);
        }
        [Test]
        public void SqrtMatchesIndependentBinarySearch()
        {
            var random = new Random(8137);
            for (int i = 0; i < 64; i++)
            {
                BigInteger raw = i == 0 ? 0 : i == 1 ? 1 : i == 2 ? Raw(Omni.Logical.Scalar.MaxValue) :
                    new BigInteger(random.Next(1, 100000)) << (i * 5 % (Omni.Logical.Precision.TotalBits - 20));
                var input = FromRaw(raw);
                Assert.That(LogicMath.TrySqrt(input, out var actual), Is.True);
                BigInteger n = raw * Unit, lo = 0, hi = BigInteger.One << Omni.Logical.Precision.TotalBits;
                while (hi - lo > 1)
                {
                    BigInteger mid = (hi + lo) / 2;
                    if (mid * mid <= n) lo = mid; else hi = mid;
                }
                if (4 * n > (2 * lo + 1) * (2 * lo + 1)) lo++;
                Assert.That(Raw(actual), Is.EqualTo(lo), "raw=" + raw);
            }
            Assert.That(LogicMath.TrySqrt(L("-1"), out _), Is.False);
        }
        [TestCase("2", -30, "0.000000000931322574615478515625")]
        [TestCase("-2", 3, "-8")]
        [TestCase("-2", -3, "-0.125")]
        [TestCase("0", 4, "0")]
        [TestCase("2", 0, "1")]
        public void Power(string value, long exponent, string expected)
        {
            Assert.That(LogicMath.TryPowInteger(L(value), exponent, out var r), Is.True);
            Assert.That(r, Is.EqualTo(L(expected)));
        }
        [Test]
        public void PowerEndpointsAndAliasing()
        {
            Assert.That(LogicMath.TryPowInteger(Omni.Logical.Scalar.Zero, 0, out _), Is.False);
            Assert.That(LogicMath.TryPowInteger(Omni.Logical.Scalar.Zero, -1, out _), Is.False);
            Assert.That(LogicMath.TryPowInteger(L("-1"), long.MinValue, out var r), Is.True);
            Assert.That(r, Is.EqualTo(Omni.Logical.Scalar.One));
            Assert.That(LogicMath.TryPowInteger(L("2"), long.MaxValue, out _), Is.False);
            r = L("2"); Assert.That(LogicMath.TryPowInteger(r, -3, out r), Is.True); Assert.That(r, Is.EqualTo(L("0.125")));
            r = L("8"); Assert.That(LogicMath.TryDivideRounded(r, L("2"), out r), Is.True); Assert.That(r, Is.EqualTo(L("4")));
            Assert.That(LogicMath.TrySqrt(r, out r), Is.True); Assert.That(r, Is.EqualTo(L("2")));
        }
        [TestCase("-3.5", "-4", "-3", "-4")]
        [TestCase("-2.5", "-3", "-2", "-2")]
        [TestCase("2.5", "2", "3", "2")]
        [TestCase("3.5", "3", "4", "4")]
        public void Rounding(string v, string floor, string ceil, string round)
        {
            Assert.That(LogicMath.TryFloor(L(v), out var r), Is.True); Assert.That(r, Is.EqualTo(L(floor)));
            Assert.That(LogicMath.TryCeiling(L(v), out r), Is.True); Assert.That(r, Is.EqualTo(L(ceil)));
            Assert.That(LogicMath.TryRound(L(v), out r), Is.True); Assert.That(r, Is.EqualTo(L(round)));
        }
        [Test]
        public void BasicContractsAndAllocation()
        {
            Assert.That(LogicMath.TryAbs(Omni.Logical.Scalar.MinValue, out _), Is.False);
            Assert.That(LogicMath.TryCeiling(Omni.Logical.Scalar.MaxValue, out _), Is.False);
            Assert.That(LogicMath.TryRound(Omni.Logical.Scalar.MaxValue, out _), Is.False);
            Assert.That(LogicMath.TryFloor(Omni.Logical.Scalar.MinValue, out var r), Is.True);
            Assert.That(r, Is.EqualTo(Omni.Logical.Scalar.MinValue));
            Assert.That(LogicMath.TryClamp(L("2"), L("3"), L("1"), out _), Is.False);
            Assert.That(LogicMath.TryClamp(L("5"), L("1"), L("3"), out r), Is.True); Assert.That(r, Is.EqualTo(L("3")));
            Assert.That(LogicMath.TryLerp(L("2"), L("4"), L("0.5"), out r), Is.True); Assert.That(r, Is.EqualTo(L("3")));
            Assert.That(LogicMath.TryLerp(L("2"), L("4"), L("2"), out _), Is.False);
            var negative = L("-3"); LogicMath.TryAbs(negative, out r);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) LogicMath.TryAbs(negative, out r);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }

        [Test]
        public void RuntimeMathSourceDoesNotUseBigInteger()
        {
            foreach (string path in Directory.GetFiles(
                         "Assets/Omni/Core/Runtime",
                         "*.cs",
                         SearchOption.AllDirectories))
            {
                string source = File.ReadAllText(path);
                Assert.That(source, Does.Not.Contain("System.Numerics"), path);
                Assert.That(source, Does.Not.Contain("BigInteger"), path);
            }

            string[] references = typeof(LogicMath).Assembly
                .GetReferencedAssemblies()
                .Select(reference => reference.Name)
                .ToArray();
            Assert.That(references, Does.Not.Contain("System.Numerics"));
        }

        [Test]
        public void BurstAndManagedKernelsProduceIdenticalRawValues()
        {
            var divide = BurstCompiler.CompileFunctionPointer<DivideBurstDelegate>(DivideBurst);
            var sqrt = BurstCompiler.CompileFunctionPointer<SqrtBurstDelegate>(SqrtBurst);
            var multiply = BurstCompiler.CompileFunctionPointer<MultiplyBurstDelegate>(MultiplyBurst);
            var vectors = new[]
            {
                Omni.Logical.Scalar.Zero,
                new Omni.Logical.Scalar(Omni.Logical.IntRaw.One),
                L("-7.5"),
                L("0.000000001"),
                L("3"),
                Omni.Logical.Scalar.MaxValue,
                Omni.Logical.Scalar.MinValue,
            };

            foreach (Omni.Logical.Scalar numerator in vectors)
            {
                foreach (Omni.Logical.Scalar denominator in vectors)
                {
                    bool managedSuccess = LogicMath.TryDivideRounded(
                        numerator,
                        denominator,
                        out Omni.Logical.Scalar managed);
                    bool burstSuccess = divide.Invoke(
                        numerator,
                        denominator,
                        out Omni.Logical.Scalar burst) != 0;
                    Assert.That(burstSuccess, Is.EqualTo(managedSuccess));
                    Assert.That(burst.Raw, Is.EqualTo(managed.Raw));
                }
            }

            foreach (Omni.Logical.Scalar value in vectors)
            {
                bool managedSuccess = LogicMath.TrySqrt(value, out Omni.Logical.Scalar managed);
                bool burstSuccess = sqrt.Invoke(value, out Omni.Logical.Scalar burst) != 0;
                Assert.That(burstSuccess, Is.EqualTo(managedSuccess));
                Assert.That(burst.Raw, Is.EqualTo(managed.Raw));
            }


            foreach (Omni.Logical.Scalar left in vectors)
            {
                foreach (Omni.Logical.Scalar right in vectors)
                {
                    bool managedSuccess = Omni.Logical.Scalar.TryMultiply(
                        left,
                        right,
                        out Omni.Logical.Scalar managed);
                    bool burstSuccess = multiply.Invoke(
                        left,
                        right,
                        out Omni.Logical.Scalar burst) != 0;
                    Assert.That(burstSuccess, Is.EqualTo(managedSuccess));
                    Assert.That(burst.Raw, Is.EqualTo(managed.Raw));
                }
            }
        }

        [Test]
        public void CoreOperationsDoNotAllocateManagedMemory()
        {
            Omni.Logical.Scalar numerator = L("1.25");
            Omni.Logical.Scalar denominator = L("3");
            Omni.Logical.Scalar square = Omni.Logical.Scalar.MaxValue;
            Omni.Logical.Scalar rounded = L("3.5");

            LogicMath.TryDivideRounded(numerator, denominator, out _);
            LogicMath.TrySqrt(square, out _);
            LogicMath.TryFloor(rounded, out _);
            LogicMath.TryCeiling(rounded, out _);
            LogicMath.TryRound(rounded, out _);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                LogicMath.TryDivideRounded(numerator, denominator, out _);
                LogicMath.TrySqrt(square, out _);
                LogicMath.TryFloor(rounded, out _);
                LogicMath.TryCeiling(rounded, out _);
                LogicMath.TryRound(rounded, out _);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }

        [Test]
        public void ConstantsMatchIndependentDecimalDefinitions()
        {
            // 現行Q95.96（小数 96 bit ≈ 29 桁）に対して十分な80桁以上の独立した十進参照値です。
            var pairs = new[] {
                (LogicMath.Pi, "3.1415926535897932384626433832795028841971693993751058209749445923078164062862089986280348253421170679"),
                (LogicMath.Tau, "6.2831853071795864769252867665590057683943387987502116419498891846156328125724179972560696506842341359"),
                (LogicMath.E, "2.7182818284590452353602874713526624977572470936999595749669676277240766303535475945713821785251664274"),
                (LogicMath.Phi, "1.6180339887498948482045868343656381177203091798057628621354486227052604628189024497072072041893911374"),
                (LogicMath.Sqrt2, "1.4142135623730950488016887242096980785696718753769480731766797379907324784621070388503875343276415727") };
            foreach (var pair in pairs) Assert.That(BigInteger.Abs(Raw(pair.Item1) - Raw(L(pair.Item2))), Is.LessThanOrEqualTo(BigInteger.One));
        }
        [Test]
        public void GridComparisonAndPerformanceEvidence()
        {
            var type = typeof(OmniEditorSpatialBoundary);
            var divide = type.GetMethod("TryDivideGridScalar", BindingFlags.NonPublic | BindingFlags.Static);
            var sqrt = type.GetMethod("TrySqrtGridScalar", BindingFlags.NonPublic | BindingFlags.Static);
            // Grid演算はLogical（Q95.96）を受け取る。表現域外の1e-30/1e30/1e60を
            // ScalarField経由でゼロまたは失敗へ潰して成功扱いしてはならない。
            foreach (string text in new[]
                     {
                         "0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625",
                         "0.000000001",
                         "0.3",
                         "1",
                         "1000000000000",
                         "1000000000000000000000000",
                     })
            {
                var v = L(text); var args = new object[] { v, default(Omni.Logical.Scalar) };
                Assert.That((bool)sqrt.Invoke(null, args), Is.True);
                Assert.That(LogicMath.TrySqrt(v, out var r), Is.True); Assert.That(r, Is.EqualTo(args[1]));
                args = new object[] { v, L("3"), default(Omni.Logical.Scalar) };
                Assert.That((bool)divide.Invoke(null, args), Is.True);
                Assert.That(LogicMath.TryDivideRounded(v, L("3"), out r), Is.True); Assert.That(r, Is.EqualTo(args[2]));
            }
            Omni.Logical.Scalar a = L("1.25"), b = L("3");
            Omni.Logical.Scalar.TryDivide(a, b, out _);
            LogicMath.TryDivideRounded(a, b, out _);
            var burstDivide = BurstCompiler.CompileFunctionPointer<DivideBurstDelegate>(DivideBurst);
            var burstSqrt = BurstCompiler.CompileFunctionPointer<SqrtBurstDelegate>(SqrtBurst);
            burstDivide.Invoke(a, b, out _);
            burstSqrt.Invoke(a, out _);
            string Measure(string name, Action action)
            {
                long alloc = GC.GetAllocatedBytesForCurrentThread(); var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 100; i++) action();
                watch.Stop(); return name + ": " + watch.Elapsed.TotalMilliseconds + " ms /100, bytes=" + (GC.GetAllocatedBytesForCurrentThread() - alloc);
            }
            Directory.CreateDirectory("Logs/LogicalExpressions");
            File.WriteAllLines("Logs/LogicalExpressions/math-performance.txt", new[] {
                Measure("Legacy reciprocal division", () => Omni.Logical.Scalar.TryDivide(a, b, out _)),
                Measure("Rounded division direct", () => LogicMath.TryDivideRounded(a, b, out _)),
                Measure("Rounded division Burst function pointer", () => burstDivide.Invoke(a, b, out _)),
                Measure("Legacy sqrt", () => Omni.Logical.Scalar.TrySqrt(a, out _)),
                Measure("Rounded sqrt direct", () => LogicMath.TrySqrt(a, out _)),
                Measure("Rounded sqrt Burst function pointer", () => burstSqrt.Invoke(a, out _)) });
        }
    }
}
