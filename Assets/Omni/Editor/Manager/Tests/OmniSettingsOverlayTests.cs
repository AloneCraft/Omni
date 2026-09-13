using Omni.Editor.Viewport;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Localization;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniSettingsOverlay"/>（描画経路・実座標圏（物体）・Clipping Planes（論理）・
    /// グリッド設定をまとめたOverlay）の回帰テストです。
    /// </summary>
    public sealed class OmniSettingsOverlayTests
    {
        private SceneView m_SceneView;
        private Omni.Logical.Scalar m_OriginalNearClip;
        private Omni.Logical.Scalar m_OriginalFarClip;
        private float m_OriginalApproachStepRatio;
        private bool m_OriginalTrackballOrbitEnabled;
        private OmniLookRotationBasis m_OriginalLookRotationBasis;
        private bool m_OriginalLookInvertHorizontal;
        private bool m_OriginalLookInvertVertical;
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            // ラベル文言はTr()経由でロケール依存になったため、実行環境のEditor言語に
            // 関わらず結果が安定するよう、テスト中は明示的に英語へ固定する。
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");

            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
            m_OriginalNearClip = OmniEditorSettings.instance.RadialNearClip;
            m_OriginalFarClip = OmniEditorSettings.instance.RadialFarClip;
            m_OriginalApproachStepRatio = OmniEditorSettings.instance.ApproachStepRatio;
            m_OriginalTrackballOrbitEnabled = OmniEditorSettings.instance.TrackballOrbitEnabled;
            m_OriginalLookRotationBasis = OmniEditorSettings.instance.LookRotationBasis;
            m_OriginalLookInvertHorizontal = OmniEditorSettings.instance.LookInvertHorizontal;
            m_OriginalLookInvertVertical = OmniEditorSettings.instance.LookInvertVertical;
        }

        [TearDown]
        public void TearDown()
        {
            OmniEditorSettings.instance.RadialNearClip = m_OriginalNearClip;
            OmniEditorSettings.instance.RadialFarClip = m_OriginalFarClip;
            OmniEditorSettings.instance.ApproachStepRatio = m_OriginalApproachStepRatio;
            OmniEditorSettings.instance.TrackballOrbitEnabled = m_OriginalTrackballOrbitEnabled;
            OmniEditorSettings.instance.LookRotationBasis = m_OriginalLookRotationBasis;
            OmniEditorSettings.instance.LookInvertHorizontal = m_OriginalLookInvertHorizontal;
            OmniEditorSettings.instance.LookInvertVertical = m_OriginalLookInvertVertical;
            if (m_SceneView != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SceneView);
            }

            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void CreateContent_BuildsExpectedNamedElements()
        {
            VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });

            Assert.That(root.Q<EnumField>(OmniSettingsOverlay.RenderPathFieldName), Is.Not.Null);
            Assert.That(root.Q<TextField>(OmniSettingsOverlay.PhysicalSafetyLimitFieldName), Is.Not.Null);
            // カリング診断スイッチはSettingsではなくOmni Debugにだけ配置する。
            Assert.That(root.Q<Toggle>("omni-settings-disable-culling"), Is.Null);
            Assert.That(root.Q<TextField>(OmniSettingsOverlay.RadialNearClipFieldName), Is.Not.Null);
            Assert.That(root.Q<TextField>(OmniSettingsOverlay.RadialFarClipFieldName), Is.Not.Null);
            Assert.That(root.Q<Toggle>(OmniSettingsOverlay.GridFollowsCameraToggleName), Is.Not.Null);
            Assert.That(root.Q<SliderInt>(OmniSettingsOverlay.GridScaleFieldName), Is.Not.Null);
            Assert.That(root.Q<Toggle>(OmniSettingsOverlay.GridShowPlaneYZToggleName), Is.Not.Null);
            Assert.That(root.Q<Toggle>(OmniSettingsOverlay.GridShowPlaneXZToggleName), Is.Not.Null);
            Assert.That(root.Q<Toggle>(OmniSettingsOverlay.GridShowPlaneXYToggleName), Is.Not.Null);
            Assert.That(root.Q<ColorField>(OmniSettingsOverlay.GridXAxisColorFieldName), Is.Not.Null);
            Assert.That(root.Q<ColorField>(OmniSettingsOverlay.GridYAxisColorFieldName), Is.Not.Null);
            Assert.That(root.Q<ColorField>(OmniSettingsOverlay.GridZAxisColorFieldName), Is.Not.Null);
            // 不透明度は各ColorFieldのalphaが唯一の正本で、旧Strength Sliderは存在しない。
            Assert.That(root.Q<Slider>("omni-settings-grid-x-axis-strength"), Is.Null);
            Assert.That(root.Q<Slider>("omni-settings-grid-y-axis-strength"), Is.Null);
            Assert.That(root.Q<Slider>("omni-settings-grid-z-axis-strength"), Is.Null);
            Assert.That(root.Q<Button>(OmniSettingsOverlay.GridResetButtonName), Is.Not.Null);
            Assert.That(
                root.Q<DoubleField>(OmniSettingsOverlay.FlightAutoSpeedSecondsFieldName), Is.Not.Null);
            Assert.That(root.Q<TextField>(OmniSettingsOverlay.FlightSpeedBaseFieldName), Is.Not.Null);
            Assert.That(root.Q<FloatField>(OmniSettingsOverlay.FlightSpeedStepRatioFieldName), Is.Not.Null);
            Assert.That(root.Q<DropdownField>(OmniSettingsOverlay.ApproachShrinkFieldName), Is.Not.Null);
            Assert.That(
                root.Q<TextField>(OmniSettingsOverlay.ApproachMinimumSurfaceDistanceFieldName), Is.Not.Null);
            Assert.That(
                root.Q<FloatField>(OmniSettingsOverlay.NavigationScrollStepThresholdFieldName), Is.Not.Null);
            Assert.That(
                root.Q<IntegerField>(OmniSettingsOverlay.NavigationScrollStepMaxPerEventFieldName), Is.Not.Null);
            Assert.That(
                root.Q<DropdownField>(OmniSettingsOverlay.LookRotationBasisFieldName), Is.Not.Null);
            Assert.That(
                root.Q<Toggle>(OmniSettingsOverlay.LookInvertHorizontalToggleName), Is.Not.Null);
            Assert.That(
                root.Q<Toggle>(OmniSettingsOverlay.LookInvertVerticalToggleName), Is.Not.Null);
            Assert.That(
                root.Q<Toggle>(OmniSettingsOverlay.TrackballOrbitToggleName), Is.Null);
        }

        [Test]
        public void NavigatorOverlayVisibility_IsSceneViewLocalAndDisablesOmniNavigation()
        {
            SceneView secondSceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(m_SceneView, true);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(secondSceneView, false);

                Assert.That(
                    OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(m_SceneView),
                    Is.True);
                Assert.That(
                    OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(secondSceneView),
                    Is.False);

                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(m_SceneView, false);

                Assert.That(
                    OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(m_SceneView),
                    Is.False);
            }
            finally
            {
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(m_SceneView, false);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(secondSceneView, false);
                UnityEngine.Object.DestroyImmediate(secondSceneView);
            }
        }

        [Test]
        public void NavigationSection_ApproachShrinkDropdownDefaultsToCurrentValue()
        {
            OmniEditorSettings.instance.ApproachStepRatio = 1f / 0.95f;

            VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });
            var dropdown = root.Q<DropdownField>(OmniSettingsOverlay.ApproachShrinkFieldName);

            Assert.That(dropdown.value, Is.EqualTo("Reduce by 5% (default)"));
        }

        [Test]
        public void ResolveApproachShrinkLabel_UsesCurrentLocaleAfterStaticInitialization()
        {
            // SetUpで英語化された後に切り替えても、static readonly配列が翻訳済み文字列を
            // 固定していないことを確認する。
            Assert.That(
                OmniSettingsOverlay.ResolveApproachShrinkLabel(1f / 0.95f),
                Is.EqualTo("Reduce by 5% (default)"));

            OmniL10n.SetLocale("ja");

            Assert.That(
                OmniSettingsOverlay.ResolveApproachShrinkLabel(1f / 0.95f),
                Is.EqualTo(OmniL10n.Tr("Reduce by 5% (default)")));
        }

        [Test]
        public void NavigationSection_SelectingApproachShrinkPresetUpdatesSetting()
        {
            // UI Toolkitの変更イベントはPanel未接続のテストでは発火しないため（GridSectionの
            // リセットボタンテストと同じ制約）、往復ロジックを直接検証する。実際のコールバック
            // (OmniSettingsOverlay.cs内)はこの関数をそのまま呼ぶだけの薄いラッパー。
            bool ok = OmniSettingsOverlay.TryResolveApproachStepRatioFromLabel("Reduce by 50%", out float ratio);

            Assert.That(ok, Is.True);
            Assert.That(ratio, Is.EqualTo(2f).Within(1e-6f));
        }

        [Test]
        public void NavigationSection_LookRotationBasisUsesProjectSettingAcrossSceneViews()
        {
            OmniEditorSettings.instance.LookRotationBasis = OmniLookRotationBasis.World;
            SceneView secondSceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement first = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });
                Assert.That(
                    first.Q<DropdownField>(OmniSettingsOverlay.LookRotationBasisFieldName).value,
                    Is.EqualTo("World"));

                OmniEditorSettings.instance.LookRotationBasis = OmniLookRotationBasis.View;
                VisualElement second = OmniSettingsOverlay.CreateContent(secondSceneView, () => { });
                VisualElement reopened = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });

                Assert.That(
                    second.Q<DropdownField>(OmniSettingsOverlay.LookRotationBasisFieldName).value,
                    Is.EqualTo("View"));
                Assert.That(
                    reopened.Q<DropdownField>(OmniSettingsOverlay.LookRotationBasisFieldName).value,
                    Is.EqualTo("View"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(secondSceneView);
            }
        }

        [Test]
        public void LookRotationBasisLabels_RoundTripInCurrentLocale()
        {
            Assert.That(
                OmniSettingsOverlay.ResolveLookRotationBasisLabel(OmniLookRotationBasis.World),
                Is.EqualTo("World"));
            Assert.That(
                OmniSettingsOverlay.TryResolveLookRotationBasisFromLabel(
                    "View", out OmniLookRotationBasis view),
                Is.True);
            Assert.That(view, Is.EqualTo(OmniLookRotationBasis.View));

            OmniL10n.SetLocale("ja");
            string worldLabel = OmniSettingsOverlay.ResolveLookRotationBasisLabel(
                OmniLookRotationBasis.World);
            Assert.That(worldLabel, Is.EqualTo(OmniL10n.Tr("World")));
            Assert.That(
                OmniSettingsOverlay.TryResolveLookRotationBasisFromLabel(
                    worldLabel, out OmniLookRotationBasis world),
                Is.True);
            Assert.That(world, Is.EqualTo(OmniLookRotationBasis.World));
        }

        /// <summary>共有設定アセットに保存するRMB回転基準の既定値を固定します。</summary>
        [Test]
        public void LookRotationBasis_DefaultsToWorldInProjectSettings()
        {
            string settingsPath = Path.Combine(
                Path.GetDirectoryName(Application.dataPath),
                "ProjectSettings",
                "OmniEditorSettings.asset");
            string text = File.ReadAllText(settingsPath);

            StringAssert.Contains("m_LookRotationBasis: 0", text);
        }

        [Test]
        public void CreateContent_ClippingPlanes()
        {
            {
                //自己中心モードでは編集可能で、2の冪でないNearに警告が出ることのテスト
                OmniViewStateRegistry.GetOrCreate(m_SceneView).NearClip = Logical("0.01");
                VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });

                var nearField = root.Q<TextField>(OmniSettingsOverlay.RadialNearClipFieldName);
                var warning = root.Q<SelectableLabel>(OmniSettingsOverlay.NearClipWarningLabelName);

                Assert.That(nearField.enabledSelf, Is.True);
                Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            }
            {
                //2の冪ちょうどのNearでは警告が出ないことのテスト
                OmniViewStateRegistry.GetOrCreate(m_SceneView).NearClip =
                    Logical("0.0078125"); // 2^-7
                VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });

                var warning = root.Q<SelectableLabel>(OmniSettingsOverlay.NearClipWarningLabelName);

                Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.None));
            }
            {
                //基準カメラ(Observer)モードでは読み取り専用になり、供給元カメラの値が出ることのテスト
                var cameraObject = new GameObject("Observer Reference Camera");
                try
                {
                    Camera camera = cameraObject.AddComponent<Camera>();
                    RadialCamera driver = cameraObject.AddComponent<RadialCamera>();
                    driver.nearClip = Logical("0.5");
                    driver.farClip = Logical("999");

                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                    state.UseGameCameraAsWarpCenter = true;
                    state.WarpCameraOverride = camera;

                    VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });
                    var nearField = root.Q<TextField>(OmniSettingsOverlay.RadialNearClipFieldName);
                    var farField = root.Q<TextField>(OmniSettingsOverlay.RadialFarClipFieldName);

                    Assert.That(nearField.enabledSelf, Is.False);
                    Assert.That(nearField.value, Is.EqualTo("5.00e-1"));
                    Assert.That(farField.value, Is.EqualTo("9.99e2"));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(cameraObject);
                    OmniViewState resetState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                    resetState.UseGameCameraAsWarpCenter = false;
                    resetState.WarpCameraOverride = null;
                }
            }
        }

        [Test]
        public void GridSection_ResetButtonIsWiredToDefaults()
        {
            // クリック自体（PointerDown/Upの一連のイベント）はPanelへアタッチしないと
            // 正しく発火しないため、ここではボタンの存在と、実際にボタンが書き戻す先である
            // OmniEditorSpatialBoundaryの既定値が正しいことを確認する。往復自体は
            // OmniSceneOverlayControllerのSetGrid*経由（既存の設定往復と同じ経路）。
            VisualElement root = OmniSettingsOverlay.CreateContent(m_SceneView, () => { });
            var resetButton = root.Q<Button>(OmniSettingsOverlay.GridResetButtonName);

            Assert.That(resetButton, Is.Not.Null);
            Assert.That(resetButton.text, Is.EqualTo("Reset Grid to Defaults"));

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            var controller = new OmniSceneOverlayController(m_SceneView, () => { });
            Color originalColor = state.GridXAxisColor;
            try
            {
                // alphaも色と同じColorFieldで指定される。旧Strength値を別途書き戻さない。
                state.GridXAxisColor = new Color(0.0f, 0.0f, 0.0f, 0.1f);

                controller.SetGridXAxisColor(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0));

                Assert.That(state.GridXAxisColor,
                    Is.EqualTo(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0)));
                Assert.That(state.GridXAxisColor.a,
                    Is.EqualTo(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0).a));
            }
            finally
            {
                controller.SetGridXAxisColor(originalColor);
                controller.Dispose();
            }
        }

        [Test]
        public void CreateContent_ThreeArgumentVisibilityGuardPreservesGenericOwnerContract()
        {
            VisualElement root = OmniSettingsOverlay.CreateContent(
                m_SceneView, () => { }, () => false);

            Assert.That(root.Q<EnumField>(OmniSettingsOverlay.RenderPathFieldName), Is.Not.Null);
            Assert.That(root.Q<DropdownField>(OmniSettingsOverlay.ApproachShrinkFieldName), Is.Not.Null);
        }

        [Test]
        public void Source_HasNoPeriodicPollingAndPresetKeysRemainLocaleDynamic()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni/Editor/Overlay/OmniSettingsOverlay.cs");
            string source = File.ReadAllText(sourcePath);

            StringAssert.DoesNotContain(".Every(250)", source);
            StringAssert.DoesNotContain("schedule.Execute", source);
            StringAssert.Contains("Undo.undoRedoPerformed-=OnUndoRedoPerformed", source);
            StringAssert.Contains("ObjectChangeEvents.changesPublished-=OnObjectChangesPublished", source);
            StringAssert.Contains("SceneView.duringSceneGui-=OnSceneGui", source);
            StringAssert.Contains(
                "private static readonly (string LabelKey, float RemainingFraction)[] ApproachShrinkPresets",
                source);
            StringAssert.Contains("OmniL10n.Tr(ApproachShrinkPresets[i].LabelKey)", source);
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
