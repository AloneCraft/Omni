using System;
using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Logical距離をM-insideでfloat描画距離へ写像する
    /// <see cref="RadialSettings"/>のモデル契約テストです。
    /// </summary>
    [TestFixture]
    public sealed class RadialSettingsTests
    {
        private const float LinearRadius = 10f;

        [Test]
        public void TryMapDistance_TransitionFollowsLog2ViewScale()
        {
            foreach (int log2M in new[] { 0, 1, 10, 28 })
            {
                RadialSettings settings = Make(
                    RadialMode.ThresholdLinearLog, log2M);
                Assert.That(
                    Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        Logical("10"), -log2M, out Omni.Logical.Scalar transition),
                    Is.True);

                Assert.That(
                    settings.TryMapDistance(
                        transition, out float atTransition),
                    Is.True,
                    $"log2M={log2M}");
                Assert.That(
                    atTransition,
                    Is.EqualTo(LinearRadius).Within(2.0e-4f));

                Assert.That(
                    settings.TryMapDistance(
                        Scale(transition, "0.5"), out float inside),
                    Is.True);
                Assert.That(
                    inside,
                    Is.EqualTo(LinearRadius * 0.5f).Within(2.0e-4f));

                Assert.That(
                    settings.TryMapDistance(
                        Scale(transition, "4"), out float outside),
                    Is.True);
                Assert.That(outside, Is.GreaterThan(LinearRadius));
                Assert.That(outside, Is.LessThan(LinearRadius * 4f));
            }
        }

        [Test]
        public void TryMapDistance_UsesMInsideCurve()
        {
            foreach (RadialMode mode in new[]
                     {
                         RadialMode.SmoothLinearLog,
                         RadialMode.ThresholdLinearLog,
                     })
            {
                RadialSettings baseline = Make(mode, 0f);
                RadialSettings scaled = Make(mode, 8f);
                foreach (string distanceText in new[] { "0.125", "1", "10", "1000" })
                {
                    Omni.Logical.Scalar distance = Logical(distanceText);
                    Assert.That(
                        baseline.TryMapDistance(
                            Scale(distance, "256"), out float expected),
                        Is.True);
                    Assert.That(
                        scaled.TryMapDistance(
                            distance, out float actual),
                        Is.True);
                    Assert.That(
                        actual,
                        Is.EqualTo(expected).Within(
                            Mathf.Max(2.0e-4f, Mathf.Abs(expected) * 2.0e-5f)));
                }
            }
        }

        [Test]
        public void SmoothLinearLog_OriginSlopeIsMOverNaturalLogOfTwo()
        {
            const float log2M = 3f;
            const float viewScale = 8f;
            var settings = new RadialSettings(
                RadialMode.SmoothLinearLog, 10f, LinearRadius, log2M);
            Omni.Logical.Scalar distance = Logical("0.0001");

            Assert.That(settings.TryMapDistance(distance, out float mapped), Is.True);
            Assert.That(distance.TryToFloat(out float distanceFloat), Is.True);

            float measuredSlope = mapped / distanceFloat;
            float expectedSlope = viewScale / Mathf.Log(2f);
            Assert.That(measuredSlope, Is.EqualTo(expectedSlope).Within(expectedSlope * 1.0e-4f));
        }

        [Test]
        public void SmoothLinearLog_FixedDistanceMappedRadiusIncreasesWithOctaveStep()
        {
            Omni.Logical.Scalar distance = Logical("1000");
            float previous = float.NegativeInfinity;

            foreach (float octaveStep in new[] { 2f, 20f, 200f, 444f })
            {
                var settings = new RadialSettings(
                    RadialMode.SmoothLinearLog, octaveStep, LinearRadius);
                Assert.That(settings.TryMapDistance(distance, out float mapped), Is.True);
                Assert.That(mapped, Is.GreaterThan(previous));
                previous = mapped;
            }
        }

        [Test]
        public void SmoothLinearLog_ExternalComparisonEyeMustNotBeRadiallyMapped()
        {
            // ワープ中心は原点。Scene Viewの目は中心の後方1000、対象は前方10に置く。
            // 比較表示では対象だけをF(P-C)へ写像し、外部Eyeは物理差分E-Cのまま引く。
            // EyeまでF(E-C)へ写像すると深度が過剰に縮み、対象が巨大に展開して見える。
            Omni.Logical.Vector3 eye = LogicalVector(0, 0, -1000);
            Omni.Logical.Vector3 left = LogicalVector(-1, 0, 10);
            Omni.Logical.Vector3 right = LogicalVector(1, 0, 10);
            var settings = new RadialSettings(
                RadialMode.SmoothLinearLog, 10f, LinearRadius);

            Assert.That(settings.TryMap(eye, out float3 incorrectlyMappedEye), Is.True);
            Assert.That(settings.TryMap(left, out float3 mappedLeft), Is.True);
            Assert.That(settings.TryMap(right, out float3 mappedRight), Is.True);
            float width = Mathf.Abs(mappedRight.x - mappedLeft.x);
            float mappedCenterZ = (mappedLeft.z + mappedRight.z) * 0.5f;
            float physicalEyeProjection = width / (mappedCenterZ - (-1000f));
            float mappedEyeProjection = width / (mappedCenterZ - incorrectlyMappedEye.z);

            Assert.That(physicalEyeProjection, Is.GreaterThan(0f));
            Assert.That(
                physicalEyeProjection,
                Is.LessThan(mappedEyeProjection * 0.1f),
                "Mapping the comparison eye reproduces the expanded-red regression.");
        }

        [Test]
        public void TryMap_MaxMagnitude_ProducesFiniteDrawValue()
        {
            RadialSettings settings = Make(
                RadialMode.ThresholdLinearLog, 173f);
            var relative = new Omni.Logical.Vector3(
                Omni.Logical.Scalar.MaxValue,
                Omni.Logical.Scalar.One,
                Omni.Logical.Scalar.Zero);

            Assert.That(settings.TryMap(relative, out float3 mapped), Is.True);
            Assert.That(math.all(math.isfinite(mapped)), Is.True);
            Assert.That(mapped.x, Is.GreaterThan(0f));
        }

        [Test]
        public void TryMapDistance_TryUnmapDistance_RoundTripsValues()
        {
            foreach (RadialMode mode in new[]
                     {
                         RadialMode.SmoothLinearLog,
                         RadialMode.ThresholdLinearLog,
                     })
            {
                foreach (float log2M in new[] { -8f, 0f, 8f, 64f })
                {
                    RadialSettings settings = Make(mode, log2M);
                    foreach (string source in new[] { "0.01", "1", "10", "100000" })
                    {
                        Omni.Logical.Scalar original = Logical(source);
                        Assert.That(
                            settings.TryMapDistance(original, out float mapped),
                            Is.True,
                            $"{mode} log2M={log2M} d={source}");
                        Assert.That(
                            settings.TryUnmapDistance(mapped, out Omni.Logical.Scalar restored),
                            Is.True);

                        AssertApproximatelyEqual(original, restored);
                    }
                }
            }
        }

        [Test]
        public void TryUnmapDistance_OutsideRange_ReturnsFalse()
        {
            RadialSettings settings = Make(
                RadialMode.ThresholdLinearLog, 0f);

            Assert.That(
                settings.TryUnmapDistance(float.MaxValue, out Omni.Logical.Scalar _),
                Is.False,
                "Logicalの表現域を超える逆写像は、距離を捏造せず呼び出し側をfail-openへ導く必要があります。");
        }

        [Test]
        public void TryGetLog2Scale_OriginUsesAnalyticLimit()
        {
            RadialSettings threshold = Make(
                RadialMode.ThresholdLinearLog, 10f);
            Assert.That(
                threshold.TryGetLog2Scale(
                    Omni.Logical.Scalar.Zero, out float thresholdScale),
                Is.True);
            Assert.That(thresholdScale, Is.EqualTo(10f).Within(1.0e-6f));

            RadialSettings smooth = Make(
                RadialMode.SmoothLinearLog, 10f);
            Assert.That(
                smooth.TryGetLog2Scale(
                    Omni.Logical.Scalar.Zero, out float smoothScale),
                Is.True);
            Assert.That(smoothScale, Is.GreaterThan(thresholdScale));
        }

        [Test]
        public void Log2ViewScale_IsStoredWithoutMaterializingM()
        {
            RadialSettings settings = Make(
                RadialMode.ThresholdLinearLog, 173f);
            Assert.That(settings.Log2ViewScale, Is.EqualTo(173f));
        }

        [Test]
        public void ConstructionAndModeRead_HotPathAllocatesZeroBytes()
        {
            Omni.Logical.Scalar far = Logical("1e20");

            // Mono/IL2CPP の初回実行に伴う一時コストを計測区間から外します。
            RadialSettings warmup = new(
                RadialMode.ThresholdLinearLog,
                RadialSettings.SeamlessRadialScale(LinearRadius),
                LinearRadius,
                20f,
                far);
            _ = warmup.Mode;

            int modeSum = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 4096; index++)
            {
                RadialSettings settings = new(
                    RadialMode.ThresholdLinearLog,
                    RadialSettings.SeamlessRadialScale(LinearRadius),
                    LinearRadius,
                    20f,
                    far);
                modeSum += (int)settings.Mode;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(modeSum, Is.EqualTo(4096 * (int)RadialMode.ThresholdLinearLog));
            Assert.That(
                after - before,
                Is.Zero,
                "定常描画でRadialSettingsを生成・参照してもenum Boxingを発生させてはいけません。");
        }

        [Test]
        public void DefaultMode()
        {
            {
                //既定はSmoothLinearLogを優先する
                Assert.That(RadialSettings.DefaultMode, Is.EqualTo(RadialMode.SmoothLinearLog));
            }
            {
                //新しく付けたRadialCameraは既定のモードを使う
                var cameraObject = new GameObject("RadialSettingsTests DefaultMode Camera");
                try
                {
                    cameraObject.AddComponent<Camera>();
                    RadialCamera radialCamera = cameraObject.AddComponent<RadialCamera>();
                    Assert.That(radialCamera.mode, Is.EqualTo(RadialSettings.DefaultMode));
                }
                finally
                {
                    Object.DestroyImmediate(cameraObject);
                }
            }
        }

        [Test]
        public void InvalidMode_FallsBackToDefaultMode()
        {
            var settings = new RadialSettings(
                (RadialMode)int.MaxValue,
                RadialSettings.DefaultRadialScale,
                RadialSettings.DefaultLinearRadius);

            Assert.That(settings.Mode, Is.EqualTo(RadialSettings.DefaultMode));
        }

        [Test]
        public void ApplyTo_FromDriver_RoundTripsLog2ScaleAndFar()
        {
            var gameObject = new GameObject("RadialSettingsTests Driver");
            try
            {
                Camera camera = gameObject.AddComponent<Camera>();
                camera.nearClipPlane = 0.125f;
                RadialCamera driver = gameObject.AddComponent<RadialCamera>();
                Omni.Logical.Scalar far = Logical("1e20");
                var source = new RadialSettings(
                    RadialMode.ThresholdLinearLog,
                    RadialSettings.SeamlessRadialScale(LinearRadius),
                    LinearRadius,
                    20f,
                    far);

                Assert.That(source.ApplyTo(driver), Is.True);
                Assert.That(driver.EffectiveFarClip, Is.EqualTo(far));
                Assert.That(
                    driver.EffectiveLog2ViewScale,
                    Is.EqualTo(20f).Within(2.0e-4f));

                RadialSettings restored = RadialSettings.FromDriver(driver);
                Assert.That(
                    restored.Log2ViewScale,
                    Is.EqualTo(source.Log2ViewScale).Within(2.0e-4f));
                Assert.That(restored.FarClip, Is.EqualTo(far));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        /// <summary>転写先が無い場合は、設定を適用せずfalseを返します。</summary>
        [Test]
        public void ApplyTo_NullDriver_ReturnsFalse()
        {
            RadialSettings settings = RadialSettings.Default;

            Assert.That(settings.ApplyTo(null), Is.False);
        }

        /// <summary>Cameraを持たない転写先は、既定の描画Near=0.3fからLogical Nearを導出します。</summary>
        [Test]
        public void ApplyTo_WithoutCamera_UsesDefaultRenderNear()
        {
            var gameObject = new GameObject("RadialSettingsTests Driver Without Camera");
            try
            {
                // 同期テスト内で転写と破棄を完了し、Camera欠落を扱うEditor遅延処理へ残しません。
                RadialCamera driver = gameObject.AddComponent<RadialCamera>();
                Assert.That(gameObject.GetComponent<Camera>(), Is.Null);
                var source = new RadialSettings(
                    RadialMode.SmoothLinearLog, 17.25f, 3.5f, 0f, Logical("42.125"));
                Assert.That(
                    Omni.Logical.Scalar.TryFromFloat(0.3f, out Omni.Logical.Scalar expectedNear),
                    Is.True);

                Assert.That(source.ApplyTo(driver), Is.True);

                Assert.That(driver.mode, Is.EqualTo(source.Mode));
                Assert.That(driver.autoRadialScale, Is.False);
                Assert.That(driver.octaveStep, Is.EqualTo(source.RadialScale));
                Assert.That(driver.linearRadius, Is.EqualTo(source.LinearRadius));
                Assert.That(((Omni.Logical.Scalar)driver.nearClip).Raw,
                    Is.EqualTo(expectedNear.Raw),
                    "floatの0.3fを境界変換したraw値を保ち、10進数0.3へ置換してはいけません");
                Assert.That(((Omni.Logical.Scalar)driver.farClip).Raw,
                    Is.EqualTo(source.FarClip.Raw));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        /// <summary>Near導出が失敗した場合は、転写対象の全フィールドとLogical raw値を保持します。</summary>
        [TestCase(float.MaxValue)]
        [TestCase(-128f)]
        [TestCase(128f)]
        public void ApplyTo_UnrepresentableLogicalNear_PreservesAllDriverFields(float log2ViewScale)
        {
            // 順に整数指数範囲外、Logical上限超過、最小量子以下への丸めによるNear=0を扱います。
            var gameObject = new GameObject("RadialSettingsTests Failed Authoring");
            try
            {
                Camera camera = gameObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.nearClipPlane = 0.125f;
                RadialCamera driver = gameObject.AddComponent<RadialCamera>();
                const RadialMode originalMode = RadialMode.ThresholdLinearLog;
                const float originalOctaveStep = 7.25f;
                const float originalLinearRadius = 13.5f;
                Omni.Logical.Scalar originalNear =
                    Logical("0.12500000023283064365386962890625");
                Omni.Logical.Scalar originalFar =
                    Logical("123456789.00000000023283064365386962890625");
                driver.mode = originalMode;
                driver.autoRadialScale = true;
                driver.octaveStep = originalOctaveStep;
                driver.linearRadius = originalLinearRadius;
                driver.nearClip = originalNear;
                driver.farClip = originalFar;
                var source = new RadialSettings(
                    RadialMode.SmoothLinearLog, 17.25f, 3.5f,
                    log2ViewScale, Logical("42.125"));
                Assert.That(source.Log2ViewScale, Is.EqualTo(log2ViewScale),
                    "失敗を観測する入力はconstructorで既定値へ置き換わらない有限値です");

                Assert.That(source.ApplyTo(driver), Is.False);

                Assert.That(driver.mode, Is.EqualTo(originalMode));
                Assert.That(driver.autoRadialScale, Is.True);
                Assert.That(driver.octaveStep, Is.EqualTo(originalOctaveStep));
                Assert.That(driver.linearRadius, Is.EqualTo(originalLinearRadius));
                Assert.That(((Omni.Logical.Scalar)driver.nearClip).Raw,
                    Is.EqualTo(originalNear.Raw), "失敗時にNearの最小量子を失ってはいけません");
                Assert.That(((Omni.Logical.Scalar)driver.farClip).Raw,
                    Is.EqualTo(originalFar.Raw), "失敗時にFarの最小量子を失ってはいけません");
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        private static RadialSettings Make(
            RadialMode mode,
            float log2ViewScale)
        {
            float radialScale = mode == RadialMode.ThresholdLinearLog
                ? RadialSettings.SeamlessRadialScale(LinearRadius)
                : RadialSettings.DefaultRadialScale;
            return new RadialSettings(
                mode, radialScale, LinearRadius, log2ViewScale);
        }

        private static Omni.Logical.Vector3 LogicalVector(int x, int y, int z)
        {
            return new Omni.Logical.Vector3(
                Logical(x.ToString()),
                Logical(y.ToString()),
                Logical(z.ToString()));
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }

        /// <summary>論理距離へ指定倍率をLogical演算で適用します。</summary>
        private static Omni.Logical.Scalar Scale(
            in Omni.Logical.Scalar value, string factorText)
        {
            Omni.Logical.Scalar factor = Logical(factorText);
            Assert.That(
                Omni.Logical.Scalar.TryMultiply(value, factor, out Omni.Logical.Scalar result),
                Is.True);
            return result;
        }

        /// <summary>float写像を往復した論理距離をLogical誤差幅で比較します。</summary>
        private static void AssertApproximatelyEqual(
            in Omni.Logical.Scalar expected, in Omni.Logical.Scalar actual)
        {
            Omni.Logical.Scalar difference;
            bool subtracted;
            if (expected >= actual)
            {
                subtracted = Omni.Logical.Scalar.TrySubtract(expected, actual, out difference);
            }
            else
            {
                subtracted = Omni.Logical.Scalar.TrySubtract(actual, expected, out difference);
            }
            Assert.That(subtracted, Is.True);

            Omni.Logical.Scalar minimumTolerance = Logical("0.00001");
            Assert.That(
                Omni.Logical.Scalar.TryMultiply(
                    expected, Logical("0.0002"), out Omni.Logical.Scalar relativeTolerance),
                Is.True);
            Omni.Logical.Scalar tolerance = relativeTolerance > minimumTolerance
                ? relativeTolerance
                : minimumTolerance;
            Assert.That(
                difference <= tolerance,
                Is.True,
                $"Logical往復誤差が許容値を超えました: expected={expected}, actual={actual}");
        }
    }
}
