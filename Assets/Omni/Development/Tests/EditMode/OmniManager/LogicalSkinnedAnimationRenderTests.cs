using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.TestSupport;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LogicalTransform = Omni.Logical.Transform;
using LogicalVector3 = Omni.Logical.Vector3;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 骨格付きの機械（Sci-fi Mech）とアンドロイド（Robot 3）が、Logical の位置で動いて Radial で描かれることを実描画で確かめます。
    /// 親は <see cref="LogicalTransform"/> だけ（Animator は載せない）、FBX は素の子、Animator は FBX の骨の親に置きます。
    /// 同じ相対配置を Logical 座標 0・1e3・1e12・1e20 m へ置き直します。安全域内（1e4 m 以内）では、
    /// (1) 描かれている（対象を消した絵との差）、(2) 歩きの姿勢で絵が変わる、(3) Logical を 1 m 動かすと絵が動く、(4) 原点の絵と一致する、を数えます。
    /// 安全域外では、スキンメッシュが未対応として隔離されて描かれないこと（今の製品の仕様）を確かめます。対照のふつうの MeshRenderer は全座標で描かれます。
    /// Fab の資産（標準ライセンス）は git に入れないので、無ければ Ignore します（合格にしない）。
    /// </summary>
    [TestFixture]
    public sealed class LogicalSkinnedAnimationRenderTests
    {
        private const string AssetRoot = "Assets/Omni/Development/LocalAssets/Fab/";
        private const string TempFolder = "Assets/Omni/Development/Tests/Temp/LogicalSkinned";
        private const int RigLayer = 30;
        private const int ControlLayer = 31;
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

        private static readonly string[] Coordinates = { "0", "1e3", "1e12", "1e20" };

        // run-editmode-tests のフィルターは引数付きの名前を受け付けないので、組み合わせごとにメソッドを分ける。
        [UnityTest, Timeout(1800000)] public IEnumerator Mech_Legacy() => Run("Mech", "Legacy");
        [UnityTest, Timeout(1800000)] public IEnumerator Mech_Brg() => Run("Mech", "BRG");
        [UnityTest, Timeout(1800000)] public IEnumerator Android_Legacy() => Run("Android", "Legacy");
        [UnityTest, Timeout(1800000)] public IEnumerator Android_Brg() => Run("Android", "BRG");

        private static IEnumerator Run(string rigName, string backend)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False, "未保存の Scene があります。終了後に元の Scene を復元できません。");
            }
            SceneSetup[] sceneSetup = EditorSceneManager.GetSceneManagerSetup();
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("GPU が無い環境（-nographics）では実描画テストを実行できません。");
            }

            Spec spec = Specs[rigName];
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(spec.Model);
            AnimationClip source = LoadClip(spec.Clip);
            if (model == null || source == null)
            {
                Assert.Ignore("ローカルの Fab 資産がありません（G:\\Fab から " + AssetRoot + " へコピーします）: " + spec.Model);
            }

            string runDirectory = Path.GetFullPath(Path.Combine("TestResults", "LogicalSkinnedAnimation",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + rigName + "-" + backend));
            Directory.CreateDirectory(runDirectory);
            Directory.CreateDirectory(Path.GetFullPath(TempFolder));
            AssetDatabase.ImportAsset(TempFolder, ImportAssetOptions.ForceSynchronousImport);
            string materialPath = TempFolder + "/Unlit_" + rigName + "_" + backend + ".mat";
            AssetDatabase.DeleteAsset(materialPath);      // 前回の異常終了で残ったもの（Radial に切り替わったまま）を捨てる
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "LogicalSkinnedUnlit" };
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Cull", (float)CullMode.Off);
            AssetDatabase.CreateAsset(material, materialPath);

            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            ShaderUtil.allowAsyncCompilation = false;
            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialLoadedScenesScope scope = null;
            PlayableGraph graph = default;
            RenderTexture target = null;
            Texture2D readback = null;
            var failures = new List<string>();
            var log = new List<string>();
            var unexpectedLogs = new List<string>();
            // Unity AI Assistant の relay（このテストと無関係。batch で「プロセスが終了した」エラーを出す）以外のエラーは、自分で集めて失敗にする。
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                if (condition.Contains("connection.state_change")) return;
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
                GameObject instance = UnityEngine.Object.Instantiate(model);
                instance.transform.SetParent(rootObject.transform, false);
                foreach (UnityEngine.Transform t in instance.GetComponentsInChildren<UnityEngine.Transform>(true)) t.gameObject.layer = RigLayer;

                // 対照: ふつうの MeshRenderer（立方体）を同じ親・同じ材質で置く。これも描かれないなら、問題はスキンメッシュ固有ではない。
                GameObject control = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(control.GetComponent<Collider>());
                control.GetComponent<MeshRenderer>().sharedMaterial = material;
                control.transform.SetParent(rootObject.transform, false);
                control.transform.localPosition = new Vector3(0f, spec.Height * 0.5f, 0f);
                control.transform.localScale = Vector3.one * (spec.Distance * 0.15f);
                control.layer = ControlLayer;
                SkinnedMeshRenderer[] renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(0), "SkinnedMeshRenderer がありません");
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
                void ShowOnly(bool rig, bool cube)
                {
                    // Renderer の状態（forceRenderingOff・SetActive）は Radial の登録と干渉するので触らず、カメラの Culling Mask で見せる物を選ぶ。
                    camera.cullingMask = (rig ? 1 << RigLayer : 0) | (cube ? 1 << ControlLayer : 0);
                }
                ShowOnly(true, false);
                log.Add("clip " + clip.length.ToString("0.00") + "s bindings=" + bindReport + " bones=" + renderers.Sum(r => r.bones.Length) +
                        " animatorOn=" + animatorRoot.name + " rootBone=" + rootBone.name);

                graph = PlayableGraph.Create("LogicalSkinnedAnimation");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
                AnimationPlayableOutput.Create(graph, "Animation", animator).SetSourcePlayable(playable);
                double tStart = 0.0, tSwing = clip.length * 0.25;
                void Pose(double time) { playable.SetTime(time); graph.Evaluate(); }

                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                readback = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
                Color32[] Shoot(string label)
                {
                    camera.targetTexture = target;
                    camera.Render();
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
                string heightText = spec.Height.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string distanceText = (-spec.Distance).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Place(rootLogical, LogicalTestValues.Vector("0", "0", "0"));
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

                // 用意した材質を、この Scene の Radial（対数）材質へ切り替える。
                RadialSceneBatchRendererService.SetMode(backend == "Legacy" ? RadialSceneBatchBackendMode.Legacy : RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                scope = RadialLoadedScenesScope.Enter(scene);
                for (int i = 0; i < 8; i++) yield return null;

                // BRG への登録（resident の構築）や Shader のバリアントの準備が済むまで、全部を出して数回描いて待つ（最初の座標だけ対象が欠けるのを避ける）。
                Place(rootLogical, LogicalTestValues.Vector("0", "0", "0"));
                Place(cameraLogical, LogicalTestValues.Vector("0", heightText, distanceText));
                ShowOnly(true, true);
                for (int warm = 0; warm < 3; warm++)
                {
                    yield return Settle(10);
                    Shoot(null);
                }

                Color32[] originWithT0 = null;
                Color32[] originControl = null;
                int originPixels = 0, originControlPixels = 0;
                foreach (string coordinate in Coordinates)
                {
                    LogicalVector3 rootPosition = LogicalTestValues.Vector(coordinate, "0", "0");
                    LogicalVector3 cameraPosition = LogicalTestValues.Vector(coordinate,
                        spec.Height.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        (-spec.Distance).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Place(rootLogical, rootPosition);
                    Place(cameraLogical, cameraPosition);
                    RadialGlobalRenderSystem.MarkDirty();
                    yield return Settle(6);

                    // 姿勢を変えたあと、スキニングが走る（Player Loop の更新）のを待ってから撮る。
                    ShowOnly(true, false);
                    Pose(tStart);
                    yield return Settle(4);
                    Color32[] withT0 = Shoot(rigName + "_" + coordinate + "_t0");
                    Pose(tSwing);
                    yield return Settle(4);
                    Color32[] withT1 = Shoot(rigName + "_" + coordinate + "_t1");
                    Pose(tStart);
                    ShowOnly(false, false);
                    yield return Settle(2);
                    Color32[] background = Shoot(null);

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
                    Place(rootLogical, moved);
                    Pose(tStart);
                    yield return Settle(2);
                    Color32[] shifted = Shoot(rigName + "_" + coordinate + "_moved");
                    float shiftPixels = CentroidX(shifted, background) - CentroidX(withT0, background);
                    Place(rootLogical, rootPosition);

                    int referencePixels = -1;
                    if (coordinate == Coordinates[0])
                    {
                        originWithT0 = withT0;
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
                    bool safeRange = !rootLogical.IsPoseNeutralizedForFiniteProxy;        // 1e4 m 以内（有限 Proxy を使わない範囲）
                    bool smrUnsupported = IsUnsupported(renderers[0]);

                    string line = $"{rigName}/{backend} @{coordinate}: object={objectPixels}px control(MeshRenderer)={controlPixels}px animation={animationPixels}px shift={shiftPixels:0.0}px " +
                                  $"vsOrigin={(referencePixels < 0 ? "-" : referencePixels.ToString())}px controlVsOrigin={(controlReference < 0 ? "-" : controlReference.ToString())}px " +
                                  $"proxy={rootLogical.IsPoseNeutralizedForFiniteProxy} placeholder={rootLogical.IsUnityTransformPlaceholder} " +
                                  $"unityRootX={rootObject.transform.position.x:0.###} smr={smrDiag} cube={cubeDiag}";
                    log.Add(line);
                    // 対照（ふつうの MeshRenderer）は、どの座標でも描かれて、原点の絵と一致する。
                    if (controlPixels < MinimumObjectPixels) failures.Add(coordinate + ": 対照の MeshRenderer が描かれていません（" + controlPixels + " 画素）");
                    if (controlReference >= 0 && originControlPixels > 0 && controlReference > originControlPixels * 0.02)
                        failures.Add(coordinate + ": 対照の MeshRenderer が原点の絵と違います（" + controlReference + " 画素、原点の " + originControlPixels + " 画素の " + (100.0 * controlReference / originControlPixels).ToString("0.0") + "%）");

                    if (safeRange)
                    {
                        // 安全域内（1e4 m 以内）: 骨格付きの対象が、描かれ・姿勢で絵が変わり・Logical の移動で動き・原点の絵と一致する。
                        if (objectPixels < MinimumObjectPixels) failures.Add(coordinate + ": 対象が描かれていません（対象を消した絵との差 " + objectPixels + " 画素）。スキンメッシュの診断: " + smrDiag);
                        if (animationPixels < MinimumAnimationPixels) failures.Add(coordinate + ": 歩きの姿勢で絵が変わりません（" + animationPixels + " 画素）");
                        if (!(shiftPixels >= MinimumShiftPixels)) failures.Add(coordinate + ": Logical を +1 m 動かしても右へ動きません（" + shiftPixels.ToString("0.0") + " 画素）");
                        if (referencePixels >= 0 && originPixels > 0 && referencePixels > originPixels * 0.02)
                            failures.Add(coordinate + ": 原点の絵と違います（" + referencePixels + " 画素、対象 " + originPixels + " 画素の " + (100.0 * referencePixels / originPixels).ToString("0.0") + "%）");
                    }
                    else
                    {
                        // 安全域外（1e4 m 超）: スキンメッシュは有限 Proxy に未対応で、RenderProxyRegistry が「未対応」として隔離して描かないのが今の製品の仕様。
                        // 壊れた絵を出さずに隔離されていることを確かめる。描かれるようになったら、この期待を更新する。
                        if (objectPixels >= MinimumObjectPixels) failures.Add(coordinate + ": 1e4 m 超でスキンメッシュが描かれました（" + objectPixels + " 画素）。製品が対応した可能性があります。この期待（未対応として隔離）を更新してください");
                        else if (!smrUnsupported) failures.Add(coordinate + ": スキンメッシュが描かれないのに、未対応として隔離されていません（原因不明の消失）: " + smrDiag);
                    }

                    // 動かしたのは Logical だけで、アニメーションが Logical の値を書き換えていないこと。
                    if (!rootLogical.LocalPosition.Equals(rootPosition)) failures.Add(coordinate + ": Logical の位置が変わっています");
                }
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                scope?.Dispose();
                RadialSceneBatchRendererService.SetMode(previousMode);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = previousIgnore;
                ShaderUtil.allowAsyncCompilation = previousAsync;
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
                if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
                AssetDatabase.DeleteAsset(materialPath);
                if (sceneSetup != null && sceneSetup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            foreach (string message in unexpectedLogs.Distinct()) failures.Add("予期しないログ: " + message);
            File.WriteAllText(Path.Combine(runDirectory, "result.txt"), string.Join("\n", log) + "\n\nFAILURES:\n" + string.Join("\n", failures));
            Debug.Log("[LogicalSkinnedAnimation] " + runDirectory + "\n" + string.Join("\n", log));
            Assert.That(failures, Is.Empty, string.Join("\n", failures) + "\n--\n" + string.Join("\n", log));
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
