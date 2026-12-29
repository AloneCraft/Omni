using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Shader Graph が Radial（対数）へ変換できる範囲と、できない範囲を固定します（文書: DevelopmentDocs/RadialGenerator.md「Shader Graph の変換できる範囲」）。
    /// 変換できる側は、デモ（CosmicScale）の Unlit Graph と、深度の確認用 Graph を実際に変換して契約を確かめます。
    /// できない側は、URP の SubTarget ごとに、拒否の理由が出ることを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class GraphRadialContractTests
    {
        private const string CosmicGraphs = "Assets/Omni/Demos/CosmicScale/Shaders/Graphs";
        private const string DepthFixtures = "Assets/Developer/Tests/EditMode/OmniManager/ShaderGraphDepth";

        /// <summary>画面座標やIDを巻き込まず、物理surface属性だけを補間する境界を固定します。</summary>
        [Test]
        public void GraphSurfaceVaryings_OnlyPhysicalAttributesAreHomogenized()
        {
            string code = SurfaceVaryingHelpers();
            var fields = Regex.Matches(code, @"input\.([\w.]+) \*= weight;");
            var names = new string[fields.Count];
            for (int i = 0; i < fields.Count; i++) names[i] = fields[i].Groups[1].Value;
            Assert.That(names,
                Is.EquivalentTo(new[] { "positionWS", "normalWS", "tangentWS", "texCoord0",
                    "texCoord1", "texCoord2", "texCoord3", "texCoord4", "texCoord5", "texCoord6", "texCoord7", "color", "diffuseGIData0", "diffuseGIData1", "diffuseGIData2",
                    "staticLightmapUV", "dynamicLightmapUV", "sh", "probeOcclusion", "fogFactorAndVertexLight.yzw", "shadowCoord",
                    // URP の Terrain Lit Graph の専用構造体(TerrainPassDefine)。xyz は物理の法線、w は Logical の視線。
                    "normalViewDir", "tangentViewDir", "bitangentViewDir" }));
        }

        /// <summary>
        /// 製品のPack/Unpack helperをメモリ上のShaderで実行し、独立した物理clip-W式と比較します。
        /// w=1は客観表示等の恒等経路。新しいfixture資産やmetaは作りません。
        /// </summary>
        [TestCase(false, false, false, false)]
        [TestCase(false, true, false, false)]
        [TestCase(true, false, false, false)]
        [TestCase(false, false, true, false)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(false, false, false, true)]
        public void GraphSurfaceVaryings_GpuInterpolationUsesPhysicalClipW(bool unitWeight, bool alternateMappedW, bool lightmaps, bool screenShadow)
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
            Shader shader = null;
            Material material = null;
            RenderTexture target = null;
            Texture2D readback = null;
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                string source = SurfaceVaryingShader(SurfaceVaryingHelpers());
                if (lightmaps) source = source.Replace("// LIGHTMAP_VARIANT", "#define LIGHTMAP_ON\n#define DYNAMICLIGHTMAP_ON");
                if (screenShadow) source = source.Replace("// SCREEN_SHADOW_VARIANT", "#define _MAIN_LIGHT_SHADOWS_SCREEN");
                shader = ShaderUtil.CreateShaderAsset(source);
                Assert.That(shader, Is.Not.Null);
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                material.SetFloat("_UnitWeight", unitWeight ? 1f : 0f);
                material.SetFloat("_AlternateMappedW", alternateMappedW ? 1f : 0f);
                target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                Assert.That(target.Create(), Is.True);
                readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
                command.SetRenderTarget(target);
                command.ClearRenderTarget(false, true, Color.clear);
                command.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                readback.Apply();
                Color pixel = readback.GetPixel(0, 0);
                Assert.That(pixel.a, Is.EqualTo(1f).Within(1e-5), "対象画素が描かれていません。");
                Assert.That(pixel.r, Is.LessThan(2e-5f), "物理surface属性が物理clip-W式と一致しません。");
                Assert.That(pixel.g, Is.LessThan(2e-5f), "画面座標またはIDが変更されました。");
                if (unitWeight)
                    Assert.That(pixel.b, Is.EqualTo(0f).Within(1e-5));
                else
                    Assert.That(pixel.b, Is.GreaterThan(0.01f),
                        "未補正のmapped-W補間との差が無い試験では補正漏れを検出できません。");
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = previousAsync;
                command.Release();
                if (readback != null) Object.DestroyImmediate(readback);
                if (target != null) Object.DestroyImmediate(target);
                if (material != null) Object.DestroyImmediate(material);
                if (shader != null) Object.DestroyImmediate(shader);
            }
        }

        // 製品HLSLの関数をそのまま試験し、C#側へ補正式を複製しません。
        private static string SurfaceVaryingHelpers()
        {
            string source = File.ReadAllText(Omni.OmniProductPaths.CombineAbsolute("Runtime/Sharders/RadialWarpNode.hlsl"));
            int start = source.IndexOf("Varyings OmniRadialGraphScaleSurfaceVaryings(", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            int end = source.IndexOf("// このincludeはGraph Includesとして", start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start));
            return source.Substring(start, end - start);
        }

        private static string SurfaceVaryingShader(string helpers) => @"
