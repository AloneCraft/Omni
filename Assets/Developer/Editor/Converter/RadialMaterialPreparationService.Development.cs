using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 対数用の Material の写しまで用意する、開発用の入口です。配布物には入りません（このフォルダーの asmref で、
    /// 開発リポジトリだけに入ります）。
    /// </summary>
    public static partial class RadialMaterialPreparationService
    {
        /// <summary>
        /// 元Materialに対応するRadial Materialを、Shader生成後に確保します。
        /// </summary>
        /// <param name="source">SceneまたはManagerが保持する永続元Materialです。</param>
        /// <param name="regenerateShader">既存Shaderも現在のパッチャで更新する場合はtrueです。</param>
        /// <param name="generated">確保済みRadial Materialです。元からRadialの場合はsource自身です。</param>
        /// <param name="changed">生成物の作成、移行、または再生成を行った場合はtrueです。</param>
        /// <param name="reason">失敗時の一次原因です。</param>
        /// <returns>Radial契約を満たすMaterialを確保できた場合はtrueです。</returns>
        public static bool TryEnsure(
            Material source,
            bool regenerateShader,
            out Material generated,
            out bool changed,
            out string reason)
        {
            generated = null;
            changed = false;
            reason = string.Empty;
            if (source == null || source.shader == null)
            {
                reason = "Source Material or Shader is missing.";
                return false;
            }

            bool sourceIsRadialDecal = IsGeneratedRadialDecal(source.shader, out reason);
            if (!string.IsNullOrEmpty(reason))
            {
                return false;
            }

            if (OmniShaderCatalogResolver.TryResolveSource(
                    source.shader,out _,out _))
            {
                generated = source;
                return true;
            }

            if (OmniShaderCatalogResolver.TryResolveConflictingOmniName(
                    source.shader,out _,out Shader expectedOmniShader))
            {
                reason = "Material references a non-canonical Shader with a shipped Omni name: " +
                    AssetDatabase.GetAssetPath(source.shader) + " (expected " +
                    AssetDatabase.GetAssetPath(expectedOmniShader) + ").";
                return false;
            }

            if (RadialMaterialContract.DeclaresRadialTransform(source) ||
                sourceIsRadialDecal)
            {
                generated = source;
                return true;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (!EditorUtility.IsPersistent(source) ||
                string.IsNullOrEmpty(sourcePath) ||
                string.IsNullOrEmpty(shaderPath))
            {
                reason = $"Radial generation requires persistent source assets: {source.name}";
                return false;
            }

            string destination =
                RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            if (string.IsNullOrEmpty(destination))
            {
                reason = $"Radial Material output path is unavailable: {sourcePath}";
                return false;
            }

            Material existingDestination =
                AssetDatabase.LoadAssetAtPath<Material>(destination);
            bool destinationExisted = existingDestination != null;
            if (!TryResolveRadialShaderInternal(
                    source.shader,true,regenerateShader,out Shader radialShader,
                    out bool shaderChanged,out _,out reason))
            {
                return false;
            }
            changed|=shaderChanged;

            bool destinationShaderChanged =
                existingDestination != null && existingDestination.shader != radialShader;
            generated = RadialMaterialConverter.ConvertMaterial(source, radialShader);
            bool generatedIsRadialDecal = IsGeneratedRadialDecal(
                generated != null ? generated.shader : null, out reason);
            if (generated == null || generated.shader == null ||
                generated.shader != radialShader ||
                !generated.shader.isSupported ||
                !string.IsNullOrEmpty(reason) ||
                (!RadialMaterialContract.DeclaresRadialTransform(generated) &&
                 !generatedIsRadialDecal))
            {
                if (string.IsNullOrEmpty(reason))
                    reason = $"Generated Radial Material is invalid: {destination}";
                generated = null;
                return false;
            }

            changed |= !destinationExisted || destinationShaderChanged;
            return true;
        }
    }
}
