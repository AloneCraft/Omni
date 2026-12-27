using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.TestSupport;
using Omni.Verification;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 影、地形、VFX、深度を読む効果などの検証用シーンを、標準の3形式と H2 の3形式で描きます。
    /// H2 どうしの色の差と、同じ条件で描き直したときの差を TestResults/H2Scenes に残します。
    /// 時間が掛かるので、名前を指定したときだけ動きます。
    /// </summary>
    [Explicit("H2 の深度を変えたときに、名前を指定して実行します。")]
    public sealed class H2SceneMatrixTests
    {
        private const int Width = 960, Height = 540;
        private const string Core = "Assets/Developer/Verification/Core/Fixtures/";

        // @ の後は、同じシーンへ足す条件。
        // -h2Scenes A,B を付けると、その場面だけを撮る。
        private static string[] Scenes
        {
            get
            {
                string[] arguments = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(arguments, "-h2Scenes");
                return at < 0 ? AllScenes : arguments[at + 1].Split(',');
            }
        }

        private static readonly string[] AllScenes =
        {
            "Lighting/RealtimeShadows", "Lighting/RealtimeShadows@ssao", "Lighting/RealtimeShadows@taa", "Lighting/RealtimeShadows@post",
            "Lighting/RealtimeShadows@fog", "Lighting/RealtimeShadows@msaa", "Lighting/RealtimeShadows@priming",
            "Lighting/VirtualShadows", "Lighting/ReflectionProbes", "Lighting/ForwardLightingPaths", "Lighting/Lightmaps",
            "RenderingCoverage/TerrainVegetation", "RenderingCoverage/SixWay", "RenderingCoverage/DecalAO", "RenderingCoverage/DecalNormalBlend",
            "RenderingCoverage/WaterSSR/WaterSSR", "Shaders/Graphs/AutodeskInteractiveMasked", "Shaders/Graphs/AutodeskInteractiveTransparent",
            "Shaders/GraphSamples/DepthMarch", "Shaders/GraphSamples/BlackHole", "Shaders/GraphSamples/Planet",
            "Shaders/StandardModules/06_SpeedTree8", "Shaders/StandardModules/07_ParticlesLit", "Shaders/StandardModules/13_TerrainLit",
            "Vfx/Modules/01_UnlitQuad", "Vfx/Modules/10_SoftParticle", "Vfx/Modules/14_URPLitQuad", "Vfx/Modules/17_URPDecal",
            "Basics/B01_NearAndFar", "Basics/B05_FarLighting", "Basics/L01_FarRealtimeLights",
            "Depth/D02_EyePlaneStraddling", "Depth/D04_HugeFloorLimit", "Depth/D05_LongTriangleBrg", "Depth/D07_NearPatchSelection"
        };

        private static bool Legacy => Environment.GetCommandLineArgs().Contains("-omniLegacyDepth");
        private readonly List<Object> m_Created = new();
        private RenderPipelineAsset m_PreviousPipeline;
        private int m_PreviousAntiAliasing;
        private bool m_WasEnabled, m_AsyncShaders, m_SaveGuarded;
        private IDisposable m_Scope;
        private IDisposable m_ComparisonSuspension;

        [SetUp]
        public void RememberSettings()
        {
            m_PreviousPipeline = QualitySettings.renderPipeline;
            // 前の試験が一時的な URP 資産のまま設定を保存すると、ここが空になる。描画せずに理由を示して止める。
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.InstanceOf<UniversalRenderPipelineAsset>(),
                "ProjectSettings/QualitySettings.asset has no URP asset for the current quality level.");
            m_PreviousAntiAliasing = QualitySettings.antiAliasing;
            // シーンの切り替えは資産を保存する。差し替え中の設定がファイルへ残らないようにする。
            OmniPipelineOverrideRegistry.Acquire();
            m_SaveGuarded = true;
            m_WasEnabled = RadialGlobalRenderSystem.WarpEnabled;
            m_AsyncShaders = ShaderUtil.allowAsyncCompilation;
        }

        // UnityTest が途中で失敗すると finally は動かない。次のシーンへ設定を残さないよう、ここで戻す。
        [TearDown]
        public void RestoreSettings()
        {
            if (!m_SaveGuarded) return;
            QualitySettings.renderPipeline = m_PreviousPipeline;
            QualitySettings.antiAliasing = m_PreviousAntiAliasing;
            m_SaveGuarded = false;
            OmniPipelineOverrideRegistry.Release();
            try { m_Scope?.Dispose(); }
            finally
            {
                m_Scope = null;
                m_ComparisonSuspension?.Dispose();
                m_ComparisonSuspension = null;
                RadialGlobalRenderSystem.WarpEnabled = m_WasEnabled;
                ShaderUtil.allowAsyncCompilation = m_AsyncShaders;
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                foreach (var item in m_Created) if (item) Object.DestroyImmediate(item);
                m_Created.Clear();
            }
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator DepthFormats_KeepTheSceneImage([ValueSource(nameof(Scenes))] string entry)
        {
            if (!OmniCameraDepthSampling.SupportsH2Device) Assert.Ignore("H2 is not available on this device.");
            string sceneName = entry.Split('@')[0], option = entry.Contains('@') ? entry.Split('@')[1] : "";
            string directory = Path.Combine("TestResults", "H2Scenes", (Legacy ? "legacy" : "h2") +
                (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 ? "" : "-" + SystemInfo.graphicsDeviceType), entry.Replace('/', '-'));
            Directory.CreateDirectory(directory);
            var report = new List<string>();
            var images = new Dictionary<string, Color32[]>();
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Scene scene = EditorSceneManager.OpenScene(Core + sceneName + ".unity", OpenSceneMode.Single);
                yield return Wait(4);
                var cameras = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>())
                    .Where(c => c.enabled && !c.targetTexture && c.GetUniversalAdditionalCameraData().renderType == CameraRenderType.Base).ToArray();
                Camera camera = cameras.FirstOrDefault(c => c.CompareTag("MainCamera")) ?? cameras.FirstOrDefault();
                Assert.That(camera, Is.Not.Null, "No camera in " + sceneName);
                RenderPipelineAsset scenePipeline = QualitySettings.renderPipeline;
                var source = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
                Prepare(scene, camera, option);
                // RadialCamera が有効なカメラは標準の Material の物を隠す。標準を撮る間だけ切り、対数を撮る間は必ず有効にする。
                var driver = camera.GetComponent<RadialCamera>();
                if (driver) driver.enabled = false;

                // 入れ子の IEnumerator の中で失敗すると、外側の finally が動かない。待つ処理だけを入れ子にする。
                int invalidPixels = 0;
                void Capture(string mode, GraphicsFormat format)
                {
                    images[mode] = Render(camera, Path.Combine(directory, mode + ".png"), option == "msaa" ? 4 : 1);
                    int invalid = Invalid(camera);
                    invalidPixels += invalid;
                    float tag = RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet) ? packet.LinearDepthRange.z : float.NaN;
                    report.Add($"{entry},{mode},{format},{tag},{Different(images[mode], Enumerable.Repeat(images[mode][0], images[mode].Length).ToArray())},{invalid}");
                    if (mode[0] != 's' && !Legacy)
                        Assert.That(tag, Is.EqualTo(OmniCameraDepthSampling.H2Encoding(format)), $"{entry} {mode} did not use H2. {Describe(camera)}");
                }

                if (!Legacy)
                {
                    foreach (var (mode, format) in new[]
                    {
                        ("standard32", GraphicsFormat.D32_SFloat_S8_UInt), ("standard24", GraphicsFormat.D24_UNorm_S8_UInt), ("standard16", GraphicsFormat.D16_UNorm)
                    })
                    {
                        UsePipeline(source, camera, format, option);
                        yield return Wait(3);
                        Capture(mode, format);
                    }
                    QualitySettings.renderPipeline = scenePipeline;
                }
                RadialGlobalRenderSystem.WarpEnabled = true;
                if (driver) driver.enabled = true;
                if (OmniComparisonAssets.IsComparisonScene(scene) || RadialComparisonScope.HasComparisonColumns(scene))
                {
                    m_Scope = RadialComparisonScope.Apply(scene);
                }
                else
                {
                    // 列の無い場面にも、全体の切り替えから守られる比較用の Material がある。切り替える題材なので、保護を止める。
                    m_ComparisonSuspension = OmniComparisonAssets.SuspendForTests();
                    m_Scope = RadialLoadedScenesScope.Enter(scene);
                }
                // 標準の Material の列は深度の番号の付け方が違い、対数の列と前後を比べられない。対数を撮る間は隠す。
                foreach (var column in scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<RadialComparisonColumn>()))
                {
                    if (column.UsesRadialMaterials) continue;
                    foreach (var renderer in column.GetComponentsInChildren<Renderer>()) renderer.enabled = false;
                    foreach (var terrain in column.GetComponentsInChildren<Terrain>()) terrain.enabled = false;
                }
                yield return Wait(8);
                foreach (var (mode, format) in new[]
                {
                    ("d32", GraphicsFormat.D32_SFloat_S8_UInt), ("d24", GraphicsFormat.D24_UNorm_S8_UInt),
                    ("d16", GraphicsFormat.D16_UNorm), ("d32again", GraphicsFormat.D32_SFloat_S8_UInt)
                })
                {
                    UsePipeline(source, camera, format, option);
                    yield return Wait(3);
                    Capture(mode, format);
                }
                int noise = Different(images["d32"], images["d32again"]);
                int d24 = Different(images["d32"], images["d24"]), d16 = Different(images["d32"], images["d16"]);
                string counts = $"{entry} noise={noise} d24={d24} d16={d16} drawn={report.Last().Split(',')[4]} invalid={invalidPixels}";
                TestContext.WriteLine(counts);
                Debug.Log("H2_SCENE " + counts);
                Assert.That(int.Parse(report.Last().Split(',')[4]), Is.GreaterThan(500), counts);
                if (!Legacy) Assert.That(d24, Is.LessThanOrEqualTo(Math.Max(Width * Height / 200, 2 * noise)), counts);
            }
            finally
            {
                File.WriteAllLines(Path.Combine(directory, "captures.csv"), report.Prepend("scene,mode,format,tag,drawnPixels,invalidPixels"));
            }
        }

        private static string Describe(Camera camera)
        {
            bool prepared = OmniCameraDepthSampling.TryPrepareCamera(camera, out _, out Vector4 range, out GraphicsFormat attachment);
            bool found = OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out _, out var data);
            return $"prepared={prepared} range={range} attachment={attachment} owns={OmniCameraDepthSampling.OwnsCameraDepth(camera)} " +
                $"pipeline={GraphicsSettings.currentRenderPipeline} renderer={(found ? data.renderingMode + "/" + data.depthAttachmentFormat + "/" + data.depthTextureFormat + "/tile=" + data.tileOnlyMode : "none")} " +
                $"projection={camera.projectionMatrix.GetRow(2)} type={camera.cameraType}";
        }

        private void Prepare(Scene scene, Camera camera, string option)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            if (option == "taa")
            {
                data.antialiasing = AntialiasingMode.TemporalAntiAliasing;
                data.renderPostProcessing = true;
            }
            if (option == "post")
            {
                data.renderPostProcessing = true;
                var profile = Track(ScriptableObject.CreateInstance<VolumeProfile>());
                var focus = profile.Add<DepthOfField>(true);
                focus.mode.Override(DepthOfFieldMode.Bokeh);
                focus.focusDistance.Override(6);
                focus.aperture.Override(1);
                profile.Add<MotionBlur>(true).intensity.Override(1);
                profile.Add<Bloom>(true).intensity.Override(1);
                var volume = new GameObject("H2 post") { layer = 0 }.AddComponent<Volume>();
                SceneManager.MoveGameObjectToScene(volume.gameObject, scene);
                volume.isGlobal = true;
                volume.priority = 1000;
                volume.sharedProfile = profile;
            }
            if (option == "fog")
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Exponential;
                RenderSettings.fogDensity = .03f;
                RenderSettings.fogColor = new Color(.7f, .4f, .2f);
            }
        }

        private void UsePipeline(UniversalRenderPipelineAsset source, Camera camera, GraphicsFormat format, string option)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            int index;
            using (var settings = new SerializedObject(data)) index = settings.FindProperty("m_RendererIndex").intValue;
            var pipeline = Track(Object.Instantiate(source));
            pipeline.hideFlags = HideFlags.HideAndDontSave;
            pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
            pipeline.msaaSampleCount = option == "msaa" ? 4 : 1;
            using (var settings = new SerializedObject(pipeline))
            {
                var list = settings.FindProperty("m_RendererDataList");
                if (index < 0) index = settings.FindProperty("m_DefaultRendererIndex").intValue;
                var slot = list.GetArrayElementAtIndex(index);
                var renderers = new List<UniversalRendererData>();
                var features = new List<ScriptableRendererFeature>();
                var renderer = H2SampleCapture.CloneRenderer((UniversalRendererData)slot.objectReferenceValue, true, renderers, features);
                m_Created.AddRange(renderers);
                m_Created.AddRange(features);
                renderer.depthAttachmentFormat = renderer.depthTextureFormat = (DepthFormat)format;
                Assert.That((GraphicsFormat)renderer.depthAttachmentFormat, Is.EqualTo(format));
                if (option == "priming") renderer.depthPrimingMode = DepthPrimingMode.Forced;
                if (option == "ssao")
                {
                    var ssao = renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
                    if (!ssao)
                    {
                        ssao = Track(ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>());
                        renderer.rendererFeatures.Add(ssao);
                    }
                    ssao.SetActive(true);
                }
                slot.objectReferenceValue = renderer;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            QualitySettings.renderPipeline = pipeline;
        }

        private static Color32[] Render(Camera camera, string path, int samples)
        {
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = samples };
            var image = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture previousTarget = camera.targetTexture, previousActive = RenderTexture.active;
            try
            {
                Assert.That(target.Create(), Is.True);
                camera.targetTexture = target;
                for (int i = 0; i < 3; i++) camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                image.Apply(false, false);
                File.WriteAllBytes(path, image.EncodeToPNG());
                return image.GetPixels32();
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        // 数値として壊れた色（NaN と無限大）の画素を数える。8ビットの絵では壊れた値が普通の色に化けるので、浮動小数で描く。
        private static int Invalid(Camera camera)
        {
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture previousTarget = camera.targetTexture, previousActive = RenderTexture.active;
            try
            {
                Assert.That(target.Create(), Is.True);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                int count = 0;
                foreach (Vector4 pixel in image.GetPixelData<Vector4>(0))
                    if (!float.IsFinite(pixel.x) || !float.IsFinite(pixel.y) || !float.IsFinite(pixel.z)) count++;
                return count;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        private static int Different(Color32[] a, Color32[] b)
        {
            int count = 0;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b) > 12) count++;
            return count;
        }

        private T Track<T>(T item) where T : Object
        {
            m_Created.Add(item);
            return item;
        }

        private static IEnumerator Wait(int frames)
        {
            for (int i = 0; i < 600 && (EditorApplication.isUpdating || EditorApplication.isCompiling); i++) yield return null;
            for (int i = 0; i < frames; i++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
        }
    }
}
