using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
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
        public const string CurrentSchemaVersion = "omni-terrain-radial-closure-v1";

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
    /// <summary>Terrain閉包の生成先です。</summary>
    public enum TerrainClosureTarget
    {
        /// <summary>開発時の製品同梱の製造（<c>Assets/Omni/Radial</c>、HLSLは製品のルート、閉包manifestを書く）。</summary>
        Product = 0,

        /// <summary>利用者の環境の生成（<c>Assets/Radial/User</c>、HLSLは利用者のルート。対数への切替時に作る）。</summary>
        User = 1,
    }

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
        private const string GeneratedManifestPath =
            OmniGeneratedAssetPaths.ProductUniversalRenderPipelineRoot+
            "/Terrain/TerrainRadialShaderClosure.manifest.json";
        private const string PackageRoot = "Packages/com.unity.render-pipelines.universal/";

        private static readonly SourceSpec[] s_SourceSpecs =
        {
            new SourceSpec("TerrainLit", TerrainLitSourcePath, true),
            new SourceSpec("TerrainLitAdd", TerrainLitAddSourcePath, true),
            new SourceSpec("TerrainLitBase", TerrainLitBaseSourcePath, true),
            new SourceSpec("TerrainLitBasemapGen", TerrainLitBasemapGenSourcePath, false),
        };

        /// <summary>製品へ同梱するTerrain依存閉包の確定ソース一覧です。</summary>
        public static IReadOnlyList<string> ProductStandardSourcePaths =>
            new[]
            {
                TerrainLitSourcePath,
                TerrainLitAddSourcePath,
                TerrainLitBaseSourcePath,
                TerrainLitBasemapGenSourcePath,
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
            return Generate(TerrainClosureTarget.Product);
        }

        /// <summary>指定した生成先へ閉包を生成します（<see cref="Generate()"/>と同じ検証と書換え）。</summary>
        public static TerrainShaderClosureResult Generate(TerrainClosureTarget target)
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

            if (!TryBuildArtifacts(sources, target, out List<StagedArtifact> artifacts, out TerrainShaderClosureResult build))
            {
                return build;
            }

            // TerrainLitが読むpass fileのRadial版（TerrainLitPasses.hlsl等）を、閉包と同じ生成先のHLSLのルートへ用意します。
            // 製品の製造では後に続く標準Shaderの生成が作るため、利用者の環境の生成でだけここで作ります。
            if (target == TerrainClosureTarget.User &&
                !OmniShaderGenerator.EnsurePassFileSidecarsFor(RadialPipelineProfile.UniversalUser, out string sidecarError))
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
            return BuildInMemoryForTests(sourceByPath, TerrainClosureTarget.Product, out outputByPath);
        }

        /// <summary>指定した生成先の閉包を、ディスクへ書き込まずに構築します。</summary>
        internal static TerrainShaderClosureResult BuildInMemoryForTests(
            IReadOnlyDictionary<string, string> sourceByPath,
            TerrainClosureTarget target,
            out Dictionary<string, string> outputByPath)
        {
            outputByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!TryBuildArtifacts(sourceByPath, target, out List<StagedArtifact> artifacts, out TerrainShaderClosureResult result))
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

        /// <summary>生成先ごとの出力パスです。</summary>
        internal static string GetOutputPath(string sourcePath, TerrainClosureTarget target)
        {
            return target == TerrainClosureTarget.Product
                ? OmniShaderGenerator.GetProductStandardOutputPath(sourcePath)
                : RadialMaterialConverter.GetOmniOutputPath(sourcePath);
        }

        private static bool TryBuildArtifacts(
            IReadOnlyDictionary<string, string> sourceByPath,
            TerrainClosureTarget target,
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
                { NativeTerrainPickingReference, generatedNames[TerrainLitSourcePath] + "/ScenePickingPass" },
                { NativeTerrainSelectionReference, generatedNames[TerrainLitSourcePath] + "/SceneSelectionPass" },
            };

            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                SourceSpec spec = s_SourceSpecs[i];
                string source = sourceByPath[spec.SourcePath];
                OmniShaderPatcher.PatchResult patch = OmniShaderGenerator.PatchText(
                    source, spec.SourcePath,
                    target == TerrainClosureTarget.Product
                        ? RadialPipelineProfile.Universal
                        : RadialPipelineProfile.UniversalUser);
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

                string patched = patch.Text;
                if (string.Equals(spec.SourcePath, TerrainLitSourcePath, StringComparison.Ordinal))
                {
                    if (!TryEnsureTerrainSceneViewPasses(patched, out patched, out string passError))
                    {
                        diagnostics.Add(spec.SourcePath + ": " + passError);
                        result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                        return false;
                    }

                    // TerrainLit 自身が生成済み ScenePickingPass を持つため、自分自身への
                    // UsePass は Unity の FallBack chain エラーになります。Native の UsePass を
                    // 削除し、同一 SubShader 内のローカル pass を唯一の Picking 実装にします。
                    if (!TryRemoveUsePassReference(
                            patched,
                            NativeTerrainPickingReference,
                            out string withoutNativePicking))
                    {
                        diagnostics.Add(spec.SourcePath + ": Native Terrain Picking UsePass が見つかりません。");
                        result = CreateFailure(TerrainShaderClosureStatus.PatchFailed, fingerprint, missing, diagnostics);
                        return false;
                    }

                    patched = withoutNativePicking;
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

                artifacts.Add(new StagedArtifact(
                    spec.Id,
                    spec.SourcePath,
                    GetOutputPath(spec.SourcePath, target),
                    rewritten,
                    ComputeSha256(source),
                    patch.InjectedCount,
                    true));
            }

            string terrainLitOutputPath = GetOutputPath(TerrainLitSourcePath, target);
            // 閉包manifestは製品の製造の記録です。利用者の環境の生成は書きません（生成物のGUIDはGenerated.manifest.jsonが保つ）。
            if (target == TerrainClosureTarget.Product)
            {
                string manifest = BuildManifest(fingerprint, artifacts);
                artifacts.Add(new StagedArtifact(
                    "manifest",
                    null,
                    GeneratedManifestPath,
                    manifest,
                    null,
                    0,
                    false));
            }

            string[] generatedPaths = new string[s_SourceSpecs.Length];
            for (int i = 0; i < s_SourceSpecs.Length; i++)
            {
                generatedPaths[i] = GetOutputPath(s_SourceSpecs[i].SourcePath, target);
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

            if (string.Equals(sourcePath, TerrainLitBaseSourcePath, StringComparison.Ordinal))
            {
                return new[]
                {
                    NativeTerrainPickingReference,
                    NativeTerrainSelectionReference,
                };
            }

            return Array.Empty<string>();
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
            #include ""Assets/Omni/Runtime/Sharders/RadialInject.hlsl""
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
            #include ""Assets/Omni/Runtime/Sharders/RadialInject.hlsl""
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

            return builder.ToString();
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
        /// 同一 Shader を参照してしまう TerrainLit の native Picking UsePass だけを削除します。
        /// 文字列置換ではなく ShaderLab 字句解析を使い、コメント・HLSL 本文は変更しません。
        /// </summary>
        private static bool TryRemoveUsePassReference(
            string source,
            string reference,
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
                rewritten = source.Remove(start, length);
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
                    string fullOutputPath = Path.GetFullPath(artifact.OutputPath);
                    string existing = File.Exists(fullOutputPath) ? File.ReadAllText(fullOutputPath) : null;
                    if (string.Equals(existing, artifact.Content, StringComparison.Ordinal))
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
                    File.WriteAllText(temporaryPath, artifact.Content, new UTF8Encoding(false));
                    pending.Add(new PendingFile(fullOutputPath, temporaryPath, backupPath));
                }

                for (int i = 0; i < pending.Count; i++)
                {
                    PendingFile file = pending[i];
                    if (File.Exists(file.OutputPath))
                    {
                        File.Copy(file.OutputPath, file.BackupPath, true);
                    }

                    File.Copy(file.TemporaryPath, file.OutputPath, true);
                    published.Add(file);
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
                        else if (File.Exists(file.OutputPath))
                        {
                            File.Delete(file.OutputPath);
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

        private static string BuildManifest(string sourceFingerprint, List<StagedArtifact> artifacts)
        {
            var entries = new List<TerrainClosureManifestEntry>();
            for (int i = 0; i < artifacts.Count; i++)
            {
                StagedArtifact artifact = artifacts[i];
                if (!artifact.IsShader)
                {
                    continue;
                }

                entries.Add(new TerrainClosureManifestEntry
                {
                    id = artifact.Id,
                    sourcePath = artifact.SourcePath,
                    sourceHash = artifact.SourceHash,
                    generatedPath = artifact.OutputPath,
                    generatedShaderName = GetGeneratedShaderNameForSource(artifact.SourcePath),
                    injectedPassCount = artifact.InjectedPassCount,
                });
            }

            var manifest = new TerrainClosureManifest
            {
                schemaVersion = TerrainShaderClosureResult.CurrentSchemaVersion,
                sourceFingerprint = sourceFingerprint,
                urpPackageId = TryReadUrpPackageId(),
                entries = entries.ToArray(),
            };
            return JsonUtility.ToJson(manifest, true) + "\n";
        }

        /// <summary>
        /// PackageInfo API の実装差異に依存せず、実際に変換対象として読んだ
        /// URP package.json からパッケージ識別子を復元する。
        /// </summary>
        private static string TryReadUrpPackageId()
        {
            try
            {
                string terrainLitFullPath = UnityAssetPathResolver.GetFullPath(TerrainLitSourcePath);
                if (string.IsNullOrEmpty(terrainLitFullPath))
                {
                    return null;
                }

                string packageDirectory = Directory.GetParent(terrainLitFullPath)?.Parent?.Parent?.FullName;
                if (string.IsNullOrEmpty(packageDirectory))
                {
                    return null;
                }

                string packageJsonPath = Path.Combine(packageDirectory, "package.json");
                if (!File.Exists(packageJsonPath))
                {
                    return null;
                }

                TerrainPackageManifest package = JsonUtility.FromJson<TerrainPackageManifest>(
                    File.ReadAllText(packageJsonPath));
                if (package == null || string.IsNullOrEmpty(package.name) ||
                    string.IsNullOrEmpty(package.version))
                {
                    return null;
                }

                return package.name + "@" + package.version;
            }
            catch
            {
                return null;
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
            internal PendingFile(string outputPath, string temporaryPath, string backupPath)
            {
                OutputPath = outputPath;
                TemporaryPath = temporaryPath;
                BackupPath = backupPath;
            }

            internal string OutputPath { get; }
            internal string TemporaryPath { get; }
            internal string BackupPath { get; }
        }

        [Serializable]
        private sealed class TerrainPackageManifest
        {
            public string name = string.Empty;
            public string version = string.Empty;
        }

        [Serializable]
        private sealed class TerrainClosureManifest
        {
            public string schemaVersion;
            public string sourceFingerprint;
            public string urpPackageId;
            public TerrainClosureManifestEntry[] entries;
        }

        [Serializable]
        private sealed class TerrainClosureManifestEntry
        {
            public string id;
            public string sourcePath;
            public string sourceHash;
            public string generatedPath;
            public string generatedShaderName;
            public int injectedPassCount;
        }
    }
}
