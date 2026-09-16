using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.State;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniEditorSettings"/> に追加した Scene View Clipping Planes 用
    /// プロパティ（Omni オーバーレイの「Clipping Planes (Standard/Logical)」が読み書きする値）
    /// のテストです。
    /// <para>
    /// <see cref="OmniEditorSettings"/> はプロジェクト共通の <c>ScriptableSingleton</c> なので、
    /// 各テストは元の値を <c>try/finally</c> で退避・復元し、
    /// <c>ProjectSettings/OmniEditorSettings.asset</c> を汚しません。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class OmniEditorSettingsClippingTests
    {
        /// <summary>
        /// 4つのClipping Planes設定が、いつ読んでも「使える値」であることを固定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>既定値そのものは検証しません。</b>この4つは Omni オーバーレイからユーザーが
        /// 編集し、<c>ProjectSettings/OmniEditorSettings.asset</c> へ永続化される値です。
        /// 「宣言時の初期値と一致すること」を固定すると、ユーザーが一度でも値を変えた瞬間に
        /// 落ちるテストになります（実際に論理Nearを 0.01 へ変更した時点で落ちました）。
        /// <c>ScriptableSingleton</c> は2つ目のインスタンスを作るとエラーログを
        /// 出すため、「まっさらな既定値」を別途取得する手段もありません。
        /// </para>
        /// <para>
        /// 代わりに、機能が壊れない条件（正で有限、Far &gt; Near）を固定します。ここが崩れると
        /// <c>SceneViewLogicalViewportController.SyncClippingPlanes</c> の妥当性ガードに弾かれて
        /// Near/Far が反映されなくなります。
        /// </para>
        /// </remarks>
        [Test]
        public void ClippingPlaneSettings_AreUsableValues()
        {
            {
                // 標準モードの実カメラNear/Far。
                float near = OmniEditorSettings.instance.StandardSceneViewNearClip;
                float far = OmniEditorSettings.instance.StandardSceneViewFarClip;
                Assert.That(near, Is.GreaterThan(0f));
                Assert.That(float.IsFinite(near), Is.True);
                Assert.That(far, Is.GreaterThan(near));
                Assert.That(float.IsFinite(far), Is.True);
            }
            {
                // 対数モードの論理Near/Far。
                Omni.Logical.Scalar near = OmniEditorSettings.instance.RadialNearClip;
                Omni.Logical.Scalar far = OmniEditorSettings.instance.RadialFarClip;
                Assert.That(near, Is.GreaterThan(Omni.Logical.Scalar.Zero));
                Assert.That(far, Is.GreaterThan(near));
            }
        }

        /// <summary>
        /// 論理Nearの既定値に選んだ「安全な極値」が、実際に設定可能な正値であることを固定します。
        /// </summary>
        /// <remarks>
        /// LogicalScalar.MinValue は大きな負数なので、<c>RadialCamera.EffectiveNearClip</c> の
        /// 正値ガードに落ちて既定値へ丸められ、Near として機能しません。表現可能な最小の正値
        /// （2^-FractionalBits）ならその心配が無い、というのが既定値選定の理由でした。
        /// </remarks>
        [Test]
        public void FixedPointQuantum_IsAUsableNearClip()
        {
            Omni.Logical.Scalar quantum = Omni.Logical.Precision.CurrentResolution;

            Assert.That(quantum, Is.EqualTo(new Omni.Logical.Scalar(Omni.Logical.IntRaw.One)));
            Assert.That(quantum, Is.GreaterThan(Omni.Logical.Scalar.Zero));
            Assert.That(quantum, Is.LessThan(RadialSettings.DefaultFarClip));
        }

        [Test]
        public void StandardSceneViewNearClip_RoundTrips()
        {
            float original = OmniEditorSettings.instance.StandardSceneViewNearClip;
            try
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = 0.05f;
                Assert.That(OmniEditorSettings.instance.StandardSceneViewNearClip, Is.EqualTo(0.05f));
            }
            finally
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = original;
            }
        }

        [Test]
        public void StandardSceneViewFarClip_RoundTrips()
        {
            float original = OmniEditorSettings.instance.StandardSceneViewFarClip;
            try
            {
                OmniEditorSettings.instance.StandardSceneViewFarClip = 5000f;
                Assert.That(OmniEditorSettings.instance.StandardSceneViewFarClip, Is.EqualTo(5000f));
            }
            finally
            {
                OmniEditorSettings.instance.StandardSceneViewFarClip = original;
            }
        }

        [Test]
        public void RadialNearClip_RoundTripsExtremeValues()
        {
            // 現在の固定小数点量子をdoubleへ落とさず、raw limbのまま往復できること。
            Omni.Logical.Scalar original = OmniEditorSettings.instance.RadialNearClip;
            try
            {
                Omni.Logical.Scalar extreme = Omni.Logical.Precision.CurrentResolution;
                OmniEditorSettings.instance.RadialNearClip = extreme;
                Assert.That(
                    OmniEditorSettings.instance.RadialNearClip,
                    Is.EqualTo(extreme));
            }
            finally
            {
                OmniEditorSettings.instance.RadialNearClip = original;
            }
        }

        [Test]
        public void RadialFarClip_RoundTrips()
        {
            Omni.Logical.Scalar original = OmniEditorSettings.instance.RadialFarClip;
            Omni.Logical.Scalar expected = Logical("1e20");
            try
            {
                OmniEditorSettings.instance.RadialFarClip = expected;
                Assert.That(
                    OmniEditorSettings.instance.RadialFarClip,
                    Is.EqualTo(expected));
            }
            finally
            {
                OmniEditorSettings.instance.RadialFarClip = original;
            }
        }

        [Test]
        public void Setters_SkipRedundantAssignment()
        {
            // GridMinorLineThickness等の既存プロパティと同じく、同じ値を再設定しても
            // 例外なく完了すること（Saveの過剰呼び出しを避ける等価チェックの経路を通す）。
            float originalNear = OmniEditorSettings.instance.StandardSceneViewNearClip;
            Omni.Logical.Scalar originalFar =
                OmniEditorSettings.instance.RadialFarClip;
            try
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = originalNear;
                OmniEditorSettings.instance.RadialFarClip = originalFar;

                Assert.That(OmniEditorSettings.instance.StandardSceneViewNearClip, Is.EqualTo(originalNear));
                Assert.That(
                    OmniEditorSettings.instance.RadialFarClip, Is.EqualTo(originalFar));
            }
            finally
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = originalNear;
                OmniEditorSettings.instance.RadialFarClip = originalFar;
            }
        }

        [Test]
        public void SpatialSettings_KeepValuesAndTextInput()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            Omni.Logical.Position3 originalAnchor = settings.DefaultEditorAnchor;
            Omni.Logical.Scalar originalUnitSize = settings.DefaultEditorUnitSize;
            Omni.Logical.Scalar originalFlightSpeed = settings.FlightSpeedBase;
            Omni.Logical.Scalar originalApproachMinimum = settings.ApproachMinimumSurfaceDistance;
            try
            {
                var expectedAnchor = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    Logical("1e20"),
                    Logical("-2.5e-10"),
                    Logical("123.125")));
                Omni.Logical.Scalar expectedUnitSize = Logical("0.125");
                Omni.Logical.Scalar expectedFlightSpeed = Logical("1.25e20");
                Omni.Logical.Scalar expectedApproachMinimum =
                    Omni.Logical.Precision.CurrentResolution;

                settings.DefaultEditorAnchor = expectedAnchor;
                settings.DefaultEditorUnitSize = expectedUnitSize;
                Assert.That(settings.TrySetFlightSpeedBaseFromString("1.25e20"), Is.True);
                Assert.That(
                    settings.TrySetApproachMinimumSurfaceDistanceFromString(
                        expectedApproachMinimum.ToString()),
                    Is.True);

                Assert.That(settings.DefaultEditorAnchor, Is.EqualTo(expectedAnchor));
                Assert.That(settings.DefaultEditorUnitSize, Is.EqualTo(expectedUnitSize));
                Assert.That(settings.FlightSpeedBase, Is.EqualTo(expectedFlightSpeed));
                Assert.That(
                    settings.ApproachMinimumSurfaceDistance,
                    Is.EqualTo(expectedApproachMinimum));

                Assert.That(
                    settings.TrySetApproachMinimumSurfaceDistanceFromString("2.5e-12"),
                    Is.False,
                    "Logicalの最小量子未満は正の距離として受理してはいけません。");
                Assert.That(
                    settings.ApproachMinimumSurfaceDistance,
                    Is.EqualTo(expectedApproachMinimum));

                Assert.That(settings.TrySetFlightSpeedBaseFromString("-1"), Is.False);
                Assert.That(
                    settings.TrySetApproachMinimumSurfaceDistanceFromString("not-a-number"),
                    Is.False);
                Assert.That(settings.FlightSpeedBase, Is.EqualTo(expectedFlightSpeed));
                Assert.That(
                    settings.ApproachMinimumSurfaceDistance,
                    Is.EqualTo(expectedApproachMinimum));
            }
            finally
            {
                settings.DefaultEditorAnchor = originalAnchor;
                settings.DefaultEditorUnitSize = originalUnitSize;
                settings.FlightSpeedBase = originalFlightSpeed;
                settings.ApproachMinimumSurfaceDistance = originalApproachMinimum;
            }
        }

        [Test]
        public void ClipTextSetters_RoundTripScientificNotation()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            Omni.Logical.Scalar originalNear = settings.RadialNearClip;
            Omni.Logical.Scalar originalFar = settings.RadialFarClip;
            try
            {
                Assert.That(settings.TrySetRadialNearClipFromString("7.8125e-3"), Is.True);
                Assert.That(settings.TrySetRadialFarClipFromString("1e20"), Is.True);
                Assert.That(settings.RadialNearClip, Is.EqualTo(Logical("0.0078125")));
                Assert.That(settings.RadialFarClip, Is.EqualTo(Logical("1e20")));

                Assert.That(settings.TrySetRadialNearClipFromString("0"), Is.False);
                Assert.That(settings.TrySetRadialFarClipFromString("invalid"), Is.False);
            }
            finally
            {
                settings.RadialNearClip = originalNear;
                settings.RadialFarClip = originalFar;
            }
        }

        [Test]
        public void PhysicalAndInputSettings_UseFloatValues()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            float originalPivotLimit = settings.CameraPivotFloatLimit;
            float originalFlightRatio = settings.FlightSpeedStepRatio;
            float originalApproachRatio = settings.ApproachStepRatio;
            float originalScrollThreshold = settings.NavigationScrollStepThreshold;
            try
            {
                settings.CameraPivotFloatLimit = 250000f;
                settings.FlightSpeedStepRatio = 1.5f;
                settings.ApproachStepRatio = 1.25f;
                settings.NavigationScrollStepThreshold = 2f;

                Assert.That(settings.CameraPivotFloatLimit, Is.EqualTo(250000f));
                Assert.That(settings.FlightSpeedStepRatio, Is.EqualTo(1.5f));
                Assert.That(settings.ApproachStepRatio, Is.EqualTo(1.25f));
                Assert.That(settings.NavigationScrollStepThreshold, Is.EqualTo(2f));
            }
            finally
            {
                settings.CameraPivotFloatLimit = originalPivotLimit;
                settings.FlightSpeedStepRatio = originalFlightRatio;
                settings.ApproachStepRatio = originalApproachRatio;
                settings.NavigationScrollStepThreshold = originalScrollThreshold;
            }
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(
                Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value),
                Is.True);
            return value;
        }
    }
}
