using System;
using System.Diagnostics;
using NUnit.Framework;
using Omni.Logical;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>単位行列とゼロ成分の省略が、全項を計算する手順と全ビット一致することを確かめます。</summary>
    public sealed class Matrix3x3ProductTests
    {
        [Test]
        public void 省略した積は全項を計算する手順と全ビット一致する()
        {
            var random = new Random(20261222);
            int overflow = 0;
            for (int i = 0; i < 60000; i++)
            {
                Matrix3x3 matrix = Create(random, i % 6);
                Vector3 vector = new Vector3(Pick(random), Pick(random), Pick(random));
                bool expected = Reference(in matrix, in vector, out Vector3 want);
                bool actual = Matrix3x3.TryMultiplyVector(matrix, vector, out Vector3 got);
                if (actual != expected || !got.X.Equals(want.X) || !got.Y.Equals(want.Y) || !got.Z.Equals(want.Z))
                    Assert.Fail($"{i}: {matrix} * {vector}");
                if (!expected) overflow++;
            }

            Assert.That(overflow, Is.InRange(1, 59999), "桁あふれと成功の両方を通す");
        }

        [Test]
        public void ゼロの積を省略した回転は全項を計算する手順と全ビット一致する()
        {
            var random = new Random(20261223);
            int overflow = 0, zeros = 0;
            RotationScalar R()
            {
                switch (random.Next(8))
                {
                    case 0: case 1: zeros++; return RotationScalar.Zero;
                    case 2: return RotationScalar.One;
                    case 3: return new RotationScalar(IntRaw128.MinValue);
                    default:
                        Assert.That(RotationScalar.TryFromFloat((float)(random.NextDouble() * 2 - 1), out var value), Is.True);
                        return value;
                }
            }
            for (int i = 0; i < 60000; i++)
            {
                RotationScalar a1 = R(), a2 = R();
                Scalar b1 = Pick(random), b2 = Pick(random);
                if ((i & 1) == 0) b1 = Small(random);
                Check(RotationProduct(a1, b1, a2, b2, false, out Scalar want), want,
                    RotationScalar.TryDifferenceOfProductsToScalar(a1, b1, a2, b2, out Scalar got), got, i);
                Check(RotationProduct(a1, b1, a2, b2, true, out want), want,
                    RotationScalar.TryTwiceDifferenceOfProductsToScalar(a1, b1, a2, b2, out got), got, i);
                Check(RotationProduct(a1, b1, RotationScalar.Zero, Scalar.Zero, false, out want), want,
                    RotationScalar.TryMultiplyToScalar(a1, b1, out got), got, i);
            }
            Assert.That(zeros, Is.GreaterThan(1000));
            Assert.That(overflow, Is.InRange(1, 179999), "桁あふれと成功の両方を通す");

            void Check(bool expected, Scalar want, bool actual, Scalar got, int index)
            {
                if (expected != actual || !want.Equals(got)) Assert.Fail($"{index}: {expected}/{actual} {want} {got}");
                if (!expected) overflow++;
            }
        }

        private static bool RotationProduct(in RotationScalar a1, in Scalar b1, in RotationScalar a2, in Scalar b2,
            bool twice, out Scalar result)
        {
            result = Scalar.Zero;
            WideInt p1 = WideInt.FromSignedProduct(a1.Raw.Widen(), b1.Raw), p2 = WideInt.FromSignedProduct(a2.Raw.Widen(), b2.Raw);
            if (!WideInt.TrySubtract(p1, p2, out WideInt value)) return false;
            if (twice && !WideInt.TryAdd(value, value, out value)) return false;
            if (!WideInt.TryRoundToScaleInt(value, RotationScalar.FractionalBits, out IntRaw rounded)) return false;
            result = new Scalar(rounded);
            return true;
        }

        [Test, Explicit("速さの記録用")]
        public void 積の時間を記録する()
        {
            var random = new Random(7);
            for (int kind = 0; kind < 6; kind += kind == 0 ? 1 : 4)
            {
                Matrix3x3 matrix = Create(random, kind, true);
                Vector3 vector = new Vector3(Small(random), Small(random), Small(random));
                for (int round = 0; round < 3; round++)
                {
                    long a = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 20000; i++) Reference(in matrix, in vector, out _);
                    long b = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 20000; i++) Matrix3x3.TryMultiplyVector(matrix, vector, out _);
                    long c = Stopwatch.GetTimestamp();
                    double k = 1e6 / Stopwatch.Frequency / 20000;
                    UnityEngine.Debug.Log(FormattableString.Invariant(
                        $"MATRIX kind={kind} full={(b - a) * k:F3} us current={(c - b) * k:F3} us"));
                }
            }
        }

        /// <summary>回転や拡縮が変わった物体1個の更新に掛かる計算を、段ごとに分けて記録します。</summary>
        [Test, Explicit("速さの記録用")]
        public void 基底を作り直す段ごとの時間を記録する()
        {
            const int count = 2000;
            var euler = UnityEngine.Quaternion.Euler(3, 5, 7);
            Assert.That(Quaternion.TryFromFloat4(euler.x, euler.y, euler.z, euler.w, out var turned), Is.True);
            Assert.That(Scalar.TryFromDouble(1.25, out var tall), Is.True);
            foreach (bool spin in new[] { false, true })
            {
                Quaternion rotation = spin ? turned : Quaternion.Identity;
                var scale = new Vector3(Scalar.One, tall, Scalar.One);
                Assert.That(AffineMath.TryCreateBasis(rotation, scale, out var basis), Is.True);
                for (int round = 0; round < 3; round++)
                {
                    double Time(Action action)
                    {
                        long start = Stopwatch.GetTimestamp();
                        for (int i = 0; i < count; i++) action();
                        return (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / count;
                    }
                    double create = Time(() => AffineMath.TryCreateBasis(rotation, scale, out _));
                    double multiply = Time(() => Matrix3x3.TryMultiply(basis, basis, out _));
                    double packet = Time(() => Omni.Rendering.Radial.DrawTransform.TryCreateBasisPacket(basis, out _));
                    double prepare = Time(() => Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis));
                    double rotate = Time(() => Quaternion.TryRotate(rotation, scale, out _));
                    UnityEngine.Debug.Log(FormattableString.Invariant(
                        $"BASIS spin={spin} create={create:F2} multiply={multiply:F2} packet={packet:F2} prepare={prepare:F2} rotate={rotate:F2} us"));
                }
            }
        }

        // 0:単位 1:対角 2:1行だけゼロ 3:成分ごとにゼロ 4:ほぼ単位 5:一般
        private static Matrix3x3 Create(Random random, int kind, bool small = false)
        {
            Scalar N() => small ? Small(random) : Pick(random);
            Scalar z = Scalar.Zero, one = Scalar.One;
            switch (kind)
            {
                case 0: return Matrix3x3.Identity;
                case 1: return new Matrix3x3(N(), z, z, z, N(), z, z, z, N());
                case 2: return new Matrix3x3(N(), N(), N(), z, z, z, N(), N(), N());
                case 3:
                    Scalar M() => random.Next(2) == 0 ? z : N();
                    return new Matrix3x3(M(), M(), M(), M(), M(), M(), M(), M(), M());
                case 4:
                    var ulp = new Scalar(new IntRaw(1UL, 0UL, 0UL));
                    return random.Next(2) == 0
                        ? new Matrix3x3(one, ulp, z, z, one, z, z, z, one)
                        : new Matrix3x3(one, z, z, z, new Scalar(new IntRaw(1UL, one.Raw.Limb1, one.Raw.Limb2)), z, z, z, one);
                default: return new Matrix3x3(N(), N(), N(), N(), N(), N(), N(), N(), N());
            }
        }

        private static Scalar Pick(Random random)
        {
            switch (random.Next(10))
            {
                case 0: return Scalar.Zero;
                case 1: return Scalar.One;
                case 2: return new Scalar(IntRaw.MaxValue);
                case 3: return new Scalar(IntRaw.MinValue);
                case 4: return new Scalar(new IntRaw(1UL, 0UL, 0UL));
                case 5: return new Scalar(new IntRaw(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue));
                default: return Small(random);
            }
        }

        private static Scalar Small(Random random)
        {
            ulong low = ((ulong)(uint)random.Next() << 33) ^ (uint)random.Next();
            ulong mid = ((ulong)(uint)random.Next() << 20) ^ (uint)random.Next();
            return new Scalar(new IntRaw(low, mid, random.Next(2) == 0 ? 0UL : ulong.MaxValue));
        }

        private static bool Reference(in Matrix3x3 m, in Vector3 v, out Vector3 result)
        {
            result = Vector3.Zero;
            if (!Row(m.M00, v.X, m.M01, v.Y, m.M02, v.Z, out Scalar x) ||
                !Row(m.M10, v.X, m.M11, v.Y, m.M12, v.Z, out Scalar y) ||
                !Row(m.M20, v.X, m.M21, v.Y, m.M22, v.Z, out Scalar z)) return false;
            result = new Vector3(x, y, z);
            return true;
        }

        private static bool Row(in Scalar a1, in Scalar b1, in Scalar a2, in Scalar b2, in Scalar a3, in Scalar b3,
            out Scalar result)
        {
            result = Scalar.Zero;
            WideInt p1 = WideInt.FromSignedProduct(a1.Raw, b1.Raw);
            WideInt p2 = WideInt.FromSignedProduct(a2.Raw, b2.Raw);
            WideInt p3 = WideInt.FromSignedProduct(a3.Raw, b3.Raw);
            if (!WideInt.TryAdd(p1, p2, out WideInt sum12) || !WideInt.TryAdd(sum12, p3, out WideInt sum) ||
                !WideInt.TryRoundToScaleInt(sum, Scalar.FractionalBits, out IntRaw rounded)) return false;
            result = new Scalar(rounded);
            return true;
        }
    }
}
