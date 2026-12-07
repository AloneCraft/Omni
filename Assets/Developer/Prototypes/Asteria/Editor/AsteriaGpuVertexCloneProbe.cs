#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using UObject = UnityEngine.Object;

namespace Omni.Asteria.Editor
{
    /// <summary>実Actorを変更せず、診断cloneの現在poseを別Cameraで観測します。</summary>
    [InitializeOnLoad]
    public static class AsteriaGpuVertexCloneProbe
    {
        private const string Stage = "TestResults/ChatConsolidation/20261026-163640/Execution02/RasterCloneReview/V4";
        private const int Width = 1024, ChunkTriangles = 120000, MaxTrianglesPerRenderer = 120000;
        private const float Tag = 137;
        private const double DeadlineSeconds = 60;
        private static readonly Stopwatch Watch = new Stopwatch();
        private static readonly object LogLock = new object();
        private static readonly List<string> Errors = new List<string>();
        private static string playGeneration = Guid.NewGuid().ToString("N");
        static AsteriaGpuVertexCloneProbe()
        {
            EditorApplication.playModeStateChanged += state =>
            { if (state == PlayModeStateChange.EnteredPlayMode) playGeneration = Guid.NewGuid().ToString("N"); };
        }
        [Serializable] private sealed class Report
        {
            public string status = "Unavailable", reason, unityVersion, graphicsApi, scene, scope, unityErrors, generation, runId, utc;
            public int frameBefore, frameAfter, processId, guardedSources, cubeTriangles, cubeDuplicateCorners;
            public bool cubeIdControl, allSourcesUnchanged;
            public float[] cubeGpuMatrix, cubeCpuMatrix, cubePositions;
            public int[] cubeVertexIds;
            public List<Observation> observations = new List<Observation>();
            public List<ActorRange> actorRanges = new List<ActorRange>();
        }
        [Serializable] private sealed class ActorRange
        { public string actor, interpretation; public float minAboveRoot, maxAboveRoot; }
        [Serializable] private sealed class Observation
        {
            public string actor, rendererEntityId, cloneEntityId, rootEntityId, meshEntityId, rootBoneEntityId, clipEntityId, nativeMatrixBasis, clip, sourceLease;
            public string rootPositionRaw, rootRotationRaw, rootScaleRaw, renderPosePositionRaw, renderPoseBasisRaw, sourcePositionFormat;
            public int triangles, vertexCount, verticesReferenced, verticesUnreferenced, duplicateCorners, submeshCount, sourcePositionStream, sourcePositionOffset, sourcePositionDimension, sourcePositionStride;
            public string[] boneEntityIds;
            public float[] gpuMatrix, rendererNative, rootBoneNative, cloneNative, min, max, worldRelativeMin, worldRelativeMax, positions;
            public int[] vertexIds;
            public float maxSourceDelta, minAboveRoot, maxAboveRoot;
            public double time, elapsed;
            public bool indicesMatch, duplicateValuesMatch, nativeMatricesStable, sourceUnchanged, cloneUntracked;
        }
        private sealed class Draw { public readonly Dictionary<int, Vector3> Vertices = new Dictionary<int, Vector3>(); public int Triangles, Duplicates; }
        private sealed class MeshInput { public Vector3[] Vertices; public int[][] Indices; public int Triangles; }

