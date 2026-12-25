using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using ShaderType = UnityEditor.Rendering.ShaderType;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換した URP の手書き Shader が、物体の Motion Vectors を対数用の位置から書くことを、GPU の画像で測ります。
    /// Camera を中心とする対数の写像は方向を変えないので、期待値は、写像の無い投影での画面上の移動量と同じです。
    /// </summary>
    public sealed class RadialObjectMotionVectorGpuTests
    {
        private const int Width = 320;
        private const int Height = 180;
        private const float FieldOfView = 60f;
        private const float ViewShift = 0.08f;
        private const string UrpShaders = "Packages/com.unity.render-pipelines.universal/Shaders/";
        private const RenderingRegressionAuxiliaryBufferKind Motion = RenderingRegressionAuxiliaryBufferKind.MotionVectors;

        private readonly List<Object> m_Objects = new();
        private RenderPipelineAsset m_Pipeline;
        private bool m_WarpEnabled;
        private RadialSceneBatchBackendMode m_BatchMode;

        [SetUp]
        public void SetUp()
        {
            m_Pipeline = QualitySettings.renderPipeline;
            m_WarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            RadialGlobalRenderSystem.WarpEnabled = true;
            // 一時的な Material は BRG の対象外なので、通常の Renderer の経路を測ります。
            m_BatchMode = RadialBatchRendererRegistry.Mode;
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
        }

        [TearDown]
        public void TearDown()
        {
            QualitySettings.renderPipeline = m_Pipeline;
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
                if (m_Objects[i] != null) Object.DestroyImmediate(m_Objects[i]);
            m_Objects.Clear();
            RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabled;
            RadialBatchRendererRegistry.Mode = m_BatchMode;
        }

        /// <summary>
        /// 「前のコマ」の行列は Play 中だけ正しく進むので、1 回の Play で、標準の描画(対照)と、変換した Shader の全部の距離を測ります。
        /// </summary>
        [UnityTest, Category("GPU")]
        public IEnumerator ConvertedShader_WritesTheScreenMovementOfTheObject(
            [Values("Lit", "SimpleLit", "ComplexLit", "Unlit", "BakedLit")] string name)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("GPU が必要です。");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string converted = AssetDatabase.GetAssetPath(Convert(name));
            yield return new EnterPlayMode();
            var failures = new List<string>();
            yield return Measure(UrpShaders + name + ".shader", 10d, false, 1f, failures);
            foreach (double distance in new[] { 10d, 1.0e6d, 1.0e10d })
                yield return Measure(converted, distance, true, 1f, failures);
            yield return Measure(converted, 1.0e10d, true, 0.8f, failures);
            yield return Measure(converted, 1.0e10d, true, 0.2f, failures);
            yield return new ExitPlayMode();
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [UnityTest, Category("GPU")]
        public IEnumerator ConvertedGraph_WritesTheScreenMovementOfTheObject([Values("OmniGraphDepthFixtureUnlit", "OmniGraphDepthFixtureLit")] string name)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("GPU が必要です。");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string source = "Assets/Developer/Tests/EditMode/OmniManager/ShaderGraphDepth/" + name + ".shadergraph";
            string converted = OmniShaderGenerator.Generate(source);
            Assert.That(converted, Is.Not.Null);
            yield return new EnterPlayMode();
            var failures = new List<string>();
            yield return Measure(source, 10d, false, 1f, failures);
            foreach (double distance in new[] { 10d, 1.0e6d, 1.0e10d })
                yield return Measure(converted, distance, true, 1f, failures);
            yield return new ExitPlayMode();
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        /// <summary>
        /// Scene BRG は Graph を元のまま使うので、DOTS の経路も調べます。
        /// XRMotionVectors の Pass は、Spacewarp に対応する Build Target のときだけ URP が足すので、あれば調べます。
        /// </summary>
        [Test]
        public void ConvertedGraph_CompilesEveryMotionVectorPass(
            [Values("OmniGraphDepthFixtureUnlit", "OmniGraphDepthFixtureLit")] string name)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(OmniShaderGenerator.Generate(
                "Assets/Developer/Tests/EditMode/OmniManager/ShaderGraphDepth/" + name + ".shadergraph"));
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.keywordSpace.FindKeyword("DOTS_INSTANCING_ON").isValid, Is.True, "DOTS の変種が無い");
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            var passes = new List<string>();
            for (int i = 0; i < subshader.PassCount; i++)
            {
                ShaderData.Pass pass = subshader.GetPass(i);
                if (pass.Name != "MotionVectors" && pass.Name != "XRMotionVectors") continue;
                foreach (string[] keywords in new[] { new string[0], new[] { "DOTS_INSTANCING_ON" } })
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(
                            stage, keywords, ShaderCompilerPlatform.D3D12, BuildTarget.StandaloneWindows64);
                        Assert.That(info.Success, Is.True, $"{name} {pass.Name} [{string.Join(",", keywords)}] {stage}: " +
                            string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message)));
                    }
                passes.Add(pass.Name);
            }
            Assert.That(passes, Does.Contain("MotionVectors"));
        }

        [UnityTearDown]
        public IEnumerator LeavePlay()
        {
            if (Application.isPlaying) yield return new ExitPlayMode();
        }

        /// <summary>切り抜き、LOD の切り替え、XR 用の Pass を含めて、DirectX 12 でコンパイルできること。Scene BRG 用の版も調べます。</summary>
        [Test]
        public void ConvertedShader_CompilesEveryMotionVectorVariant(
            [Values("Lit", "SimpleLit", "ComplexLit", "Unlit", "BakedLit")] string name, [Values(false, true)] bool brg)
        {
            Shader shader = Convert(name);
            if (brg)
            {
                Assert.That(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.TryEnsureBrgShader(
                    shader, out Shader brgShader, out string error), Is.True, error);
                shader = brgShader;
            }
            // 変換器は、置き換える前の行をコメントで残します。
            string[] includes = System.Array.FindAll(File.ReadAllLines(AssetDatabase.GetAssetPath(shader)),
                line => line.TrimStart().StartsWith("#include") && line.Contains("ObjectMotionVectors.hlsl"));
            Assert.That(includes, Is.Not.Empty.And.All.Contains("/RadialObjectMotionVectors.hlsl"),
                name + " の動きの Pass は、対数用の計算だけを読みます。");
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            int compiled = 0;
            for (int i = 0; i < subshader.PassCount; i++)
            {
                ShaderData.Pass pass = subshader.GetPass(i);
                if (pass.Name != "MotionVectors" && pass.Name != "XRMotionVectors") continue;
                foreach (string[] optional in new[]
                         {
                             new string[0], new[] { "_ALPHATEST_ON" }, new[] { "LOD_FADE_CROSSFADE" },
                             new[] { "_ALPHATEST_ON", "LOD_FADE_CROSSFADE", "DOTS_INSTANCING_ON" },
                             new[] { "APPLICATION_SPACE_WARP_MOTION_TRANSPARENT" },
                         })
                {
                    // BRG 用の版は、DOTS の経路だけを持ちます。
                    string[] keywords = optional;
                    if (brg && System.Array.IndexOf(keywords, "DOTS_INSTANCING_ON") < 0)
                    {
                        System.Array.Resize(ref keywords, keywords.Length + 1);
                        keywords[keywords.Length - 1] = "DOTS_INSTANCING_ON";
                    }
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(
                            stage, keywords, ShaderCompilerPlatform.D3D12, BuildTarget.StandaloneWindows64);
                        Assert.That(info.Success, Is.True, $"{name} {pass.Name} [{string.Join(",", keywords)}] {stage}: " +
                            string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message)));
                        compiled++;
                    }
                }
            }
            Assert.That(compiled, Is.EqualTo(20), "2 Pass × 5 組 × 2 段");
        }

        private static Shader Convert(string name)
        {
            string output = OmniShaderGenerator.Generate(UrpShaders + name + ".shader");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
            Assert.That(shader, Is.Not.Null, name);
            return shader;
        }

        private T Own<T>(T value) where T : Object
        {
            m_Objects.Add(value);
            return value;
        }

        /// <param name="alpha">1 未満なら切り抜きを使います。0.5 より小さければ、対象は消え、動きも 0 になります。</param>
        private IEnumerator Measure(string shaderPath, double distance, bool radial, float alpha, List<string> failures)
        {
            bool visible = alpha > 0.5f;
            int firstObject = m_Objects.Count;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);

            var current = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var rendererData = Own(Object.Instantiate((UniversalRendererData)current.rendererDataList[0]));
            rendererData.rendererFeatures.Clear();
            rendererData.rendererFeatures.Add(Own(ScriptableObject.CreateInstance<RenderingRegressionAuxiliaryBufferFeature>()));
            var pipeline = Own(Object.Instantiate(current));
            var serialized = new SerializedObject(pipeline);
            SerializedProperty list = serialized.FindProperty("m_RendererDataList");
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = rendererData;
            serialized.FindProperty("m_DefaultRendererIndex").intValue = 0;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            QualitySettings.renderPipeline = pipeline;

            Camera camera = Own(new GameObject("Motion Camera")).AddComponent<Camera>();
            camera.enabled = false;
            // URP は、この部品を持つ Camera だけ、前のコマの行列を記録します。
            camera.GetUniversalAdditionalCameraData();
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowMSAA = false;
            RenderTexture target = Own(new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32));
            camera.targetTexture = target;
            camera.aspect = (float)Width / Height;
            if (radial)
            {
                RadialCamera driver = camera.gameObject.AddComponent<RadialCamera>();
                driver.farClip = RadialCamera.DefaultFarClip;
                driver.SetIdentityViewScale();
            }

            Light light = Own(new GameObject("Motion Light")).AddComponent<Light>();
            light.type = LightType.Directional;
            // 動きは頂点ごとに計算してつなぐので、4 頂点の大きな板では写像の曲がりが誤差になります。細かく分かれた板を使います。
            GameObject board = Own(GameObject.CreatePrimitive(PrimitiveType.Plane));
            board.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            Object.DestroyImmediate(board.GetComponent<Collider>());
            double viewWidth = 2d * distance * System.Math.Tan(FieldOfView * System.Math.PI / 360d) * Width / Height;
            board.transform.localScale = Vector3.one * (float)(viewWidth * 0.03d);
            var renderer = board.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            Material material = Own(new Material(shader));
            material.SetColor("_BaseColor", new Color(1f, 1f, 1f, alpha));
            material.SetShaderPassEnabled("MotionVectors", true);
            if (alpha < 1f)
            {
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", 0.5f);
                material.EnableKeyword("_ALPHATEST_ON");
            }
            renderer.sharedMaterial = material;
            Omni.Logical.Transform logical = radial ? Omni.Logical.Transform.AddTo(board) : null;

            const int frames = 6;
            Vector4 center = default;
            int lastFrame = -1, restarts = 0;
            for (int i = 0; i < frames; i++)
            {
                for (int wait = 0; Time.frameCount == lastFrame && wait < 600; wait++) yield return null;
                if (i > 0 && Time.frameCount != lastFrame + 1)
                {
                    Assert.That(++restarts, Is.LessThan(20), "前提: コマが 1 つずつ進みません。");
                    i = 0;
                }
                lastFrame = Time.frameCount;
                // 最後の 1 コマだけ動かします。画面を出さない起動では、Unity の「前のコマの行列」が最初の描画のまま進まないためです。
                double x = i == frames - 1 ? 0d : -ViewShift * 0.5d * viewWidth;
                if (radial) logical.LocalPosition = new Omni.Logical.Vector3(Scalar(x), Omni.Logical.Scalar.Zero, Scalar(distance));
                else board.transform.position = new Vector3((float)x, 0f, (float)distance);
                uint generation = RenderingRegressionAuxiliaryBufferFeature.RequestCapture(camera, Width, Height, Motion);
                camera.Render();
                Assert.That(RenderingRegressionAuxiliaryBufferFeature.TryGetCapturedTexture(
                    generation, Motion, out RenderTexture texture, out string reason), Is.True, reason);
                center = ReadCenter(texture);
                RenderingRegressionAuxiliaryBufferFeature.CancelCapture(generation);
            }

            Color color = ReadCenter(target);
            float expected = visible ? ViewShift * 0.5f : 0f;
            string label = $"{Path.GetFileNameWithoutExtension(shaderPath)} {(radial ? "対数" : "標準")} {distance:0.0e+0} m 不透明度 {alpha}: " +
                $"動き=({center.x:0.00000},{center.y:0.00000}) 期待=({expected:0.00000},0) 色={color} やり直し={restarts}";
            TestContext.WriteLine(label);
            if (color.r + color.g + color.b > 0.02f != visible) failures.Add("対象の写り方が違います。" + label);
            // NaN も失敗にするため、範囲内であることを条件にします。
            else if (!(Mathf.Abs(center.x - expected) < 0.001f && Mathf.Abs(center.y) < 0.001f)) failures.Add(label);
            for (int i = m_Objects.Count - 1; i >= firstObject; i--)
                if (m_Objects[i] is GameObject) Object.DestroyImmediate(m_Objects[i]);
        }

        private static Omni.Logical.Scalar Scalar(double value)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value, out Omni.Logical.Scalar result), Is.True);
            return result;
        }

        private static Color ReadCenter(RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            var read = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            try
            {
                RenderTexture.active = source;
                read.ReadPixels(new Rect(Width / 2, Height / 2, 1, 1), 0, 0);
                read.Apply();
                return read.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(read);
            }
        }
    }
}
