using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Converter;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// TerrainLit の依存 Shader 閉包を生成した結果です。
    /// <para>
    /// この型は Editor 専用です。Runtime の Terrain や Material を変更せず、呼び出し側が
    /// <see cref="IsReady"/> を確認してから置換をコミットするための診断値だけを返します。
    /// </para>
    /// </summary>
    public sealed class TerrainShaderClosureResult
    {
        /// <summary>生成スキーマの版です。URP 由来の参照契約を変えた場合に更新します。</summary>
        public const string CurrentSchemaVersion = "omni-terrain-radial-closure-v4";

        internal TerrainShaderClosureResult(
            TerrainShaderClosureStatus status,
            string sourceFingerprint,
            string terrainLitShaderPath,
            string[] generatedPaths,
            string[] missingDependencies,
            string[] diagnostics,
            int generatedShaderCount)
        {
            Status = status;
            SourceFingerprint = sourceFingerprint;
            TerrainLitShaderPath = terrainLitShaderPath;
            GeneratedPaths = generatedPaths ?? Array.Empty<string>();
            MissingDependencies = missingDependencies ?? Array.Empty<string>();
            Diagnostics = diagnostics ?? Array.Empty<string>();
            GeneratedShaderCount = generatedShaderCount;
        }

        /// <summary>閉包の現在状態です。</summary>
        public TerrainShaderClosureStatus Status { get; }

        /// <summary>生成時に固定したスキーマ版です。</summary>
        public string SchemaVersion => CurrentSchemaVersion;

        /// <summary>
        /// URP 入力・参照書換え規則・生成テンプレートを含む SHA-256 指紋です。
        /// 同一入力から同一の閉包が生成されたかを診断できます。
        /// </summary>
        public string SourceFingerprint { get; }

        /// <summary>生成済み TerrainLit のアセットパスです。失敗時は null です。</summary>
        public string TerrainLitShaderPath { get; }

        /// <summary>今回の閉包に属する生成 Shader のアセットパスです。</summary>
        public string[] GeneratedPaths { get; }

        /// <summary>読めなかった、または URP 契約から外れた依存の一覧です。</summary>
        public string[] MissingDependencies { get; }

        /// <summary>ユーザーへ表示可能な失敗・縮退理由です。</summary>
        public string[] Diagnostics { get; }

        /// <summary>閉包内の Shader 数です。ファイルが既に最新でも閉包の完全性はこの数で表します。</summary>
        public int GeneratedShaderCount { get; }

        /// <summary>全依存が生成・import 済みで、Terrain Material の置換を安全に開始できるかを返します。</summary>
        public bool IsReady => Status == TerrainShaderClosureStatus.Ready;
    }

    /// <summary>Terrain Shader 依存閉包の失敗理由です。</summary>
    public enum TerrainShaderClosureStatus
    {
        /// <summary>まだ生成されていません。</summary>
        NotGenerated,
        /// <summary>全依存が生成済みです。</summary>
        Ready,
        /// <summary>URP の必要ソースまたは参照が見つかりません。</summary>
        MissingDependency,
        /// <summary>ShaderLab 変換または必須頂点フックの検証に失敗しました。</summary>
        PatchFailed,
        /// <summary>ステージ済みファイルを公開できませんでした。</summary>
        PublishFailed,
        /// <summary>公開済み Shader を Unity が読み込めませんでした。</summary>
        ImportFailed,
        /// <summary>TerrainLit 以外の Material を置換対象にしようとしました。</summary>
        UnsupportedMaterial,
    }

    /// <summary>
    /// URP TerrainLit と、その Add/Base/Basemap・Scene View 選択参照を一括生成します。
    /// <para>
    /// これは <see cref="OmniShaderGenerator"/> の通常入口とは分けています。通常入口は Hidden
    /// Shader を拒否する安全契約を持つため、Terrain の依存閉包だけを明示的に許可する方が
    /// ポストプロセスなど全 Hidden Shader を誤変換するより安全です。
    /// </para>
    /// <para>
    /// Galaxy を含む Runtime Scene では直接使いません。Omni Manager の Shader 生成と、
    /// Terrain Material を置換する直前の Editor 経路から呼び出します。
    /// </para>
    /// </summary>
    public static class OmniTerrainShaderClosureGenerator
    {
        internal const string TerrainLitSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader";
        internal const string TerrainLitAddSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitAdd.shader";
        internal const string TerrainLitBaseSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBase.shader";
        internal const string TerrainLitBasemapGenSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBasemapGen.shader";

        internal const string NativeTerrainLitShaderName = "Universal Render Pipeline/Terrain/Lit";
        internal const string NativeTerrainPickingReference =
            "Hidden/Nature/Terrain/Utilities/PICKING";
        internal const string NativeTerrainSelectionReference =
            "Universal Render Pipeline/Terrain/Lit/SceneSelectionPass";

        private const string NativeTerrainAddShaderName =
            "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)";
        private const string NativeTerrainBaseShaderName =
            "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)";
        private const string NativeTerrainBasemapGenShaderName =
            "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)";
        private const string PackageRoot = "Packages/com.unity.render-pipelines.universal/";

        private static readonly SourceSpec[] s_SourceSpecs =
        {
            new SourceSpec("TerrainLit", TerrainLitSourcePath, true),
            new SourceSpec("TerrainLitAdd", TerrainLitAddSourcePath, true),
            new SourceSpec("TerrainLitBase", TerrainLitBaseSourcePath, true),
            new SourceSpec("TerrainLitBasemapGen", TerrainLitBasemapGenSourcePath, false),
        };

        /// <summary>
        /// Terrain 専用閉包に属する URP Shader かを返します。
        /// 通常の SRP 一括生成がこれらを個別に処理しないようにする境界です。
        /// </summary>
        /// <param name="shaderPath">Unity の論理アセットパス。null/空は false です。</param>
        /// <returns>Terrain 依存閉包のソースなら true。</returns>
        public static bool IsTerrainClosureSource(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath))
            {
                return false;
            }

            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                if (string.Equals(
                        shaderPath.Replace('\\', '/'), s_SourceSpecs[i].SourcePath,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// TerrainLit の必須依存をすべてメモリ上で検証してから、まとめて生成先へ公開します。
        /// <para>
        /// 途中で 1 つでも読めない・変換できない場合、Terrain Material には一切触れません。
        /// 既存の生成物は診断用に残ることがありますが、<see cref="TerrainShaderClosureResult.IsReady"/>
        /// が false の限り、呼び出し側はそれを適用してはいけません。
        /// </para>
        /// </summary>
        /// <returns>閉包の成否、source fingerprint、生成先と不足依存を含む診断結果。</returns>
        public static TerrainShaderClosureResult Generate()
        {
            var sources = new Dictionary<string, string>(StringComparer.Ordinal);
            var readFailures = new List<string>();

            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                SourceSpec spec = s_SourceSpecs[i];
                if (!TryReadSource(spec.SourcePath, out string source, out string error))
                {
                    readFailures.Add(spec.SourcePath + ": " + error);
                    continue;
                }

                sources.Add(spec.SourcePath, source);
            }

            if (readFailures.Count > 0)
            {
                return CreateFailure(
                    TerrainShaderClosureStatus.MissingDependency,
                    null,
                    readFailures,
                    readFailures);
            }

            if (!TryBuildArtifacts(sources, out List<StagedArtifact> artifacts, out TerrainShaderClosureResult build))
            {
                return build;
            }

            // TerrainLitが読むpass fileのRadial版（TerrainLitPasses.hlsl等）を、閉包と同じ生成先のHLSLのルートへ用意します。
            if (!OmniShaderGenerator.EnsurePassFileSidecarsFor(RadialPipelineProfile.Universal, out string sidecarError))
            {
                return CreateFailure(
                    TerrainShaderClosureStatus.PublishFailed,
                    build.SourceFingerprint,
                    Array.Empty<string>(),
                    new[] { sidecarError });
            }

            if (!TryPublishArtifacts(artifacts, out string publishError))
            {
                return CreateFailure(
                    TerrainShaderClosureStatus.PublishFailed,
                    build.SourceFingerprint,
                    Array.Empty<string>(),
                    new[] { publishError });
            }

            AssetDatabase.Refresh();
            for (int i = 0; i < artifacts.Count; i++)
            {
                StagedArtifact artifact = artifacts[i];
                if (!artifact.IsShader)
                {
                    continue;
                }

                AssetDatabase.ImportAsset(artifact.OutputPath, ImportAssetOptions.ForceUpdate);
                if (AssetDatabase.LoadAssetAtPath<Shader>(artifact.OutputPath) == null)
                {
                    return CreateFailure(
                        TerrainShaderClosureStatus.ImportFailed,
                        build.SourceFingerprint,
                        Array.Empty<string>(),
                        new[] { "生成 Terrain Shader を Unity が読み込めません: " + artifact.OutputPath });
                }
            }

            return build;
        }

        /// <summary>
        /// TerrainLit Material を変更せず、置換先 Shader だけを安全に準備します。
        /// 呼び出し側は true のときだけ複製 Material を作り、最後に Terrain.materialTemplate を
        /// 1 回だけ差し替えてください。
        /// </summary>
        /// <param name="sourceMaterial">元の TerrainLit Material。null は失敗です。</param>
        /// <param name="radialShader">成功時の生成済み TerrainLit Shader。失敗時は null。</param>
        /// <param name="result">依存不足や生成schemaを含む診断結果。</param>
        /// <returns>元 Material を変更せず置換先 Shader を取得できた場合だけ true。</returns>
        public static bool TryPrepareTerrainLitReplacement(
            Material sourceMaterial,
            out Shader radialShader,
            out TerrainShaderClosureResult result)
        {
            radialShader = null;
            if (sourceMaterial == null || sourceMaterial.shader == null ||
                !string.Equals(
                    sourceMaterial.shader.name,
                    NativeTerrainLitShaderName,
                    StringComparison.Ordinal))
            {
                result = CreateFailure(
                    TerrainShaderClosureStatus.UnsupportedMaterial,
                    null,
                    Array.Empty<string>(),
                    new[] { "URP TerrainLit 以外の Material は Terrain 閉包の置換対象ではありません。" });
                return false;
            }

            result = Generate();
            if (!result.IsReady)
            {
                return false;
            }

            radialShader = AssetDatabase.LoadAssetAtPath<Shader>(result.TerrainLitShaderPath);
            if (radialShader != null)
            {
                return true;
            }

            result = CreateFailure(
                TerrainShaderClosureStatus.ImportFailed,
                result.SourceFingerprint,
                Array.Empty<string>(),
                new[] { "生成済み TerrainLit Shader を取得できません: " + result.TerrainLitShaderPath });
            return false;
        }

        /// <summary>
        /// テスト用に、ディスクへ書き込まず URP Terrain 閉包を構築します。
        /// 本番 <see cref="Generate"/> と同じ参照検証・書換え規則を通すため、package 更新時の
        /// 参照名変更を EditMode で検出できます。
        /// </summary>
        internal static TerrainShaderClosureResult BuildInMemoryForTests(
            IReadOnlyDictionary<string, string> sourceByPath,
            out Dictionary<string, string> outputByPath)
        {
            outputByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!TryBuildArtifacts(sourceByPath, out List<StagedArtifact> artifacts, out TerrainShaderClosureResult result))
            {
                return result;
            }

            for (int i = 0; i < artifacts.Count; i++)
            {
                if (artifacts[i].IsShader)
                {
                    outputByPath.Add(artifacts[i].SourcePath, artifacts[i].Content);
                }
            }

            return result;
        }

        /// <summary>指定したソース Shader が生成後に持つ一意な Shader 名を返します。</summary>
        internal static string GetGeneratedShaderNameForSource(string sourcePath)
        {
            return "Omni/Radial/" + OmniShaderGenerator.GetUniqueShaderName(sourcePath);
        }

        /// <summary>
        /// ShaderLab の UsePass/Dependency 文字列だけを置換します。
        /// コメント、Properties、HLSL 本文中の同名文字列は字句解析により対象外です。
        /// </summary>
        internal static bool TryRewriteReferencesForTests(
            string source,
            IReadOnlyDictionary<string, string> replacements,
            IReadOnlyCollection<string> requiredReferences,
            out string rewritten,
            out string[] missingReferences)
        {
            return TryRewriteReferences(source, replacements, requiredReferences, out rewritten, out missingReferences);
        }

        /// <summary>閉包の各Shaderの出力パスです（利用者の環境の生成先）。</summary>
        internal static string GetOutputPath(string sourcePath)
        {
            return RadialMaterialConverter.GetOmniOutputPath(sourcePath);
        }

        private static bool TryBuildArtifacts(
            IReadOnlyDictionary<string, string> sourceByPath,
            out List<StagedArtifact> artifacts,
            out TerrainShaderClosureResult result)
        {
            artifacts = new List<StagedArtifact>();
            var missing = new List<string>();
            var diagnostics = new List<string>();

            if (sourceByPath == null)
            {
                result = CreateFailure(
                    TerrainShaderClosureStatus.MissingDependency,
                    null,
                    new[] { "sourceByPath" },
                    new[] { "Terrain Shader 閉包の入力辞書がありません。" });
                return false;
            }

            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                string path = s_SourceSpecs[i].SourcePath;
                if (!sourceByPath.TryGetValue(path, out string source) || string.IsNullOrEmpty(source))
                {
                    missing.Add(path);
                }
            }

            if (missing.Count > 0)
            {
                result = CreateFailure(TerrainShaderClosureStatus.MissingDependency, null, missing, missing);
                return false;
            }

            string fingerprint = ComputeSourceFingerprint(sourceByPath);
            var generatedNames = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { TerrainLitSourcePath, GetGeneratedShaderNameForSource(TerrainLitSourcePath) },
                { TerrainLitAddSourcePath, GetGeneratedShaderNameForSource(TerrainLitAddSourcePath) },
                { TerrainLitBaseSourcePath, GetGeneratedShaderNameForSource(TerrainLitBaseSourcePath) },
                { TerrainLitBasemapGenSourcePath, GetGeneratedShaderNameForSource(TerrainLitBasemapGenSourcePath) },
            };

            var rewrites = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { NativeTerrainAddShaderName, generatedNames[TerrainLitAddSourcePath] },
                { NativeTerrainBaseShaderName, generatedNames[TerrainLitBaseSourcePath] },
                { NativeTerrainBasemapGenShaderName, generatedNames[TerrainLitBasemapGenSourcePath] },
            };

            string terrainLitPassSource = null;
            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                SourceSpec spec = s_SourceSpecs[i];
                string source = sourceByPath[spec.SourcePath];
                ShaderConversionResult patch = OmniShaderGenerator.PatchForGeneration(
                    source, spec.SourcePath);
                if (!patch.Parsed)
                {
                    diagnostics.Add(spec.SourcePath + ": ShaderLab 解析に失敗しました。");
                    result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                    return false;
                }

                if (spec.RequiresRadialInjection && patch.InjectedCount <= 0)
                {
                    diagnostics.Add(spec.SourcePath + ": Radial 頂点フックを注入できませんでした。");
                    result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                    return false;
                }

                var annotations = new ShaderConversionAnnotations(patch.Text);
                string patched = annotations.Source;
                const string unreleased = ShaderConversionAnnotations.Unreleased;
                if (string.Equals(spec.SourcePath, TerrainLitSourcePath, StringComparison.Ordinal))
                {
                    if (!TryEnsureTerrainSceneViewPasses(patched, out patched, out string passError))
                    {
                        diagnostics.Add(spec.SourcePath + ": " + passError);
                        result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                        return false;
                    }
                    annotations.Track(patched, unreleased, "Supply the terrain picking and selection passes for the Scene View.");

                    // TerrainLit 自身が生成済み ScenePickingPass を持つため、自分自身への
                    // UsePass は Unity の FallBack chain エラーになります。Native の UsePass を
                    // 削除し、同一 SubShader 内のローカル pass を唯一の Picking 実装にします。
                    if (!TryReplaceUsePassReference(
                            patched,
                            NativeTerrainPickingReference,
                            string.Empty,
                            out string withoutNativePicking))
                    {
                        diagnostics.Add(spec.SourcePath + ": Native Terrain Picking UsePass が見つかりません。");
                        result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                        return false;
                    }
                    annotations.Track(withoutNativePicking, unreleased,
                        "Avoid a self-referencing picking pass when TerrainLit already supplies a local pass.");

                    // 地表パッチは描画時に TerrainLayer からキーワードを選びます。
                    // Material アセットにキーワードが保存されていない場合も Player に残します。
                    patched = Regex.Replace(
                        withoutNativePicking,
                        @"(?m)^([ \t]*#pragma[ \t]+)shader_feature_local(_fragment)?[ \t]+(_NORMALMAP|_MASKMAP)(?=[ \t]*(?://[^\r\n]*)?\r?$)",
                        "$1multi_compile_local$2 _ $3");
                    annotations.Track(patched, unreleased, "Keep variants selected by TerrainLayer assets available in player builds.");
                }
                else if (string.Equals(spec.SourcePath, TerrainLitBaseSourcePath, StringComparison.Ordinal))
                {
                    // Base が TerrainLit の UsePass に依存すると、TerrainLit の BaseMapShader
                    // 依存と循環する。同じ実装を Base 内へ置き、選択描画を保持する。
                    if (!TryInlineTerrainBaseSceneViewPasses(terrainLitPassSource, patched, out patched))
                    {
                        diagnostics.Add(spec.SourcePath + ": Terrain の Picking／Selection パスを配置できません。");
                        result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                        return false;
                    }
                    annotations.Track(patched, unreleased, "Inline the picking and selection passes to avoid a terrain dependency cycle.");
                }
                IReadOnlyCollection<string> requiredReferences = GetRequiredReferences(spec.SourcePath);
                if (!TryRewriteReferences(patched, rewrites, requiredReferences, out string rewritten, out string[] missingReferences))
                {
                    missing.AddRange(missingReferences);
                    diagnostics.Add(spec.SourcePath + ": 必須の Shader 参照が見つかりません: " +
                        string.Join(", ", missingReferences));
                    result = CreateFailure(TerrainShaderClosureStatus.MissingDependency, fingerprint, missing, diagnostics);
                    return false;
                }
                annotations.Track(rewritten, unreleased, "Resolve terrain dependencies to their converted shaders.");

                if (string.Equals(spec.SourcePath, TerrainLitSourcePath, StringComparison.Ordinal))
                {
                    terrainLitPassSource = rewritten;
                }

                if (spec.SourcePath == TerrainLitSourcePath || spec.SourcePath == TerrainLitBaseSourcePath)
                {
                    rewritten = RemoveRedundantTerrainPickingAlphaTestPragma(rewritten);
                    annotations.Track(rewritten, unreleased, "Use the terrain picking pass's existing alpha-test setup.");
                }

                artifacts.Add(new StagedArtifact(
                    spec.Id,
                    spec.SourcePath,
                    GetOutputPath(spec.SourcePath),
                    annotations.Render(),
                    ComputeSha256(source),
                    patch.InjectedCount,
                    true));
            }

            string terrainLitOutputPath = GetOutputPath(TerrainLitSourcePath);

            string[] generatedPaths = new string[s_SourceSpecs.Length];
            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                generatedPaths[i] = GetOutputPath(s_SourceSpecs[i].SourcePath);
            }

            result = new TerrainShaderClosureResult(
                TerrainShaderClosureStatus.Ready,
                fingerprint,
                terrainLitOutputPath,
                generatedPaths,
                Array.Empty<string>(),
                Array.Empty<string>(),
                s_SourceSpecs.Length);
            return true;
        }

        private static IReadOnlyCollection<string> GetRequiredReferences(string sourcePath)
        {
            if (string.Equals(sourcePath, TerrainLitSourcePath, StringComparison.Ordinal))
            {
                return new[]
                {
                    NativeTerrainAddShaderName,
                    NativeTerrainBaseShaderName,
                    NativeTerrainBasemapGenShaderName,
                };
            }

            return Array.Empty<string>();
        }

        private static string RemoveRedundantTerrainPickingAlphaTestPragma(string source)
        {
            const string alphaTestPragma = @"#pragma[ \t]+multi_compile_fragment[ \t]+__[ \t]+_ALPHATEST_ON";
            if (!ShaderLabParser.TryParse(source, out ShaderLabDocument document, out _, out _) ||
                document.Shader == null)
            {
                return source;
            }

            foreach (ProgramNode include in document.Shader.IncludeBlocks)
            {
                // Only an unconditional shader-wide declaration applies to every copied pass.
                if (include.Kind == ProgramKind.HlslInclude &&
                    Regex.IsMatch(include.Body.Of(source), @"\A\s*" + alphaTestPragma + @"\s*\z"))
                {
                    return Regex.Replace(source,
                        @"(?m)^[ \t]*" + alphaTestPragma +
                        @"[ \t]*\r?\n(?=[ \t]*#pragma vertex OmniTerrainPickingVert\b)", string.Empty);
                }
            }

            return source;
        }

        private static bool TryInlineTerrainBaseSceneViewPasses(
            string terrainLit, string terrainBase, out string rewritten)
        {
            rewritten = terrainBase;
            if (!ShaderLabParser.TryParse(terrainLit, out ShaderLabDocument document, out _, out _) ||
                document.Shader == null)
            {
                return false;
            }

            string picking = null;
            string selection = null;
            foreach (SubShaderNode subShader in document.Shader.SubShaders)
            {
                foreach (PassNode pass in subShader.Passes)
                {
                    if (pass.Name == "ScenePickingPass" || pass.Name == "SceneSelectionPass")
                    {
                        string source = "Pass\n        " +
                            new TextSpan(pass.OpenBrace, pass.CloseBrace + 1).Of(terrainLit);
                        if (pass.Name == "ScenePickingPass") picking = source;
                        else selection = source;
                    }
                }
            }

            return picking != null && selection != null &&
                TryReplaceUsePassReference(terrainBase, NativeTerrainPickingReference, picking, out string withPicking) &&
                TryReplaceUsePassReference(withPicking, NativeTerrainSelectionReference, selection, out rewritten);
        }

        private static bool TryEnsureTerrainSceneViewPasses(
            string source,
            out string patched,
            out string error)
        {
            patched = source;
            error = null;
            if (!ShaderLabParser.TryParse(source, out ShaderLabDocument document, out string parseError, out _))
            {
                error = "Scene View pass の挿入先を解析できません: " + parseError;
                return false;
            }

            if (document.Shader == null || document.Shader.SubShaders.Count == 0)
            {
                error = "TerrainLit に SubShader がありません。";
                return false;
            }

            bool hasPicking = false;
            bool hasSelection = false;
            for (int i = 0; i < document.Shader.SubShaders.Count; i++)
            {
                SubShaderNode sub = document.Shader.SubShaders[i];
                for (int j = 0; j < sub.Passes.Count; j++)
                {
                    string lightMode = sub.Passes[j].LightMode;
                    hasPicking |= string.Equals(lightMode, "Picking", StringComparison.OrdinalIgnoreCase);
                    hasSelection |= string.Equals(lightMode, "SceneSelectionPass", StringComparison.OrdinalIgnoreCase);
                }
            }

            if (hasPicking && hasSelection)
            {
                return true;
            }

            SubShaderNode target = document.Shader.SubShaders[0];
            patched = source.Insert(target.CloseBrace, BuildTerrainSceneViewPasses(!hasPicking, !hasSelection));
            return true;
        }

        private static string BuildTerrainSceneViewPasses(bool addPicking, bool addSelection)
        {
            var builder = new StringBuilder();
            if (addPicking)
            {
                builder.Append(@"
        Pass
        {
            Name ""ScenePickingPass""
            Tags { ""LightMode"" = ""Picking"" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma multi_compile_fragment __ _ALPHATEST_ON
            #pragma vertex OmniTerrainPickingVert
            #pragma fragment OmniTerrainPickingPickFrag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""@OMNI_INJECT@""
            #include ""Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl""

            float4 _SelectionID;

            struct OmniTerrainPickingAttributes
            {
                float4 positionOS : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct OmniTerrainPickingVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            OmniTerrainPickingVaryings OmniTerrainPickingVert(OmniTerrainPickingAttributes input)
            {
                OmniTerrainPickingVaryings output = (OmniTerrainPickingVaryings)0;
                output.positionCS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialCameraRelativeToHClip(
                        OmniRadialObjectToCameraRelative(input.positionOS.xyz))
                    : TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.texcoord;
                return output;
            }

            half4 OmniTerrainPickingPickFrag(OmniTerrainPickingVaryings input) : SV_Target
            {
            #ifdef _ALPHATEST_ON
                ClipHoles(input.uv);
            #endif
                return _SelectionID;
            }
            ENDHLSL
        }
");
            }

            if (addSelection)
            {
                builder.Append(@"
        Pass
        {
            Name ""SceneSelectionPass""
            Tags { ""LightMode"" = ""SceneSelectionPass"" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma multi_compile_fragment __ _ALPHATEST_ON
            #pragma vertex OmniTerrainPickingVert
            #pragma fragment OmniTerrainPickingSelectionFrag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""@OMNI_INJECT@""
            #include ""Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl""

            float _ObjectId;
            float _PassValue;

            struct OmniTerrainPickingAttributes
            {
                float4 positionOS : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct OmniTerrainPickingVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            OmniTerrainPickingVaryings OmniTerrainPickingVert(OmniTerrainPickingAttributes input)
            {
                OmniTerrainPickingVaryings output = (OmniTerrainPickingVaryings)0;
                output.positionCS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialCameraRelativeToHClip(
                        OmniRadialObjectToCameraRelative(input.positionOS.xyz))
                    : TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.texcoord;
                return output;
            }

            half4 OmniTerrainPickingSelectionFrag(OmniTerrainPickingVaryings input) : SV_Target
            {
            #ifdef _ALPHATEST_ON
                ClipHoles(input.uv);
            #endif
                return half4(_ObjectId, _PassValue, 1.0, 1.0);
            }
            ENDHLSL
        }
");
            }

            return builder.ToString().Replace("@OMNI_INJECT@", OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl"));
        }

        private static bool TryRewriteReferences(
            string source,
            IReadOnlyDictionary<string, string> replacements,
            IReadOnlyCollection<string> requiredReferences,
            out string rewritten,
            out string[] missingReferences)
        {
            rewritten = source;
            var found = new HashSet<string>(StringComparer.Ordinal);
            var edits = new List<TextEdit>();
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(source);

            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IsWord(source, "UsePass"))
                {
                    if (i + 1 < tokens.Count && tokens[i + 1].Kind == ShaderLabTokenKind.String)
                    {
                        TryAddReferenceEdit(
                            source,
                            tokens[i + 1].StringValue,
                            replacements,
                            found,
                            edits);
                    }

                    continue;
                }

                if (!tokens[i].IsWord(source, "Dependency"))
                {
                    continue;
                }

                int valueToken = i + 1;
                if (valueToken < tokens.Count && tokens[valueToken].Kind == ShaderLabTokenKind.String)
                {
                    valueToken++;
                    if (valueToken < tokens.Count && tokens[valueToken].Kind == ShaderLabTokenKind.Equals)
                    {
                        valueToken++;
                    }

                    if (valueToken < tokens.Count && tokens[valueToken].Kind == ShaderLabTokenKind.String)
                    {
                        TryAddReferenceEdit(
                            source,
                            tokens[valueToken].StringValue,
                            replacements,
                            found,
                            edits);
                    }
                }
            }

            var missing = new List<string>();
            if (requiredReferences != null)
            {
                foreach (string required in requiredReferences)
                {
                    if (!found.Contains(required))
                    {
                        missing.Add(required);
                    }
                }
            }

            if (missing.Count > 0)
            {
                missingReferences = missing.ToArray();
                return false;
            }

            edits.Sort((left, right) => right.Start.CompareTo(left.Start));
            var builder = new StringBuilder(source);
            for (int i = 0; i < edits.Count; i++)
            {
                TextEdit edit = edits[i];
                builder.Remove(edit.Start, edit.Length);
                builder.Insert(edit.Start, edit.Text);
            }

            rewritten = builder.ToString();
            missingReferences = Array.Empty<string>();
            return true;
        }

        /// <summary>
        /// 指定した参照の UsePass だけをローカル Pass または空文字に置き換えます。
        /// 文字列置換ではなく ShaderLab 字句解析を使い、コメント・HLSL 本文は変更しません。
        /// </summary>
        private static bool TryReplaceUsePassReference(
            string source,
            string reference,
            string replacement,
            out string rewritten)
        {
            rewritten = source;
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(reference))
            {
                return false;
            }

            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(source);
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (!tokens[i].IsWord(source, "UsePass") ||
                    tokens[i + 1].Kind != ShaderLabTokenKind.String ||
                    !string.Equals(
                        tokens[i + 1].StringValue.Of(source),
                        reference,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                int start = tokens[i].Span.Start;
                int length = tokens[i + 1].Span.End - start;
                rewritten = source.Remove(start, length).Insert(start, replacement);
                return true;
            }

            return false;
        }

        private static void TryAddReferenceEdit(
            string source,
            TextSpan span,
            IReadOnlyDictionary<string, string> replacements,
            HashSet<string> found,
            List<TextEdit> edits)
        {
            string original = span.Of(source);
            if (replacements == null || !replacements.TryGetValue(original, out string replacement))
            {
                return;
            }

            found.Add(original);
            edits.Add(new TextEdit(span.Start, span.Length, replacement));
        }

        private static bool TryReadSource(string sourcePath, out string source, out string error)
        {
            source = null;
            error = null;
            try
            {
                string fullPath = UnityAssetPathResolver.GetFullPath(sourcePath);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                {
                    error = "Package Manager から実体ファイルを解決できません。";
                    return false;
                }

                source = File.ReadAllText(fullPath);
                if (string.IsNullOrEmpty(source))
                {
                    error = "ソースが空です。";
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        private static bool TryPublishArtifacts(List<StagedArtifact> artifacts, out string error)
        {
            error = null;
            var pending = new List<PendingFile>();
            var published = new List<PendingFile>();
            string token = ".omni-terrain-" + Guid.NewGuid().ToString("N");

            try
            {
                for (int i = 0; i < artifacts.Count; i++)
                {
                    StagedArtifact artifact = artifacts[i];
                    OmniGeneratedShaderGuid.MoveExistingCopy(artifact.OutputPath);
                    string fullOutputPath = Path.GetFullPath(artifact.OutputPath);
                    // 元の本文（LF）と注入した行（この環境の改行）が混ざった TerrainLit.shader は、Unity の ShaderImporter が
                    // 「改行が混在」と「inconsistent result」を出す。ほかの生成物と同じく、この環境の改行1種類にそろえる。
                    string content = OmniShaderGenerator.NormalizeLineEndings(artifact.Content);
                    string existing = File.Exists(fullOutputPath) ? File.ReadAllText(fullOutputPath) : null;
                    if (string.Equals(existing, content, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string directory = Path.GetDirectoryName(fullOutputPath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    string temporaryPath = fullOutputPath + token + ".tmp";
                    string backupPath = fullOutputPath + token + ".bak";
                    File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
                    pending.Add(new PendingFile(artifact.OutputPath, fullOutputPath, temporaryPath, backupPath));
                }

                for (int i = 0; i < pending.Count; i++)
                {
                    PendingFile file = pending[i];
                    if (File.Exists(file.OutputPath))
                    {
                        File.Copy(file.OutputPath, file.BackupPath, true);
                    }

                    // 本体のコピーが途中で失敗しても巻き戻せるよう、コピーの前に記録する（元が無ければ中途半端な出力を消す）。
                    published.Add(file);
                    OmniGeneratedShaderGuid.WriteMeta(file.AssetPath);
                    File.Copy(file.TemporaryPath, file.OutputPath, true);
                }

                return true;
            }
            catch (Exception exception)
            {
                for (int i = published.Count - 1; i >= 0; i--)
                {
                    PendingFile file = published[i];
                    try
                    {
                        if (File.Exists(file.BackupPath))
                        {
                            File.Copy(file.BackupPath, file.OutputPath, true);
                        }
                        else
                        {
                            File.Delete(file.OutputPath);
                            File.Delete(file.OutputPath + ".meta");
                        }
                    }
                    catch
                    {
                        // 元の例外を優先し、復旧不能なパスは呼び出し側を fail-closed にします。
                    }
                }

                error = "Terrain Shader 閉包の公開に失敗しました: " +
                    exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                for (int i = 0; i < pending.Count; i++)
                {
                    TryDelete(pending[i].TemporaryPath);
                    TryDelete(pending[i].BackupPath);
                }
            }
        }

        private static TerrainShaderClosureResult CreateFailure(
            TerrainShaderClosureStatus status,
            string fingerprint,
            IEnumerable<string> missingDependencies,
            IEnumerable<string> diagnostics)
        {
            return new TerrainShaderClosureResult(
                status,
                fingerprint,
                null,
                Array.Empty<string>(),
                ToArray(missingDependencies),
                ToArray(diagnostics),
                0);
        }

        private static string[] ToArray(IEnumerable<string> values)
        {
            if (values == null)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>();
            foreach (string value in values)
            {
                if (!string.IsNullOrEmpty(value))
                {
                    list.Add(value);
                }
            }

            return list.ToArray();
        }

        private static string ComputeSourceFingerprint(IReadOnlyDictionary<string, string> sourceByPath)
        {
            var builder = new StringBuilder();
            builder.Append(TerrainShaderClosureResult.CurrentSchemaVersion).Append('\n');
            builder.Append(PackageRoot).Append('\n');
            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                string path = s_SourceSpecs[i].SourcePath;
                builder.Append(path).Append('\n');
                builder.Append(ComputeSha256(sourceByPath[path])).Append('\n');
            }

            builder.Append(BuildTerrainSceneViewPasses(true, true));
            return ComputeSha256(builder.ToString());
        }

        private static string ComputeSha256(string text)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
                byte[] hash = sha256.ComputeHash(bytes);
                return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 生成失敗時も次回が fail-closed になるよう、掃除失敗は公開状態へ影響させません。
            }
        }

        private readonly struct SourceSpec
        {
            internal SourceSpec(string id, string sourcePath, bool requiresRadialInjection)
            {
                Id = id;
                SourcePath = sourcePath;
                RequiresRadialInjection = requiresRadialInjection;
            }

            internal string Id { get; }
            internal string SourcePath { get; }
            internal bool RequiresRadialInjection { get; }
        }

        private readonly struct StagedArtifact
        {
            internal StagedArtifact(
                string id,
                string sourcePath,
                string outputPath,
                string content,
                string sourceHash,
                int injectedPassCount,
                bool isShader)
            {
                Id = id;
                SourcePath = sourcePath;
                OutputPath = outputPath;
                Content = content;
                SourceHash = sourceHash;
                InjectedPassCount = injectedPassCount;
                IsShader = isShader;
            }

            internal string Id { get; }
            internal string SourcePath { get; }
            internal string OutputPath { get; }
            internal string Content { get; }
            internal string SourceHash { get; }
            internal int InjectedPassCount { get; }
            internal bool IsShader { get; }
        }

        private readonly struct TextEdit
        {
            internal TextEdit(int start, int length, string text)
            {
                Start = start;
                Length = length;
                Text = text;
            }

            internal int Start { get; }
            internal int Length { get; }
            internal string Text { get; }
        }

        private readonly struct PendingFile
        {
            internal PendingFile(string assetPath, string outputPath, string temporaryPath, string backupPath)
            {
                AssetPath = assetPath;
                OutputPath = outputPath;
                TemporaryPath = temporaryPath;
                BackupPath = backupPath;
            }

            internal string AssetPath { get; }
            internal string OutputPath { get; }
            internal string TemporaryPath { get; }
            internal string BackupPath { get; }
        }

    }
}
