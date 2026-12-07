using System.Linq;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 検証Sceneの共通操作をEditorで使う入口です。生成器が主Cameraへ付け、
    /// Scene View OverlayとInspectorが同じRadial切替とScene固有の操作を出します。
    /// </summary>
    internal static class OmniVerificationSceneControlsEditorUtility
    {
        /// <summary>主Cameraへ自由飛行と共通操作を付けます。既存の値は上書きしません。</summary>
        internal static OmniVerificationSceneControls Install(Camera camera, OmniVerificationMotion motion = null)
        {
            ThemeStyleSheet theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(
                OmniVerificationSceneControls.DefaultThemePath);
            if (motion == null && camera != null && camera.TryGetComponent(out OmniVerificationSceneControls existing))
            {
                motion = existing.Motion;
            }

            return OmniVerificationSceneControls.Install(camera, motion, theme);
        }

        /// <summary>
        /// Edit ModeでRadial／標準を切り替えます。Undoで戻せます。有効にしたとき、Scene Viewが
        /// 基準のRadialCameraを持っていなければこのCameraを選び、Scene Viewでも同じ写像を見られるようにします。
        /// </summary>
        internal static void SetRadialEnabled(OmniVerificationSceneControls controls, bool enabled, SceneView sceneView)
        {
            RadialCamera radialCamera = controls != null ? controls.RadialCamera : null;
            if (radialCamera == null)
            {
                return;
            }

            if (!Application.isPlaying)
            {
                Undo.RecordObject(radialCamera, enabled
                    ? OmniVerificationUiText.Tr("Enable Radial", "対数描画を有効にする")
                    : OmniVerificationUiText.Tr("Disable Radial", "対数描画を無効にする"));
            }

            controls.SetRadialEnabled(enabled);
            if (enabled && sceneView != null)
            {
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
                if (state != null && Omni.Logical.WarpCameraSelection.Resolve(state) == null)
                {
                    state.WarpCameraOverride = controls.GetComponent<Camera>();
                }
            }

            SceneView.RepaintAll();
        }

        /// <summary>ロード済みSceneのうち、アクティブSceneの共通操作を優先して返します。</summary>
        internal static OmniVerificationSceneControls FindActive()
        {
            OmniVerificationSceneControls[] all = Object.FindObjectsByType<OmniVerificationSceneControls>(
                FindObjectsInactive.Exclude);
            if (all.Length == 0)
            {
                return null;
            }

            Scene active = SceneManager.GetActiveScene();
            OmniVerificationSceneControls inActive = all.FirstOrDefault(item => item.gameObject.scene == active);
            if (inActive != null)
            {
                return inActive;
            }

            return all[0];
        }
    }

    /// <summary>共通操作のInspectorです。Radial切替とScene固有の操作を出します。</summary>
    [CustomEditor(typeof(OmniVerificationSceneControls))]
    internal sealed class OmniVerificationSceneControlsEditor : UnityEditor.Editor
    {
        internal const string ActionsContainerName = "omni-verification-scene-actions";

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            InspectorElement.FillDefaultInspector(root, this.serializedObject, this);
            var controls = (OmniVerificationSceneControls)this.target;
            var radialButton = new Button();
            radialButton.style.marginTop = 6;
            radialButton.clicked += () =>
            {
                OmniVerificationSceneControlsEditorUtility.SetRadialEnabled(
                    controls, !controls.RadialEnabled, SceneView.lastActiveSceneView);
                UpdateRadialButton(radialButton, controls);
            };
            UpdateRadialButton(radialButton, controls);
            root.Add(radialButton);

            var status = new Label { style = { whiteSpace = WhiteSpace.Normal, marginTop = 4 } };
            var actions = new VisualElement { name = ActionsContainerName };
            actions.style.marginTop = 6;
            OmniVerificationSceneActions.BuildButtons(actions, status, () => controls.gameObject.scene.path);
            root.Add(actions);
            root.Add(status);
            return root;
        }

        internal static void UpdateRadialButton(Button button, OmniVerificationSceneControls controls)
        {
            if (controls == null || controls.RadialCamera == null)
            {
                button.text = OmniVerificationUiText.Tr(
                    "Radial: none (standard only)", "対数描画（Radial）: なし（標準のみ）");
                button.SetEnabled(false);
                return;
            }

            button.SetEnabled(true);
            if (controls.RadialEnabled)
            {
                button.text = OmniVerificationUiText.Tr("Radial: ON", "対数描画（Radial）: ON");
            }
            else
            {
                button.text = OmniVerificationUiText.Tr(
                    "Radial: OFF (standard)", "対数描画（Radial）: OFF（標準）");
            }
        }
    }

    /// <summary>
    /// 検証Sceneを開いている間だけScene Viewに出るOverlayです。Radial／標準の切替、
    /// Scene固有の操作、検証一覧（入口Scene）を開く操作を出します。
    /// </summary>
    [Overlay(typeof(SceneView), OverlayId, "Omni Verification", true)]
    internal sealed class OmniVerificationSceneOverlay : Overlay, ITransientOverlay
    {
        internal const string OverlayId = "omni-verification-scene-overlay";

        private OmniVerificationSceneControls m_Controls;
        private FunctionsVerificationLauncher m_Launcher;
        private bool m_Resolved;
        private string m_BuiltForScenePath;
        private VisualElement m_Root;

        public bool visible
        {
            get
            {
                if (EditorApplication.isPlaying)
                {
                    return false;
                }

                if (!this.m_Resolved)
                {
                    this.Resolve();
                }

                return this.m_Controls != null || this.m_Launcher != null;
            }
        }

        public override void OnCreated()
        {
            // 属性の表示名は定数なので、表示言語に合わせてここで差し替える。
            this.displayName = OmniVerificationUiText.OverlayTitle;
            EditorApplication.hierarchyChanged += this.OnHierarchyChanged;
            EditorSceneManager.activeSceneChangedInEditMode += this.OnActiveSceneChanged;
        }

        public override void OnWillBeDestroyed()
        {
            EditorApplication.hierarchyChanged -= this.OnHierarchyChanged;
            EditorSceneManager.activeSceneChangedInEditMode -= this.OnActiveSceneChanged;
        }

        public override VisualElement CreatePanelContent()
        {
            this.m_Root = new VisualElement();
            this.m_Root.style.minWidth = 200;
            this.Rebuild();
            return this.m_Root;
        }

        private void OnHierarchyChanged()
        {
            this.Refresh();
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            this.Refresh();
        }

        private void Resolve()
        {
            this.m_Controls = OmniVerificationSceneControlsEditorUtility.FindActive();
            this.m_Launcher = null;
            if (this.m_Controls == null)
            {
                this.m_Launcher = Object.FindAnyObjectByType<FunctionsVerificationLauncher>();
            }

            this.m_Resolved = true;
        }

        private string ResolvedScenePath()
        {
            if (this.m_Controls != null)
            {
                return this.m_Controls.gameObject.scene.path;
            }

            if (this.m_Launcher != null)
            {
                return this.m_Launcher.gameObject.scene.path;
            }

            return null;
        }

        private void Refresh()
        {
            this.Resolve();
            if (this.ResolvedScenePath() != this.m_BuiltForScenePath)
            {
                this.Rebuild();
            }
        }

        private void Rebuild()
        {
            if (this.m_Root == null)
            {
                return;
            }

            this.m_Root.Clear();
            if (!this.m_Resolved)
            {
                this.Resolve();
            }

            this.m_BuiltForScenePath = this.ResolvedScenePath();
            OmniVerificationSceneControls controls = this.m_Controls;
            if (controls == null)
            {
                if (this.m_Launcher != null)
                {
                    this.m_Root.Add(FunctionsVerificationLauncherEditor.BuildList(this.m_Launcher, 360f));
                }

                return;
            }

            this.m_Root.Add(new Label(controls.gameObject.scene.name));
            if (!string.IsNullOrEmpty(controls.Description))
            {
                this.m_Root.Add(new Label(controls.Description)
                {
                    style = { whiteSpace = WhiteSpace.Normal, maxWidth = 320, marginBottom = 4 }
                });
            }
            var radialButton = new Button();
            radialButton.clicked += () =>
            {
                OmniVerificationSceneControlsEditorUtility.SetRadialEnabled(
                    controls, !controls.RadialEnabled, this.containerWindow as SceneView);
                OmniVerificationSceneControlsEditor.UpdateRadialButton(radialButton, controls);
            };
            OmniVerificationSceneControlsEditor.UpdateRadialButton(radialButton, controls);
            this.m_Root.Add(radialButton);

            var selectCamera = new Button(() => Selection.activeGameObject = controls.gameObject)
            {
                text = OmniVerificationUiText.Tr("Select Main Camera", "主カメラを選択"),
                tooltip = OmniVerificationUiText.Tr(
                    "Selects the main camera of this verification scene.",
                    "この検証 Scene の主カメラを選択します。")
            };
            this.m_Root.Add(selectCamera);

            var status = new Label { style = { whiteSpace = WhiteSpace.Normal, maxWidth = 260 } };
            OmniVerificationSceneActions.BuildButtons(this.m_Root, status, () => controls.gameObject.scene.path);
            if (controls.gameObject.scene.path != FunctionsVerificationLauncherBuilder.EntryScenePath &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(FunctionsVerificationLauncherBuilder.EntryScenePath) != null)
            {
                var openList = new Button(FunctionsVerificationLauncherEditor.OpenEntryScene)
                {
                    text = OmniVerificationUiText.Tr("Functions Verification List", "検証の一覧を開く"),
                    tooltip = OmniVerificationUiText.Tr(
                        "Opens the scene that lists all verification scenes.",
                        "全ての検証 Scene を並べた一覧の Scene を開きます。")
                };
                this.m_Root.Add(openList);
            }

            this.m_Root.Add(status);
        }
    }

    /// <summary>
    /// Edit ModeのScene Viewへ、検証Sceneの比較列の見出しを基準の物体の上に描きます。
    /// Play中はGame Viewのパネルが同じ見出しを出します。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniVerificationSceneColumnLabels
    {
        private static GUIStyle s_Style;

        static OmniVerificationSceneColumnLabels()
        {
            SceneView.duringSceneGui += Draw;
        }

        private static void Draw(SceneView sceneView)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            OmniVerificationSceneControls[] all = Object.FindObjectsByType<OmniVerificationSceneControls>(
                FindObjectsInactive.Exclude);
            if (all.Length == 0)
            {
                return;
            }

            if (s_Style == null)
            {
                s_Style = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white, background = Texture2D.grayTexture },
                    padding = new RectOffset(6, 6, 2, 2)
                };
            }

            foreach (OmniVerificationSceneControls controls in all)
            {
                foreach (OmniVerificationSceneControls.ColumnLabel column in controls.ColumnLabels)
                {
                    if (column.anchor == null || string.IsNullOrEmpty(column.text))
                    {
                        continue;
                    }

                    Handles.Label(OmniVerificationSceneControls.ColumnLabelPosition(column), OmniVerificationSceneControls.ColumnLabelText(column), s_Style);
                }
            }
        }
    }
}
