using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP に同梱された全てのシェーダーが、Radial の扱いのどれかに分類されていることを固定します
    /// （URP を更新してシェーダーが増えたら、ここで失敗して分類を求めます）。
    /// <list type="bullet">
    /// <item>カタログ: 対数版を利用者の環境で生成する標準URPの一覧（`OmniStandardUrpSources`）。</item>
    /// <item>一般の Shader Graph: 一般の注入器で利用者の環境に生成する（Lit／Unlit の SubTarget）。</item>
    /// <item>専用の Graph の経路: Fullscreen（物理の深度の復元だけ）。Decal はカタログ。</item>
    /// <item>対象外: 2D（RENDER-2D-001 のユーザー判断、`OmniRadialExemptShaders`）。</item>
    /// <item>変換しない: Material の表面ではない内部用・全画面用・デバッグ用。</item>
    /// <item>Runtime が未対応: Terrain の detail・草（Terrain の描画経路へ写像を渡す仕組みが無く、Radial のカメラでは非表示）。</item>
    /// </list>
    /// </summary>
    public sealed class UrpShaderCoverageTests
    {
        private const string Urp = "Packages/com.unity.render-pipelines.universal";
        private const string UrpShaders = Urp + "/Shaders";
        private const string UrpMaterials = Urp + "/Runtime/Materials";

        /// <summary>Material の表面ではないので変換しない（内部用・全画面用・デバッグ用・2D の内部 pass）。</summary>
        internal static readonly string[] NotSurfaceShaders =
        {
            UrpShaders + "/2D/Light2D.shader",
            UrpShaders + "/2D/RenderAs2D-Flattening.shader",
            UrpShaders + "/2D/RenderingLayerMask.shader",
            UrpShaders + "/2D/Shadow2D.shader", // URP 17.7
            UrpShaders + "/2D/Shadow2D-Projected.shader",
            UrpShaders + "/2D/Shadow2D-Shadow-Geometry.shader",
            UrpShaders + "/2D/Shadow2D-Shadow-Sprite.shader",
            UrpShaders + "/2D/Shadow2D-Unshadow-Geometry.shader",
            UrpShaders + "/2D/Shadow2D-Unshadow-Sprite.shader",
            UrpShaders + "/BRGPicking.shader",
            UrpShaders + "/CameraMotionVectors.shader",
            UrpShaders + "/ObjectMotionVectorFallback.shader",
            UrpShaders + "/Debug/BatchingTypeDebug.shader", // URP 17.7
            UrpShaders + "/Debug/DebugReplacement.shader",
            UrpShaders + "/Debug/HDRDebugView.shader",
            Urp + "/Runtime/Decal/DBuffer/DBufferClear.shader",
            Urp + "/Runtime/MipGen/Shaders/ColorPyramidPS.shader",
            Urp + "/Runtime/RendererFeatures/Fog/Shaders/ApplyVolumetricFog.shader",
            Urp + "/Runtime/RendererFeatures/Fog/Shaders/ScreenSpaceMultipleScattering.shader",
            Urp + "/Runtime/RendererFeatures/OnTileUberPost.shader",
            Urp + "/Runtime/RendererFeatures/SurfaceCacheGIRendererFeature/FallbackMaterial.shader",
        };

        /// <summary>Terrain が内部で使う detail・草のシェーダー（Runtime の描画経路が未対応。Radial のカメラでは非表示にして警告する）。</summary>
        internal static readonly string[] RuntimeUnsupportedShaders =
        {
            UrpShaders + "/Terrain/TerrainDetailLit.shader",
            UrpShaders + "/Terrain/WavingGrass.shader",
            UrpShaders + "/Terrain/WavingGrassBillboard.shader",
        };

        /// <summary>
        /// 材質に割り当てる URP のシェーダーのうち、まだ一式（<c>VersionedUrp~</c>）に入っていない物です。
        /// 同梱の一覧（<c>OmniStandardUrpSources</c>）へ足した物も、一式を作り直すまではここに残します。
        /// </summary>
        internal static readonly string[] NotBundledYet =
        {
            UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph",
            UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph",
            UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph",
            UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph",
            UrpShaders + "/Terrain/TerrainDetailLit.shader",
            UrpShaders + "/Terrain/WavingGrass.shader",
            UrpShaders + "/Terrain/WavingGrassBillboard.shader",
        };

        /// <summary>
        /// 一式の中身は、材質に割り当てる URP のシェーダーの全部と、Renderer Feature が使う SSAO・画面の影です。
        /// 足りない物は <see cref="NotBundledYet"/> に名前で書いた物だけで、書いたまま同梱した物も失敗にします。
        /// </summary>
        [Test]
        public void Bundle_ContainsEverySurfaceShader()
        {
            string[] expected = UrpShaderFiles()
                .Where(path => Array.IndexOf(new[] { "カタログ", "一般の Shader Graph", "Runtime 未対応" }, Classify(path)) >= 0)
                .Concat(OmniStandardUrpSources.ModuleSources)
                .Concat(OmniStandardUrpSources.StandardGraphs)
                .Append(OmniStandardUrpSources.DecalGraph)
                .Append(OmniStandardUrpSources.Ssao)
                .Append(OmniShaderGenerator.ScreenSpaceShadowsShaderSourcePath)
                .Distinct()
                .ToArray();
            string root = Path.Combine(OmniProductPaths.AbsoluteRoot, "VersionedUrp~", "Shaders", "URP");
            string[] profiles = Directory.GetDirectories(root);
            Assert.That(profiles, Is.Not.Empty, root);
            foreach (string profile in profiles)
            {
                string payload = Path.Combine(profile, "Urp");
                string[] bundled = ShaderFiles(payload)
                    .Select(file => Urp + file.Substring(payload.Length).Replace('\\', '/'))
                    .ToArray();
                Assert.That(bundled, Is.EquivalentTo(expected.Except(NotBundledYet)), Path.GetFileName(profile));
            }
        }

        [Test]
        public void EveryUrpShader_IsClassified()
        {
            string[] files = UrpShaderFiles();
            Assert.That(files, Is.Not.Empty);

            var unclassified = new List<string>();
            var classification = new List<string>();
            foreach (string path in files)
            {
                string category = Classify(path);
                if (category == null) unclassified.Add(path);
                else classification.Add(category + ": " + path);
            }
            TestContext.WriteLine(string.Join("\n", classification));
            Assert.That(unclassified, Is.Empty,
                "Radial の扱いが決まっていない URP のシェーダーがあります（カタログ・一般の Graph・対象外・変換しない・Runtime 未対応のどれかへ分類してください）。");
        }

        /// <summary>URP 同梱の Shader Graph のうち Material に割り当てるもの（Lit／Unlit の SubTarget）は、一般の注入器の経路に乗ります。</summary>
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractive.shadergraph")]
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractiveMasked.shadergraph")]
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractiveTransparent.shadergraph")]
        [TestCase(UrpShaders + "/Nature/SpeedTree8_PBRLit.shadergraph")]
        [TestCase(UrpShaders + "/Nature/SpeedTree9_URP.shadergraph")]
        [TestCase(UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph")]
        [TestCase(UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph")]
        [TestCase(UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph")]
        [TestCase(UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph")]
        public void UrpShaderGraph_UsesGeneralInjector(string path)
        {
            string text = ReadCurrentFormat(path);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(text, out string reason), Is.True, reason);
        }

        /// <summary>旧形式（Master Node）の Graph は、Shader Graph の取り込みと同じ方法で今の形式（URP の Lit の SubTarget）へ上がります。</summary>
        [Test]
        public void LegacyGraph_UpgradesToCurrentFormat()
        {
            const string path = UrpShaders + "/AutodeskInteractive/AutodeskInteractive.shadergraph";
            string text = File.ReadAllText(Resolve(path));
            Assert.That(OmniShaderGraphLegacyUpgrader.IsLegacyFormat(text), Is.True, "前提: AutodeskInteractive は旧形式");
            Assert.That(OmniShaderGraphLegacyUpgrader.TryUpgrade(text, AssetDatabase.AssetPathToGUID(path), out string upgraded, out string reason),
                Is.True, reason);
            Assert.That(OmniShaderGraphLegacyUpgrader.IsLegacyFormat(upgraded), Is.False);
            StringAssert.Contains("UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget", upgraded);
        }

        /// <summary>
        /// URP 同梱の Shader Graph は、一般の注入器で利用者の環境に Radial 版を生成して切り替えられます
        /// （以前はカタログ専用の扱いで、必ず失敗していた）。生成物は追跡しない `Assets/Radial/Packages/` の下です。
        /// </summary>
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractive.shadergraph")]
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractiveMasked.shadergraph")]
        [TestCase(UrpShaders + "/AutodeskInteractive/AutodeskInteractiveTransparent.shadergraph")]
        [TestCase(UrpShaders + "/Nature/SpeedTree8_PBRLit.shadergraph")]
        [TestCase(UrpShaders + "/Nature/SpeedTree9_URP.shadergraph")]
        [TestCase(UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph")]
        [TestCase(UrpMaterials + "/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph")]
        [TestCase(UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph")]
        [TestCase(UrpMaterials + "/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph")]
        public void UrpShaderGraph_ResolvesGeneratedRadialShader(string path)
        {
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(source, Is.Not.Null, path);
            Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(source, true, out Shader radial, out _, out string reason),
                Is.True, reason);
            Assert.That(radial, Is.Not.Null);
            string radialPath = AssetDatabase.GetAssetPath(radial);
            StringAssert.StartsWith("Assets/Radial/Packages/com.unity.render-pipelines.universal/", radialPath);
            Assert.That(radial.FindPropertyIndex("_RadialGlobal_EyeRelative"), Is.GreaterThanOrEqualTo(0),
                "生成した Graph が Radial の per-object の値を宣言していない: " + radialPath);
        }

        [Test]
        public void GeneralSubTargets_RejectUnverifiedSubTargets()
        {
            const string lit = "{\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget\"}";
            const string canvas = "{\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalCanvasSubTarget\"}";
            const string sprite = "{\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalSpriteLitSubTarget\"}";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(lit, out string reason), Is.True, reason);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(canvas, out reason), Is.False);
            StringAssert.Contains("UniversalCanvasSubTarget", reason);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(sprite, out reason), Is.False);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets("{}", out reason), Is.False, "URP の SubTarget が無い Graph は扱えない");
        }

        private static string Classify(string path)
        {
            if (OmniRadialExemptShaders.IsExemptPath(path)) return "対象外（2D）";
            if (Array.IndexOf(NotSurfaceShaders, path) >= 0) return "変換しない";
            if (Array.IndexOf(RuntimeUnsupportedShaders, path) >= 0) return "Runtime 未対応";
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader != null && System.Linq.Enumerable.Contains(OmniShaderCatalogResolver.SourcePaths, path)) return "カタログ";
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                string text = ReadCurrentFormat(path);
                if (text.Contains("UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget")) return "Fullscreen の経路";
                if (OmniShaderGraphInjector.TryValidateGeneralSubTargets(text, out _)) return "一般の Shader Graph";
            }
            return null;
        }

        /// <summary>Graph を読み、旧形式（Master Node）なら注入器と同じく今の形式へ上げて返します。</summary>
        private static string ReadCurrentFormat(string path)
        {
            string text = File.ReadAllText(Resolve(path));
            if (!OmniShaderGraphLegacyUpgrader.IsLegacyFormat(text)) return text;
            Assert.That(OmniShaderGraphLegacyUpgrader.TryUpgrade(text, AssetDatabase.AssetPathToGUID(path), out string upgraded, out string reason),
                Is.True, reason);
            return upgraded;
        }

        /// <summary>"Packages/..." のパスを、パッケージの実体の場所（Library/PackageCache など）へ移します（File の読み書き用）。</summary>
        private static string Resolve(string packagePath)
        {
            UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(packagePath);
            Assert.That(info, Is.Not.Null, packagePath);
            string root = "Packages/" + info.name;
            return Path.Combine(info.resolvedPath, packagePath.Substring(root.Length).TrimStart('/'));
        }

        /// <summary>
        /// URP の実行時のシェーダー（<c>Shaders</c> と <c>Runtime</c>）の資産パスです。Editor の画面用と Graph のひな形は含みません。
        /// Utils・PostProcessing・XR は Material に割り当てない内部の Hidden シェーダーなので除きます。
        /// </summary>
        private static string[] UrpShaderFiles()
        {
            string root = Resolve(Urp);
            return new[] { "Shaders", "Runtime" }
                .SelectMany(folder => ShaderFiles(Path.Combine(root, folder)))
                .Select(file => Urp + file.Substring(root.Length).Replace('\\', '/'))
                .Where(path => !path.Contains("/Utils/") && !path.Contains("/PostProcessing/") && !path.Contains("/XR/"))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        private static IEnumerable<string> ShaderFiles(string folder) =>
            Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories)
                .Where(file => file.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ||
                               file.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase));
    }
}
