using System.Collections.Generic;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Omni.Manager")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Omni.Converter")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Omni.ShaderManufacturing")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Omni.ActiveShaderConverter")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Omni.Manager.Tests")]

namespace Omni.VersionedConversion
{
    /// <summary>標準投影用の固定機能変換に対応した版だけが提供する契約です。</summary>
    internal interface IStandardBrgShaderConverter
    {
        bool TryBuildStandardBrgShader(string source, string generatedName, out string text, out string reason);
    }

    /// <summary>Shader Graphの本体と、Graphが参照する関数を同じ版で変換します。</summary>
    public interface IVersionedShaderGraphConverter
    {
        byte[] ConvertGraph(byte[] source, string destination, string category);
        void WriteGraphFunctions(byte[] source);
    }

    /// <summary>版別変換器がシェーダーの論理パスを読み取る境界です。</summary>
    public interface IShaderSourceAccess
    {
        bool Exists(string logicalPath);
        string ReadAllText(string logicalPath);
        bool IsEngineInclude(string rawIncludePath);
    }

    /// <summary>共通入口が理解できる Pass の判定です。</summary>
    public enum ShaderPassOutcome
    {
        Injected,
        SkippedByLightMode,
        SkippedAlreadyInjected,
        SkippedNoProgram,
        NotUrpPass,
        SkippedFullscreenPass,
        FailedNoGuardReached,
        FailedIncompleteIncludeGraph,
        UnsupportedNoHookCallSite,
        ConflictingHookRedefinition,
        FailedParse,
        UnsupportedInlineDepthUnverified,
    }

    /// <summary>Pass ごとの元の判定と診断を、共通入口へ渡します。</summary>
    public sealed class ShaderPassDiagnostic
    {
        public int SubShaderIndex { get; set; }
        public int PassIndex { get; set; }
        public string PassLabel { get; set; }
        public string LightMode { get; set; }
        public ShaderPassOutcome Outcome { get; set; }
        public string Detail { get; set; }
        public bool IsNoteworthy { get; set; }
        public bool IsError { get; set; }

        /// <summary>既存の変換診断と同じ利用者向け表記を保持します。</summary>
        public override string ToString() =>
            $"SubShader#{SubShaderIndex} {PassLabel}: {Outcome}" +
            (string.IsNullOrEmpty(Detail) ? "" : " — " + Detail);
    }

    /// <summary>シェーダー変換の出力と失敗・除外・副生成物です。</summary>
    public sealed class ShaderConversionResult
    {
        public string Text { get; set; }
        public bool Parsed { get; set; }
        public int InjectedCount { get; set; }
        public bool LightingContractFailed { get; set; }
        public string LightingContractFailureReason { get; set; }
        public bool IsFixedFunction { get; set; }
        public bool FixedFunctionConvertible { get; set; }
        public string FixedFunctionReason { get; set; }
        public int FixedFunctionConvertedPasses { get; set; }
        public List<ShaderPassDiagnostic> Diagnostics { get; } = new List<ShaderPassDiagnostic>();
        public List<string> UnreachableReferences { get; } = new List<string>();
        public List<KeyValuePair<string, string>> NestedIncludeSidecars { get; } =
            new List<KeyValuePair<string, string>>();
    }

    /// <summary>URP シェーダー本文の版別変換を表します。ファイルの書込みは行いません。</summary>
    public interface IVersionedShaderConverter
    {
        ShaderConversionResult Patch(string source, string sourcePath, string uniqueShaderName,
            IShaderSourceAccess sources);
    }
}
