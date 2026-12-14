using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Terrain系Radial ShaderをMeshRendererで使うとき、Scene BRGがLegacyと同じ描画を
    /// SRP Batcher互換のsidecarで行うことを検証します。
    /// </summary>
    public sealed class RadialBrgTerrainInputRewriterTests
    {
        private const string ModuleRoot = "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/";
        private const int CaptureSize = 256;

        /// <summary>
        /// BRGとLegacyの差を比べる基準です。Terrain以外で既にBRG対応済みのLitを対照にします。
        /// </summary>
        private const string ControlScene = ModuleRoot + "03_Lit.unity";

        private static readonly string[] TerrainScenes =
        {
            ModuleRoot + "13_TerrainLit.unity",
            ModuleRoot + "14_TerrainLitAdd.unity",
            ModuleRoot + "15_TerrainLitBase.unity",
            ModuleRoot + "16_TerrainLitBasemapGen.unity"
        };

        [Serializable]
        private sealed class SceneReport
        {
            public string scene;
            public int legacyVisiblePixels;
            public int brgVisiblePixels;
            public int visibilityMismatchPixels;
            public int colorMismatchPixels;
            public float maximumColorDifference;
            public float meanColorDifference;
            public int brgMagentaPixels;
            public int ownedRenderers;
            public int residents;
            public string preparation;
            public string captureError;
            public List<string> sidecarShaders = new();
            public List<string> incompatibleSidecarShaders = new();
            public List<string> uninitializedSidecarShaders = new();
            public int standardVisiblePixels;
            public int warpDepthChangedPixels;
            public float maximumWarpDepthDifference;
            public bool legacyRadialActive;
            public bool brgRadialActive;
        }

        [Serializable]
        private sealed class RunReport
        {
            public string scope =
                "Standard rendering, no RadialCamera. Same temporary Camera captures Legacy then " +
                "Scene BRG. Visibility uses raw depth; color uses HDR linear max channel difference.";
            public float colorTolerance = ColorTolerance;
            public bool originalAsyncShaderCompilation;
            public bool radialCamera;
            public List<SceneReport> scenes = new();
        }

        private RadialSceneBatchBackendMode m_OriginalBackend;
        private bool m_OriginalAsyncCompilation;
        private readonly List<Scene> m_OpenedScenes = new();

        [SetUp]
        public void SetUp()
        {
            m_OriginalBackend = RadialBatchRendererRegistry.Mode;
            m_OriginalAsyncCompilation = ShaderUtil.allowAsyncCompilation;
        }

        /// <summary>
        /// 撮影途中の失敗でも、開いた検証Scene、backend、Shaderの非同期compile設定を戻します。
        /// 入れ子のIEnumeratorで例外が出ると外側のfinallyが走らないため、TearDownで復元します。
        /// </summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int index = m_OpenedScenes.Count - 1; index >= 0; index--)
            {
                Scene scene = m_OpenedScenes[index];
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }

            m_OpenedScenes.Clear();
            RadialSceneBatchRendererService.SetMode(m_OriginalBackend);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            ShaderUtil.allowAsyncCompilation = m_OriginalAsyncCompilation;
            yield return null;
        }

        [Test]
        public void GetGeneratedIncludePath()
        {
            //Radial ShaderのGUIDごとに、BRG生成物配下の別ファイルへ分けるテスト
            string path = RadialBrgTerrainInputRewriter.GetGeneratedIncludePath("abc");
            StringAssert.StartsWith("Assets/Radial/BRG/Hlsl/", path);
            StringAssert.EndsWith("/TerrainLitInput_abc.hlsl", path);
        }

        [Test]
        public void ContainsSourceInclude()
        {
            {
                //URPのTerrainLitInput includeを検出するテスト
                Assert.That(
                    RadialBrgTerrainInputRewriter.ContainsSourceInclude(
                        "#include \"" + RadialBrgTerrainInputRewriter.SourceIncludePath + "\"\n"),
                    Is.True);
            }
            {
                //別のincludeやコメント中の文字列は検出しないテスト
                Assert.That(
                    RadialBrgTerrainInputRewriter.ContainsSourceInclude(
                        "// " + RadialBrgTerrainInputRewriter.SourceIncludePath + "\n" +
                        "#include \"Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl\"\n"),
                    Is.False);
            }
        }

        [Test]
        public void RewriteIncludes()
        {
            const string target = "Assets/Radial/BRG/Hlsl/Test/TerrainLitInput_abc.hlsl";
            {
                //URPのTerrainLitInput includeを、include_with_pragmasも含めて指定した複製へ置き換えるテスト
                string source =
                    "#include \"" + RadialBrgTerrainInputRewriter.SourceIncludePath + "\"\n" +
                    "    #include_with_pragmas \"" + RadialBrgTerrainInputRewriter.SourceIncludePath +
                    "\"\n";
                string result = RadialBrgTerrainInputRewriter.RewriteIncludes(
                    source, target, out bool rewritten);
                Assert.That(rewritten, Is.True);
                StringAssert.DoesNotContain(RadialBrgTerrainInputRewriter.SourceIncludePath, result);
                Assert.That(
                    result.Split(new[] { target }, StringSplitOptions.None).Length - 1,
                    Is.EqualTo(2));
                StringAssert.DoesNotContain("#include_with_pragmas", result);
            }
            {
                //Terrain以外のincludeは変更しないテスト
                const string source =
                    "#include \"Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl\"\n";
                string result = RadialBrgTerrainInputRewriter.RewriteIncludes(
                    source, target, out bool rewritten);
                Assert.That(rewritten, Is.False);
                Assert.That(result, Is.EqualTo(source));
            }
        }

        [Test]
        public void ExtractDeclaredProperties()
        {
            const string shader =
                "Shader \"Test\"\n{\n    Properties\n    {\n" +
                "        [HideInInspector] _Control(\"Control\", 2D) = \"red\" {}\n" +
                "        [Gamma] _Metallic0(\"Metallic 0\", Range(0.0, 1.0)) = 0.0\n" +
                "        _BaseColor(\"Color\", Color) = (1,1,1,1)\n" +
                "    }\n    SubShader\n    {\n        // _NotAProperty(\"x\", Float) = 0\n    }\n}\n";
            HashSet<string> declared = RadialBrgTerrainInputRewriter.ExtractDeclaredProperties(shader);
            {
                //Textureは_STと_TexelSizeも宣言済みとして扱うテスト
                Assert.That(declared, Does.Contain("_Control"));
                Assert.That(declared, Does.Contain("_Control_ST"));
                Assert.That(declared, Does.Contain("_Control_TexelSize"));
            }
            {
                //属性付き・Range・Colorのpropertyを読み、Propertiesの外は読まないテスト
                Assert.That(declared, Does.Contain("_Metallic0"));
                Assert.That(declared, Does.Contain("_BaseColor"));
                Assert.That(declared, Does.Not.Contain("_NotAProperty"));
                Assert.That(declared, Does.Not.Contain("_BaseColor_ST"));
            }
        }

        [Test]
        public void TryBuild()
        {
            string sourceText = File.ReadAllText(
                FileUtil.GetPhysicalPath(RadialBrgTerrainInputRewriter.SourceIncludePath));
            {
                //Radial TerrainLitのPropertiesに宣言された変数だけをUnityPerMaterialへ移すテスト
                HashSet<string> declared = RadialBrgTerrainInputRewriter.ExtractDeclaredProperties(
                    File.ReadAllText(
                        RadialTestShaders.Path("Shaders/Terrain/TerrainLit.shader")));
                bool built = RadialBrgTerrainInputRewriter.TryBuild(
                    sourceText, declared, out string generated, out List<string> moved, out string reason);
                Assert.That(built, Is.True, reason);
                string material = ExtractBlock(generated, "UnityPerMaterial");
                string terrain = ExtractBlock(generated, "_Terrain");
                foreach (string name in new[]
                         {
                             "_Splat0_ST", "_Splat3_ST", "_Control_ST", "_Control_TexelSize",
                             "_Metallic0", "_Smoothness3", "_HeightTransition", "_NumLayersCount"
                         })
                {
                    Assert.That(moved, Does.Contain(name));
                    Assert.That(Regex.IsMatch(material, @"\b" + name + @"\b"), Is.True, name);
                    Assert.That(Regex.IsMatch(terrain, @"\b" + name + @"\b"), Is.False, name);
                }

                foreach (string name in new[]
                         {
                             "_SmoothnessSource2", "_LayerHasMask0", "_NormalScale0",
                             "_TerrainHeightmapScale", "_TerrainHeightmapRecipSize", "_ObjectId"
                         })
                {
                    Assert.That(Regex.IsMatch(material, @"\b" + name + @"\b"), Is.False, name);
                    Assert.That(Regex.IsMatch(terrain, @"\b" + name + @"\b"), Is.True, name);
                }

                StringAssert.Contains("#ifndef UNIVERSAL_TERRAIN_LIT_INPUT_INCLUDED", generated);
                StringAssert.Contains("#ifdef SCENESELECTIONPASS", terrain);
            }
            {
                //Terrain変数をPropertiesに持たないShaderでは、移す変数が0件になるテスト
                bool built = RadialBrgTerrainInputRewriter.TryBuild(
                    sourceText, new HashSet<string> { "_MainTex", "_BaseColor" },
                    out _, out List<string> moved, out string reason);
                Assert.That(built, Is.True, reason);
                Assert.That(moved, Is.Empty);
            }
            {
                //_Terrainブロックが無い版では部分変換せず失敗するテスト
                const string source =
                    "CBUFFER_START(UnityPerMaterial)\n    float4 _MainTex_ST;\nCBUFFER_END\n";
                Assert.That(
                    RadialBrgTerrainInputRewriter.TryBuild(
                        source, new HashSet<string>(), out _, out _, out string reason),
                    Is.False);
                StringAssert.Contains("_Terrain", reason);
            }
            {
                //条件付きのMaterial propertyはPassごとの形が変わるため移さず失敗するテスト
                const string source =
                    "CBUFFER_START(UnityPerMaterial)\n    float4 _MainTex_ST;\nCBUFFER_END\n" +
                    "CBUFFER_START(_Terrain)\n#ifdef TEST_PASS\n    half4 _Splat0_ST;\n#endif\nCBUFFER_END\n";
                Assert.That(
                    RadialBrgTerrainInputRewriter.TryBuild(
                        source, new HashSet<string> { "_Splat0_ST" }, out _, out _, out string reason),
                    Is.False);
                StringAssert.Contains("_Splat0_ST", reason);
            }
            {
                //_Terrain直下の未知のpreprocessor directiveは推測で扱わず失敗するテスト
                const string source =
                    "CBUFFER_START(UnityPerMaterial)\n    float4 _MainTex_ST;\nCBUFFER_END\n" +
                    "CBUFFER_START(_Terrain)\n    half4 _Splat0_ST;\n#define OMNI_TEST 1\nCBUFFER_END\n";
                Assert.That(
                    RadialBrgTerrainInputRewriter.TryBuild(
                        source, new HashSet<string> { "_Splat0_ST" }, out _, out _, out string reason),
                    Is.False);
                StringAssert.Contains("#define OMNI_TEST", reason);
            }
            {
                //解析できない宣言にMaterial propertyが含まれる場合は失敗するテスト
                const string source =
                    "CBUFFER_START(UnityPerMaterial)\n    float4 _MainTex_ST;\nCBUFFER_END\n" +
                    "CBUFFER_START(_Terrain)\n    TEST_MACRO(_Splat0_ST)\nCBUFFER_END\n";
                Assert.That(
                    RadialBrgTerrainInputRewriter.TryBuild(
                        source, new HashSet<string> { "_Splat0_ST" }, out _, out _, out string reason),
                    Is.False);
                StringAssert.Contains("TEST_MACRO", reason);
            }
        }

        private static string ExtractBlock(string text, string name)
        {
            Match match = Regex.Match(
                text,
                @"(?ms)^[ \t]*CBUFFER_START\(" + Regex.Escape(name) + @"\)(?<body>.*?)CBUFFER_END");
            Assert.That(match.Success, Is.True, name);
            return match.Groups["body"].Value;
        }

        /// <summary>1画素の色差をこれ以上とみなす閾値（HDR線形、最大チャンネル差）です。</summary>
        private const float ColorTolerance = 0.02f;

        /// <summary>片面の Lit Quad で、鏡像化と復元の各フレームに深度を描くことを確認します。</summary>
        [UnityTest]
        public IEnumerator LitQuads_SignedScaleChangesKeepDrawingWithBrg()
        {
            Assert.That(SceneManager.GetSceneByPath(ControlScene).isLoaded, Is.False);
            Scene scene = EditorSceneManager.OpenScene(ControlScene, OpenSceneMode.Additive);
            m_OpenedScenes.Add(scene);
            Material material = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (renderer.name.StartsWith("Source - ", StringComparison.Ordinal))
                    {
                        material = renderer.sharedMaterial;
                    }
                }
            }
            Assert.That(material, Is.Not.Null, ControlScene);

            const int layer = 28;
            var cameraObject = new GameObject("BRG Signed Scale Camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.transform.position = new Vector3(0f, 0f, -4f);
            camera.cullingMask = 1 << layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.fieldOfView = 50f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            cameraObject.AddComponent<RadialCamera>();
            MeshRenderer[] quads = new MeshRenderer[2];
            for (int i = 0; i < quads.Length; i++)
            {
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                SceneManager.MoveGameObjectToScene(quad, scene);
                quad.layer = layer;
                quad.transform.position = new Vector3(i == 0 ? -0.9f : 0.9f, 0f, 0f);
                quads[i] = quad.GetComponent<MeshRenderer>();
                quads[i].sharedMaterial = material;
            }
            Assert.That(TryAssignRadialMaterials(new List<MeshRenderer>(quads), out string materialError),
                Is.True, materialError);
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(quads[1].gameObject);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(-1.0, out var negativeOne), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1.0, out var one), Is.True);
            string directory = Path.Combine("TestResults", "BrgSignedScale", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            ShaderUtil.allowAsyncCompilation = false;
            var preparation = new SceneReport();

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return WaitForPreparationBoundary(preparation);
            Assert.That(preparation.captureError, Is.Null.Or.Empty);
            using var legacy = LightingVerificationCaptureService.CaptureHdr(
                camera, quads[0], directory, "legacy-positive", CaptureSize, CaptureSize, captureRendererMask: false);
            Assert.That(legacy.RadialActive, Is.True);
            int[] reference = CountQuadDepthPixels(legacy);
            Assert.That(reference, Has.All.GreaterThan(CaptureSize), directory);

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return WaitForPreparationBoundary(preparation);
            Assert.That(preparation.captureError, Is.Null.Or.Empty);
            var recorded = new List<string> { "legacy-positive " + string.Join(",", reference) };
            for (int phase = 0; phase < 3; phase++)
            {
                quads[0].transform.localScale = new Vector3(phase == 1 ? -1f : 1f, 1f, 1f);
                logical.LocalScale = new Omni.Logical.Vector3(phase == 1 ? negativeOne : one, one, one);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Assert.That(quads[0].forceRenderingOff && quads[1].forceRenderingOff, Is.True, directory);
                string stem = "brg-" + phase;
                using var capture = LightingVerificationCaptureService.CaptureHdr(
                    camera, quads[0], directory, stem, CaptureSize, CaptureSize, captureRendererMask: false);
                int[] actual = CountQuadDepthPixels(capture);
                recorded.Add(stem + " " + string.Join(",", actual));
                File.WriteAllLines(Path.Combine(directory, "depth-pixels.txt"), recorded);
                Assert.That(capture.RadialActive, Is.True, stem);
                for (int side = 0; side < actual.Length; side++)
                {
                    // 片面 Quad の消失を検出します。鏡像化前後の輪郭の丸め差は既存の比較と同じく1行分までです。
                    Assert.That(actual[side], Is.EqualTo(reference[side]).Within(CaptureSize), stem + " " + directory);
                }
            }
        }

        private static int[] CountQuadDepthPixels(LightingVerificationCaptureService.Capture capture)
        {
            var counts = new int[2];
            for (int pixel = 0; pixel < capture.DepthPixels.Length; pixel++)
            {
                if (IsVisibleDepth(capture.DepthPixels[pixel].g))
                {
                    counts[pixel % capture.Width < capture.Width / 2 ? 0 : 1]++;
                }
            }
            return counts;
        }

        /// <summary>
        /// Terrain 4種の検証Sceneで、BRGがLegacyと同じ可視形状と色を描き、BRGの描画拒否や
        /// マゼンタを出さず、sidecar ShaderがSRP Batcher互換であることを確認します。
        /// 03_Litを対照とし、Terrainの差はLitの差を超えてはいけません。
        /// </summary>
        [UnityTest]
        public IEnumerator TerrainModules_BrgDrawMatchesLegacy()
        {
            return RunModules(radialCamera: false);
        }

        /// <summary>
        /// RadialCamera（対数描画）でも同じ比較を行います。各RendererへRadial Materialを一時的に
        /// 割り当て（Sceneは保存しません）、Legacy・RadialCamera無効の画像と比べて写像が実際に
        /// 効いたことを確認したうえで、LegacyとBRGの対数描画を比較します。
        /// </summary>
        [UnityTest]
        public IEnumerator TerrainModules_RadialCameraBrgDrawMatchesLegacy()
        {
            return RunModules(radialCamera: true);
        }

        private IEnumerator RunModules(bool radialCamera)
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "未保存Sceneがあるため開始しません: " + SceneManager.GetSceneAt(index).path);
            }

            string suffix = string.Empty;
            if (radialCamera)
            {
                suffix = "-radial";
            }

            string directory = Path.Combine(
                "TestResults",
                "BrgTerrainInput",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + suffix);
            Directory.CreateDirectory(directory);
            var run = new RunReport
            {
                originalAsyncShaderCompilation = m_OriginalAsyncCompilation,
                radialCamera = radialCamera
            };
            var scenes = new List<string> { ControlScene };
            scenes.AddRange(TerrainScenes);
            ShaderUtil.allowAsyncCompilation = false;
            foreach (string scenePath in scenes)
            {
                // 既に開いているSceneを加算で開くと同じSceneが返り、利用者の作業中Sceneへ
                // 一時カメラやMaterial参照を加えてしまうため、変更せずに止めます。
                Assert.That(
                    SceneManager.GetSceneByPath(scenePath).isLoaded,
                    Is.False,
                    "検証Sceneが既に開いているため開始しません: " + scenePath);
            }

            foreach (string scenePath in scenes)
            {
                var report = new SceneReport { scene = scenePath };
                run.scenes.Add(report);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                m_OpenedScenes.Add(scene);
                yield return CaptureScene(scene, directory, report, radialCamera);
                File.WriteAllText(
                    Path.Combine(directory, "report.json"), JsonUtility.ToJson(run, true));
                EditorSceneManager.CloseScene(scene, true);
                m_OpenedScenes.Remove(scene);
            }

            SceneReport control = run.scenes[0];
            foreach (SceneReport report in run.scenes)
            {
                string label = report.scene + " (" + directory + ")";
                Assert.That(report.captureError, Is.Null.Or.Empty, label);
                Assert.That(report.incompatibleSidecarShaders, Is.Empty, label);
                Assert.That(report.legacyVisiblePixels, Is.GreaterThan(CaptureSize * 4), label);
                Assert.That(report.brgVisiblePixels, Is.GreaterThan(CaptureSize * 4), label);
                Assert.That(report.ownedRenderers, Is.GreaterThan(0), label);
                Assert.That(report.brgMagentaPixels, Is.Zero, label);
                Assert.That(
                    report.visibilityMismatchPixels,
                    Is.LessThanOrEqualTo(Math.Max(control.visibilityMismatchPixels, CaptureSize)),
                    label);
                Assert.That(
                    report.colorMismatchPixels,
                    Is.LessThanOrEqualTo(Math.Max(control.colorMismatchPixels, CaptureSize)),
                    label);
                if (radialCamera)
                {
                    Assert.That(report.legacyRadialActive, Is.True, label);
                    Assert.That(report.brgRadialActive, Is.True, label);
                    Assert.That(
                        report.warpDepthChangedPixels,
                        Is.GreaterThan(CaptureSize * 4),
                        "RadialCameraの写像が深度に現れていません。標準描画との比較になっていないか確認します: " +
                        label);
                }
            }
        }

        private static IEnumerator CaptureScene(
            Scene scene,
            string directory,
            SceneReport report,
            bool radialCamera)
        {
            var renderers = new List<MeshRenderer>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                renderers.AddRange(root.GetComponentsInChildren<MeshRenderer>(false));
            }

            if (renderers.Count == 0)
            {
                report.captureError = "No MeshRenderer in " + scene.path;
                yield break;
            }

            Bounds bounds = renderers[0].bounds;
            foreach (MeshRenderer renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
            }

            var cameraObject = new GameObject("BRG Terrain Input Test Camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            Camera camera = cameraObject.AddComponent<Camera>();
            float radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
            camera.transform.position =
                bounds.center + new Vector3(0f, 1.1f, -1.4f).normalized * (radius * 2.6f);
            camera.transform.LookAt(bounds.center);
            camera.fieldOfView = 40f;
            camera.nearClipPlane = Mathf.Max(0.01f, radius * 0.05f);
            camera.farClipPlane = radius * 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            string stem = Path.GetFileNameWithoutExtension(scene.path);
            RadialCamera radial = null;
            if (radialCamera)
            {
                if (!TryAssignRadialMaterials(renderers, out string materialError))
                {
                    report.captureError = materialError;
                    yield break;
                }

                radial = cameraObject.AddComponent<RadialCamera>();
                radial.enabled = false;
            }

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return WaitForPreparationBoundary(report);
            if (!string.IsNullOrEmpty(report.captureError))
            {
                yield break;
            }

            LightingVerificationCaptureService.Capture standard = null;
            if (radialCamera)
            {
                standard = LightingVerificationCaptureService.CaptureHdr(
                    camera, renderers[0], directory, stem + "-legacy-standard",
                    CaptureSize, CaptureSize,
                    requireInputBuffers: true, captureRendererMask: false);
                radial.enabled = true;
                yield return WaitForPreparationBoundary(report);
                if (!string.IsNullOrEmpty(report.captureError))
                {
                    yield break;
                }
            }

            LightingVerificationCaptureService.Capture legacy =
                LightingVerificationCaptureService.CaptureHdr(
                    camera, renderers[0], directory, stem + "-legacy", CaptureSize, CaptureSize,
                    requireInputBuffers: true, captureRendererMask: false);
            report.legacyRadialActive = legacy.HasRadialSnapshot && legacy.RadialActive;
            if (standard != null)
            {
                // 自己中心Radialは視線方向を保つため、画面上の形はStandardと同じです
                // （OmniUniversalInvariants）。写像が効いたことは、同じ画素の深度の変化で確かめます。
                const float depthTolerance = 1e-4f;
                for (int pixel = 0; pixel < standard.DepthPixels.Length; pixel++)
                {
                    float standardDepth = standard.DepthPixels[pixel].g;
                    float radialDepth = legacy.DepthPixels[pixel].g;
                    bool standardVisible = IsVisibleDepth(standardDepth);
                    if (standardVisible)
                    {
                        report.standardVisiblePixels++;
                    }

                    if (!standardVisible || !IsVisibleDepth(radialDepth))
                    {
                        continue;
                    }

                    float difference = Mathf.Abs(standardDepth - radialDepth);
                    report.maximumWarpDepthDifference =
                        Mathf.Max(report.maximumWarpDepthDifference, difference);
                    if (difference > depthTolerance)
                    {
                        report.warpDepthChangedPixels++;
                    }
                }
            }

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            try
            {
                report.preparation =
                    RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            }
            catch (Exception exception)
            {
                report.captureError = exception.Message;
                yield break;
            }

            RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return WaitForPreparationBoundary(report);
            if (!string.IsNullOrEmpty(report.captureError))
            {
                yield break;
            }

            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer.forceRenderingOff)
                {
                    report.ownedRenderers++;
                }
            }

            report.residents = RadialSceneBatchRendererService.ResidentInstanceCount;
            LightingVerificationCaptureService.Capture brg =
                LightingVerificationCaptureService.CaptureHdr(
                    camera, renderers[0], directory, stem + "-brg", CaptureSize, CaptureSize,
                    requireInputBuffers: true, captureRendererMask: false);
            report.brgRadialActive = brg.HasRadialSnapshot && brg.RadialActive;
            Compare(legacy, brg, report);
            RecordSidecarShaders(scene, report);
        }

        /// <summary>
        /// 各slotの元MaterialをRadial Materialへ置き換えます。Scene上の参照だけを変え、Sceneは保存しません。
        /// Radial Material自体は製品の対数切替と同じ生成経路で確保します。
        /// </summary>
        private static bool TryAssignRadialMaterials(
            List<MeshRenderer> renderers,
            out string reason)
        {
            reason = string.Empty;
            foreach (MeshRenderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    if (materials[index] == null)
                    {
                        continue;
                    }

                    if (!RadialMaterialPreparationService.TryEnsure(
                            materials[index],
                            regenerateShader: false,
                            out Material generated,
                            out _,
                            out reason) ||
                        generated == null)
                    {
                        reason = "Radial Material is unavailable for " +
                            AssetDatabase.GetAssetPath(materials[index]) + ": " + reason;
                        return false;
                    }

                    materials[index] = generated;
                }

                renderer.sharedMaterials = materials;
            }

            return true;
        }

        /// <summary>
        /// Scene open等で予約されたsidecar準備とMaterial準備が完了した更新境界まで、有限回だけ待ちます。
        /// 準備中はRadialGlobalRenderSystemが非Radial Rendererを安全側で非表示にするため、
        /// その途中の画像を比較しません。上限を超えたら失敗として記録します。
        /// </summary>
        private static IEnumerator WaitForPreparationBoundary(SceneReport report)
        {
            const int maximumUpdates = 120;
            yield return null;
            for (int update = 0; update < maximumUpdates; update++)
            {
                if (!RadialSceneBrgEditorIntegration.IsPreparationInProgress &&
                    !RadialMaterialPreparationState.IsPending &&
                    !EditorApplication.isCompiling && !EditorApplication.isUpdating)
                {
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            report.captureError =
                "Scene BRG / material preparation did not settle within " + maximumUpdates +
                " editor updates.";
        }

        private static void Compare(
            LightingVerificationCaptureService.Capture legacy,
            LightingVerificationCaptureService.Capture brg,
            SceneReport report)
        {
            double sum = 0d;
            int compared = 0;
            for (int pixel = 0; pixel < legacy.Pixels.Length; pixel++)
            {
                bool legacyVisible = IsVisibleDepth(legacy.DepthPixels[pixel].g);
                bool brgVisible = IsVisibleDepth(brg.DepthPixels[pixel].g);
                if (legacyVisible)
                {
                    report.legacyVisiblePixels++;
                }

                if (brgVisible)
                {
                    report.brgVisiblePixels++;
                    Color color = brg.Pixels[pixel];
                    if (color.r > 0.8f && color.b > 0.8f && color.g < 0.1f)
                    {
                        report.brgMagentaPixels++;
                    }
                }

                if (legacyVisible != brgVisible)
                {
                    report.visibilityMismatchPixels++;
                    continue;
                }

                if (!legacyVisible)
                {
                    continue;
                }

                Color a = legacy.Pixels[pixel];
                Color b = brg.Pixels[pixel];
                float difference = Mathf.Max(
                    Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
                report.maximumColorDifference = Mathf.Max(report.maximumColorDifference, difference);
                sum += difference;
                compared++;
                if (difference > ColorTolerance)
                {
                    report.colorMismatchPixels++;
                }
            }

            if (compared > 0)
            {
                report.meanColorDifference = (float)(sum / compared);
            }
        }

        /// <summary>
        /// 描画後のSRP Batcher互換コードを記録します。Unityは公開APIを持たないため、Inspectorと同じ
        /// 内部APIを読みます。0は互換、1は「Not initialized」（まだ判定されていない）で合否の根拠に
        /// ならないため別に記録し、それ以外の明確な非互換だけを失敗にします。描画の受理は、BRGの
        /// 拒否エラーログが無いこと、マゼンタが無いこと、Legacyとの画像一致で別に確認します。
        /// </summary>
        private static void RecordSidecarShaders(Scene scene, SceneReport report)
        {
            const BindingFlags flags =
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo code = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode", flags);
            MethodInfo issue = typeof(ShaderUtil).GetMethod(
                "GetSRPBatcherCompatibilityIssueReason", flags);
            MethodInfo active = typeof(ShaderUtil).GetMethod("GetShaderActiveSubshaderIndex", flags);
            if (code == null)
            {
                report.captureError = "SRP Batcher compatibility code is unavailable.";
                return;
            }

            var seen = new HashSet<Shader>();
            foreach (Material source in
                     RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(scene))
            {
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
                Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(
                    $"Assets/Radial/BRG/Materials/{guid}_BRG.mat");
                if (sidecar == null)
                {
                    report.incompatibleSidecarShaders.Add(
                        "missing sidecar: " + AssetDatabase.GetAssetPath(source));
                    continue;
                }

                if (!seen.Add(sidecar.shader))
                {
                    continue;
                }

                int subshader = 0;
                if (active != null)
                {
                    subshader = (int)active.Invoke(null, new object[] { sidecar.shader });
                }

                int result = (int)code.Invoke(null, new object[] { sidecar.shader, subshader });
                string reason = string.Empty;
                if (result != 0 && issue != null)
                {
                    reason = (string)issue.Invoke(
                        null, new object[] { sidecar.shader, subshader, result });
                }

                string line = $"{AssetDatabase.GetAssetPath(sidecar.shader)} code={result} {reason}";
                report.sidecarShaders.Add(line);
                const int notInitialized = 1;
                if (result == notInitialized)
                {
                    report.uninitializedSidecarShaders.Add(line);
                }
                else if (result != 0)
                {
                    report.incompatibleSidecarShaders.Add(line);
                }
            }
        }

        private static bool IsVisibleDepth(float raw)
        {
            if (SystemInfo.usesReversedZBuffer)
            {
                return raw > 1e-7f;
            }

            return raw < 1f - 1e-7f;
        }
    }
}
