using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 元MaterialからRadial ShaderとRadial Materialを確保する共通Editorサービスです。
    /// Manager UIとScene BRGの双方が同じ生成順序を利用し、検証だけの呼び出しとは分離します。
    /// </summary>
    public static class RadialMaterialPreparationService
    {
        private const string RadialContractProperty =
            "_RadialGlobal_UseRadialTransform";
        private const string RadialDecalContractMarker =
            "RadialPreserveDecalAlpha (Custom Function)";

        private static Func<string, string> s_ShaderGenerator;

        /// <summary>
        /// 上位のShaderパッチャを登録します。ConverterからManager assemblyを参照しないための
        /// 依存性逆転境界で、Unity domain reloadごとにManagerが登録します。
        /// </summary>
        /// <param name="generator">元ShaderのAsset pathを受け、生成先pathを返す関数です。</param>
        public static void RegisterShaderGenerator(Func<string, string> generator)
        {
            s_ShaderGenerator = generator;
        }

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

            if (source.HasProperty(RadialContractProperty) ||
                IsGeneratedRadialDecal(source))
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
            if (!OmniGuidManifest.TryPrepareGeneratedPathForSource(
                    destination,
                    source,
                    out bool migrated,
                    out reason))
            {
                return false;
            }
            changed |= migrated;

            if (!TryResolveRadialShaderInternal(
                    source.shader,true,regenerateShader,out Shader radialShader,
                    out bool shaderChanged,out reason))
            {
                return false;
            }
            changed|=shaderChanged;

            bool destinationShaderChanged =
                existingDestination != null && existingDestination.shader != radialShader;
            generated = RadialMaterialConverter.ConvertMaterial(source, radialShader);
            if (generated == null || generated.shader == null ||
                generated.shader != radialShader ||
                !generated.shader.isSupported ||
                (!generated.HasProperty(RadialContractProperty) &&
                 !IsGeneratedRadialDecal(generated)))
            {
                reason = $"Generated Radial Material is invalid: {destination}";
                generated = null;
                return false;
            }

            changed |= !destinationExisted || destinationShaderChanged;
            return true;
        }

        /// <summary>
        /// 標準URPは同梱カタログ、ユーザーShaderは明示的な生成器から置換先を解決します。
        /// 標準URPの欠落を利用者環境の一括生成で補わない境界です。
        /// </summary>
        public static bool TryResolveRadialShader(
            Shader source,bool allowUserGeneration,out Shader radialShader,
            out bool changed,out string reason)
        {
            return TryResolveRadialShaderInternal(
                source,allowUserGeneration,false,out radialShader,out changed,out reason);
        }

        private static bool TryResolveRadialShaderInternal(
            Shader source,bool allowUserGeneration,bool regenerateUserShader,
            out Shader radialShader,out bool changed,out string reason)
        {
            radialShader=null;
            changed=false;
            reason=string.Empty;
            if(source==null)
            {
                reason="Source Shader is missing.";
                return false;
            }

            if(OmniShaderCatalogResolver.TryResolve(source,out radialShader,out _))
            {
                return true;
            }

            string shaderPath=AssetDatabase.GetAssetPath(source);
            if(shaderPath.StartsWith(
                    "Packages/com.unity.render-pipelines.universal/",
                    StringComparison.OrdinalIgnoreCase))
            {
                reason="The installed URP Shader is not present in the shipped Omni catalog: "+
                    shaderPath;
                return false;
            }

            string radialShaderPath=RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            radialShader=LoadShader(radialShaderPath);
            if(regenerateUserShader||radialShader==null)
            {
                if(!allowUserGeneration)
                {
                    reason="User Shader requires explicit generation before Material apply: "+
                        shaderPath;
                    return false;
                }
                if(s_ShaderGenerator==null)
                {
                    reason="User Shader generator is not registered: "+shaderPath;
                    return false;
                }

                string generatedShaderPath=s_ShaderGenerator(shaderPath);
                if(string.IsNullOrEmpty(generatedShaderPath))
                {
                    reason="Radial Shader generation failed: "+shaderPath;
                    return false;
                }

                AssetDatabase.ImportAsset(
                    generatedShaderPath,
                    ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                radialShader=LoadShader(generatedShaderPath);
                changed=true;
            }

            if(radialShader==null)
            {
                reason="Generated Radial Shader is unavailable: "+radialShaderPath;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Decal Projectorは通常Meshのper-object頂点warpを使わず、scene depthを
        /// camera packetで逆変換する。そのため通常のMaterial property契約ではなく、
        /// 生成先ShaderGraphに専用Custom Functionが注入済みであることを契約とする。
        /// 元ShaderGraphを誤って合格させないようGenerated配下だけを対象にする。
        /// </summary>
        private static bool IsGeneratedRadialDecal(Material material)
        {
            if (material == null || material.shader == null)
            {
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(material.shader);
            if (!RadialSourceResolver.IsGeneratedPath(shaderPath) ||
                !shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(shaderPath);
                return File.Exists(fullPath) &&
                    File.ReadAllText(fullPath).IndexOf(
                        RadialDecalContractMarker,
                        StringComparison.Ordinal) >= 0;
            }
            catch (Exception exception) when (
                exception is ArgumentException ||
                exception is IOException ||
                exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static Shader LoadShader(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader != null)
            {
                return shader;
            }

            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Shader subAsset)
                {
                    return subAsset;
                }
            }

            return null;
        }
    }
}
