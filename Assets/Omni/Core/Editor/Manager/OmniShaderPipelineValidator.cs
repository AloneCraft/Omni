using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
using Omni.VersionedConversion;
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
                ShaderConversionResult patched =
                    OmniShaderGenerator.PatchForGeneration(source, shaderPath);
                return TryValidateContract(source, shaderPath, patched, out error);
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
                    ShaderConversionResult patched =
                        OmniShaderGenerator.PatchForGeneration(source.Text, source.Path);
                    if (!TryValidateContract(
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
            out string error) => TryValidateContract(source, sourcePath, VersionedShaderConverter.ToContract(patched), out error);

        /// <summary>版別変換結果の共通契約から Shader の安全性を判定します。</summary>
        internal static bool TryValidateContract(
            string source,
            string sourcePath,
            ShaderConversionResult patched,
            out string error,
            IShaderFileSystem fileSystem = null)
        {
            error = null;
            source = OmniFixedFunctionShaderConversion.TranslateKnownUrpSample(source);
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

            // プログラムの無い固定機能の Pass（Stencil／ColorMask 0 だけの Pass など）は、どのパイプラインでも描ける
            // 普通の Shader で、「URP 以外のパイプライン」ではありません。頂点を Unity 自身が変換するので、そのままでは写像を
            // 足す所がありません。色を書かず描画の状態だけを持つ Pass なら、パッチャが Radial のプログラムを足して変換します
            // （OmniFixedFunctionShaderConversion）。それ以外（SetTexture の合成など、固定機能の色の計算を使う Pass）は、
            // RenderPipeline タグの有無によらず変換しません（Fail Closed）。理由と、代わりの Shader の登録を示します。
            bool fixedFunctionConverted = false;
            if (IsFixedFunctionOnly(document))
            {
                OmniFixedFunctionShaderConversion.Classification fixedFunction =
                    OmniFixedFunctionShaderConversion.Classify(document);
                if (!fixedFunction.IsConvertible)
                {
                    error = OmniL10n.Tr(
                        "Fixed-function Shader cannot be converted by Omni. Material conversion was not started. " +
                        "Shader={0}, Path={1}. Reason: {2}. A Shader without shader programs (HLSLPROGRAM/CGPROGRAM) is " +
                        "converted only when every Pass writes no color (ColorMask 0) and has only render state (Cull, " +
                        "ZWrite, ZTest, ZClip, Offset 0, Blend, BlendOp, ColorMask, AlphaToMask Off, Conservative, " +
                        "Stencil) besides Name, Tags and LOD; Omni then adds a vertex program with the logarithmic " +
                        "(Radial) projection. To use this Shader with logarithmic rendering, write a URP Shader with an " +
                        "HLSLPROGRAM Pass that keeps the same render state and declares the same Properties, and register " +
                        "it as the substitute for this Shader in an OmniRadialShaderSubstitutes asset " +
                        "(Create > Omni > Radial Shader Substitutes). Omni generates the Radial version from the " +
                        "substitute and leaves this Shader unchanged.",
                        OmniShaderGenerator.ReadDeclaredShaderName(source) ?? "(unknown)", sourcePath,
                        fixedFunction.Reason);
                    return false;
                }

                // パッチ結果が別の本文のものだと、プログラムを足していない Pass を「変換済み」と通してしまいます。
                if (patched.FixedFunctionConvertedPasses != CountPasses(document))
                {
                    error = OmniL10n.Tr(
                        "ShaderLab could not be validated before Omni conversion. Path={0}, Position={1}, Error={2}",
                        sourcePath, -1, "The patch result does not match the source.");
                    return false;
                }

                fixedFunctionConverted = true;
            }

            if (patched.LightingContractFailed)
            {
                error = OmniL10n.Tr(
                    "URP Lit physical lighting contract is unavailable; conversion is aborted. Path={0}, Error={1}",
                    sourcePath, patched.LightingContractFailureReason ?? "unknown");
                return false;
            }

            // 固定機能の Pass に足すプログラムは照明を使わない（色を出さない）ので、Lit の照明の約束は要りません。
            if (fixedFunctionConverted)
            {
                return true;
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
                        sourcePath, source, patched, fileSystem, out error);
                }
                if (!string.IsNullOrWhiteSpace(pipeline)) hasExplicitOtherPipeline = true;

                hasCgProgram |= ContainsCgProgram(subShader);
            }

            // RenderPipelineタグを省略した手書きURP Shaderも実在します。パッチャがURP Coreへ
            // 実際に到達した場合だけ許可し、単なるHLSLPROGRAMという理由では許可しません。
            if (HasUrpReachability(patched))
            {
                return TryValidateLitLightingContract(
                    sourcePath, source, patched, fileSystem, out error);
            }

            string shaderName = OmniShaderGenerator.ReadDeclaredShaderName(source) ?? "(unknown)";
            string category = hasCgProgram && !hasExplicitOtherPipeline
                ? "Built-in Render Pipeline"
                : "non-URP render pipeline";
            error = OmniL10n.Tr(
                "{0} Shader cannot be converted by Omni. Material conversion was not started. Shader={1}, Path={2}",
                category, shaderName, sourcePath);
            // TMP の ShaderLab 版には変換規約を作らないので、変換できる代わりの道を示します。
            if (IsTextMeshProShaderLab(shaderName))
            {
                error += " " + OmniL10n.Tr(
                    "TextMesh Pro ShaderLab shaders (Overlay, Bitmap and others) cannot be converted. " +
                    "Use the TMP_SDF-URP Lit/Unlit Shader Graph, or register a substitute in OmniRadialShaderSubstitutes.");
            }

            return false;
        }

        /// <summary>
        /// Pass はあるが、どこにも Shader のプログラム（HLSLPROGRAM／CGPROGRAM、HLSLINCLUDE／CGINCLUDE）が無い、
        /// 固定機能だけの Shader なら true です。UsePass（別の Shader の Pass を使う）を含む Shader は、
        /// 参照先にプログラムがあり得るので含めません。変換できるか（色を書かず描画の状態だけの Pass か）は
        /// <see cref="OmniFixedFunctionShaderConversion.Classify"/> が決めます。
        /// </summary>
        internal static bool IsFixedFunctionOnly(ShaderLabDocument document)
        {
            return OmniFixedFunctionShaderConversion.IsFixedFunctionOnly(document);
        }

        private static int CountPasses(ShaderLabDocument document)
        {
            int count = 0;
            for (int s = 0; s < document.Shader.SubShaders.Count; s++)
                count += document.Shader.SubShaders[s].Passes.Count;
            return count;
        }

        // TMP の ShaderLab Shader は全て "TextMeshPro/" の下に宣言されています。置き場所やファイル名は写しで変わるので、宣言名で見分けます。
        private static bool IsTextMeshProShaderLab(string shaderName) =>
            shaderName != null && shaderName.StartsWith("TextMeshPro/", StringComparison.Ordinal);

        private static bool TryValidateLitLightingContract(
            string sourcePath, string source, ShaderConversionResult patched,
            IShaderFileSystem fileSystem, out string error)
        {
            error = null;
            fileSystem ??= new UnityShaderFileSystem();
            if (string.IsNullOrEmpty(source))
            {
                return true;
            }

            string[] supportedForwardPasses =
            {
                "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7BillboardPasses.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl",
            };

            for (int passIndex = 0; passIndex < supportedForwardPasses.Length; passIndex++)
            {
                string logicalPass = supportedForwardPasses[passIndex];
                string fileName = logicalPass.Substring(logicalPass.LastIndexOf('/') + 1);
                if (source.IndexOf(fileName, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                bool requiresPhysicalLighting =
                    !fileName.Equals("UnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase) &&
                    !fileName.Equals("ParticlesUnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase);
                if (!TryValidateRadialSidecarClosure(
                        logicalPass,
                        requiresPhysicalLighting,
                        fileSystem,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        out string failureReason))
                {
                    error = OmniL10n.Tr(
                        "URP Forward pass cannot be converted because its Radial sidecar is unsupported. " +
                        "Path={0}, Sidecar={1}, Error={2}",
                        sourcePath, logicalPass, failureReason);
                    return false;
                }
            }

            // 利用者が書いた照明は、変換ずみの URP の Pass を通らないので、物理の位置を受け取れません。
            // 頂点だけを変換して成功扱いにすると、写像後の位置で照明されるため、生成の前に断ります。
            if (OmniUnconvertedLightingScanner.TryFind(
                    patched, sourcePath, fileSystem, out OmniUnconvertedLightingScanner.Finding lighting))
            {
                error = OmniL10n.Tr(
                    "Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts. " +
                    "Pass \"{0}\" calculates lighting itself: {1} in {2}. Omni cannot give this lighting the physical " +
                    "position, so it would be wrong with logarithmic rendering. Include URP's LitForwardPass.hlsl or " +
                    "SimpleLitForwardPass.hlsl directly in the .shader file, or use a Lit Shader Graph. Path={3}",
                    lighting.PassLabel, lighting.Function, lighting.File, sourcePath);
                return false;
            }

            return true;
        }

        /// <summary>
        /// passが別sidecarへ断片処理を委譲するSpeedTree 7を含め、依存閉包全体で
        /// depthとphysical lightingの両契約が成立するかを検証します。
        /// </summary>
        private static bool TryValidateRadialSidecarClosure(
            string logicalPath,
            bool requiresPhysicalLighting,
            IShaderFileSystem fs,
            HashSet<string> visited,
            out string failureReason)
        {
            failureReason = null;
            if (!visited.Add(logicalPath))
            {
                failureReason = "cyclic sidecar dependency";
                return false;
            }

            HlslSidecarMaterializer.MaterializeResult result =
                HlslSidecarMaterializer.MaterializeRadialLighting(logicalPath, fs);
            if (result.Failed)
            {
                failureReason = result.FailureReason;
                return false;
            }

            bool hasDepth = result.Text.IndexOf(
                "OmniRadialResolveFragmentDepth(", StringComparison.Ordinal) >= 0;
            bool hasPhysical = !requiresPhysicalLighting || result.Text.IndexOf(
                "inputData.positionWS = omniFragmentPositionWSTrue;",
                StringComparison.Ordinal) >= 0;
            if (hasDepth && hasPhysical)
            {
                return true;
            }

            foreach (KeyValuePair<string, string> dependency in
                     RadialPipelineProfile.Universal.PassFileForks)
            {
                if (result.Text.IndexOf(dependency.Value, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (TryValidateRadialSidecarClosure(
                        dependency.Key, requiresPhysicalLighting, fs, visited,
                        out failureReason))
                {
                    return true;
                }
            }

            failureReason = !hasDepth
                ? "required depth contract is missing"
                : "required physical lighting contract is missing";
            return false;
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

        private static bool HasUrpReachability(ShaderConversionResult patched)
        {
            if (patched.InjectedCount > 0) return true;
            for (int i = 0; i < patched.Diagnostics.Count; i++)
            {
                switch (patched.Diagnostics[i].Outcome)
                {
                    case ShaderPassOutcome.SkippedFullscreenPass:
                    case ShaderPassOutcome.FailedNoGuardReached:
                    case ShaderPassOutcome.FailedIncompleteIncludeGraph:
                    case ShaderPassOutcome.UnsupportedNoHookCallSite:
                    case ShaderPassOutcome.ConflictingHookRedefinition:
                        return true;
                }
            }

            return false;
        }

        private static bool IsUniversalPipeline(string value) =>
            string.Equals(value, "UniversalPipeline", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "UniversalRenderPipeline", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// URP向けのSubShaderがあればそのRenderPipelineタグ、無ければ最初に見つかったタグを返します。
        /// Materialから読むと、URPが描画する前は代替SubShaderのタグ（空）になり、URPのGraphを拒否していました。
        /// </summary>
        private static string GetShaderPipelineTag(Shader shader)
        {
            if (shader == null) return string.Empty;
            ShaderData data = ShaderUtil.GetShaderData(shader);
            if (data == null) return string.Empty;
            var tagId = new UnityEngine.Rendering.ShaderTagId(RenderPipelineTag);
            string first = string.Empty;
            for (int index = 0; index < data.SubshaderCount; index++)
            {
                string value = data.GetSubshader(index).FindTagValue(tagId).name;
                if (IsUniversalPipeline(value)) return value;
                if (string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(value)) first = value;
            }
            return first;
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
