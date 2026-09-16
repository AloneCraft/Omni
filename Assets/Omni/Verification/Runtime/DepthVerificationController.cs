using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// D01～D04の計算段階、R/S条件、分割数、Scene View補助線を一括操作します。
    /// 各検証Sceneの「Verification Controller」へ付与されます。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class DepthVerificationController : MonoBehaviour
    {
        [SerializeField] private string sceneId = "D01";
        [SerializeField] private Camera referenceCamera;
        [SerializeField] private RadialCamera radialCamera;
        [SerializeField] private Transform fixturesRoot;
        [SerializeField] private Transform visualizationRoot;
        [SerializeField] private Transform[] viewPresets = new Transform[4];
        [SerializeField] private Material originalEdgeMaterial;
        [SerializeField] private Material warpedEdgeMaterial;
        [SerializeField] private Material sampledCurveMaterial;
        [SerializeField] private Material connectionMaterial;
        [SerializeField] private DepthVerificationStage stage =
            DepthVerificationStage.PositiveRadialScaleCurrent;
        [SerializeField] private DepthVerificationCurveCondition curveCondition =
            DepthVerificationCurveCondition.RadialR047AutoScale;
        [SerializeField] private int subdivisions = 1;
        [SerializeField] private bool reverseDrawOrder;
        [SerializeField] private bool showOriginalEdges = true;
        [SerializeField] private bool showWarpedEdges = true;
        [SerializeField] private bool showSampledCurves = true;
        [SerializeField] private bool showConnections = true;
        [SerializeField, Range(2, 32)] private int samplesPerEdge = 12;

        private bool m_Applying;

        public string SceneId => sceneId;
        public Camera ReferenceCamera => referenceCamera;
        public RadialCamera RadialCamera => radialCamera;
        public Transform FixturesRoot => fixturesRoot;
        public Transform VisualizationRoot => visualizationRoot;
        public Transform[] ViewPresets => viewPresets;
        public Material OriginalEdgeMaterial => originalEdgeMaterial;
        public Material WarpedEdgeMaterial => warpedEdgeMaterial;
        public Material SampledCurveMaterial => sampledCurveMaterial;
        public Material ConnectionMaterial => connectionMaterial;
        public DepthVerificationStage Stage => stage;
        public DepthVerificationCurveCondition CurveCondition => curveCondition;
        public int Subdivisions => Mathf.Max(1, subdivisions);
        public bool ShowOriginalEdges => showOriginalEdges;
        public bool ShowWarpedEdges => showWarpedEdges;
        public bool ShowSampledCurves => showSampledCurves;
        public bool ShowConnections => showConnections;
        public int SamplesPerEdge => Mathf.Max(2, samplesPerEdge);

        /// <summary>BuilderがScene固有参照を設定します。</summary>
        public void Configure(
            string id,
            Camera camera,
            RadialCamera radial,
            Transform fixtures,
            Transform visualization,
            Transform[] presets,
            Material[] debugMaterials)
        {
            sceneId = id;
            referenceCamera = camera;
            radialCamera = radial;
            fixturesRoot = fixtures;
            visualizationRoot = visualization;
            viewPresets = presets;
            if (debugMaterials != null && debugMaterials.Length >= 4)
            {
                originalEdgeMaterial = debugMaterials[0];
                warpedEdgeMaterial = debugMaterials[1];
                sampledCurveMaterial = debugMaterials[2];
                connectionMaterial = debugMaterials[3];
            }
        }

        /// <summary>Inspectorと自動化から検証条件を変更します。</summary>
        public void SetConfiguration(
            DepthVerificationStage selectedStage,
            DepthVerificationCurveCondition selectedCurve,
            int selectedSubdivisions,
            bool reversed)
        {
            stage = selectedStage;
            curveCondition = selectedCurve;
            subdivisions = Mathf.Max(1, selectedSubdivisions);
            reverseDrawOrder = reversed;
            ApplyConfiguration();
        }

        /// <summary>選択中の全条件をRenderer、Camera、補助線へ反映します。</summary>
        [ContextMenu("Apply Verification Configuration")]
        public void ApplyConfiguration()
        {
            if (m_Applying)
            {
                return;
            }

            m_Applying = true;
            try
            {
                ApplyCurveCondition();
                if (fixturesRoot != null)
                {
                    foreach (DepthVerificationTarget target in
                             fixturesRoot.GetComponentsInChildren<DepthVerificationTarget>(true))
                    {
                        target.Apply(stage, reverseDrawOrder);
                    }

                    for (int childIndex = 0; childIndex < fixturesRoot.childCount; childIndex++)
                    {
                        Transform child = fixturesRoot.GetChild(childIndex);
                        int groupSubdivisions = GetGroupSubdivisions(child);
                        if (groupSubdivisions > 0)
                        {
                            child.gameObject.SetActive(groupSubdivisions == Subdivisions);
                        }
                    }
                }

                DepthVerificationVisualization.Rebuild(this);
            }
            finally
            {
                m_Applying = false;
            }
        }

        /// <summary>指定した観察プリセットを返します。未配線の場合はnullです。</summary>
        public Transform GetViewPreset(DepthVerificationViewPreset preset)
        {
            int index = (int)preset;
            return viewPresets != null && index >= 0 && index < viewPresets.Length
                ? viewPresets[index]
                : null;
        }

        /// <summary>現在表示中の有効Meshから三角形数を数えます。</summary>
        public int CountVisibleTriangles()
        {
            int total = 0;
            if (fixturesRoot == null)
            {
                return total;
            }

            foreach (MeshFilter filter in fixturesRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.gameObject.activeInHierarchy || filter.sharedMesh == null)
                {
                    continue;
                }

                total += (int)filter.sharedMesh.GetIndexCount(0) / 3;
            }

            return total;
        }

        /// <summary>D04の選択値と直下グループの有効状態を診断文字列で返します。</summary>
        public string DescribeSubdivisionState()
        {
            string state = "selected=" + Subdivisions;
            if (fixturesRoot == null)
            {
                return state + ", fixtures=null";
            }

            state += ", children=" + fixturesRoot.childCount;
            for (int childIndex = 0; childIndex < fixturesRoot.childCount; childIndex++)
            {
                Transform child = fixturesRoot.GetChild(childIndex);
                int groupSubdivisions = GetGroupSubdivisions(child);
                if (groupSubdivisions > 0)
                {
                    state += ", " + groupSubdivisions + ":" +
                             child.gameObject.activeSelf + "/" +
                             child.gameObject.activeInHierarchy;
                }
            }
            return state;
        }

        private static int GetGroupSubdivisions(Transform child)
        {
            DepthVerificationSubdivisionGroup group =
                child.GetComponent<DepthVerificationSubdivisionGroup>();
            if (group != null)
            {
                return group.Subdivisions;
            }

            const string prefix = "Grid ";
            if (!child.name.StartsWith(prefix, System.StringComparison.Ordinal))
            {
                return 0;
            }
            int separator = child.name.IndexOf('x', prefix.Length);
            return separator > prefix.Length &&
                   int.TryParse(
                       child.name.Substring(prefix.Length, separator - prefix.Length),
                       out int parsed)
                ? Mathf.Max(1, parsed)
                : 0;
        }
        private void OnEnable()
        {
#if UNITY_EDITOR
            // SceneのDeserialize中はOnEnableから補助GameObjectを生成できないため、
            // OnValidateと同じくEditorの次のturnへ送る。
            UnityEditor.EditorApplication.delayCall -= ApplyConfigurationDeferred;
            UnityEditor.EditorApplication.delayCall += ApplyConfigurationDeferred;
#else
            ApplyConfiguration();
#endif
        }

        private void OnValidate()
        {
            subdivisions = Mathf.Max(1, subdivisions);
            samplesPerEdge = Mathf.Clamp(samplesPerEdge, 2, 32);
#if UNITY_EDITOR
            // SceneのDeserialize/OnValidate中にGameObjectを生成するとUnityがSendMessageを拒否します。
            // 次のEditor turnへ送って、BuilderによるAdditive openでも有限回で収束させます。
            UnityEditor.EditorApplication.delayCall -= ApplyConfigurationDeferred;
            UnityEditor.EditorApplication.delayCall += ApplyConfigurationDeferred;
#else
            ApplyConfiguration();
#endif
        }

