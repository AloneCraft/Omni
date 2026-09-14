using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager の Shader 変換入力が URP 互換であることを、生成物を書き込む前に検証します。
    /// BRP 専用 Shader を複製だけして「成功」に見せると、Scene 上では未ワープのまま残るため、
    /// 変換入口はこの検証を必ず通して fail-closed にします。
    /// </summary>
    internal static class OmniShaderPipelineValidator
    {
        private const string RenderPipelineTag = "RenderPipeline";

        /// <summary>ファイル入出力なしの一括検証用入力です。</summary>
        internal readonly struct SourceText
        {
            internal readonly string Path;
            internal readonly string Text;

            internal SourceText(string path, string text)
            {
                Path = path;
                Text = text;
            }
        }

        /// <summary>
        /// Shader アセットを検証します。成功時だけ true を返し、失敗時は人間向け診断を返します。
        /// </summary>
        internal static bool TryValidatePath(string shaderPath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(shaderPath))
            {
                error = OmniL10n.Tr(
                    "Built-in Render Pipeline Shader is not supported by Omni conversion: the Shader asset path is empty.");
                return false;
            }

            if (shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                Shader graphShader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                string pipeline = GetShaderPipelineTag(graphShader);
                if (IsUniversalPipeline(pipeline)) return true;

                error = OmniL10n.Tr(
                    "ShaderGraph is not a URP Shader and cannot be converted by Omni. Shader={0}, Path={1}, RenderPipeline={2}",
                    graphShader != null ? graphShader.name : "(unavailable)",
                    shaderPath,
                    string.IsNullOrEmpty(pipeline) ? "(none)" : pipeline);
                return false;
            }

            if (!shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                error = OmniL10n.Tr(
                    "Built-in Render Pipeline or non-source Shader is not supported by Omni conversion. Path={0}",
                    shaderPath);
                return false;
            }

            try
            {
                string fullPath = Omni.Converter.UnityAssetPathResolver.GetFullPath(shaderPath);
                string source = File.ReadAllText(fullPath);
                OmniShaderPatcher.PatchResult patched =
                    OmniShaderGenerator.PatchText(source, shaderPath);
                return TryValidateText(source, shaderPath, patched, out error);
            }
            catch (Exception ex)
            {
                error = OmniL10n.Tr(
                    "Could not validate the Shader before Omni conversion. Path={0}, Error={1}: {2}",
                    shaderPath, ex.GetType().Name, ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 複数 Shader を一括検証します。呼び出し側は false の場合、ディレクトリ作成や
        /// AssetDatabase.StartAssetEditing より前に処理全体を中止します。
        /// </summary>
        internal static bool TryValidateAllPaths(
            IReadOnlyList<string> shaderPaths,
            out string report)
        {
            var errors = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (shaderPaths != null)
            {
                for (int i = 0; i < shaderPaths.Count; i++)
                {
                    string path = shaderPaths[i];
                    if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) continue;
                    if (!TryValidatePath(path, out string error)) errors.Add(error);
                }
            }

            report = JoinErrors(errors);
            return errors.Count == 0;
        }

        /// <summary>テスト用のファイル入出力なし一括検証です。</summary>
        internal static bool TryValidateAllText(
            IReadOnlyList<SourceText> sources,
            out string report)
        {
            var errors = new List<string>();
            if (sources != null)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    SourceText source = sources[i];
                    OmniShaderPatcher.PatchResult patched =
                        OmniShaderGenerator.PatchText(source.Text, source.Path);
                    if (!TryValidateText(
                            source.Text, source.Path, patched, out string error))
                    {
                        errors.Add(error);
                    }
                }
            }

            report = JoinErrors(errors);
            return errors.Count == 0;
        }

        /// <summary>
        /// ShaderLab 構文とパッチャの到達結果を合わせて URP 互換性を判定します。
        /// URP SubShader が1つでもあれば、同じShader内のBRP fallbackは許可します。
        /// </summary>
        internal static bool TryValidateText(
            string source,
            string sourcePath,
            OmniShaderPatcher.PatchResult patched,
            out string error)
        {
            error = null;
            ShaderLabDocument document = null;
            string parseError = "Patch result is unavailable.";
            int parseOffset = -1;
            bool parsed = patched != null && patched.Parsed &&
                ShaderLabParser.TryParse(
                    source ?? string.Empty,
                    out document,
                    out parseError,
                    out parseOffset);
            if (!parsed)
            {
                error = OmniL10n.Tr(
                    "ShaderLab could not be validated before Omni conversion. Path={0}, Position={1}, Error={2}",
                    sourcePath, parseOffset, parseError);
                return false;
            }

            if (patched.LightingContractFailed)
            {
                error = OmniL10n.Tr(
                    "URP Lit physical lighting contract is unavailable; conversion is aborted. Path={0}, Error={1}",
                    sourcePath, patched.LightingContractFailureReason ?? "unknown");
                return false;
            }

            bool hasCgProgram = false;
            bool hasExplicitOtherPipeline = false;
            for (int i = 0; i < document.Shader.SubShaders.Count; i++)
            {
                SubShaderNode subShader = document.Shader.SubShaders[i];
                string pipeline = subShader.Tags?.Find(RenderPipelineTag);
                if (IsUniversalPipeline(pipeline))
                {
                    return TryValidateLitLightingContract(
                        sourcePath, source, out error);
                }
                if (!string.IsNullOrWhiteSpace(pipeline)) hasExplicitOtherPipeline = true;

                hasCgProgram |= ContainsCgProgram(subShader);
            }

            // RenderPipelineタグを省略した手書きURP Shaderも実在します。パッチャがURP Coreへ
            // 実際に到達した場合だけ許可し、単なるHLSLPROGRAMという理由では許可しません。
            if (HasUrpReachability(patched))
            {
                return TryValidateLitLightingContract(
                    sourcePath, source, out error);
            }

            string shaderName = OmniShaderGenerator.ReadDeclaredShaderName(source) ?? "(unknown)";
            string category = hasCgProgram && !hasExplicitOtherPipeline
                ? "Built-in Render Pipeline"
                : "non-URP render pipeline";
            error = OmniL10n.Tr(
                "{0} Shader cannot be converted by Omni. Material conversion was not started. Shader={1}, Path={2}",
                category, shaderName, sourcePath);
            return false;
        }

        private static bool TryValidateLitLightingContract(
            string sourcePath, string source, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(source) ||
                source.IndexOf("LitForwardPass.hlsl",
                    StringComparison.OrdinalIgnoreCase) < 0)
            {
                return true;
            }

            const string logicalLitForwardPass =
                "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(
                    logicalLitForwardPass, new UnityShaderFileSystem());
            if (result.Failed)
            {
                error = OmniL10n.Tr(
                    "URP Lit cannot be converted because its physical lighting sidecar is unsupported. " +
                    "Path={0}, Sidecar={1}, Error={2}",
                    sourcePath, logicalLitForwardPass, result.FailureReason);
                return false;
            }

            if (result.Text.IndexOf(
                    "ScaleSpaceRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)",
                    StringComparison.Ordinal) < 0 ||
                result.Text.IndexOf(
                    "inputData.positionWS = omniFragmentPositionWSTrue;",
                    StringComparison.Ordinal) < 0 ||
                result.Text.IndexOf(
                    "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS)",
                    StringComparison.Ordinal) < 0 ||
                result.Text.IndexOf(
                    "VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs",
                    StringComparison.Ordinal) < 0)
            {
                error = OmniL10n.Tr(
                    "URP Lit physical lighting contract was not installed. Conversion is aborted. " +
                    "Path={0}, Sidecar={1}",
                    sourcePath, logicalLitForwardPass);
                return false;
            }

            return true;
        }
        private static bool ContainsCgProgram(SubShaderNode subShader)
        {
            for (int i = 0; i < subShader.Programs.Count; i++)
                if (subShader.Programs[i].IsCgFamily) return true;
            for (int i = 0; i < subShader.IncludeBlocks.Count; i++)
                if (subShader.IncludeBlocks[i].IsCgFamily) return true;
            for (int p = 0; p < subShader.Passes.Count; p++)
            {
                PassNode pass = subShader.Passes[p];
                for (int i = 0; i < pass.Programs.Count; i++)
                    if (pass.Programs[i].IsCgFamily) return true;
                for (int i = 0; i < pass.IncludeBlocks.Count; i++)
                    if (pass.IncludeBlocks[i].IsCgFamily) return true;
            }

            return false;
        }

        private static bool HasUrpReachability(OmniShaderPatcher.PatchResult patched)
        {
            if (patched.InjectedCount > 0) return true;
            for (int i = 0; i < patched.Diagnostics.Count; i++)
            {
                switch (patched.Diagnostics[i].Outcome)
                {
                    case OmniShaderPatcher.InjectionOutcome.SkippedFullscreenPass:
                    case OmniShaderPatcher.InjectionOutcome.FailedNoGuardReached:
                    case OmniShaderPatcher.InjectionOutcome.FailedIncompleteIncludeGraph:
                    case OmniShaderPatcher.InjectionOutcome.UnsupportedNoHookCallSite:
                    case OmniShaderPatcher.InjectionOutcome.ConflictingHookRedefinition:
                        return true;
                }
            }

            return false;
        }

        private static bool IsUniversalPipeline(string value) =>
            string.Equals(value, "UniversalPipeline", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "UniversalRenderPipeline", StringComparison.OrdinalIgnoreCase);

        private static string GetShaderPipelineTag(Shader shader)
        {
            if (shader == null) return string.Empty;
            var probe = new Material(shader);
            try
            {
                return probe.GetTag(RenderPipelineTag, false, string.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }
        }

        private static string JoinErrors(List<string> errors)
        {
            if (errors.Count == 0) return null;
            var builder = new StringBuilder();
            builder.AppendLine(OmniL10n.Tr(
                "[Omni] Conversion aborted before writing assets because unsupported Shader inputs were found:"));
            for (int i = 0; i < errors.Count; i++)
                builder.Append("  - ").AppendLine(errors[i]);
            return builder.ToString().TrimEnd();
        }
    }
}
