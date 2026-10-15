using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>
    /// 自作 Shader 1 本を Omni の変換器が通せるかを、機械で判定します（AI 変換依頼の合否）。
    /// 段の定義は設計の「機械判定」節のとおりです。
    /// <list type="bullet">
    /// <item>ShaderLab: J1 検証（<see cref="OmniShaderPipelineValidator"/>）／J2 Pass ごとの注入の結果（パッチャの診断）／
    /// J3 黙って未ワープになる書き方（<see cref="OmniSilentWarpScanner"/>）／J4 生成（<see cref="OmniShaderGenerator.Generate"/>）／
    /// J5 生成物が今のパッチの出力と一致／J6 生成物のコンパイル（<see cref="OmniGeneratedShaderCompileCheck"/>）。</item>
    /// <item>Shader Graph: G1 検証／G2 注入（失敗の理由つき）／G3 視線の警告が無い（確認済みを尊重）／G4 コンパイル／
    /// G5 Custom Function の自作 HLSL がカメラ位置を直接読む（警告のみ。合否には入れない）。</item>
    /// </list>
    /// <para>
    /// <b>副作用と重さ。</b><see cref="PreJudge"/> は副作用がなく軽い（検証とパッチのテキスト変換だけ）です。
    /// <see cref="Judge"/> は生成物を書き（<see cref="OmniShaderGenerator.Generate"/> と同じ）、コンパイル検査は数十秒かかり得ます。
    /// <b>GUI の描画中に呼んではいけません。</b>呼び出し側は結果（<see cref="OmniJudgeReport"/>）を覚えて、元と出力の指紋が変わるまで使い回してください。
    /// </para>
    /// </summary>
    internal static class OmniCustomShaderJudge
    {
        // ShaderLab の出力の形式名と Graph の出力の形式名です。指紋の入力になるので、変えると確認済みが全て外れます。
        internal const string OutputFormatShaderLab = "custom-shaderlab/1";
        internal const string OutputFormatGraph = "graph-injector/1";

        internal const string StageJ1 = "J1";
        internal const string StageJ2 = "J2";
        internal const string StageJ3 = "J3";
        internal const string StageJ4 = "J4";
        internal const string StageJ5 = "J5";
        internal const string StageJ6 = "J6";
        internal const string StageG1 = "G1";
        internal const string StageG2 = "G2";
        internal const string StageG3 = "G3";
        internal const string StageG4 = "G4";
        internal const string StageG5 = "G5";

        /// <summary>URP が使わない予備の SubShader（Built-in の CGPROGRAM など）の Pass を、判定から外したときの結果名です。</summary>
        internal const string OutcomeIgnoredFallback = "IgnoredFallbackSubShader";

        /// <summary>判定の設定です。</summary>
        internal sealed class JudgeOptions
        {
            /// <summary>利用者が「この検出は誤り」と承認済みの検出箇所の指紋（J3）。null なら承認なし。</summary>
            internal ISet<string> ApprovedSilentHits;

            /// <summary>
            /// 真ならコンパイル検査（J6／G4）をしません。テスト用です。コンパイルを飛ばした結果は、利用者に「変換済み」と見せてはいけません
            /// （段には「未検査」と残ります）。
            /// </summary>
            internal bool SkipCompile;

            /// <summary>コンパイル検査で、中断できる進捗バーを出すか。</summary>
            internal bool ShowProgress = true;

            /// <summary>
            /// コンパイル検査の各段の前に呼ばれ、真を返すと中断します（進捗バーの中断と同じ扱いで、<see cref="Cancelled"/> が真になります）。
            /// 見張り（ウォッチャ）が、元の Shader がさらに変わったときに走行中の判定を捨てるために使えます。
            /// </summary>
            internal Func<bool> IsCancelled;

            /// <summary>
            /// 出力。利用者が進捗バーで中断したら真になります。そのとき結果は「合否不明」で、失敗として保存してはいけません
            /// （<see cref="OmniJudgeReport.passed"/> は偽で、J6／G4 の段に中断と残ります）。
            /// </summary>
            internal bool Cancelled;

            /// <summary>表（<see cref="OmniCustomShaderConversionConfirmations"/>）の承認を読んだ設定を作ります。</summary>
            internal static JudgeOptions FromConfirmations(string sourcePath)
            {
                var options = new JudgeOptions();
                if (OmniCustomShaderConversionConfirmations.TryGetApprovedFingerprints(sourcePath, out HashSet<string> approved))
                    options.ApprovedSilentHits = approved;
                return options;
            }
        }

        // ── 対象かどうか ─────────────────────────────────────

        /// <summary>
        /// 「利用者が編集できる自作 Shader」かどうか。AI 変換依頼の対象と、Shaders タブの状態アイコンを出す対象です。
        /// <list type="bullet">
        /// <item>真になるもの: <c>Assets/</c> の下と、埋め込み／ローカル package（<see cref="PackageSource.Embedded"/>／<see cref="PackageSource.Local"/>）の
        /// <c>.shader</c>／<c>.shadergraph</c>。</item>
        /// <item>偽になるもの: 標準 URP などの分類済み（<see cref="OmniConversionRuleRegistry.TryClassify"/>）、同梱カタログの対（
        /// <see cref="OmniShaderCatalogResolver"/>）、変換対象外（<see cref="RadialMaterialConverter.ShouldSkip"/>＝生成物 Assets/Radial、
        /// Omni 本体の Radial／Sharders）、Omni 本体とデモの Shader、レジストリ／タールの package。</item>
        /// </list>
        /// </summary>
        internal static bool IsUserOwnedCustom(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            string path = assetPath.Replace('\\', '/');
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return false;
            if (RadialMaterialConverter.ShouldSkip(path)) return false;
            if (OmniConversionRuleRegistry.TryClassify(path, out _)) return false;
            foreach (string catalogSource in OmniShaderCatalogResolver.SourcePaths)
            {
                if (string.Equals(catalogSource, path, StringComparison.OrdinalIgnoreCase)) return false;
            }


            string productRoot = OmniProductPaths.Root;
            if (!string.IsNullOrEmpty(productRoot) &&
                path.StartsWith(productRoot + "/", StringComparison.OrdinalIgnoreCase))
                return false;
            if (OmniProductPaths.IsDemoPath(path)) return false;

            // 変換契約（_RadialGlobal_UseRadialTransform）を自前で宣言したShaderは、Omniが変換も検証もしない
            // Native Radialです（Shaderタブでは「Native」）。AI変換の判定へ載せると、全Passが注入済みのため
            // J2が「ワープを注入したPassが1つもありません」で必ず失敗します。
            if (RadialMaterialContract.DeclaresRadialTransform(AssetDatabase.LoadAssetAtPath<Shader>(path))) return false;

            if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return true;
            if (!path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)) return false;
            PackageInfo package = PackageInfo.FindForAssetPath(path);
            return package != null && (package.source == PackageSource.Embedded || package.source == PackageSource.Local);
        }

        // ── 指紋 ─────────────────────────────────────────────

        /// <summary>元の指紋です（<see cref="OmniSourceFingerprints"/>）。ファイルの中身と include の閉包だけで決まり、副作用はありません。</summary>
        internal static bool TryComputeSourceFingerprint(string sourcePath, out string fingerprint)
        {
            fingerprint = null;
            if (string.IsNullOrEmpty(sourcePath)) return false;
            OmniFingerprint fp;
            bool ok = IsGraphPath(sourcePath)
                ? OmniSourceFingerprints.TryGraphSource(sourcePath, OmniTemplateSets.ShaderGraph17_6, out fp, out _, true)
                : OmniSourceFingerprints.TryShaderLabSource(new[] { sourcePath }, out fp, out _, true);
            if (!ok) return false;
            fingerprint = fp.Value;
            return true;
        }

        /// <summary>
        /// 生成物の指紋です。生成物の指紋に Radial の約束の版（<see cref="OmniRadialContractVersion"/>）を足します
        /// （約束が変わると、同じ生成物でも確認済みが外れます）。生成物がまだ無いときは false です。
        /// </summary>
        internal static bool TryComputeOutputFingerprint(string sourcePath, out string fingerprint)
        {
            fingerprint = null;
            if (string.IsNullOrEmpty(sourcePath)) return false;
            string outputPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            if (!File.Exists(Path.GetFullPath(outputPath))) return false;
            OmniFingerprint output;
            bool ok = IsGraphPath(sourcePath)
                ? OmniSourceFingerprints.TryGraphOutput(outputPath, OutputFormatGraph, out output, out _, true)
                : OmniSourceFingerprints.TryShaderLabOutput(new[] { outputPath }, OutputFormatShaderLab, out output, out _, true);
            if (!ok) return false;
            if (!OmniRadialContractVersion.TryCompute(out OmniFingerprint contract, out _)) return false;
            fingerprint = output.Value + "+" + contract.Value;
            return true;
        }

        private static bool IsGraphPath(string path)
        {
            return path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
        }

        // ── 入口 ─────────────────────────────────────────────

        /// <summary>
        /// 副作用の無い先行判定です。ShaderLab は J1〜J3、Shader Graph は G1／G3／G5 だけを調べます（生成もコンパイルもしません）。
        /// 合格しても「変換済み」ではなく、AI の修正を試す価値があるか（依頼の前の目安）や、編集直後の素早い更新に使います。
        /// </summary>
        internal static OmniJudgeReport PreJudge(string sourcePath, JudgeOptions options = null)
        {
            return Run(sourcePath, options ?? new JudgeOptions(), full: false);
        }

        /// <summary>
        /// 完全な判定です。生成物を書き（<see cref="OmniShaderGenerator.Generate"/>）、コンパイルまで検査します。重いので、
        /// GUI の描画中に呼ばず、結果を覚えて使い回してください。
        /// </summary>
        internal static OmniJudgeReport Judge(string sourcePath, JudgeOptions options = null)
        {
            return Run(sourcePath, options ?? new JudgeOptions(), full: true);
        }

        private static OmniJudgeReport Run(string sourcePath, JudgeOptions options, bool full)
        {
            string path = (sourcePath ?? string.Empty).Replace('\\', '/');
            bool graph = IsGraphPath(path);
            var report = new OmniJudgeReport
            {
                source = path,
                kind = graph ? OmniJudgeReport.KindGraph : OmniJudgeReport.KindShaderLab,
            };
            options.Cancelled = false;
            if (TryComputeSourceFingerprint(path, out string sourceFingerprint)) report.sourceFingerprint = sourceFingerprint;

            if (graph)
                RunGraph(path, report, options, full);
            else
                RunShaderLab(path, report, options, full);

            Finish(report);
            return report;
        }

        private static void Finish(OmniJudgeReport report)
        {
            // 段は実行順でなく、J1→J6／G1→G5 の順に並べます（Graph は G5 を G4 より先に調べるため）。
            report.stages.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            report.passed = true;
            report.firstFailure = null;
            foreach (OmniJudgeStage stage in report.stages)
            {
                if (stage.ok) continue;
                report.passed = false;
                report.firstFailure = stage.id + ": " + FirstLine(stage.detail);
                break;
            }
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int newline = text.IndexOfAny(new[] { '\r', '\n' });
            return newline < 0 ? text : text.Substring(0, newline);
        }

        private static OmniJudgeStage AddStage(OmniJudgeReport report, string id, bool ok, string detail)
        {
            var stage = new OmniJudgeStage { id = id, ok = ok, detail = detail ?? string.Empty };
            report.stages.Add(stage);
            return stage;
        }

        private static bool AllStagesPass(OmniJudgeReport report)
        {
            foreach (OmniJudgeStage stage in report.stages)
            {
                if (!stage.ok) return false;
            }

            return true;
        }

        // ── ShaderLab ────────────────────────────────────────

        private static void RunShaderLab(string path, OmniJudgeReport report, JudgeOptions options, bool full)
        {
            string text;
            try
            {
                text = File.ReadAllText(UnityAssetPathResolver.GetFullPath(path));
            }
            catch (Exception exception)
            {
                AddStage(report, StageJ1, false, "Shader を読めません: " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            OmniShaderPatcher.PatchResult patched;
            try
            {
                patched = OmniShaderGenerator.PatchText(text, path);
            }
            catch (Exception exception)
            {
                AddStage(report, StageJ1, false, "変換のテキスト処理が失敗しました: " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            // J1
            bool valid = OmniShaderPipelineValidator.TryValidateText(text, path, patched, out string validationError);
            AddStage(report, StageJ1, valid, valid ? "URP の Shader として検証できました。" : validationError);

            // J2
            EvaluatePasses(text, patched, report);

            // J3
            var scanOptions = new OmniSilentWarpScanner.ScanOptions { ApprovedFingerprints = options.ApprovedSilentHits };
            List<OmniJudgeSilentHit> silent = OmniSilentWarpScanner.Scan(path, text, new UnityShaderFileSystem(), scanOptions);
            report.silent.AddRange(silent);
            EvaluateSilent(report);

            if (!full || !AllStagesPass(report)) return;

            // J4
            RadialMaterialPreparationService.ClearShaderGenerationFailure();
            string generated = OmniShaderGenerator.Generate(path);
            if (string.IsNullOrEmpty(generated))
            {
                RadialMaterialPreparationService.TryGetShaderGenerationFailure(path, out string reason);
                AddStage(report, StageJ4, false, "生成に失敗しました。" +
                    (string.IsNullOrEmpty(reason) ? "（理由の記録がありません。Console の [OmniShaderGen] を確認してください）" : " " + reason));
                return;
            }

            AddStage(report, StageJ4, true, "生成しました: " + generated);
            if (TryComputeOutputFingerprint(path, out string outputFingerprint)) report.outputFingerprint = outputFingerprint;

            // J5: 生成物が、今のパッチの出力と一致する（生成後に元や雛形が変わっていない）。
            string disk = ReadTextOrNull(generated);
            string expected;
            try
            {
                expected = OmniShaderGenerator.NormalizeLineEndings(OmniShaderGenerator.PatchText(text, path).Text);
            }
            catch (Exception exception)
            {
                AddStage(report, StageJ5, false, "再パッチに失敗しました: " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            bool same = disk != null && string.Equals(OmniShaderGenerator.NormalizeLineEndings(disk), expected, StringComparison.Ordinal);
            AddStage(report, StageJ5, same, same
                ? "生成物は、今のパッチの出力と一致しています。"
                : "生成物が、今のパッチの出力と一致しません（生成後に元や変換の雛形が変わった、または生成物が書き換えられた可能性があります。不明なので失敗として扱います）。");
            if (!same) return;

            // J6
            RunCompile(generated, StageJ6, report, options);
        }

        /// <summary>
        /// J2: パッチャの診断を Pass ごとの結果にし、合否を決めます。
        /// ShadowCaster／Meta は対象外。それ以外の Pass は Injected か SkippedAlreadyInjected のみ合格で、注目すべき結果
        /// （<c>IsNoteworthy</c>）やそれ以外の結果は失敗です。1つ以上の Pass へ注入していること（固定機能だけの Shader は Radial のプログラムを足した Pass があること）、
        /// UsePass／Dependency が無いことも条件です。URP が使わない予備の SubShader は判定から外します。
        /// </summary>
        internal static void EvaluatePasses(string source, OmniShaderPatcher.PatchResult patched, OmniJudgeReport report)
        {
            ShaderLabParser.TryParse(source ?? string.Empty, out ShaderLabDocument document, out _, out _);
            var urpIndices = new HashSet<int>();
            if (document != null)
            {
                foreach (SubShaderNode subShader in OmniSilentWarpScanner.SelectUrpSubShaders(document))
                    urpIndices.Add(subShader.Index);
            }

            var problems = new List<string>();
            int injected = 0;
            string wrongTagged = null;
            foreach (OmniShaderPatcher.PassDiagnostic diagnostic in patched.Diagnostics)
            {
                var pass = new OmniJudgePass
                {
                    subShader = diagnostic.SubShaderIndex,
                    pass = diagnostic.PassLabel,
                    lightMode = diagnostic.LightMode,
                    outcome = diagnostic.Outcome.ToString(),
                    detail = diagnostic.Detail,
                };
                report.passes.Add(pass);

                bool fallback = diagnostic.SubShaderIndex >= 0 && document != null && !urpIndices.Contains(diagnostic.SubShaderIndex);
                if (fallback)
                {
                    pass.detail = DescribeIgnoredFallback(document, diagnostic.SubShaderIndex)
                        + " （変換器の結果: " + diagnostic.Outcome + (string.IsNullOrEmpty(diagnostic.Detail) ? string.Empty : ": " + diagnostic.Detail) + "）";
                    pass.outcome = OutcomeIgnoredFallback;
                    wrongTagged = wrongTagged ?? FindWrongPipelineTag(document, diagnostic.SubShaderIndex);
                    continue;
                }

                if (OmniSilentWarpScanner.IsExemptLightMode(diagnostic.LightMode)) continue;

                switch (diagnostic.Outcome)
                {
                    case OmniShaderPatcher.InjectionOutcome.Injected:
                        injected++;
                        break;
                    case OmniShaderPatcher.InjectionOutcome.SkippedAlreadyInjected:
                        break;
                    default:
                        problems.Add(diagnostic.ToString());
                        break;
                }
            }

            foreach (string reference in patched.UnreachableReferences)
                problems.Add("名前で参照する別 Shader には変換が届きません（未ワープのままになります）: " + reference);

            if (problems.Count == 0 && injected == 0 && patched.FixedFunctionConvertedPasses == 0)
            {
                // URP 用と見なされる SubShader が1つも無いことが原因なら、それを先に言う（タグの値の綴りの誤りが多い）。
                problems.Add(wrongTagged != null
                    ? wrongTagged + " そのため、URP 用と見なされる SubShader が1つも無く、ワープを注入した Pass がありません。"
                    : "ワープを注入した Pass が1つもありません（ShadowCaster／Meta 以外に Pass が無い、全て注入済み、または URP 用と見なされる SubShader が無い場合です。URP 用と見なされるのは、RenderPipeline タグの値が \"UniversalPipeline\" の SubShader と、タグの無い SubShader です）。");
            }

            AddStage(report, StageJ2, problems.Count == 0, problems.Count == 0
                ? "ShadowCaster／Meta 以外の全ての Pass へワープを注入できます（注入 " + injected + "、固定機能の変換 " + patched.FixedFunctionConvertedPasses + "）。"
                : string.Join("\n", problems));
        }

        /// <summary>予備扱いにした SubShader の理由（RenderPipeline タグの値つき）。</summary>
        private static string DescribeIgnoredFallback(ShaderLabDocument document, int subShaderIndex)
        {
            string wrong = FindWrongPipelineTag(document, subShaderIndex);
            return wrong ?? "SubShader#" + subShaderIndex + " は、URP 用の SubShader（RenderPipeline タグの値が \"UniversalPipeline\"）より後ろにあるタグ無しの予備として扱われ、判定の対象外です。";
        }

        /// <summary>タグの値が URP 用でも空でもない SubShader の説明（無ければ null）。</summary>
        private static string FindWrongPipelineTag(ShaderLabDocument document, int subShaderIndex)
        {
            if (document?.Shader == null) return null;
            foreach (SubShaderNode subShader in document.Shader.SubShaders)
            {
                if (subShader.Index != subShaderIndex) continue;
                string pipeline = subShader.Tags?.Find("RenderPipeline");
                if (string.IsNullOrWhiteSpace(pipeline)) return null;
                return "SubShader#" + subShaderIndex + " の RenderPipeline タグの値は \"" + pipeline.Trim()
                    + "\" で、URP 用（\"UniversalPipeline\"）として扱われないため、判定の対象外（他のパイプライン用の予備）になりました。"
                    + "URP 用の SubShader なら、値を \"UniversalPipeline\" に直してください。";
            }

            return null;
        }

        private static void EvaluateSilent(OmniJudgeReport report)
        {
            var unapproved = new List<string>();
            foreach (OmniJudgeSilentHit hit in report.silent)
            {
                if (!hit.approved)
                    unapproved.Add(hit.file + "(" + hit.line + "): " + hit.pattern + " [" + hit.pass + "]");
            }

            AddStage(report, StageJ3, unapproved.Count == 0, unapproved.Count == 0
                ? (report.silent.Count == 0
                    ? "黙って未ワープになる書き方は見つかりません。"
                    : "検出 " + report.silent.Count + " 件は、全て利用者が承認済みです。")
                : "生成に成功しても、ワープされないまま描かれる書き方があります:\n" + string.Join("\n", unapproved));
        }

        private static string ReadTextOrNull(string assetPath)
        {
            try
            {
                string full = Path.GetFullPath(assetPath);
                return File.Exists(full) ? File.ReadAllText(full) : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        // ── Shader Graph ─────────────────────────────────────

        private static void RunGraph(string path, OmniJudgeReport report, JudgeOptions options, bool full)
        {
            string text;
            try
            {
                text = File.ReadAllText(UnityAssetPathResolver.GetFullPath(path));
            }
            catch (Exception exception)
            {
                AddStage(report, StageG1, false, "Shader Graph を読めません: " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            // G1
            bool valid = OmniShaderPipelineValidator.TryValidatePath(path, out string validationError);
            AddStage(report, StageG1, valid, valid ? "URP の Shader Graph として検証できました。" : validationError);
            if (!valid) return;

            OmniJudgeStage g2 = null;
            string generated = null;
            if (full)
            {
                // G2: 注入の成功（失敗の理由は変換器が記録します）。
                RadialMaterialPreparationService.ClearShaderGenerationFailure();
                generated = OmniShaderGenerator.Generate(path);
                if (string.IsNullOrEmpty(generated))
                {
                    RadialMaterialPreparationService.TryGetShaderGenerationFailure(path, out string reason);
                    g2 = AddStage(report, StageG2, false, "Radial 用の Graph を作れませんでした。" +
                        (string.IsNullOrEmpty(reason) ? "（理由の記録がありません。Console の [RadialConverter] を確認してください）" : " " + reason));
                }
                else
                {
                    g2 = AddStage(report, StageG2, true, "注入して取り込めました: " + generated);
                    if (TryComputeOutputFingerprint(path, out string outputFingerprint)) report.outputFingerprint = outputFingerprint;
                }
            }

            // G3: 視線の警告が無い（確認済みなら尊重する）。
            OmniGraphViewWarnings.Result view = OmniGraphViewWarnings.Inspect(path, text);
            bool viewOk = !view.ShouldWarn;
            AddStage(report, StageG3, viewOk, viewOk
                ? (view.Report.Hazards.Count == 0
                    ? "変換器が直せない視線の使い方はありません。"
                    : "変換器が直せない視線の使い方がありますが、確認済みです。")
                : "変換器が直せない視線の使い方があります（Radial の写しでは、論理視線でなくラスタ視線になります）:\n" +
                  OmniGraphViewWarnings.DescribeHazards(view.Report.Hazards));

            // G5 は警告のみ。合否に入れない。
            List<string> cameraReads = FindCameraReadsInCustomFunctions(path, text);
            AddStage(report, StageG5, true, cameraReads.Count == 0
                ? "Custom Function の自作 HLSL に、カメラ位置を直接読む箇所は見つかりません。"
                : "警告: Custom Function の HLSL が、カメラ位置・視線を直接読んでいます（Radial ではラスタ側の値で、論理の値と食い違います）:\n" +
                  string.Join("\n", cameraReads));

            if (!full || g2 == null || !g2.ok || !viewOk) return;

            // G4
            RunCompile(generated, StageG4, report, options);

            // G5 を G4 の後ろへ並べ替える必要は無い。stages は実行順ではなく段の一覧で、Finish が最初の失敗を選ぶ。
        }

        // 論理の値と食い違う、カメラ・視線の直接の読み取りです。
        private static readonly HashSet<string> s_CameraReadIdentifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "_WorldSpaceCameraPos",
            "GetCameraPositionWS",
            "GetCurrentViewPosition",
            "GetWorldSpaceViewDir",
            "GetWorldSpaceNormalizeViewDir",
        };

        private static readonly Regex s_FunctionBody = new Regex(
            "\"m_FunctionBody\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.CultureInvariant);

        /// <summary>
        /// HLSL の本文から、カメラ位置・視線を直接読む識別子を探します（コメントと文字列は飛ばします）。純粋な関数です。
        /// </summary>
        internal static List<string> FindCameraReads(string hlsl)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(hlsl)) return found;
            List<HlslToken> tokens = HlslLexer.Tokenize(hlsl, 0, hlsl.Length);
            foreach (HlslToken token in tokens)
            {
                if (token.Kind != HlslTokenKind.Identifier) continue;
                string word = hlsl.Substring(token.Span.Start, token.Span.Length);
                if (s_CameraReadIdentifiers.Contains(word) && !found.Contains(word)) found.Add(word);
            }

            return found;
        }

        private static List<string> FindCameraReadsInCustomFunctions(string graphPath, string graphText)
        {
            var messages = new List<string>();
            // 本文を Graph に直接書いた Custom Function。
            foreach (Match match in s_FunctionBody.Matches(graphText))
            {
                string body = Regex.Unescape(match.Groups[1].Value);
                foreach (string word in FindCameraReads(body)) messages.Add(graphPath + " (Custom Function の本文): " + word);
            }

            // ファイルを指す Custom Function（と、Graph の依存にある自作 HLSL）。
            foreach (string dependency in AssetDatabase.GetDependencies(graphPath, true))
            {
                string extension = Path.GetExtension(dependency).ToLowerInvariant();
                if (extension != ".hlsl" && extension != ".cginc" && extension != ".hlslinc") continue;
                if (!OmniSilentWarpScanner.DefaultIsUserOwnedInclude(dependency)) continue;
                string body = ReadTextOrNull(dependency);
                if (body == null) continue;
                foreach (string word in FindCameraReads(body)) messages.Add(dependency + ": " + word);
            }

            return messages;
        }

        // ── コンパイル ───────────────────────────────────────

        private static void RunCompile(string generatedPath, string stageId, OmniJudgeReport report, JudgeOptions options)
        {
            if (options.SkipCompile)
            {
                AddStage(report, stageId, true, "未検査（SkipCompile）。この結果は『変換済み』として見せてはいけません。");
                return;
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            OmniGeneratedShaderCompileCheck.Result result = OmniGeneratedShaderCompileCheck.Run(shader, options.ShowProgress, null, options.IsCancelled);
            if (result.Cancelled)
            {
                options.Cancelled = true;
                AddStage(report, stageId, false, "コンパイル検査を中断しました（合否は不明です。失敗として扱わないでください）。");
                return;
            }

            report.compile.AddRange(result.Messages);
            if (result.Passed)
            {
                AddStage(report, stageId, true, "生成物は、全ての Pass が既定の keyword でコンパイルできます（" + result.CompiledStages + " 段）。");
                return;
            }

            var lines = new StringBuilder("生成物のコンパイルに失敗しました:");
            foreach (OmniJudgeCompileMessage message in result.Messages)
            {
                lines.Append('\n').Append(message.pass).Append(' ').Append(message.stage).Append(':');
                if (message.line > 0) lines.Append(message.line).Append(':');
                lines.Append(' ').Append(message.message);
            }

            AddStage(report, stageId, false, lines.ToString());
        }
    }
}
