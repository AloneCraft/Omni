using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP の Fog が、対数描画へ差し替えた Shader でも標準の URP と同じ濃さになることを、GPU 画像で確かめます。
    /// 同じ位置・同じ向きの標準のカメラと RadialCamera で、同じ白い板を、標準の URP Shader と変換済みの Shader で撮り、
    /// 板の中心の画素の色を比べます。霧の色は赤、背景は黒なので、霧の量の差は色の差になります。
    /// 写像後の奥行きで霧を計算すると、遠くの板ほど霧が薄くなります（標準の式に小さな奥行きが入るため）。
    /// 板が写っていない画像（背景だけの一致）は合格にしません。
    /// </summary>
    [TestFixture]
    public sealed class RadialFogParityTests
    {
        private const int RenderWidth = 320;
        private const int RenderHeight = 180;
        private const float Tolerance = 0.03f;

        private readonly List<GameObject> m_Objects = new();
        private readonly List<Object> m_Assets = new();
        private bool m_Saved;
        private bool m_WarpEnabled;
        private bool m_AsyncCompilation;
        private bool m_Fog;
        private FogMode m_FogMode;
        private Color m_FogColor;
        private float m_FogDensity;
        private float m_FogStart;
        private float m_FogEnd;
        private AmbientMode m_AmbientMode;
        private Color m_AmbientLight;
        private SphericalHarmonicsL2 m_AmbientProbe;

        [SetUp]
        public void SetUp()
        {
            // 静的な設定の退避は SetUp の最初に置く（SetUp が途中で抜けても TearDown が呼ばれる）。
            m_WarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            m_AsyncCompilation = ShaderUtil.allowAsyncCompilation;
            m_Fog = RenderSettings.fog;
            m_FogMode = RenderSettings.fogMode;
            m_FogColor = RenderSettings.fogColor;
            m_FogDensity = RenderSettings.fogDensity;
            m_FogStart = RenderSettings.fogStartDistance;
            m_FogEnd = RenderSettings.fogEndDistance;
            m_AmbientMode = RenderSettings.ambientMode;
            m_AmbientLight = RenderSettings.ambientLight;
            m_AmbientProbe = RenderSettings.ambientProbe;
            m_Saved = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
            ShaderUtil.allowAsyncCompilation = false;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null) Object.DestroyImmediate(m_Objects[i]);
            }

            m_Objects.Clear();
            for (int i = m_Assets.Count - 1; i >= 0; i--)
            {
                if (m_Assets[i] != null) Object.DestroyImmediate(m_Assets[i]);
            }

            m_Assets.Clear();
            if (!m_Saved) return;
            RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabled;
            ShaderUtil.allowAsyncCompilation = m_AsyncCompilation;
            RenderSettings.fog = m_Fog;
            RenderSettings.fogMode = m_FogMode;
            RenderSettings.fogColor = m_FogColor;
            RenderSettings.fogDensity = m_FogDensity;
            RenderSettings.fogStartDistance = m_FogStart;
            RenderSettings.fogEndDistance = m_FogEnd;
            RenderSettings.ambientMode = m_AmbientMode;
            RenderSettings.ambientLight = m_AmbientLight;
            RenderSettings.ambientProbe = m_AmbientProbe;
        }

        /// <summary>
        /// 変換した URP の Shader の霧が、標準の URP と同じ量になること。
        /// 板は、正面と、横へ 40 度ずれた方向（奥行きが視線の距離より短くなる場所）に置きます。
        /// Lit は物理の位置で霧を計算する経路で、比較の対照です。
        /// </summary>
        [Test]
        public void ConvertedShader_FogMatchesStandardUrp(
            [Values("Unlit", "BakedLit", "SimpleLit", "Lit")] string shaderName,
            [Values(FogMode.Linear, FogMode.ExponentialSquared)] FogMode fogMode,
            [Values(0f, 40f)] float yawDegrees)
        {
            RequireGraphicsDevice();
            ConfigureFog(fogMode);

            const float distance = 300f;
            Quaternion yaw = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 targetPosition = yaw * new Vector3(0f, 0f, distance);
            GameObject target = CreateTarget(targetPosition, yaw, 24f);
            Material standard = CreateMaterial("Universal Render Pipeline/" + ShaderName(shaderName));
            Material radial = CreateMaterial(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/" + shaderName);

            Camera standardCamera = CreateCamera("RadialFogParityTests Standard", radial: false);
            Camera radialCamera = CreateCamera("RadialFogParityTests Radial", radial: true);
            Vector3 viewport = standardCamera.WorldToViewportPoint(targetPosition);
            Assert.That(viewport.x, Is.InRange(0.05f, 0.95f), "板が画面の外にあります（試験の配置の誤り）。");

            Color background = Sample(standardCamera, target, standard, viewport, show: false);
            Color standardColor = Sample(standardCamera, target, standard, viewport, show: true);
            Color radialColor = Sample(radialCamera, target, radial, viewport, show: true);

            float viewDepth = targetPosition.z;
            string report =
                $"shader={shaderName} fog={fogMode} yaw={yawDegrees} viewDepth={viewDepth:F1} " +
                $"standard={standardColor} radial={radialColor} background={background}";
            TestContext.WriteLine(report);

            Assert.That(MaxDifference(standardColor, background), Is.GreaterThan(0.1f),
                "標準のカメラに板が写っていません（背景だけの比較は証拠になりません）。" + report);
            Assert.That(MaxDifference(radialColor, background), Is.GreaterThan(0.1f),
                "対数のカメラに板が写っていないか、霧がかかっていません（霧は赤なので、正しく霧がかかれば板が黒くても写ります）。" +
                report);
            Assert.That(MaxDifference(radialColor, standardColor), Is.LessThanOrEqualTo(Tolerance),
                "霧の量が標準の URP と違います。" + report);
        }

        /// <summary>
        /// Terrain の草のシェーダーの霧が、標準の URP と同じ量になること。草は Blinn-Phong で照らすので、Simple Lit と比べます。
        /// 風と色の変化は 0 にして、板の位置と色をそろえます。
        /// </summary>
        [Test]
        public void TerrainGrass_FogMatchesStandardUrp(
            [Values(FogMode.Linear, FogMode.Exponential, FogMode.ExponentialSquared)] FogMode fogMode,
            [Values(0f, 40f)] float yawDegrees)
        {
            RequireGraphicsDevice();
            ConfigureFog(fogMode);
            Quaternion yaw = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 position = yaw * new Vector3(0f, 0f, 300f);
            GameObject target = CreateTarget(position, yaw, 24f);
            Material standard = CreateMaterial("Universal Render Pipeline/Simple Lit");
            Material grass = CreateMaterial("Omni/RadialTerrainGrass");
            Camera standardCamera = CreateCamera("RadialFogParityTests Standard", radial: false);
            Camera radialCamera = CreateCamera("RadialFogParityTests Radial", radial: true);
            Vector3 viewport = standardCamera.WorldToViewportPoint(position);

            Color background = Sample(standardCamera, target, standard, viewport, show: false);
            Color standardColor = Sample(standardCamera, target, standard, viewport, show: true);
            Color grassColor = Sample(radialCamera, target, grass, viewport, show: true);
            RenderSettings.fog = false;
            Color clearStandard = Sample(standardCamera, target, standard, viewport, show: true);
            Color clearGrass = Sample(radialCamera, target, grass, viewport, show: true);
            string report = $"fog={fogMode} yaw={yawDegrees} standard={standardColor} grass={grassColor} " +
                $"霧なし standard={clearStandard} grass={clearGrass} background={background}";
            TestContext.WriteLine(report);

            Assert.That(MaxDifference(clearStandard, background), Is.GreaterThan(0.1f), "標準の板が写っていません。" + report);
            Assert.That(MaxDifference(clearGrass, clearStandard), Is.LessThanOrEqualTo(Tolerance), "前提: 霧なしの色が違います。" + report);
            Assert.That(MaxDifference(standardColor, clearStandard), Is.GreaterThan(0.1f), "標準の板に霧がかかっていません。" + report);
            Assert.That(MaxDifference(grassColor, standardColor), Is.LessThanOrEqualTo(Tolerance), "霧の量が標準の URP と違います。" + report);
        }

        /// <summary>
        /// 草は裏からも見えるので、深度を先に描いて使い回す設定（Depth Priming）でも裏向きの草が消えないこと。
        /// 葉の透明度は切り抜きだけに使い、画像の透明度は不透明の物と同じ 1 を書くこと。
        /// </summary>
        [Test]
        public void TerrainGrass_BackFaceSurvivesDepthPriming_AndWritesOpaqueAlpha([Values(false, true)] bool backFace)
        {
            RequireGraphicsDevice();
            ConfigureFog(FogMode.Linear);
            RenderSettings.fog = false;
            // Pipeline ごと差し替えると、Unity が作り直しの時にほかの試験の物まで捨てるので、設定の値だけを変えて戻します。
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            int rendererIndex = new SerializedObject(pipeline).FindProperty("m_DefaultRendererIndex").intValue;
            var rendererData = (UniversalRendererData)pipeline.rendererDataList[rendererIndex];
            RenderingMode savedMode = rendererData.renderingMode;
            DepthPrimingMode savedPriming = rendererData.depthPrimingMode;
            bool savedDirty = EditorUtility.IsDirty(rendererData);
            try
            {
                rendererData.renderingMode = RenderingMode.Forward;
                rendererData.depthPrimingMode = DepthPrimingMode.Forced;
                Vector3 position = new Vector3(0f, 0f, 30f);
                GameObject target = CreateTarget(position, Quaternion.Euler(0f, backFace ? 180f : 0f, 0f), 6f);
                Material grass = CreateMaterial("Omni/RadialTerrainGrass");
                var leaf = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
                m_Assets.Add(leaf);
                leaf.SetPixel(0, 0, new Color(1f, 1f, 1f, 0.7f));
                leaf.Apply();
                grass.SetTexture("_BaseMap", leaf);
                grass.EnableKeyword("_ALPHATEST_ON");
                Camera camera = CreateCamera("RadialFogParityTests Radial", radial: true);
                camera.backgroundColor = Color.clear;
                Vector3 viewport = camera.WorldToViewportPoint(position);
                Color background = Sample(camera, target, grass, viewport, show: false);
                Color color = Sample(camera, target, grass, viewport, show: true);
                string report = $"backFace={backFace} color={color} background={background}";
                TestContext.WriteLine(report);
                Assert.That(Mathf.Max(color.r, color.g, color.b), Is.GreaterThan(0.05f), "草が消えています。" + report);
                Assert.That(color.a, Is.GreaterThan(0.99f), "不透明の草なのに、画像の透明度が 1 より小さい値です。" + report);
            }
            finally
            {
                rendererData.renderingMode = savedMode;
                rendererData.depthPrimingMode = savedPriming;
                if (!savedDirty) EditorUtility.ClearDirty(rendererData);
            }
        }

        /// <summary>草の Shader の全 Pass が、切り抜きありで、古い読み込み先の警告を出さずにコンパイルできること。</summary>
        [Test]
        public void TerrainGrass_CompilesEveryPassWithoutDeprecatedIncludes()
        {
            Shader shader = Shader.Find("Omni/RadialTerrainGrass");
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            Assert.That(subshader.PassCount, Is.GreaterThan(0));
            for (int i = 0; i < subshader.PassCount; i++)
            {
                ShaderData.Pass pass = subshader.GetPass(i);
                foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
                {
                    ShaderData.VariantCompileInfo info = pass.CompileVariant(
                        stage, new[] { "_ALPHATEST_ON" }, ShaderCompilerPlatform.D3D12, BuildTarget.StandaloneWindows64);
                    string messages = string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message));
                    Assert.That(info.Success, Is.True, $"{pass.Name} {stage}: {messages}");
                    Assert.That(messages, Does.Not.Contain("deprecated"), $"{pass.Name} {stage}");
                }
            }
        }

        private static string ShaderName(string shaderName) =>
            shaderName == "BakedLit" ? "Baked Lit" : shaderName == "SimpleLit" ? "Simple Lit" : shaderName;

        private static void ConfigureFog(FogMode fogMode)
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogColor = Color.red;
            RenderSettings.fogStartDistance = 50f;
            RenderSettings.fogEndDistance = 600f;
            RenderSettings.fogDensity = 0.003f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.3f, 0.3f, 0.3f, 1f);
            // Baked Lit は環境光を球面調和(ambientProbe)から読むので、同じ明るさを直接入れます。
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(new Color(0.3f, 0.3f, 0.3f, 1f));
            RenderSettings.ambientProbe = probe;
            DynamicGI.UpdateEnvironment();
        }

        private Color Sample(Camera camera, GameObject target, Material material, Vector3 viewport, bool show)
        {
            RenderTexture renderTexture = RenderTexture.GetTemporary(
                RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGBA32, false, true);
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                target.GetComponent<MeshRenderer>().sharedMaterial = material;
                target.SetActive(show);
                camera.targetTexture = renderTexture;
                RadialGlobalRenderSystem.MarkDirty();
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, RenderWidth, RenderHeight), 0, 0);
                readback.Apply();
                int x = Mathf.Clamp(Mathf.RoundToInt(viewport.x * RenderWidth), 0, RenderWidth - 1);
                int y = Mathf.Clamp(Mathf.RoundToInt(viewport.y * RenderHeight), 0, RenderHeight - 1);
                return readback.GetPixel(x, y);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(readback);
                RenderTexture.ReleaseTemporary(renderTexture);
            }
        }

        private static float MaxDifference(Color a, Color b) =>
            Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));

        private Camera CreateCamera(string name, bool radial)
        {
            var go = new GameObject(name);
            m_Objects.Add(go);
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60f;
            camera.aspect = (float)RenderWidth / RenderHeight;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 5000f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            if (radial)
            {
                RadialCamera driver = go.AddComponent<RadialCamera>();
                driver.farClip = RadialCamera.DefaultFarClip;
                driver.SetIdentityViewScale();
            }

            return camera;
        }

        private GameObject CreateTarget(Vector3 position, Quaternion rotation, float size)
        {
            var lightObject = new GameObject("RadialFogParityTests Light");
            m_Objects.Add(lightObject);
            lightObject.transform.rotation = Quaternion.LookRotation(rotation * Vector3.forward);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.6f;
            light.shadows = LightShadows.None;

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "RadialFogParityTests Target";
            m_Objects.Add(go);
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = Vector3.one * size;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private Material CreateMaterial(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            Assert.That(shader, Is.Not.Null, shaderName + " が見つかりません。");
            var material = new Material(shader);
            m_Assets.Add(material);
            // 色が 1 で頭打ちになると霧の差が隠れるので、暗めの灰色にします。
            var baseColor = new Color(0.4f, 0.4f, 0.4f, 1f);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", baseColor);
            if (material.HasProperty("_Color")) material.SetColor("_Color", baseColor);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
            if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
            if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            return material;
        }

        private static void RequireGraphicsDevice()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("GPU が要ります（-nographics では実行しません）。");
            }
        }
    }
}