        /// <summary>固定コマンドから現在poseを取得します。元SMRとGraphを変更しません。</summary>
        public static string Run()
        {
            string id = Guid.NewGuid().ToString("N");
            var report = new Report { runId = id, generation = playGeneration, processId = Process.GetCurrentProcess().Id,
                utc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion, graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                scope = "separate native diagnostic clone; not original SMR, radial/BRG draw or proof of GPU skinning" };
            string output = Path.Combine(Stage, "clone-" + id + ".json");
            Directory.CreateDirectory(Stage);
            Camera camera = null; GameObject cameraObject = null, cube = null; Mesh cubeMesh = null;
            var materials = new List<Material>(); var guards = new List<Action>();
            RenderTexture target = null, oldActive = RenderTexture.active; Texture2D pixels = null;
            bool oldAsync = ShaderUtil.allowAsyncCompilation, subscribed = false;
            Watch.Restart(); lock (LogLock) Errors.Clear();
            try
            {
                if (!EditorApplication.isPlaying || EditorApplication.isPaused || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                    SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != AsteriaSceneBuilder.ScenePath ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 || !SystemInfo.supportsGeometryShaders ||
                    !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat) || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                    throw new InvalidOperationException("Requires unpaused sole Asteria Play, DX12, geometry shaders, ARGBFloat and RGBAFloat.");
                report.scene = "0x" + SceneManager.GetActiveScene().handle.GetRawData().ToString("X16"); report.frameBefore = Time.frameCount;
                Application.logMessageReceivedThreaded += OnLog; subscribed = true;
                ShaderUtil.allowAsyncCompilation = false;
                Shader shader = Shader.Find("Hidden/Omni/Diagnostics/SkinVertexRasterCandidate"), matrixShader = Shader.Find("Hidden/Omni/Diagnostics/SkinGpuObjectMatrix");
                if (shader == null || matrixShader == null || !shader.isSupported || !matrixShader.isSupported || ShaderUtil.ShaderHasError(shader) || ShaderUtil.ShaderHasError(matrixShader))
                    throw new InvalidOperationException("Diagnostic shader unavailable or has errors.");
                var streets = UObject.FindObjectsByType<AsteriaStreet>(FindObjectsInactive.Include);
                if (streets.Length != 1 || !streets[0].isActiveAndEnabled || !streets[0].Shown || streets[0].gameObject.scene.handle != SceneManager.GetActiveScene().handle)
                    throw new InvalidOperationException("One shown Street in active scene required.");
                var collection = Field(streets[0], "actorCollection"); var owners = (IDictionary)Field(collection, "owners");
                if (owners.Count != 14 || !owners.Contains("andr_0") || !owners.Contains("walker_0")) throw new InvalidOperationException("Expected 14 owners including selected actors.");
                foreach (DictionaryEntry entry in owners)
                {
                    var root = (GameObject)Field(entry.Value, "root"); var finite = root != null ? root.GetComponent<L.FiniteSkinnedPresentation>() : null;
                    var logical = root != null ? root.GetComponent<L.Transform>() : null;
                    if (root == null || finite == null || logical == null) throw new InvalidOperationException("Actor owner missing root/finite/logical.");
                    var ownedSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    if (ownedSkins.Length == 0) throw new InvalidOperationException("Actor has no SMR.");
                    foreach (var skin in ownedSkins) guards.Add(AsteriaSkinDiagnosticCloneScope.CreateGuard(skin, finite, logical));
                }
                report.guardedSources = guards.Count;
                int layer = FindEmptyLayer(); if (layer < 0) throw new InvalidOperationException("No renderer-free diagnostic layer.");
                cameraObject = new GameObject("AsteriaGpuVertexCloneCamera") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(cameraObject, SceneManager.GetActiveScene());
                camera = cameraObject.AddComponent<Camera>(); camera.enabled = false; camera.scene = SceneManager.GetActiveScene();
                camera.cullingMask = 1 << layer; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.clear;
                camera.allowHDR = false; camera.allowMSAA = false; camera.useOcclusionCulling = false; camera.nearClipPlane = .01f; camera.farClipPlane = 10000;
                target = new RenderTexture(Width, (ChunkTriangles * 3 + Width - 1) / Width, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                    { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1, filterMode = FilterMode.Point };
                if (!target.Create()) throw new InvalidOperationException("Float target unavailable.");
                pixels = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
                cube = new GameObject("AsteriaGpuVertexIdControl") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
                SceneManager.MoveGameObjectToScene(cube, SceneManager.GetActiveScene()); cubeMesh = CubeMesh();
                cube.AddComponent<MeshFilter>().sharedMesh = cubeMesh; var cubeRenderer = cube.AddComponent<MeshRenderer>();
                var cubeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave }; materials.Add(cubeMaterial); cubeRenderer.sharedMaterial = cubeMaterial;
                PositionCamera(camera, cubeRenderer.bounds);
                MeshInput cubeInput = SnapshotMesh(cubeMesh);
                Draw control = Capture(camera, cubeRenderer, cubeMesh, cubeInput, shader, target, pixels, materials, null);
                foreach (var entry in control.Vertices) if ((entry.Value - cubeInput.Vertices[entry.Key]).sqrMagnitude > 1e-10f)
                    throw new InvalidOperationException("Cube GPU position and known ID mismatch.");
                if (control.Vertices.Count != 8 || control.Triangles != 12) throw new InvalidOperationException("Cube index/coverage incomplete.");
                var cubeIds = new List<int>(control.Vertices.Keys); cubeIds.Sort(); report.cubeVertexIds = cubeIds.ToArray();
                report.cubePositions = new float[cubeIds.Count * 3]; report.cubeTriangles = control.Triangles; report.cubeDuplicateCorners = control.Duplicates;
                for (int i = 0; i < cubeIds.Count; i++)
                {
                    Vector3 p = control.Vertices[cubeIds[i]];
                    report.cubePositions[i * 3] = p.x; report.cubePositions[i * 3 + 1] = p.y; report.cubePositions[i * 3 + 2] = p.z;
                }
                Matrix4x4 cubeGpu = CaptureMatrix(camera, cubeRenderer, cubeMesh, shader, matrixShader, materials, null), cubeCpu = cubeRenderer.localToWorldMatrix;
                report.cubeGpuMatrix = Flatten(cubeGpu); report.cubeCpuMatrix = Flatten(cubeCpu);
                if (Delta(cubeGpu, cubeCpu) > 1e-4f) throw new InvalidOperationException("Cube GPU/CPU matrix mismatch.");
                report.cubeIdControl = true; cube.SetActive(false);
                var site = (Transform)Field(collection, "site");
                if (site == null || !L.RenderPose.TryResolve(site, out L.RenderPose sitePose) || !sitePose.PrecisionGuaranteed ||
                    !sitePose.Basis.M01.TryToFloat(out float ux) || !sitePose.Basis.M11.TryToFloat(out float uy) || !sitePose.Basis.M21.TryToFloat(out float uz))
                    throw new InvalidOperationException("Site world up unavailable.");
                Vector3 up = new Vector3(ux, uy, uz);
                if (!Finite(up.x) || !Finite(up.y) || !Finite(up.z) || up.sqrMagnitude < 1e-10f) throw new InvalidOperationException("Site up invalid.");
                up.Normalize();
                foreach (string key in new[] { "andr_0", "walker_0" })
                {
                    var root = (GameObject)Field(owners[key], "root"); var skins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    if (skins.Length == 0) throw new InvalidOperationException("Selected actor has no SMR.");
                    bool matrixKnown = true;
                    var range = new ActorRange { actor = key, interpretation = "clone input along Site up relative to actor root; floor and original draw unverified",
                        minAboveRoot = float.PositiveInfinity, maxAboveRoot = float.NegativeInfinity };
                    foreach (var skin in skins)
                    {
                        Observation sample = CollectActor(key, owners[key], skin, up, camera, layer, shader, matrixShader, target, pixels, materials);
                        report.observations.Add(sample);
                        matrixKnown &= !sample.nativeMatrixBasis.StartsWith("Unavailable", StringComparison.Ordinal);
                        range.minAboveRoot = Mathf.Min(range.minAboveRoot, sample.minAboveRoot); range.maxAboveRoot = Mathf.Max(range.maxAboveRoot, sample.maxAboveRoot);
                    }
                    if (matrixKnown) report.actorRanges.Add(range);
                }
                if (!L.RenderPose.TryResolve(site, out L.RenderPose siteEnd) || !siteEnd.PrecisionGuaranteed ||
                    !sitePose.Position.Equals(siteEnd.Position) || !sitePose.Basis.Equals(siteEnd.Basis)) throw new InvalidOperationException("Site pose changed during diagnostic.");
                report.frameAfter = Time.frameCount;
                if (report.frameBefore != report.frameAfter || SceneManager.sceneCount != 1 ||
                    "0x" + SceneManager.GetActiveScene().handle.GetRawData().ToString("X16") != report.scene) throw new InvalidOperationException("Frame or scene generation changed.");
                CheckBudget();
                bool known = true; foreach (var x in report.observations) if (x.nativeMatrixBasis.StartsWith("Unavailable", StringComparison.Ordinal)) known = false;
                report.status = known ? "Collected" : "Unavailable";
                report.reason = "Clone draw collected only; original SMR draw, GPU skin computation, platform acceptance and floor/feet remain unproven.";
            }
            catch (SkinDiagnosticSafetyInvariantException e) { report.status = "Failed"; report.reason = e.ToString(); }
            catch (Exception e) { report.reason = e.ToString(); }
            finally
            {
                void Cleanup(string name, Action action)
                {
                    try { action(); }
                    catch (Exception e) { report.status = "Failed"; report.reason += " | " + name + " cleanup failed: " + e; }
                }
                Cleanup("frame", () => report.frameAfter = Time.frameCount);
                Cleanup("cube", () => { if (cube != null) UObject.DestroyImmediate(cube); });
                Cleanup("camera", () => { if (cameraObject != null) UObject.DestroyImmediate(cameraObject); });
                Cleanup("mesh", () => { if (cubeMesh != null) UObject.DestroyImmediate(cubeMesh); });
                foreach (var material in materials) Cleanup("material", () => { if (material != null) UObject.DestroyImmediate(material); });
                Cleanup("pixels", () => { if (pixels != null) UObject.DestroyImmediate(pixels); });
                Cleanup("target release", () => { if (target != null) target.Release(); });
                Cleanup("target destroy", () => { if (target != null) UObject.DestroyImmediate(target); });
                Cleanup("active render texture", () => RenderTexture.active = oldActive);
                Cleanup("shader async compilation", () => ShaderUtil.allowAsyncCompilation = oldAsync);
                foreach (Action guard in guards)
                    try { guard(); } catch (Exception e) { report.status = "Failed"; report.reason += " | source state changed: " + e; }
                report.allSourcesUnchanged = guards.Count > 0 && report.status != "Failed";
                Watch.Stop(); if (subscribed) Application.logMessageReceivedThreaded -= OnLog;
                lock (LogLock) if (Errors.Count > 0) { report.status = "Failed"; report.unityErrors = string.Join("\n", Errors); }
                File.WriteAllText(output, JsonUtility.ToJson(report, true));
            }
            return report.status + ": " + output + "\n" + report.reason;
        }

