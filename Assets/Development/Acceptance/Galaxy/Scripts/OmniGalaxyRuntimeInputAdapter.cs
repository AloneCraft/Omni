using System;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Omni.Galaxy
{
    /// <summary>
    /// Galaxy Playerの実入力を、共通の選択・論理カメラ操作へ変換します。
    /// OnGUIや受入専用の時刻シークは使わず、Unity Input Systemのデバイス状態だけを入口にします。
    /// </summary>
    internal sealed class OmniGalaxyRuntimeInputAdapter : MonoBehaviour
    {
        private const int OutlineSegments = 32;
        private const float WheelDistanceMeters = 1.5f;
        private const float FocusDistanceMultiplier = 2.5f;
        private const float MinimumFocusDistanceMeters = 1.5f;
        private const float RightDragYawDegreesPerPixel = 0.35f;
        private const float RightDragPitchDegreesPerPixel = 0.2f;
        private const float RightDragForwardMeters = 0.75f;

        private Camera m_Camera;
        private GalaxyBodyRegistry m_Bodies;
        private Omni.Logical.Transform m_CameraTransform;
        private GalaxyDirector m_Director;
        private MeshRenderer m_SelectedRenderer;
        private string m_SelectedIsland = string.Empty;
        private string m_SelectedBody = string.Empty;
        private string m_SelectedEntityId = string.Empty;
        private LineRenderer m_SelectionOutline;
        private Material m_SelectionOutlineMaterial;
        private bool m_RightDragging;
        private bool m_RightDragUsed;
        private bool m_RightDragUsedW;
        private Vector2 m_LastMousePosition;

        /// <summary>直近に処理した入力イベントの通し番号です。</summary>
        public int InputRevision { get; private set; }

        /// <summary>直近の実入力結果です。受入Runnerはこの値を観測するだけです。</summary>
        public OmniGalaxyRuntimeInputEvidence LatestEvidence { get; private set; }

        /// <summary>現在選択されている天体のRenderer Entity IDです。</summary>
        public string SelectedEntityId
        {
            get { return this.m_SelectedEntityId; }
        }

        /// <summary>
        /// Galaxyの共通入力依存を設定します。設定後はショーのカメラ書き込みを
        /// Runtime入力へ渡します。
        /// </summary>
        public void Configure(
            Camera camera,
            GalaxyBodyRegistry bodies,
            Omni.Logical.Transform cameraTransform,
            GalaxyDirector director)
        {
            this.m_Camera = camera;
            this.m_Bodies = bodies;
            this.m_CameraTransform = cameraTransform;
            this.m_Director = director;
            if (this.m_Director != null)
            {
                this.m_Director.SetRuntimeInputOverride(true);
            }
        }

        /// <summary>
        /// 指定天体の画面中心を求めます。受入側はこの値をクリック位置の要求へ
        /// 反映するだけで、選択状態を直接変更しません。
        /// </summary>
        public bool TryGetBodyScreenPoint(
            string island,
            string bodyKey,
            out Vector2 screenPoint)
        {
            screenPoint = Vector2.zero;
            if (this.m_Camera == null ||
                this.m_Bodies == null ||
                !this.m_Bodies.TryGetBodyRenderer(
                    island,
                    bodyKey,
                    out MeshRenderer renderer) ||
                renderer == null ||
                !renderer.gameObject.activeInHierarchy)
            {
                return false;
            }

            return TryProjectRendererCenter(
                this.m_Camera,
                renderer,
                out screenPoint);
        }

        /// <summary>指定画面座標が、指定天体の外側になる安全な位置かを返します。</summary>
        public bool TryGetMissScreenPoint(
            string island,
            string bodyKey,
            out Vector2 screenPoint)
        {
            screenPoint = new Vector2(
                Mathf.Max(8.0f, Screen.width * 0.04f),
                Mathf.Max(8.0f, Screen.height * 0.04f));
            if (this.m_Camera == null ||
                this.m_Bodies == null ||
                !this.m_Bodies.TryGetBodyRenderer(
                    island,
                    bodyKey,
                    out MeshRenderer renderer) ||
                renderer == null)
            {
                return true;
            }

            if (!TryProjectRendererCenter(
                    this.m_Camera,
                    renderer,
                    out Vector2 center))
            {
                return true;
            }

            // 中心から十分離れた画面端を優先し、端が天体と重なる場合だけ反対側へ逃がします。
            Vector2[] candidates =
            {
                new Vector2(Screen.width * 0.04f, Screen.height * 0.04f),
                new Vector2(Screen.width * 0.96f, Screen.height * 0.04f),
                new Vector2(Screen.width * 0.04f, Screen.height * 0.96f),
                new Vector2(Screen.width * 0.96f, Screen.height * 0.96f),
            };
            float bestDistance = -1.0f;
            for (int index = 0; index < candidates.Length; index++)
            {
                float distance = (candidates[index] - center).sqrMagnitude;
                if (distance > bestDistance)
                {
                    bestDistance = distance;
                    screenPoint = candidates[index];
                }
            }

            return true;
        }

        private void Update()
        {
            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            if (mouse == null || keyboard == null ||
                this.m_Camera == null ||
                this.m_Bodies == null ||
                this.m_CameraTransform == null)
            {
                return;
            }

            Vector2 mousePosition = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame)
            {
                this.ProcessClick(mousePosition);
            }

            Vector2 scroll = mouse.scroll.ReadValue();
            if (Mathf.Abs(scroll.y) > 0.01f)
            {
                this.ProcessWheel(scroll.y);
            }

            if (keyboard.fKey.wasPressedThisFrame)
            {
                this.ProcessFocus();
            }

            this.ProcessRightDrag(mouse, keyboard, mousePosition);
        }

        private void LateUpdate()
        {
            this.UpdateSelectionOutline();
        }

        private void ProcessClick(Vector2 screenPoint)
        {
            bool hit = this.TryPick(
                screenPoint,
                out GalaxyBodyBinding binding,
                out MeshRenderer renderer);
            bool stateChanged = false;
            if (hit)
            {
                string entityId = renderer.GetEntityId().ToString();
                stateChanged = !string.Equals(
                    this.m_SelectedEntityId,
                    entityId,
                    StringComparison.Ordinal);
                this.m_SelectedRenderer = renderer;
                this.m_SelectedIsland = binding.Island ?? string.Empty;
                this.m_SelectedBody = binding.BodyKey ?? string.Empty;
                this.m_SelectedEntityId = entityId;
                this.CreateOrShowSelectionOutline();
            }

            this.PublishEvidence(
                "click",
                hit,
                stateChanged,
                screenPoint);
        }

        private void ProcessWheel(float deltaY)
        {
            float sign = deltaY > 0.0f ? 1.0f : -1.0f;
            bool changed = this.TryTranslateCamera(
                this.m_Camera.transform.forward * (sign * WheelDistanceMeters));
            this.PublishEvidence(
                "wheel",
                false,
                changed,
                this.m_Camera.transform.position);
        }

        private void ProcessFocus()
        {
            bool changed = this.TryFocusSelection();
            this.PublishEvidence(
                "focus",
                !string.IsNullOrEmpty(this.m_SelectedEntityId),
                changed,
                this.m_Camera.transform.position);
        }

        private void ProcessRightDrag(
            Mouse mouse,
            Keyboard keyboard,
            Vector2 mousePosition)
        {
            if (mouse.rightButton.wasPressedThisFrame)
            {
                this.m_RightDragging = true;
                this.m_RightDragUsed = false;
                this.m_RightDragUsedW = false;
                this.m_LastMousePosition = mousePosition;
            }

            if (this.m_RightDragging && mouse.rightButton.isPressed)
            {
                Vector2 delta = mousePosition - this.m_LastMousePosition;
                if (delta.sqrMagnitude > 0.01f)
                {
                    this.m_RightDragUsed |= this.TryRotateCamera(
                        delta.x * RightDragYawDegreesPerPixel,
                        -delta.y * RightDragPitchDegreesPerPixel);
                }

                if (keyboard.wKey.isPressed)
                {
                    this.m_RightDragUsedW = this.TryTranslateCamera(
                        this.m_Camera.transform.forward * RightDragForwardMeters) ||
                        this.m_RightDragUsedW;
                }

                this.m_LastMousePosition = mousePosition;
            }

            if (this.m_RightDragging && mouse.rightButton.wasReleasedThisFrame)
            {
                this.m_RightDragging = false;
                this.PublishEvidence(
                    this.m_RightDragUsedW ? "right-drag-w" : "right-drag",
                    false,
                    this.m_RightDragUsed || this.m_RightDragUsedW,
                    mousePosition);
            }
        }

        private bool TryPick(
            Vector2 screenPoint,
            out GalaxyBodyBinding selectedBinding,
            out MeshRenderer selectedRenderer)
        {
            selectedBinding = default;
            selectedRenderer = null;
            float nearestDepth = float.PositiveInfinity;
            bool found = false;
            for (int index = 0; index < this.m_Bodies.BindingCount; index++)
            {
                if (!this.m_Bodies.TryGetBindingAt(
                        index,
                        out GalaxyBodyBinding binding) ||
                    binding.Body == null ||
                    !binding.Body.gameObject.activeInHierarchy ||
                    !binding.Body.TryGetComponent(
                        out MeshRenderer renderer) ||
                    renderer == null)
                {
                    continue;
                }

                if (!TryProjectRendererCircle(
                        this.m_Camera,
                        renderer,
                        out Vector2 center,
                        out float radius,
                        out float depth) ||
                    depth >= nearestDepth ||
                    (screenPoint - center).sqrMagnitude > radius * radius)
                {
                    continue;
                }

                nearestDepth = depth;
                selectedBinding = binding;
                selectedRenderer = renderer;
                found = true;
            }

            return found;
        }

        private bool TryFocusSelection()
        {
            if (this.m_SelectedRenderer == null ||
                !this.m_SelectedRenderer.gameObject.activeInHierarchy ||
                !this.m_SelectedRenderer.transform.TryGetComponent(
                    out Omni.Logical.Transform targetTransform) ||
                !targetTransform.TryGetWorldTrs(
                    out Omni.Logical.Position3 targetPosition,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _))
            {
                return false;
            }

            Vector3 fromTarget = this.m_Camera.transform.position -
                this.m_SelectedRenderer.bounds.center;
            if (fromTarget.sqrMagnitude < 1.0e-8f)
            {
                fromTarget = -this.m_Camera.transform.forward;
            }

            fromTarget.Normalize();
            float distance = Mathf.Max(
                this.m_SelectedRenderer.bounds.extents.magnitude *
                    FocusDistanceMultiplier,
                MinimumFocusDistanceMeters);
            Vector3 offset = fromTarget * distance;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(offset.x, offset.y, offset.z),
                    out Omni.Logical.Vector3 logicalOffset) ||
                !Omni.Logical.Position3.TryAdd(
                    targetPosition,
                    logicalOffset,
                    out Omni.Logical.Position3 cameraPosition) ||
                !this.m_CameraTransform.TryGetWorldTrs(
                    out Omni.Logical.Position3 _,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 cameraScale) ||
                !Omni.Logical.Quaternion.TryFromFloat4(
                    Quaternion.LookRotation(-fromTarget, Vector3.up).x,
                    Quaternion.LookRotation(-fromTarget, Vector3.up).y,
                    Quaternion.LookRotation(-fromTarget, Vector3.up).z,
                    Quaternion.LookRotation(-fromTarget, Vector3.up).w,
                    out Omni.Logical.Quaternion cameraRotation) ||
                !this.m_CameraTransform.SetWorld(
                    cameraPosition,
                    cameraRotation,
                    cameraScale))
            {
                return false;
            }

            this.m_CameraTransform.SyncUnityTransform();
            return true;
        }

        private bool TryTranslateCamera(Vector3 worldDelta)
        {
            if (!float.IsFinite(worldDelta.x) ||
                !float.IsFinite(worldDelta.y) ||
                !float.IsFinite(worldDelta.z) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(worldDelta.x, worldDelta.y, worldDelta.z),
                    out Omni.Logical.Vector3 logicalDelta) ||
                !this.m_CameraTransform.TranslateWorld(
                    in logicalDelta))
            {
                return false;
            }

            this.m_CameraTransform.SyncUnityTransform();
            return true;
        }

        private bool TryRotateCamera(float yawDegrees, float pitchDegrees)
        {
            if (!this.m_CameraTransform.TryGetWorldTrs(
                    out Omni.Logical.Position3 position,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 scale))
            {
                return false;
            }

            Quaternion rotation = this.m_Camera.transform.rotation;
            rotation = Quaternion.AngleAxis(yawDegrees, Vector3.up) * rotation;
            rotation = rotation * Quaternion.AngleAxis(
                pitchDegrees,
                Vector3.right);
            if (!Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x,
                    rotation.y,
                    rotation.z,
                    rotation.w,
                    out Omni.Logical.Quaternion logicalRotation) ||
                !this.m_CameraTransform.SetWorld(
                    position,
                    logicalRotation,
                    scale))
            {
                return false;
            }

            this.m_CameraTransform.SyncUnityTransform();
            return true;
        }

        private void PublishEvidence(
            string inputKind,
            bool hit,
            bool stateChanged,
            Vector2 screenPoint)
        {
            this.InputRevision++;
            this.LatestEvidence = new OmniGalaxyRuntimeInputEvidence
            {
                revision = this.InputRevision,
                inputKind = inputKind,
                hit = hit,
                stateChanged = stateChanged,
                screenX = screenPoint.x,
                screenY = screenPoint.y,
                selectionId = this.m_SelectedEntityId,
                logicalEye = this.ReadEye(),
                cameraRotation = this.m_Camera.transform.rotation.ToString(),
                cameraDistance = this.ResolveCameraDistance(),
                outlineVisible = this.m_SelectionOutline != null &&
                    this.m_SelectionOutline.enabled,
            };
        }

        private void PublishEvidence(
            string inputKind,
            bool hit,
            bool stateChanged,
            Vector3 position)
        {
            this.PublishEvidence(
                inputKind,
                hit,
                stateChanged,
                this.m_Camera.WorldToScreenPoint(position));
        }

        private string ReadEye()
        {
            if (!this.m_CameraTransform.TryGetWorldTrs(
                    out Omni.Logical.Position3 position,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _))
            {
                return string.Empty;
            }

            return position.ToString();
        }

        private float ResolveCameraDistance()
        {
            if (string.IsNullOrEmpty(this.m_SelectedBody) ||
                !this.m_Bodies.TryGetBodyWorldPosition(
                    this.m_SelectedIsland,
                    this.m_SelectedBody,
                    out Omni.Logical.Position3 target,
                    out GalaxyBodyInfo _ ) ||
                !this.m_CameraTransform.TryGetWorldTrs(
                    out Omni.Logical.Position3 camera,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _ ) ||
                !Omni.Logical.Position3.TryDifference(
                    camera,
                    target,
                    out Omni.Logical.Vector3 difference) ||
                !Omni.Logical.Vector3.TryLength(
                    difference,
                    out Omni.Logical.Scalar distance) ||
                !distance.TryToFloat(out float result) ||
                !float.IsFinite(result))
            {
                return -1.0f;
            }

            return result;
        }

        private void CreateOrShowSelectionOutline()
        {
            if (this.m_SelectedRenderer == null)
            {
                return;
            }

            if (this.m_SelectionOutline == null)
            {
                GameObject outlineObject = new GameObject(
                    "Galaxy Runtime Selection Outline");
                outlineObject.hideFlags = HideFlags.DontSave;
                this.m_SelectionOutline = outlineObject.AddComponent<LineRenderer>();
                this.m_SelectionOutline.useWorldSpace = true;
                this.m_SelectionOutline.loop = true;
                this.m_SelectionOutline.positionCount = OutlineSegments;
                this.m_SelectionOutline.numCornerVertices = 2;
                this.m_SelectionOutline.numCapVertices = 2;
                this.m_SelectionOutlineMaterial = new Material(
                    Shader.Find("Sprites/Default") ??
                    Shader.Find("Unlit/Color"))
                {
                    hideFlags = HideFlags.DontSave,
                    color = new Color(1.0f, 0.82f, 0.1f, 1.0f),
                };
                this.m_SelectionOutline.material =
                    this.m_SelectionOutlineMaterial;
            }

            this.m_SelectionOutline.enabled = true;
        }

        private void UpdateSelectionOutline()
        {
            if (this.m_SelectionOutline == null ||
                this.m_SelectedRenderer == null ||
                this.m_Camera == null ||
                !this.m_SelectedRenderer.gameObject.activeInHierarchy)
            {
                return;
            }

            Bounds bounds = this.m_SelectedRenderer.bounds;
            float radius = Mathf.Max(bounds.extents.magnitude, 0.01f) * 1.08f;
            Vector3 center = bounds.center;
            Vector3 right = this.m_Camera.transform.right;
            Vector3 up = this.m_Camera.transform.up;
            this.m_SelectionOutline.startWidth =
                Mathf.Max(radius * 0.012f, 0.005f);
            this.m_SelectionOutline.endWidth =
                this.m_SelectionOutline.startWidth;
            for (int index = 0; index < OutlineSegments; index++)
            {
                float angle = Mathf.PI * 2.0f * index / OutlineSegments;
                this.m_SelectionOutline.SetPosition(
                    index,
                    center + (right * Mathf.Cos(angle) +
                        up * Mathf.Sin(angle)) * radius);
            }
        }

        private void OnDestroy()
        {
            if (this.m_Director != null)
            {
                this.m_Director.SetRuntimeInputOverride(false);
            }

            if (this.m_SelectionOutline != null)
            {
                Object.Destroy(this.m_SelectionOutline.gameObject);
            }

            if (this.m_SelectionOutlineMaterial != null)
            {
                Object.Destroy(this.m_SelectionOutlineMaterial);
            }
        }

        private static bool TryProjectRendererCenter(
            Camera camera,
            MeshRenderer renderer,
            out Vector2 screenPoint)
        {
            screenPoint = Vector2.zero;
            if (!TryProjectRendererCircle(
                    camera,
                    renderer,
                    out Vector2 center,
                    out float _,
                    out float _))
            {
                return false;
            }

            screenPoint = center;
            return true;
        }

        private static bool TryProjectRendererCircle(
            Camera camera,
            MeshRenderer renderer,
            out Vector2 center,
            out float radius,
            out float depth)
        {
            center = Vector2.zero;
            radius = 0.0f;
            depth = 0.0f;
            if (camera == null || renderer == null)
            {
                return false;
            }

            Bounds bounds = renderer.bounds;
            Vector3 projectedCenter = camera.WorldToScreenPoint(bounds.center);
            Vector3 projectedRadius = camera.WorldToScreenPoint(
                bounds.center + bounds.extents);
            center = new Vector2(projectedCenter.x, projectedCenter.y);
            radius = Mathf.Max(
                Vector2.Distance(
                    center,
                    new Vector2(projectedRadius.x, projectedRadius.y)),
                8.0f);
            depth = projectedCenter.z;
            return projectedCenter.z > camera.nearClipPlane &&
                float.IsFinite(center.x) &&
                float.IsFinite(center.y) &&
                float.IsFinite(radius) &&
                float.IsFinite(depth);
        }
    }

    /// <summary>共通Runtime入力アダプタが発行する実入力の観測証跡です。</summary>
    [Serializable]
    internal sealed class OmniGalaxyRuntimeInputEvidence
    {
        public int revision;
        public string inputKind = string.Empty;
        public bool hit;
        public bool stateChanged;
        public float screenX;
        public float screenY;
        public string selectionId = string.Empty;
        public string logicalEye = string.Empty;
        public string cameraRotation = string.Empty;
        public float cameraDistance;
        public bool outlineVisible;
    }
}
