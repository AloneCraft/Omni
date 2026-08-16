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
    /// <c>ProjectSettings/OmniEditorSettings.asset</c> を汚しません
    /// （<see cref="OmniEditorSpatialBoundaryTests.GridMajorLineEvery_IsRoundedToPowerOfTwo"/>
    /// と同じパターンです）。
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
                double near = OmniEditorSettings.instance.RadialLogicalNearClip;
                double far = OmniEditorSettings.instance.RadialLogicalFarClip;
                Assert.That(near, Is.GreaterThan(0.0));
                Assert.That(double.IsFinite(near), Is.True);
                Assert.That(far, Is.GreaterThan(near));
                Assert.That(double.IsFinite(far), Is.True);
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
            double quantum = LogicalPrecisionValidation.Resolution(LogicalPrecision.FractionalBits);

            Assert.That(quantum, Is.GreaterThan(0.0));
            Assert.That(double.IsFinite(quantum), Is.True);
            Assert.That(quantum, Is.LessThan(1.0e-50));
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
            // quantum級（8.35e-53）の精度を保ったまま往復できること。SessionState.GetFloat/SetFloat
            // 経由（OmniViewStateの一部フィールドが使う方式）だとfloat32へ丸まり意味を失うため、
            // OmniEditorSettings（SerializeField double）を正本にした設計そのものを固定する。
            double original = OmniEditorSettings.instance.RadialLogicalNearClip;
            try
            {
                double extreme = LogicalPrecisionValidation.Resolution(LogicalPrecision.FractionalBits);
                OmniEditorSettings.instance.RadialLogicalNearClip = extreme;
                Assert.That(OmniEditorSettings.instance.RadialLogicalNearClip, Is.EqualTo(extreme));
            }
            finally
            {
                OmniEditorSettings.instance.RadialLogicalNearClip = original;
            }
        }

        [Test]
        public void RadialLogicalFarClip_RoundTrips()
        {
            double original = OmniEditorSettings.instance.RadialLogicalFarClip;
            try
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = 1.0e20;
                Assert.That(OmniEditorSettings.instance.RadialLogicalFarClip, Is.EqualTo(1.0e20));
            }
            finally
            {
                OmniEditorSettings.instance.RadialLogicalFarClip = original;
            }
        }

        [Test]
        public void Setters_SkipRedundantAssignment()
        {
            // GridMajorLineEvery等の既存プロパティと同じく、同じ値を再設定しても
            // 例外なく完了すること（Saveの過剰呼び出しを避ける等価チェックの経路を通す）。
            float originalNear = OmniEditorSettings.instance.StandardSceneViewNearClip;
            double originalLogicalFar = OmniEditorSettings.instance.RadialLogicalFarClip;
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
    }
}