        private static Observation CollectActor(string key, object owner, SkinnedMeshRenderer source, Vector3 up, Camera camera, int layer,
            Shader shader, Shader matrixShader, RenderTexture target, Texture2D pixels, List<Material> materials)
        {
            var root = (GameObject)Field(owner, "root"); var graph = (PlayableGraph)Field(owner, "graph");
            var playable = (AnimationClipPlayable)Field(owner, "playable"); var clip = (AnimationClip)Field(owner, "current");
            var logical = root != null ? root.GetComponent<L.Transform>() : null;
            var finite = root != null ? root.GetComponent<L.FiniteSkinnedPresentation>() : null;
            if (root == null || source == null || source.sharedMesh == null || source.rootBone == null || !graph.IsValid() || !playable.IsValid() ||
                clip == null || logical == null || finite == null || !finite.IsReady ||
                !logical.TryGetWorldTrs(out L.Position3 raw, out L.Quaternion rot, out L.Vector3 scale) ||
                !L.RenderPose.TryResolve(source.transform, out L.RenderPose renderPose) || !renderPose.PrecisionGuaranteed)
                throw new InvalidOperationException("Selected actor/skin/graph/raw unavailable.");
            Mesh mesh = source.sharedMesh; MeshInput input = SnapshotMesh(mesh); int materialStart = materials.Count;
            Matrix4x4 rootBoneMatrix = source.rootBone.localToWorldMatrix, sourceMatrix = source.localToWorldMatrix;
            double time = playable.GetTime(), elapsed = (double)Field(owner, "elapsed");
            var boneIds = new string[source.bones.Length]; for (int i = 0; i < boneIds.Length; i++) boneIds[i] = Id(source.bones[i]);
            Material[] initial = SelectMaterials(mesh.subMeshCount, 0, shader, materials);
            try
            {
                using (var scope = new AsteriaSkinDiagnosticCloneScope(source, finite, logical, layer, initial))
                {
                    SkinnedMeshRenderer clone = scope.Clone;
                    PositionCamera(camera, clone.bounds);
                    Draw draw = Capture(camera, clone, mesh, input, shader, target, pixels, materials, scope);
                    Matrix4x4 gpu = CaptureMatrix(camera, clone, mesh, shader, matrixShader, materials, scope);
                    scope.AssertCloneUntracked(); scope.AssertSourceUnchanged();
                    if (playable.GetTime() != time || (double)Field(owner, "elapsed") != elapsed ||
                        Delta(source.rootBone.localToWorldMatrix, rootBoneMatrix) > 1e-6f || Delta(source.localToWorldMatrix, sourceMatrix) > 1e-6f)
                        throw new InvalidOperationException("Source pose or matrices changed.");
                    float deltaRoot = Delta(gpu, rootBoneMatrix), deltaRenderer = Delta(gpu, sourceMatrix);
                    string basis = deltaRoot < 1e-4f && deltaRenderer >= 1e-4f ? "rootBone" :
                        deltaRenderer < 1e-4f && deltaRoot >= 1e-4f ? "renderer" : "Unavailable: ambiguous or neither";
                    Vector3 min = Positive(), max = Negative(), worldMin = Positive(), worldMax = Negative();
                    float minHeight = float.PositiveInfinity, maxHeight = float.NegativeInfinity, sourceDelta = 0;
                    var keys = new List<int>(draw.Vertices.Keys); keys.Sort(); var positions = new float[keys.Count * 3];
                    for (int i = 0; i < keys.Count; i++)
                    {
                        int vertex = keys[i]; Vector3 p = draw.Vertices[vertex], original = input.Vertices[vertex];
                        if (!Finite(original.x) || !Finite(original.y) || !Finite(original.z)) throw new InvalidOperationException("Nonfinite source vertex.");
                        min = Vector3.Min(min, p); max = Vector3.Max(max, p); sourceDelta = Mathf.Max(sourceDelta, (p - original).magnitude);
                        positions[i * 3] = p.x; positions[i * 3 + 1] = p.y; positions[i * 3 + 2] = p.z;
                        Vector3 world = gpu.MultiplyPoint3x4(p) - root.transform.position;
                        if (!Finite(world.x) || !Finite(world.y) || !Finite(world.z)) throw new InvalidOperationException("Nonfinite transformed clone vertex.");
                        worldMin = Vector3.Min(worldMin, world); worldMax = Vector3.Max(worldMax, world);
                        float height = Vector3.Dot(world, up); if (!Finite(height)) throw new InvalidOperationException("Nonfinite Site-up projection.");
                        minHeight = Mathf.Min(minHeight, height); maxHeight = Mathf.Max(maxHeight, height);
                    }
                    if (keys.Count == 0 || (max - min).sqrMagnitude <= 1e-10f) throw new InvalidOperationException("Clone vertex coverage or variation unavailable.");
                    int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position); if (stream < 0) throw new InvalidOperationException("Source Position metadata absent.");
                    return new Observation { actor = key, rendererEntityId = Id(source), cloneEntityId = Id(clone), sourceLease = scope.SourceLease, rootEntityId = Id(root), meshEntityId = Id(mesh),
                        rootBoneEntityId = Id(source.rootBone), clipEntityId = Id(clip), clip = clip.name, boneEntityIds = boneIds,
                        rootPositionRaw = Raw(raw.Value), rootRotationRaw = Raw(rot), rootScaleRaw = Raw(scale), renderPosePositionRaw = Raw(renderPose.Position.Value),
                        renderPoseBasisRaw = Raw(renderPose.Basis), triangles = draw.Triangles, vertexCount = mesh.vertexCount, verticesReferenced = keys.Count,
                        verticesUnreferenced = mesh.vertexCount - keys.Count, duplicateCorners = draw.Duplicates, submeshCount = mesh.subMeshCount,
                        sourcePositionStream = stream, sourcePositionOffset = mesh.GetVertexAttributeOffset(VertexAttribute.Position),
                        sourcePositionDimension = mesh.GetVertexAttributeDimension(VertexAttribute.Position), sourcePositionFormat = mesh.GetVertexAttributeFormat(VertexAttribute.Position).ToString(),
                        sourcePositionStride = mesh.GetVertexBufferStride(stream), nativeMatrixBasis = basis, indicesMatch = true, duplicateValuesMatch = true,
                        nativeMatricesStable = true, sourceUnchanged = true, cloneUntracked = true, time = time, elapsed = elapsed, maxSourceDelta = sourceDelta,
                        min = Array(min), max = Array(max), worldRelativeMin = basis.StartsWith("Unavailable", StringComparison.Ordinal) ? null : Array(worldMin),
                        worldRelativeMax = basis.StartsWith("Unavailable", StringComparison.Ordinal) ? null : Array(worldMax), minAboveRoot = minHeight, maxAboveRoot = maxHeight,
                        vertexIds = keys.ToArray(), positions = positions, gpuMatrix = Flatten(gpu), rendererNative = Flatten(sourceMatrix),
                        rootBoneNative = Flatten(rootBoneMatrix), cloneNative = Flatten(clone.localToWorldMatrix) };
                }
            }
            finally
            {
                for (int i = materials.Count - 1; i >= materialStart; i--) { if (materials[i] != null) UObject.DestroyImmediate(materials[i]); materials.RemoveAt(i); }
            }
        }

