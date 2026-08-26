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
                LogicalScalar near = OmniEditorSettings.instance.RadialLogicalNearClip;
                LogicalScalar far = OmniEditorSettings.instance.RadialLogicalFarClip;
                Assert.That(near, Is.GreaterThan(LogicalScalar.Zero));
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
        public void FixedPointQuantum_IsAUsableLogicalNearClip()
        {
            LogicalScalar quantum = LogicalPrecisionValidation.CurrentResolution;

            Assert.That(quantum, Is.EqualTo(new LogicalScalar(LogicalIntRaw.One)));
            Assert.That(quantum, Is.GreaterThan(LogicalScalar.Zero));
            Assert.That(quantum, Is.LessThan(RadialSettings.DefaultLogicalFarClip));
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
        public void RadialLogicalNearClip_RoundTripsExtremeValues()
        {
            // 現在の固定小数点量子をdoubleへ落とさず、raw limbのまま往復できること。
            LogicalScalar original = OmniEditorSettings.instance.RadialLogicalNearClip;
            try
            {
                LogicalScalar extreme = LogicalPrecisionValidation.CurrentResolution;
                OmniEditorSettings.instance.RadialLogicalNearClip = extreme;
                Assert.That(
                    OmniEditorSettings.instance.RadialLogicalNearClip,
                    Is.EqualTo(extreme));
            }
            finally
            {
                OmniEditorSettings.instance.RadialLogicalNearClip = original;
            }
        }

        [Test]
        public void RadialLogicalFarClip_RoundTrips()
        {
            LogicalScalar original = OmniEditorSettings.instance.RadialLogicalFarClip;
            LogicalScalar expected = Logical("1e20");
            try
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = expected;
                Assert.That(
                    OmniEditorSettings.instance.RadialLogicalFarClip,
                    Is.EqualTo(expected));
            }
            finally
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = original;
            }
        }

        [Test]
        public void Setters_SkipRedundantAssignment()
        {
            // GridMinorLineThickness等の既存プロパティと同じく、同じ値を再設定しても
            // 例外なく完了すること（Saveの過剰呼び出しを避ける等価チェックの経路を通す）。
            float originalNear = OmniEditorSettings.instance.StandardSceneViewNearClip;
            LogicalScalar originalLogicalFar =
                OmniEditorSettings.instance.RadialLogicalFarClip;
            try
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = originalNear;
                OmniEditorSettings.instance.RadialLogicalFarClip = originalLogicalFar;

                Assert.That(OmniEditorSettings.instance.StandardSceneViewNearClip, Is.EqualTo(originalNear));
                Assert.That(
                    OmniEditorSettings.instance.RadialLogicalFarClip, Is.EqualTo(originalLogicalFar));
            }
            finally
            {
                OmniEditorSettings.instance.StandardSceneViewNearClip = originalNear;
                OmniEditorSettings.instance.RadialLogicalFarClip = originalLogicalFar;
            }
        }

        [Test]
        public void SpatialSettings_KeepLogicalValuesAndTextInput()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            LogicalPosition3 originalAnchor = settings.DefaultEditorAnchor;
            LogicalScalar originalUnitSize = settings.DefaultEditorUnitSize;
            LogicalScalar originalFlightSpeed = settings.FlightSpeedBase;
            LogicalScalar originalApproachMinimum = settings.ApproachMinimumSurfaceDistance;
            try
            {
                var expectedAnchor = new LogicalPosition3(new LogicalVector3(
                    Logical("1e20"),
                    Logical("-2.5e-10"),
                    Logical("123.125")));
                LogicalScalar expectedUnitSize = Logical("0.125");
                LogicalScalar expectedFlightSpeed = Logical("1.25e20");
                LogicalScalar expectedApproachMinimum = Logical("2.5e-12");

                settings.DefaultEditorAnchor = expectedAnchor;
                settings.DefaultEditorUnitSize = expectedUnitSize;
                Assert.That(settings.TrySetFlightSpeedBaseFromString("1.25e20"), Is.True);
                Assert.That(
                    settings.TrySetApproachMinimumSurfaceDistanceFromString("2.5e-12"),
                    Is.True);

                Assert.That(settings.DefaultEditorAnchor, Is.EqualTo(expectedAnchor));
                Assert.That(settings.DefaultEditorUnitSize, Is.EqualTo(expectedUnitSize));
                Assert.That(settings.FlightSpeedBase, Is.EqualTo(expectedFlightSpeed));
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
        public void LogicalClipTextSetters_RoundTripScientificNotation()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            LogicalScalar originalNear = settings.RadialLogicalNearClip;
            LogicalScalar originalFar = settings.RadialLogicalFarClip;
            try
            {
                Assert.That(settings.TrySetRadialLogicalNearClipFromString("7.8125e-3"), Is.True);
                Assert.That(settings.TrySetRadialLogicalFarClipFromString("1e20"), Is.True);
                Assert.That(settings.RadialLogicalNearClip, Is.EqualTo(Logical("0.0078125")));
                Assert.That(settings.RadialLogicalFarClip, Is.EqualTo(Logical("1e20")));

                Assert.That(settings.TrySetRadialLogicalNearClipFromString("0"), Is.False);
                Assert.That(settings.TrySetRadialLogicalFarClipFromString("invalid"), Is.False);
            }
            finally
            {
                settings.RadialLogicalNearClip = originalNear;
                settings.RadialLogicalFarClip = originalFar;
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

        private static LogicalScalar Logical(string text)
        {
            Assert.That(
                LogicalScalar.TryParse(text, out LogicalScalar value),
                Is.True);
            return value;
        }
    }
}
