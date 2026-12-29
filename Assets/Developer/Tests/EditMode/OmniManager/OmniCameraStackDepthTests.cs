using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>重ねる Camera が前の Camera の深度と比較する場合にだけ、H2 を使わないことを実画像で確かめます。</summary>
    public sealed class OmniCameraStackDepthTests
    {
        private const int Size = 128;
        private const int BaseLayer = 28, OverlayLayer = 29, SecondLayer = 30;
        private readonly List<Object> m_Assets = new();
        private RenderPipelineAsset m_OldQuality;
        private RenderTexture m_Target;
        private Shader m_Shader;

        [SetUp]
        public void SetUp()
        {
            m_OldQuality = QualitySettings.renderPipeline;
            if (!OmniCameraDepthSampling.SupportsH2Device || !OmniCameraDepthSampling.UseH2)
                Assert.Ignore("H2 is not available on this device.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            m_Shader = RadialTestShaders.Load("Shaders/Unlit.shader");
        }

        [TearDown]
        public void TearDown()
        {
            OmniCameraDepthSampling.ForcePerspectiveDepthForTests = false;
            QualitySettings.renderPipeline = m_OldQuality;
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (var asset in m_Assets.AsEnumerable().Reverse())
                if (asset) Object.DestroyImmediate(asset);
            m_Assets.Clear();
        }

        // 青い板は赤い板より奥にあります。深度を消した後なら青が見え、共有するなら赤が残ります。
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, true, true)]
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, true, false)]
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, false, true)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt, true, true)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt, true, false)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt, false, true)]
        [TestCase(GraphicsFormat.D16_UNorm, true, true)]
        [TestCase(GraphicsFormat.D16_UNorm, false, true)]
        public void OverlayUsesH2OnlyWhenItDoesNotShareDepth(GraphicsFormat format, bool clears, bool radialOverlay)
        {
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            var overlay = CreateCamera("Overlay", OverlayLayer, radialOverlay);
            Stack(main, (overlay, clears));
            CreatePlate(BaseLayer, 20, 0, Color.red);
            CreatePlate(OverlayLayer, 40, 0, Color.blue);
            CreatePlate(OverlayLayer, 10, 4, Color.green);

            var pixels = Render(main);

            AssertEncoding(main, format, clears);
            AssertEncoding(overlay, format, clears && radialOverlay);
            AssertPixel(pixels, 64, 64, clears ? Color.blue : Color.red, "overlap");
            AssertPixel(pixels, 104, 64, Color.green, "nearer overlay plate");
            AssertPixel(pixels, 64, 4, Color.gray, "base background");
        }

        // 影を描く Camera だけが投影の Far を影の距離まで広げると、共有する深度の値がずれて前後が入れ替わります。
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void SharedDepthKeepsOrderWhenOnlyOneCameraRendersShadows(bool baseShadows, bool overlayShadows)
        {
            UsePipeline(GraphicsFormat.D32_SFloat_S8_UInt);
            using (var settings = new SerializedObject(QualitySettings.renderPipeline))
            {
                settings.FindProperty("m_MainLightShadowsSupported").boolValue = true;
                settings.FindProperty("m_ShadowDistance").floatValue = 50;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            var main = CreateCamera("Base", BaseLayer, true);
            var overlay = CreateCamera("Overlay", OverlayLayer, true);
            foreach (var camera in new[] { main, overlay })
                camera.GetComponent<RadialCamera>().farClip = LogicalTestValues.Scalar("1000");
            main.GetUniversalAdditionalCameraData().renderShadows = baseShadows;
            overlay.GetUniversalAdditionalCameraData().renderShadows = overlayShadows;
            Stack(main, (overlay, false));
            CreatePlate(BaseLayer, 20, -6, Color.red);
            CreatePlate(BaseLayer, 20, 6, Color.red);
            CreatePlate(OverlayLayer, 19, -5.7f, Color.blue);
            CreatePlate(OverlayLayer, 21, 6.3f, Color.green);

            var pixels = Render(main);

            AssertPixel(pixels, 31, 64, Color.blue, "nearer overlay plate");
            AssertPixel(pixels, 97, 64, Color.red, "farther overlay plate");
        }

        [Test]
        public void LaterSharedOverlayKeepsWholeStackOnTheExistingEncoding()
        {
            const GraphicsFormat format = GraphicsFormat.D32_SFloat_S8_UInt;
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            var first = CreateCamera("Clears", OverlayLayer, true);
            var second = CreateCamera("Shares", SecondLayer, true);
            Stack(main, (first, true), (second, false));
            CreatePlate(BaseLayer, 20, 0, Color.red);
            CreatePlate(OverlayLayer, 30, 0, Color.blue);
            CreatePlate(SecondLayer, 40, 0, Color.green);

            AssertPixel(Render(main), 64, 64, Color.blue, "shared depth");
            AssertEncoding(main, format, false);
            AssertEncoding(first, format, false);
            AssertEncoding(second, format, false);

            second.gameObject.SetActive(false);
            AssertPixel(Render(main), 64, 64, Color.blue, "disabled overlay");
            AssertEncoding(main, format, true);
            AssertEncoding(first, format, true);

            second.gameObject.SetActive(true);
            SetClearDepth(second, true);
            AssertPixel(Render(main), 64, 64, Color.green, "all overlays clear");
            AssertEncoding(main, format, true);
            AssertEncoding(first, format, true);
            AssertEncoding(second, format, true);
        }

        [Test]
        public void ClearedOverlayKeepsBasePixelsAndDoesNotRedrawSky()
        {
            const GraphicsFormat format = GraphicsFormat.D32_SFloat_S8_UInt;
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            var overlay = CreateCamera("Overlay", OverlayLayer, true);
            overlay.clearFlags = CameraClearFlags.Skybox;
            var sky = Track(new Material(Shader.Find("Skybox/Procedural")));
            overlay.gameObject.AddComponent<Skybox>().material = sky;
            CreatePlate(BaseLayer, 20, 0, Color.red);
            CreatePlate(OverlayLayer, 10, 4, Color.green);
            var alone = Render(main);
            Stack(main, (overlay, true));
            var stacked = Render(main);

            AssertEncoding(overlay, format, true);
            Assert.That(overlay.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
            int green = 0;
            for (int i = 0; i < stacked.Length; i++)
            {
                if (stacked[i].g > .9f && stacked[i].r < .1f) { green++; continue; }
                Assert.That(Difference(stacked[i], alone[i]), Is.LessThan(.01f), $"pixel {i % Size},{i / Size}");
            }
            Assert.That(green, Is.GreaterThan(100));
        }

        // 空は通常の透視深度で描かれるので、H2 の遠い面を覆わないことを、近い面と遠い面の両方で確かめます。
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt)]
        [TestCase(GraphicsFormat.D16_UNorm)]
        public void SkyStaysBehindNearAndFarPlates(GraphicsFormat format)
        {
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            main.clearFlags = CameraClearFlags.Skybox;
            main.gameObject.AddComponent<Skybox>().material = Track(new Material(Shader.Find("Skybox/Procedural")));
            CreatePlate(BaseLayer, 1, .6f, Color.green);
            CreatePlate(BaseLayer, 1e6f, 0, Color.red);

            var h2 = Render(main);
            AssertEncoding(main, format, true);
            Assert.That(main.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
            Color[] existing;
            OmniCameraDepthSampling.ForcePerspectiveDepthForTests = true;
            try { existing = Render(main); }
            finally { OmniCameraDepthSampling.ForcePerspectiveDepthForTests = false; }

            AssertPixel(h2, 64, 64, Color.red, "far plate");
            Assert.That(h2.Count(p => p.g > .9f && p.r < .1f && p.b < .1f), Is.GreaterThan(100), "near plate");
            // 四隅は空。空の色は深度の保存方法で変わりません。
            foreach (int i in new[] { 0, Size - 1, (Size - 1) * Size, Size * Size - 1 })
            {
                Assert.That(Difference(h2[i], existing[i]), Is.LessThan(.01f), $"sky {i}: {h2[i]} {existing[i]}");
                Assert.That(Difference(h2[i], Color.gray), Is.GreaterThan(.02f), $"sky was not drawn at {i}: {h2[i]}");
            }
        }

        // 標準は、背景色の上に不透明の列を描き、最後に空を描きます。不透明の列で半透明に混ぜる物（Unity Toon の輪郭線など）は、
        // 空の色でなく背景色と混ざります。深度を書かない物の画素は、後から描く空で隠れます。
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, true)]
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, false)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt, true)]
        [TestCase(GraphicsFormat.D16_UNorm, true)]
        public void BlendedOpaqueQueueMixesWithTheClearColorLikeStandardSky(GraphicsFormat format, bool writeDepth)
        {
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            main.clearFlags = CameraClearFlags.Skybox;
            main.backgroundColor = Color.red;
            main.gameObject.AddComponent<Skybox>().material = Track(new Material(Shader.Find("Skybox/Procedural")));
            // 遠い板は右へ寄せ、中央の板の後ろには何も置きません。
            CreatePlate(BaseLayer, 1000, 350, Color.white);
            var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plate.layer = BaseLayer;
            plate.transform.position = new Vector3(0, 0, 15);
            plate.transform.localScale = Vector3.one * 4;
            var material = Track(new Material(Track(ShaderUtil.CreateShaderAsset(BlendedOpaqueShader))));
            material.SetFloat("_ZWrite", writeDepth ? 1 : 0);
            plate.GetComponent<Renderer>().sharedMaterial = material;

            var h2 = Render(main);
            AssertEncoding(main, format, true);
            OmniCameraDepthSampling.ForcePerspectiveDepthForTests = true;
            Color[] standard;
            try { standard = Render(main); }
            finally { OmniCameraDepthSampling.ForcePerspectiveDepthForTests = false; }

            // 深度を書く板は「背景色 × 0.5」、書かない板は空だけが見えます。
            plate.SetActive(false);
            var expected = writeDepth ? new Color(.5f, 0, 0) : Render(main)[64 * Size + 64];
            Assert.That(Difference(h2[64 * Size + 64], expected), Is.LessThan(.01f), $"{h2[64 * Size + 64]} {expected}");
            Assert.That(Difference(h2[64 * Size + 64], standard[64 * Size + 64]), Is.LessThan(.01f), "blended plate");
            Assert.That(Difference(h2[0], standard[0]), Is.LessThan(.01f), "sky");
        }

        private const string BlendedOpaqueShader = @"Shader ""Hidden/Omni/Tests/BlendedOpaque"" { Properties { _ZWrite (""ZWrite"", Float) = 1 }
            SubShader { Tags { ""RenderPipeline"" = ""UniversalPipeline"" ""Queue"" = ""AlphaTest"" }
            Pass { ZTest Always ZWrite [_ZWrite] Cull Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            float4 Vert(float3 p : POSITION) : SV_Position { return TransformObjectToHClip(p); }
            float4 Frag() : SV_Target { return float4(0, 0, 0, 0.5); }
            ENDHLSL } } }";

        // Renderer が1つもなく、地形だけがある場面でも、カメラ共通の設定を作って H2 で描きます。
        // Unity は空を描く前に、空のための平行光の値を全体へ設定します。空を先に描いた後に残ると、不透明の物の色が標準と変わります。
        [Test]
        public void SkyLightValuesReachTheSameObjectsAsStandardSky()
        {
            UsePipeline(GraphicsFormat.D32_SFloat_S8_UInt);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.5f, 0.25f);
            sun.transform.rotation = Quaternion.Euler(50, 30, 0);
            var main = CreateCamera("Base", BaseLayer, true);
            main.clearFlags = CameraClearFlags.Skybox;
            main.gameObject.AddComponent<Skybox>().material = Track(new Material(Shader.Find("Skybox/Procedural")));
            CreatePlate(BaseLayer, 100, 0, Color.white);
            var shader = Track(ShaderUtil.CreateShaderAsset(SkyLightProbeShader));
            for (int i = 0; i < 4; i++)
            {
                var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
                plate.layer = BaseLayer;
                plate.transform.position = new Vector3(-6 + i * 4, 0, 15);
                plate.transform.localScale = Vector3.one * 2;
                var material = Track(new Material(shader));
                material.renderQueue = i < 2 ? (int)RenderQueue.Geometry + 10 : (int)RenderQueue.Transparent;
                material.SetFloat("_Position", i % 2);
                plate.GetComponent<Renderer>().sharedMaterial = material;
            }

            var pixels = Render(main);
            AssertEncoding(main, GraphicsFormat.D32_SFloat_S8_UInt, true);
            OmniCameraDepthSampling.ForcePerspectiveDepthForTests = true;
            var standard = Render(main);

            for (int i = 0; i < 4; i++)
            {
                int x = SkyLightPlatePixel(i);
                TestContext.WriteLine($"{i}: {pixels[64 * Size + x]} / {standard[64 * Size + x]}");
            }
            for (int i = 0; i < 4; i++)
            {
                int x = SkyLightPlatePixel(i);
                AssertPixel(pixels, x, 64, standard[64 * Size + x],
                    (i < 2 ? "opaque " : "transparent ") + (i % 2 == 0 ? "light color" : "light position"));
            }
        }

        private static int SkyLightPlatePixel(int index) =>
            Size / 2 + (int)((-6 + index * 4) / (15 * Mathf.Tan(30 * Mathf.Deg2Rad)) * Size / 2);

        private const string SkyLightProbeShader = @"Shader ""Hidden/Omni/Tests/SkyLightProbe"" { Properties { _Position (""Position"", Float) = 0 }
            SubShader { Tags { ""RenderPipeline"" = ""UniversalPipeline"" } Pass { ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            float4 _LightColor0, _WorldSpaceLightPos0;
            float _Position;
            float4 Vert(float3 p : POSITION) : SV_Position { return TransformObjectToHClip(p); }
            float4 Frag() : SV_Target { return float4(_Position > 0.5 ? _WorldSpaceLightPos0.xyz * 0.5 + 0.5 : _LightColor0.rgb, 1); }
            ENDHLSL } } }";

        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt)]
        [TestCase(GraphicsFormat.D16_UNorm)]
        public void TerrainOnlySceneUsesH2(GraphicsFormat format)
        {
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            var data = Track(new TerrainData { heightmapResolution = 33 });
            data.size = new Vector3(100, 10, 100);
            var terrain = Terrain.CreateTerrainGameObject(data);
            terrain.layer = BaseLayer;
            terrain.transform.position = new Vector3(-50, -2, 1);
            var material = Track(new Material(m_Shader));
            material.SetColor("_BaseColor", Color.red);
            var component = terrain.GetComponent<Terrain>();
            component.materialTemplate = material;
            component.drawInstanced = false;

            var pixels = Render(main);

            AssertEncoding(main, format, true);
            AssertPixel(pixels, 64, 4, Color.red, "terrain");
        }

        [Test]
        public void OverlayWithoutKnownBaseUsesTheExistingEncoding()
        {
            var overlay = CreateCamera("Overlay", OverlayLayer, true);
            overlay.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
            SetClearDepth(overlay, true);
            var other = CreateCamera("Other", BaseLayer, true);
            other.GetUniversalAdditionalCameraData();
            OmniCameraDepthSampling.BeginCamera(other);
            Assert.That(OmniCameraDepthSampling.OwnsCameraDepth(overlay), Is.False);
            Assert.That(OmniCameraDepthSampling.OwnsCameraDepth(other), Is.True);
        }

        // 再読込と終了の前には表を解放します。解放の後とシーンの切り替えの後に、同じ絵へ戻ることを確かめます。
        [Test]
        public void ReleaseAndSceneChange_DrawTheSameImage()
        {
            const GraphicsFormat format = GraphicsFormat.D32_SFloat_S8_UInt;
            UsePipeline(format);
            Color[] Draw()
            {
                var main = CreateCamera("Base", BaseLayer, true);
                CreateClosePlates();
                var image = Render(main);
                AssertEncoding(main, format, true);
                return image;
            }

            var first = Draw();
            AssertPixel(first, 64, 64, Color.red, "front plate");
            var camera = Camera.allCameras.Single(c => c.name == "Base");
            OmniCameraDepthSampling.ReleaseH2();
            AssertSame(Render(camera), first, "after release");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssertSame(Draw(), first, "after scene change");
        }

        // 表は4組まで使い回します。設定の違う6台を交互に描き、ほかのカメラの表が混ざらないことを確かめます。
        [Test]
        public void SixCamerasWithDifferentRanges_KeepTheirOwnImages()
        {
            const GraphicsFormat format = GraphicsFormat.D32_SFloat_S8_UInt;
            UsePipeline(format);
            CreateClosePlates();
            var cameras = Enumerable.Range(0, 6).Select(i =>
            {
                var camera = CreateCamera("Range" + i, BaseLayer, true);
                camera.nearClipPlane = .05f * (1 << i);
                camera.farClipPlane = 1000 * (i + 1);
                return camera;
            }).ToArray();
            var alone = cameras.Select(camera =>
            {
                OmniCameraDepthSampling.ReleaseH2();
                return Render(camera);
            }).ToArray();
            for (int round = 0; round < 3; round++)
                for (int i = 0; i < cameras.Length; i++)
                {
                    var image = Render(cameras[i]);
                    AssertEncoding(cameras[i], format, true);
                    AssertPixel(image, 64, 64, Color.red, $"camera {i} front plate");
                    AssertSame(image, alone[i], $"camera {i}, round {round}");
                }
        }

        // 空の深度を奥へ押し出す設定は、空の直後に戻します。その間の記録で例外が出ても、次の絵が変わらないことを確かめます。
        [Test]
        public void ExceptionWhileRecordingTheSky_DoesNotChangeTheNextImage()
        {
            const GraphicsFormat format = GraphicsFormat.D32_SFloat_S8_UInt;
            UsePipeline(format);
            var main = CreateCamera("Base", BaseLayer, true);
            main.clearFlags = CameraClearFlags.Skybox;
            main.gameObject.AddComponent<Skybox>().material = Track(new Material(Shader.Find("Skybox/Procedural")));
            CreateClosePlates();
            var before = Render(main);

            var pass = new ThrowingPass();
            var messages = new List<string>();
            void Enqueue(ScriptableRenderContext _, Camera camera)
            {
                if (camera == main) camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
            void Collect(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert) messages.Add(message);
            }
            bool ignored = UnityEngine.TestTools.LogAssert.ignoreFailingMessages;
            Application.logMessageReceived += Collect;
            RenderPipelineManager.beginCameraRendering += Enqueue;
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try { Render(main); }
            catch (System.Exception exception) { messages.Add(exception.Message); }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = ignored;
                RenderPipelineManager.beginCameraRendering -= Enqueue;
                Application.logMessageReceived -= Collect;
            }
            Assert.That(pass.Recorded, Is.True, "The exception was not raised while the sky was being recorded.");
            Assert.That(messages.Any(m => m.Contains(ThrowingPass.Message)), Is.True, string.Join(" | ", messages));

            Assert.That(main.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
            AssertSame(Render(main), before, "after exception");
            AssertEncoding(main, format, true);
        }

        // URP の標準の効果は、深度をカメラの near・far の透視深度として読みます。写像後の値を渡すと別の距離になります。
        // 効果の間だけ物理の深度になり、前後の描画には元の値が残ることを、深度の数値で確かめます。
        [Test]
        public void StandardEffectsReadPhysicalDepthOnlyWhileTheyRun(
            [Values(GraphicsFormat.D32_SFloat_S8_UInt, GraphicsFormat.D24_UNorm_S8_UInt)] GraphicsFormat format,
            [Values] bool reflectAfterOpaque, [Values] bool fullScreenAfterPost)
        {
            const float distance = 20;
            UsePipeline(format);
            var probeMaterial = Track(new Material(Track(ShaderUtil.CreateShaderAsset(DepthProbeShader))));
            var renderer = ((UniversalRenderPipelineAsset)QualitySettings.renderPipeline).rendererDataList[0];
            var reflection = Track(ScriptableObject.CreateInstance<ScreenSpaceReflectionRendererFeature>());
            reflection.afterOpaque = reflectAfterOpaque;
            renderer.rendererFeatures.Add(reflection);
            if (fullScreenAfterPost)
            {
                var fullScreen = Track(ScriptableObject.CreateInstance<FullScreenPassRendererFeature>());
                fullScreen.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
                fullScreen.passMaterial = probeMaterial;
                fullScreen.passIndex = 2;
                fullScreen.fetchColorBuffer = false;
                renderer.rendererFeatures.Add(fullScreen);
            }
            renderer.SetDirty();

            var main = CreateCamera("Base", BaseLayer, true);
            main.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            CreatePlate(BaseLayer, distance, 0, Color.red);
            var volume = new GameObject("Volume").AddComponent<Volume>();
            var profile = Track(ScriptableObject.CreateInstance<VolumeProfile>());
            volume.sharedProfile = profile;
            Track(profile.Add<ScreenSpaceReflectionVolumeSettings>()).mode.Override(
                ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly);
            var blur = Track(profile.Add<MotionBlur>());
            blur.mode.Override(MotionBlurMode.CameraOnly);
            blur.intensity.Override(1);

            var reflectionEvent = reflectAfterOpaque
                ? RenderPassEvent.BeforeRenderingTransparents + 25 : RenderPassEvent.AfterRenderingPrePasses + 5;
            var beforeReflection = new DepthProbe(this, probeMaterial, reflectionEvent - 2, false);
            var whileReflecting = new DepthProbe(this, probeMaterial, reflectionEvent, false);
            var afterReflection = new DepthProbe(this, probeMaterial, reflectionEvent + 2, false);
            var beforePost = new DepthProbe(this, probeMaterial, RenderPassEvent.BeforeRenderingPostProcessing + 48, true);
            var postHandle = new DepthProbe(this, probeMaterial, RenderPassEvent.BeforeRenderingPostProcessing + 49, false);
            var postGlobal = new DepthProbe(this, probeMaterial, RenderPassEvent.BeforeRenderingPostProcessing + 49, true);
            var afterPost = new DepthProbe(this, probeMaterial, fullScreenAfterPost
                ? RenderPassEvent.AfterRenderingPostProcessing : RenderPassEvent.AfterRendering, true);
            var probes = new[] { beforeReflection, whileReflecting, afterReflection, beforePost, postHandle, postGlobal, afterPost };
            void Enqueue(ScriptableRenderContext _, Camera camera)
            {
                if (camera != main) return;
                foreach (var probe in probes)
                    camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(probe);
            }
            RenderPipelineManager.beginCameraRendering += Enqueue;
            try { Render(main); }
            finally { RenderPipelineManager.beginCameraRendering -= Enqueue; }

            AssertEncoding(main, format, true);
            float near = main.nearClipPlane, far = main.farClipPlane;
            float physical = near / (far - near) * (far / distance - 1);
            Assert.That(whileReflecting.Read(), Is.EqualTo(physical).Within(physical * .005f), "reflection");
            Assert.That(postHandle.Read(), Is.EqualTo(physical).Within(physical * .005f), "post-processing handle");
            Assert.That(postGlobal.Read(), Is.EqualTo(physical).Within(physical * .005f), "post-processing global");
            float stored = beforeReflection.Read(), mapped = beforePost.Read();
            Assert.That(stored, Is.Not.EqualTo(physical).Within(physical * .05f), "the stored depth is not mapped");
            Assert.That(mapped, Is.Not.EqualTo(physical).Within(physical * .05f), "the global depth is not mapped");
            Assert.That(afterReflection.Read(), Is.EqualTo(stored), "restored after reflection");
            Assert.That(afterPost.Read(), Is.EqualTo(mapped).Within(mapped * 1e-5f), "restored after post-processing");
        }

        private const string DepthProbeShader = @"Shader ""Hidden/Omni/Tests/DepthProbe"" { SubShader {
            HLSLINCLUDE
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl""
            TEXTURE2D_X_FLOAT(_OmniTestDepth);
            float4 Vert(uint id : SV_VertexID) : SV_Position { return GetFullScreenTriangleVertexPosition(id); }
            float FragHandle(float4 p : SV_Position) : SV_Target { return LOAD_TEXTURE2D_X(_OmniTestDepth, (int2)p.xy).r; }
            float FragGlobal(float4 p : SV_Position) : SV_Target { return LoadSceneDepth((uint2)p.xy); }
            float4 FragNothing(float4 p : SV_Position) : SV_Target { clip(-1); return 0; }
            ENDHLSL
            ZTest Always Cull Off
            Pass { HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragHandle
                ENDHLSL }
            Pass { HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragGlobal
                ENDHLSL }
            Pass { HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragNothing
                ENDHLSL } } }";

        // その時点の深度(cameraDepthTexture か、グローバルの _CameraDepthTexture)を、中央の画素で読みます。
        private sealed class DepthProbe : ScriptableRenderPass
        {
            private sealed class Data { internal Material Material; internal TextureHandle Depth; }
            private static readonly int s_Depth = Shader.PropertyToID("_OmniTestDepth");
            private readonly Material m_Material;
            private readonly bool m_Global;
            private readonly RTHandle m_Target;
            private readonly RenderTexture m_Texture;

            internal DepthProbe(OmniCameraStackDepthTests owner, Material material, RenderPassEvent when, bool global)
            {
                renderPassEvent = when;
                m_Material = material;
                m_Global = global;
                m_Texture = owner.Track(new RenderTexture(Size, Size, 0, GraphicsFormat.R32_SFloat));
                m_Texture.Create();
                m_Target = RTHandles.Alloc(m_Texture);
            }

            public override void RecordRenderGraph(UnityEngine.Rendering.RenderGraphModule.RenderGraph graph, ContextContainer frame)
            {
                using var builder = graph.AddRasterRenderPass<Data>("Omni Test Depth Probe", out var data);
                data.Material = m_Material;
                data.Depth = frame.Get<UniversalResourceData>().cameraDepthTexture;
                builder.SetRenderAttachment(graph.ImportTexture(m_Target), 0);
                builder.UseTexture(data.Depth);
                builder.UseAllGlobalTextures(true);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                int pass = m_Global ? 1 : 0;
                builder.SetRenderFunc((Data item, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalTexture(s_Depth, item.Depth);
                    context.cmd.DrawProcedural(Matrix4x4.identity, item.Material, pass, MeshTopology.Triangles, 3, 1);
                });
            }

            internal float Read()
            {
                var active = RenderTexture.active;
                var pixel = new Texture2D(1, 1, TextureFormat.RFloat, false, true);
                RenderTexture.active = m_Texture;
                pixel.ReadPixels(new Rect(Size / 2, Size / 2, 1, 1), 0, 0);
                RenderTexture.active = active;
                float value = pixel.GetPixel(0, 0).r;
                Object.DestroyImmediate(pixel);
                return value;
            }
        }

        private sealed class ThrowingPass : ScriptableRenderPass
        {
            internal const string Message = "Omni H2 recording test";
            internal bool Recorded;
            // 空の深度を押し出した後、戻す前に例外を出します。
            internal ThrowingPass() => renderPassEvent = RenderPassEvent.BeforeRenderingSkybox + 1;
            public override void RecordRenderGraph(UnityEngine.Rendering.RenderGraphModule.RenderGraph graph, ContextContainer frame)
            {
                Recorded = true;
                throw new System.InvalidOperationException(Message);
            }
        }

        // 100 m 先に、2 mm 離した2枚を置きます。手前は赤です。
        private void CreateClosePlates()
        {
            CreatePlate(BaseLayer, 100, 0, Color.red);
            CreatePlate(BaseLayer, 100.002f, 0, Color.blue);
        }

        private static void AssertSame(Color[] actual, Color[] expected, string label)
        {
            for (int i = 0; i < actual.Length; i++)
                Assert.That(Difference(actual[i], expected[i]), Is.LessThan(.004f), $"{label}: pixel {i % Size},{i / Size}");
        }

        private T Track<T>(T asset) where T : Object
        {
            asset.hideFlags = HideFlags.HideAndDontSave;
            m_Assets.Add(asset);
            return asset;
        }

        private void UsePipeline(GraphicsFormat format)
        {
            var source = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var renderer = Track(Object.Instantiate(source.rendererDataList.ToArray().OfType<UniversalRendererData>().First()));
            var pipeline = Track(Object.Instantiate(source));
            renderer.rendererFeatures.Clear();
            renderer.renderingMode = RenderingMode.Forward;
            renderer.depthPrimingMode = DepthPrimingMode.Disabled;
            renderer.depthAttachmentFormat = (DepthFormat)format;
            renderer.depthTextureFormat = DepthFormat.Depth_32;
            renderer.tileOnlyMode = false;
            pipeline.msaaSampleCount = 1;
            pipeline.renderScale = 1;
            pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
            using (var settings = new SerializedObject(pipeline))
            {
                var list = settings.FindProperty("m_RendererDataList");
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                settings.FindProperty("m_DefaultRendererIndex").intValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            QualitySettings.renderPipeline = pipeline;
            m_Target = Track(new RenderTexture(Size, Size, 32, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear));
            m_Target.depthStencilFormat = format;
            Assert.That(m_Target.Create(), Is.True);
        }

        private static Camera CreateCamera(string name, int layer, bool radial)
        {
            var camera = new GameObject(name).AddComponent<Camera>();
            camera.cullingMask = 1 << layer;
            camera.nearClipPlane = .3f;
            camera.farClipPlane = 1000;
            camera.fieldOfView = 60;
            camera.aspect = 1;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.gray;
            camera.allowMSAA = false;
            camera.allowHDR = true;
            if (radial) camera.gameObject.AddComponent<RadialCamera>();
            return camera;
        }

        private void Stack(Camera main, params (Camera camera, bool clears)[] overlays)
        {
            main.targetTexture = m_Target;
            var stack = main.GetUniversalAdditionalCameraData().cameraStack;
            foreach (var (camera, clears) in overlays)
            {
                camera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
                SetClearDepth(camera, clears);
                stack.Add(camera);
            }
        }

        private static void SetClearDepth(Camera camera, bool clears)
        {
            using var data = new SerializedObject(camera.GetUniversalAdditionalCameraData());
            data.FindProperty("m_ClearDepth").boolValue = clears;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private void CreatePlate(int layer, float distance, float x, Color color)
        {
            var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plate.layer = layer;
            plate.transform.position = new Vector3(x, 0, distance);
            plate.transform.localScale = new Vector3(distance * .4f, distance * .4f, 1);
            var material = Track(new Material(m_Shader));
            material.SetColor("_BaseColor", color);
            plate.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private Color[] Render(Camera main)
        {
            main.targetTexture = m_Target;
            var request = new RenderPipeline.StandardRequest { destination = m_Target };
            Assert.That(RenderPipeline.SupportsRenderRequest(main, request), Is.True);
            RenderPipeline.SubmitRenderRequest(main, request);
            var active = RenderTexture.active;
            var pixels = Track(new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave });
            RenderTexture.active = m_Target;
            pixels.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            RenderTexture.active = active;
            return pixels.GetPixels();
        }

        private static void AssertEncoding(Camera camera, GraphicsFormat format, bool h2)
        {
            Assert.That(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet), Is.True, camera.name);
            if (h2)
                Assert.That(packet.LinearDepthRange.z, Is.EqualTo(OmniCameraDepthSampling.H2Encoding(format)), camera.name);
            else
                Assert.That(packet.LinearDepthRange, Is.EqualTo(Vector4.zero), camera.name);
        }

        private static float Difference(Color a, Color b) =>
            Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));

        private static void AssertPixel(Color[] pixels, int x, int y, Color expected, string region) =>
            Assert.That(Difference(pixels[y * Size + x], expected), Is.LessThan(.35f), $"{region}: {pixels[y * Size + x]}");
    }
}
