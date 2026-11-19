using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    // 開発環境だけの目視デモ（Terminal の Decal Graph を使う DecalOctaveDemo）。配布パッケージには含めない。
    // 自動検証の固定 fixture は Core/Verification/Fixtures/RenderingCoverage/Decal.unity（ルート名 Decal Fixture）で、別の Scene。
    public static partial class DecalVerificationSceneBuilder
    {
        internal const string DemoScenePath = DevelopmentVerificationPaths.RenderingCoverageFixtures + "/DecalOctaveDemo.unity";
        internal const string DemoRootName = "Decal Octave Demo";

        static partial void ResolveDevelopmentRootName(string scenePath, ref string rootName)
        {
            if (scenePath == DemoScenePath) rootName = DemoRootName;
        }

        internal const string TerminalGraphPath = "Assets/Scenes/Terminal/Shaders/Decal_Graph.shadergraph";
        internal const string TerminalCheckerTexturePath = DevelopmentVerificationPaths.Generated + "/Materials/DecalTerminalChecker_Texture.asset";
        internal const string TerminalCheckerMaskTexturePath = DevelopmentVerificationPaths.Generated + "/Materials/DecalTerminalChecker_Mask.asset";
        internal const string TerminalCheckerMaterialPath = DevelopmentVerificationPaths.Generated + "/Materials/DecalTerminalChecker_Source.mat";
        internal static string TerminalCheckerRadialMaterialPath => RadialMaterialConverter.GetOmniOutputPath(TerminalCheckerMaterialPath);
        internal static string TerminalCheckerRadialShaderPath => RadialMaterialConverter.GetOmniOutputPath(TerminalGraphPath);

        static partial void AddDevelopmentScenePaths(List<string> paths)
        {
            paths.Add(DemoScenePath);
        }

        internal const string TestSceneFolderParent = "Assets/Omni/Development/Tests/Temp";
        internal const string TestSceneFolderPrefix = "DecalBuildIsolation-";

        /// <summary>既存の材質を読み取り、通常のScene生成・保存処理を試験所有の2ファイルへ実行します。</summary>
        internal static string BuildTestScenes(string folder)
        {
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string name = Path.GetFileName(folder);
            if (parent != TestSceneFolderParent || !name.StartsWith(TestSceneFolderPrefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name.Substring(TestSceneFolderPrefix.Length), "N", out _) ||
                !AssetDatabase.IsValidFolder(folder))
                throw new ArgumentException("Decal generation is limited to the owned test folder.", nameof(folder));

            var sceneKinds = new[] { ScenePath, DemoScenePath };
            var paths = new[] { folder + "/Decal.unity", folder + "/DecalOctaveDemo.unity" };
            return BuildScenes(paths, sceneKinds, () => (
                new List<Material> { ReadMaterial(CheckerMaterialPath), ReadMaterial(TerminalCheckerMaterialPath) },
                ReadMaterial(SurfaceCheckerMaterialPath), ReadMaterial(MarkerMaterialPath)));

            Material ReadMaterial(string path)
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                    throw new FileNotFoundException("The existing Decal test input is unavailable.", path);
                return material;
            }
        }

        static partial void AddDevelopmentSceneDecals(List<Material> decals)
        {
            decals.Add(CreateTerminalCheckerMaterial());
        }

        /// <summary>Terminal元Graphを変更せず、同じ通常変換経路へ目視用orange/blue checkerを渡します。</summary>
        internal static Material CreateTerminalCheckerMaterial()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Terminal checker generation requires Edit Mode.");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(TerminalGraphPath);
            if (shader == null) throw new InvalidOperationException("The original Terminal Decal Graph is unavailable.");
            RequireTerminalProperty(shader, "_BaseMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(shader, "_MaskMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(shader, "_Color", ShaderPropertyType.Color);
            string originalGraph = File.ReadAllText(TerminalGraphPath);
            string originalGuid = AssetDatabase.AssetPathToGUID(TerminalGraphPath);
            EnsureFolder(DevelopmentVerificationPaths.Generated + "/Materials");
            Material source = CreateSourceMaterial(TerminalCheckerMaterialPath, shader);
            source.SetTexture("_BaseMap", CreateTerminalCheckerTexture(TerminalCheckerTexturePath, false));
            source.SetTextureScale("_BaseMap", Vector2.one);
            source.SetTextureOffset("_BaseMap", Vector2.zero);
            source.SetColor("_Color", Color.white);
            // 元GraphはMAOSも投影するため、R=metal0/G=occlusion1/A=smoothness0を明示します。
            // BaseMapのalpha=1はAlphaとMAOSAlphaの両方へ元Graphどおり接続されます。
            source.SetTexture("_MaskMap", CreateTerminalCheckerTexture(TerminalCheckerMaskTexturePath, true));
            source.SetTextureScale("_MaskMap", Vector2.one);
            source.SetTextureOffset("_MaskMap", Vector2.zero);
            Material radial = PrepareRadialMaterial(source);
            if (AssetDatabase.GetAssetPath(radial.shader) != TerminalCheckerRadialShaderPath ||
                AssetDatabase.GetAssetPath(radial) != TerminalCheckerRadialMaterialPath ||
                File.ReadAllText(TerminalGraphPath) != originalGraph ||
                AssetDatabase.AssetPathToGUID(TerminalGraphPath) != originalGuid)
                throw new InvalidOperationException("Terminal checker conversion changed source identity or selected a different shader route.");
            RequireTerminalProperty(radial.shader, "_BaseMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(radial.shader, "_MaskMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(radial.shader, "_Color", ShaderPropertyType.Color);
            if (radial.GetTexture("_BaseMap") != source.GetTexture("_BaseMap") ||
                radial.GetTexture("_MaskMap") != source.GetTexture("_MaskMap") ||
                radial.GetColor("_Color") != Color.white || radial.FindPass("DBufferProjector") < 0)
                throw new InvalidOperationException("Terminal checker texture/color/Projector pass contract was not preserved.");
            RadialMaterialConverter.SaveGuidManifest();
            // Radial版の写し（TerminalCheckerRadialMaterialPath）は検証用に用意するだけで、Sceneは元のMaterialを保存します。
            return source;
        }

        /// <summary>
        /// Terminal checkerのRadial版の写しを用意して返します。Sceneが参照しないため、これを使う検証が先に呼びます。
        /// </summary>
        internal static Material EnsureTerminalCheckerRadialMaterial()
        {
            CreateTerminalCheckerMaterial();
            return AssetDatabase.LoadAssetAtPath<Material>(TerminalCheckerRadialMaterialPath);
        }

        private static void RequireTerminalProperty(Shader shader, string name, ShaderPropertyType type)
        {
            int index = shader.FindPropertyIndex(name);
            if (index < 0 || shader.GetPropertyType(index) != type)
                throw new InvalidOperationException("Terminal Decal Graph property contract changed: " + name + " must be " + type + ".");
        }

        private static Texture2D CreateTerminalCheckerTexture(string path, bool neutralMask)
        {
            int size = neutralMask ? 1 : 16;
            var generated = new Texture2D(size, size, TextureFormat.RGBA32, false, neutralMask)
            {
                name = Path.GetFileNameWithoutExtension(path), filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 0
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = neutralMask ? new Color32(0, 255, 0, 0) :
                    ((x + y) & 1) == 0 ? new Color32(255, 112, 0, 255) : new Color32(0, 80, 255, 255);
            generated.SetPixels32(pixels);
            generated.Apply(false, false);
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

    }
}
