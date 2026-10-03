using System;
using System.Collections.Generic;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// GPU Pickingの全画面IDマスクから、最前面に見えているホバー対象だけを縁取ります。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniHoverOutlineRenderer
    {
        private const string CompositeShaderName = "Hidden/Omni/HoverOutlineComposite";
        private const float OutlineWidthGuiPoints = 2.0f;
        private static readonly int TargetId = Shader.PropertyToID("_OmniHoverTargetId");
        private static readonly int OutlineColor = Shader.PropertyToID("_OmniHoverColor");
        private static readonly int RadiusPixels = Shader.PropertyToID("_OmniHoverRadiusPixels");
        private static readonly Dictionary<SceneView, Cache> Caches = new();
        private static Material s_CompositeMaterial;
        private static int s_DisplayRevision;

        static OmniHoverOutlineRenderer()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Release;
            EditorApplication.quitting += Release;
            EditorApplication.hierarchyChanged += Invalidate;
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => Invalidate();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => Invalidate();
        }

        internal static void Draw(
            SceneView sceneView,
            OmniViewState state,
            GameObject target,
            Color color)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint ||
                sceneView?.camera == null || state == null || target == null ||
                !TryEnsureMaterial())
            {
                return;
            }

            MaskSignature signature = MaskSignature.Capture(sceneView, state, target);
            if (!Caches.TryGetValue(sceneView, out Cache cache))
            {
                cache = new Cache();
                Caches.Add(sceneView, cache);
            }

            bool logOrthographic = OmniNavigationProjection.IsLogOrthographic(sceneView, state);
            // IDマスクは対象単体だけを描いた輪郭専用です。通常・Radial投影では
            // OmniSelfCenteredRadialGpuPickerが視点・Radial設定・Sceneの変化を完全なキーで判定して
            // 再利用するため、毎回そこへ問い合わせます（変化が無ければ描き直しません）。
            // 正射対数だけは、ここのSignatureで再利用を判定します。
            if (!logOrthographic || cache.Target != target ||
                cache.DisplayRevision != s_DisplayRevision ||
                !cache.Signature.Equals(signature) || cache.Mask == null ||
                !cache.Mask.IsCreated())
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(
                        sceneView.camera);
                bool rendered = logOrthographic
                    ? OmniOrthoLogGpuPicker.TryRenderHoverMask(
                        sceneView,
                        state,
                        target,
                        out RenderTexture mask,
                        out Color targetId)
                    : OmniSelfCenteredRadialGpuPicker.TryRenderHoverMask(
                        sceneView,
                        in context,
                        state.IsRadialSceneViewActive,
                        target,
                        out mask,
                        out targetId);
                if (!rendered)
                {
                    cache.Clear();
                    return;
                }

                cache.Target = target;
                cache.Mask = mask;
                cache.TargetId = targetId;
                cache.Signature = signature;
                cache.DisplayRevision = s_DisplayRevision;
            }

            float pixelsPerPoint = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
            s_CompositeMaterial.SetVector(TargetId, cache.TargetId);
            s_CompositeMaterial.SetColor(OutlineColor, color);
            s_CompositeMaterial.SetFloat(
                RadiusPixels,
                Mathf.Clamp(Mathf.Ceil(OutlineWidthGuiPoints * pixelsPerPoint), 1.0f, 8.0f));

            Rect guiRect = new(
                0.0f,
                0.0f,
                sceneView.camera.pixelWidth / pixelsPerPoint,
                sceneView.camera.pixelHeight / pixelsPerPoint);
            Handles.BeginGUI();
            try
            {
                Graphics.DrawTexture(guiRect, cache.Mask, s_CompositeMaterial);
            }
            finally
            {
                Handles.EndGUI();
            }
        }

        private static bool TryEnsureMaterial()
        {
            if (s_CompositeMaterial != null)
            {
                return true;
            }

            Shader shader = Shader.Find(CompositeShaderName);
            if (shader == null || !shader.isSupported)
            {
                return false;
            }

            s_CompositeMaterial = new Material(shader)
            {
                name = "Omni Hover Outline Composite",
                hideFlags = HideFlags.HideAndDontSave,
            };
            return true;
        }

        internal static void ReleaseSceneView(SceneView sceneView)
        {
            if (sceneView == null)
            {
                return;
            }

            Caches.Remove(sceneView);
            OmniSelfCenteredRadialGpuPicker.ReleaseHoverMask(sceneView.GetEntityId());
            OmniOrthoLogGpuPicker.ReleaseHoverMask(sceneView.GetEntityId());
        }

        private static void Invalidate()
        {
            unchecked
            {
                s_DisplayRevision++;
            }
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream _)
        {
            Invalidate();
        }

        private static void Release()
        {
            Caches.Clear();
            if (s_CompositeMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(s_CompositeMaterial);
                s_CompositeMaterial = null;
            }
        }

        private sealed class Cache
        {
            internal GameObject Target;
            internal RenderTexture Mask;
            internal Color TargetId;
            internal MaskSignature Signature;
            internal int DisplayRevision = -1;

            internal void Clear()
            {
                Target = null;
                Mask = null;
                TargetId = Color.clear;
                Signature = default;
                DisplayRevision = -1;
            }
        }

        private readonly struct MaskSignature : IEquatable<MaskSignature>
        {
            private readonly Vector3 m_CameraPosition;
            private readonly Quaternion m_CameraRotation;
            private readonly Matrix4x4 m_Projection;
            private readonly int m_PixelWidth;
            private readonly int m_PixelHeight;
            private readonly bool m_Radial;
            private readonly Omni.Logical.Position3 m_Pivot;
            private readonly Vector3 m_PhysicalPivot;
            private readonly Omni.Logical.Position3 m_TargetPosition;
            private readonly Omni.Logical.Matrix3x3 m_TargetBasis;
            private readonly bool m_HasTargetPose;

            private MaskSignature(SceneView sceneView, OmniViewState state, GameObject target)
            {
                Camera camera = sceneView.camera;
                m_CameraPosition = camera.transform.position;
                m_CameraRotation = camera.transform.rotation;
                m_Projection = camera.projectionMatrix;
                m_PixelWidth = camera.pixelWidth;
                m_PixelHeight = camera.pixelHeight;
                m_Radial = state.IsRadialSceneViewActive;
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(camera);
                m_Pivot = context.Pivot;
                m_PhysicalPivot = context.PhysicalPivot;
                Omni.Logical.RenderPose pose = default;
                m_HasTargetPose = target != null &&
                    Omni.Logical.RenderPose.TryResolve(
                        target.transform, out pose);
                m_TargetPosition = m_HasTargetPose ? pose.Position : default;
                m_TargetBasis = m_HasTargetPose ? pose.Basis : default;
            }

            internal static MaskSignature Capture(
                SceneView sceneView,
                OmniViewState state,
                GameObject target) => new(sceneView, state, target);

            public bool Equals(MaskSignature other)
            {
                return m_CameraPosition == other.m_CameraPosition &&
                    m_CameraRotation == other.m_CameraRotation &&
                    m_Projection == other.m_Projection &&
                    m_PixelWidth == other.m_PixelWidth &&
                    m_PixelHeight == other.m_PixelHeight &&
                    m_Radial == other.m_Radial &&
                    m_Pivot.Equals(other.m_Pivot) &&
                    m_PhysicalPivot == other.m_PhysicalPivot &&
                    m_HasTargetPose == other.m_HasTargetPose &&
                    m_TargetPosition.Equals(other.m_TargetPosition) &&
                    m_TargetBasis.Equals(other.m_TargetBasis);
            }
        }
    }
}
