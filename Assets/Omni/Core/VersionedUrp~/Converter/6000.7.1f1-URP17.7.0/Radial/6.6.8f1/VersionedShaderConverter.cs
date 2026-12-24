using System;
using Omni.Editor.Manager.Hlsl;
using Omni.VersionedConversion;

namespace Omni.Editor.Manager.Radial
{
    /// <summary>現行 patcher の入出力を版別変換の共通契約へ写します。</summary>
    internal sealed class VersionedShaderConverter : IVersionedShaderConverter, IStandardBrgShaderConverter
    {
        public bool TryBuildStandardBrgShader(string source, string generatedName, out string text, out string reason) =>
            OmniFixedFunctionShaderConversion.TryBuildStandardBrgShader(source, generatedName, out text, out reason);

        private sealed class SourceAdapter : IShaderFileSystem
        {
            private readonly IShaderSourceAccess source;
            internal SourceAdapter(IShaderSourceAccess source) { this.source = source; }
            public bool Exists(string logicalPath) => source.Exists(logicalPath);
            public string ReadAllText(string logicalPath) => source.ReadAllText(logicalPath);
            public bool IsEngineInclude(string rawIncludePath) => source.IsEngineInclude(rawIncludePath);
        }

        public ShaderConversionResult Patch(string source, string sourcePath, string uniqueShaderName,
            IShaderSourceAccess sources)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            var fileSystem = new SourceAdapter(sources);
            var annotations = new ShaderConversionAnnotations(source);
            source = annotations.Track(OmniFixedFunctionShaderConversion.TranslateKnownUrpSample(annotations.Source),
                ShaderConversionAnnotations.Unreleased, "Translate the fixed-function sample into a programmable URP shader.");
            OmniShaderPatcher.PatchResult original = OmniShaderPatcher.Patch(
                source, sourcePath, uniqueShaderName, fileSystem, RadialPipelineProfile.Universal, annotations);
            if (original == null) return null;
            if (!string.IsNullOrEmpty(original.Text))
            {
                HlslShaderRelativeIncludeFork.Result nested =
                    HlslShaderRelativeIncludeFork.Apply(original.Text, sourcePath, fileSystem, annotations);
                original.Text = nested.Text;
                if (nested.FailureReason != null)
                {
                    original.LightingContractFailed = true;
                    original.LightingContractFailureReason = nested.FailureReason;
                }
                original.NestedIncludeSidecars.AddRange(nested.Sidecars);
            }
            return ToContract(original);
        }

        /// <summary>共通入口への移行中、既存結果を再解析せず共通契約へ変換します。</summary>
        internal static ShaderConversionResult ToContract(OmniShaderPatcher.PatchResult original)
        {
            if (original == null) return null;
            if (original.FixedFunction == null)
                throw new InvalidOperationException("Shader patcher returned no fixed-function classification.");
            var result = new ShaderConversionResult {
                Text = original.Annotations?.Render() ?? original.Text,
                Parsed = original.Parsed,
                InjectedCount = original.InjectedCount,
                LightingContractFailed = original.LightingContractFailed,
                LightingContractFailureReason = original.LightingContractFailureReason,
                IsFixedFunction = original.FixedFunction.IsFixedFunction,
                FixedFunctionConvertible = original.FixedFunction.IsConvertible,
                FixedFunctionReason = original.FixedFunction.Reason,
                FixedFunctionConvertedPasses = original.FixedFunctionConvertedPasses
            };
            foreach (OmniShaderPatcher.PassDiagnostic diagnostic in original.Diagnostics)
            {
                if (diagnostic == null) throw new InvalidOperationException("Shader patcher returned a null diagnostic.");
                result.Diagnostics.Add(new ShaderPassDiagnostic {
                    SubShaderIndex = diagnostic.SubShaderIndex,
                    PassIndex = diagnostic.PassIndex,
                    PassLabel = diagnostic.PassLabel,
                    LightMode = diagnostic.LightMode,
                    Outcome = ConvertOutcome(diagnostic.Outcome),
                    Detail = diagnostic.Detail,
                    IsNoteworthy = diagnostic.IsNoteworthy,
                    IsError = diagnostic.IsError
                });
            }
            result.UnreachableReferences.AddRange(original.UnreachableReferences);
            result.NestedIncludeSidecars.AddRange(original.NestedIncludeSidecars);
            return result;
        }

        private static ShaderPassOutcome ConvertOutcome(OmniShaderPatcher.InjectionOutcome value)
        {
            switch (value)
            {
                case OmniShaderPatcher.InjectionOutcome.Injected: return ShaderPassOutcome.Injected;
                case OmniShaderPatcher.InjectionOutcome.SkippedByLightMode: return ShaderPassOutcome.SkippedByLightMode;
                case OmniShaderPatcher.InjectionOutcome.SkippedAlreadyInjected: return ShaderPassOutcome.SkippedAlreadyInjected;
                case OmniShaderPatcher.InjectionOutcome.SkippedNoProgram: return ShaderPassOutcome.SkippedNoProgram;
                case OmniShaderPatcher.InjectionOutcome.NotUrpPass: return ShaderPassOutcome.NotUrpPass;
                case OmniShaderPatcher.InjectionOutcome.SkippedFullscreenPass: return ShaderPassOutcome.SkippedFullscreenPass;
                case OmniShaderPatcher.InjectionOutcome.FailedNoGuardReached: return ShaderPassOutcome.FailedNoGuardReached;
                case OmniShaderPatcher.InjectionOutcome.FailedIncompleteIncludeGraph: return ShaderPassOutcome.FailedIncompleteIncludeGraph;
                case OmniShaderPatcher.InjectionOutcome.UnsupportedNoHookCallSite: return ShaderPassOutcome.UnsupportedNoHookCallSite;
                case OmniShaderPatcher.InjectionOutcome.UnsupportedInlineDepthUnverified: return ShaderPassOutcome.UnsupportedInlineDepthUnverified;
                case OmniShaderPatcher.InjectionOutcome.ConflictingHookRedefinition: return ShaderPassOutcome.ConflictingHookRedefinition;
                case OmniShaderPatcher.InjectionOutcome.FailedParse: return ShaderPassOutcome.FailedParse;
                default: throw new InvalidOperationException("Unknown shader patch outcome: " + value);
            }
        }
    }
}
