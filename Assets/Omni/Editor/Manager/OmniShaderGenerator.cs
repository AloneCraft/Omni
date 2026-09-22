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
        public static string Generate(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return null;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath)) return null;

            bool isShaderGraph =
                shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            if (!isShaderGraph &&
                !shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError(OmniL10n.Tr(
                    "[OmniShaderGen] Built-in Render Pipeline or non-source Shader cannot be converted. Path={0}",
                    shaderPath));
                return null;
            }

            // Hidden/ の除外は入口で行います。以前は「SRP全生成」だけがこれを呼んでいたため、
            // 統合切替・Stale再生成・マテリアル生成経由から
            // ポストプロセス等の内部シェーダーが素通りして変換されていました。実害として
            // Hidden/Universal Render Pipeline/CameraMotionBlur の生成物へ ScenePickingPass が
            // 注入され、シェーダースコープの HLSLINCLUDE にある #pragma fragment FragCMB が
            // 追記パスへも継承されて「Did not find shader kernel 'FragCMB'」で常時エラーに
            // なっていました。フルスクリーンのポストエフェクトにピッキングパスは無意味です。
            if (IsHiddenShader(shaderPath)) return null;

            string generatedPath = isShaderGraph
                ? CopyShaderGraph(shaderPath)
                : GenerateWrapper(
                    shaderPath,
                    Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(shaderPath),
                    RadialPipelineProfile.UniversalUser);
            if (!string.IsNullOrEmpty(generatedPath))
            {
                // 既存Shaderを同じGUIDで上書きした場合も、RendererのRadial互換分類を更新します。
                RadialGlobalRenderSystem.MarkDirty();
            }

            return generatedPath;
        }

        /// <summary>
        /// 開発用製造工程が標準URP Shaderを製品領域へ出力します。
        /// 利用者向けUI、Import、Play、Player Buildからは呼び出しません。
        /// </summary>
        public static string GenerateProductStandard(string shaderPath)
        {
            if(string.IsNullOrEmpty(shaderPath)||
                !shaderPath.StartsWith(
                    "Packages/com.unity.render-pipelines.universal/",
                    StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("[OmniShaderGen] Product generation accepts URP package Shaders only: "+
                    shaderPath);
                return null;
            }

            if(IsHiddenShader(shaderPath))
            {
                return null;
            }

            string result=GenerateWrapper(
                shaderPath,
                GetProductStandardOutputPath(shaderPath),
                RadialPipelineProfile.Universal);
            if(!string.IsNullOrEmpty(result))
            {
                RadialGlobalRenderSystem.MarkDirty();
            }
            return result;
        }

        /// <summary>
        /// 開発用製造工程がRenderer内部Shaderを製品領域へ出力します。
        /// Hidden除外を意図的に迂回するため、呼出し側は検証済みの固定一覧だけを渡します。
        /// Material切替カタログへは登録しません。
        /// </summary>
        public static string GenerateProductRendererInternal(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath) ||
                !shaderPath.StartsWith(
                    "Packages/com.unity.render-pipelines.universal/Shaders/2D/",
                    StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError(
                    "[OmniShaderGen] 2D renderer resource generation accepts URP 2D package Shaders only: " +
                    shaderPath);
                return null;
            }

            string result = GenerateWrapper(
                shaderPath,
                GetProductStandardOutputPath(shaderPath),
                RadialPipelineProfile.Universal);
            if (!string.IsNullOrEmpty(result))
            {
                RadialGlobalRenderSystem.MarkDirty();
            }
            return result;
        }

        public const string ProductSsaoShaderSourcePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";
        public const string ProductSsaoShaderName =
            "Hidden/Omni/Radial Screen Space Ambient Occlusion";

        public static string ProductSsaoShaderOutputPath =>
            GetProductStandardOutputPath(ProductSsaoShaderSourcePath);

        public static string ProductSsaoHlslOutputPath =>
            HlslSidecarMaterializer.DestinationPathForProduct(
                HlslSsaoFamilyRewrite.SourcePath);

        /// <summary>
        /// URP SSAOだけをfullscreen専用のRadial sidecarへ接続して製品領域へ生成します。
        /// 汎用patcherを通さないため、Pickingやobject vertex hookは注入しません。
        /// </summary>
        public static string GenerateProductSsao()
        {
            const string sourceShaderName =
                "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion";
            const string sourceInclude =
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl\"";
            try
            {
                string source = File.ReadAllText(
                    Omni.Converter.UnityAssetPathResolver.GetFullPath(
                        ProductSsaoShaderSourcePath));
                if (CountOccurrences(source, "Shader \"" + sourceShaderName + "\"") != 1 ||
                    CountOccurrences(source, sourceInclude) != 11)
                {
                    Debug.LogError(
                        "[OmniShaderGen] URP 17.6 SSAO shader shape changed; " +
                        "generation failed closed.");
                    return null;
                }

                HlslSidecarMaterializer.MaterializeResult sidecar =
                    HlslSidecarMaterializer.MaterializeRadialSsao(
                        HlslSsaoFamilyRewrite.SourcePath,
                        new UnityShaderFileSystem());
                if (sidecar.Failed)
                {
                    Debug.LogError("[OmniShaderGen] " + sidecar.FailureReason);
                    return null;
                }

                string shaderText = source
                    .Replace(
                        "Shader \"" + sourceShaderName + "\"",
                        "Shader \"" + ProductSsaoShaderName + "\"")
                    .Replace(
                        sourceInclude,
                        "#include \"" + ProductSsaoHlslOutputPath + "\"");
                if (CountOccurrences(
                        shaderText,
                        "#include \"" + ProductSsaoHlslOutputPath + "\"") != 11)
                {
                    Debug.LogError(
                        "[OmniShaderGen] SSAO sidecar include replacement count changed.");
                    return null;
                }

                EnsureDir(ProductSsaoHlslOutputPath);
                EnsureDir(ProductSsaoShaderOutputPath);
                if (WriteGeneratedText(ProductSsaoHlslOutputPath, sidecar.Text))
                {
                    AssetDatabase.ImportAsset(
                        ProductSsaoHlslOutputPath,
                        ImportAssetOptions.ForceUpdate);
                }
                if (WriteGeneratedText(ProductSsaoShaderOutputPath, shaderText))
                {
                    AssetDatabase.ImportAsset(
                        ProductSsaoShaderOutputPath,
                        ImportAssetOptions.ForceUpdate);
                }

                RadialGlobalRenderSystem.MarkDirty();
                return ProductSsaoShaderOutputPath;
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[OmniShaderGen] SSAO generation failed: " + exception);
                return null;
            }
        }
        /// <summary>標準URPソースの決定的な製品出力先を返します。</summary>
        public static string GetProductStandardOutputPath(string shaderPath)
        {
            const string prefix="Packages/com.unity.render-pipelines.universal/";
            if(string.IsNullOrEmpty(shaderPath)||
                !shaderPath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return Omni.Converter.OmniGeneratedAssetPaths.ProductUniversalRenderPipelineRoot+
                "/"+shaderPath.Substring(prefix.Length);
        }

        /// <summary>同梱済み標準Shaderが現在のパッチャ出力と一致するか検査します。</summary>
        public static bool IsProductStandardShaderStale(string shaderPath,out string reason)
        {
            reason=null;
            string destination=GetProductStandardOutputPath(shaderPath);
            if(string.IsNullOrEmpty(destination)||!File.Exists(Path.GetFullPath(destination)))
            {
                reason="Shipped product output is missing.";
                return true;
            }
            string source=File.ReadAllText(Path.GetFullPath(shaderPath));
            OmniShaderPatcher.PatchResult result=PatchText(source,shaderPath);
            string actual=NormalizeLineEndings(File.ReadAllText(Path.GetFullPath(destination)));
            string expected=NormalizeLineEndings(result.Text);
            if(!string.Equals(actual,expected,StringComparison.Ordinal))
            {
                reason="Shipped product output does not match the current patcher.";
                return true;
            }
            return false;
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
        /// <c>.shadergraph</c> は対象外です（<see cref="CopyShaderGraph"/> が毎回ファイルを
        /// 上書きコピーするため陳腐化しません）。呼び出し側はソース1本ぶんの再パッチを行うので、
        /// 数百本を一度に問い合わせる用途には向きません。
        /// </para>
        /// </remarks>
        /// <param name="shaderPath">元シェーダーの論理パス（<c>.shader</c>）。</param>
        /// <param name="reason">陳腐化の理由（人間向け）。最新なら null。</param>
        /// <returns>作り直しが必要なら true。</returns>
        public static bool IsGeneratedShaderStale(string shaderPath, out string reason)
        {
            reason = null;

            if (string.IsNullOrEmpty(shaderPath)) return false;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath)) return false;
            if (!shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return false;

            // 生成器が生成しない対象を「更新が必要」に数えると、一覧に永久に居座り、
            // 統合切替を実行しても準備が完了しない状態になります。
            if (IsHiddenShader(shaderPath)) return false;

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
                OmniShaderPatcher.PatchResult result = PatchText(
                    source, shaderPath, RadialPipelineProfile.UniversalUser);

                if (RequiresPassFileSidecars(source) &&
                    IsPassFileSidecarStale(
                        source,
                        RadialPipelineProfile.UniversalUser,
                        out string sidecarReason))
                {
                    reason = sidecarReason;
                    return true;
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

        /// <summary>
        /// シェーダー宣言名が <c>Hidden/</c> で始まるかを、ファイルを読むだけで判定します。
        /// Blit / CopyDepth / ポストプロセス等の内部ユーティリティが該当し、これらを変換すると
        /// レンダーパイプライン自体が壊れるため一括生成の対象から外します。
        /// <para>
        /// 注意: <c>Hidden/</c> はあくまで慣習であり、これだけでは足りません。URP の
        /// <c>OnTileUberPost.shader</c> はフルスクリーンのポストプロセスでありながら
        /// <c>Hidden/</c> が付いていません。実際にワープを入れるかどうかは
        /// <see cref="OmniShaderPatcher"/> がパス単位で判断します。
        /// </para>
        /// </summary>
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
                Debug.LogError("[OmniShaderGen] " + validationError);
                return null;
            }

            string dstPath = string.IsNullOrEmpty(destinationPath)
                ? Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath)
                : destinationPath;
            EnsureDir(dstPath);
            try
            {
                string fullSrcPath = Omni.Converter.UnityAssetPathResolver.GetFullPath(srcPath);
                string fullDstPath = Path.GetFullPath(dstPath);
                string fullMetaPath = fullDstPath + ".meta";
                byte[] previousAsset = File.Exists(fullDstPath)
                    ? File.ReadAllBytes(fullDstPath)
                    : null;
                byte[] previousMeta = File.Exists(fullMetaPath)
                    ? File.ReadAllBytes(fullMetaPath)
                    : null;

                // ShaderGraphImporterは生成Graphをmemory-mapするため、既存ファイルへ直接
                // File.Copy(overwrite:true)するとWindows error 1224になります。AssetDatabaseへ
                // 所有権を返してから再作成し、既存.metaを戻すことでGUID参照は維持します。
                if (previousAsset != null || previousMeta != null ||
                    !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(dstPath)))
                {
                    AssetDatabase.DeleteAsset(dstPath);
                    AssetDatabase.ReleaseCachedFileHandles();
                    if (File.Exists(fullDstPath)) File.Delete(fullDstPath);
                    if (File.Exists(fullMetaPath)) File.Delete(fullMetaPath);
                }

                bool assetEditing = false;
                try
                {
                    // コピー直後の未注入GraphをAsset Pipelineへ見せると、Importerがファイルを
                    // 開いている最中にInjectorのWriteGraphが走り、Windows error 1224で失敗します。
                    // コピーと注入を一つのAsset編集トランザクションにまとめ、完成後だけimportします。
                    AssetDatabase.StartAssetEditing();
                    assetEditing = true;
                    if (previousMeta != null)
                    {
                        File.WriteAllBytes(fullMetaPath, previousMeta);
                    }
                    File.Copy(fullSrcPath, fullDstPath, overwrite: true);
                    Omni.Converter.OmniShaderGraphInjector.InjectRadialWarp(dstPath);
                }
                catch
                {
                    // InjectorがFail Closedした場合、原本を複製しただけの不完全Graphを
                    // Generatedへ残さない。置換前に有効な生成物があった場合だけ元へ戻します。
                    if (File.Exists(fullDstPath)) File.Delete(fullDstPath);
                    if (File.Exists(fullMetaPath)) File.Delete(fullMetaPath);
                    if (previousAsset != null)
                    {
                        File.WriteAllBytes(fullDstPath, previousAsset);
                        if (previousMeta != null)
                        {
                            File.WriteAllBytes(fullMetaPath, previousMeta);
                        }
                    }
                    throw;
                }
                finally
                {
                    if (assetEditing)
                    {
                        AssetDatabase.StopAssetEditing();
                        AssetDatabase.ReleaseCachedFileHandles();
                    }
                }

                AssetDatabase.ImportAsset(
                    dstPath,
                    ImportAssetOptions.ForceUpdate |
                    ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ReleaseCachedFileHandles();
                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError(OmniL10n.Tr("[OmniShaderGen] ShaderGraph copy failed: {0}\n{1}", srcPath, ex));
                return null;
            }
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

                if (RequiresPassFileSidecars(text) &&
                    !EnsurePassFileSidecars(profile, out string sidecarError))
                {
                    Debug.LogError("[OmniShaderGen] " + sidecarError);
                    return null;
                }

                OmniShaderPatcher.PatchResult result = PatchText(text, srcPath, profile);
                if (!OmniShaderPipelineValidator.TryValidateText(
                        text, srcPath, result, out string validationError))
                {
                    Debug.LogError("[OmniShaderGen] " + validationError);
                    return null;
                }

                ReportDiagnostics(srcPath, result);
                EnsureDir(dstPath);

                if (WriteGeneratedText(dstPath, result.Text))
                {
                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                }

                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError(OmniL10n.Tr("[OmniShaderGen] Wrapper generation failed: {0}\n{1}", srcPath, ex));
                return null;
            }
        }

        /// <summary>
        /// テキスト変換だけを行います（ファイル入出力なし）。テストからも使います。
        /// </summary>
        internal static OmniShaderPatcher.PatchResult PatchText(string sourceText, string srcPath)
        {
            return PatchText(sourceText, srcPath, RadialPipelineProfile.Universal);
        }

        internal static OmniShaderPatcher.PatchResult PatchText(
            string sourceText,
            string srcPath,
            RadialPipelineProfile profile)
        {
            return OmniShaderPatcher.Patch(
                sourceText,
                srcPath,
                GetUniqueShaderName(srcPath),
                new UnityShaderFileSystem(),
                profile);
        }

        /// <summary>
        /// 注目すべき診断だけをコンソールへ出します。
        /// <para>
        /// 「注入されなかった」こと自体は正常な場合が多い（ShadowCaster、非 URP、
        /// フルスクリーンパス）ので、それらは黙らせます。旧実装は非 URP シェーダーにも
        /// 一律で警告を出しており、本当に見るべき警告が埋もれていました。
        /// </para>
        /// </summary>
        private static void ReportDiagnostics(string srcPath, OmniShaderPatcher.PatchResult result)
        {
            var noteworthy = new List<OmniShaderPatcher.PassDiagnostic>();
            bool anyError = false;

            foreach (OmniShaderPatcher.PassDiagnostic d in result.Diagnostics)
            {
                if (!d.IsNoteworthy) continue;
                noteworthy.Add(d);
                if (d.IsError) anyError = true;
            }

            if (noteworthy.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[OmniShaderGen] {srcPath}");
                foreach (OmniShaderPatcher.PassDiagnostic d in noteworthy) sb.AppendLine("  " + d);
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

        private static bool RequiresPassFileSidecars(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            foreach (string path in RadialPipelineProfile.Universal.PassFileForks.Keys)
                if (source.IndexOf(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static bool EnsurePassFileSidecars(
            RadialPipelineProfile profile,
            out string error)
        {
            error = null;
            foreach (KeyValuePair<string, string> pair in
                     profile.PassFileForks)
            {
                HlslSidecarMaterializer.MaterializeResult materialized =
                    HlslSidecarMaterializer.MaterializeRadialLighting(
                        pair.Key, new UnityShaderFileSystem(), profile);
                if (materialized.Failed)
                {
                    error = OmniL10n.Tr(
                        "Radial Lit sidecar generation failed for {0}: {1}",
                        pair.Key, materialized.FailureReason);
                    return false;
                }

                EnsureDir(pair.Value);
                if (WriteGeneratedText(pair.Value, materialized.Text))
                {
                    AssetDatabase.ImportAsset(pair.Value, ImportAssetOptions.ForceUpdate);
                }
            }

            return true;
        }

        private static bool IsPassFileSidecarStale(
            string source,
            RadialPipelineProfile profile,
            out string reason)
        {
            reason = null;
            var inspected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> pair in
                     profile.PassFileForks)
            {
                if (source.IndexOf(Path.GetFileName(pair.Key),
                        StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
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
                        pair.Key, new UnityShaderFileSystem(), profile);
            if (materialized.Failed)
            {
                reason = OmniL10n.Tr(
                    "Radial Lit sidecar cannot be validated for {0}: {1}",
                    pair.Key, materialized.FailureReason);
                return true;
            }

            string fullPath = Path.GetFullPath(pair.Value);
            if (!IsGeneratedTextUpToDate(fullPath, materialized.Text))
            {
                reason = OmniL10n.Tr(
                    "Radial Lit sidecar is missing or stale: {0}", pair.Value);
                return true;
            }

            foreach (KeyValuePair<string, string> dependency in
                     profile.PassFileForks)
            {
                if (materialized.Text.IndexOf(
                        dependency.Value, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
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

            string normalized = NormalizeLineEndings(content ?? string.Empty);
            return string.Equals(File.ReadAllText(fullPath), normalized, StringComparison.Ordinal);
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
        private static string NormalizeLineEndings(string text)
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
