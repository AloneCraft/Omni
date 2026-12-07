#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace Omni.Asteria.Editor
{
    /// <summary>専用PreviewSceneのsource FBXだけで実SMR GPU object matrixを採取する明示診断です。</summary>
    public static class AsteriaSkinGpuMatrixProbe
    {
        private const string Stage = "TestResults/ChatConsolidation/20261026-163640/Execution02/ActorAnimationAxisProbe/SkinInputFrame";
        private const string Config = "Assets/Developer/Prototypes/Asteria/Generated/StreetActors/AsteriaStreetActorAssets.asset";
        [Serializable] private sealed class Report
        {
            public string status = "Running", reason, utc, unityVersion, graphicsApi;
            public string variant = "SourceFBXImportedPose; native Standard camera; no Animator evaluation or finite opt-in";
            public string matrixLayout = "Matrix4x4 row-major array index=row*4+column; GPU RT pixels0..3 are columns; pixel4 is marker";
            public bool inputHashesUnchanged;
            public List<FileHash> before = new List<FileHash>(), after = new List<FileHash>();
            public List<Sample> samples = new List<Sample>();
        }
        [Serializable] private sealed class FileHash { public string path, sha256; }
        [Serializable] private sealed class Cpu
        {
            public float[] transform, renderer, rootBone;
            public Vector3 boundsCenter, boundsSize;
        }
        [Serializable] private sealed class Sample
        {
            public string rig, rendererPath, rootBonePath, status, reason;
            public int frameBefore, frameAfter, vertexCount, subMeshCount;
            public float markerTag;
            public Cpu before, after;
            public float[] gpuMatrix, marker;
            public bool cpuStable;
            public float deltaTransform, deltaRenderer, deltaRootBone;
        }

        /// <summary>固定Editor入口から1回呼び、専用stageへ成功・Unavailable・失敗を区別したJSONを保存します。</summary>
        public static string Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("安定したEditModeで呼び出してください。");
            var report = new Report { utc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString() };
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", Stage));
            Directory.CreateDirectory(directory);
            string output = Path.Combine(directory, "gpu-matrix-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".json");
            Scene originalActive = SceneManager.GetActiveScene(), preview = default;
            var inputPaths = new List<string>();
            try
            {
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 || !SystemInfo.supportsGeometryShaders ||
                    !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat) || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                {
                    report.status = "Unavailable";
                    report.reason = "Requires D3D12, geometry shader, ARGBFloat RT and RGBAFloat CPU texture.";
                }
                else
                {
                    Shader shader = Shader.Find("Hidden/Omni/Diagnostics/SkinGpuObjectMatrix");
                    if (shader == null || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                    {
                        report.status = "Unavailable";
                        report.reason = "Diagnostic shader missing, unsupported or has compilation errors.";
                    }
                    else
                    {
                        var data = AssetDatabase.LoadAssetAtPath<AsteriaStreetActorAssets>(Config);
                        if (data == null || data.android == null || data.mech == null) throw new InvalidOperationException("Actor config missing.");
                        inputPaths.Add(Config);
                        foreach (var actor in new[] { data.android, data.mech })
                        {
                            inputPaths.Add(actor.normalization.sourceModelPath);
                            foreach (UObject asset in new UObject[] { actor.preparedPrefab, actor.idle, actor.walkInPlace })
                                if (asset != null) inputPaths.Add(AssetDatabase.GetAssetPath(asset));
                        }
                        inputPaths.Add(AssetDatabase.GetAssetPath(shader));
                        inputPaths = inputPaths.Where(x => !string.IsNullOrEmpty(x)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                        report.before = HashInputs(inputPaths);
                        preview = EditorSceneManager.NewPreviewScene();
                        Collect(report, preview, shader, "Android", data.android.normalization.sourceModelPath, 20);
                        Collect(report, preview, shader, "Mech", data.mech.normalization.sourceModelPath, 1);
                        report.status = report.samples.All(x => x.status == "Collected") ? "PassedCollection" : "FailedCollection";
                    }
                }
            }
            catch (Exception error) { report.status = "FailedCollection"; report.reason = error.ToString(); }
            finally
            {
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
                if (report.before.Count > 0)
                {
                    report.after = HashInputs(inputPaths);
                    report.inputHashesUnchanged = report.before.Count == report.after.Count &&
                        report.before.Zip(report.after, (a, b) => a.path == b.path && a.sha256 == b.sha256).All(x => x);
                    if (!report.inputHashesUnchanged) { report.status = "FailedCollection"; report.reason += "\nInput file/meta hashes changed."; }
                }
                if (SceneManager.GetActiveScene() != originalActive)
                { report.status = "FailedCollection"; report.reason += "\nActive scene changed unexpectedly; not force-restored."; }
                using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(JsonUtility.ToJson(report, true));
            }
            return report.status + ": " + output;
        }

        private static void Collect(Report report, Scene scene, Shader shader, string rig, string path, int expectedCount)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null || source.GetComponentsInChildren<MonoBehaviour>(true).Length != 0)
                throw new InvalidOperationException(rig + ": FBX missing or contains MonoBehaviour.");
            GameObject wrapper = null;
            Material material = null;
            RenderTexture target = null;
            Texture2D readback = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                wrapper = EditorUtility.CreateGameObjectWithHideFlags("SkinGpuMatrixProbe", HideFlags.HideAndDontSave);
                wrapper.SetActive(false);
                SceneManager.MoveGameObjectToScene(wrapper, scene);
                GameObject clone = UObject.Instantiate(source, wrapper.transform, false);
                foreach (Transform node in clone.GetComponentsInChildren<Transform>(true))
                {
                    node.gameObject.hideFlags = HideFlags.HideAndDontSave;
                    node.gameObject.layer = 28;
                    foreach (Component c in node.GetComponents<Component>()) if (c != null) c.hideFlags = HideFlags.HideAndDontSave;
                }
                var renderers = clone.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (renderers.Length != expectedCount || renderers.Select(x => x.gameObject).Distinct().Count() != renderers.Length)
                    throw new InvalidOperationException(rig + ": unexpected SMR count or multiple SMRs on a GameObject.");
                var cameraObject = EditorUtility.CreateGameObjectWithHideFlags("SkinGpuMatrixCamera", HideFlags.HideAndDontSave);
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                cameraObject.transform.SetParent(wrapper.transform, false);
                Camera camera = cameraObject.AddComponent<Camera>();
                // PreviewSceneは通常Scene集合のcullingに含まれないため、所有Sceneを明示する。
                camera.scene = scene;
                camera.hideFlags = HideFlags.HideAndDontSave;
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.cullingMask = 1 << 29;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.useOcclusionCulling = false;
                camera.fieldOfView = 60;
                camera.aspect = 5;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 10000;
                target = new RenderTexture(5, 1, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1, filterMode = FilterMode.Point, useDynamicScale = false };
                if (!target.Create()) throw new InvalidOperationException("Float RT creation failed.");
                camera.targetTexture = target;
                readback = new Texture2D(5, 1, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, enableInstancing = false };
                wrapper.SetActive(true);
                foreach (var renderer in renderers)
                {
                    var sample = new Sample { rig = rig, rendererPath = AnimationUtility.CalculateTransformPath(renderer.transform, clone.transform),
                        rootBonePath = renderer.rootBone == null ? "<null>" : AnimationUtility.CalculateTransformPath(renderer.rootBone, clone.transform),
                        markerTag = report.samples.Count + 1 };
                    report.samples.Add(sample);
                    if (renderer.sharedMesh == null || renderer.rootBone == null || renderer.sharedMesh.subMeshCount < 1 || renderer.sharedMaterials.Length < 1)
                        throw new InvalidOperationException("SMR mesh/rootBone/material slots missing.");
                    sample.vertexCount = renderer.sharedMesh.vertexCount;
                    sample.subMeshCount = renderer.sharedMesh.subMeshCount;
                    for (int s = 0; s < sample.subMeshCount; s++)
                        if (renderer.sharedMesh.GetTopology(s) != MeshTopology.Triangles || renderer.sharedMesh.GetIndexCount(s) < 3)
                            throw new InvalidOperationException("All submeshes must contain triangle primitives.");
                    renderer.gameObject.layer = 29;
                    renderer.enabled = true;
                    renderer.forceRenderingOff = false;
                    renderer.updateWhenOffscreen = true;
                    renderer.forceMatrixRecalculationPerRender = true;
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                    renderer.SetPropertyBlock(null);
                    material.SetFloat("_ProbeTag", sample.markerTag);
                    Bounds bounds = renderer.bounds;
                    if (!Finite(bounds.center) || !Finite(bounds.size) || bounds.size.sqrMagnitude <= 0 || bounds.extents.magnitude > 100)
                        throw new InvalidOperationException("Native origin bounds unavailable or outside diagnostic finite range.");
                    camera.transform.SetPositionAndRotation(bounds.center - Vector3.forward * (bounds.extents.magnitude * 12 + 2), Quaternion.identity);
                    if (!GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), bounds))
                        throw new InvalidOperationException("Native renderer bounds outside diagnostic camera.");
                    // 2回の有限warmupでshader/skin初回drawを分離。再試行でtag欠落を隠さない。
                    camera.Render(); camera.Render();
                    sample.frameBefore = Time.frameCount;
                    sample.before = Snapshot(renderer);
                    camera.Render();
                    sample.after = Snapshot(renderer);
                    sample.frameAfter = Time.frameCount;
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, 5, 1), 0, 0, false);
                    readback.Apply(false, false);
                    Color[] pixels = readback.GetPixels();
                    Color marker = pixels[4];
                    sample.marker = new[] { marker.r, marker.g, marker.b, marker.a };
                    if (Mathf.Abs(marker.r - sample.markerTag) > .001f || Mathf.Abs(marker.g - 123.25f) > .001f ||
                        Mathf.Abs(marker.b + 17.5f) > .001f || Mathf.Abs(marker.a - 1) > .001f)
                    { sample.status = "FailedDraw"; sample.reason = "Draw marker missing or overwritten; no matrix comparison."; }
                    else
                    {
                        Matrix4x4 gpu = Matrix4x4.zero;
                        for (int col = 0; col < 4; col++) gpu.SetColumn(col, new Vector4(pixels[col].r, pixels[col].g, pixels[col].b, pixels[col].a));
                        sample.gpuMatrix = Flatten(gpu);
                        sample.cpuStable = Delta(sample.before.transform, sample.after.transform) == 0 && Delta(sample.before.renderer, sample.after.renderer) == 0 &&
                            Delta(sample.before.rootBone, sample.after.rootBone) == 0 && sample.frameBefore == sample.frameAfter;
                        if (!sample.cpuStable || sample.gpuMatrix.Any(x => !Finite(x)) || sample.gpuMatrix.All(x => x == 0) ||
                            sample.before.transform.Concat(sample.before.renderer).Concat(sample.before.rootBone).Any(x => !Finite(x)))
                        { sample.status = "FailedCollection"; sample.reason = "CPU pose/frame changed or GPU matrix is non-finite."; }
                        else
                        {
                            sample.deltaTransform = Delta(sample.gpuMatrix, sample.before.transform);
                            sample.deltaRenderer = Delta(sample.gpuMatrix, sample.before.renderer);
                            sample.deltaRootBone = Delta(sample.gpuMatrix, sample.before.rootBone);
                            sample.status = "Collected";
                        }
                    }
                    renderer.gameObject.layer = 28;
                }
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (wrapper != null) UObject.DestroyImmediate(wrapper);
                if (material != null) UObject.DestroyImmediate(material);
                if (readback != null) UObject.DestroyImmediate(readback);
                if (target != null) { target.Release(); UObject.DestroyImmediate(target); }
            }
        }
        private static Cpu Snapshot(SkinnedMeshRenderer r) => new Cpu { transform = Flatten(r.transform.localToWorldMatrix), renderer = Flatten(r.localToWorldMatrix),
            rootBone = Flatten(r.rootBone.localToWorldMatrix), boundsCenter = r.bounds.center, boundsSize = r.bounds.size };
        private static float[] Flatten(Matrix4x4 matrix)
        {
            var values = new float[16];
            for (int row = 0; row < 4; row++) for (int col = 0; col < 4; col++) values[row * 4 + col] = matrix[row, col];
            return values;
        }
        private static float Delta(float[] a, float[] b)
        { float max = 0; for (int i = 0; i < 16; i++) max = Mathf.Max(max, Mathf.Abs(a[i] - b[i])); return max; }
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        private static bool Finite(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z);
        private static List<FileHash> HashInputs(IEnumerable<string> paths)
        {
            var result = new List<FileHash>();
            foreach (string assetPath in paths)
                foreach (string file in new[] { assetPath, assetPath + ".meta" })
                {
                    string full = Path.GetFullPath(Path.Combine(Application.dataPath, "..", file));
                    if (!File.Exists(full)) throw new FileNotFoundException("Input/hash file missing.", full);
                    using (var stream = File.OpenRead(full)) using (var sha = SHA256.Create())
                        result.Add(new FileHash { path = file, sha256 = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") });
                }
            return result;
        }
    }
}
#endif

