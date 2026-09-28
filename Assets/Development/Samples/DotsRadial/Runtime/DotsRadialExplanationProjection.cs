using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Development.DotsRadial
{
    /// <summary>1 frame内で画面へ投影した説明対象です。</summary>
    public readonly struct DotsRadialProjectedExplanationTarget
    {
        public DotsRadialProjectedExplanationTarget(
            int targetIndex,
            string stableId,
            Vector2 panelPosition,
            float hitRadius,
            float depth,
            int priority,
            bool onScreen)
        {
            TargetIndex = targetIndex;
            StableId = stableId;
            PanelPosition = panelPosition;
            HitRadius = hitRadius;
            Depth = depth;
            Priority = priority;
            OnScreen = onScreen;
        }

        public int TargetIndex { get; }
        public string StableId { get; }
        public Vector2 PanelPosition { get; }
        public float HitRadius { get; }
        public float Depth { get; }
        public int Priority { get; }
        public bool OnScreen { get; }
    }

    /// <summary>Radial Logical位置の画面投影と決定的な候補選択です。</summary>
    public static class DotsRadialExplanationProjection
    {
        public static bool TryProject(
            in DotsRadialExplanationTarget target,
            int targetIndex,
            Camera camera,
            VisualElement panelRoot,
            out DotsRadialProjectedExplanationTarget projected)
        {
            projected = default;
            if (camera == null || panelRoot?.panel == null ||
                !Omni.Logical.RenderPose.TryResolve(
                    camera.transform, out Omni.Logical.RenderPose cameraPose) ||
                !Omni.Logical.Position3.TryDifference(
                    target.Position, cameraPose.Position, out Omni.Logical.Vector3 relative))
            {
                return false;
            }

            Omni.RadialSettings settings = Omni.RadialSettings.Default;
            if (camera.TryGetComponent(out Omni.RadialCamera radial))
            {
                settings = new Omni.RadialSettings(
                    radial.mode,
                    radial.EffectiveRadialScale,
                    radial.linearRadius,
                    radial.EffectiveLog2ViewScale,
                    radial.EffectiveFarClip);
            }

            if (!settings.TryMap(in relative, out float3 mapped) ||
                !math.all(math.isfinite(mapped)))
            {
                return false;
            }

            Vector3 cameraLocal = Quaternion.Inverse(camera.transform.rotation) *
                                  new Vector3(mapped.x, mapped.y, mapped.z);
            if (!(cameraLocal.z > 1.0e-4f) || !IsFinite(cameraLocal))
            {
                return false;
            }

            Rect pixelRect = camera.pixelRect;
            Vector2 viewport;
            float pixelsPerWorldUnit;
            if (camera.orthographic)
            {
                float height = Mathf.Max(0.001f, camera.orthographicSize * 2f);
                float width = height * Mathf.Max(0.001f, camera.aspect);
                viewport = new Vector2(
                    0.5f + cameraLocal.x / width,
                    0.5f + cameraLocal.y / height);
                pixelsPerWorldUnit = pixelRect.height / height;
            }
            else
            {
                float tangent = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float vertical = Mathf.Max(1.0e-5f, cameraLocal.z * tangent);
                float horizontal = vertical * Mathf.Max(0.001f, camera.aspect);
                viewport = new Vector2(
                    0.5f + cameraLocal.x / (horizontal * 2f),
                    0.5f + cameraLocal.y / (vertical * 2f));
                pixelsPerWorldUnit = pixelRect.height / (vertical * 2f);
            }

            Vector2 screen = new(
                pixelRect.x + viewport.x * pixelRect.width,
                Screen.height - (pixelRect.y + viewport.y * pixelRect.height));
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(panelRoot.panel, screen);
            if (!IsFinite(panel))
            {
                return false;
            }

            float logicalRadius = Mathf.Max(
                0.25f,
                Mathf.Max(
                    Mathf.Abs(target.LogicalSize.x),
                    Mathf.Max(Mathf.Abs(target.LogicalSize.y), Mathf.Abs(target.LogicalSize.z))) * 0.55f);
            float radialScale = EstimateMappedScale(in relative, mapped);
            float radius = Mathf.Max(24f, logicalRadius * radialScale * pixelsPerWorldUnit);
            radius = Mathf.Min(
                target.Kind == DotsRadialExplanationKind.LoadGroup ? 280f : 180f,
                radius);

            Vector2 rootSize = panelRoot.contentRect.size;
            bool onScreen = viewport.x >= 0f && viewport.x <= 1f &&
                            viewport.y >= 0f && viewport.y <= 1f &&
                            panel.x >= 0f && panel.x <= rootSize.x &&
                            panel.y >= 0f && panel.y <= rootSize.y;
            projected = new DotsRadialProjectedExplanationTarget(
                targetIndex,
                target.Id,
                panel,
                radius,
                cameraLocal.z,
                target.Priority,
                onScreen);
            return true;
        }

        /// <summary>カーソル下の候補を優先度、距離、深度、安定IDの順に並べます。</summary>
        public static void CollectHits(
            IReadOnlyList<DotsRadialProjectedExplanationTarget> projected,
            Vector2 pointer,
            List<int> destination)
        {
            destination.Clear();
            if (projected == null)
            {
                return;
            }

            for (int index = 0; index < projected.Count; index++)
            {
                DotsRadialProjectedExplanationTarget candidate = projected[index];
                if (!candidate.OnScreen ||
                    (candidate.PanelPosition - pointer).sqrMagnitude >
                    candidate.HitRadius * candidate.HitRadius)
                {
                    continue;
                }

                int insertion = destination.Count;
                while (insertion > 0 && IsBefore(
                           candidate,
                           projected[destination[insertion - 1]],
                           pointer))
                {
                    insertion--;
                }
                destination.Insert(insertion, index);
            }
        }

        public static Vector2 ClampBubble(
            Vector2 desired,
            Vector2 bubbleSize,
            Vector2 panelSize,
            Rect reserved,
            float margin = 10f)
        {
            float maximumX = Mathf.Max(margin, panelSize.x - bubbleSize.x - margin);
            float maximumY = Mathf.Max(margin, panelSize.y - bubbleSize.y - margin);
            Vector2 clamped = new(
                Mathf.Clamp(desired.x, margin, maximumX),
                Mathf.Clamp(desired.y, margin, maximumY));
            Rect bubble = new(clamped, bubbleSize);
            if (reserved.width > 0f && reserved.height > 0f && bubble.Overlaps(reserved))
            {
                float right = reserved.xMax + margin;
                float left = reserved.xMin - bubbleSize.x - margin;
                clamped.x = right + bubbleSize.x <= panelSize.x - margin
                    ? right
                    : Mathf.Clamp(left, margin, maximumX);
            }
            return clamped;
        }

        private static bool IsBefore(
            in DotsRadialProjectedExplanationTarget left,
            in DotsRadialProjectedExplanationTarget right,
            Vector2 pointer)
        {
            int priority = left.Priority.CompareTo(right.Priority);
            if (priority != 0) return priority < 0;
            int distance = (left.PanelPosition - pointer).sqrMagnitude.CompareTo(
                (right.PanelPosition - pointer).sqrMagnitude);
            if (distance != 0) return distance < 0;
            int depth = left.Depth.CompareTo(right.Depth);
            if (depth != 0) return depth < 0;
            return string.CompareOrdinal(left.StableId, right.StableId) < 0;
        }

        private static float EstimateMappedScale(
            in Omni.Logical.Vector3 relative,
            in float3 mapped)
        {
            if (!relative.TryToFloat3(out float3 finiteRelative))
            {
                return 1f;
            }
            float sourceDistance = math.length(finiteRelative);
            float mappedDistance = math.length(mapped);
            if (!(sourceDistance > 1.0e-5f) || !float.IsFinite(mappedDistance))
            {
                return 1f;
            }
            return Mathf.Max(0.01f, mappedDistance / sourceDistance);
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
