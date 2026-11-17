using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Omni.Verification.Reference;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>Examples の遠方の前後関係を、標準・対数・CPU で比較するシーンを作ります。</summary>
    public static class DistanceComparisonSceneBuilder
    {
        internal static readonly string ScenePath = OmniProductPaths.Combine("Verification/Examples/Distance_FarSurfaceSeparation.unity");
        internal static readonly string Materials = RenderingRegressionSceneBuilder.Generated + "/DistanceComparison";
        private const int StandardLayer = BasicsComparisonSceneBuilder.StandardLayer;
        private const int RadialLayer = BasicsComparisonSceneBuilder.OmniLayer;
        private const float Near = 0.3f;
        private const float Far = 200000f;
        private const int Width = DistanceComparisonPresentation.ColumnWidth;
        private const int Height = DistanceComparisonPresentation.ColumnHeight;
        private const double Distance = 50000;
        private const double Gap = 472;
        private const string BatchSession = "Omni.DistanceComparison.BuildAndCapture";
        private const string StandardCamera = "Standard camera";
        private const string RadialCameraName = "Logarithmic camera";

        /// <summary>距離比較シーンを再生成します。既存の GUID と開いていたシーンを保持します。</summary>
        [MenuItem("Window/Omni Development/Build Distance Comparison")]
        private static void BuildFromMenu() => Debug.Log(Build());

        /// <summary>開発用のメニューと Editor 自動化から、距離と共通シーンを再生成します。</summary>
        public static string Build()
        {
            SceneSetup[] previous = RequireCleanEditMode();
            if (!ScenePath.StartsWith("Assets/", StringComparison.Ordinal))
                throw new InvalidOperationException("書き込みできる Omni の開発プロジェクトで再生成してください。");

            try
            {
                BuildSharedCameras();
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var comparison = new Comparison();
                comparison.SetFar(Distance, Gap);
                var owner = new GameObject("Comparison Sample", typeof(LogicalTransform));
                var viewpoint = D05.CreateLogical(owner.transform, "Initial Viewpoint");
                SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
                owner.AddComponent<OmniComparisonSample>().Configure(comparison.StandardRoot, comparison.RadialRoot, viewpoint,
                    new[] { new OmniComparisonSample.SharedScene(cameras) },
                    "Which surface stays in front at a distance?", "遠くでも、手前の面は手前に見える？",
                    "Look for green inside the upper blue surface. The lower pair is the near-distance control.",
                    "上段の青い面に奥の緑が出るか見てください。下段は近距離の対照です。",
                    "Upper: 50 km, 472 m apart. Lower: 12 m, 19 cm apart.",
                    "上：50 km先・面間隔472 m　下：12 m先・面間隔19 cm");

                SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (previous.Length != 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return ScenePath;
        }

        private static void BuildSharedCameras()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var owner = new GameObject("Three-column comparison");
            Camera standard = CreateCamera(owner.transform, StandardCamera, StandardLayer);
            standard.gameObject.AddComponent<RadialSwitchExcludedCamera>();
            standard.gameObject.SetActive(false);
            Camera logarithmic = CreateCamera(null, RadialCameraName, RadialLayer);
            logarithmic.gameObject.AddComponent<RadialSwitchExcludedCamera>();
            logarithmic.gameObject.AddComponent<LogicalTransform>();
            // 非アクティブなカメラも Omni の基準カメラ候補に列挙されるため、ひな型のドライバも止めます。
            logarithmic.gameObject.AddComponent<RadialCamera>().enabled = false;
            logarithmic.gameObject.SetActive(false);

            Camera reference = OmniReferenceColumn.Create(null, null, "CPU", new Rect(0, 0, 1, 1));
            reference.transform.SetParent(owner.transform, false);
            reference.enabled = false;
            var view = reference.GetComponent<OmniReferenceView>();
            view.enabled = false;

            var display = owner.AddComponent<Camera>();
            display.enabled = false;
            display.cullingMask = 0;
            display.clearFlags = CameraClearFlags.SolidColor;
            display.backgroundColor = standard.backgroundColor;
            display.allowHDR = false;
            display.allowMSAA = false;
            display.depth = 10;
            owner.AddComponent<RadialSwitchExcludedCamera>();
            var document = owner.AddComponent<UIDocument>();
            document.enabled = false;
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(RenderingRegressionSceneBuilder.PanelSettingsPath);
            if (document.panelSettings == null) throw new InvalidOperationException("比較画面の PanelSettings が見つかりません。");
            owner.AddComponent<DistanceComparisonPresentation>().Configure(standard, logarithmic, display, view, CreatePipeline());
            SaveScene(scene, OmniComparisonSceneLoader.SharedCameraPath);
        }

        private static void SaveScene(Scene scene, string path)
        {
            D05.EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("シーンを保存できません: " + path);
            if (!string.IsNullOrEmpty(guid) && guid != AssetDatabase.AssetPathToGUID(path))
                throw new IOException("シーンを再生成したときに GUID が変わりました: " + path);
        }

        /// <summary>GPU を有効にした Unity バッチでシーンを再生成し、保存済みシーンを撮り直します。</summary>
        public static void BuildAndCaptureBatch()
        {
            SessionState.SetBool(BatchSession, true);
            ScheduleBatchCapture();
        }

        [InitializeOnLoadMethod]
        private static void ScheduleBatchCapture()
        {
            if (!SessionState.GetBool(BatchSession, false)) return;
            EditorApplication.delayCall -= StartBatchCapture;
            EditorApplication.delayCall += StartBatchCapture;
        }

        private static void StartBatchCapture()
        {
            OmniVerificationEditorRoutine.Start(BuildAndCapture(text =>
            {
                SessionState.SetBool(BatchSession, false);
                Debug.Log(text);
                EditorApplication.Exit(0);
            }), exception =>
            {
                SessionState.SetBool(BatchSession, false);
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            });
        }

        private static IEnumerator BuildAndCapture(Action<string> done)
        {
            Build();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            yield return CaptureLoaded(done);
        }

        /// <summary>開いている距離シーンの Scene View 表示と、3台のカメラの描画を確認します。</summary>
        public static IEnumerator CaptureLoaded(Action<string> done)
        {
            if (!SystemInfo.IsFormatSupported(DistanceComparisonPresentation.DepthFormat, GraphicsFormatUsage.Render))
                throw new InvalidOperationException("比較の撮影には24ビット深度が必要です。");
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                throw new InvalidOperationException("距離比較シーンを開いてから撮影してください: " + ScenePath);
            string directory = Path.GetFullPath(Path.Combine("Logs", "DistanceComparison",
                "Capture-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(directory);

            using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
            using (RadialComparisonScope.Apply(scene))
            {
                yield return OmniVerificationEditorRoutine.Frames(8);
                var presentation = OmniComparisonSceneLoader.GetPresentation(scene) ??
                    throw new InvalidOperationException("3Cameras の比較が接続されていません。");
                Camera standard = presentation.StandardCamera;
                Camera radial = presentation.LogarithmicCamera;
                OmniReferenceView view = presentation.ReferenceView;
                Camera reference = view.GetComponent<Camera>();
                var visibility = SceneVisibilityManager.instance;
                Renderer[] standardSurfaces = standard.GetComponentInParent<RadialComparisonColumn>().GetComponentsInChildren<Renderer>();
                Renderer[] radialSurfaces = radial.GetComponentInParent<RadialComparisonColumn>().GetComponentsInChildren<Renderer>();
                bool standardHidden = standardSurfaces.Length == 4 && standardSurfaces.All(surface => visibility.IsHidden(surface.gameObject));
                bool radialVisible = radialSurfaces.Length == 4 && radialSurfaces.All(surface => !visibility.IsHidden(surface.gameObject));
                bool referenceHidden = visibility.IsHidden(view.Display.gameObject);
                string sceneView = $"standard-hidden={standardHidden}\nlogarithmic-visible={radialVisible}\ncpu-display-hidden={referenceHidden}\nplay-mode={Application.isPlaying}";
                File.WriteAllText(Path.Combine(directory, "scene-view.txt"), sceneView);
                if (!standardHidden || !radialVisible || !referenceHidden)
                    throw new InvalidOperationException("Scene View の表示状態が期待と一致しません。" + sceneView);
                view.RenderNow(Width, Height);
                Color32[] standardPixels = Capture(standard, Path.Combine(directory, "standard.png"));
                Color32[] radialPixels = Capture(radial, Path.Combine(directory, "logarithmic.png"));
                Color32[] referencePixels = Capture(reference, Path.Combine(directory, "cpu-reference.png"));
                SaveStrip(directory, standardPixels, radialPixels, referencePixels);
                yield return RecordDepthProjections(directory, standard, radial);
                CheckPixels(directory, standardPixels, radialPixels, referencePixels, view.LastImage.HitPixels);
                if (!Application.isPlaying) yield return CaptureGameView(directory);
            }

            done("Distance comparison captured: " + directory);
        }

        private static IEnumerator RecordDepthProjections(string directory, Camera standard, Camera radial)
        {
            Camera sceneView = SceneView.lastActiveSceneView?.camera;
            string sceneProjection = "Scene View: unavailable";
            string radialProjection = "Game View (logarithmic): unavailable";
            string standardProjection = "Game View (standard): unavailable";
            void Record(ScriptableRenderContext context, Camera camera)
            {
                if (camera != radial && camera != standard && camera != sceneView) return;
                Matrix4x4 gpu = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
                FrustumPlanes clip = camera.projectionMatrix.decomposeProjection;
                string details = FormattableString.Invariant(
                    $"projectionNear={clip.zNear:R} projectionFar={clip.zFar:R} fov={camera.fieldOfView:R} gpuM22={gpu.m22:R} gpuM23={gpu.m23:R}");
                if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
                {
                    int rendererIndex = -1;
                    if (camera != sceneView && camera.TryGetComponent(out UniversalAdditionalCameraData additional))
                    {
                        using var cameraData = new SerializedObject(additional);
                        rendererIndex = cameraData.FindProperty("m_RendererIndex").intValue;
                    }
                    if (rendererIndex < 0)
                    {
                        using var assetData = new SerializedObject(pipeline);
                        rendererIndex = assetData.FindProperty("m_DefaultRendererIndex").intValue;
                    }
                    var renderer = pipeline.rendererDataList[rendererIndex] as UniversalRendererData;
                    details += $" pipeline={pipeline.name} renderer={renderer?.name} depthAttachment={renderer?.depthAttachmentFormat}";
                }
                if (camera == standard) standardProjection = "Game View (standard): " + details;
                else if (camera == radial) radialProjection = "Game View (logarithmic): " + details;
                else sceneProjection = "Scene View: " + details;
            }

            // Render コールバック内で採取し、Omni が描画後に復元する前の投影を残します。
            RenderPipelineManager.beginCameraRendering += Record;
            try
            {
                standard.Render();
                radial.Render();
                yield return OmniVerificationEditorRoutine.Frames(4);
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Record;
            }
            File.WriteAllLines(Path.Combine(directory, "depth-projections.txt"), new[] { standardProjection, radialProjection, sceneProjection });
        }

        private static IEnumerator CaptureGameView(string directory)
        {
            Type type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            FieldInfo textureField = type?.GetField("m_RenderTexture", BindingFlags.Instance | BindingFlags.NonPublic);
            if (textureField == null) yield break;
            foreach (EditorWindow view in Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>())
            {
                for (int frame = 0; frame < 8; frame++)
                {
                    view.Repaint();
                    yield return OmniVerificationEditorRoutine.Frames(1);
                    if (textureField.GetValue(view) is not RenderTexture target || !target.IsCreated()) continue;
                    Color32[] pixels = Read(target, out byte[] png, flipVertically: SystemInfo.graphicsUVStartsAtTop);
                    if (pixels.Count(IsBlue) <= 1000 || pixels.Count(IsGreen) <= 1000) continue;
                    File.WriteAllBytes(Path.Combine(directory, "game-view.png"), png);
                    yield break;
                }
            }
        }

        private static UniversalRenderPipelineAsset CreatePipeline()
        {
            var comparison = GetOrCreateRenderer((DepthFormat)DistanceComparisonPresentation.DepthFormat);
            string path = Materials + "/DistanceURP_Depth_24_Stencil_8.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(comparison);
                pipeline.msaaSampleCount = 1;
                AssetDatabase.CreateAsset(pipeline, path);
            }

            using var serialized = new SerializedObject(pipeline);
            var renderers = serialized.FindProperty("m_RendererDataList");
            renderers.arraySize = 1;
            renderers.GetArrayElementAtIndex(0).objectReferenceValue = comparison;
            serialized.FindProperty("m_DefaultRendererIndex").intValue = 0;
            if (serialized.ApplyModifiedPropertiesWithoutUndo())
                AssetDatabase.SaveAssetIfDirty(pipeline);
            return pipeline;
        }

        /// <summary>Game View の実投影を Scene View に適用し、通常の Repaint を撮影します。</summary>
        public static IEnumerator CaptureAlignedSceneView(Action<string> done)
        {
            Scene scene = SceneManager.GetActiveScene();
            SceneView view = SceneView.lastActiveSceneView;
            if (scene.path != ScenePath || view == null || view.camera == null)
                throw new InvalidOperationException("距離比較シーンと Scene View を開いてください。");
            for (int frame = 0; frame < 12 && OmniComparisonSceneLoader.GetPresentation(scene) == null; frame++)
                yield return null;
            Camera source = OmniComparisonSceneLoader.GetPresentation(scene)?.LogarithmicCamera;
            if (source == null) throw new InvalidOperationException("3Cameras の比較が接続されていません。");
            Camera editorCamera = view.camera;
            var viewState = Omni.Editor.State.OmniViewStateRegistry.GetOrCreate(view);
            Camera selected = viewState.WarpCameraOverride;
            Matrix4x4 gameProjection = default;
            Quaternion gameRotation = source.transform.rotation;
            var gamePosition = source.GetComponent<LogicalTransform>().LocalPosition;
            bool gotProjection = false;
            RenderTexture originalTarget = null;
            RenderTexture depthTarget = null;
            byte[] image = null;
            string evidence = null;
            string directory = Path.GetFullPath(Path.Combine("Logs", "DistanceComparison", "Aligned-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(directory);

            void Begin(ScriptableRenderContext context, Camera camera)
            {
                if (camera == source)
                {
                    gameProjection = camera.projectionMatrix;
                    gotProjection = true;
                }
                else if (camera == editorCamera && gotProjection && image == null)
                {
                    // Unity が Scene View の出力先に D32 を選ぶ場合も、観測中は出力先と URP の内部深度を D24 に揃えます。
                    originalTarget = camera.targetTexture;
                    if (depthTarget == null)
                    {
                        var descriptor = originalTarget != null ? originalTarget.descriptor :
                            new RenderTextureDescriptor(camera.pixelWidth, camera.pixelHeight, RenderTextureFormat.ARGB32, 0);
                        descriptor.depthStencilFormat = DistanceComparisonPresentation.DepthFormat;
                        depthTarget = new RenderTexture(descriptor) { hideFlags = HideFlags.HideAndDontSave };
                        if (!depthTarget.Create() || depthTarget.depthStencilFormat != DistanceComparisonPresentation.DepthFormat)
                            throw new InvalidOperationException("Scene View の24ビット深度を作成できませんでした。");
                    }
                    camera.targetTexture = depthTarget;
                    // Scene View のアスペクトも含め、比較カメラと同じ画素方向を得る投影を使います。
                    camera.projectionMatrix = gameProjection;
                    if (Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(view, out L.Position3 eye))
                    {
                        FrustumPlanes clip = gameProjection.decomposeProjection;
                        float fov = Mathf.Atan(1f / gameProjection.m11) * 2f * Mathf.Rad2Deg;
                        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                        using var pipelineData = new SerializedObject(pipeline);
                        int defaultIndex = pipelineData.FindProperty("m_DefaultRendererIndex").intValue;
                        var renderer = (UniversalRendererData)pipeline.rendererDataList[defaultIndex];
                        evidence = FormattableString.Invariant($"game-eye={gamePosition}\nscene-eye={eye}\ngame-angle={gameRotation}\nangle-error={Quaternion.Angle(camera.transform.rotation, gameRotation):R}\nvertical-fov={fov:R}\nprojection-near={clip.zNear:R}\nprojection-far={clip.zFar:R}\nprevious-source-scene={selected?.gameObject.scene.path}\nsource-scene={viewState.WarpCameraOverride?.gameObject.scene.path}\northographic={camera.orthographic}\nprojection={gameProjection}\nscene-renderer-depth={renderer.depthAttachmentFormat}\nsame-projection={camera.projectionMatrix == gameProjection}\n");
                    }
                }
            }

            void End(ScriptableRenderContext context, Camera camera)
            {
                if (camera != editorCamera || !gotProjection || image != null) return;
                RenderTexture target = camera.targetTexture ?? camera.activeTexture;
                if (target != depthTarget || !target.IsCreated()) return;
                Read(target, out image);
                evidence += $"scene-output-depth={target.depthStencilFormat}\nsize={target.width}x{target.height}\n";
                camera.targetTexture = originalTarget;
            }

            viewState.WarpCameraOverride = source;
            Omni.Editor.Diagnostics.OmniSceneViewVerification.RequestViewSyncToRadialSourceForVerification();
            yield return OmniVerificationEditorRoutine.Frames(6);
            Matrix4x4 original = editorCamera.projectionMatrix;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
            try
            {
                source.Render();
                for (int index = 0; index < 12 && image == null; index++)
                {
                    view.Repaint();
                    yield return null;
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                RenderPipelineManager.endCameraRendering -= End;
                editorCamera.projectionMatrix = original;
                if (editorCamera.targetTexture == depthTarget) editorCamera.targetTexture = originalTarget;
                if (depthTarget != null) Object.DestroyImmediate(depthTarget);
                view.Repaint();
            }
            if (image == null || evidence == null) throw new InvalidOperationException("Scene View の描画を取得できませんでした。");
            File.WriteAllBytes(Path.Combine(directory, "scene-view.png"), image);
            File.WriteAllText(Path.Combine(directory, "alignment.txt"), evidence);
            done("Aligned Scene View captured: " + directory);
        }

        private static UniversalRendererData GetOrCreateRenderer(DepthFormat format)
        {
            string path = Materials + "/DistanceForward_" + format + ".asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (renderer != null) return renderer;
            renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.depthAttachmentFormat = format;
            renderer.depthTextureFormat = format;
            AssetDatabase.CreateAsset(renderer, path);
            return renderer;
        }

        private static SceneSetup[] RequireCleanEditMode()
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            if (EditorApplication.isPlayingOrWillChangePlaymode || (!Application.isBatchMode && previous.Length == 0) ||
                previous.Any(setup => string.IsNullOrEmpty(setup.path)) ||
                Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(scene => scene.isDirty))
                throw new InvalidOperationException("保存済みの Scene を Edit Mode で開いてから実行してください。");
            return previous;
        }

        private static Color32[] Capture(Camera camera, string path)
        {
            RenderTexture target = camera.targetTexture;
            if (target == null || target.width != Width || target.height != Height || target.depthStencilFormat != DistanceComparisonPresentation.DepthFormat)
                throw new InvalidOperationException("画面と同じ比較用 RenderTexture がありません: " + camera.name);
            camera.Render();
            camera.Render();
            Color32[] result = Read(target, out byte[] png);
            File.WriteAllBytes(path, png);
            return result;
        }

        private static Color32[] Read(RenderTexture target, out byte[] png, bool flipVertically = false)
        {
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply(false, false);
                Color32[] colors = pixels.GetPixels32();
                if (flipVertically)
                {
                    for (int y = 0; y < target.height / 2; y++)
                    {
                        int top = y * target.width;
                        int bottom = (target.height - y - 1) * target.width;
                        for (int x = 0; x < target.width; x++)
                            (colors[top + x], colors[bottom + x]) = (colors[bottom + x], colors[top + x]);
                    }
                    pixels.SetPixels32(colors);
                }
                png = pixels.EncodeToPNG();
                return colors;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(pixels);
            }
        }

        private static void SaveStrip(string directory, params Color32[][] columns)
        {
            int fullWidth = Width * columns.Length;
            var strip = new Texture2D(fullWidth, Height, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[fullWidth * Height];
                for (int index = 0; index < columns.Length; index++)
                for (int row = 0; row < Height; row++)
                    Array.Copy(columns[index], row * Width, pixels, row * fullWidth + index * Width, Width);
                strip.SetPixels32(pixels);
                strip.Apply(false, false);
                File.WriteAllBytes(Path.Combine(directory, "comparison.png"), strip.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(strip);
            }
        }

        private static bool IsBlue(Color32 color) => color.b > 130 && color.b > color.r * 1.4f;
        private static bool IsGreen(Color32 color) => color.g > 110 && color.g > color.r * 1.4f && color.g > color.b * 1.4f;

        private static void CheckPixels(string directory, Color32[] standard, Color32[] radial, Color32[] cpu, int hitPixels)
        {
            int farCount = 0, farStandardGreen = 0, farRadialBlue = 0, farStandardBlue = 0;
            int nearCount = 0, nearStandardBlue = 0, nearRadialBlue = 0;
            for (int y = 2; y < Height - 2; y++)
            for (int x = 2; x < Width - 2; x++)
            {
                int index = y * Width + x;
                // CPU の青い面の内側だけで採点し、境界のラスタライズ差を除きます。
                if (!IsBlue(cpu[index]) || !IsBlue(cpu[index - 2]) || !IsBlue(cpu[index + 2]) ||
                    !IsBlue(cpu[index - 2 * Width]) || !IsBlue(cpu[index + 2 * Width])) continue;
                if (y < Height / 2)
                {
                    nearCount++;
                    if (IsBlue(standard[index])) nearStandardBlue++;
                    if (IsBlue(radial[index])) nearRadialBlue++;
                }
                else
                {
                    farCount++;
                    if (IsGreen(standard[index])) farStandardGreen++;
                    if (IsBlue(standard[index])) farStandardBlue++;
                    if (IsBlue(radial[index])) farRadialBlue++;
                }
            }

            bool passed = hitPixels > 1000 && farCount > 1000 && nearCount > 1000 &&
                farStandardBlue > farCount * .75 && farStandardGreen > farCount * .01 && farStandardGreen < farCount * .20 &&
                farRadialBlue > farCount * .995 && nearStandardBlue > nearCount * .995 && nearRadialBlue > nearCount * .995 &&
                IsRearVisible(standard) && IsRearVisible(radial) && IsRearVisible(cpu);
            string report =
                $"passed={passed}\nunity={Application.unityVersion}\napi={SystemInfo.graphicsDeviceType}\ndevice={SystemInfo.graphicsDeviceName}\n" +
                $"depth={DistanceComparisonPresentation.DepthFormat}\ndistance-m={Distance}\ngap-m={Gap}\n" +
                $"cpu-hit-pixels={hitPixels}\nfar-sample={farCount}\nfar-standard-blue={farStandardBlue}\nfar-standard-green={farStandardGreen}\nfar-radial-blue={farRadialBlue}\n" +
                $"near-sample={nearCount}\nnear-standard-blue={nearStandardBlue}\nnear-radial-blue={nearRadialBlue}\n" +
                $"far-rear-visible: standard={IsRearVisible(standard)}, logarithmic={IsRearVisible(radial)}, cpu={IsRearVisible(cpu)}";
            File.WriteAllText(Path.Combine(directory, "result.txt"), report);
            if (!passed) throw new InvalidOperationException("距離比較が期待と一致しません。撮影結果: " + directory);
        }

        private static bool IsRearVisible(Color32[] pixels)
        {
            int count = 0;
            for (int index = pixels.Length / 2; index < pixels.Length; index++)
                if (IsGreen(pixels[index])) count++;
            return count > 1000;
        }

        private static Camera CreateCamera(Transform parent, string name, int layer)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            var camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.024f, .033f, .052f);
            camera.cullingMask = 1 << layer;
            camera.fieldOfView = 45;
            camera.nearClipPlane = Near;
            camera.farClipPlane = Far;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            return camera;
        }

        private sealed class Comparison
        {
            public readonly Transform StandardRoot;
            public readonly Transform RadialRoot;
            private readonly Pair m_Front;
            private readonly Pair m_Back;

            public Comparison()
            {
                D05.EnsureFolder(Materials);
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) throw new InvalidOperationException("URP Unlit が見つかりません。");
                Material blue = D05.SaveMaterial(Materials, "BlueSurface", shader, new Color(.04f, .30f, .85f), null, Vector2.one);
                string oldRear = Materials + "/OrangeSurface.mat";
                string newRear = Materials + "/GreenSurface.mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(oldRear) != null &&
                    AssetDatabase.LoadAssetAtPath<Material>(newRear) == null)
                {
                    string error = AssetDatabase.MoveAsset(oldRear, newRear);
                    if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                }
                Material green = D05.SaveMaterial(Materials, "GreenSurface", shader, new Color(.06f, .65f, .12f), null, Vector2.one);
                // URP がインポート時に Queue を作り直すので、元の Offset にも反映します。
                green.SetFloat("_QueueOffset", 1);
                green.renderQueue = (int)RenderQueue.Geometry + 1;
                EditorUtility.SetDirty(green);

                StandardRoot = new GameObject("Standard Unity").transform;
                StandardRoot.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.Urp);
                RadialRoot = new GameObject("Omni logarithmic", typeof(LogicalTransform)).transform;
                RadialRoot.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.RadialLog);

                Mesh mesh = CreateSurfaceMesh();
                m_Front = new Pair("Far front surface", StandardRoot, RadialRoot, mesh, blue);
                m_Back = new Pair("Far rear surface", StandardRoot, RadialRoot, mesh, green);
                new Pair("Near front surface", StandardRoot, RadialRoot, mesh, blue).Place(12, 0, -.14, .28, .19);
                new Pair("Near rear surface", StandardRoot, RadialRoot, mesh, green).Place(12, .19, -.14, .34, .23);
                AssetDatabase.SaveAssets();
            }

            public void SetFar(double distance, double gap)
            {
                m_Front.Place(distance, 0, .15, .32, .20);
                m_Back.Place(distance, gap, .15, .38, .25);
                RadialGlobalRenderSystem.MarkDirty();
            }

            private static Mesh CreateSurfaceMesh()
            {
                const string name = "ObliqueSurface";
                string path = Materials + "/" + name + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh != null) return mesh;
                mesh = new Mesh
                {
                    name = name,
                    vertices = new[] { new Vector3(-.5f, -.5f, -.5f), new Vector3(-.5f, .5f, -.5f),
                                       new Vector3(.5f, .5f, .5f), new Vector3(.5f, -.5f, .5f) },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 },
                };
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
        }

        private sealed class Pair
        {
            private readonly Transform m_Standard;
            private readonly LogicalTransform m_Radial;

            public Pair(string name, Transform standard, Transform radial, Mesh mesh, Material material)
            {
                m_Standard = new GameObject(name).transform;
                m_Standard.SetParent(standard, false);
                m_Radial = D05.CreateLogical(radial, name);
                AddSurface(m_Standard.gameObject, StandardLayer, mesh, material);
                AddSurface(m_Radial.gameObject, RadialLayer, mesh, material);
                m_Radial.gameObject.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            }

            public void Place(double distance, double gap, double centerY, double width, double height)
            {
                double y = distance * centerY;
                double z = distance + gap;
                double xScale = distance * width;
                double yScale = distance * height;
                double zScale = xScale * .5;
                m_Standard.localPosition = new Vector3(0, (float)y, (float)z);
                m_Standard.localScale = new Vector3((float)xScale, (float)yScale, (float)zScale);
                m_Radial.LocalPosition = new L.Vector3(L.Scalar.Zero, Scalar(y), Scalar(z));
                m_Radial.LocalScale = new L.Vector3(Scalar(xScale), Scalar(yScale), Scalar(zScale));
                m_Radial.SyncUnityTransform();
            }

            private static void AddSurface(GameObject owner, int layer, Mesh mesh, Material material)
            {
                owner.layer = layer;
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            private static L.Scalar Scalar(double value) => D05.ParseScalar(value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
