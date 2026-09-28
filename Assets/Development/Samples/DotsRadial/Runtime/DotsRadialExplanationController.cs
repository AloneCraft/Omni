using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Omni.Development.DotsRadial
{
    /// <summary>展示物のホバー説明とクリック固定を制御します。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class DotsRadialExplanationController : MonoBehaviour
    {
        private const float HoverDelaySeconds = 0.12f;
        private const float MarkerHalfSize = 12f;

        [SerializeField] private DotsRadialBootstrap threeDimensional;
        [SerializeField] private DotsRadial2DBootstrap twoDimensional;

        private readonly List<DotsRadialExplanationTarget> m_Targets = new();
        private readonly List<DotsRadialProjectedExplanationTarget> m_Projected = new();
        private readonly List<int> m_HitProjectedIndices = new();
        private readonly List<int> m_PinnedTargetIndices = new();

        private VisualElement m_Root;
        private VisualElement m_Panel;
        private VisualElement m_InteractionSurface;
        private VisualElement m_TargetMarker;
        private VisualElement m_Connector;
        private VisualElement m_SpriteMaskMarker;
        private VisualElement m_Callout;
        private VisualElement m_CalloutDetails;
        private VisualElement m_CalloutCandidates;
        private Label m_CalloutTitle;
        private Label m_CalloutRoute;
        private Label m_CalloutSummary;
        private Label m_CalloutShader;
        private Label m_CalloutFamily;
        private Label m_CalloutMesh;
        private Label m_CalloutDetail;
        private Label m_CalloutCandidateCount;
        private Button m_CalloutClose;
        private Button m_CalloutNext;

        private Vector2 m_PointerPosition;
        private Vector2 m_LastAnchor;
        private float m_HoverStartedAt;
        private int m_ObservedRevision = int.MinValue;
        private int m_HoverTargetIndex = -1;
        private int m_PinnedTargetIndex = -1;
        private int m_PinnedCandidateCursor;
        private bool m_HasPointer;

        /// <summary>実操作検証が固定状態を観測するための読み取り値です。</summary>
        public bool IsPinned => m_PinnedTargetIndex >= 0;
        /// <summary>現在表示中の対象IDです。</summary>
        public string ActiveTargetId => IsPinned && m_PinnedTargetIndex < m_Targets.Count
            ? m_Targets[m_PinnedTargetIndex].Id
            : m_HoverTargetIndex >= 0 && m_HoverTargetIndex < m_Targets.Count
                ? m_Targets[m_HoverTargetIndex].Id
                : string.Empty;
        /// <summary>Entity数に依存しない現在の説明対象数です。</summary>
        public int TargetCount => m_Targets.Count;

        private void OnEnable()
        {
            BindUi();
            RefreshTargetCache(force: true);
        }

        private void OnDisable()
        {
            if (m_InteractionSurface != null)
            {
                m_InteractionSurface.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
                m_InteractionSurface.UnregisterCallback<PointerLeaveEvent>(OnPointerLeave);
                m_InteractionSurface.UnregisterCallback<PointerDownEvent>(OnPointerDown);
            }
        }

        private void Update()
        {
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                ClearPinnedTarget();
            }
            RefreshTargetCache(force: false);
            ProjectTargets();
            UpdateSpriteMaskMarker();
            UpdateExplanationDisplay();
        }

        /// <summary>Scene生成器が対象bootstrapを設定します。</summary>
        public void Configure(
            DotsRadialBootstrap threeDimensionalBootstrap,
            DotsRadial2DBootstrap twoDimensionalBootstrap)
        {
            threeDimensional = threeDimensionalBootstrap;
            twoDimensional = twoDimensionalBootstrap;
            RefreshTargetCache(force: true);
        }

        private void BindUi()
        {
            m_Root = GetComponent<UIDocument>().rootVisualElement;
            m_Panel = m_Root.Q<VisualElement>("panel");
            m_InteractionSurface = m_Root.Q<VisualElement>("interaction-surface");
            m_TargetMarker = m_Root.Q<VisualElement>("target-marker");
            m_Connector = m_Root.Q<VisualElement>("target-connector");
            m_SpriteMaskMarker = m_Root.Q<VisualElement>("sprite-mask-marker");
            m_Callout = m_Root.Q<VisualElement>("callout");
            m_CalloutDetails = m_Root.Q<VisualElement>("callout-details");
            m_CalloutCandidates = m_Root.Q<VisualElement>("callout-candidates");
            m_CalloutTitle = m_Root.Q<Label>("callout-title");
            m_CalloutRoute = m_Root.Q<Label>("callout-route");
            m_CalloutSummary = m_Root.Q<Label>("callout-summary");
            m_CalloutShader = m_Root.Q<Label>("callout-shader");
            m_CalloutFamily = m_Root.Q<Label>("callout-family");
            m_CalloutMesh = m_Root.Q<Label>("callout-mesh");
            m_CalloutDetail = m_Root.Q<Label>("callout-detail");
            m_CalloutCandidateCount = m_Root.Q<Label>("callout-candidate-count");
            m_CalloutClose = m_Root.Q<Button>("callout-close");
            m_CalloutNext = m_Root.Q<Button>("callout-next");

            if (m_InteractionSurface != null)
            {
                m_InteractionSurface.RegisterCallback<PointerMoveEvent>(OnPointerMove);
                m_InteractionSurface.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
                m_InteractionSurface.RegisterCallback<PointerDownEvent>(OnPointerDown);
            }
            if (m_CalloutClose != null) m_CalloutClose.clicked += ClearPinnedTarget;
            if (m_CalloutNext != null) m_CalloutNext.clicked += SelectNextPinnedCandidate;
            HideExplanation();
        }

        private void OnPointerMove(PointerMoveEvent pointerEvent)
        {
            m_PointerPosition = pointerEvent.position;
            m_HasPointer = true;
        }

        private void OnPointerLeave(PointerLeaveEvent pointerEvent)
        {
            m_HasPointer = false;
            m_HoverTargetIndex = -1;
            if (!IsPinned) HideExplanation();
        }

        private void OnPointerDown(PointerDownEvent pointerEvent)
        {
            if (pointerEvent.button != 0) return;
            m_PointerPosition = pointerEvent.position;
            m_HasPointer = true;
            CollectCurrentHits();
            if (m_HitProjectedIndices.Count == 0)
            {
                ClearPinnedTarget();
                return;
            }

            m_PinnedTargetIndices.Clear();
            for (int index = 0; index < m_HitProjectedIndices.Count; index++)
            {
                m_PinnedTargetIndices.Add(
                    m_Projected[m_HitProjectedIndices[index]].TargetIndex);
            }
            m_PinnedCandidateCursor = 0;
            m_PinnedTargetIndex = m_PinnedTargetIndices[0];
            m_HoverTargetIndex = -1;
            ShowTarget(m_PinnedTargetIndex, pinned: true);
        }

        private void RefreshTargetCache(bool force)
        {
            int revision = threeDimensional != null
                ? threeDimensional.ExplanationRevision
                : twoDimensional != null
                    ? twoDimensional.ExplanationRevision
                    : 0;
            if (!force && revision == m_ObservedRevision) return;

            string pinnedId = IsPinned && m_PinnedTargetIndex < m_Targets.Count
                ? m_Targets[m_PinnedTargetIndex].Id
                : string.Empty;
            if (threeDimensional != null)
            {
                threeDimensional.CollectExplanationTargets(m_Targets);
            }
            else if (twoDimensional != null)
            {
                twoDimensional.CollectExplanationTargets(m_Targets);
            }
            else
            {
                m_Targets.Clear();
            }
            m_ObservedRevision = revision;
            m_PinnedTargetIndices.Clear();
            m_PinnedTargetIndex = FindTargetIndex(pinnedId);
            if (m_PinnedTargetIndex >= 0)
            {
                m_PinnedTargetIndices.Add(m_PinnedTargetIndex);
                m_PinnedCandidateCursor = 0;
            }
            else
            {
                m_HoverTargetIndex = -1;
                HideExplanation();
            }
        }

        private void ProjectTargets()
        {
            m_Projected.Clear();
            Camera camera = Camera.main;
            if (camera == null || m_Root?.panel == null) return;
            for (int index = 0; index < m_Targets.Count; index++)
            {
                DotsRadialExplanationTarget target = m_Targets[index];
                if (DotsRadialExplanationProjection.TryProject(
                        in target, index, camera, m_Root,
                        out DotsRadialProjectedExplanationTarget projected))
                {
                    m_Projected.Add(projected);
                }
            }
        }

        private void UpdateExplanationDisplay()
        {
            if (IsPinned)
            {
                ShowTarget(m_PinnedTargetIndex, pinned: true);
                return;
            }
            if (!m_HasPointer)
            {
                HideExplanation();
                return;
            }

            CollectCurrentHits();
            int next = m_HitProjectedIndices.Count > 0
                ? m_Projected[m_HitProjectedIndices[0]].TargetIndex
                : -1;
            if (next != m_HoverTargetIndex)
            {
                m_HoverTargetIndex = next;
                m_HoverStartedAt = Time.unscaledTime;
                HideExplanation();
            }
            if (next >= 0 && Time.unscaledTime - m_HoverStartedAt >= HoverDelaySeconds)
            {
                ShowTarget(next, pinned: false);
            }
        }

        private void CollectCurrentHits()
        {
            DotsRadialExplanationProjection.CollectHits(
                m_Projected, m_PointerPosition, m_HitProjectedIndices);
        }

        private void ShowTarget(int targetIndex, bool pinned)
        {
            if (targetIndex < 0 || targetIndex >= m_Targets.Count || m_Callout == null)
            {
                HideExplanation();
                return;
            }

            DotsRadialExplanationTarget target = m_Targets[targetIndex];
            bool hasProjection = TryFindProjection(
                targetIndex, out DotsRadialProjectedExplanationTarget projected);
            bool onScreen = hasProjection && projected.OnScreen;
            if (!pinned && !onScreen)
            {
                HideExplanation();
                return;
            }

            Vector2 panelSize = m_Root.contentRect.size;
            Vector2 anchor = hasProjection
                ? projected.PanelPosition
                : m_LastAnchor.sqrMagnitude > 0f
                    ? m_LastAnchor
                    : new Vector2(panelSize.x - 40f, panelSize.y * 0.5f);
            if (onScreen)
            {
                m_LastAnchor = anchor;
            }
            else
            {
                anchor = new Vector2(
                    Mathf.Clamp(anchor.x, 18f, Mathf.Max(18f, panelSize.x - 18f)),
                    Mathf.Clamp(anchor.y, 18f, Mathf.Max(18f, panelSize.y - 18f)));
            }

            m_Callout.style.display = DisplayStyle.Flex;
            m_Callout.pickingMode = pinned ? PickingMode.Position : PickingMode.Ignore;
            m_CalloutTitle.text = target.Title;
            m_CalloutRoute.text = onScreen || !pinned
                ? target.RouteLabel
                : target.RouteLabel + "  •  対象は画面外";
            m_CalloutSummary.text = target.Summary;
            m_CalloutShader.text = string.IsNullOrEmpty(target.ShaderName)
                ? string.Empty
                : "Shader  " + target.ShaderName;
            m_CalloutFamily.text = "Family  " + target.FamilyLabel;
            m_CalloutMesh.text = "Mesh  " + target.MeshLabel;
            m_CalloutDetail.text = target.Detail;
            SetDisplayed(m_CalloutDetails, pinned);
            SetDisplayed(m_CalloutClose, pinned);
            bool multiple = pinned && m_PinnedTargetIndices.Count > 1;
            SetDisplayed(m_CalloutCandidates, multiple);
            if (multiple)
            {
                m_CalloutCandidateCount.text =
                    $"重なり候補 {m_PinnedCandidateCursor + 1} / {m_PinnedTargetIndices.Count}";
            }
            ApplyRouteClass(target.RouteLabel, target.Kind);

            Vector2 bubbleSize = ResolveBubbleSize(pinned);
            Vector2 desired = new(anchor.x + 28f, anchor.y - 22f);
            if (desired.x + bubbleSize.x > panelSize.x - 10f)
            {
                desired.x = anchor.x - bubbleSize.x - 28f;
            }
            Rect reserved = m_Panel != null ? m_Panel.worldBound : default;
            Vector2 bubble = DotsRadialExplanationProjection.ClampBubble(
                desired, bubbleSize, panelSize, reserved);
            m_Callout.style.left = bubble.x;
            m_Callout.style.top = bubble.y;
            PositionMarkerAndConnector(anchor, bubble, bubbleSize, onScreen);
        }

        private void PositionMarkerAndConnector(
            Vector2 anchor,
            Vector2 bubble,
            Vector2 bubbleSize,
            bool onScreen)
        {
            SetDisplayed(m_TargetMarker, onScreen);
            SetDisplayed(m_Connector, onScreen);
            if (!onScreen) return;

            m_TargetMarker.style.left = anchor.x - MarkerHalfSize;
            m_TargetMarker.style.top = anchor.y - MarkerHalfSize;
            float bubbleEdge = bubble.x > anchor.x ? bubble.x : bubble.x + bubbleSize.x;
            m_Connector.style.left = Mathf.Min(anchor.x, bubbleEdge);
            m_Connector.style.top = anchor.y - 1f;
            m_Connector.style.width = Mathf.Abs(bubbleEdge - anchor.x);
        }

        private void UpdateSpriteMaskMarker()
        {
            if (m_SpriteMaskMarker == null) return;
            for (int index = 0; index < m_Targets.Count; index++)
            {
                if (!m_Targets[index].AlwaysShowMarker ||
                    !TryFindProjection(index, out DotsRadialProjectedExplanationTarget projected) ||
                    !projected.OnScreen)
                {
                    continue;
                }
                m_SpriteMaskMarker.style.display = DisplayStyle.Flex;
                m_SpriteMaskMarker.style.left = projected.PanelPosition.x - 15f;
                m_SpriteMaskMarker.style.top = projected.PanelPosition.y - 15f;
                return;
            }
            m_SpriteMaskMarker.style.display = DisplayStyle.None;
        }

        private void ApplyRouteClass(string route, DotsRadialExplanationKind kind)
        {
            m_CalloutRoute.EnableInClassList("route-explicit",
                string.Equals(route, "Explicit Forward+", StringComparison.Ordinal));
            m_CalloutRoute.EnableInClassList("route-2d",
                string.Equals(route, "Renderer2D Adapter", StringComparison.Ordinal));
            m_CalloutRoute.EnableInClassList("route-load",
                kind == DotsRadialExplanationKind.LoadGroup);
        }

        private Vector2 ResolveBubbleSize(bool pinned)
        {
            float width = m_Callout.resolvedStyle.width;
            float height = m_Callout.resolvedStyle.height;
            if (!float.IsFinite(width) || width < 100f) width = 350f;
            if (!float.IsFinite(height) || height < 40f) height = pinned ? 265f : 130f;
            return new Vector2(width, height);
        }

        private bool TryFindProjection(
            int targetIndex,
            out DotsRadialProjectedExplanationTarget projected)
        {
            for (int index = 0; index < m_Projected.Count; index++)
            {
                if (m_Projected[index].TargetIndex == targetIndex)
                {
                    projected = m_Projected[index];
                    return true;
                }
            }
            projected = default;
            return false;
        }

        private void SelectNextPinnedCandidate()
        {
            if (m_PinnedTargetIndices.Count <= 1) return;
            m_PinnedCandidateCursor =
                (m_PinnedCandidateCursor + 1) % m_PinnedTargetIndices.Count;
            m_PinnedTargetIndex = m_PinnedTargetIndices[m_PinnedCandidateCursor];
            ShowTarget(m_PinnedTargetIndex, pinned: true);
        }

        private void ClearPinnedTarget()
        {
            m_PinnedTargetIndex = -1;
            m_PinnedCandidateCursor = 0;
            m_PinnedTargetIndices.Clear();
            m_HoverTargetIndex = -1;
            m_HoverStartedAt = Time.unscaledTime;
            HideExplanation();
        }

        private void HideExplanation()
        {
            SetDisplayed(m_Callout, false);
            SetDisplayed(m_TargetMarker, false);
            SetDisplayed(m_Connector, false);
        }

        private int FindTargetIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int index = 0; index < m_Targets.Count; index++)
            {
                if (string.Equals(m_Targets[index].Id, id, StringComparison.Ordinal)) return index;
            }
            return -1;
        }

        private static void SetDisplayed(VisualElement element, bool displayed)
        {
            if (element != null)
            {
                element.style.display = displayed ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
