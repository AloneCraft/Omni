using System.Collections.Generic;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// Case/Preset/Scale を共通 Fixture と RadialCamera へ適用する実行 Adapter です。
    /// Logical の寸法と位置は Scalar のまま保持し、Unity Transform は表示境界としてのみ同期します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionFixtureDriver : MonoBehaviour
    {
        private const string FixturePrefix = "Fixture__";

        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private Camera captureCamera;
        [SerializeField] private GameObject fixtureRoot;

        private Omni.Logical.Transform m_LogicalTransform;
        private Omni.Logical.Transform m_CameraLogicalTransform;
        private string m_AppliedCaseId = string.Empty;
        private uint m_AppliedStep = uint.MaxValue;
        private float m_CurrentTrajectoryCoefficient;

        public string ActiveFixtureId { get; private set; } = string.Empty;
        public Omni.Logical.Vector3 CurrentLogicalPosition { get; private set; } =
            Omni.Logical.Vector3.Zero;
        public Omni.Logical.Vector3 PreviousLogicalPosition { get; private set; } =
            Omni.Logical.Vector3.Zero;
        public GameObject FixtureRoot => fixtureRoot;
        public Camera CaptureCamera => captureCamera;

        private bool m_ExternalCameraControl;

        /// <summary>Hubの手動近傍観察中だけ、自動Case適用によるCamera上書きを止めます。</summary>
        public void SetExternalCameraControl(bool enabled)
        {
            m_ExternalCameraControl = enabled;
            if (!enabled)
            {
                m_AppliedStep = uint.MaxValue;
            }
        }

        /// <summary>
        /// 検証Fixtureの既知点を、Dで正規化したLogicalカメラ相対座標から投影します。
        /// Unity Transform／WorldToScreenPointを正解値として参照しません。
        /// </summary>
        public bool TryGetExpectedScreenWitness(
            int width,
            int height,
            out Vector2 expected)
        {
            expected = default;
            if (captureCamera == null || width <= 0 || height <= 0 ||
                captureCamera.orthographic)
            {
                return false;
            }

            float localX = string.Equals(
                ActiveFixtureId,
                "ReferenceDiameter",
                System.StringComparison.Ordinal) ? -1.5f : 0f;
            return TryProjectNormalizedWitness(width, height, localX, out expected);
        }

        /// <summary>
        /// DEP-001の中央rayと2平面をLogical演算で交差させ、最前面target IDを返します。
        /// </summary>
        public bool TryGetExpectedDepthOrderingWitness(
            int width,
            int height,
            out Vector2 expected,
            out bool expectedRed)
        {
            expected = default;
            expectedRed = false;
            if (!string.Equals(ActiveFixtureId, "DepthCrossing",
                    System.StringComparison.Ordinal) ||
                !TryProjectNormalizedWitness(width, height, 0f, out expected) ||
                !TryLogicalPosition(0f, 1f, -8f, out Omni.Logical.Position3 origin) ||
                !TryLogicalVector(m_CurrentTrajectoryCoefficient, -1f, 16f,
                    out Omni.Logical.Vector3 direction) ||
                !TryLogicalPosition(m_CurrentTrajectoryCoefficient - 0.2f, 0f, 8f,
                    out Omni.Logical.Position3 frontPoint) ||
                !TryLogicalPosition(m_CurrentTrajectoryCoefficient + 0.2f, 0f, 8.1f,
                    out Omni.Logical.Position3 backPoint))
            {
                return false;
            }

            float angle = 18f * Mathf.Deg2Rad;
            if (!TryLogicalVector(Mathf.Sin(angle), 0f, Mathf.Cos(angle),
                    out Omni.Logical.Vector3 frontNormal) ||
                !TryLogicalVector(-Mathf.Sin(angle), 0f, Mathf.Cos(angle),
                    out Omni.Logical.Vector3 backNormal))
            {
                return false;
            }
            RenderingRegressionIntersection front =
                RenderingRegressionExpectedGeometry.EvaluatePlane(
                    origin, direction, frontPoint, frontNormal);
            RenderingRegressionIntersection back =
                RenderingRegressionExpectedGeometry.EvaluatePlane(
                    origin, direction, backPoint, backNormal);
            if (!front.IsHit || !back.IsHit) return false;
            expectedRed = front.Distance < back.Distance;
            return true;
        }

        private bool TryProjectNormalizedWitness(
            int width,
            int height,
            float localX,
            out Vector2 expected)
        {
            expected = default;
            if (captureCamera == null || width <= 0 || height <= 0 ||
                captureCamera.orthographic)
            {
                return false;
            }
            const float relativeY = -1f;
            const float relativeZ = 16f;
            float focalPixels = height * 0.5f /
                Mathf.Tan(captureCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            expected = new Vector2(
                width * 0.5f +
                    (m_CurrentTrajectoryCoefficient + localX) / relativeZ * focalPixels,
                height * 0.5f + relativeY / relativeZ * focalPixels);
            return float.IsFinite(expected.x) && float.IsFinite(expected.y);
        }

        private static bool TryLogicalPosition(
            float x,
            float y,
            float z,
            out Omni.Logical.Position3 position)
        {
            position = Omni.Logical.Position3.Zero;
            if (!TryLogicalVector(x, y, z, out Omni.Logical.Vector3 value)) return false;
            position = new Omni.Logical.Position3(value);
            return true;
        }

        private static bool TryLogicalVector(
            float x,
            float y,
            float z,
            out Omni.Logical.Vector3 vector)
        {
            vector = Omni.Logical.Vector3.Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(x, out Omni.Logical.Scalar sx) ||
                !Omni.Logical.Scalar.TryFromFloat(y, out Omni.Logical.Scalar sy) ||
                !Omni.Logical.Scalar.TryFromFloat(z, out Omni.Logical.Scalar sz))
            {
                return false;
            }
            vector = new Omni.Logical.Vector3(sx, sy, sz);
            return true;
        }

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            Camera camera,
            GameObject root)
        {
            controller = runtimeController;
            captureCamera = camera;
            fixtureRoot = root;
            m_LogicalTransform = null;
            m_CameraLogicalTransform = null;
            m_AppliedCaseId = string.Empty;
            m_AppliedStep = uint.MaxValue;
            ApplyCurrent();
        }

        private void LateUpdate() => ApplyCurrent();

        public bool ApplyCurrent()
        {
            if (m_ExternalCameraControl)
            {
                return true;
            }

            if (controller == null || fixtureRoot == null ||
                !controller.TryGetExecutionContext(out RenderingRegressionExecutionContext context))
            {
                return false;
            }

            bool caseChanged = m_AppliedCaseId != context.CaseId;
            bool stepChanged = m_AppliedStep != controller.Clock.StepIndex;
            if (!caseChanged && !stepChanged)
            {
                return true;
            }

            ApplyCamera(context, caseChanged);
            ApplyFixtureSelection(context.FixtureId);
            ApplyLogicalPose(context, caseChanged);
            m_AppliedCaseId = context.CaseId;
            m_AppliedStep = controller.Clock.StepIndex;
            return true;
        }

        private void ApplyCamera(in RenderingRegressionExecutionContext context, bool resetRotation)
        {
            if (captureCamera == null)
            {
                captureCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            }
            if (captureCamera == null)
            {
                return;
            }

            RadialCamera radial = RadialCamera.GetOrAdd(captureCamera);
            radial.nearClip = context.LogicalNear;
            radial.farClip = context.LogicalFar;

            if (m_CameraLogicalTransform == null)
            {
                m_CameraLogicalTransform =
                    captureCamera.GetComponent<Omni.Logical.Transform>();
                if (m_CameraLogicalTransform == null)
                {
                    m_CameraLogicalTransform = EnsureLogicalChain(captureCamera.transform);
                }
            }

            if (TryMultiply(context.Diameter, 8f, out Omni.Logical.Scalar cameraDistance) &&
                Omni.Logical.Scalar.TryNegate(
                    cameraDistance, out Omni.Logical.Scalar cameraZ))
            {
                m_CameraLogicalTransform.LocalPosition = new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero,
                    context.Diameter,
                    cameraZ);
                m_CameraLogicalTransform.LocalScale = new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.One,
                    Omni.Logical.Scalar.One,
                    Omni.Logical.Scalar.One);
                // 撮影と期待位置の計算は無回転のカメラを前提にするので、Case を切り替えたときは、
                // 自由飛行で付いた回転も戻す（再生中のコマごとには戻さず、見回しは続けられる）。
                if (resetRotation)
                {
                    m_CameraLogicalTransform.LocalRotation = Omni.Logical.Quaternion.Identity;
                }
                m_CameraLogicalTransform.SyncUnityTransform();
                if (resetRotation && captureCamera.TryGetComponent(out OmniVerificationFlyCamera fly))
                {
                    fly.SyncFromCurrentRotation();
                }
            }
        }

        private void ApplyFixtureSelection(string fixtureId)
        {
            ActiveFixtureId = fixtureId ?? string.Empty;
            bool foundNamedGroups = false;
            for (int index = 0; index < fixtureRoot.transform.childCount; index++)
            {
                Transform child = fixtureRoot.transform.GetChild(index);
                if (!child.name.StartsWith(FixturePrefix, System.StringComparison.Ordinal))
                {
                    continue;
                }

                foundNamedGroups = true;
                child.gameObject.SetActive(string.Equals(
                    child.name.Substring(FixturePrefix.Length),
                    ActiveFixtureId,
                    System.StringComparison.Ordinal));
            }

            // 旧Prefabを開いた場合も空画面にせず、再生成が必要な状態を観測可能にします。
            if (!foundNamedGroups)
            {
                ActiveFixtureId = string.Empty;
            }
        }

        private void ApplyLogicalPose(
            in RenderingRegressionExecutionContext context,
            bool resetHistory)
        {
            if (m_LogicalTransform == null)
            {
                m_LogicalTransform = fixtureRoot.GetComponent<Omni.Logical.Transform>();
                if (m_LogicalTransform == null)
                {
                    m_LogicalTransform = EnsureLogicalChain(fixtureRoot.transform);
                }
            }

            Omni.Logical.Scalar coefficient = GetTrajectoryCoefficient(
                context.TrajectoryId, controller.Clock.TimeSeconds);
            m_CurrentTrajectoryCoefficient = coefficient.TryToFloat(out float coefficientFloat)
                ? coefficientFloat
                : 0f;
            if (!Omni.Logical.Scalar.TryMultiply(
                    context.Diameter, coefficient, out Omni.Logical.Scalar offsetX) ||
                !TryMultiply(context.Diameter, 8f, out Omni.Logical.Scalar centerZ))
            {
                return;
            }

            Omni.Logical.Vector3 next = new(
                offsetX, Omni.Logical.Scalar.Zero, centerZ);
            PreviousLogicalPosition = resetHistory ? next : CurrentLogicalPosition;
            CurrentLogicalPosition = next;
            m_LogicalTransform.LocalPosition = next;
            m_LogicalTransform.LocalScale = new Omni.Logical.Vector3(
                context.Diameter, context.Diameter, context.Diameter);
            m_LogicalTransform.SyncUnityTransform();
        }

        private static Omni.Logical.Transform EnsureLogicalChain(Transform target)
        {
            var chain = new List<Transform>();
            for (Transform current = target; current != null; current = current.parent)
            {
                chain.Add(current);
            }
            for (int index = chain.Count - 1; index >= 0; index--)
            {
                if (chain[index].GetComponent<Omni.Logical.Transform>() == null)
                {
                    chain[index].gameObject.AddComponent<Omni.Logical.Transform>();
                }
            }
            return target.GetComponent<Omni.Logical.Transform>();
        }

        private static Omni.Logical.Scalar GetTrajectoryCoefficient(
            string trajectoryId,
            double timeSeconds)
        {
            float value = trajectoryId switch
            {
                "Static" or "ScaleSequence" => 0f,
                "TranslateStop" or "MoveStopMove" =>
                    timeSeconds < 0.25d ? (float)(timeSeconds * 0.5d) :
                    timeSeconds < 0.5d ? 0.125f : (float)((timeSeconds - 0.25d) * 0.5d),
                "BoundaryCrossing" or "NearCrossing" =>
                    Mathf.Sin((float)(timeSeconds * Mathf.PI * 2d)) * 0.5f,
                _ => Mathf.Sin((float)(timeSeconds * Mathf.PI * 2d)) * 0.25f,
            };
            return Omni.Logical.Scalar.TryFromFloat(value, out Omni.Logical.Scalar result)
                ? result
                : Omni.Logical.Scalar.Zero;
        }

        private static bool TryMultiply(
            in Omni.Logical.Scalar value,
            float multiplier,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TryFromFloat(multiplier, out Omni.Logical.Scalar factor) &&
                Omni.Logical.Scalar.TryMultiply(value, factor, out result);
        }
    }
}