        private static MeshInput SnapshotMesh(Mesh mesh)
        {
            using (Mesh.MeshDataArray array = MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                Mesh.MeshData data = array[0];
                var input = new MeshInput { Indices = new int[data.subMeshCount][] };
                using (var positions = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
                { data.GetVertices(positions); input.Vertices = positions.ToArray(); }
                for (int sub = 0; sub < data.subMeshCount; sub++)
                {
                    SubMeshDescriptor descriptor = data.GetSubMesh(sub);
                    if (descriptor.topology != MeshTopology.Triangles || descriptor.baseVertex != 0 || descriptor.indexCount == 0 || descriptor.indexCount % 3 != 0)
                        throw new InvalidOperationException("Empty, non-triangle or non-zero baseVertex mesh is not calibrated.");
                    using (var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp))
                    { data.GetIndices(indices, sub, true); input.Indices[sub] = indices.ToArray(); }
                    input.Triangles += descriptor.indexCount / 3;
                }
                return input;
            }
        }
        private static Draw Capture(Camera camera, Renderer renderer, Mesh mesh, MeshInput input, Shader shader, RenderTexture target, Texture2D pixels, List<Material> materials, AsteriaSkinDiagnosticCloneScope scope)
        {
            if (mesh.subMeshCount == 0 || renderer.sharedMaterials.Length != mesh.subMeshCount)
                throw new InvalidOperationException("Exactly one material per submesh required.");
            if (input.Triangles <= 0 || input.Triangles > MaxTrianglesPerRenderer) throw new InvalidOperationException("Renderer triangle budget is unavailable: " + input.Triangles);
            var result = new Draw(); camera.targetTexture = target; camera.aspect = (float)target.width / target.height;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                int[] indices = input.Indices[sub];
                if (indices.Length == 0 || indices.Length % 3 != 0) throw new InvalidOperationException("Empty or incomplete triangle list.");
                Material[] assigned = SelectMaterials(mesh.subMeshCount, sub, shader, materials);
                renderer.sharedMaterials = assigned; Material selected = assigned[sub];
                int triangleCount = indices.Length / 3;
                for (int start = 0; start < triangleCount; start += ChunkTriangles)
                {
                    CheckBudget();
                    int count = Math.Min(ChunkTriangles, triangleCount - start);
                    selected.SetFloat("_PrimitiveBase", start); selected.SetFloat("_PrimitiveCount", count);
                    selected.SetFloat("_TargetWidth", target.width); selected.SetFloat("_TargetHeight", target.height); selected.SetFloat("_ProbeTag", Tag);
                    Color[] xyz = Render(camera, target, pixels, selected, 0, false, scope);
                    Color[] ids = Render(camera, target, pixels, selected, 1, false, scope);
                    Color[] coverage = Render(camera, target, pixels, selected, 2, true, scope);
                    if (renderer == null || !renderer.gameObject.activeInHierarchy || (renderer is SkinnedMeshRenderer skin && skin.sharedMesh != mesh))
                        throw new InvalidOperationException("Renderer or mesh changed during diagnostic");
                    var seen = new bool[count * 3];
                    for (int pixel = 0; pixel < ids.Length; pixel++)
                    {
                        Color id = ids[pixel], value = xyz[pixel], cover = coverage[pixel];
                        if (!Finite(id.r) || !Finite(id.g) || !Finite(id.b) || !Finite(id.a) ||
                            !Finite(value.r) || !Finite(value.g) || !Finite(value.b) || !Finite(value.a) ||
                            !Finite(cover.r) || !Finite(cover.g) || !Finite(cover.b) || !Finite(cover.a))
                            throw new InvalidOperationException("Nonfinite readback pixel.");
                        if (Mathf.Abs(id.a - Tag) > .001f)
                        {
                            if (Mathf.Abs(cover.r) > .001f || Mathf.Abs(value.a) > .001f) throw new InvalidOperationException("Unexpected pixel or missing ID marker.");
                            continue;
                        }
                        if (!Finite(id.r) || !Finite(id.g) || !Finite(id.b) || !Finite(value.r) || !Finite(value.g) || !Finite(value.b) ||
                            Mathf.Abs(value.a - 1) > .001f || Mathf.Abs(cover.r - 1) > .001f || Mathf.Abs(cover.g - 1) > .001f || Mathf.Abs(cover.b - 1) > .001f || Mathf.Abs(cover.a - 1) > .001f)
                            throw new InvalidOperationException("Nonfinite, missing or duplicate raster coverage.");
                        int vertex = Mathf.RoundToInt(id.r), primitive = Mathf.RoundToInt(id.g), corner = Mathf.RoundToInt(id.b);
                        if (id.r != vertex || id.g != primitive || id.b != corner || primitive < start || primitive >= start + count || corner < 0 || corner > 2 ||
                            vertex < 0 || vertex >= mesh.vertexCount || vertex != indices[primitive * 3 + corner])
                            throw new InvalidOperationException("SV_VertexID / primitive / corner does not match CPU index list.");
                        int index = (primitive - start) * 3 + corner;
                        if (seen[index]) throw new InvalidOperationException("Duplicate primitive/corner pixel.");
                        seen[index] = true;
                        var position = new Vector3(value.r, value.g, value.b);
                        if (result.Vertices.TryGetValue(vertex, out Vector3 previous))
                        {
                            result.Duplicates++;
                            if ((previous - position).sqrMagnitude > 1e-10f) throw new InvalidOperationException("Repeated vertex ID has inconsistent position.");
                        }
                        else result.Vertices.Add(vertex, position);
                    }
                    foreach (bool found in seen) if (!found) throw new InvalidOperationException("Missing indexed triangle corner.");
                }
                result.Triangles += triangleCount;
            }
            return result;
        }

        private static Color[] Render(Camera camera, RenderTexture target, Texture2D pixels, Material material, int mode, bool additive, AsteriaSkinDiagnosticCloneScope scope)
        {
            CheckBudget();
            material.SetFloat("_CaptureMode", mode); material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.Zero));
            camera.Render(); if (scope != null) { scope.AssertCloneUntracked(); scope.AssertSourceUnchanged(); } RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false); pixels.Apply(false, false);
            CheckBudget();
            return pixels.GetPixels();
        }
        private static void CheckBudget() { if (Watch.Elapsed.TotalSeconds > DeadlineSeconds) throw new InvalidOperationException("Finite camera-render budget exceeded"); }
        private static void OnLog(string message, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) lock (LogLock) Errors.Add(type + ": " + message + "\n" + stack); }
        private static Material[] SelectMaterials(int count, int selected, Shader shader, List<Material> allocations)
        {
            var values = new Material[count];
            for (int i = 0; i < count; i++)
            {
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, enableInstancing = false };
                material.SetFloat("_ProbeEnabled", i == selected ? 1 : 0); allocations.Add(material); values[i] = material;
            }
            return values;
        }
        private static Matrix4x4 CaptureMatrix(Camera camera, Renderer renderer, Mesh mesh, Shader offShader, Shader matrixShader, List<Material> allocations, AsteriaSkinDiagnosticCloneScope scope)
        {
            CheckBudget();
            Material[] assigned = SelectMaterials(mesh.subMeshCount, 0, offShader, allocations);
            var matrix = new Material(matrixShader) { hideFlags = HideFlags.HideAndDontSave, enableInstancing = false };
            matrix.SetFloat("_ProbeTag", Tag); allocations.Add(matrix); assigned[0] = matrix; renderer.sharedMaterials = assigned;
            RenderTexture oldTarget = camera.targetTexture, previousActive = RenderTexture.active; float oldAspect = camera.aspect;
            var rt = new RenderTexture(5, 1, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1 };
            var read = new Texture2D(5, 1, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                if (!rt.Create()) throw new InvalidOperationException("Matrix render target unavailable");
                camera.targetTexture = rt; camera.aspect = 5; camera.Render(); if (scope != null) { scope.AssertCloneUntracked(); scope.AssertSourceUnchanged(); } RenderTexture.active = rt;
                read.ReadPixels(new Rect(0,0,5,1),0,0,false); read.Apply(false,false); Color[] v = read.GetPixels();
                CheckBudget();
                if (Mathf.Abs(v[4].r-Tag)>.001f || Mathf.Abs(v[4].g-123.25f)>.001f || Mathf.Abs(v[4].b+17.5f)>.001f || Mathf.Abs(v[4].a-1)>.001f)
                    throw new InvalidOperationException("Matrix draw marker missing");
                Matrix4x4 result = Matrix4x4.zero;
                for (int i=0;i<4;i++) { if (!Finite(v[i].r)||!Finite(v[i].g)||!Finite(v[i].b)||!Finite(v[i].a)) throw new InvalidOperationException("Nonfinite GPU matrix"); result.SetColumn(i,new Vector4(v[i].r,v[i].g,v[i].b,v[i].a)); }
                return result;
            }
            finally { camera.targetTexture=oldTarget; camera.aspect=oldAspect; RenderTexture.active=previousActive; rt.Release(); UObject.DestroyImmediate(rt); UObject.DestroyImmediate(read); }
        }
        private static int FindEmptyLayer()
        {
            int used = 0;
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>()) if (r != null && r.gameObject.scene.IsValid() && r.gameObject.scene.isLoaded && r.gameObject.activeInHierarchy) used |= 1 << r.gameObject.layer;
            for (int i = 31; i >= 8; i--) if ((used & (1 << i)) == 0) return i;
            return -1;
        }
        private static void PositionCamera(Camera camera, Bounds b) { if (!Finite(b.center.x)||!Finite(b.center.y)||!Finite(b.center.z)||!Finite(b.extents.magnitude)) throw new InvalidOperationException("Nonfinite bounds"); camera.transform.SetPositionAndRotation(b.center - Vector3.forward * (b.extents.magnitude * 12 + 2), Quaternion.identity); }
        private static object Field(object value, string name) => (value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(value.GetType().FullName, name)).GetValue(value);
        private static string Id(UObject x) => "0x" + EntityId.ToULong(x.GetEntityId()).ToString("X16");
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        private static Vector3 Positive() => new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        private static Vector3 Negative() => new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        private static float[] Array(Vector3 v) => new[] { v.x, v.y, v.z };
        private sealed class RestorationException : Exception { public RestorationException(string message, Exception inner) : base(message, inner) { } }
        private static float Delta(Matrix4x4 a, Matrix4x4 b) { float m = 0; for (int i = 0; i < 16; i++) { if (!Finite(a[i]) || !Finite(b[i])) return float.PositiveInfinity; m = Mathf.Max(m, Mathf.Abs(a[i] - b[i])); } return m; }
        private static bool BonesMatch(Transform[] bones, Matrix4x4[] matrices)
        { for (int i = 0; i < bones.Length; i++) if (bones[i] == null || Delta(bones[i].localToWorldMatrix, matrices[i]) > 1e-6f) return false; return true; }
        private static float[] Flatten(Matrix4x4 m) { var a = new float[16]; for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) a[i * 4 + j] = m[i, j]; return a; }
        private static string Raw(L.Scalar v) => v.Raw.Limb0.ToString("X16") + ":" + v.Raw.Limb1.ToString("X16") + ":" + v.Raw.Limb2.ToString("X16");
        private static string Raw(L.RotationScalar v) => v.Raw.Limb0.ToString("X16") + ":" + v.Raw.Limb1.ToString("X16");
        private static string Raw(L.Vector3 v) => Raw(v.X) + "," + Raw(v.Y) + "," + Raw(v.Z);
        private static string Raw(L.Quaternion v) => Raw(v.X) + "," + Raw(v.Y) + "," + Raw(v.Z) + "," + Raw(v.W);
        private static string Raw(L.Matrix3x3 m) => Raw(m.M00)+","+Raw(m.M01)+","+Raw(m.M02)+";"+Raw(m.M10)+","+Raw(m.M11)+","+Raw(m.M12)+";"+Raw(m.M20)+","+Raw(m.M21)+","+Raw(m.M22);
        private static Mesh CubeMesh()
        {
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[] { new Vector3(-.5f,-.5f,-.5f),new Vector3(.5f,-.5f,-.5f),new Vector3(.5f,.5f,-.5f),new Vector3(-.5f,.5f,-.5f),
                new Vector3(-.5f,-.5f,.5f),new Vector3(.5f,-.5f,.5f),new Vector3(.5f,.5f,.5f),new Vector3(-.5f,.5f,.5f) };
            m.triangles = new[] { 0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,7,6,3,6,2,0,4,7,0,7,3,1,2,6,1,6,5 }; m.RecalculateBounds(); return m;
        }
    }
}
#endif
