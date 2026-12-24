using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Build;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Standard/Radialが同じURP SSAO resourceを安全に共有する契約です。</summary>
    [TestFixture]
    public sealed class RadialSsaoCompatibilityTests
    {
        private const string RadialRendererPath =
            "Assets/Settings/PC/PC_High_Renderer.asset";
        private const string ScreenRendererPath =
            "Assets/Settings/PC/PC_High_ScreenRenderer.asset";

        // 追跡する状態は標準URPのSSAO（生成物は追跡しない）です。Radial側の接続を検査するテストは、
        // 対数への切替と同じ接続（生成して共有resourceへ設定）を先に行い、終わったら標準へ戻します。
        [SetUp]
        public void ConnectGeneratedSsao()
        {
            Assert.That(OmniSsaoResourceAdapter.TryInstall(out string error), Is.True, error);
        }

        [TearDown]
        public void RestoreStandardSsao()
        {
            OmniSsaoResourceAdapter.TryRestore(out _);
        }

        [Test]
        public void StandardRestoreDisconnectsGeneratedSsao()
        {
            // 対数の接続（SetUp）から標準へ戻すと、SSAOの接続は URP 原本へ戻らなければならない（決定9）。
            Assert.That(OmniSsaoResourceAdapter.IsConnectedToGenerated(), Is.True);

            RadialRenderingSwitch.RestoreStandardRendererResources();

            Assert.That(OmniSsaoResourceAdapter.IsConnectedToGenerated(), Is.False);
        }

        [TestCase(-1f, 1f, true, 2f)]
        [TestCase(-1f, 0f, false, 2f)]
        [TestCase(1f, 1f, false, 2f)]
        [TestCase(0f, 1f, false, 0f)]
        [TestCase(0f, 1f, false, -1f)]
        public void DepthCurveUsesTheOwnerOfTheGeometryPacket(
            float transformMode, float cameraActive, bool cameraOwnsCurve, float objectMode)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialCurveContract.shader");
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            var material = new Material(shader);
            var target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            var commands = new UnityEngine.Rendering.CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            var cameraCurve = new Vector4(0f, 0f, 0f, 2f);
            var objectCurve = new Vector4(0f, objectMode, 0f, -3f);
            try
            {
                // 二つのpacketを意図的に違える。別Camera・過去MPBへの依存を検出する。
                material.SetFloat("_RadialGlobal_UseRadialTransform", transformMode);
                material.SetVector("_OmniRadialCamera_State", new Vector4(cameraActive, 0, 1, 0));
                material.SetVector("_OmniRadialCamera_Curve", cameraCurve);
                material.SetFloat("_RadialGlobal_Mode", objectCurve.y);
                material.SetFloat("_RadialGlobal_Log2ViewScale", objectCurve.w);
                target.Create();
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.magenta);
                commands.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                pixels.Apply();
                Color actual = pixels.GetPixel(0, 0);
                Vector4 expected = cameraOwnsCurve ? cameraCurve : objectCurve;
                Assert.That(actual.g, Is.EqualTo(expected.y).Within(1e-6f), "mode");
                Assert.That(actual.a, Is.EqualTo(expected.w).Within(1e-6f), "log2(M)");
                double scale = System.Math.Pow(2.0, expected.w);
                const double distance = 1.0 / 1024.0;
                double atOrigin = expected.y < 0f ? 0.0 :
                    System.Math.Log(scale / System.Math.Log(2.0), 2.0);
                double nearOrigin = expected.y < 0f ? 0.0 :
                    System.Math.Log(System.Math.Log(1.0 + distance * scale, 2.0) / distance, 2.0);
                Assert.That(actual.r, Is.EqualTo(atOrigin).Within(1e-6), "origin");
                Assert.That(actual.b, Is.EqualTo(nearOrigin).Within(0.002), "near origin");
            }
            finally
            {
                RenderTexture.active = previous;
                commands.Dispose();
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void RadialRendererの実行中Ssaoは共有Resourceと同じShaderを使う()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            ScriptableRendererFeature feature = FindSsao(renderer);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.GeneratedShaderPath);
            Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(
                (ScreenSpaceAmbientOcclusion)feature, product, out string error), Is.True, error);
            Assert.That(BoundMaterial(feature).shader, Is.SameAs(product),
                "共有resourceだけを更新しても、URP SSAOが既に持つMaterialのshaderは更新されません。");
        }

        /// <summary>URPを描画器の作り直しで元のshaderへ戻し、次の描画で揃い直すことを、実際のカメラの描画で確かめる。</summary>
        [Test]
        public void 描画器を作り直しても次の描画で対数用のShaderへ揃う()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            var feature = (ScreenSpaceAmbientOcclusion)FindSsao(renderer);
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.SourceShaderPath);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.GeneratedShaderPath);
            FieldInfo cached = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader",
                BindingFlags.Instance | BindingFlags.NonPublic);
            RenderPipelineAsset previous = QualitySettings.renderPipeline;
            var pipelines = new[] { UniversalRenderPipelineAsset.Create(renderer), UniversalRenderPipelineAsset.Create(renderer) };
            var target = new RenderTexture(32, 32, 24);
            var camera = new GameObject("SSAO Camera", typeof(Camera)).GetComponent<Camera>();
            try
            {
                camera.targetTexture = target;
                cached.SetValue(feature, source);
                for (int step = 0; step < 6; step++)
                {
                    // 資産の切り替え、描画器の破棄、古いMaterialを残した作り直し。
                    QualitySettings.renderPipeline = pipelines[step % 2];
                    camera.Render();
                    Assert.That(BoundMaterial(feature).shader, Is.SameAs(product), "資産の切り替え " + step);
                    renderer.SetDirty();
                    camera.Render();
                    Assert.That(BoundMaterial(feature).shader, Is.SameAs(product), "描画器の作り直し " + step);
                }

                Assert.That(OmniSsaoResourceAdapter.TryRestore(out string error), Is.True, error);
                cached.SetValue(feature, product);
                renderer.SetDirty();
                camera.Render();
                Assert.That(BoundMaterial(feature).shader, Is.SameAs(source), "標準へ戻した後の作り直し");
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(target);
                foreach (UniversalRenderPipelineAsset pipeline in pipelines) Object.DestroyImmediate(pipeline);
                OmniSsaoResourceAdapter.TryInstall(out _);
            }
        }

        private static Material BoundMaterial(ScriptableRendererFeature feature)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object pass = typeof(ScreenSpaceAmbientOcclusion).GetField("m_AAOPass", flags).GetValue(feature);
            return pass?.GetType().GetField("m_Material", flags).GetValue(pass) as Material;
        }

        [Test]
        public void 古いSsaoCache再接続は設定と無効状態を保持する()
        {
            var source = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            var feature = Object.Instantiate((ScreenSpaceAmbientOcclusion)FindSsao(source));
            try
            {
                feature.SetActive(false);
                feature.Dispose();
                FieldInfo shaderField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                shaderField.SetValue(feature, AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.SourceShaderPath));
                feature.Create();
                string before = EditorJsonUtility.ToJson(feature);
                Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.GeneratedShaderPath);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out string error), Is.True, error);
                Assert.That(EditorJsonUtility.ToJson(feature), Is.EqualTo(before));
                Assert.That(feature.isActive, Is.False);
                Assert.That(BoundMaterial(feature).shader, Is.SameAs(product));
                // 二度目の同期でMaterialを再生成しないことも確認する。
                FieldInfo passField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_AAOPass",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                object pass = passField.GetValue(feature);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out error), Is.True, error);
                Assert.That(passField.GetValue(feature), Is.SameAs(pass));
            }
            finally
            {
                feature.Dispose();
                Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void 別所有者のSsaoShaderCacheを上書きしない()
        {
            var feature = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            try
            {
                feature.Dispose();
                Shader custom = Shader.Find("Hidden/InternalErrorShader");
                Assert.That(custom, Is.Not.Null);
                FieldInfo field = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                field.SetValue(feature, custom);
                Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.GeneratedShaderPath);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out string error), Is.False);
                Assert.That(error, Does.Contain("another owner"));
                Assert.That(BoundMaterial(feature).shader, Is.SameAs(custom));
            }
            finally
            {
                feature.Dispose();
                Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void ProductRadialRenderer_RadialAwareSsaoを有効にする()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            Assert.That(renderer, Is.Not.Null, RadialRendererPath);
            ScriptableRendererFeature ssao = FindSsao(renderer);

            Assert.That(
                ssao.isActive,
                Is.True,
                "Radial rendererはphysical depth reconstruction対応SSAOを使用します。");
        }

        [Test]
        public void ScreenCameraRenderer_Ssaoを維持する()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(ScreenRendererPath);
            Assert.That(renderer, Is.Not.Null, ScreenRendererPath);
            Assert.That(FindSsao(renderer).isActive, Is.True);
        }

        [Test]
        public void Urp176ResourceContractと生成Shader接続を維持する()
        {
            Assert.That(
                OmniSsaoResourceAdapter.TryValidateContract(out string contractError),
                Is.True,
                contractError);
            Assert.That(
                OmniSsaoResourceAdapter.TryValidateInstalled(out string installError),
                Is.True,
                installError);

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniShaderGenerator.SsaoShaderOutputPath);
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void 生成SsaoShaderはFullscreen専用Sidecarだけを参照する()
        {
            string shaderPath = OmniShaderGenerator.SsaoShaderOutputPath;
            string hlslPath = OmniShaderGenerator.SsaoHlslOutputPath;
            Assert.That(File.Exists(shaderPath), Is.True, shaderPath);
            Assert.That(File.Exists(hlslPath), Is.True, hlslPath);

            string shader = File.ReadAllText(shaderPath);
            Assert.That(
                Count(shader, "#include \"" + hlslPath + "\""),
                Is.EqualTo(11));
            Assert.That(shader, Does.Contain(OmniShaderGenerator.SsaoShaderName));
            Assert.That(shader, Does.Not.Contain("ScenePickingPass"));
            Assert.That(shader, Does.Not.Contain("RadialVertexInject"));

            string hlsl = File.ReadAllText(hlslPath);
            Assert.That(hlsl, Does.Contain("RadialScreenSpace.hlsl"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenPhysicalLinearEyeDepth"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenToMappedCameraRelative"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenPositionVS"));
        }

        private static ScriptableRendererFeature FindSsao(
            UniversalRendererData renderer) =>
            renderer.rendererFeatures.Single(
                feature => feature != null &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion");

        private static int Count(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }
    }
}