Shader ""Hidden/Omni/Tests/GraphSurfaceVaryings"" {
SubShader { Pass { Cull Off ZTest Always ZWrite Off
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vertex
#pragma fragment Fragment
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TANGENT_WS
#define VARYINGS_NEED_TEXCOORD0
#define VARYINGS_NEED_TEXCOORD1
#define VARYINGS_NEED_TEXCOORD2
#define VARYINGS_NEED_TEXCOORD3
#define VARYINGS_NEED_TEXCOORD4
#define VARYINGS_NEED_TEXCOORD5
#define VARYINGS_NEED_TEXCOORD6
#define VARYINGS_NEED_TEXCOORD7
#define VARYINGS_NEED_COLOR
#define VARYINGS_NEED_SIX_WAY_DIFFUSE_GI_DATA
#define SHADERPASS 0
#define SHADERPASS_FORWARD 0
#define USE_APV_PROBE_OCCLUSION
#define VARYINGS_NEED_FOG_AND_VERTEX_LIGHT
#define VARYINGS_NEED_SHADOWCOORD
#define REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR
// LIGHTMAP_VARIANT
// SCREEN_SHADOW_VARIANT
float _UnitWeight, _AlternateMappedW;
static float4 _OmniRadialGraphDepthPositionOS;
struct Varyings {
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
    float4 tangentWS : TEXCOORD2;
    float4 texCoord0 : TEXCOORD3;
    float4 texCoord1 : TEXCOORD4;
    float4 texCoord2 : TEXCOORD5;
    float4 texCoord3 : TEXCOORD6;
    float4 color : TEXCOORD7;
    float4 screenPosition : TEXCOORD8;
    nointerpolation uint instanceID : TEXCOORD9;
    float4 texCoord4 : TEXCOORD11;
    float4 texCoord5 : TEXCOORD12;
    float4 texCoord6 : TEXCOORD13;
    float4 texCoord7 : TEXCOORD14;
    float2 staticLightmapUV : TEXCOORD15;
    float2 dynamicLightmapUV : TEXCOORD16;
    float3 sh : TEXCOORD17;
    float4 probeOcclusion : TEXCOORD18;
    float4 fogFactorAndVertexLight : TEXCOORD19;
    float4 shadowCoord : TEXCOORD20;
    float4 diffuseGIData0 : TEXCOORD21;
    float4 diffuseGIData1 : TEXCOORD22;
    float4 diffuseGIData2 : TEXCOORD23;
};
typedef Varyings PackedVaryings;
PackedVaryings PackVaryings(Varyings input) { return input; }
Varyings UnpackVaryings(PackedVaryings input) { return input; }
" + helpers + @"
struct Output { PackedVaryings packed; float weight : TEXCOORD10; };
Output Vertex(uint id : SV_VertexID) {
    float3 mappedWs = _AlternateMappedW > 0.5 ? float3(7, 1, 3) : float3(1, 3, 7);
    float3 physicalWs = _UnitWeight > 0.5 ? mappedWs : float3(2, 5, 11);
    float weight = mappedWs[id] / physicalWs[id];
    float a = id == 0 ? -0.2 : id == 1 ? 0.8 : 1.5;
    Varyings v = (Varyings)0;
    float2 xy = id == 0 ? float2(-1,-1) : id == 1 ? float2(3,-1) : float2(-1,3);
    v.positionCS = float4(xy, 0.5, 1) * mappedWs[id];
    v.positionWS = a + float3(1,2,3);
    v.normalWS = a + float3(-1,2,-3);
    v.tangentWS = a + float4(4,5,6,-1);
    v.texCoord0 = a + float4(0,1,2,3);
    v.texCoord1 = a + float4(4,5,6,7);
    v.texCoord2 = a + float4(8,9,10,11);
    v.texCoord3 = a + float4(12,13,14,15);
    v.texCoord4 = v.texCoord0;
    v.texCoord5 = v.texCoord1;
    v.texCoord6 = v.texCoord2;
    v.texCoord7 = v.texCoord3;
    v.staticLightmapUV = a + float2(1,2);
    v.dynamicLightmapUV = a + float2(3,4);
    v.sh = a + float3(1,2,3);
    v.probeOcclusion = a + float4(1,2,3,4);
    v.fogFactorAndVertexLight = float4(0.7, a + float3(1,2,3));
    v.shadowCoord = a + float4(1,2,3,4);
    v.diffuseGIData0 = a + float4(2,3,4,5);
    v.diffuseGIData1 = a + float4(-3,5,7,11);
    v.diffuseGIData2 = a + float4(13,-2,17,19);
    v.color = a + float4(-2,3,4,5);
    v.screenPosition = float4(2,3,4,5);
    v.instanceID = 17;
    _OmniRadialGraphDepthPositionOS = float4(0,0,0,weight);
    Output o;
    o.packed = OmniRadialGraphPackVaryings(v);
    o.weight = weight;
    return o;
}
float MaxAbs(float4 v) { v = abs(v); return max(max(v.x,v.y),max(v.z,v.w)); }
float4 Fragment(Output input) : SV_Target {
    _OmniRadialGraphFragmentSurfaceWeight = input.weight;
    Varyings v = OmniRadialGraphUnpackVaryings(input.packed);
    // 1x1対象の中心でのscreen barycentricは(1/2,1/4,1/4)。補正式とは独立の期待値です。
    float3 bary = float3(0.5,0.25,0.25);
    float3 mappedWs = _AlternateMappedW > 0.5 ? float3(7,1,3) : float3(1,3,7);
    float3 physicalWs = _UnitWeight > 0.5 ? mappedWs : float3(2,5,11);
    float3 values = float3(-0.2,0.8,1.5);
    float a = dot(bary / physicalWs, values) / dot(bary / physicalWs, float3(1,1,1));
    float raw = dot(bary / mappedWs, values) / dot(bary / mappedWs, float3(1,1,1));
    float error = MaxAbs(float4(v.positionWS - (a + float3(1,2,3)),0));
    error = max(error, MaxAbs(float4(v.normalWS - (a + float3(-1,2,-3)),0)));
    error = max(error, MaxAbs(v.tangentWS - (a + float4(4,5,6,-1))));
    error = max(error, MaxAbs(v.texCoord0 - (a + float4(0,1,2,3))));
    error = max(error, MaxAbs(v.texCoord1 - (a + float4(4,5,6,7))));
    error = max(error, MaxAbs(v.texCoord2 - (a + float4(8,9,10,11))));
    error = max(error, MaxAbs(v.texCoord3 - (a + float4(12,13,14,15))));
    error = max(error, MaxAbs(v.color - (a + float4(-2,3,4,5))));
    error = max(error, MaxAbs(v.texCoord4 - (a + float4(0,1,2,3))));
    error = max(error, MaxAbs(v.texCoord5 - (a + float4(4,5,6,7))));
    error = max(error, MaxAbs(v.texCoord6 - (a + float4(8,9,10,11))));
    error = max(error, MaxAbs(v.texCoord7 - (a + float4(12,13,14,15))));
#if defined(LIGHTMAP_ON)
    error = max(error, MaxAbs(float4(v.staticLightmapUV - (a + float2(1,2)),0,0)));
#else
    error = max(error, MaxAbs(float4(v.sh - (a + float3(1,2,3)),0)));
#endif
#if defined(DYNAMICLIGHTMAP_ON)
    error = max(error, MaxAbs(float4(v.dynamicLightmapUV - (a + float2(3,4)),0,0)));
#endif
    error = max(error, MaxAbs(v.probeOcclusion - (a + float4(1,2,3,4))));
    error = max(error, MaxAbs(float4(v.fogFactorAndVertexLight.yzw - (a + float3(1,2,3)),0)));
#if !defined(_MAIN_LIGHT_SHADOWS_SCREEN)
    error = max(error, MaxAbs(v.shadowCoord - (a + float4(1,2,3,4))));
#endif
    error = max(error, MaxAbs(v.diffuseGIData0 - (a + float4(2,3,4,5))));
    error = max(error, MaxAbs(v.diffuseGIData1 - (a + float4(-3,5,7,11))));
    error = max(error, MaxAbs(v.diffuseGIData2 - (a + float4(13,-2,17,19))));
    float unchanged = max(MaxAbs(v.screenPosition - float4(2,3,4,5)), abs((float)v.instanceID - 17));
#if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
    unchanged = max(unchanged, MaxAbs(v.shadowCoord - (raw + float4(1,2,3,4))));
#endif
    unchanged = max(unchanged, abs(v.fogFactorAndVertexLight.x - 0.7));
    unchanged = max(unchanged, MaxAbs(v.positionCS - input.packed.positionCS));
    return float4(error, unchanged, abs(a-raw), 1);
}
ENDHLSL
} } }";

        /// <summary>
        /// 変換すると、頂点の位置を Radial へ渡すノードと Radial の契約プロパティが入り、元の Graph は変わらず、
        /// 再変換しても同じで、Shader としてエラーなく読め、Radial 対応（_RadialGlobal_UseRadialTransform を宣言）と判定されます。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicMoon.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph")]
        [TestCase(DepthFixtures + "/OmniGraphDepthFixtureUnlit.shadergraph")]
        [TestCase(DepthFixtures + "/OmniGraphDepthFixtureLit.shadergraph")]
        public void UnlitAndLitGraphs_ConvertToTheRadialContract(string sourcePath)
        {
            Assert.That(File.Exists(Path.GetFullPath(sourcePath)), Is.True, sourcePath);
            string sourceBefore = File.ReadAllText(Path.GetFullPath(sourcePath));
            Assert.That(OmniShaderPipelineValidator.TryValidatePath(sourcePath, out string error), Is.True, error);

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.That(generatedPath, Is.EqualTo(RadialMaterialConverter.GetOmniOutputPath(sourcePath)));
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.Contains("RadialKeepObjectPosition", generated, "Radial の頂点ノードが入っていません");
            StringAssert.Contains("_RadialGlobal_UseRadialTransform", generated, "Radial の契約プロパティが入っていません");
            Assert.That(File.ReadAllText(Path.GetFullPath(sourcePath)), Is.EqualTo(sourceBefore), "変換が元の Graph を書き換えました");

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, "生成した Graph を Shader として読めません: " + generatedPath);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, "生成した Graph にコンパイルエラーがあります: " + generatedPath);
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(shader), Is.True,
                "Radial 対応（_RadialGlobal_UseRadialTransform の宣言）と判定されません: " + generatedPath);

            Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
            Assert.That(File.ReadAllText(Path.GetFullPath(generatedPath)), Is.EqualTo(generated), "再変換が冪等ではありません");
        }

        [Test]
        public void ResolveRadialGraph_RepairsInvalidImportWithoutChangingGuid()
        {
            string sourcePath = DepthFixtures + "/Reimport_" + Guid.NewGuid().ToString("N") + ".shadergraph";
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            try
            {
                Assert.That(AssetDatabase.CopyAsset(
                    DepthFixtures + "/OmniGraphDepthFixtureLit.shadergraph", sourcePath), Is.True);
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
                Assert.That(source, Is.Not.Null);
                string sourceText = File.ReadAllText(sourcePath);
                Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
                string guid = AssetDatabase.AssetPathToGUID(generatedPath);
                string graph = File.ReadAllText(generatedPath);
                string includeGuid = AssetDatabase.AssetPathToGUID(
                    OmniProductPaths.Combine("Runtime/Sharders/RadialWarpNode.hlsl"));
                Assert.That(includeGuid, Is.Not.Empty);
                StringAssert.Contains(includeGuid, graph);

                // パッケージ削除中の再importと同じく、生成済みGraphのHLSL参照を解決不能にします。
                File.WriteAllText(generatedPath, graph.Replace(includeGuid, Guid.NewGuid().ToString("N")));
                bool ignoreMessages = LogAssert.ignoreFailingMessages;
                try
                {
                    LogAssert.ignoreFailingMessages = true;
                    AssetDatabase.ImportAsset(generatedPath,
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = ignoreMessages;
                }
                Assert.That(AssetDatabase.LoadAssetAtPath<Shader>(generatedPath), Is.Not.Null,
                    "失敗したGraphもShaderとして見つかるケースを検証します。");
                Assert.That(RadialMaterialConverter.TryValidateImportedShaderGraph(
                    generatedPath, false, out _), Is.False);

                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(
                    source, true, out Shader repaired, out bool changed, out string reason), Is.True, reason);
                Assert.That(changed, Is.True);
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(repaired), Is.True);
                Assert.That(AssetDatabase.AssetPathToGUID(generatedPath), Is.EqualTo(guid));
                Assert.That(File.ReadAllText(generatedPath), Is.EqualTo(graph));
                Assert.That(File.ReadAllText(sourcePath), Is.EqualTo(sourceText));
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
                AssetDatabase.DeleteAsset(sourcePath);
            }
        }

        /// <summary>
        /// 変換の直後の写しは、どの種類の Graph でも「古い」と判定しません。改行の違い（Git の取り出しで変わる）も数えません。
        /// 判定がいつも「古い」になると、切替の確認に更新の予定が残り続けます。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(DepthFixtures + "/OmniGraphDepthFixtureLit.shadergraph")]
        public void FreshGraphCopy_IsNotStale(string fixturePath)
        {
            string sourcePath = DepthFixtures + "/Fresh_" + Guid.NewGuid().ToString("N") + ".shadergraph";
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            try
            {
                Assert.That(AssetDatabase.CopyAsset(fixturePath, sourcePath), Is.True);
                Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
                Assert.That(OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out string reason), Is.False, reason);

                string graph = File.ReadAllText(generatedPath).Replace("\r\n", "\n");
                File.WriteAllText(generatedPath, graph.Replace("\n", "\r\n"));
                Assert.That(OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out reason), Is.False, reason);
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
                AssetDatabase.DeleteAsset(sourcePath);
            }
        }

        /// <summary>
        /// 元の Graph を直すと、写しは「古い」と判定され、切替の前の更新で、同じ GUID のまま作り直されます。
        /// 判定は写しを書き換えません（一覧の表示で資産が変わらないため）。
        /// </summary>
        [Test]
        public void EditedSourceGraph_MarksCopyStaleAndUpdatesItInPlace()
        {
            string sourcePath = DepthFixtures + "/Edited_" + Guid.NewGuid().ToString("N") + ".shadergraph";
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            try
            {
                Assert.That(AssetDatabase.CopyAsset(
                    DepthFixtures + "/OmniGraphDepthFixtureLit.shadergraph", sourcePath), Is.True);
                Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
                string guid = AssetDatabase.AssetPathToGUID(generatedPath);
                string before = File.ReadAllText(generatedPath);

                // Graph の分類（m_Path）は写しへそのまま渡り、Shader の名前に出ます。
                const string editedCategory = "OmniTests/EditedGraph";
                string source = File.ReadAllText(sourcePath);
                string edited = Regex.Replace(source, "\"m_Path\"\\s*:\\s*\"[^\"]*\"", "\"m_Path\": \"" + editedCategory + "\"");
                Assert.That(edited, Is.Not.EqualTo(source));
                File.WriteAllText(sourcePath, edited);
                AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceSynchronousImport);

                Assert.That(OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out string reason), Is.True);
                Assert.That(reason, Is.Not.Empty);
                Assert.That(File.ReadAllText(generatedPath), Is.EqualTo(before));

                Assert.That(OmniShaderGenerator.TryUpdateGeneratedShader(sourcePath, out reason), Is.True, reason);
                Assert.That(AssetDatabase.AssetPathToGUID(generatedPath), Is.EqualTo(guid));
                Assert.That(AssetDatabase.LoadAssetAtPath<Shader>(generatedPath).name, Does.StartWith(editedCategory + "/"));
                Assert.That(OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out reason), Is.False, reason);
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
                AssetDatabase.DeleteAsset(sourcePath);
            }
        }

        /// <summary>
        /// 変換した Graph は、標準のバリアントと Scene BRG（DOTS_INSTANCING_ON）のバリアントの両方で、描画に使う Pass が D3D でコンパイルできます。
        /// DOTS のバリアントは、変換器の include が OMNI_BRG_SIDECAR を定義して camera packet と object 値を instance data から読むためのものです
        /// （無いと、遠い Logical 物体が BRG で描かれない。契約テスト GraphInclude_DefinesBrgSidecarContractForDotsVariants）。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph", "Unlit")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph", "Unlit")]
        public void ConvertedGraph_CompilesForStandardAndDotsVariants(string sourcePath, string forwardPass)
        {
            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, generatedPath);
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            int compiled = 0;
            for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
            {
                ShaderData.Pass pass = subshader.GetPass(passIndex);
                if (pass.Name != forwardPass && pass.Name != "DepthOnly") continue;
                foreach (string[] keywords in new[] { new string[0], new[] { "DOTS_INSTANCING_ON" } })
                    foreach (UnityEditor.Rendering.ShaderType stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(
                            stage, keywords, UnityEditor.Rendering.ShaderCompilerPlatform.D3D12, BuildTarget.StandaloneWindows64);
                        Assert.That(info.Success, Is.True,
                            $"{sourcePath} pass={pass.Name} [{string.Join(",", keywords)}] {stage}: " +
                            string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message)));
                        compiled++;
                    }
            }
            Assert.That(compiled, Is.EqualTo(8), "Forward(Unlit) と DepthOnly の 2 Pass × 2 バリアント × 2 ステージを確かめます");
        }

        /// <summary>
        /// Emission ブロックが無い Graph（Unlit）には、PBR の照明用の論理視線の注入（Custom Interpolator と Emission の恒等ノード）は入りません。
        /// View Direction ノードの値は、これとは別に、ノードの差し替えで論理視線になります（GraphViewDirectionTests）。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph")]
        public void UnlitGraph_GetsNoLogicalViewInjection(string sourcePath)
        {
            string generated = File.ReadAllText(Path.GetFullPath(OmniShaderGenerator.Generate(sourcePath)));
            StringAssert.DoesNotContain("RadialGetLogicalViewDirection", generated);
            StringAssert.DoesNotContain("RadialPreserveEmission", generated);
        }

        /// <summary>
        /// 一般の注入で扱う URP の SubTarget は Lit・Unlit・Six-Way・Terrain Lit です。Canvas・UI・2D の Sprite は、
        /// 物理照明の約束を確かめていないため、SubTarget の名前つきの理由で拒否されます。
        /// </summary>
        [TestCase("UniversalCanvasSubTarget")]
        [TestCase("UniversalUISubTarget")]
        [TestCase("UniversalSpriteLitSubTarget")]
        [TestCase("UniversalSpriteUnlitSubTarget")]
        public void UnverifiedUrpSubTargets_AreRejectedWithTheirName(string subTarget)
        {
            string text = "{\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph." + subTarget + "\"}";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(text, out string reason), Is.False);
            StringAssert.Contains(subTarget, reason);
            StringAssert.Contains("not verified", reason);
        }

        /// <summary>
        /// URP の Terrain Lit Graph(テンプレート「Terrain Standard 4 Layers」)を変換でき、全パスがエラーなくコンパイルできること。
        /// 描いた絵の確認(標準の Terrain Lit との一致、光の向き・色・点光源・10²¹ m 先)は、検証 Scene
        /// RenderingCoverage/TerrainVegetation を capture-terrain-coverage で撮って行った(2026-11-13)。
        /// </summary>
        [Test]
        public void TerrainLitGraph_ConvertsAndEveryPassCompiles()
        {
            const string template = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
            string generated = OmniShaderGenerator.Generate(template);
            Assert.That(generated, Is.Not.Null.And.Not.Empty);
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                AssetDatabase.ImportAsset(generated, ImportAssetOptions.ForceSynchronousImport);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generated);
                Assert.That(shader, Is.Not.Null, generated);
                var material = new Material(shader);
                try
                {
                    for (int pass = 0; pass < material.passCount; pass++) ShaderUtil.CompilePass(material, pass, true);
                    var errors = ShaderUtil.GetShaderMessages(shader)
                        .Where(message => message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        .Select(message => message.message + " (" + message.file + ":" + message.line + ")").ToArray();
                    Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, string.Join(" | ", errors));
                }
                finally { Object.DestroyImmediate(material); }
            }
            finally { ShaderUtil.allowAsyncCompilation = previousAsync; }
        }

        /// <summary>URP の SubTarget が 1 つも無い Graph（HDRP・Built-in・VFX だけの Target）は、Radial にできません。</summary>
        [Test]
        public void GraphWithoutUrpSubTarget_IsRejected()
        {
            const string hdrp = "{\"m_Type\": \"UnityEditor.Rendering.HighDefinition.ShaderGraph.HDLitSubTarget\"}";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(hdrp, out string reason), Is.False);
            StringAssert.Contains("no URP SubTarget", reason);
        }

        /// <summary>Lit と Unlit の組み合わせは通り、Lit と未確認の組み合わせは、未確認の側の名前で拒否されます。</summary>
        [Test]
        public void MixedSubTargets_AreJudgedPerSubTarget()
        {
            const string lit = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget\"";
            const string unlit = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget\"";
            const string canvas = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalCanvasSubTarget\"";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets("{" + lit + "}{" + unlit + "}", out string reason), Is.True, reason);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets("{" + lit + "}{" + canvas + "}", out reason), Is.False);
            StringAssert.Contains("UniversalCanvasSubTarget", reason);
            StringAssert.DoesNotContain("UniversalLitSubTarget", reason);
        }

        /// <summary>一般の注入が扱う SubTarget の一覧が、文書（Lit・Unlit・Six-Way・Terrain Lit）と一致していることを固定します。</summary>
        [Test]
        public void SupportedGeneralSubTargets_AreConfirmedLightingRoutes()
        {
            Assert.That(OmniShaderGraphInjector.SupportedGeneralSubTargets, Is.EquivalentTo(new[]
            {
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget",
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget",
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalSixWaySubTarget",
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTerrainLitSubTarget",
            }));
        }
    }
}
