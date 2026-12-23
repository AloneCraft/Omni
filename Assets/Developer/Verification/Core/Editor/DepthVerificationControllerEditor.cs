using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>D01～D04の操作をUI Toolkitへ集約する検証専用Inspectorです。</summary>
    [CustomEditor(typeof(DepthVerificationController))]
    public sealed class DepthVerificationControllerEditor : UnityEditor.Editor
    {
        /// <summary>計算段階、R/S、分割数、表示と撮影操作を持つInspectorを生成します。</summary>
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            root.style.paddingLeft = 6;
            root.style.paddingRight = 6;
            if (((DepthVerificationController)target).SceneId == "D01")
            {
                var resolution = new Button(() =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode ||
                        !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                    EditorSceneManager.OpenScene(
                        "Assets/Developer/Verification/Core/Fixtures/Depth/D08_DepthResolution.unity",
                        OpenSceneMode.Single);
                }) { text = "D08 深度分解能を開く" };
                resolution.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
                root.Add(resolution);
            }
            root.Add(new HelpBox(
                "Reference Cameraでは深度結果を、Scene Viewを横へ動かして水色=元辺、" +
                "オレンジ=ラスタ直線、マゼンタ=個別写像曲線、灰色=対応線を確認します。",
                HelpBoxMessageType.Info));

            AddProperty(root, "stage", "Depth calculation stage");
            AddProperty(root, "curveCondition", "R / S condition");
            AddProperty(root, "subdivisions", "D04 subdivisions");
            AddProperty(root, "reverseDrawOrder", "Reverse draw order");
            AddProperty(root, "showOriginalEdges", "Show original edges");
            AddProperty(root, "showWarpedEdges", "Show warped straight edges");
            AddProperty(root, "showSampledCurves", "Show individually warped curve");
            AddProperty(root, "showConnections", "Show vertex connections");
            AddProperty(root, "samplesPerEdge", "Samples per edge");

            var apply = new Button(Apply) { text = "Apply / Rebuild visualization" };
            root.Add(apply);

            var views = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            foreach (DepthVerificationViewPreset preset in
                     System.Enum.GetValues(typeof(DepthVerificationViewPreset)))
            {
                DepthVerificationViewPreset captured = preset;
                var button = new Button(() => AlignSceneView(captured)) { text = captured.ToString() };
                button.style.flexGrow = 1;
                views.Add(button);
            }
            root.Add(views);

            root.Add(new Label("Depth cross-section (representative edge)"));
            var graph = new IMGUIContainer(DrawDepthProfile)
            {
                style =
                {
                    height = 190,
                    marginTop = 3,
                    marginBottom = 6,
                },
            };
            root.Add(graph);
            var captures = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var reference = new Button(() => Capture(false)) { text = "Capture Reference" };
            var observer = new Button(() => Capture(true)) { text = "Capture Observer" };
            reference.style.flexGrow = 1;
            observer.style.flexGrow = 1;
            captures.Add(reference);
            captures.Add(observer);
            root.Add(captures);
            return root;
        }

        private void AddProperty(VisualElement root, string propertyName, string label)
        {
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            var field = new PropertyField(property, label);
            field.RegisterValueChangeCallback(_ =>
            {
                serializedObject.ApplyModifiedProperties();
                Apply();
            });
            root.Add(field);
        }

        private void Apply()
        {
            serializedObject.ApplyModifiedProperties();
            var controller = (DepthVerificationController)target;
            controller.ApplyConfiguration();
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(controller.gameObject.scene);
            SceneView.RepaintAll();
            Repaint();
        }

        private void DrawDepthProfile()
        {
            var controller = (DepthVerificationController)target;
            Rect bounds = GUILayoutUtility.GetRect(10f, 180f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(bounds, new Color(0.08f, 0.09f, 0.10f, 1f));
            Rect plot = new Rect(
                bounds.x + 38f,
                bounds.y + 22f,
                Mathf.Max(20f, bounds.width - 48f),
                Mathf.Max(20f, bounds.height - 48f));

            if (!TryGetRepresentativeEdge(
                    controller,
                    out Vector3 originalA,
                    out Vector3 originalB,
                    out Vector3 mappedA,
                    out Vector3 mappedB,
                    out RadialSettings? settings))
            {
                GUI.Label(bounds, "No active verification edge.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            const int sampleCount = 65;
            var straightDepth = new float[sampleCount];
            var pointwiseDepth = new float[sampleCount];
            Matrix4x4 viewProjection =
                GL.GetGPUProjectionMatrix(controller.ReferenceCamera.projectionMatrix, false) *
                controller.ReferenceCamera.worldToCameraMatrix;
            float endpointA = DeviceDepth(viewProjection, mappedA);
            float endpointB = DeviceDepth(viewProjection, mappedB);
            float minimum = float.PositiveInfinity;
            float maximum = float.NegativeInfinity;
            Vector3 eye = controller.ReferenceCamera.transform.position;
            for (int index = 0; index < sampleCount; index++)
            {
                float t = index / (float)(sampleCount - 1);
                straightDepth[index] = Mathf.Lerp(endpointA, endpointB, t);
                Vector3 logicalPoint = Vector3.Lerp(originalA, originalB, t);
                Vector3 individuallyMapped = settings.HasValue
                    ? DepthVerificationMath.MapWorldPoint(settings.Value, eye, logicalPoint)
                    : logicalPoint;
                pointwiseDepth[index] = DeviceDepth(viewProjection, individuallyMapped);
                minimum = Mathf.Min(minimum, straightDepth[index], pointwiseDepth[index]);
                maximum = Mathf.Max(maximum, straightDepth[index], pointwiseDepth[index]);
            }
            if (!float.IsFinite(minimum) || !float.IsFinite(maximum))
            {
                GUI.Label(bounds, "Depth profile contains a non-finite value.",
                    EditorStyles.centeredGreyMiniLabel);
                return;
            }
            if (maximum - minimum < 1.0e-6f)
            {
                minimum -= 5.0e-7f;
                maximum += 5.0e-7f;
            }

            EditorGUI.DrawRect(plot, new Color(0.12f, 0.13f, 0.14f, 1f));
            Handles.BeginGUI();
            Color previous = Handles.color;
            Handles.color = new Color(1f, 1f, 1f, 0.16f);
            for (int grid = 0; grid <= 4; grid++)
            {
                float y = Mathf.Lerp(plot.yMin, plot.yMax, grid / 4f);
                Handles.DrawLine(new Vector3(plot.xMin, y), new Vector3(plot.xMax, y));
            }
            DrawProfile(plot, straightDepth, minimum, maximum, new Color(1f, 0.55f, 0.1f));
            DrawProfile(plot, pointwiseDepth, minimum, maximum, new Color(1f, 0.1f, 0.8f));
            Handles.color = previous;
            Handles.EndGUI();

            GUI.Label(new Rect(bounds.x + 4f, bounds.y + 2f, bounds.width - 8f, 18f),
                "GPU device depth / edge parameter t", EditorStyles.miniLabel);
            GUI.Label(new Rect(bounds.x + 4f, bounds.yMax - 22f, bounds.width - 8f, 18f),
                "orange: endpoint raster interpolation   magenta: pointwise warp",
                EditorStyles.miniLabel);
            GUI.Label(new Rect(bounds.x + 2f, plot.yMin - 7f, 36f, 16f),
                maximum.ToString("G4"), EditorStyles.miniLabel);
            GUI.Label(new Rect(bounds.x + 2f, plot.yMax - 9f, 36f, 16f),
                minimum.ToString("G4"), EditorStyles.miniLabel);
        }

        private static void DrawProfile(
            Rect plot,
            IReadOnlyList<float> values,
            float minimum,
            float maximum,
            Color color)
        {
            var points = new Vector3[values.Count];
            float range = maximum - minimum;
            for (int index = 0; index < values.Count; index++)
            {
                float x = Mathf.Lerp(plot.xMin, plot.xMax, index / (float)(values.Count - 1));
                float normalized = Mathf.Clamp01((values[index] - minimum) / range);
                float y = Mathf.Lerp(plot.yMax, plot.yMin, normalized);
                points[index] = new Vector3(x, y);
            }
            Handles.color = color;
            Handles.DrawAAPolyLine(2f, points);
        }

        private static bool TryGetRepresentativeEdge(
            DepthVerificationController controller,
            out Vector3 originalA,
            out Vector3 originalB,
            out Vector3 mappedA,
            out Vector3 mappedB,
            out RadialSettings? settings)
        {
            originalA = originalB = mappedA = mappedB = default;
            settings = ResolveSettings(controller);
            if (controller == null || controller.FixturesRoot == null ||
                controller.ReferenceCamera == null)
            {
                return false;
            }

            foreach (DepthVerificationMeshMarker marker in
                     controller.FixturesRoot.GetComponentsInChildren<DepthVerificationMeshMarker>(false))
            {
                MeshFilter filter = marker.MeshFilter;
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null || mesh.vertexCount < 2 || mesh.GetIndexCount(0) < 2)
                {
                    continue;
                }

                int[] indices = mesh.GetIndices(0);
                Vector3[] vertices = mesh.vertices;
                originalA = filter.transform.TransformPoint(vertices[indices[0]]);
                originalB = filter.transform.TransformPoint(vertices[indices[1]]);
                Vector3 eye = controller.ReferenceCamera.transform.position;
                mappedA = settings.HasValue ? DepthVerificationMath.MapWorldPoint(settings.Value, eye, originalA) : originalA;
                mappedB = settings.HasValue ? DepthVerificationMath.MapWorldPoint(settings.Value, eye, originalB) : originalB;
                return true;
            }
            return false;
        }

        /// <summary>Radial が無効なら null（写像しない）。</summary>
        private static RadialSettings? ResolveSettings(DepthVerificationController controller)
        {
            RadialCamera radial = controller != null ? controller.RadialCamera : null;
            if (radial == null || !radial.enabled)
            {
                return null;
            }
            return RadialSettings.FromDriver(radial);
        }

        private static float DeviceDepth(Matrix4x4 viewProjection, Vector3 world)
        {
            Vector4 clip = viewProjection * new Vector4(world.x, world.y, world.z, 1f);
            return Mathf.Abs(clip.w) > 1.0e-20f ? clip.z / clip.w : float.NaN;
        }
        private void AlignSceneView(DepthVerificationViewPreset preset)
        {
            var controller = (DepthVerificationController)target;
            Transform view = controller.GetViewPreset(preset);
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (view == null || sceneView == null)
            {
                return;
            }

            float distance = Mathf.Max(1f, sceneView.cameraDistance);
            Vector3 pivot = view.position + view.forward * distance;
            sceneView.LookAtDirect(pivot, view.rotation, distance);
            sceneView.Repaint();
        }

        private void Capture(bool observer)
        {
            var controller = (DepthVerificationController)target;
            string directory = DepthVerificationCapture.CreateManualRunDirectory();
            string path = observer
                ? DepthVerificationCapture.CaptureObserver(controller, directory)
                : DepthVerificationCapture.CaptureReference(controller, directory, out _);
            Debug.Log("Omni depth verification capture: " + path);
            AssetDatabase.Refresh();
        }
    }
}
