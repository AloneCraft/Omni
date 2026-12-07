using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 検証の比較Sceneと、その元（URP）のMaterialを登録します（<see cref="OmniComparisonAssets"/>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 比較Sceneは全ての列で元のMaterialを保存し、Radialの列は<see cref="RadialComparisonScope"/>が撮影・Play・Player Build
    /// の間だけRadial版へ差し替えます。Radialの列は<see cref="RadialComparisonColumn"/>の印か、Radial版の候補として
    /// ここに列挙したMaterial（Lightingの検証の<c>Omni*.mat</c>。保存するのは元のURP Lit）で示します。
    /// </para>
    /// <para>
    /// 全体の標準／対数の切替は、比較Sceneがロード済みなら止め、Project範囲では比較用のMaterialを対象外にします。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    public static class RadialComparisonAssets
    {
        private static readonly string ModuleMaterialRoot = OmniProductPaths.Combine("Verification/Fixtures/Shaders/Materials/");
        private static readonly string ModuleUnsupportedMaterialRoot = ModuleMaterialRoot + "Unsupported/";
        private static readonly string LightingMaterialRoot = OmniProductPaths.Combine("Verification/Generated/Lighting/Materials/");
        private static readonly string TerrainMaterialRoot = OmniProductPaths.Combine("Verification/Generated/RenderingCoverage/Terrain/");

        private static readonly HashSet<string> s_CandidatePaths = new HashSet<string>(StringComparer.Ordinal)
        {
            LightingMaterialRoot + "OmniBlue.mat",
            LightingMaterialRoot + "OmniDiffuse.mat",
            LightingMaterialRoot + "OmniEmissiveGreen.mat",
            LightingMaterialRoot + "OmniEmissiveRed.mat",
            LightingMaterialRoot + "OmniMetal.mat",
            LightingMaterialRoot + "OmniNeutral.mat",
            LightingMaterialRoot + "OmniRed.mat",
            LightingMaterialRoot + "OmniRough.mat",
            LightingMaterialRoot + "OmniVeryRough.mat",
            DistanceComparisonSceneBuilder.Materials + "/BlueSurface.mat",
            DistanceComparisonSceneBuilder.Materials + "/OrangeSurface.mat",
        };

        static RadialComparisonAssets()
        {
            OmniComparisonAssets.Register(IsComparisonMaterial, IsComparisonScene);
        }

        /// <summary>Radial版の候補として登録したMaterial（元のURPのMaterial）のパスです。</summary>
        public static IReadOnlyCollection<string> CandidatePaths => s_CandidatePaths;

        /// <summary>Radialの列で使うRadial版の候補として登録したMaterialならtrueです。</summary>
        public static bool IsCandidateMaterial(Material material)
        {
            return material != null && s_CandidatePaths.Contains(AssetDatabase.GetAssetPath(material));
        }

        /// <summary>
        /// Radial版の候補のRadial版を返します。<see cref="RadialMaterialPreparationService.TryEnsure"/>が
        /// <c>Assets/Radial</c>に作る追跡しない生成物です。用意できなければ例外を投げます。
        /// </summary>
        public static Material LoadRadialCandidate(string candidatePath)
        {
            if (!s_CandidatePaths.Contains(candidatePath))
            {
                throw new ArgumentException("Not a registered Radial candidate material: " + candidatePath);
            }

            Material source = AssetDatabase.LoadAssetAtPath<Material>(candidatePath);
            if (source == null)
            {
                throw new InvalidOperationException("Radial candidate material is missing: " + candidatePath);
            }

            if (!RadialMaterialPreparationService.TryEnsure(
                    source, false, out Material radial, out _, out string reason) ||
                radial == null || !RadialMaterialContract.DeclaresRadialTransform(radial))
            {
                throw new InvalidOperationException(
                    "Could not prepare the Radial version of a comparison candidate: " + candidatePath + ". " + reason);
            }

            return radial;
        }

        private static bool IsComparisonMaterial(Material material)
        {
            string path = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            return (path.StartsWith(ModuleMaterialRoot, StringComparison.Ordinal) &&
                    !path.StartsWith(ModuleUnsupportedMaterialRoot, StringComparison.Ordinal)) ||
                path.StartsWith(LightingMaterialRoot, StringComparison.Ordinal) ||
                path.StartsWith(TerrainMaterialRoot, StringComparison.Ordinal) ||
                path.StartsWith(DistanceComparisonSceneBuilder.Materials + "/", StringComparison.Ordinal);
        }

        /// <summary>比較の列の印、Lightingの検証のController、またはRadial版の候補のMaterialを持つSceneならtrueです。</summary>
        public static bool IsComparisonScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            var materials = new List<Material>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<RadialComparisonColumn>(true) != null ||
                    root.GetComponentInChildren<LightingVerificationController>(true) != null)
                {
                    return true;
                }

                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.GetSharedMaterials(materials);
                    for (int index = 0; index < materials.Count; index++)
                    {
                        if (IsCandidateMaterial(materials[index]))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
