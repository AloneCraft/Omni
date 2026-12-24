using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP デカールの包括的回帰テストです。
    /// <list type="bullet">
    /// <item>対数 Far 短縮時の遠距離 <see cref="DecalProjector"/> Far 補正</item>
    /// <item>ScreenSpace / GBuffer / VFX Decal の物理法線再構築・正投影/鏡映ガード・非 Reversed-Z・Mesh Decal 画素深度・受け側 RenderingLayers/DepthNormals 契約</item>
    /// </list>
    /// </summary>
    public sealed class DecalComprehensiveRegressionTests
    {
        [Test]
        public void ResolveDecalProjectorFar_ExtendsOnlyForVisibleDistantProjectors()
        {
            var objects = new List<GameObject>();
            try
            {
                var camGo = new GameObject("DecalFarCamera", typeof(Camera));
                objects.Add(camGo);
                camGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Camera cam = camGo.GetComponent<Camera>();
                cam.nearClipPlane = 0.3f;
                cam.farClipPlane = 1000f;
                cam.fieldOfView = 60f;
                cam.aspect = 16f / 9f;
                cam.cullingMask = ~0;

                const float shortenedFar = 99.75f;

                DecalProjector CreateProjector(string name, Vector3 pos, float drawDist, int layer = 0, bool enabled = true)
                {
                    var go = new GameObject(name, typeof(DecalProjector));
                    go.layer = layer;
                    objects.Add(go);
                    go.transform.position = pos;
                    var p = go.GetComponent<DecalProjector>();
                    p.size = new Vector3(4f, 4f, 4f);
                    p.drawDistance = drawDist;
                    p.enabled = enabled;
                    return p;
                }

                // 1) 写像 Far の内側 (10m) だけでは renderFar を 1 ビットも変えない。
                DecalProjector nearProj = CreateProjector("NearDecal", new Vector3(0f, 0f, 10f), 1000f);
                float nearResult = RadialGlobalRenderSystem.ResolveDecalProjectorFar(cam, shortenedFar, new[] { nearProj });
                Assert.That(nearResult, Is.EqualTo(shortenedFar));

                // 2) 遠距離だが drawDistance 外 / 背後 / 無効 / 別レイヤーの投影体でも無駄に広げない。
                DecalProjector outOfDrawDist = CreateProjector("OutOfDrawDist", new Vector3(0f, 0f, 300f), 50f);
                DecalProjector behind = CreateProjector("Behind", new Vector3(0f, 0f, -250f), 1000f);
                DecalProjector disabled = CreateProjector("Disabled", new Vector3(0f, 0f, 250f), 1000f, enabled: false);
                DecalProjector wrongLayer = CreateProjector("WrongLayer", new Vector3(0f, 0f, 250f), 1000f, layer: 1);
                cam.cullingMask = 1 << 0;
                float ignoredResult = RadialGlobalRenderSystem.ResolveDecalProjectorFar(
                    cam, shortenedFar, new[] { outOfDrawDist, behind, disabled, wrongLayer });
                Assert.That(ignoredResult, Is.EqualTo(shortenedFar));

                // 3) 視錐台内・有効・drawDistance 内の遠距離投影体 (250m) では 250m 以上 (<= authoredFar) へ拡張される。
                DecalProjector distantVisible = CreateProjector("DistantVisible", new Vector3(0f, 0f, 250f), 1000f, layer: 0);
                float extendedResult = RadialGlobalRenderSystem.ResolveDecalProjectorFar(
                    cam, shortenedFar, new[] { nearProj, distantVisible });
                Assert.That(extendedResult, Is.GreaterThan(253f));
                Assert.That(extendedResult, Is.LessThanOrEqualTo(cam.farClipPlane));
            }
            finally
            {
                for (int i = 0; i < objects.Count; i++)
                {
                    if (objects[i] != null) UnityEngine.Object.DestroyImmediate(objects[i]);
                }
            }
        }

        [Test]
        public void DecalShadersAndVfxPatcher_SatisfyDecalFixesContracts()
        {
            string warpNode = File.ReadAllText(Path.GetFullPath("Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl"));
            Assert.That(warpNode, Does.Contain("bool OmniRadialDecalProjectorActive()"));
            Assert.That(warpNode, Does.Contain("unity_OrthoParams.w > 0.5f"));
            Assert.That(warpNode, Does.Contain("OmniRadialDecalReconstructNormalDerivative"));
            Assert.That(warpNode, Does.Contain("OmniRadialDecalReconstructNormalTap5"));
            Assert.That(warpNode, Does.Contain("OmniRadialDecalReconstructNormalTap9"));
            Assert.That(warpNode, Does.Contain("OMNI_RADIAL_DECAL_MESH_FRAGMENT_DEPTH"));
            Assert.That(warpNode, Does.Contain("0.999999f"));

            string vfxInject = File.ReadAllText(Path.GetFullPath("Assets/Omni/Core/Runtime/Sharders/RadialVfxInject.hlsl"));
            Assert.That(vfxInject, Does.Contain("bool OmniVfxDecalProjectorActive()"));
            Assert.That(vfxInject, Does.Contain("OMNI_RADIAL_DIAGNOSTIC_VFX_DECAL"));
            Assert.That(vfxInject, Does.Contain("OmniRadialRawDepthFromNdc(depth)"));
            Assert.That(vfxInject, Does.Contain("OmniVfxDecalReconstructNormalDerivative"));
            Assert.That(vfxInject, Does.Contain("#if !defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)"));

            // Forward Decal Output（worldToDecal0）も Decal 出力として検出し、Soft Particle の VFXSampleDepth 誤置換を避ける。
            const string sampleForwardDecalVfx =
                "Shader \"Hidden/VFX/ForwardDecalTest\" {\n" +
                "SubShader { Pass {\n" +
                "HLSLPROGRAM\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                "nointerpolation float4 worldToDecal0 : TEXCOORD2;\n" +
                "ENDHLSL\n" +
                "} } }\n";
            RadialVfxShaderPatcher.PatchResult patch = RadialVfxShaderPatcher.Patch(sampleForwardDecalVfx);
            Assert.That(patch.Supported, Is.True, patch.Error);
            Assert.That(patch.Text, Does.Contain(RadialVfxShaderPatcher.DecalOutputMarker));

            // 受け側シェーダー（RadialGlobalLit / RadialTerrainGrass）の正規 DepthNormals & _WRITE_RENDERING_LAYERS 検証。
            foreach (string shaderPath in new[]
            {
                "Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader",
                "Assets/Omni/Core/Runtime/Sharders/RadialTerrainGrass.shader",
            })
            {
                string src = File.ReadAllText(Path.GetFullPath(shaderPath));
                Assert.That(src, Does.Contain("_WRITE_RENDERING_LAYERS"), shaderPath);
                Assert.That(src, Does.Contain("EncodeMeshRenderingLayer()"), shaderPath);
                Assert.That(src, Does.Contain("_GBUFFER_NORMALS_OCT"), shaderPath);
                Assert.That(src, Does.Not.Contain("normalWS * 0.5 + 0.5"), shaderPath);

                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.That(shader, Is.Not.Null, shaderPath);
                Assert.That(shader.isSupported, Is.True, shaderPath);
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, shaderPath + " must compile without shader errors.");
            }
        }
    }
}
