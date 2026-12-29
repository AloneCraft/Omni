using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    internal sealed class StandardBrgShaderGenerator : Omni.Editor.BatchRendering.IStandardBrgShaderGenerator
    {
        public bool TryGenerate(string source, string name, out string text, out string reason) =>
            OmniShaderGenerator.TryGenerateStandardBrgShader(source, name, out text, out reason);
    }

    /// <summary>
    /// 元シェーダーを<b>そのまま複製し、テキストで最小限だけパッチ</b>して Radial 対応版を生成します。
    /// <para>
    /// さらに昔の実装は HLSL ブロックを正規表現で抽出して別ファイルへ出し、シェーダー本体を
    /// 組み立て直していました。その方式は <c>Blend [_SrcBlend][_DstBlend]</c> のような SubShader
    /// レベルのレンダーステート、Pass の <c>Name</c> / <c>LightMode</c> タグ、相対 include を
    /// 落としてしまい、生成物が壊れます。複製＋パッチなら原文の構造がそのまま残るため、
    /// これらの取りこぼしが原理的に発生しません。
    /// </para>
    /// <para>
    /// パッチの当て方は<b>正規表現から構文解析へ移行済み</b>です。ShaderLab の構造は
    /// <see cref="ShaderLabParser"/> が、頂点フックの挿入位置は
    /// <see cref="Omni.Editor.Manager.Hlsl.HlslIncludeGraph"/> が決めます。
    /// なぜ HLSL パーサーを導入しないのか、その前提が崩れる条件、対応できないシェーダーが
    /// 出たときの手順は <see cref="OmniShaderPatcher"/> の冒頭コメントにまとめてあります。
    /// <b>ここに正規表現を足して個別対応しないでください。</b>
    /// </para>
    /// </summary>
    public static class OmniShaderGenerator
    {
        /// <summary>確認済みの生成パスに対し、同じ GUID を使って必要な更新だけを行います。</summary>
        internal static bool TryUpdateGeneratedShader(string source, out string reason)
        {
            reason = null;
            if (!IsGeneratedShaderStale(source, out _)) return true;

            string output = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(source);
            string guid = AssetDatabase.AssetPathToGUID(output);
            if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsOpenForEdit(output) ||
                !string.Equals(Omni.Converter.RadialSourceResolver.ResolveGeneratedAssetSourcePath(output),
                    source, StringComparison.OrdinalIgnoreCase))
            {
                reason = OmniL10n.Tr("The existing generated Shader could not be verified as writable and owned by Omni.");
                return false;
            }

            Omni.Converter.RadialMaterialPreparationService.ClearShaderGenerationFailure();
            string generated = Generate(source);
            if (string.Equals(generated, output, StringComparison.OrdinalIgnoreCase) &&
                AssetDatabase.AssetPathToGUID(output) == guid)
                return true;

            if (!Omni.Converter.RadialMaterialPreparationService.TryGetShaderGenerationFailure(source, out reason))
                reason = OmniL10n.Tr("The generated Shader could not be updated at its existing asset path.");
            return false;
        }

        /// <summary>
        /// 元Shaderの対数版を生成し、生成先のパスを返します（変換できなければnull）。保証表の対象の元は、判定を記録する門
        /// （<see cref="OmniConversionGuarantee.RunGuarded"/>）を通します。自作Shaderはそのまま変換します。
        /// </summary>
        public static string Generate(string shaderPath)
        {
            if (!string.IsNullOrEmpty(shaderPath) && TryUseProfileShader(shaderPath, out string installed))
                return installed;
            // SSAOの変換器はGenerateSsaoで、この入口はHidden Shaderとして生成しません。門を通すと変換不能と記録してしまうため、
            // 判定はGenerateSsaoだけが作ります。
            // 分類（TryClassify）と同じく区切りを揃えて比べます。揃えないと、区切りの違う同じ元が門を通って変換不能と記録されます。
            if (shaderPath != null &&
                string.Equals(shaderPath.Replace('\\', '/'), SsaoShaderSourcePath, StringComparison.OrdinalIgnoreCase))
                return GenerateUnguarded(shaderPath);
            return OmniConversionGuarantee.RunGuarded(shaderPath, GenerateUnguarded);
        }

        private static string GenerateUnguarded(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return null;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath))
            {
                // 対象外は Console へ出しません（一括の生成でも通るため）。切替の理由にだけ渡します。
                return Skip(shaderPath, OmniL10n.Tr(
                    "Omni does not convert this Shader: it is an Omni-generated Shader, a Shader in the Omni package, or an asset " +
                    "owned by another tool. Path={0}",
                    shaderPath));
            }

            // URPのTerrainLitは、Add／Base／Basemap GenのHidden Shaderを名前で参照する閉包です。1本ずつ複製すると
            // 参照先が元のURPのままになるため、閉包の生成器で4本をまとめて利用者の環境へ作ります。
            if (OmniTerrainShaderClosureGenerator.IsTerrainClosureSource(shaderPath))
            {
                TerrainShaderClosureResult closure =
                    OmniTerrainShaderClosureGenerator.Generate();
                if (!closure.IsReady)
                {
                    return Fail(shaderPath, "[OmniShaderGen] Terrain Shader closure: " +
                        string.Join(" / ", closure.Diagnostics));
                }

                RadialGlobalRenderSystem.MarkDirty();
                return OmniTerrainShaderClosureGenerator.GetOutputPath(shaderPath);
            }

            // 小物（Vertex Lit）のShaderは名前がHidden/で、照明の位置を別ファイルが計算します。専用の入口で作ります。
            if (string.Equals(shaderPath.Replace('\\', '/'), Omni.Converter.OmniStandardUrpSources.TerrainDetailLit,
                    StringComparison.OrdinalIgnoreCase))
                return GenerateTerrainDetailLit(Omni.Converter.OmniStandardUrpSources.TerrainDetailLit);

            bool isShaderGraph =
                shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            if (!isShaderGraph &&
                !shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return Fail(shaderPath, OmniL10n.Tr(
                    "[OmniShaderGen] Built-in Render Pipeline or non-source Shader cannot be converted. Path={0}",
                    shaderPath));
            }

            // 内部用Hidden/の除外は入口で行い、実証済みの利用者object passだけを例外とします。以前は「SRP全生成」だけがこれを呼んでいたため、
            // 統合切替・Stale再生成・マテリアル生成経由から
            // ポストプロセス等の内部シェーダーが素通りして変換されていました。実害として
            // Hidden/Universal Render Pipeline/CameraMotionBlur の生成物へ ScenePickingPass が
            // 注入され、シェーダースコープの HLSLINCLUDE にある #pragma fragment FragCMB が
            // 追記パスへも継承されて「Did not find shader kernel 'FragCMB'」で常時エラーに
            // なっていました。フルスクリーンのポストエフェクトにピッキングパスは無意味です。
            if (ShouldSkipHiddenShader(shaderPath))
            {
                return Skip(shaderPath, OmniL10n.Tr(
                    "Omni does not convert internal Hidden/ utility Shaders without a verified user object pass. Path={0}", shaderPath));
            }

            string generatedPath = isShaderGraph
                ? CopyShaderGraph(shaderPath)
                : GenerateWrapper(
                    shaderPath,
                    Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(shaderPath),
                    RadialPipelineProfile.Universal);
            if (!string.IsNullOrEmpty(generatedPath))
            {
                // 既存Shaderを同じGUIDで上書きした場合も、RendererのRadial互換分類を更新します。
                RadialGlobalRenderSystem.MarkDirty();
            }

            return generatedPath;
        }

        private const string TerrainDetailLitPassesPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitPasses.hlsl";

        private static string GenerateTerrainDetailLit(string shaderPath)
        {
            try
            {
                string source = File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(shaderPath));
                const string passName = "Name \"TerrainDetailVertex\"\n";
                source = source.Replace("\r\n", "\n");
                if (CountOccurrences(source, passName) != 1)
                    return Fail(shaderPath, "[OmniShaderGen] The TerrainDetailLit shader shape differs; generation failed closed.");
                // 標準の色を描くPassには LightMode がありません。変換器が Forward の処理と分かるように足します。
                source = source.Replace(passName, passName + "            Tags { \"LightMode\" = \"UniversalForward\" }\n");

                ShaderConversionResult result = PatchForGeneration(source, shaderPath);
                var include = new System.Text.RegularExpressions.Regex(
                    "^(?<directive>[ \\t]*#include[ \\t]+)\"[^\"\\n]*/TerrainDetailLitPasses\\.hlsl\"",
                    System.Text.RegularExpressions.RegexOptions.Multiline);
                Hlsl.HlslRewriteRules.RuleResult passes = Hlsl.HlslTerrainDetailRewrite.Apply(File.ReadAllText(
                    Omni.Converter.UnityAssetPathResolver.GetFullPath(TerrainDetailLitPassesPath)));
                // 深度の方式ごとに SubShader が 2 組できるので、読み込みの行は複数あります。全部を替えます。
                if (passes.Failed || include.Matches(result.Text ?? string.Empty).Count == 0)
                    return Fail(shaderPath, "[OmniShaderGen] " + (passes.FailureReason ??
                        "The TerrainDetailLit include shape differs; generation failed closed."));

                // 照明の検査は、直した後の内容を見ます。直す前の Pass のファイルは、物理の位置を渡していないためです。
                string hlslPath = HlslSidecarMaterializer.DestinationPathFor(TerrainDetailLitPassesPath);
                result.Text = include.Replace(result.Text, "${directive}\"" + hlslPath + "\"");
                result.NestedIncludeSidecars.Add(new KeyValuePair<string, string>(hlslPath, passes.Text));
                if (!OmniShaderPipelineValidator.TryValidateContract(source, shaderPath, result, out string validationError))
                    return Fail(shaderPath, "[OmniShaderGen] " + validationError);

                if (!EnsurePassFileSidecars(RadialPipelineProfile.Universal, RequiredPassFileReferences(result), out string sidecarError))
                    return Fail(shaderPath, "[OmniShaderGen] " + sidecarError);
                foreach (KeyValuePair<string, string> nested in result.NestedIncludeSidecars)
                {
                    EnsureDir(nested.Key);
                    if (WriteGeneratedText(nested.Key, nested.Value))
                        AssetDatabase.ImportAsset(nested.Key, ImportAssetOptions.ForceUpdate);
                }

                string output = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(shaderPath);
                EnsureDir(output);
                if (WriteGeneratedText(output, result.Text))
                    AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceUpdate);

                RadialGlobalRenderSystem.MarkDirty();
                return output;
            }
            catch (Exception exception)
            {
                return Fail(shaderPath, "[OmniShaderGen] TerrainDetailLit generation failed: " + exception,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        public const string SsaoShaderSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";
        public const string SsaoShaderName =
            "Hidden/Omni/Radial Screen Space Ambient Occlusion";

        public static string SsaoShaderOutputPath =>
            Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(SsaoShaderSourcePath);

        public static string SsaoHlslOutputPath =>
            HlslSidecarMaterializer.DestinationPathFor(
                HlslSsaoFamilyRewrite.SourcePath);

        /// <summary>
        /// URP SSAOだけをfullscreen専用のRadial sidecarへ接続して、利用者の環境へ生成します。
        /// 汎用patcherを通さないため、Pickingやobject vertex hookは注入しません。
        /// 呼ばれるのは、対数への切替で<see cref="Omni.Editor.Build.OmniSsaoResourceAdapter"/>が接続するときだけです。
        /// </summary>
        public static string GenerateSsao()
        {
            if (TryUseProfileShader(SsaoShaderSourcePath, out string installed)) return installed;
            return OmniConversionGuarantee.RunGuarded(SsaoShaderSourcePath, _ => GenerateSsaoUnguarded());
        }

        private static string GenerateSsaoUnguarded()
        {
            const string sourceShaderName =
                "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion";
            const string sourceInclude =
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl\"";
            try
            {
                string source = File.ReadAllText(
                    Omni.Converter.UnityAssetPathResolver.GetFullPath(
                        SsaoShaderSourcePath));
                if (CountOccurrences(source, "Shader \"" + sourceShaderName + "\"") != 1 ||
                    CountOccurrences(source, sourceInclude) != 11)
                {
                    Debug.LogError(OmniL10n.Tr(
                        "[OmniShaderGen] The SSAO shader shape differs from rule {0}; generation failed closed.",
                        OmniConversionRuleRegistry.UrpRuleId));
                    return null;
                }

                HlslSidecarMaterializer.MaterializeResult sidecar =
                    HlslSidecarMaterializer.MaterializeRadialSsao(
                        HlslSsaoFamilyRewrite.SourcePath,
                        new UnityShaderFileSystem(), annotate: true);
                if (sidecar.Failed)
                {
                    Debug.LogError("[OmniShaderGen] " + sidecar.FailureReason);
                    return null;
                }

                string shaderText = source
                    .Replace(
                        "Shader \"" + sourceShaderName + "\"",
                        "Shader \"" + SsaoShaderName + "\"")
                    .Replace(
                        sourceInclude,
                        "#include \"" + SsaoHlslOutputPath + "\"");
                if (CountOccurrences(
                        shaderText,
                        "#include \"" + SsaoHlslOutputPath + "\"") != 11)
                {
                    Debug.LogError(
                        "[OmniShaderGen] SSAO sidecar include replacement count changed.");
                    return null;
                }

                EnsureDir(SsaoHlslOutputPath);
                EnsureDir(SsaoShaderOutputPath);
                var annotations = new ShaderConversionAnnotations(source);
                annotations.Track(shaderText, "0.1.0", "Use the converted ambient occlusion shader and its physical reconstruction include.");
                if (WriteGeneratedText(SsaoHlslOutputPath, sidecar.Output))
                {
                    AssetDatabase.ImportAsset(
                        SsaoHlslOutputPath,
                        ImportAssetOptions.ForceUpdate);
                }
                if (WriteGeneratedText(SsaoShaderOutputPath, annotations.Render()))
                {
                    AssetDatabase.ImportAsset(
                        SsaoShaderOutputPath,
                        ImportAssetOptions.ForceUpdate);
                }

                RadialGlobalRenderSystem.MarkDirty();
                return SsaoShaderOutputPath;
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[OmniShaderGen] SSAO generation failed: " + exception);
                return null;
            }
        }

        public const string ScreenSpaceShadowsShaderSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceShadows.shader";
        public const string ScreenSpaceShadowsShaderName =
            "Hidden/Omni/Radial Screen Space Shadows";

        public static string ScreenSpaceShadowsShaderOutputPath =>
            Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(ScreenSpaceShadowsShaderSourcePath);

        /// <summary>
        /// URP ScreenSpaceShadowsだけをRadial対応版へ複製して、利用者の環境へ生成します。元のShaderは深度バッファから
        /// ワールド位置を復元して物理座標のシャドウマップを引きますが、Radialの深度は歪めた位置の深度なので影が消えます。
        /// 復元の1行だけを<c>RadialScreenSpaceShadows.hlsl</c>の関数へ置き換えます（汎用patcherは通さないので、
        /// Pickingやobject vertex hookは注入しません）。URPの原本の形が変わったときは、部分適用せずFail Closedします。
        /// 呼ばれるのは、対数への切替で<see cref="Omni.Editor.Build.OmniScreenSpaceShadowsAdapter"/>が接続するときだけです。
        /// </summary>
        public static string GenerateScreenSpaceShadows()
        {
            if (TryUseProfileShader(ScreenSpaceShadowsShaderSourcePath, out string installed)) return installed;
            return OmniConversionGuarantee.RunGuarded(
                ScreenSpaceShadowsShaderSourcePath, _ => GenerateScreenSpaceShadowsUnguarded());
        }

        /// <summary>
        /// URP ScreenSpaceShadows.shader の本文を、Radial対応版の本文へ書き換えます。置き換える3か所（Shader名、
        /// DeclareDepthTexture の include、ワールド位置の復元の1行）は、それぞれちょうど1回だけ現れなければなりません。
        /// 1つでも違えば、部分適用せず false を返します（Fail Closed）。
        /// </summary>
        internal static bool TryRewriteScreenSpaceShadows(string source, string radialInclude, out string text)
        {
            const string sourceShaderName = "Hidden/Universal Render Pipeline/ScreenSpaceShadows";
            const string depthInclude =
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl\"";
            const string worldPositionCall =
                "ComputeWorldSpacePosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)";
            const string radialWorldPositionCall =
                "OmniRadialScreenShadowsWorldPosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)";
            text = null;
            if (string.IsNullOrEmpty(source) ||
                CountOccurrences(source, "Shader \"" + sourceShaderName + "\"") != 1 ||
                CountOccurrences(source, depthInclude) != 1 ||
                CountOccurrences(source, worldPositionCall) != 1)
            {
                return false;
            }

            string rewritten = source
                .Replace(
                    "Shader \"" + sourceShaderName + "\"",
                    "Shader \"" + ScreenSpaceShadowsShaderName + "\"")
                .Replace(depthInclude, depthInclude + "\n        " + radialInclude)
                .Replace(worldPositionCall, radialWorldPositionCall);
            if (CountOccurrences(rewritten, radialInclude) != 1 ||
                CountOccurrences(rewritten, radialWorldPositionCall) != 1)
            {
                return false;
            }

            text = rewritten;
            return true;
        }

        private static string GenerateScreenSpaceShadowsUnguarded()
        {
            string radialInclude =
                "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialScreenSpaceShadows.hlsl") + "\"";
            try
            {
                string source = File.ReadAllText(
                    Omni.Converter.UnityAssetPathResolver.GetFullPath(
                        ScreenSpaceShadowsShaderSourcePath));
                if (!TryRewriteScreenSpaceShadows(source, radialInclude, out string shaderText))
                {
                    Debug.LogError(
                        "[OmniShaderGen] The ScreenSpaceShadows shader shape differs from rule " +
                        OmniConversionRuleRegistry.UrpRuleId + "; generation failed closed.");
                    return null;
                }

                EnsureDir(ScreenSpaceShadowsShaderOutputPath);
                var annotations = new ShaderConversionAnnotations(source);
                annotations.Track(shaderText, "0.1.0",
                    "Reconstruct the physical position used to sample screen-space shadows.");
                if (WriteGeneratedText(ScreenSpaceShadowsShaderOutputPath, annotations.Render()))
                {
                    AssetDatabase.ImportAsset(
                        ScreenSpaceShadowsShaderOutputPath,
                        ImportAssetOptions.ForceUpdate);
                }

                RadialGlobalRenderSystem.MarkDirty();
                return ScreenSpaceShadowsShaderOutputPath;
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[OmniShaderGen] ScreenSpaceShadows generation failed: " + exception);
                return null;
            }
        }
        /// <summary>
        /// ディスク上の生成シェーダーが、<b>現在の</b>パッチャの出力と食い違っていないかを返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 生成物は <c>Assets/Radial/</c>（gitignore 対象のローカル生成物）にあり、
        /// パッチャや注入先 HLSL を改良しても<b>自動では作り直されません</b>。
        /// 2026-08 の「対数表示オブジェクトがクリックで選択できない」不具合は、
        /// <c>ScenePickingPass</c> の合成を実装したのに生成物が古いまま残っていたことが原因で、
        /// 症状だけを見て3回別の原因を疑うという回り道をしました。そのときの恒久対策がこれです。
        /// </para>
        /// <para>
        /// 判定はバージョン印の埋め込みではなく<b>パッチャを実際に走らせて全文比較する</b>方式です。
        /// 印を上げ忘れるというヒューマンエラーが上記バグの本質だったため、記録に頼らず
        /// 常に真の答えが出る形にしています。比較は <see cref="WriteGeneratedText"/> と同じ
        /// <see cref="NormalizeLineEndings"/> ＋ 完全一致で、書き込み判定と食い違いません。
        /// </para>
        /// <para>
        /// <c>.shadergraph</c> も同じ方式です。元の Graph を今の変換器で変換した結果と、写しを比べます
        /// （<see cref="Omni.Converter.RadialMaterialConverter.IsShaderGraphCopyCurrent"/>）。
        /// 呼び出し側はソース1本ぶんの変換を行うので、数百本を一度に問い合わせる用途には向きません。
        /// </para>
        /// </remarks>
        /// <param name="shaderPath">元シェーダーの論理パス（<c>.shader</c> か <c>.shadergraph</c>）。</param>
        /// <param name="reason">陳腐化の理由（人間向け）。最新なら null。</param>
        /// <returns>作り直しが必要なら true。</returns>
        public static bool IsGeneratedShaderStale(string shaderPath, out string reason)
        {
            reason = null;

            if (string.IsNullOrEmpty(shaderPath)) return false;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath)) return false;
            if (shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return IsShaderGraphCopyStale(shaderPath, out reason);
            if (!shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return false;

            // 生成器が生成しない対象を「更新が必要」に数えると、一覧に永久に居座り、
            // 統合切替を実行しても準備が完了しない状態になります。
            if (ShouldSkipHiddenShader(shaderPath)) return false;

            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(shaderPath);

            try
            {
                string dstFull = Path.GetFullPath(dstPath);
                if (!File.Exists(dstFull))
                {
                    reason = OmniL10n.Tr("No generated output.");
                    return true;
                }

                string source = File.ReadAllText(Path.GetFullPath(shaderPath));
                ShaderConversionResult result = PatchForGeneration(source, shaderPath);

                // 以前の検査を通って残っている写しは、本文が同じでも使い回しません。生成し直すと、断る理由が出ます。
                if (!OmniShaderPipelineValidator.TryValidateContract(source, shaderPath, result, out reason))
                    return true;

                if (IsPassFileSidecarStale(
                        RequiredPassFileReferences(result),
                        RadialPipelineProfile.Universal,
                        out string sidecarReason))
                {
                    reason = sidecarReason;
                    return true;
                }

                foreach (KeyValuePair<string, string> nested in result.NestedIncludeSidecars)
                {
                    if (!IsGeneratedTextUpToDate(Path.GetFullPath(nested.Key), nested.Value))
                    {
                        reason = OmniL10n.Tr("Nested include sidecar is missing or stale: {0}", nested.Key);
                        return true;
                    }
                }

                if (IsGeneratedTextUpToDate(dstFull, result.Text)) return false;

                reason = OmniL10n.Tr(
                    "Does not match the patcher's current output (the generation template has been updated).");
                return true;
            }
            catch (Exception ex)
            {
                // 読めない・壊れている場合は「作り直すべき」に倒します。
                reason = OmniL10n.Tr("Could not inspect the generated output: {0}", ex.GetType().Name);
                return true;
            }
        }

        private static bool IsShaderGraphCopyStale(string shaderGraphPath, out string reason)
        {
            reason = null;
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(shaderGraphPath);
            // 同梱の対数版は変換器で作り直さないので、中身を比べません（Generate と同じ順序）。
            if (UrpProfileActivation.TryUseOwnedShader(dstPath, out _, out _)) return false;
            try
            {
                if (!File.Exists(Path.GetFullPath(dstPath)))
                {
                    reason = OmniL10n.Tr("No generated output.");
                    return true;
                }

                if (Omni.Converter.RadialMaterialConverter.IsShaderGraphCopyCurrent(
                        shaderGraphPath, dstPath, GetShaderGraphCopyCategory(shaderGraphPath)))
                    return false;

                reason = OmniL10n.Tr(
                    "Does not match the logarithmic version made from the current Shader Graph (the original or the converter has changed).");
                return true;
            }
            catch (Exception ex)
            {
                // 読めない・変換できない場合は「作り直すべき」に倒します。作り直しが、断る理由を出します。
                reason = OmniL10n.Tr("Could not inspect the generated output: {0}", ex.GetType().Name);
                return true;
            }
        }

        /// <summary>
        /// 内部用Hidden Shaderを生成しない境界です。利用者AssetsのShaderは、既存の構文解析と
        /// include閉包でURPのobject passへの注入を実証できる場合だけ通常の生成へ渡します。
        /// Packageの内部Shaderと、object注入の無いfullscreen/utilityは従来どおり除外します。
        /// </summary>
        public static bool ShouldSkipHiddenShader(string shaderPath)
        {
            if (!IsHiddenShader(shaderPath)) return false;
            if (string.IsNullOrEmpty(shaderPath) ||
                !shaderPath.Replace('\\', '/').StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                string source = File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(shaderPath));
                ShaderConversionResult patched = PatchForGeneration(source, shaderPath);
                if (!patched.Parsed || patched.InjectedCount == 0 || patched.LightingContractFailed) return true;
                foreach (ShaderPassDiagnostic diagnostic in patched.Diagnostics)
                {
                    if (diagnostic.IsNoteworthy) return true;
                }
                return !OmniShaderPipelineValidator.TryValidateContract(source, shaderPath, patched, out _);
            }
            catch
            {
                // 判定できない内部Shaderを推測で変換しない。
                return true;
            }
        }

        /// <summary>宣言名がHidden/かを返す。生成の適格性はShouldSkipHiddenShaderが構文と閉包で判定する。</summary>
        public static bool IsHiddenShader(string shaderPath)
        {
            try
            {
                string text = File.ReadAllText(Path.GetFullPath(shaderPath));
                string name = ReadDeclaredShaderName(text);
                return name != null &&
                       name.TrimStart().StartsWith("Hidden/", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 宣言名（<c>Shader "…"</c>）を返します。字句解析を通すので、コメントアウトされた
        /// 宣言や文字列中の <c>Shader</c> に釣られません。
        /// </summary>
        internal static string ReadDeclaredShaderName(string text)
        {
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(text);
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (tokens[i].IsWord(text, "Shader") &&
                    tokens[i + 1].Kind == ShaderLabTokenKind.String)
                {
                    return tokens[i + 1].StringValue.Of(text);
                }
            }
            return null;
        }

        // ── ShaderGraph ─────────────────────────────────────

        internal static string GenerateShaderGraphForTests(
            string srcPath,string destinationPath)
        {
            return CopyShaderGraph(srcPath,destinationPath);
        }

        private static string CopyShaderGraph(
            string srcPath,string destinationPath=null)
        {
            if (!OmniShaderPipelineValidator.TryValidatePath(srcPath, out string validationError))
            {
                return Fail(srcPath, "[OmniShaderGen] " + validationError);
            }

            string dstPath = string.IsNullOrEmpty(destinationPath)
                ? Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath)
                : destinationPath;
            string category = GetShaderGraphCopyCategory(srcPath);
            // ManagerとMaterial変換で、import成功判定と失敗時のGUID復旧を二重実装しません。
            string converted = Omni.Converter.RadialMaterialConverter.ConvertShaderGraphToPath(
                srcPath, dstPath, out string failureReason, graphCategory: category);
            if (converted == null)
            {
                // 失敗の Console 出力は変換器が済ませています。ここは Fail にせず Skip で理由だけを記録し、二重に出しません。
                // 理由は Material の切替と、自作 Shader の AI 依頼の判定（OmniCustomShaderJudge の G2）が読みます。
                return Skip(srcPath, failureReason ?? OmniL10n.Tr(
                    "ShaderGraph conversion failed. Path={0}", srcPath));
            }

            return converted;
        }

        /// <summary>
        /// 写しのShader名の分類です。nullなら元のGraphの分類のままです。URP既定のDecal Graphだけは、URP原本
        /// （Shader Graphs/Decal）と別名の分類へ置きます（同名のShaderが並ぶと、名前で探す経路がURP原本を拾い得るため）。
        /// </summary>
        private static string GetShaderGraphCopyCategory(string srcPath)
        {
            return string.Equals(
                    srcPath, Omni.Converter.OmniStandardUrpSources.DecalGraph, StringComparison.OrdinalIgnoreCase)
                ? GetStandardShaderGraphCategory(srcPath)
                : null;
        }

        /// <summary>標準URP Graphの生成物の分類です。Shader名は「分類/ファイル名」になります。</summary>
        internal static string GetStandardShaderGraphCategory(string shaderGraphPath)
        {
            string uniqueName = GetUniqueShaderName(shaderGraphPath);
            int slash = uniqueName.LastIndexOf('/');
            return slash < 0 ? "Omni/Radial" : "Omni/Radial/" + uniqueName.Substring(0, slash);
        }

        // ── 手書き .shader の複製＋パッチ ────────────────────

        private static string GenerateWrapper(
            string srcPath,
            string dstPath,
            RadialPipelineProfile profile)
        {
            try
            {
                string text = File.ReadAllText(
                    Omni.Converter.UnityAssetPathResolver.GetFullPath(srcPath));

                ShaderConversionResult result = PatchForGeneration(text, srcPath);
                if (!OmniShaderPipelineValidator.TryValidateContract(
                        text, srcPath, result, out string validationError))
                {
                    return Fail(srcPath, "[OmniShaderGen] " + validationError);
                }

                if (!EnsurePassFileSidecars(profile, RequiredPassFileReferences(result), out string sidecarError))
                    return Fail(srcPath, "[OmniShaderGen] " + sidecarError);

                ReportDiagnostics(srcPath, result);
                foreach (KeyValuePair<string, string> nested in result.NestedIncludeSidecars)
                {
                    EnsureDir(nested.Key);
                    if (WriteGeneratedText(nested.Key, nested.Value))
                    {
                        AssetDatabase.ImportAsset(nested.Key, ImportAssetOptions.ForceUpdate);
                    }
                }

                EnsureDir(dstPath);

                if (WriteGeneratedText(dstPath, result.Text))
                {
                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                }

                return dstPath;
            }
            catch (Exception ex)
            {
                return Fail(
                    srcPath,
                    OmniL10n.Tr("[OmniShaderGen] Wrapper generation failed: {0}\n{1}", srcPath, ex),
                    ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// 生成の失敗を Console へ出し、Material の切替の理由（<see cref="Omni.Converter.RadialMaterialPreparationService"/>）にも
        /// 同じ理由を渡して null を返します。生成器の戻り値はパスだけなので、渡さないと切替の理由が「生成に失敗」だけになり、
        /// 利用者は原因と直し方を Console で探すしかありません。
        /// </summary>
        private static string Fail(string shaderPath, string loggedMessage, string reason = null)
        {
            Debug.LogError(loggedMessage);
            const string prefix = "[OmniShaderGen] ";
            string recorded = reason ?? (loggedMessage.StartsWith(prefix, StringComparison.Ordinal)
                ? loggedMessage.Substring(prefix.Length)
                : loggedMessage);
            Omni.Converter.RadialMaterialPreparationService.RecordShaderGenerationFailure(shaderPath, recorded);
            return null;
        }

        // 変換の対象外として生成しないとき、Console へは出さずに切替の理由にだけ渡して null を返します。
        private static string Skip(string shaderPath, string reason)
        {
            Omni.Converter.RadialMaterialPreparationService.RecordShaderGenerationFailure(shaderPath, reason);
            return null;
        }

        /// <summary>
        /// テキスト変換だけを行います（ファイル入出力なし）。テストからも使います。
        /// </summary>
        internal static OmniShaderPatcher.PatchResult PatchText(string sourceText, string srcPath)
        {
            return PatchText(sourceText, srcPath, RadialPipelineProfile.Universal);
        }

        /// <summary>製品の生成経路は版別変換の共通結果を使用します。</summary>
        internal static ShaderConversionResult PatchForGeneration(string sourceText, string srcPath) =>
            (UrpProfileActivation.ReadActiveConverter() ?? new VersionedShaderConverter())
                .Patch(sourceText, srcPath, GetUniqueShaderName(srcPath), new UnityShaderFileSystem());

        /// <summary>選択済みの変換器が標準 BRG に未対応なら、別の版で代行せずに理由を返します。</summary>
        internal static bool TryGenerateStandardBrgShader(
            string source, string generatedName, out string text, out string reason) =>
            TryGenerateStandardBrgShader(UrpProfileActivation.ReadActiveConverter() ?? new VersionedShaderConverter(),
                source, generatedName, out text, out reason);

        internal static bool TryGenerateStandardBrgShader(IVersionedShaderConverter converter,
            string source, string generatedName, out string text, out string reason)
        {
            if (converter is IStandardBrgShaderConverter standard)
                return standard.TryBuildStandardBrgShader(source, generatedName, out text, out reason);

            text = null;
            reason = OmniL10n.Tr("The active URP converter does not support standard BRG shader generation.");
            return false;
        }

        private static bool TryUseProfileShader(string sourcePath, out string installed)
        {
            string output = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath.Replace('\\', '/'));
            if (!UrpProfileActivation.TryUseOwnedShader(output, out installed, out string reason)) return false;
            if (installed == null) Skip(sourcePath, reason);
            return true;
        }

        internal static OmniShaderPatcher.PatchResult PatchText(
            string sourceText,
            string srcPath,
            RadialPipelineProfile profile)
        {
            sourceText = OmniFixedFunctionShaderConversion.TranslateKnownUrpSample(sourceText);
            var fileSystem = new UnityShaderFileSystem();
            OmniShaderPatcher.PatchResult patched = OmniShaderPatcher.Patch(
                sourceText,
                srcPath,
                GetUniqueShaderName(srcPath),
                fileSystem,
                profile);
            if (patched != null && !string.IsNullOrEmpty(patched.Text))
            {
                // 複製先ではメインのシェーダーのフォルダが変わるため、元のフォルダ基準でしか解決できない
                // 入れ子includeは、論理パスへ直した複製（sidecar）へ差し替える。
                HlslShaderRelativeIncludeFork.Result nested =
                    HlslShaderRelativeIncludeFork.Apply(patched.Text, srcPath, fileSystem);
                patched.Text = nested.Text;
                if (nested.FailureReason != null)
                {
                    patched.LightingContractFailed = true;
                    patched.LightingContractFailureReason = nested.FailureReason;
                }
                patched.NestedIncludeSidecars.AddRange(nested.Sidecars);
            }

            return patched;
        }

        /// <summary>
        /// 注目すべき診断だけをコンソールへ出します。
        /// <para>
        /// 「注入されなかった」こと自体は正常な場合が多い（ShadowCaster、非 URP、
        /// フルスクリーンパス）ので、それらは黙らせます。旧実装は非 URP シェーダーにも
        /// 一律で警告を出しており、本当に見るべき警告が埋もれていました。
        /// </para>
        /// </summary>
        private static void ReportDiagnostics(string srcPath, ShaderConversionResult result)
        {
            var noteworthy = new List<ShaderPassDiagnostic>();
            bool anyError = false;

            foreach (ShaderPassDiagnostic d in result.Diagnostics)
            {
                if (!d.IsNoteworthy) continue;
                noteworthy.Add(d);
                if (d.IsError) anyError = true;
            }

            if (noteworthy.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[OmniShaderGen] {srcPath}");
                foreach (ShaderPassDiagnostic d in noteworthy) sb.AppendLine("  " + d);
                sb.Append(OmniL10n.Tr(
                    "  → See the comment at the top of OmniShaderPatcher for guidance."));

                if (anyError) Debug.LogError(sb.ToString());
                else Debug.LogWarning(sb.ToString());
            }

            if (result.UnreachableReferences.Count > 0)
            {
                // 直せない構造なので Info に留めます。知らずに「なぜか一部だけ
                // ワープしない」と悩むのを防ぐのが目的です。
                var sb = new StringBuilder();
                sb.AppendLine(OmniL10n.Tr(
                    "[OmniShaderGen] {0}: has places that reference another shader by name. Since the " +
                    "referenced shader is not part of the duplication, those will render un-warped.",
                    srcPath));
                foreach (string r in result.UnreachableReferences) sb.AppendLine("  " + r);
                Debug.Log(sb.ToString());
            }
        }

        /// <summary>
        /// ソースパス由来の一意なシェーダー名を作ります。
        /// 元シェーダー内部の宣言名の末尾だけを使うと、異なるフォルダの同名シェーダー
        /// （例: <c>Lit</c> と <c>Particles/Lit</c>）が同じ <c>Omni/Radial/Lit</c> を取り合って
        /// 一方が他方を上書きしてしまいます。
        /// </summary>
        internal static string GetUniqueShaderName(string srcPath)
        {
            string path = srcPath.Replace('\\', '/');
            if (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring("Packages/".Length);
            else if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring("Assets/".Length);

            string ext = Path.GetExtension(path);
            if (!string.IsNullOrEmpty(ext))
                path = path.Substring(0, path.Length - ext.Length);

            return path;
        }

        private static void CollectPassFileReferences(string text, HashSet<string> references)
        {
            if (string.IsNullOrEmpty(text)) return;
            HlslScanResult scan = HlslDirectiveScanner.Scan(text, 0, text.Length, string.Empty, Array.Empty<string>());
            foreach (HlslInclude include in scan.Includes)
                references.Add(include.RawPath);
        }

        private static HashSet<string> RequiredPassFileReferences(ShaderConversionResult patch)
        {
            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectPassFileReferences(patch.Text, references);
            foreach (var nested in patch.NestedIncludeSidecars)
                CollectPassFileReferences(nested.Value, references);
            return references;
        }

        /// <summary>明示的に一式を用意する呼出し向け。個別Shaderの生成とは範囲が異なります。</summary>
        internal static bool EnsurePassFileSidecarsFor(RadialPipelineProfile profile, out string error)
        {
            return EnsurePassFileSidecars(profile, null, out error);
        }

        private static bool EnsurePassFileSidecars(
            RadialPipelineProfile profile, HashSet<string> references, out string error)
        {
            error = null;
            // 実際に参照する閉包を全て検証してから書く。関係しないShader familyは独立して生成・診断する。
            var materializedTexts = new List<KeyValuePair<string, string>>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fileSystem = new UnityShaderFileSystem();
            foreach (var pair in profile.PassFileForks)
            {
                if (references != null && !references.Contains(pair.Value)) continue;
                if (!CollectRequiredPassFileSidecar(pair, profile, fileSystem, visited, materializedTexts, out error))
                    return false;
            }

            foreach (KeyValuePair<string, string> sidecar in materializedTexts)
            {
                EnsureDir(sidecar.Key);
                if (WriteGeneratedText(sidecar.Key, sidecar.Value))
                {
                    AssetDatabase.ImportAsset(sidecar.Key, ImportAssetOptions.ForceUpdate);
                }
            }

            return true;
        }

        private static bool CollectRequiredPassFileSidecar(
            KeyValuePair<string, string> pair, RadialPipelineProfile profile, IShaderFileSystem fileSystem,
            HashSet<string> visited, List<KeyValuePair<string, string>> results, out string error)
        {
            error = null;
            if (!visited.Add(pair.Key)) return true;
            var materialized = HlslSidecarMaterializer.MaterializeRadialLighting(pair.Key, fileSystem, profile, annotate: true);
            if (materialized.Failed)
            {
                error = OmniL10n.Tr("Radial pass sidecar generation failed for {0}: {1}", pair.Key, materialized.FailureReason);
                return false;
            }

            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectPassFileReferences(materialized.Text, references);
            foreach (var dependency in profile.PassFileForks)
                if (references.Contains(dependency.Value) &&
                    !CollectRequiredPassFileSidecar(dependency, profile, fileSystem, visited, results, out error))
                    return false;
            results.Add(new KeyValuePair<string, string>(pair.Value, materialized.Output));
            // 交点方式(面と視線の交点)の写しも、奥行き対数補間の写しから作る(HlslRadialFacePlaneRewrite)。
            if (HlslRadialFacePlaneRewrite.IsTarget(pair.Key))
            {
                HlslSidecarMaterializer.MaterializeResult face = HlslRadialFacePlaneRewrite.Apply(materialized.Text, pair.Key);
                if (face.Failed)
                {
                    error = OmniL10n.Tr("Radial face plane sidecar generation failed for {0}: {1}", pair.Key, face.FailureReason);
                    return false;
                }
                results.Add(new KeyValuePair<string, string>(HlslRadialFacePlaneRewrite.DestinationPathFor(pair.Key),
                    AnnotateFacePlane(materialized, face.Text)));
            }
            return true;
        }

        private static string AnnotateFacePlane(HlslSidecarMaterializer.MaterializeResult source, string face)
        {
            var annotations = source.Annotations;
            if (annotations == null) return face;
            annotations.Track(face, "0.1.0",
                "Reconstruct physical fragment data at the intersection with the face plane.");
            return annotations.Render();
        }

        private static bool IsPassFileSidecarStale(
            HashSet<string> references,
            RadialPipelineProfile profile,
            out string reason)
        {
            reason = null;
            var inspected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> pair in
                     profile.PassFileForks)
            {
                if (!references.Contains(pair.Value)) continue;
                if (IsPassFileSidecarOrDependencyStale(
                        pair, profile, inspected, out reason))
                    return true;
            }

            return false;
        }

        private static bool IsPassFileSidecarOrDependencyStale(
            KeyValuePair<string, string> pair,
            RadialPipelineProfile profile,
            HashSet<string> inspected,
            out string reason)
        {
            reason = null;
            if (!inspected.Add(pair.Key)) return false;

            HlslSidecarMaterializer.MaterializeResult materialized =
                    HlslSidecarMaterializer.MaterializeRadialLighting(
                        pair.Key, new UnityShaderFileSystem(), profile, annotate: true);
            if (materialized.Failed)
            {
                reason = OmniL10n.Tr(
                    "Radial Lit sidecar cannot be validated for {0}: {1}",
                    pair.Key, materialized.FailureReason);
                return true;
            }

            string fullPath = Path.GetFullPath(pair.Value);
            if (!IsGeneratedTextUpToDate(fullPath, materialized.Output))
            {
                reason = OmniL10n.Tr(
                    "Radial Lit sidecar is missing or stale: {0}", pair.Value);
                return true;
            }
            if (HlslRadialFacePlaneRewrite.IsTarget(pair.Key))
            {
                HlslSidecarMaterializer.MaterializeResult face = HlslRadialFacePlaneRewrite.Apply(materialized.Text, pair.Key);
                string facePath = HlslRadialFacePlaneRewrite.DestinationPathFor(pair.Key);
                if (face.Failed || !IsGeneratedTextUpToDate(
                        Path.GetFullPath(facePath), AnnotateFacePlane(materialized, face.Text)))
                {
                    reason = OmniL10n.Tr("Radial face plane sidecar is missing or stale: {0}", facePath);
                    return true;
                }
            }

            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectPassFileReferences(materialized.Text, references);
            foreach (KeyValuePair<string, string> dependency in profile.PassFileForks)
            {
                if (!references.Contains(dependency.Value)) continue;
                if (IsPassFileSidecarOrDependencyStale(
                        dependency, profile, inspected, out reason))
                    return true;
            }

            return false;
        }
        // ── ファイル入出力 ───────────────────────────────────

        private static bool WriteGeneratedText(string assetPath, string content)
        {
            string fullPath = Path.GetFullPath(assetPath);
            if (IsGeneratedTextUpToDate(fullPath, content))
            {
                return false;
            }

            Omni.Converter.OmniGeneratedShaderGuid.Prepare(assetPath);
            File.WriteAllText(fullPath, NormalizeLineEndings(content ?? string.Empty),
                new UTF8Encoding(false));
            return true;
        }

        /// <summary>
        /// 既存ファイルの内容が、これから書こうとしている内容と完全一致するかを返します。
        /// </summary>
        /// <remarks>
        /// 「書き込みを省略してよいか」（<see cref="WriteGeneratedText"/>）と
        /// 「生成物が陳腐化しているか」（<see cref="IsGeneratedShaderStale"/>）は同じ問いなので、
        /// 判定を1箇所に集めています。別実装にすると、書き込み側は最新扱い・検査側は陳腐化扱い
        /// といった食い違いが起きます。
        /// </remarks>
        /// <param name="fullPath">生成先の絶対パス。</param>
        /// <param name="content">生成しようとしている内容（改行は正規化前でも構いません）。</param>
        private static bool IsGeneratedTextUpToDate(string fullPath, string content)
        {
            if (!File.Exists(fullPath)) return false;
            // 同梱の写しが持つファイルは、切り替えの仕組みが管理します。生成の処理は書き換えず、作り直しの対象にも数えません。
            if (IsProfileOwnedFile(ToProjectPath(fullPath))) return true;

            string normalized = NormalizeLineEndings(content ?? string.Empty);
            return string.Equals(File.ReadAllText(fullPath), normalized, StringComparison.Ordinal);
        }

        /// <summary>有効版が持つファイルかを調べます。試験で差し替えます。</summary>
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        internal static Func<string, bool> IsProfileOwnedFile = UrpProfileActivation.IsOwnedFile;

        private static string ToProjectPath(string fullPath)
        {
            string root = Directory.GetParent(Application.dataPath).FullName.Replace('\\', '/').TrimEnd('/') + "/";
            string path = fullPath.Replace('\\', '/');
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
        }

        private static int CountOccurrences(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }
        /// <summary>生成物の改行を、この環境の改行1種類にそろえます（Terrain の閉包の書き込みも使う）。</summary>
        internal static string NormalizeLineEndings(string text)
        {
            return text.Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", Environment.NewLine);
        }

        private static void EnsureDir(string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(Path.GetFullPath(dir)))
                Directory.CreateDirectory(Path.GetFullPath(dir));
        }
    }
}
