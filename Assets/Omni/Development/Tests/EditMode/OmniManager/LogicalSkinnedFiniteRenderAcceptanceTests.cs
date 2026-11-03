using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Development.TestHarness;
using Omni.BatchRendering;
using Omni.TestSupport;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LogicalTransform = Omni.Logical.Transform;
using LogicalVector3 = Omni.Logical.Vector3;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 明示opt-inのSkinned有限描画を、原点・Asteria半径・巨大座標で実画像受入する候補です。
    /// Legacy未対応の旧4testsとは別に、動く画素・Logical移動・raw保持・Camera分離を要求します。
    /// AnchoredSiteはSite rawから派生したworld rawをScene-root actorへ与え、巨大Unity親を使いません。
    /// </summary>
    [TestFixture]
    public sealed class LogicalSkinnedFiniteRenderAcceptanceTests
    {
        private const string AssetRoot = "Assets/Omni/Development/LocalAssets/Fab/";
        private const string TempFolder = "Assets/Omni/Development/Tests/Temp/LogicalSkinnedFiniteAcceptance";
        private const int RigLayer = 30;
        private const int ControlLayer = 31;
        private const int BakedLayer = 29;
        private const int Width = 640;
        private const int Height = 360;
        private const int MinimumObjectPixels = 200;
        private const int MinimumAnimationPixels = 100;
        private const float MinimumShiftPixels = 5f;

        private sealed class Spec
        {
            public string Model;
            public string Clip;
            public float Distance;
            public float Height;
        }

        private static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
        {
            ["Mech"] = new Spec
            {
                Model = AssetRoot + "Mech/SK_MPMECH_LOD0.fbx",
                Clip = AssetRoot + "Mech/MM_Walk_InPlace_ANIM.fbx",
                Distance = 14f,
                Height = 2f,
            },
            ["Android"] = new Spec
            {
                Model = AssetRoot + "Android/SKM_Robot3_Full.fbx",
                Clip = AssetRoot + "Android/MM_Walk_InPlace.fbx",
                Distance = 5f,
                Height = 1f,
            },
        };

        private static readonly string[] Coordinates = { "0", "6500000", "1e12" };

        // run-editmode-tests のフィルターは引数付きの名前を受け付けないので、組み合わせごとにメソッドを分ける。
        [UnityTest, Timeout(300000)] public IEnumerator Mech_Legacy() => Run("Mech", "Legacy");
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy() => Run("Android", "Legacy");

        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_AnchoredSite() => Run("Android", "Legacy", true);
        [UnityTest, Timeout(300000)] public IEnumerator Mech_Legacy_AnchoredSite() => Run("Mech", "Legacy", true);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_MultipleCamera() => Run("Android", "Legacy", false, true);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_GeometryScale1178() => Run("Android", "Legacy", false, false, true);

        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical1_Geometry09901() => Run("Android", "Legacy", false, false, false, "1", 0.9901f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical2_Geometry1() => Run("Android", "Legacy", false, false, false, "2", 1f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical2_Geometry1178() => Run("Android", "Legacy", false, false, false, "2", 1.178f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical2_Geometry09901() => Run("Android", "Legacy", false, false, false, "2", 0.9901f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical05_Geometry1() => Run("Android", "Legacy", false, false, false, "0.5", 1f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical05_Geometry1178() => Run("Android", "Legacy", false, false, false, "0.5", 1.178f);
        [UnityTest, Timeout(300000)] public IEnumerator Android_Legacy_Logical05_Geometry09901() => Run("Android", "Legacy", false, false, false, "0.5", 0.9901f);

        // normal-only因果診断。通常caseと同じ閾値/fixtureを使い、Modeだけ明示します。
        [UnityTest, Explicit("Normal-only causal diagnostic; select this exact case"), Timeout(300000)] public IEnumerator Android_Legacy_NormalCaptureOnly() => Run("Android", "Legacy", normalMode: SkinSsaoNormalCausalDiagnostic.Mode.CaptureOnly);
        [UnityTest, Explicit("Normal-only causal diagnostic; select this exact case"), Timeout(300000)] public IEnumerator Android_Legacy_NormalCopyFinite() => Run("Android", "Legacy", normalMode: SkinSsaoNormalCausalDiagnostic.Mode.CopyFinite);
        [UnityTest, Explicit("Normal-only causal diagnostic; select this exact case"), Timeout(300000)] public IEnumerator Mech_Legacy_NormalCaptureOnly() => Run("Mech", "Legacy", normalMode: SkinSsaoNormalCausalDiagnostic.Mode.CaptureOnly);
        [UnityTest, Explicit("Normal-only causal diagnostic; select this exact case"), Timeout(300000)] public IEnumerator Mech_Legacy_NormalCopyFinite() => Run("Mech", "Legacy", normalMode: SkinSsaoNormalCausalDiagnostic.Mode.CopyFinite);

        private static IEnumerator Run(string rigName, string backend, bool anchoredSite = false, bool secondView = false, bool scaledGeometry = false, string logicalScale = "1", float geometryScale = 1f, SkinSsaoNormalCausalDiagnostic.Mode normalMode = SkinSsaoNormalCausalDiagnostic.Mode.Off)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False, "未保存の Scene があります。終了後に元の Scene を復元できません。");
            }
            SceneSetup[] sceneSetup = EditorSceneManager.GetSceneManagerSetup();
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Fail("GPU が無い環境（-nographics）では実描画テストを実行できません。");
            }

            Spec spec = Specs[rigName];
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(spec.Model);
            AnimationClip source = LoadClip(spec.Clip);
            if (model == null || source == null)
            {
                Assert.Fail("ローカルの Fab 資産がありません（G:\\Fab から " + AssetRoot + " へコピーします）: " + spec.Model);
            }

            string runDirectory = Path.GetFullPath(Path.Combine("TestResults", "LogicalSkinnedFiniteAcceptance",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + rigName + "-" + backend));
            Directory.CreateDirectory(runDirectory);
            bool tempFolderExisted = Directory.Exists(Path.GetFullPath(TempFolder));
            var pathsBefore = new HashSet<string>(AssetDatabase.GetAllAssetPaths(), StringComparer.Ordinal);
            var ownedAssets = new List<OwnedDiagnosticAsset>();
            Directory.CreateDirectory(Path.GetFullPath(TempFolder));
            AssetDatabase.ImportAsset(TempFolder, ImportAssetOptions.ForceSynchronousImport);
            string materialPath = TempFolder + "/Unlit_" + rigName + "_" + backend + ".mat";
            Assert.That(File.Exists(materialPath), Is.False, "既存の受入資産を上書きしません: " + materialPath);
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "LogicalSkinnedUnlit" };
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Cull", (float)CullMode.Off);
            AssetDatabase.CreateAsset(material, materialPath);
            string materialGuid = AssetDatabase.AssetPathToGUID(materialPath);
            string brgMaterialPath = "Assets/Radial/BRG/Materials/" + materialGuid + "_BRG.mat";
            ownedAssets.Add(new OwnedDiagnosticAsset { path = materialPath, createdGuid = materialGuid });

            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            ShaderUtil.allowAsyncCompilation = false;
            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialLoadedScenesScope scope = null;
            PlayableGraph graph = default;
            AnimationClip reboundClip = null;
            RenderTexture target = null;
            Texture2D readback = null;
            var failures = new List<string>();
            bool causalAvailable = false;
            var log = new List<string>();
            var unexpectedLogs = new List<string>();
            var colorProbeLog = new List<string>();
            // Unity AI Assistant の relay（このテストと無関係。batch で「プロセスが終了した」エラーを出す）以外のエラーは、自分で集めて失敗にする。
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                unexpectedLogs.Add(type + ": " + condition);
            }
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += OnLog;
            RadialSceneBatchBackendMode previousMode = RadialBatchRendererRegistry.Mode;
            try
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var cameraObject = new GameObject("SkinnedLogicalCamera");
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.fieldOfView = 40f;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 1000f;
                camera.aspect = (float)Width / Height;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                LogicalTransform cameraLogical = cameraObject.AddComponent<LogicalTransform>();
                RadialCamera radial = cameraObject.AddComponent<RadialCamera>();
                radial.nearClip = LogicalTestValues.Scalar("0.03");     // デモ（CosmicScale・FarLogicalVfx）と同じ

                var rootObject = new GameObject("SkinnedLogicalRoot");
                LogicalTransform rootLogical = rootObject.AddComponent<LogicalTransform>();
                rootLogical.LocalScale = LogicalTestValues.Vector(logicalScale, logicalScale, logicalScale);
                var controlRoot = new GameObject("FiniteControlLogicalRoot");
                LogicalTransform controlLogical = controlRoot.AddComponent<LogicalTransform>();
                LogicalTransform siteLogical = null;
                if (anchoredSite)
                {
                    siteLogical = new GameObject("FiniteAcceptanceSiteAnchor").AddComponent<LogicalTransform>();
                    Assert.That(Omni.Logical.Quaternion.TryFromFloat4(0f, Mathf.Sin(0.185f), 0f,
                        Mathf.Cos(0.185f), out Omni.Logical.Quaternion siteRotation), Is.True);
                    siteLogical.LocalRotation = siteRotation;
                    rootLogical.LocalRotation = siteRotation;
                }
                void PlaceActor(in LogicalVector3 position)
                {
                    Place(rootLogical, position);
                    Place(controlLogical, position);
                }
                LogicalVector3 ResolveActorPosition(string coordinate)
                {
                    LogicalVector3 anchorPosition = LogicalTestValues.Vector(coordinate, "0", "0");
                    if (siteLogical == null) return anchorPosition;
                    Place(siteLogical, anchorPosition);
                    Assert.That(siteLogical.TryGetWorldAffine(out Omni.Logical.Position3 world,
                        out Omni.Logical.Matrix3x3 basis), Is.True);
                    Assert.That(Omni.Logical.Matrix3x3.TryMultiplyVector(basis, LogicalTestValues.Vector("3", "0", "2"),
                        out LogicalVector3 offset), Is.True);
                    Assert.That(Omni.Logical.Position3.TryAdd(world, offset, out Omni.Logical.Position3 actorPosition), Is.True);
                    return actorPosition.Value;
                }
                Camera otherCamera = null;
                LogicalTransform otherLogical = null;
                if (secondView)
                {
                    GameObject other = UnityEngine.Object.Instantiate(cameraObject);
                    other.name = "FiniteAcceptanceSecondCamera";
                    otherCamera = other.GetComponent<Camera>();
                    otherLogical = other.GetComponent<LogicalTransform>();
                }
                GameObject instance = UnityEngine.Object.Instantiate(model);
                GameObject geometryAnchor = null;
                if (scaledGeometry || geometryScale != 1f)
                {
                    // 1.178倍の単一祖先を加え、モデルと骨の間の相対階層を変更しません。
                    geometryAnchor = new GameObject("FiniteAcceptanceGeometryScale1178");
                    geometryAnchor.transform.SetParent(rootObject.transform, false);
                    geometryAnchor.transform.localScale = Vector3.one * (scaledGeometry ? 1.178f : geometryScale);
                    instance.transform.SetParent(geometryAnchor.transform, false);
                }
                else instance.transform.SetParent(rootObject.transform, false);
                foreach (UnityEngine.Transform t in instance.GetComponentsInChildren<UnityEngine.Transform>(true)) t.gameObject.layer = RigLayer;

                // 対照: ふつうの MeshRenderer（立方体）を同じ親・同じ材質で置く。これも描かれないなら、問題はスキンメッシュ固有ではない。
                GameObject control = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(control.GetComponent<Collider>());
                control.GetComponent<MeshRenderer>().sharedMaterial = material;
                control.transform.SetParent(controlRoot.transform, false);
                control.transform.localPosition = new Vector3(0f, spec.Height * 0.5f, 0f);
                control.transform.localScale = Vector3.one * (spec.Distance * 0.15f);
                control.layer = ControlLayer;
                SkinnedMeshRenderer[] renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(0), "SkinnedMeshRenderer がありません");
                if (geometryAnchor != null)
                {
                    Assert.That(geometryAnchor.transform.localScale, Is.EqualTo(Vector3.one * (scaledGeometry ? 1.178f : geometryScale)));
                    Assert.That(renderers.All(r => r.rootBone != null && r.rootBone.IsChildOf(geometryAnchor.transform)), Is.True,
                        "全rootBoneが1.178倍の同一Geometry祖先を共有する必要があります。");
                    log.Add("geometryAncestorScale=" + geometryAnchor.transform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture) + " source=" + spec.Model + " rendererCount=" + renderers.Length);
                }
                foreach (SkinnedMeshRenderer renderer in renderers)
                {
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                    renderer.updateWhenOffscreen = true;
                    renderer.forceMatrixRecalculationPerRender = true;
                }

                // 骨格の根は、クリップの先頭の名前から探す（Robot 3 は部位ごとの SkinnedMeshRenderer の rootBone が根ではない）。
                string skeletonName = AnimationUtility.GetCurveBindings(source).First().path.Split('/')[0];
                Transform rootBone = FindDeep(instance.transform, skeletonName)
                    ?? renderers.Select(r => r.rootBone).FirstOrDefault(b => b != null) ?? instance.transform;
                Transform animatorRoot = rootBone.parent != null ? rootBone.parent : rootBone;
                var animator = animatorRoot.gameObject.AddComponent<Animator>();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                AnimationClip clip = RebindClip(source, animatorRoot, rootBone, out string bindReport);
                reboundClip = clip;
                void ShowOnly(bool rig, bool cube)
                {
                    // Renderer の状態（forceRenderingOff・SetActive）は Radial の登録と干渉するので触らず、カメラの Culling Mask で見せる物を選ぶ。
                    camera.cullingMask = (rig ? 1 << RigLayer : 0) | (cube ? 1 << ControlLayer : 0);
                }
                ShowOnly(true, false);
                log.Add("clip " + clip.length.ToString("0.00") + "s bindings=" + bindReport + " bones=" + renderers.Sum(r => r.bones.Length) +
                        " animatorOn=" + animatorRoot.name + " rootBone=" + rootBone.name);

                graph = PlayableGraph.Create("LogicalSkinnedFiniteAcceptance");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
                AnimationPlayableOutput.Create(graph, "Animation", animator).SetSourcePlayable(playable);
                double tStart = 0.0, tSwing = clip.length * 0.25;
                void Pose(double time)
                {
                    playable.SetTime(time); graph.Evaluate();
                    if (geometryAnchor != null && geometryAnchor.transform.localScale != Vector3.one * (scaledGeometry ? 1.178f : geometryScale))
                        throw new InvalidOperationException("AnimationがGeometry祖先の1.178倍を変更しました。");
                }

                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                readback = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
                SkinSsaoTextureProbe textureProbe = null;
                var textureTickets = new List<SkinSsaoTextureProbe.Ticket>();
                double texturePoseTime = 0;
                // 診断は本試験の実 source のみを読む。結果は assertion の前に保存する。
                string diagnosticPath = Path.Combine(runDirectory, "native-skin-contract-diagnostics.txt");
                string PathResult(UnityEngine.Transform leaf)
                {
                    int depth = 0;
                    for (UnityEngine.Transform current = leaf; current != null; current = current.parent)
                    {
                        if (++depth > 256) return "depth>256 at=" + current.name;
                        UnityEngine.Vector3 s = current.localScale;
                        UnityEngine.Quaternion q = current.localRotation;
                        if (!float.IsFinite(s.x) || s.x <= 0f || s.x != s.y || s.x != s.z ||
                            !float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z) || !float.IsFinite(q.w))
                            return "reject depth=" + depth + " transform=" + current.name + " id=" + current.GetEntityId() +
                                " scale=" + s.ToString("R") + " rotation=" + q.ToString("R");
                        if (current == rootObject.transform) return "ok depth=" + depth;
                    }
                    return "reject owner-not-reached leaf=" + (leaf == null ? "null" : leaf.name);
                }
                void RecordGuard(string label)
                {
                    var lines = new List<string>();
                    lines.Add("guard label=" + label + " frame=" + Time.frameCount + " backend=" + SystemInfo.graphicsDeviceType +
                        " rootNativeScale=" + rootObject.transform.localScale.ToString("R") + " logicalScale=" + rootLogical.LocalScale);
                    foreach (SkinnedMeshRenderer r in renderers)
                    {
                        UnityEngine.Transform[] bones = r.bones;
                        int rejected = 0;
                        lines.Add("renderer=" + r.name + " id=" + r.GetEntityId() + " rootBone=" +
                            (r.rootBone == null ? "null" : r.rootBone.name) + " rootPath=" + PathResult(r.rootBone));
                        foreach (UnityEngine.Transform bone in bones)
                        {
                            string result = PathResult(bone);
                            if (!result.StartsWith("ok ", StringComparison.Ordinal))
                            {
                                rejected++;
                                lines.Add("bone=" + (bone == null ? "null" : bone.name) + " " + result);
                            }
                        }
                        lines.Add("boneCount=" + bones.Length + " rejected=" + rejected);
                    }
                    File.AppendAllLines(diagnosticPath, lines);
                }
                Color32[] Shoot(string label)
                {
                    bool observeTexture = textureProbe != null && label != null &&
                        (label.StartsWith(rigName + "_origin_native_", StringComparison.Ordinal) ||
                         label.StartsWith(rigName + "_origin_finite_", StringComparison.Ordinal)) &&
                        !label.Contains("_background_");
                    SkinSsaoTextureProbe.Ticket textureTicket = null;
                    if (observeTexture)
                    {
                        textureTicket = textureProbe.Arm(label, rigName, spec.Clip, texturePoseTime);
                        textureTickets.Add(textureTicket);
                    }
                    if (label != null && (label.EndsWith("_t0", StringComparison.Ordinal) ||
                        label.EndsWith("_t1", StringComparison.Ordinal))) RecordGuard(label);
                    camera.targetTexture = target;
                    try { camera.Render(); }
                    finally { textureProbe?.EndRender(textureTicket); }
                    RenderTexture previous = RenderTexture.active;
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    readback.Apply();
                    RenderTexture.active = previous;
                    if (label != null)
                    {
                        File.WriteAllBytes(Path.Combine(runDirectory, label + ".png"), readback.EncodeToPNG());
                    }
                    return readback.GetPixels32();
                }

                // 標準（Radial へ切り替える前）の描画: 骨格を動かす前（束縛姿勢）と、歩きの姿勢の絵。
                // ここで歩きの姿勢が絵に出ないなら、原因は Radial ではなく Edit Mode のスキニング更新（または骨格の対応）。
                float viewScale = float.Parse(logicalScale, System.Globalization.CultureInfo.InvariantCulture);
                string heightText = (spec.Height * viewScale).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string distanceText = (-spec.Distance * viewScale).ToString(System.Globalization.CultureInfo.InvariantCulture);
                PlaceActor(LogicalTestValues.Vector("0", "0", "0"));
                Place(cameraLogical, LogicalTestValues.Vector("0", heightText, distanceText));
                yield return Settle(4);
                Color32[] standardBind = Shoot(rigName + "_standard_bind");
                Pose(tStart);
                yield return Settle(4);
                Color32[] standardT0 = Shoot(rigName + "_standard_t0");
                Pose(tSwing);
                yield return Settle(4);
                Color32[] standardT1 = Shoot(rigName + "_standard_t1");
                int standardAnimation = CountDifferent(standardT0, standardT1);
                log.Add($"standard(Radial 前、参考。最初の描画前の可能性があり、判定には使わない): bind→t0={CountDifferent(standardBind, standardT0)}px t0→t1={standardAnimation}px");

                // 骨が実際に動くこと（座標に依らない）。
                Pose(tStart);
                Quaternion[] before = renderers.SelectMany(r => r.bones).Select(b => b.localRotation).ToArray();
                Pose(tSwing);
                Quaternion[] after = renderers.SelectMany(r => r.bones).Select(b => b.localRotation).ToArray();
                float maxAngle = 0f;
                for (int i = 0; i < before.Length; i++) maxAngle = Mathf.Max(maxAngle, Quaternion.Angle(before[i], after[i]));
                log.Add("maxBoneAngle=" + maxAngle.ToString("0.0") + "deg");
                if (maxAngle < 5f) failures.Add("歩きの姿勢で骨がほとんど動きません（最大 " + maxAngle.ToString("0.0") + "度）。クリップの骨の経路が一致していない可能性があります。");

                // スキニングが実際に形を変えること（描画とは独立に、BakeMesh の頂点で確かめる）。
                float maxVertexDelta = 0f;
                foreach (SkinnedMeshRenderer r in renderers)
                {
                    var bakedA = new Mesh();
                    var bakedB = new Mesh();
                    Pose(tStart);
                    r.BakeMesh(bakedA);
                    Pose(tSwing);
                    r.BakeMesh(bakedB);
                    Vector3[] va = bakedA.vertices, vb = bakedB.vertices;
                    for (int i = 0; i < va.Length && i < vb.Length; i++) maxVertexDelta = Mathf.Max(maxVertexDelta, (va[i] - vb[i]).magnitude);
                    UnityEngine.Object.DestroyImmediate(bakedA);
                    UnityEngine.Object.DestroyImmediate(bakedB);
                }
                log.Add("bakedMaxVertexDelta=" + maxVertexDelta.ToString("0.000") + "m");
                if (maxVertexDelta < 0.01f) failures.Add("骨が動いても BakeMesh の頂点がほとんど動きません（最大 " + maxVertexDelta.ToString("0.000") + " m）。スキニングが効いていません");

                // 取り込みが続く間に切り替えると、GetDependencies で Unity 内部の 'res' assert が出るので、先に落ち着かせる。
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                for (int i = 0; i < 30; i++) yield return null;

                // owner / Radial scope 適用前の実 source Bounds と rootBone 行列を独立採取する。
                foreach (double nativeTime in new[] { tStart, tSwing })
                {
                    Pose(nativeTime);
                    yield return Settle(4);
                    var nativeLines = new List<string>();
                    nativeLines.Add("nativeBounds pose=" + nativeTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                        " frame=" + Time.frameCount + " rootPosition=" + rootObject.transform.position.ToString("R") +
                        " rootScale=" + rootObject.transform.localScale.ToString("R"));
                    foreach (SkinnedMeshRenderer r in renderers)
                    {
                        bool overridden = Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(r);
                        if (overridden || r.rootBone == null || rootObject.transform.position.sqrMagnitude > 0.000001f)
                        {
                            nativeLines.Add("renderer=" + r.name + " id=" + r.GetEntityId() + " status=Unavailable overridden=" + overridden);
                            continue;
                        }
                        Bounds local = r.localBounds;
                        Bounds native = r.bounds;
                        Matrix4x4 m = r.rootBone.localToWorldMatrix;
                        UnityEngine.Vector3 e = local.extents;
                        UnityEngine.Vector3 predictedExtents = new UnityEngine.Vector3(
                            Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                            Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                            Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
                        UnityEngine.Vector3 predictedCenter = m.MultiplyPoint3x4(local.center);
                        nativeLines.Add("renderer=" + r.name + " id=" + r.GetEntityId() + " status=Observed" +
                            " updateWhenOffscreen=" + r.updateWhenOffscreen + " localCenter=" + local.center.ToString("R") +
                            " localExtents=" + local.extents.ToString("R") + " nativeCenter=" + native.center.ToString("R") +
                            " nativeExtents=" + native.extents.ToString("R") + " predictedCenter=" + predictedCenter.ToString("R") +
                            " predictedExtents=" + predictedExtents.ToString("R") + " rootBoneMatrix=" + m.ToString("R"));
                    }
                    File.AppendAllLines(diagnosticPath, nativeLines);
                }

                // 用意した材質を、この Scene の Radial（対数）材質へ切り替える。
                RadialSceneBatchRendererService.SetMode(backend == "Legacy" ? RadialSceneBatchBackendMode.Legacy : RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                scope = RadialLoadedScenesScope.Enter(scene);
                CaptureOwnedGeneratedAsset(brgMaterialPath, pathsBefore, ownedAssets);
                // 元状態を false にして、opt-in と解除の所有権復元を実際に検証する。
                foreach (SkinnedMeshRenderer renderer in renderers)
                {
                    renderer.updateWhenOffscreen = false;
                    renderer.forceMatrixRecalculationPerRender = false;
                }
                var finite = rootObject.AddComponent<Omni.Logical.FiniteSkinnedPresentation>();
                Assert.That(finite.IsReady, Is.True, finite.FailureReason);
                for (int i = 0; i < 8; i++) yield return null;

                // BRG への登録（resident の構築）や Shader のバリアントの準備が済むまで、全部を出して数回描いて待つ（最初の座標だけ対象が欠けるのを避ける）。
                PlaceActor(LogicalTestValues.Vector("0", "0", "0"));
                Place(cameraLogical, LogicalTestValues.Vector("0", heightText, distanceText));
                ShowOnly(true, true);
                for (int warm = 0; warm < 3; warm++)
                {
                    yield return Settle(10);
                    Shoot(null);
                }

                Color32[] originWithT0 = null;
                Color32[] originWithT1 = null;
                Color32[] originControl = null;
                int originPixels = 0, originControlPixels = 0;
                foreach (string coordinate in Coordinates)
                {
                    LogicalVector3 rootPosition = ResolveActorPosition(coordinate);
                    Assert.That(LogicalVector3.TryAdd(rootPosition, LogicalTestValues.Vector("0", heightText, distanceText),
                        out LogicalVector3 cameraPosition), Is.True);
                    PlaceActor(rootPosition);
                    var rawRootRotation = rootLogical.LocalRotation;
                    var rawRootScale = rootLogical.LocalScale;
                    var rawCameraRotation = cameraLogical.LocalRotation;
                    var rawCameraScale = cameraLogical.LocalScale;
                    Assert.That(rootObject.transform.parent, Is.Null, "骨格native rootに巨大Site祖先を残しません");
                    Place(cameraLogical, cameraPosition);
                    RadialGlobalRenderSystem.MarkDirty();
                    yield return Settle(6);

                    // 姿勢を変えたあと、スキニングが走る（Player Loop の更新）のを待ってから撮る。
                    ShowOnly(true, false);
                    Pose(tStart);
                    yield return Settle(4);
                    Color32[] withT0 = Shoot(rigName + "_" + coordinate + "_t0");
                    if (otherCamera != null)
                    {
                        Assert.That(LogicalVector3.TryAdd(cameraPosition, LogicalTestValues.Vector("4", "0", "0"),
                            out LogicalVector3 otherPosition), Is.True);
                        Place(otherLogical, otherPosition);
                        otherCamera.targetTexture = target;
                        otherCamera.cullingMask = camera.cullingMask;
                        otherCamera.Render();
                        Color32[] returned = Shoot(rigName + "_" + coordinate + "_A_after_B");
                        if (CountDifferent(withT0, returned) != 0) failures.Add(coordinate + ": Camera A→B→AでAの画像が変化しました");
                        if (!otherLogical.LocalPosition.Equals(otherPosition)) failures.Add(coordinate + ": Camera B raw位置が変わりました");
                    }
                    Pose(tSwing);
                    yield return Settle(4);
                    Color32[] withT1 = Shoot(rigName + "_" + coordinate + "_t1");
                    Pose(tStart);
                    ShowOnly(false, false);
                    yield return Settle(2);
                    Color32[] background = Shoot(null);
                    if (coordinate == "0")
                    {
                        // 同じ生成shader/materialのWarp無効を独立基準とする。原点自己一致では全距離の同じ誤姿勢を検出できない。
                        // 原点のcamera-centered radial写像は視線方向を保つ。Nearを揃え、対象はNearから十分離す。
                        bool gateWarp = RadialGlobalRenderSystem.WarpEnabled;
                        float gateNear = camera.nearClipPlane;
                        var gateRootPosition = rootLogical.LocalPosition;
                        var gateCameraPosition = cameraLogical.LocalPosition;
                        OriginColorProbeState colorProbe = null;
                        try
                        {
                            try { colorProbe = new OriginColorProbeState(camera, colorProbeLog); }
                            catch (Exception exception) { colorProbeLog.Add("renderer=Unavailable observationOnly reason=" + exception.GetType().Name + ": " + exception.Message); }
                            camera.nearClipPlane = 0.03f;
                            try { textureProbe = new SkinSsaoTextureProbe(camera, normalMode); }
                            catch (NotSupportedException exception)
                            {
                                SkinSsaoTextureProbe.SaveScopeResult(runDirectory, "Unavailable", exception.Message);
                                colorProbeLog.Add("textureProbe=Unavailable reason=" + exception.Message + "; RGB gate continues");
                            }
                            catch (Exception exception)
                            {
                                failures.Add("textureProbe initialization: " + exception);
                                SkinSsaoTextureProbe.SaveScopeResult(runDirectory, "Failed", exception.ToString());
                            }
                            foreach (double gateTime in new[] { tStart, tSwing })
                            {
                                texturePoseTime = gateTime;
                                string gateLabel = gateTime == tStart ? "t0" : "t1";
                                RadialGlobalRenderSystem.WarpEnabled = false;
                                RadialGlobalRenderSystem.MarkDirty();
                                Pose(gateTime);
                                ShowOnly(true, false);
                                yield return Settle(4);
                                Color32[] native = Shoot(rigName + "_origin_native_" + gateLabel);
                                Color32[] nativeRepeat = Shoot(rigName + "_origin_native_repeat_" + gateLabel);
                                ShowOnly(false, false);
                                yield return Settle(2);
                                Color32[] nativeBackground = Shoot(rigName + "_origin_native_background_" + gateLabel);
                                // 同じ姿勢を骨の無いMeshRendererへ焼き固め、finite描画と同じRadial状態で撮る基準にします。
                                // Radialの有効/無効を跨いだ比較は、SSAOの入力差で凹部の陰影がRGB 1段階変わり、骨入りでない
                                // 焼き固めでも同数の画素が違うため（2026-11-02の観測）、姿勢/shapeの判定には使いません。
                                var bakedObjects = new List<GameObject>();
                                foreach (SkinnedMeshRenderer bakeSource in renderers)
                                {
                                    var bakedMesh = new Mesh { name = "FiniteAcceptanceBaked_" + bakeSource.name };
                                    // 観測（2026-11-02）: useScale=falseの焼き結果は祖先のLogical倍率・Geometry倍率を含み、
                                    // useScale=trueでは含まない。倍率1の位置・回転で置けば描画中の姿勢と同じ大きさになります。
                                    bakeSource.BakeMesh(bakedMesh, false);
                                    var bakedObject = new GameObject("FiniteAcceptanceBaked_" + bakeSource.name) { layer = BakedLayer };
                                    bakedObject.transform.SetPositionAndRotation(bakeSource.transform.position, bakeSource.transform.rotation);
                                    bakedObject.AddComponent<MeshFilter>().sharedMesh = bakedMesh;
                                    bakedObject.AddComponent<MeshRenderer>().sharedMaterials = bakeSource.sharedMaterials;
                                    bakedObjects.Add(bakedObject);
                                }

                                RadialGlobalRenderSystem.WarpEnabled = true;
                                RadialGlobalRenderSystem.MarkDirty();
                                Pose(gateTime);
                                ShowOnly(true, false);
                                yield return Settle(4);
                                Color32[] warped = Shoot(rigName + "_origin_finite_" + gateLabel);
                                Color32[] warpedRepeat = Shoot(rigName + "_origin_finite_repeat_" + gateLabel);
                                ShowOnly(false, false);
                                yield return Settle(2);
                                Color32[] warpedBackground = Shoot(rigName + "_origin_finite_background_" + gateLabel);
                                Color32[] bakedFinite;
                                try
                                {
                                    RadialGlobalRenderSystem.MarkDirty();
                                    camera.cullingMask = 1 << BakedLayer;
                                    yield return Settle(4);
                                    bakedFinite = Shoot(rigName + "_origin_baked_finite_" + gateLabel);
                                }
                                finally
                                {
                                    foreach (GameObject bakedObject in bakedObjects)
                                    {
                                        if (bakedObject == null) continue;
                                        UnityEngine.Object.DestroyImmediate(bakedObject.GetComponent<MeshFilter>().sharedMesh);
                                        UnityEngine.Object.DestroyImmediate(bakedObject);
                                    }
                                    RadialGlobalRenderSystem.MarkDirty();
                                    ShowOnly(false, false);
                                }
                                colorProbeLog.Add(ColorDeltaReport(gateLabel + "/NativeNative", native, nativeBackground, nativeRepeat, nativeBackground));
                                colorProbeLog.Add(ColorDeltaReport(gateLabel + "/FiniteFinite", warped, warpedBackground, warpedRepeat, warpedBackground));
                                colorProbeLog.Add(ColorDeltaReport(gateLabel + "/NativeFinite", native, nativeBackground, warped, warpedBackground));
                                colorProbeLog.Add(ColorDeltaReport(gateLabel + "/FiniteBaked", warped, warpedBackground, bakedFinite, warpedBackground));

                                // feature停止中はyieldもasset保存も挟まない。同じ同期capture手順のon/off対照を残す。
                                Color32[] syncNative = null, syncNativeBackground = null;
                                void CaptureSynchronousPair(string diagnosticLabel)
                                {
                                    foreach (bool warp in new[] { false, true })
                                    {
                                        RadialGlobalRenderSystem.WarpEnabled = warp;
                                        RadialGlobalRenderSystem.MarkDirty();
                                        Pose(gateTime);
                                        ShowOnly(true, false);
                                        Shoot(null);
                                        string mode = warp ? "finite" : "native";
                                        Color32[] image = Shoot(rigName + "_origin_" + diagnosticLabel + "_" + mode + "_" + gateLabel);
                                        Color32[] repeat = Shoot(rigName + "_origin_" + diagnosticLabel + "_" + mode + "_repeat_" + gateLabel);
                                        ShowOnly(false, false);
                                        Color32[] backdrop = Shoot(rigName + "_origin_" + diagnosticLabel + "_" + mode + "_background_" + gateLabel);
                                        colorProbeLog.Add(ColorDeltaReport(gateLabel + "/" + diagnosticLabel + "/" + mode + "Repeat", image, backdrop, repeat, backdrop));
                                        if (!warp) { syncNative = image; syncNativeBackground = backdrop; }
                                        else colorProbeLog.Add(ColorDeltaReport(gateLabel + "/" + diagnosticLabel + "/NativeFinite", syncNative, syncNativeBackground, image, backdrop));
                                    }
                                }
                                if (colorProbe != null && colorProbe.CanToggleSsao && colorProbe.ActiveSsao.Length > 0)
                                {
                                    CaptureSynchronousPair("ssao_original_sync");
                                    foreach (ScriptableRendererFeature ssao in colorProbe.ActiveSsao)
                                    {
                                        bool wasActive = ssao.isActive;
                                        try
                                        {
                                            ssao.SetActive(false);
                                            colorProbeLog.Add($"{gateLabel}/ssaoOff instance={ssao.GetEntityId()} active={ssao.isActive} fog={RenderSettings.fog}");
                                            CaptureSynchronousPair("ssao_off_" + UnityEngine.EntityId.ToULong(ssao.GetEntityId()).ToString("X16"));
                                        }
                                        finally { ssao.SetActive(wasActive); }
                                    }
                                }
                                int nativePixels = CountDifferent(native, nativeBackground);
                                int warpedPixels = CountDifferent(warped, warpedBackground);
                                int bakedPixels = CountDifferent(bakedFinite, warpedBackground);
                                int silhouetteDifference = CountSilhouetteDifferent(native, nativeBackground, warped, warpedBackground);
                                int shapeDifference = CountDifferent(warped, bakedFinite);
                                int crossModeColorDifference = CountDifferent(native, warped);
                                int allowedDifference = Mathf.Max(4, Mathf.FloorToInt(nativePixels * 0.01f));
                                log.Add($"originNativeGate {rigName}/{gateLabel}: native={nativePixels}px finite={warpedPixels}px baked={bakedPixels}px " +
                                    $"silhouette={silhouetteDifference}px finiteVsBaked={shapeDifference}px allowed={allowedDifference}px " +
                                    $"nativeVsFiniteColor={crossModeColorDifference}px(参考) near={camera.nearClipPlane} " +
                                    $"rootRotationRaw={rootLogical.LocalRotation} cameraRotationRaw={cameraLogical.LocalRotation} material={renderers[0].sharedMaterial.shader.name}");
                                if (nativePixels < MinimumObjectPixels)
                                    failures.Add("originNativeGate " + gateLabel + ": Native基準の対象が200画素未満です: " + nativePixels);
                                if (warpedPixels < MinimumObjectPixels)
                                    failures.Add("originNativeGate " + gateLabel + ": finite対象が200画素未満です: " + warpedPixels);
                                if (bakedPixels < MinimumObjectPixels)
                                    failures.Add("originNativeGate " + gateLabel + ": 焼き固めの基準が200画素未満です: " + bakedPixels);
                                if (silhouetteDifference > allowedDifference)
                                    failures.Add("originNativeGate " + gateLabel + ": Native基準とfiniteの輪郭が一致しません: " + silhouetteDifference + "px > " + allowedDifference + "px");
                                if (shapeDifference > allowedDifference)
                                    failures.Add("originNativeGate " + gateLabel + ": 同じRadial状態で焼き固め基準と姿勢/shapeが一致しません: " + shapeDifference + "px > " + allowedDifference + "px");
                                if (!rootLogical.LocalPosition.Equals(gateRootPosition) || !cameraLogical.LocalPosition.Equals(gateCameraPosition) ||
                                    !rootLogical.LocalRotation.Equals(rawRootRotation) || !rootLogical.LocalScale.Equals(rawRootScale) ||
                                    !cameraLogical.LocalRotation.Equals(rawCameraRotation) || !cameraLogical.LocalScale.Equals(rawCameraScale))
                                    failures.Add("originNativeGate " + gateLabel + ": Native/finite切替がLogical raw poseを変更しました");
                            }
                            // feature停止scopeを抜けてから有限の待機を行う。WaitAllRequestsは呼ばない。
                            double textureDeadline = EditorApplication.timeSinceStartup + 20.0;
                            int textureWaitFrames = 0;
                            while (textureTickets.Any(ticket => !ticket.Done) && textureWaitFrames++ < 120 &&
                                   EditorApplication.timeSinceStartup < textureDeadline)
                                yield return null;
                        }
                        finally
                        {
                            if (normalMode != SkinSsaoNormalCausalDiagnostic.Mode.Off) {
                                var native = textureTickets.Where(x => x.label == rigName + "_origin_native_t0" || x.label == rigName + "_origin_native_t1").ToArray();
                                var finiteTickets = textureTickets.Where(x => x.label.StartsWith(rigName + "_origin_finite_", StringComparison.Ordinal)).ToArray();
                                causalAvailable = native.Length == 2 && finiteTickets.Length == 4 &&
                                    native.All(x => x.normalCausal != null && x.normalCausal.queueContractAccepted && x.normalCausal.captureExecuted && x.normalCausal.gpuCompletionProven && !x.normalCausal.gpuUsePending) &&
                                    finiteTickets.All(x => x.normalCausal != null && (normalMode == SkinSsaoNormalCausalDiagnostic.Mode.CaptureOnly
                                        ? x.normalCausal.status == "CaptureOnlyControl"
                                        : x.normalCausal.copyExecuted && x.normalCausal.gpuCompletionProven && !x.normalCausal.gpuUsePending));
                            }
                            try { foreach (var ticket in textureTickets) SkinSsaoTextureProbe.Save(ticket, runDirectory); }
                            catch (Exception exception) { failures.Add("textureProbe save: " + exception); }
                            try { textureProbe?.Dispose(); }
                            catch (Exception exception) { failures.Add("textureProbe restore: " + exception.Message); }
                            finally { textureProbe = null; }
                            // 途中例外でも全feature/fogを元値へ戻し、dirty変化は隠さず失敗にする。
                            try { colorProbe?.Restore(failures, colorProbeLog); }
                            finally
                            {
                                camera.nearClipPlane = gateNear;
                                RadialGlobalRenderSystem.WarpEnabled = gateWarp;
                                RadialGlobalRenderSystem.MarkDirty();
                            }
                            File.WriteAllText(Path.Combine(runDirectory, "origin-color-probe.txt"), string.Join("\n", colorProbeLog));
                        }
                        Pose(tStart);
                        ShowOnly(false, false);
                        yield return Settle(2);
                    }

                    if (coordinate == "1e12")
                    {
                        // Warp停止には通常のprecise loopより前の早期returnがある。
                        // 持続する原点placeholderをStandard表示へ漏らしていないことを実画像で確かめる。
                        bool priorWarp = RadialGlobalRenderSystem.WarpEnabled;
                        RadialGlobalRenderSystem.WarpEnabled = false;
                        try
                        {
                            ShowOnly(true, false);
                            yield return Settle(2);
                            Color32[] nativeFar = Shoot(rigName + "_1e12_standard_fail_closed");
                            if (CountDifferent(nativeFar, background) != 0)
                                failures.Add("Standard cameraにfar骨格の原点placeholderが表示されました");
                        }
                        finally { RadialGlobalRenderSystem.WarpEnabled = priorWarp; }
                    }

                    // 対照の立方体（骨格は消して、立方体だけを出す）。
                    ShowOnly(false, true);
                    yield return Settle(2);
                    Color32[] controlShot = Shoot(rigName + "_" + coordinate + "_control");
                    ShowOnly(true, false);
                    yield return Settle(2);

                    int objectPixels = CountDifferent(withT0, background);
                    int animationPixels = CountDifferent(withT0, withT1);
                    int controlPixels = CountDifferent(controlShot, background);
                    string smrDiag = Diagnose(renderers[0]);
                    string cubeDiag = Diagnose(control.GetComponent<MeshRenderer>());

                    // Logical を 1 m 動かす（1e12 では float の Unity Transform では表せない移動）。
                    Assert.That(LogicalVector3.TryAdd(rootPosition, LogicalTestValues.Vector("1", "0", "0"), out LogicalVector3 moved), Is.True);
                    PlaceActor(moved);
                    Pose(tStart);
                    yield return Settle(2);
                    Color32[] shifted = Shoot(rigName + "_" + coordinate + "_moved");
                    float shiftPixels = CentroidX(shifted, background) - CentroidX(withT0, background);
                    PlaceActor(rootPosition);

                    int referencePixels = -1;
                    if (coordinate == Coordinates[0])
                    {
                        originWithT0 = withT0;
                        originWithT1 = withT1;
                        originPixels = objectPixels;
                    }
                    else
                    {
                        referencePixels = CountDifferent(withT0, originWithT0);
                    }

                    int controlReference = -1;
                    if (coordinate == Coordinates[0])
                    {
                        originControl = controlShot;
                        originControlPixels = controlPixels;
                    }
                    else
                    {
                        controlReference = CountDifferent(controlShot, originControl);
                    }

                    string line = $"{rigName}/{backend} @{coordinate}: object={objectPixels}px control(MeshRenderer)={controlPixels}px animation={animationPixels}px shift={shiftPixels:0.0}px " +
                                  $"vsOrigin={(referencePixels < 0 ? "-" : referencePixels.ToString())}px controlVsOrigin={(controlReference < 0 ? "-" : controlReference.ToString())}px " +
                                  $"proxy={rootLogical.IsPoseNeutralizedForFiniteProxy} placeholder={rootLogical.IsUnityTransformPlaceholder} " +
                                  $"unityRootX={rootObject.transform.position.x:0.###} smr={smrDiag} cube={cubeDiag}";
                    log.Add(line);
                    // 対照（ふつうの MeshRenderer）は、どの座標でも描かれて、原点の絵と一致する。
                    if (controlPixels < MinimumObjectPixels) failures.Add(coordinate + ": 対照の MeshRenderer が描かれていません（" + controlPixels + " 画素）");
                    if (controlReference >= 0 && originControlPixels > 0 && controlReference > originControlPixels * 0.02)
                        failures.Add(coordinate + ": 対照の MeshRenderer が原点の絵と違います（" + controlReference + " 画素、原点の " + originControlPixels + " 画素の " + (100.0 * controlReference / originControlPixels).ToString("0.0") + "%）");

                    // opt-in済み経路は全座標で、描画・変形・Logical移動・原点shape一致を要求します。
                    if (objectPixels < MinimumObjectPixels) failures.Add(coordinate + ": opt-in対象が描かれません: " + smrDiag);
                    if (animationPixels < MinimumAnimationPixels) failures.Add(coordinate + ": animationが画面に出ません");
                    if (!(shiftPixels >= MinimumShiftPixels)) failures.Add(coordinate + ": Logical +1mの画面移動が不足しています");
                    if (referencePixels >= 0 && originPixels > 0 && referencePixels > originPixels * 0.02)
                        failures.Add(coordinate + ": 原点の同時刻画像と一致しません（" + referencePixels + "px）");
                    if (referencePixels >= 0 && originWithT1 != null && CountDifferent(withT1, originWithT1) > originPixels * 0.02)
                        failures.Add(coordinate + ": t1の変形が原点と一致しません");
                    Shoot(null); // root復元後の同一t0でBounds正本を比較します。
                    foreach (SkinnedMeshRenderer renderer in renderers)
                    {
                        if (IsUnsupported(renderer))
                            failures.Add(coordinate + ": opt-in Skinnedが隔離されています: " + renderer.name);
                        if (renderer.enabled != true ||
                            renderer.forceRenderingOff != rootLogical.IsPoseNeutralizedForFiniteProxy)
                            failures.Add(coordinate + ": Camera終了後のowner抑止または外部enabled値が不正です: " + renderer.name);
                        if (!Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                            failures.Add(coordinate + ": opt-in Skinnedのworld Boundsが適用されていません: " + renderer.name);
                        if (!Omni.Logical.RenderPose.TryResolve(renderer.rootBone, out Omni.Logical.RenderPose expectedBoundsPose) ||
                            !expectedBoundsPose.TryGetWorldAabb(renderer.localBounds, out Omni.Logical.Aabb expectedBounds) ||
                            !Omni.Logical.RenderProxyRegistry.TryGetLastResult(renderer, out Omni.Logical.PhysicalSafetyResult evaluated) ||
                            !evaluated.Bounds.Equals(expectedBounds))
                            failures.Add(coordinate + ": rootBone localBoundsのLogical正本と安全性AABBが一致しません: " + renderer.name);
                    }
                    if (!rootLogical.LocalRotation.Equals(rawRootRotation) || !rootLogical.LocalScale.Equals(rawRootScale) ||
                        !cameraLogical.LocalRotation.Equals(rawCameraRotation) || !cameraLogical.LocalScale.Equals(rawCameraScale) ||
                        !cameraLogical.LocalPosition.Equals(cameraPosition)) failures.Add(coordinate + ": Logical raw姿勢が変化しました");
                    // 動かしたのは Logical だけで、アニメーションが Logical の値を書き換えていないこと。
                    if (!rootLogical.LocalPosition.Equals(rootPosition)) failures.Add(coordinate + ": Logical の位置が変わっています");
                }
                // Renderer.enabled は外部制御の正本。Camera開始/終了とUpdateで上書きしません。
                SkinnedMeshRenderer watched = renderers[0];
                watched.enabled = false;
                yield return Settle(2);
                Shoot(null);
                if (watched.enabled) failures.Add("外部のenabled=falseがCameraで上書きされました");
                watched.enabled = true;
                yield return Settle(2);
                Shoot(null);
                if (!watched.enabled) failures.Add("外部のenabled=trueがCameraで上書きされました");

                // 同時ownerのleaseを有限骨格だけが解放しても、他ownerの抑止は残ります。
                RadialRendererTransientSuppressionLease otherOwner =
                    RadialRendererSuppressionRegistry.AcquireTransient(
                        watched, RadialTransientSuppressionOwner.Diagnostics);
                try
                {
                    Shoot(null);
                    if (!watched.forceRenderingOff)
                        failures.Add("別ownerのforceRenderingOff抑止がCameraで解除されました");
                }
                finally { RadialRendererSuppressionRegistry.ReleaseTransient(otherOwner); }
                if (rootLogical.IsPoseNeutralizedForFiniteProxy && !watched.forceRenderingOff)
                    failures.Add("別owner解除で有限骨格ownerの抑止まで消えました");

                // 初期falseと作者forceOff=trueの再有効化/解除を独立に検証します。
                finite.enabled = false;
                watched.enabled = false;
                finite.enabled = true;
                yield return Settle(2);
                Shoot(null);
                if (watched.enabled) failures.Add("初期enabled=falseがopt-in再有効化で上書きされました");
                finite.enabled = false;
                if (watched.enabled) failures.Add("opt-in解除で初期enabled=falseが上書きされました");
                watched.enabled = true;
                watched.forceRenderingOff = true;
                finite.enabled = true;
                Shoot(null);
                if (!watched.forceRenderingOff) failures.Add("作者forceRenderingOff=trueがCameraで解除されました");
                finite.enabled = false;
                if (!watched.forceRenderingOff) failures.Add("作者forceRenderingOff=trueがopt-in解除で失われました");
                watched.forceRenderingOff = false;
                finite.enabled = true;

                // opt-in subtreeのCamera依存Providerは成功値も失敗値も拒否します。
                var providerProbe = watched.gameObject.AddComponent<FiniteSkinnedPoseProviderProbe>();
                Assert.That(providerProbe, Is.Not.Null, "Runtime pose provider probe must be attachable before provider acceptance.");
                try
                {
                    foreach (bool providerWouldSucceed in new[] { true, false })
                    {
                        providerProbe.ReturnPose = providerWouldSucceed;
                        bool resolved = RadialGlobalRenderSystem.TryResolveRenderState(
                            watched, camera, default(Omni.Logical.SceneViewRenderContext),
                            out _, out _, out bool hasPrecomputedSafety);
                        if (resolved || hasPrecomputedSafety || providerProbe.CallCount != 0)
                            failures.Add("finite subtree Providerが拒否されません: success=" + providerWouldSucceed);
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(providerProbe); }

                LogicalVector3 finalRaw = rootLogical.LocalPosition;
                finite.enabled = false;
                if (rootLogical.HasPresentationPlaceholder || !rootLogical.LocalPosition.Equals(finalRaw))
                    failures.Add("opt-in解除後にLogical rawまたはpresentation所有権が復元されません");
                foreach (SkinnedMeshRenderer renderer in renderers)
                {
                    if (renderer.updateWhenOffscreen || renderer.forceMatrixRecalculationPerRender || renderer.enabled == false ||
                        renderer.forceRenderingOff ||
                        Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                        failures.Add("opt-in解除後にRenderer状態またはworld Boundsが復元されません: " + renderer.name);
                }
                var preexistingProvider = watched.gameObject.AddComponent<FiniteSkinnedPoseProviderProbe>();
                try
                {
                    finite.enabled = true;
                    if (finite.IsReady || preexistingProvider.CallCount != 0)
                        failures.Add("既存Provider付きsubtreeのopt-inが拒否されません");
                    finite.enabled = false;
                }
                finally { UnityEngine.Object.DestroyImmediate(preexistingProvider); }
                // native Rendererだけ先に破棄してもmanaged owner表にキーを残しません。
                finite.enabled = true;
                UnityEngine.Object.DestroyImmediate(watched);
                finite.enabled = false;
                var ownerField = typeof(Omni.Logical.FiniteSkinnedPresentation).GetField(
                    "s_Owners", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (ownerField == null)
                    failures.Add("finite owner辞書の検査点が見つかりません");
                else
                    foreach (System.Collections.DictionaryEntry entry in
                        (System.Collections.IDictionary)ownerField.GetValue(null))
                        if (ReferenceEquals(entry.Key, watched))
                            failures.Add("破棄済みRendererのmanaged owner keyが残りました");
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                if (reboundClip != null) UnityEngine.Object.DestroyImmediate(reboundClip);
                scope?.Dispose();
                RadialSceneBatchRendererService.SetMode(previousMode);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = previousIgnore;
                ShaderUtil.allowAsyncCompilation = previousAsync;
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
                if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
                if (sceneSetup != null && sceneSetup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                CaptureOwnedGeneratedAsset(brgMaterialPath, pathsBefore, ownedAssets);
                CleanupOwnedAssets(ownedAssets, tempFolderExisted, failures, runDirectory);
            }

            if (normalMode != SkinSsaoNormalCausalDiagnostic.Mode.Off)
                File.WriteAllText(Path.Combine(runDirectory, "normal-causal-gate.json"),
                    causalAvailable ? "{\"status\":\"ObservedPendingExternalComparison\"}" :
                        "{\"status\":\"Unavailable\",\"reason\":\"RequiredDiagnosticObservationMissing\"}");
            foreach (string message in unexpectedLogs.Distinct()) failures.Add("予期しないログ: " + message);
            File.WriteAllText(Path.Combine(runDirectory, "result.txt"), string.Join("\n", log) + "\n\nFAILURES:\n" + string.Join("\n", failures));
            Debug.Log("[LogicalSkinnedAnimation] " + runDirectory + "\n" + string.Join("\n", log));
            Assert.That(failures, Is.Empty, string.Join("\n", failures) + "\n--\n" + string.Join("\n", log));
            if (normalMode != SkinSsaoNormalCausalDiagnostic.Mode.Off && !causalAvailable)
                Assert.Inconclusive("Normal causal diagnostic Unavailable; see normal-causal-gate.json");
        }

        /// <summary>原点Native gateの診断用。実選択rendererを観測し、確認できたSSAOだけ一時停止します。</summary>
        private sealed class OriginColorProbeState
        {
            private readonly ScriptableRendererFeature[] features;
            private readonly bool[] active;
            private readonly UnityEngine.Object[] assets;
            private readonly int[] dirtyCounts;
            private readonly bool fog = RenderSettings.fog;
            private readonly FogMode fogMode = RenderSettings.fogMode;
            private readonly Color fogColor = RenderSettings.fogColor;
            private readonly float fogDensity = RenderSettings.fogDensity;
            private readonly float fogStart = RenderSettings.fogStartDistance;
            private readonly float fogEnd = RenderSettings.fogEndDistance;
            public bool CanToggleSsao { get; }
            public ScriptableRendererFeature[] ActiveSsao { get; } = Array.Empty<ScriptableRendererFeature>();

            public OriginColorProbeState(Camera camera, List<string> log)
            {
                features = Array.Empty<ScriptableRendererFeature>();
                active = Array.Empty<bool>();
                assets = Array.Empty<UnityEngine.Object>();
                dirtyCounts = Array.Empty<int>();
                log.Add($"fog enabled={fog} mode={fogMode} color={fogColor} density={fogDensity:R} start={fogStart:R} end={fogEnd:R}");
                UniversalRenderPipelineAsset pipeline = UniversalRenderPipeline.asset;
                if (pipeline == null) { log.Add("renderer=Unavailable reason=ActivePipelineIsNotURP; observationOnly"); return; }
                camera.TryGetComponent(out UniversalAdditionalCameraData cameraData);
                ScriptableRenderer renderer = cameraData != null ? cameraData.scriptableRenderer : pipeline.GetRenderer(-1);
                var property = typeof(ScriptableRenderer).GetProperty("rendererFeatures",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var runtimeFeatures = renderer != null && property != null
                    ? property.GetValue(renderer) as List<ScriptableRendererFeature> : null;
                var serializedPipeline = new SerializedObject(pipeline);
                var defaultIndex = serializedPipeline.FindProperty("m_DefaultRendererIndex");
                var dataList = serializedPipeline.FindProperty("m_RendererDataList");
                int requested = cameraData == null ? -1 : new SerializedObject(cameraData).FindProperty("m_RendererIndex")?.intValue ?? int.MinValue;
                int selected = requested == -1 ? defaultIndex?.intValue ?? -1 : requested;
                if (dataList != null && (selected < 0 || selected >= dataList.arraySize || dataList.GetArrayElementAtIndex(selected).objectReferenceValue == null))
                    selected = defaultIndex?.intValue ?? -1;
                ScriptableRendererData data = dataList != null && selected >= 0 && selected < dataList.arraySize
                    ? dataList.GetArrayElementAtIndex(selected).objectReferenceValue as ScriptableRendererData : null;
                log.Add($"pipeline={pipeline.name} path={AssetDatabase.GetAssetPath(pipeline)} cameraData={cameraData != null} requestedIndex={requested} selectedIndex={selected} rendererData={data?.name} rendererDataPath={AssetDatabase.GetAssetPath(data)} runtimeType={renderer?.GetType().FullName} runtimeIdentity={renderer?.GetHashCode()}");
                if (runtimeFeatures == null) { log.Add("features=Unavailable reason=RuntimeFeatureListUnreadable; observationOnly"); return; }
                features = runtimeFeatures.Where(feature => feature != null).ToArray();
                active = features.Select(feature => feature.isActive).ToArray();
                assets = new UnityEngine.Object[] { pipeline, data }.Where(asset => asset != null).Concat(features.Cast<UnityEngine.Object>()).ToArray();
                dirtyCounts = assets.Select(EditorUtility.GetDirtyCount).ToArray();
                foreach (ScriptableRendererFeature feature in features)
                    log.Add($"feature name={feature.name} type={feature.GetType().FullName} instance={feature.GetEntityId()} active={feature.isActive} dirty={EditorUtility.IsDirty(feature)} path={AssetDatabase.GetAssetPath(feature)}");
                CanToggleSsao = requested != int.MinValue && defaultIndex != null && data != null && data.rendererFeatures.Where(feature => feature != null).SequenceEqual(features);
                ActiveSsao = CanToggleSsao ? features.Where(feature => feature is ScreenSpaceAmbientOcclusion && feature.isActive).ToArray() : Array.Empty<ScriptableRendererFeature>();
                log.Add($"ssaoToggleCapability={CanToggleSsao} activeSsaoCount={ActiveSsao.Length} cadence=SynchronousCameraRenderOnly noYieldWhileDisabled=true fogObservationOnly=true");
            }

            /// <summary>保存をせず元値を復元します。予期しない変更とdirty変化は成功へ隠しません。</summary>
            public void Restore(List<string> failures, List<string> log)
            {
                for (int i = 0; i < features.Length; i++)
                {
                    if (features[i] == null) { failures.Add("originColorProbe: featureが破棄され復元できません"); continue; }
                    if (features[i].isActive != active[i])
                    {
                        failures.Add("originColorProbe: featureの一時停止scope外に状態変更が残りました: " + features[i].name);
                        features[i].SetActive(active[i]);
                    }
                    log.Add($"restored feature={features[i].name} instance={features[i].GetEntityId()} active={features[i].isActive}");
                }
                bool fogChanged = RenderSettings.fog != fog || RenderSettings.fogMode != fogMode || RenderSettings.fogColor != fogColor ||
                    RenderSettings.fogDensity != fogDensity || RenderSettings.fogStartDistance != fogStart || RenderSettings.fogEndDistance != fogEnd;
                if (fogChanged)
                {
                    failures.Add("originColorProbe: 観測のみのfogが変化しました");
                    RenderSettings.fog = fog;
                    RenderSettings.fogMode = fogMode;
                    RenderSettings.fogColor = fogColor;
                    RenderSettings.fogDensity = fogDensity;
                    RenderSettings.fogStartDistance = fogStart;
                    RenderSettings.fogEndDistance = fogEnd;
                }
                for (int i = 0; i < assets.Length; i++)
                    if (assets[i] == null || EditorUtility.GetDirtyCount(assets[i]) != dirtyCounts[i])
                        failures.Add("originColorProbe: asset dirty countが変化しました: " + assets[i]?.name);
                log.Add($"restore fogChanged={fogChanged} featureCount={features.Length}; assetSaveCalled=false dirtyCleared=false");
            }
        }

        /// <summary>RGB gateと独立した残差指標。1LSBはRGB最大差が厳密に1の画素、maskは各背景との差です。</summary>
        private static string ColorDeltaReport(string label, Color32[] a, Color32[] aBackground, Color32[] b, Color32[] bBackground)
        {
            int maximum = 0, oneLsbPixels = 0, oneLsbChannels = 0, greaterLsbPixels = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int r = Math.Abs(a[i].r - b[i].r), g = Math.Abs(a[i].g - b[i].g), blue = Math.Abs(a[i].b - b[i].b);
                int pixelMax = Math.Max(r, Math.Max(g, blue));
                maximum = Math.Max(maximum, pixelMax);
                if (pixelMax == 1) oneLsbPixels++;
                if (pixelMax > 1) greaterLsbPixels++;
                oneLsbChannels += (r == 1 ? 1 : 0) + (g == 1 ? 1 : 0) + (blue == 1 ? 1 : 0);
            }
            return $"{label} RGBdeltaMax={maximum} RGBdifferentPixels={CountDifferent(a, b)} LSBcount={oneLsbPixels} oneLSBChannels={oneLsbChannels} greaterThanOneLSBPixels={greaterLsbPixels} maskXOR={CountSilhouetteDifferent(a, aBackground, b, bBackground)} objectA={CountDifferent(a, aBackground)} objectB={CountDifferent(b, bBackground)}";
        }

        /// <summary>Player Loop の更新（スキニングを含む）を数回回して待ちます。</summary>
        private static IEnumerator Settle(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
        }

        [Serializable]
        private sealed class OwnedDiagnosticAsset
        {
            public string path;
            public string createdGuid;
            public string cleanup;
        }

        [Serializable]
        private sealed class DiagnosticCleanupReport
        {
            public bool tempFolderExisted;
            public string tempFolderResult;
            public OwnedDiagnosticAsset[] assets;
        }

        /// <summary>開始前に存在せず、自分のsource GUIDから導いた生成pathだけを所有記録へ追加します。</summary>
        private static void CaptureOwnedGeneratedAsset(string path, HashSet<string> pathsBefore, List<OwnedDiagnosticAsset> owned)
        {
            if (pathsBefore.Contains(path) || owned.Any(entry => entry.path == path)) return;
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (!string.IsNullOrEmpty(guid))
                owned.Add(new OwnedDiagnosticAsset { path = path, createdGuid = guid });
        }

        /// <summary>作成したpath/GUIDが一致するassetだけを、sidecarからsourceの順で掃除します。</summary>
        private static void CleanupOwnedAssets(List<OwnedDiagnosticAsset> owned, bool folderExisted,
            List<string> failures, string runDirectory)
        {
            var report = new DiagnosticCleanupReport { tempFolderExisted = folderExisted };
            for (int i = owned.Count - 1; i >= 0; i--)
            {
                OwnedDiagnosticAsset entry = owned[i];
                try
                {
                    string currentGuid = AssetDatabase.AssetPathToGUID(entry.path);
                    if (string.IsNullOrEmpty(currentGuid)) { entry.cleanup = "AlreadyAbsent"; continue; }
                    if (!string.Equals(currentGuid, entry.createdGuid, StringComparison.Ordinal))
                    {
                        entry.cleanup = "PreservedGuidMismatch";
                        failures.Add("診断資産のGUIDが変化したため残しました: " + entry.path);
                        continue;
                    }
                    bool removed = AssetDatabase.DeleteAsset(entry.path);
                    entry.cleanup = removed ? "DeletedOwnAsset" : "DeleteFailed";
                    if (!removed) failures.Add("自分の診断資産を削除できません: " + entry.path);
                }
                catch (Exception exception)
                {
                    entry.cleanup = "CleanupException";
                    failures.Add("診断資産cleanup失敗: " + entry.path + " " + exception.Message);
                }
            }
            try
            {
                if (folderExisted) report.tempFolderResult = "PreservedPreexistingFolder";
                else if (!Directory.Exists(Path.GetFullPath(TempFolder))) report.tempFolderResult = "AlreadyAbsent";
                else if (Directory.GetFileSystemEntries(Path.GetFullPath(TempFolder)).Length != 0)
                    report.tempFolderResult = "PreservedNonEmptyFolder";
                else
                {
                    bool removed = AssetDatabase.DeleteAsset(TempFolder);
                    report.tempFolderResult = removed ? "DeletedOwnEmptyFolder" : "EmptyFolderDeleteFailed";
                    if (!removed) failures.Add("自分の空診断folderを削除できません: " + TempFolder);
                }
            }
            catch (Exception exception) { failures.Add("診断folder cleanup失敗: " + exception.Message); }
            report.assets = owned.ToArray();
            File.WriteAllText(Path.Combine(runDirectory, "cleanup.json"), JsonUtility.ToJson(report, true));
        }

        /// <summary>背景との差によるsilhouetteだけを比較し、恒等Shaderの色差と形の差を分けます。</summary>
        private static int CountSilhouetteDifferent(Color32[] a, Color32[] aBackground, Color32[] b, Color32[] bBackground)
        {
            int difference = 0;
            for (int i = 0; i < a.Length; i++)
            {
                bool aObject = a[i].r != aBackground[i].r || a[i].g != aBackground[i].g || a[i].b != aBackground[i].b;
                bool bObject = b[i].r != bBackground[i].r || b[i].g != bBackground[i].g || b[i].b != bBackground[i].b;
                if (aObject != bObject) difference++;
            }
            return difference;
        }


        private static bool IsUnsupported(Renderer renderer) =>
            Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(renderer, out Omni.Logical.RenderProxyDiagnostics d) && d.Unsupported;

        private static string Diagnose(Renderer renderer)
        {
            string proxy = Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(renderer, out Omni.Logical.RenderProxyDiagnostics d)
                ? $"proxy[boundsOverridden={d.BoundsOverridden} unsupported={d.Unsupported} sourceOff={d.SourceForceRenderingOff}]"
                : "no-proxy";
            return proxy + " forceOff=" + renderer.forceRenderingOff;
        }

        private static void Place(LogicalTransform logical, in LogicalVector3 position)
        {
            logical.LocalPosition = position;
            logical.SyncUnityTransform();
        }

        private static AnimationClip LoadClip(string path)
        {
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
        }

        /// <summary>
        /// 別の FBX から取ったクリップの骨の経路を、Animator を置いた階層の骨へ張り直した写しを返します
        /// （先頭の名前を階層の中から探して、その相対経路へ置き換えます）。
        /// </summary>
        private static AnimationClip RebindClip(AnimationClip source, Transform animatorRoot, Transform skeletonRoot, out string report)
        {
            AnimationClip copy = UnityEngine.Object.Instantiate(source);
            int bound = 0, total = 0, dropped = 0;
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(copy))
            {
                total++;
                string[] parts = binding.path.Split('/');
                Transform start = parts[0].Length == 0 ? animatorRoot : FindDeep(animatorRoot, parts[0]);
                if (start == null) continue;
                string rest = string.Join("/", parts.Skip(1));
                // 骨格の根そのものの曲線は使わない（別の骨格から来たクリップの根の向きを、そのまま当てると体が寝る）。
                if (start == skeletonRoot && rest.Length == 0)
                {
                    AnimationUtility.SetEditorCurve(copy, binding, null);
                    dropped++;
                    continue;
                }
                string newPath = RelativePath(animatorRoot, start) + (rest.Length > 0 ? (RelativePath(animatorRoot, start).Length > 0 ? "/" : "") + rest : "");
                if (animatorRoot.Find(newPath) == null && newPath.Length > 0) continue;
                AnimationCurve curve = AnimationUtility.GetEditorCurve(copy, binding);
                AnimationUtility.SetEditorCurve(copy, binding, null);
                EditorCurveBinding rebound = binding;
                rebound.path = newPath;
                AnimationUtility.SetEditorCurve(copy, rebound, curve);
                bound++;
            }
            report = bound + "/" + total + " (根の曲線 " + dropped + " 本は使わない)";
            return copy;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static string RelativePath(Transform root, Transform node)
        {
            var names = new List<string>();
            for (Transform t = node; t != null && t != root; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private static int CountDifferent(Color32[] a, Color32[] b)
        {
            int different = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b) different++;
            }
            return different;
        }

        /// <summary>背景の絵との差がある画素の X の平均（対象の重心）。対象が無ければ NaN。</summary>
        private static float CentroidX(Color32[] image, Color32[] background)
        {
            double sum = 0;
            long count = 0;
            for (int i = 0; i < image.Length; i++)
            {
                if (image[i].r != background[i].r || image[i].g != background[i].g || image[i].b != background[i].b)
                {
                    sum += i % Width;
                    count++;
                }
            }
            return count == 0 ? float.NaN : (float)(sum / count);
        }
    }
}
