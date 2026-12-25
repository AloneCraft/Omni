using System.Collections.Generic;
using System.Text;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni マテリアルの生成を管理します。<see cref="RadialMaterialConverter"/> のラッパーです。
    /// </summary>
    [InitializeOnLoad]
    public static class OmniMaterialGenerator
    {
        static OmniMaterialGenerator()
        {
            RadialMaterialPreparationService.RegisterShaderGenerator(
                OmniShaderGenerator.Generate);
            RadialMaterialPreparationService.RegisterShaderPatchExclusion(
                OmniMaterialScanner.IsShaderPatchExcluded);
            RadialMaterialPreparationService.RegisterShaderStaleness(
                path => OmniShaderGenerator.IsGeneratedShaderStale(path, out _));
            Omni.Editor.Build.OmniSsaoResourceAdapter.RegisterGenerator(OmniShaderGenerator.GenerateSsao);
            Omni.Editor.Build.OmniScreenSpaceShadowsAdapter.RegisterGenerator(
                OmniShaderGenerator.GenerateScreenSpaceShadows);
        }

        /// <summary>
        /// 指定された元マテリアルから Omni 版を生成します。
        /// </summary>
        /// <returns>生成されたマテリアル。失敗またはスキップ時は null。</returns>
        public static Material Generate(Material source)
        {
            return GenerateInternal(source);
        }

        /// <summary>
        /// Material と Shader の双方を含む診断を作り、BRP 専用入力を生成前に拒否します。
        /// </summary>
        internal static bool TryValidateSource(Material source, out string error)
        {
            string materialPath = source != null
                ? AssetDatabase.GetAssetPath(source)
                : string.Empty;
            string shaderPath = source != null && source.shader != null
                ? AssetDatabase.GetAssetPath(source.shader)
                : string.Empty;
            string shaderError = null;
            if (source == null || source.shader == null ||
                !OmniShaderPipelineValidator.TryValidatePath(shaderPath, out shaderError))
            {
                error = OmniL10n.Tr(
                    "[OmniMaterialGen] Material conversion rejected. Material={0}, MaterialPath={1}, Shader={2}, ShaderPath={3}\n{4}",
                    source != null ? source.name : "(null)",
                    string.IsNullOrEmpty(materialPath) ? "(none)" : materialPath,
                    source != null && source.shader != null ? source.shader.name : "(null)",
                    string.IsNullOrEmpty(shaderPath) ? "(built-in or unavailable)" : shaderPath,
                    shaderError ?? "Shader is missing.");
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// 一括変換の全 Material を事前検証します。false の場合は1件も生成してはいけません。
        /// </summary>
        internal static bool TryValidateAll(
            IReadOnlyList<Material> materials,
            out string report)
        {
            var errors = new List<string>();
            var seen = new HashSet<Material>();
            if (materials != null)
            {
                for (int i = 0; i < materials.Count; i++)
                {
                    Material material = materials[i];
                    if (material == null || !seen.Add(material)) continue;
                    if (!TryValidateSource(material, out string error)) errors.Add(error);
                }
            }

            if (errors.Count == 0)
            {
                report = null;
                return true;
            }

            var builder = new StringBuilder();
            builder.AppendLine(OmniL10n.Tr(
                "[Omni] Material conversion aborted before writing assets because unsupported Shader inputs were found:"));
            for (int i = 0; i < errors.Count; i++)
                builder.AppendLine(errors[i]);
            report = builder.ToString().TrimEnd();
            return false;
        }

        /// <summary>
        /// 既に Omni 版が存在するかどうかを返します。
        /// </summary>
        public static bool Exists(Material source)
        {
            if (source == null) return false;
            string srcPath = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(srcPath)) return false;

            // source が既に生成済みパス（Assets/Radial/**）を指している場合、
            // source 自身が Omni 版です。ここで GetOmniOutputPath をさらに掛けると
            // パスが二重化し、常に存在しないアセットを探すことになります
            // （OmniSceneScanner.CollectSummary で実際に踏んだのと同じバグ）。
            if (RadialSourceResolver.IsGeneratedPath(srcPath))
            {
                return true;
            }

            // サブアセット（埋め込みマテリアル等）にも対応した Material 版オーバーロードを
            // 使う（パス版はコンテナの出力先を返すため、埋め込みマテリアルでは常に
            // 見つからない）。
            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            return !string.IsNullOrEmpty(omniPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null;
        }

        /// <summary>
        /// 既存の Omni 版を削除して再生成します。
        /// </summary>
        public static Material Regenerate(Material source)
        {
            return GenerateInternal(source);
        }

        private static Material GenerateInternal(Material source)
        {
            if (source == null)
            {
                return null;
            }

            if (!TryValidateSource(source, out string validationError))
            {
                Debug.LogError(validationError);
                return null;
            }

            using System.IDisposable preparation =
                RadialMaterialPreparationState.Begin();
            if (!RadialMaterialPreparationService.TryEnsure(
                    source,
                    regenerateShader: true,
                    out Material generated,
                    out _,
                    out string reason))
            {
                Debug.LogError("[OmniMaterialGen] " + reason);
                return null;
            }

            RadialMaterialConverter.SaveGuidManifest();
            // GUIDを維持した生成・上書きでも互換分類は変わり得るため、次の描画で再評価します。
            RadialGlobalRenderSystem.MarkDirty();
            return generated;
        }
    }
}
