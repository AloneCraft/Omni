using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

// UnityEditor.Overlays は using しません。このアセンブリには既に
// Omni.Editor.Overlay 名前空間があり、単に Overlay と書くとそちらへ解決されるためです。

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 現在の視点座標（Unity座標・Origin・論理座標・基準カメラ）を表示する、
    /// 独立したScene Viewツールバー Overlayです。
    /// <para>
    /// スイッチは<b>このOverlayパネル自体の開閉</b>です。パネルが開いている
    /// （＝ツールバーの "SC" を押して展開されている）間だけ
    /// <see cref="OmniViewState.ShowCoordOverlay"/>を<c>true</c>にし、
    /// <c>SceneView.duringSceneGui</c>を購読して行を更新します。
    /// </para>
    /// <para>
    /// 論理座標 = Unity座標 + <see cref="LogicalFloatOrigin.Origin"/>です
    /// （<see cref="LogicalFloatOrigin.UnityToLogical"/>参照）。1e6を超える座標を
    /// 編集するときは、今どの論理位置にいるかがこれで見えないと作業になりません。
    /// </para>
    /// </summary>
    [UnityEditor.Overlays.OverlayAttribute(
        typeof(SceneView),
        "Omni.CoordOverlay",
        "Omni Logical",
        defaultDisplay: true)]
    public sealed class OmniCoordOverlay : UnityEditor.Overlays.Overlay
    {
        private static readonly Color UnityLabelColor = new(0.85f, 0.85f, 0.85f, 0.95f); // 灰色
        private static readonly Color OriginLabelColor = new(0.95f, 0.75f, 0.35f, 0.95f); // 橙
        private static readonly Color LogicalLabelColor = new(0.55f, 0.85f, 0.55f, 0.95f); // 緑
        private static readonly Color BasisLabelColor = new(0.6f, 0.85f, 1.0f, 0.95f); // 水色

        private OmniViewState m_State;
        private SceneView m_SceneView;
        private Label m_UnityLabel;
        private Label m_OriginLabel;
        private Label m_LogicalLabel;
        private Label m_BasisLabel;

        public override void OnCreated()
        {
            base.OnCreated();
            collapsed = false;
            displayedChanged += OnDisplayedChanged;
        }

        private void OnDisplayedChanged(bool isDisplayed)
        {
            if (isDisplayed)
            {
                collapsed = false;
            }
        }

        public override VisualElement CreatePanelContent()
        {
            if (containerWindow is not SceneView sceneView)
            {
                return new Label("Scene View 以外では表示できません。");
            }

            m_SceneView = sceneView;
            m_State = OmniViewStateRegistry.GetOrCreate(sceneView);

            var root = new VisualElement();
            m_UnityLabel = CreateLine(root, UnityLabelColor);
            m_OriginLabel = CreateLine(root, OriginLabelColor);
            m_LogicalLabel = CreateLine(root, LogicalLabelColor);
            m_BasisLabel = CreateLine(root, BasisLabelColor);

            root.RegisterCallback<AttachToPanelEvent>(_ => Subscribe());
            root.RegisterCallback<DetachFromPanelEvent>(_ => Unsubscribe());

            return root;
        }

        public override void OnWillBeDestroyed()
        {
            displayedChanged -= OnDisplayedChanged;
            Unsubscribe();
            m_UnityLabel = null;
            m_OriginLabel = null;
            m_LogicalLabel = null;
            m_BasisLabel = null;
            m_SceneView = null;
            m_State = null;
            base.OnWillBeDestroyed();
        }

        private static Label CreateLine(VisualElement parent, Color color)
        {
            var label = new Label
            {
                style = { color = color, unityFontStyleAndWeight = FontStyle.Bold, fontSize = 11 }
            };
            parent.Add(label);
            return label;
        }

        private void Subscribe()
        {
            if (m_State != null)
            {
                m_State.ShowCoordOverlay = true;
            }

            SceneView.duringSceneGui += OnSceneGui;
        }

        private void Unsubscribe()
        {
            SceneView.duringSceneGui -= OnSceneGui;

            if (m_State != null)
            {
                m_State.ShowCoordOverlay = false;
            }
        }

        private void OnSceneGui(SceneView sceneView)
        {
            if (sceneView != m_SceneView || sceneView.camera == null || m_State == null)
            {
                return;
            }

            Vector3 unityPos = sceneView.camera.transform.position;
            m_UnityLabel.text = $"Unity: ({unityPos.x:F2},  {unityPos.y:F2},  {unityPos.z:F2})";

            double3 origin = LogicalFloatOrigin.Origin;
            m_OriginLabel.text = $"Origin: ({origin.x:F2},  {origin.y:F2},  {origin.z:F2})";

            double3 logicalPos = LogicalFloatOrigin.UnityToLogical(
                new double3(unityPos.x, unityPos.y, unityPos.z));
            m_LogicalLabel.text = $"Logical: ({logicalPos.x:F2},  {logicalPos.y:F2},  {logicalPos.z:F2})";

            Camera basis = LogicalWarpCameraSelection.Resolve(m_State);
            m_BasisLabel.text = basis != null
                ? $"Basis: {basis.name} (depth {basis.depth:G4})"
                : "Basis: このScene Viewカメラ";
        }
    }
}
