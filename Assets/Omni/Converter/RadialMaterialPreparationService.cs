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
        private static Func<string, string> s_ShaderGenerator;
        // 現在の変換規則で作り直した標準URP Shaderの元の資産パス。Editorのセッション（ドメイン）ごとに1回だけ行います。
        private static readonly System.Collections.Generic.HashSet<string> s_RefreshedStandardSources =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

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

        /// <summary>
        /// 標準URPのShader（手書き、Terrainの閉包、Decal Graph）は、利用者の環境に生成した対数版（OmniShaderCatalogResolver）から、
        /// それ以外（Shader Graph、ユーザーShader）は明示的な生成器から、置換先を解決します。生成は<paramref name="allowUserGeneration"/>が
        /// trueのとき（対数への切替の準備の段）だけ行います。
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

            // 標準URP Shaderの生成物は、利用者の環境で作った追跡しないファイルなので、Omniの更新（変換規則の変更）の後に
            // 古いまま残ります。対数への切替の準備の段では、現在の変換規則で作り直します（内容が同じなら書き込みません）。
            if(allowUserGeneration&&s_ShaderGenerator!=null&&
               OmniShaderCatalogResolver.TryGetRegisteredSourcePath(source,out string registeredSourcePath)&&
               s_RefreshedStandardSources.Add(registeredSourcePath))
            {
                s_ShaderGenerator(registeredSourcePath);
            }

            if(OmniShaderCatalogResolver.TryResolve(source,out radialShader,out _))
            {
                IsGeneratedRadialDecal(radialShader, out reason);
                if (!string.IsNullOrEmpty(reason))
                {
                    radialShader = null;
                    return false;
                }
                return true;
            }

            // 変換できないShaderに利用者が代わりのURP Shaderを登録していれば、そこからRadial版を作ります。
            // 元のShaderは検証を通さないまま残り、Materialを戻すときは元のShaderへ戻ります。
            Shader conversionSource=source;
            if(OmniRadialShaderSubstitutes.TryGetSubstitute(source,out Shader substitute,out string substituteReason))
            {
                conversionSource=substitute;
            }
            else if(!string.IsNullOrEmpty(substituteReason))
            {
                reason=substituteReason;
                return false;
            }

            string shaderPath=AssetDatabase.GetAssetPath(conversionSource);
            // 同梱カタログに無いShaderは、出どころ（プロジェクト・URP・ほかのパッケージ）によらず、
            // 対数への切替の準備の段（allowUserGeneration）でだけ利用者の環境に生成します。URPの手書きShaderは
            // 同梱カタログの製造と同じ変換規則で、HLSLのルートだけが利用者の環境になります（TerrainLitは4本の閉包）。

            string radialShaderPath=RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            radialShader=LoadShader(radialShaderPath);
            // 旧い注入規約で生成されたDecal Graph（Radialのper-object propertyを宣言しない等）は
            // そのまま使わず、現行の注入器で作り直す。
            bool outdatedDecal=radialShader!=null&&
                (IsOutdatedGeneratedDecalGraph(radialShader)||IsOutdatedGeneratedFullscreenGraph(radialShader));
            if(regenerateUserShader||radialShader==null||outdatedDecal)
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

                // ShaderGraph の通常生成器は、変更があった場合だけ同期 Import まで完了する。
                // ここで同じ Graph を ForceUpdate すると、内容不変でも BRG 描画中の
                // GPU 側 Shader 状態を破棄し得る。手書き Shader の既存契約は維持する。
                if (!generatedShaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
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

            IsGeneratedRadialDecal(radialShader, out reason);
            if (!string.IsNullOrEmpty(reason))
            {
                radialShader = null;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Decal Projectorは通常Meshのper-object頂点warpを使わず、scene depthを
        /// camera packetで逆変換する。そのため通常のMaterial property契約ではなく、
        /// 生成先ShaderGraphの有効なAlphaへ専用Custom Functionが接続済みであることを契約とする。
        /// 元ShaderGraphを誤って合格させないよう、Generated配下と同梱カタログのGraphだけを対象にする。
        /// </summary>
        private static bool IsGeneratedRadialDecal(Shader shader, out string reason)
        {
            reason = string.Empty;
            if (shader == null)
            {
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if ((!RadialSourceResolver.IsGeneratedPath(shaderPath) &&
                 !OmniShaderCatalogResolver.IsBundledOmniShader(shader)) ||
                !shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(shaderPath);
                if (!File.Exists(fullPath)) return false;
                string text = File.ReadAllText(fullPath);
                if (text.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) < 0 &&
                    text.IndexOf("RadialPreserveDecalAlpha", StringComparison.Ordinal) < 0)
                    return false;
                if (OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out reason) &&
                    RadialMaterialConverter.TryValidateImportedShaderGraph(shaderPath, true, out reason))
                    return true;
                reason = $"Generated Radial Decal is invalid: {shaderPath}. {reason}";
                return false;
            }
            catch (Exception exception) when (
                exception is ArgumentException ||
                exception is IOException ||
                exception is UnauthorizedAccessException)
            {
                reason = $"Cannot validate generated ShaderGraph: {shaderPath}. {exception.Message}";
                return false;
            }
        }

        /// <summary>
        /// 深度復元の注入（Radialのproperty宣言と恒等Alphaノード）が入る前に生成されたFullscreen Graphは、
        /// そのまま使わず現行の注入器で作り直します（霧などが写像後の深度を物理と取り違える）。
        /// </summary>
        private static bool IsOutdatedGeneratedFullscreenGraph(Shader shader)
        {
            string shaderPath=AssetDatabase.GetAssetPath(shader);
            if(!RadialSourceResolver.IsGeneratedPath(shaderPath)||
                !shaderPath.EndsWith(".shadergraph",StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                string fullPath=Path.GetFullPath(shaderPath);
                if(!File.Exists(fullPath))
                {
                    return false;
                }
                string text=File.ReadAllText(fullPath);
                return text.IndexOf("UniversalFullscreenSubTarget",StringComparison.Ordinal)>=0&&
                    text.IndexOf("RadialPreserveFullscreenColor",StringComparison.Ordinal)<0;
            }
            catch(Exception exception) when(
                exception is ArgumentException||
                exception is IOException||
                exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsOutdatedGeneratedDecalGraph(Shader shader)
        {
            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if (!RadialSourceResolver.IsGeneratedPath(shaderPath) ||
                !shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(shaderPath);
                if (!File.Exists(fullPath)) return false;
                string text = File.ReadAllText(fullPath);
                return text.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) >= 0 &&
                    !OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out _);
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