#if UNITY_EDITOR
        private void ApplyConfigurationDeferred()
        {
            UnityEditor.EditorApplication.delayCall -= ApplyConfigurationDeferred;
            if (this != null && isActiveAndEnabled)
            {
                ApplyConfiguration();
            }
        }
#endif

        private void ApplyCurveCondition()
        {
            if (radialCamera == null)
            {
                return;
            }

            radialCamera.enabled = curveCondition != DepthVerificationCurveCondition.LinearIdentity;
            radialCamera.mode = RadialMode.ThresholdLinearLog;
            radialCamera.SetIdentityViewScale();
            switch (curveCondition)
            {
                case DepthVerificationCurveCondition.LinearIdentity:
                    radialCamera.linearRadius = 100f;
                    radialCamera.octaveStep = RadialSettings.SeamlessRadialScale(100f);
                    radialCamera.autoRadialScale = true;
                    break;
                case DepthVerificationCurveCondition.RadialR002AutoScale:
                    radialCamera.linearRadius = 0.02f;
                    radialCamera.autoRadialScale = true;
                    break;
                case DepthVerificationCurveCondition.RadialR002FixedS047:
                    radialCamera.linearRadius = 0.02f;
                    radialCamera.octaveStep = 0.47f * Mathf.Log(2f);
                    radialCamera.autoRadialScale = false;
                    break;
                default:
                    radialCamera.linearRadius = 0.47f;
                    radialCamera.autoRadialScale = true;
                    break;
            }
        }
    }
}
