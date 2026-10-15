using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Verification
{
    /// <summary>
    /// Hubの既存Fixtureを「通常/巨大」×「近傍/超遠方」の4条件へ複製し、
    /// Logical座標を失わず各条件の近傍へ主Cameraを移動する目視検証用Controllerです。
    /// Scene assetは変更せず、Play Mode中だけ一時Objectを生成します。
    /// 条件を選んだときだけ動き、回帰の撮影（Suite／Capture）の前には元のCameraとFixtureへ戻します。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    public sealed class HubScaleDistanceInspectionController : MonoBehaviour
    {
        private const string FixturePrefix = "Fixture__";
        private const string UltraFarMeters = "9460730472580800";
        private const string HugeDiameterMeters = "12742000";

        public readonly struct PatternSpec
        {
            internal PatternSpec(
                string id,
                string displayName,
                bool huge,
                bool ultraFar,
                in Omni.Logical.Scalar diameter,
                in Omni.Logical.Vector3 targetPosition,
                in Omni.Logical.Vector3 cameraPosition)
            {
                Id = id;
                DisplayName = displayName;
                Huge = huge;
                UltraFar = ultraFar;
                Diameter = diameter;
                TargetPosition = targetPosition;
                CameraPosition = cameraPosition;
            }

            public string Id { get; }
            public string DisplayName { get; }
            public bool Huge { get; }
            public bool UltraFar { get; }
            public Omni.Logical.Scalar Diameter { get; }
            public Omni.Logical.Vector3 TargetPosition { get; }
            public Omni.Logical.Vector3 CameraPosition { get; }
        }

        private sealed class PatternInstance
        {
            internal PatternSpec Spec;
            internal GameObject Root;
            internal Omni.Logical.Transform LogicalTransform;
        }

        [SerializeField] private RenderingRegressionFixtureDriver fixtureDriver;
        [SerializeField] private Camera inspectionCamera;

        private readonly List<PatternInstance> m_Instances = new();
        private GameObject m_RuntimeRoot;
        private Omni.Logical.Transform m_CameraLogicalTransform;
        private OmniVerificationFlyCamera m_FlyCamera;
        private PatternSpec[] m_Specs;
        private int m_SelectedIndex = -1;
        private string m_LastFixtureId = string.Empty;
        private bool m_SourceFixtureWasActive;
        private bool m_SourceFixtureVisibilityCaptured;
        private bool m_Inspecting;
        private Omni.Logical.Quaternion m_SavedCameraRotation = Omni.Logical.Quaternion.Identity;

        public int PatternCount => m_Specs?.Length ?? 0;
        public bool IsInspecting => m_Inspecting;
        public int RuntimeInstanceCount => m_Instances.Count;
        public int SelectedPatternIndex => m_SelectedIndex;
        public Camera InspectionCamera => inspectionCamera;
        public string SelectedPatternId => m_SelectedIndex >= 0 &&
            m_Specs != null && m_SelectedIndex < m_Specs.Length
                ? m_Specs[m_SelectedIndex].Id
                : string.Empty;

        public bool TryGetSelectedPattern(out PatternSpec spec)
        {
            if (m_SelectedIndex >= 0 && m_Specs != null &&
                m_SelectedIndex < m_Specs.Length)
            {
                spec = m_Specs[m_SelectedIndex];
                return true;
            }

            spec = default;
            return false;
        }

        public Renderer SelectedTargetRenderer
        {
            get
            {
                if (m_SelectedIndex < 0 || m_SelectedIndex >= m_Instances.Count)
                    return null;

                Renderer[] renderers =
                    m_Instances[m_SelectedIndex].Root.GetComponentsInChildren<Renderer>(true);
                foreach (Renderer renderer in renderers)
                {
                    if (renderer != null && renderer.enabled &&
                        renderer.gameObject.activeInHierarchy)
                    {
                        return renderer;
                    }
                }

                return null;
            }
        }

        public static HubScaleDistanceInspectionController GetOrAdd(GameObject owner)
        {
            if (owner == null) return null;
            return owner.TryGetComponent(out HubScaleDistanceInspectionController existing)
                ? existing
                : owner.AddComponent<HubScaleDistanceInspectionController>();
        }

        /// <summary>テストとHub起動処理が共有する4条件の正本です。</summary>
        public static PatternSpec[] CreatePatternSpecs()
        {
            Omni.Logical.Scalar normal = ParseRequired("1");
            Omni.Logical.Scalar huge = ParseRequired(HugeDiameterMeters);
            Omni.Logical.Scalar ultra = ParseRequired(UltraFarMeters);
            return new[]
            {
                CreatePattern("normal-near", "1: Normal / Near", false, false,
                    normal, Omni.Logical.Scalar.Zero),
                CreatePattern("huge-near", "2: Huge / Near", true, false,
                    huge, Omni.Logical.Scalar.Zero),
                CreatePattern("normal-ultra", "3: Normal / Ultra-far", false, true,
                    normal, ultra),
                CreatePattern("huge-ultra", "4: Huge / Ultra-far", true, true,
                    huge, ultra),
            };
        }

        public void Configure(
            RenderingRegressionFixtureDriver driver,
            Camera camera)
        {
            fixtureDriver = driver;
            inspectionCamera = camera;
        }

        private void Start()
        {
            TryInitialize();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            if (m_Specs == null)
            {
                TryInitialize();
                if (m_Specs == null) return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame) SelectPattern(0);
                if (keyboard.digit2Key.wasPressedThisFrame) SelectPattern(1);
                if (keyboard.digit3Key.wasPressedThisFrame) SelectPattern(2);
                if (keyboard.digit4Key.wasPressedThisFrame) SelectPattern(3);
                if (keyboard.digit0Key.wasPressedThisFrame) ReleaseInspection();
            }

            if (!m_Inspecting) return;
            string fixtureId = fixtureDriver != null
                ? fixtureDriver.ActiveFixtureId
                : string.Empty;
            if (!string.Equals(fixtureId, m_LastFixtureId, StringComparison.Ordinal))
            {
                SynchronizeFixtureSelection(fixtureId);
            }
        }

        private void OnDestroy()
        {
            ReleaseInspection();
        }

        /// <summary>
        /// 目視検証を止め、複製を隠して元のFixture・Cameraの向き・回帰のCamera配置へ戻します。
        /// 回帰の撮影は目視検証の配置を撮ってはいけないため、Suite／Captureの前に呼ばれます。
        /// </summary>
        public void ReleaseInspection()
        {
            if (!m_Inspecting) return;
            m_Inspecting = false;
            m_SelectedIndex = -1;
            if (m_RuntimeRoot != null)
                m_RuntimeRoot.SetActive(false);
            if (m_SourceFixtureVisibilityCaptured && fixtureDriver != null &&
                fixtureDriver.FixtureRoot != null)
            {
                fixtureDriver.FixtureRoot.SetActive(m_SourceFixtureWasActive);
            }
            m_SourceFixtureVisibilityCaptured = false;
            if (m_CameraLogicalTransform != null)
            {
                m_CameraLogicalTransform.LocalRotation = m_SavedCameraRotation;
                m_CameraLogicalTransform.SyncUnityTransform();
            }
            if (fixtureDriver != null)
            {
                // 回帰のCamera配置（位置・Radial設定）は Fixture driver が現在のCaseから付け直す。
                fixtureDriver.SetExternalCameraControl(false);
                fixtureDriver.ApplyCurrent();
            }
        }

        /// <summary>読み込まれている全ての目視検証を止めます。</summary>
        public static void ReleaseAll()
        {
            foreach (HubScaleDistanceInspectionController controller in
                     FindObjectsByType<HubScaleDistanceInspectionController>(
                         FindObjectsSortMode.None))
            {
                controller.ReleaseInspection();
            }
        }

        private void OnGUI()
        {
            if (!Application.isPlaying || m_Specs == null || m_Specs.Length != 4)
                return;

            // 左端は共通操作パネルが使うため、右上の照明の読込口（高さ205）の下へ重ねずに置く。Hキーで隠れる。
            if (!OmniVerificationUiVisibility.BeginRightImguiArea(
                    390f, 270f, OmniVerificationUiVisibility.Margin + 205f + 8f, out Rect area))
                return;
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label("Scale / distance inspection (runtime only)");
            GUILayout.Label("1-4: teleport, 0: back, RMB+WASDQE: move, Shift: fast");
            for (int index = 0; index < m_Specs.Length; index++)
            {
                string prefix = index == m_SelectedIndex ? "> " : "  ";
                if (GUILayout.Button(prefix + m_Specs[index].DisplayName))
                    SelectPattern(index);
            }
            string backPrefix = m_Inspecting ? "  " : "> ";
            if (GUILayout.Button(backPrefix + "0: Regression view"))
                ReleaseInspection();
            GUILayout.Label("Selected: " +
                (string.IsNullOrEmpty(SelectedPatternId) ? "regression view" : SelectedPatternId));
            GUILayout.EndArea();
            OmniVerificationUiVisibility.EndImgui();
        }

        public bool SelectPattern(int index)
        {
            if (m_Specs == null) TryInitialize();
            if (m_Specs == null || index < 0 || index >= m_Specs.Length ||
                inspectionCamera == null)
            {
                return false;
            }

            if (m_CameraLogicalTransform == null)
            {
                m_CameraLogicalTransform =
                    inspectionCamera.GetComponent<Omni.Logical.Transform>();
            }
            if (m_CameraLogicalTransform == null) return false;
            if (!m_Inspecting) EnterInspection();

            PatternSpec spec = m_Specs[index];
            for (int instanceIndex = 0;
                 instanceIndex < m_Instances.Count;
                 instanceIndex++)
            {
                PatternInstance instance = m_Instances[instanceIndex];
                if (instance.Root != null)
                    instance.Root.SetActive(instanceIndex == index);
            }

            fixtureDriver?.SetExternalCameraControl(true);
            m_CameraLogicalTransform.LocalPosition = spec.CameraPosition;
            m_CameraLogicalTransform.LocalRotation = Omni.Logical.Quaternion.Identity;
            m_CameraLogicalTransform.LocalScale = new Omni.Logical.Vector3(
                Omni.Logical.Scalar.One,
                Omni.Logical.Scalar.One,
                Omni.Logical.Scalar.One);
            m_CameraLogicalTransform.SyncUnityTransform();

            if (inspectionCamera.TryGetComponent(out RadialCamera radial))
            {
                radial.nearClip = ParseRequired("0.000000001");
                radial.farClip = ParseRequired("879847933949034400000000000");
                radial.SetIdentityViewScale();
            }

            if (m_FlyCamera == null)
                m_FlyCamera = OmniVerificationFlyCamera.GetOrAdd(inspectionCamera);
            float speed = spec.Diameter.TryToFloat(out float diameter)
                ? Mathf.Max(10f, diameter * 0.5f)
                : 10f;
            m_FlyCamera.ConfigureMovementSpeed(speed);
            m_SelectedIndex = index;
            return true;
        }

        /// <summary>Editor automationからPlay Modeの構成と移動結果を確認します。</summary>
        public string DescribeState()
        {
            bool cameraAtSelectedStart = m_SelectedIndex >= 0 &&
                m_Specs != null && m_SelectedIndex < m_Specs.Length &&
                m_CameraLogicalTransform != null &&
                m_CameraLogicalTransform.LocalPosition ==
                m_Specs[m_SelectedIndex].CameraPosition;
            int activeInstances = 0;
            foreach (PatternInstance instance in m_Instances)
            {
                if (instance.Root != null && instance.Root.activeInHierarchy)
                    activeInstances++;
            }
            Renderer selectedRenderer = SelectedTargetRenderer;
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "hub-inspection-state: playing={0}, patterns={1}, instances={2}, " +
                "activeInstances={3}, selectedIndex={4}, selectedId={5}, camera={6}, " +
                "cameraLogical={7}, cameraAtSelectedStart={8}, fly={9}, " +
                "activeFixture={10}, renderer={11}",
                Application.isPlaying,
                PatternCount,
                RuntimeInstanceCount,
                activeInstances,
                m_SelectedIndex,
                string.IsNullOrEmpty(SelectedPatternId) ? "none" : SelectedPatternId,
                inspectionCamera != null,
                m_CameraLogicalTransform != null,
                cameraAtSelectedStart,
                m_FlyCamera != null && m_FlyCamera.isActiveAndEnabled,
                fixtureDriver != null ? fixtureDriver.ActiveFixtureId : "none",
                selectedRenderer != null ? selectedRenderer.name : "none");
        }

        private bool ResolveDependencies()
        {
            if (fixtureDriver == null)
                fixtureDriver = FindAnyObjectByType<RenderingRegressionFixtureDriver>();
            if (inspectionCamera == null)
            {
                inspectionCamera = fixtureDriver != null
                    ? fixtureDriver.CaptureCamera
                    : Camera.main;
            }
            return fixtureDriver != null && fixtureDriver.FixtureRoot != null &&
                inspectionCamera != null;
        }

        private void TryInitialize()
        {
            // 条件の一覧だけを用意し、複製とCameraの移動は条件を選んだときに行う。
            if (!Application.isPlaying || m_Specs != null || !ResolveDependencies())
            {
                return;
            }

            m_Specs = CreatePatternSpecs();
        }

        private void EnterInspection()
        {
            BuildRuntimePatterns();
            m_RuntimeRoot.SetActive(true);
            SynchronizeFixtureSelection(fixtureDriver.ActiveFixtureId);
            m_SourceFixtureWasActive = fixtureDriver.FixtureRoot.activeSelf;
            m_SourceFixtureVisibilityCaptured = true;
            fixtureDriver.FixtureRoot.SetActive(false);
            m_SavedCameraRotation = m_CameraLogicalTransform.LocalRotation;
            m_Inspecting = true;
        }

        private void BuildRuntimePatterns()
        {
            if (m_RuntimeRoot != null) return;
            if (m_Specs == null) m_Specs = CreatePatternSpecs();
            m_RuntimeRoot = new GameObject("Hub Scale-Distance Inspection (runtime)");
            m_RuntimeRoot.transform.SetParent(transform, false);
            m_RuntimeRoot.AddComponent<Omni.Logical.Transform>();

            foreach (PatternSpec spec in m_Specs)
            {
                GameObject clone = Instantiate(
                    fixtureDriver.FixtureRoot,
                    m_RuntimeRoot.transform,
                    false);
                clone.name = "Inspection " + spec.DisplayName;
                clone.SetActive(true);
                Omni.Logical.Transform logical =
                    clone.GetComponent<Omni.Logical.Transform>() ??
                    clone.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = spec.TargetPosition;
                logical.LocalRotation = Omni.Logical.Quaternion.Identity;
                logical.LocalScale = new Omni.Logical.Vector3(
                    spec.Diameter, spec.Diameter, spec.Diameter);
                logical.SyncUnityTransform();
                m_Instances.Add(new PatternInstance
                {
                    Spec = spec,
                    Root = clone,
                    LogicalTransform = logical,
                });
            }

        }

        private void SynchronizeFixtureSelection(string fixtureId)
        {
            m_LastFixtureId = fixtureId ?? string.Empty;
            foreach (PatternInstance instance in m_Instances)
            {
                if (instance.Root == null) continue;
                for (int childIndex = 0;
                     childIndex < instance.Root.transform.childCount;
                     childIndex++)
                {
                    Transform child = instance.Root.transform.GetChild(childIndex);
                    if (!child.name.StartsWith(FixturePrefix, StringComparison.Ordinal))
                        continue;
                    child.gameObject.SetActive(string.Equals(
                        child.name.Substring(FixturePrefix.Length),
                        m_LastFixtureId,
                        StringComparison.Ordinal));
                }
            }
        }

        private static PatternSpec CreatePattern(
            string id,
            string displayName,
            bool huge,
            bool ultraFar,
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar baseX)
        {
            Omni.Logical.Scalar fourDiameter = MultiplyRequired(diameter, 4);
            Omni.Logical.Scalar eightDiameter = MultiplyRequired(diameter, 8);
            Omni.Logical.Scalar signedOffset = huge
                ? fourDiameter
                : NegateRequired(fourDiameter);
            Omni.Logical.Scalar targetX = AddRequired(baseX, signedOffset);
            Omni.Logical.Vector3 target = new(
                targetX, Omni.Logical.Scalar.Zero, eightDiameter);
            Omni.Logical.Vector3 camera = new(
                targetX, diameter, Omni.Logical.Scalar.Zero);
            return new PatternSpec(
                id, displayName, huge, ultraFar, diameter, target, camera);
        }

        private static Omni.Logical.Scalar ParseRequired(string value)
        {
            if (!Omni.Logical.Scalar.TryParse(value, out Omni.Logical.Scalar result))
                throw new InvalidOperationException("Invalid Logical scalar: " + value);
            return result;
        }

        private static Omni.Logical.Scalar MultiplyRequired(
            in Omni.Logical.Scalar value,
            int multiplier)
        {
            Omni.Logical.Scalar factor = ParseRequired(multiplier.ToString());
            if (!Omni.Logical.Scalar.TryMultiply(value, factor, out Omni.Logical.Scalar result))
                throw new InvalidOperationException("Logical multiplication overflowed.");
            return result;
        }

        private static Omni.Logical.Scalar AddRequired(
            in Omni.Logical.Scalar left,
            in Omni.Logical.Scalar right)
        {
            if (!Omni.Logical.Scalar.TryAdd(left, right, out Omni.Logical.Scalar result))
                throw new InvalidOperationException("Logical addition overflowed.");
            return result;
        }

        private static Omni.Logical.Scalar NegateRequired(
            in Omni.Logical.Scalar value)
        {
            if (!Omni.Logical.Scalar.TryNegate(value, out Omni.Logical.Scalar result))
                throw new InvalidOperationException("Logical negation overflowed.");
            return result;
        }
    }
}
