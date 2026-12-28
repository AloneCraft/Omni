using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 開発専用の、変換保証表（<see cref="OmniConversionGuaranteeTable"/>）の更新器です。
    /// <para>
    /// 利用者と同じ門（<see cref="OmniShaderGenerator.Generate"/>、<see cref="OmniShaderGenerator.GenerateSsao"/>、
    /// <see cref="OmniConversionGuarantee.EvaluateVfxAssets"/>）で生成・評価し、比較 Scene を撮影して採点します。
    /// 表の行は、その門が記録した判定（元・出力・約束の版の指紋と規約）からだけ作ります。開発専用の別の経路で作った物には
    /// 保証を付けません。採点した系統の行・除外・files を丸ごと置き換え、他の系統は残します。
    /// </para>
    /// <para>
    /// 書いた後に表を読み直し、判定の置き場を空にして生成し直し、除外以外が全て「保証済み」になることを確かめます。
    /// 証跡は <c>TestResults/ConversionGuarantee/&lt;RunId&gt;/result.json</c>（Run ID は UTC）です。
    /// </para>
    /// </summary>
    internal static class OmniConversionGuaranteeUpdater
    {
        /// <summary>表の行を書いてよい Unity の版です。ほかの版では、表を書かずに止めます。</summary>
        internal const string TargetUnityVersion = "6000.6.8f1";
        internal const string DefaultFamilies = "urp,graph";
        internal const string EvidenceRoot = "TestResults/ConversionGuarantee";

        /// <summary>
        /// 合否によらず除外に載せる VFX の Module です（Unity 側の既知の問題で、標準の撮影でも何も描かれない）。
        /// この Module だけが使う出力の種類を除外にし、それを使う資産は「検査のみ合格」に留めます。
        /// </summary>
        internal const string ExcludedVfxModule = "05_UnlitCube";

        internal const string NoScorerReason = "P3: no automatic scorer yet";

        private static readonly string[] s_VerifiedPackages =
        {
            "com.unity.render-pipelines.universal",
            "com.unity.shadergraph",
            "com.unity.visualeffectgraph",
            "com.unity.render-pipelines.core",
            "com.unity.ugui",
        };

        // 行を作ってよい判定の理由です。指紋が表と合わないこと（新しく検証するので当然）だけを許し、
        // 範囲外の版・指紋が取れない・除外・表が読めない、のどれかが付いた判定からは行を作りません。
        private static readonly HashSet<OmniVerdictReason> s_RowReasons = new HashSet<OmniVerdictReason>
        {
            OmniVerdictReason.SourceNotVerified,
            OmniVerdictReason.ContractChanged,
            OmniVerdictReason.OutputMismatch,
            OmniVerdictReason.VfxOutputNotVerified,
        };

        internal enum Scope
        {
            Urp,
            Graph,
            Vfx,
        }

        /// <summary>判定から、ディスク上の今の元と出力の指紋を取り直します（書く直前の確認と files の一覧に使う）。</summary>
        internal delegate bool FingerprintProbe(OmniConversionVerdict verdict, out OmniFingerprint source,
            out OmniFingerprint output, out string error);

        [Serializable]
        private sealed class RunReport
        {
            public string runId;
            public string unityVersion;
            public string families;
            public string tablePath;
            public bool written;
            public bool gatePassed;
            public bool restoredPrevious;
            public string error;
            public List<string> packages = new List<string>();
            public List<FamilyReport> results = new List<FamilyReport>();
        }

        [Serializable]
        private sealed class FamilyReport
        {
            public string family;
            public bool passed;
            public string failure;
            public int rows;
            public int exclusions;
            public int files;
            public List<string> outputs = new List<string>();
            public List<OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore> modules =
                new List<OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore>();
            public List<VfxModuleVerification.ModuleResult> captures = new List<VfxModuleVerification.ModuleResult>();
            public List<OmniConversionVerdict> verdicts = new List<OmniConversionVerdict>();
            public List<OmniConversionVerdict> gate = new List<OmniConversionVerdict>();
        }

        [Serializable]
        private sealed class VerdictReport
        {
            public string unityVersion;
            public bool tableLoaded;
            public bool tableValid;
            public string tableError;
            public List<OmniConversionVerdict> verdicts = new List<OmniConversionVerdict>();
        }

        // 1つの系統の作業の状態です。
        private sealed class FamilyWork
        {
            public Scope Scope;
            public OmniConversionFamily Family;
            public string RuleId;
            public FamilyReport Report;
            public string Failure;
            public List<string> RowSources = new List<string>();
            public List<string> ExcludedSources = new List<string>();
            public List<OmniConversionGuaranteeTable.Row> Rows;
            public List<OmniConversionGuaranteeTable.Exclusion> Exclusions = new List<OmniConversionGuaranteeTable.Exclusion>();
            public List<OmniConversionGuaranteeTable.FileEntry> Files;
            public List<string> VfxOutputs = new List<string>();
            public List<string> VfxExcludedAssets = new List<string>();
            public bool Ok => Failure == null;

            public void Fail(string failure)
            {
                if (Failure == null) Failure = failure;
            }
        }

        /// <summary>
        /// 判定の置き場を、JSON で返します。生成も指紋の計算もしません（<c>report-conversion-verdicts</c>）。
        /// </summary>
        internal static string ReportVerdicts()
        {
            OmniConversionGuaranteeTable table = OmniConversionGuarantee.LoadedTable;
            var report = new VerdictReport
            {
                unityVersion = Application.unityVersion,
                tableLoaded = table != null,
                tableValid = table != null && table.IsValid,
                tableError = table?.Error,
            };
            report.verdicts.AddRange(OmniConversionGuarantee.Snapshot);
            return JsonUtility.ToJson(report, true);
        }

        /// <summary>
        /// 指定の系統（<c>"urp,graph"</c> の部分集合、または <c>"vfx"</c>）の行を作り直して表へ書きます。
        /// VFX は Module ごとに Play Mode をまたぐので、ほかと混ぜずに1回で流します。
        /// 前提が1つでも外れたら、何も書かずに例外で止めます。系統が1つでも不合格なら、合格した系統だけを書いてから
        /// 例外で止めます（不合格の系統の行は前のまま残ります）。書いた表で Gate が通らなければ、表を前のものへ戻して止めます。
        /// </summary>
        internal static IEnumerator Run(string families, Action<string> done)
        {
            if (!TryParseFamilies(families, out List<Scope> scopes, out string error))
                throw new ArgumentException(error, nameof(families));
            if (!TryCheckPreconditions(Application.unityVersion,
                    EditorApplication.isPlayingOrWillChangePlaymode, EditorApplication.isCompiling,
                    DirtySceneNames(), SceneManager.sceneCount, out error))
                throw new InvalidOperationException(error);
            if (OmniProductPaths.IsPackage)
                throw new InvalidOperationException("The guarantee table can only be updated in the development project.");
            OmniConversionGuaranteeTable current = OmniConversionGuaranteeTable.LoadShipped();
            if (current == null || !current.IsValid)
                throw new InvalidOperationException(
                    "The shipped guarantee table is invalid; fix it before updating: " + current?.Error);

            string runId = NewRunId(DateTime.UtcNow);
            string evidence = EvidenceRoot + "/" + runId;
            Directory.CreateDirectory(Path.GetFullPath(evidence));
            var report = new RunReport
            {
                runId = runId,
                unityVersion = Application.unityVersion,
                families = string.Join(",", scopes.Select(ScopeName)),
                tablePath = OmniProductPaths.Combine(OmniConversionGuaranteeTable.RelativePath),
            };
            IReadOnlyList<string> packages = InstalledPackages();
            report.packages.AddRange(packages);
            var works = scopes.Select(CreateWork).ToList();
            report.results.AddRange(works.Select(work => work.Report));

            try
            {
                // 1. 利用者と同じ門で生成し（または VFX を評価し）、変換不能が無いことと、2回の生成で出力が同じことを確かめます。
                Dictionary<string, string> firstOutputs = GenerateThroughGate(works, true);
                Dictionary<string, string> secondOutputs = GenerateThroughGate(works, false);
                foreach (FamilyWork work in works.Where(work => work.Ok && work.Scope != Scope.Vfx))
                {
                    foreach (string source in work.RowSources.Concat(work.ExcludedSources))
                    {
                        string item = ItemOf(source);
                        firstOutputs.TryGetValue(item, out string first);
                        secondOutputs.TryGetValue(item, out string second);
                        if (string.IsNullOrEmpty(first) || !string.Equals(first, second, StringComparison.Ordinal))
                            work.Fail("Generation is not deterministic for " + source + " (" + first + " / " + second + ").");
                    }
                }

                // 2. 比較 Scene を撮影して採点します。背景だけの一致は、各採点器が前景の画素数で落とします。
                foreach (FamilyWork work in works.Where(work => work.Ok))
                {
                    switch (work.Scope)
                    {
                        case Scope.Urp:
                        {
                            // Scene BRG が引き受ける列は、Shader が使えるようになった直後は Editor が更新するまで描かれないので、
                            // 更新を進めながら撮る（待たずに撮ると、描かれているはずの列が前景不足で不合格になる）。
                            IReadOnlyList<OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore> scores = null;
                            yield return Catching(
                                OmniStandardUrpShaderVerificationBuilder.ScoreModulesForGuaranteeRoutine(
                                    evidence + "/urp", result => scores = result),
                                exception => work.Fail("Module scoring threw: " + exception.Message));
                            if (work.Ok && scores != null) CheckUrpScores(work, scores);
                            break;
                        }
                        case Scope.Graph:
                        {
                            var results = new List<VfxModuleVerification.ModuleResult>();
                            yield return Catching(ShaderGraphModuleVerification.RunRoutine(runId, results, _ => { }),
                                exception => work.Fail("Shader Graph scoring threw: " + exception.Message));
                            work.Report.captures.AddRange(results);
                            if (work.Ok) CheckGraphResults(work, results);
                            break;
                        }
                        case Scope.Vfx:
                        {
                            var results = new List<VfxModuleVerification.ModuleResult>();
                            yield return Catching(VfxModuleVerification.RunPlayRoutine(null, runId, results, _ => { }),
                                exception => work.Fail("VFX scoring threw: " + exception.Message));
                            work.Report.captures.AddRange(results);
                            if (work.Ok) CheckVfxResults(work, results);
                            break;
                        }
                    }
                }

                // 3. 採点の後の門の記録から行を作ります（VFX は Play Mode を出た後に評価し直す）。
                if (works.Any(work => work.Ok && work.Scope == Scope.Vfx))
                {
                    OmniConversionGuarantee.ClearForUpdater();
                    EvaluateVfx(works.First(work => work.Scope == Scope.Vfx));
                }

                IReadOnlyList<OmniConversionVerdict> snapshot = OmniConversionGuarantee.Snapshot;
                foreach (FamilyWork work in works.Where(work => work.Ok))
                {
                    work.Report.verdicts.AddRange(snapshot.Where(verdict => verdict.family == work.Family));
                    if (work.Scope != Scope.Vfx)
                    {
                        foreach (string source in work.RowSources)
                        {
                            OmniConversionVerdict verdict = snapshot.FirstOrDefault(item => item.item == ItemOf(source));
                            if (verdict != null && secondOutputs.TryGetValue(verdict.item, out string expected) &&
                                !string.Equals(expected, verdict.outputFingerprint, StringComparison.Ordinal))
                                work.Fail("Output changed during scoring: " + source);
                        }
                    }
                    if (!work.Ok) continue;
                    IReadOnlyList<string> rowItems = work.Scope == Scope.Vfx
                        ? work.RowSources.Select(path => OmniConversionRuleRegistry.ForVfxAsset(path).Item).ToArray()
                        : work.RowSources.Select(ItemOf).ToArray();
                    if (!TryBuildRows(work.Family, work.RuleId, snapshot, rowItems, ProbeDisk, Application.unityVersion,
                            packages, runId, work.VfxOutputs, out work.Rows, out work.Files, out string rowError))
                    {
                        work.Fail(rowError);
                        continue;
                    }
                    AddExclusions(work, runId);
                    work.Report.rows = work.Rows.Count;
                    work.Report.exclusions = work.Exclusions.Count;
                    work.Report.files = work.Files.Count;
                    work.Report.outputs.AddRange(work.VfxOutputs);
                }

                // 4. 合格した系統だけを表へ書きます。
                List<FamilyWork> passed = works.Where(work => work.Ok).ToList();
                if (passed.Count > 0)
                {
                    OmniConversionGuaranteeTable merged = Merge(current,
                        passed.Select(work => work.Family).ToArray(),
                        passed.SelectMany(work => work.Rows),
                        passed.SelectMany(work => work.Exclusions),
                        passed.SelectMany(work => work.Files),
                        KnownRules());
                    if (merged == null || !merged.IsValid)
                        throw new InvalidOperationException("The merged guarantee table is invalid: " + merged?.Error);
                    string fullPath = OmniProductPaths.CombineAbsolute(OmniConversionGuaranteeTable.RelativePath);
                    if (!OmniConversionGuaranteeTable.TryWrite(fullPath, merged, out string writeError))
                        throw new InvalidOperationException("Could not write the guarantee table: " + writeError);
                    AssetDatabase.ImportAsset(report.tablePath, ImportAssetOptions.ForceSynchronousImport);
                    report.written = true;

                    // 5. P3 の Gate: 表を読み直し、置き場を空にして生成し直し、除外以外が全て「保証済み」になること。
                    report.gatePassed = VerifyGate(passed);
                    if (!report.gatePassed)
                    {
                        // 書いた行で保証済みにならないなら、前の表へ戻す（確かめられなかった行を残さない）。
                        if (!OmniConversionGuaranteeTable.TryWrite(fullPath, current, out string restoreError))
                            throw new InvalidOperationException(
                                "The gate failed and the previous guarantee table could not be restored: " + restoreError);
                        AssetDatabase.ImportAsset(report.tablePath, ImportAssetOptions.ForceSynchronousImport);
                        report.restoredPrevious = true;
                    }
                }

                if (works.Any(work => !work.Ok))
                {
                    report.error = string.Join(" | ", works.Where(work => !work.Ok)
                        .Select(work => work.Report.family + ": " + work.Failure));
                }
            }
            finally
            {
                foreach (FamilyWork work in works)
                {
                    work.Report.passed = work.Ok;
                    work.Report.failure = work.Failure;
                }
                WriteEvidence(evidence, report);
            }

            string summary = Summarize(report);
            done?.Invoke(summary);
            if (works.Any(work => !work.Ok) || !report.gatePassed)
                throw new InvalidOperationException(summary);
        }

        /// <summary>
        /// 系統の指定を読みます。空なら <see cref="DefaultFamilies"/>。<c>urp</c>・<c>graph</c> の組か、<c>vfx</c> 単独だけを受け付けます。
        /// </summary>
        internal static bool TryParseFamilies(string families, out List<Scope> scopes, out string error)
        {
            scopes = new List<Scope>();
            error = null;
            string text = string.IsNullOrWhiteSpace(families) ? DefaultFamilies : families;
            foreach (string token in text.Split(','))
            {
                string name = token.Trim();
                Scope scope;
                if (string.Equals(name, "urp", StringComparison.Ordinal)) scope = Scope.Urp;
                else if (string.Equals(name, "graph", StringComparison.Ordinal)) scope = Scope.Graph;
                else if (string.Equals(name, "vfx", StringComparison.Ordinal)) scope = Scope.Vfx;
                else
                {
                    error = "Unknown family '" + name + "'. Use urp, graph, urp,graph or vfx.";
                    return false;
                }
                if (!scopes.Contains(scope)) scopes.Add(scope);
            }
            if (scopes.Contains(Scope.Vfx) && scopes.Count > 1)
            {
                error = "Run vfx separately: it enters Play Mode for each module.";
                return false;
            }
            return true;
        }

        /// <summary>更新の前提です。どれか1つでも外れたら false と理由を返します。</summary>
        internal static bool TryCheckPreconditions(string unityVersion, bool playingOrWillChange, bool compiling,
            IReadOnlyList<string> dirtyScenes, int loadedSceneCount, out string reason)
        {
            if (!string.Equals(unityVersion, TargetUnityVersion, StringComparison.Ordinal))
            {
                reason = "The guarantee table is written only on Unity " + TargetUnityVersion + " (this is " + unityVersion + ").";
                return false;
            }
            if (playingOrWillChange)
            {
                // ActiveScene が空の Play は、他のセッションのテストかもしれないので触らない。
                reason = "Exit Play Mode first (a Play session may belong to another test run).";
                return false;
            }
            if (compiling)
            {
                reason = "Wait for script compilation to finish.";
                return false;
            }
            if (dirtyScenes != null && dirtyScenes.Count > 0)
            {
                reason = "Loaded Scenes have unsaved changes: " + string.Join(", ", dirtyScenes);
                return false;
            }
            if (loadedSceneCount != 1)
            {
                reason = "Exactly one Scene must be loaded (found " + loadedSceneCount + "); other Scenes would be captured too.";
                return false;
            }
            reason = null;
            return true;
        }

        /// <summary>Run ID（UTC の <c>yyyyMMdd-HHmmss</c>）です。<paramref name="now"/> が現地時刻なら UTC へ直します。</summary>
        internal static string NewRunId(DateTime now)
        {
            DateTime utc = now.Kind == DateTimeKind.Local ? now.ToUniversalTime() : now;
            return utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 門が記録した判定だけから、1つの系統の行と files を作ります。<paramref name="items"/> の全てに、この領域の門が記録した
        /// 判定（SessionState から戻したものは不可）があり、変換不能でなく、規約の範囲に合い、指紋が揃い、ディスク上の今の指紋が
        /// 判定と同じであることを求めます。1つでも外れたら行を作らずに false を返します（部分的な表にしない）。
        /// </summary>
        internal static bool TryBuildRows(OmniConversionFamily family, string ruleId,
            IReadOnlyList<OmniConversionVerdict> verdicts, IReadOnlyCollection<string> items, FingerprintProbe probe,
            string unityVersion, IReadOnlyList<string> packages, string runId, IReadOnlyList<string> vfxOutputs,
            out List<OmniConversionGuaranteeTable.Row> rows, out List<OmniConversionGuaranteeTable.FileEntry> files,
            out string error)
        {
            rows = null;
            files = null;
            if (items == null || items.Count == 0)
            {
                error = "No items to verify for " + family + ".";
                return false;
            }
            var rowsByItem = new Dictionary<string, OmniConversionGuaranteeTable.Row>(StringComparer.Ordinal);
            var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string item in items)
            {
                OmniConversionVerdict[] matches = (verdicts ?? Array.Empty<OmniConversionVerdict>())
                    .Where(verdict => verdict != null && string.Equals(verdict.item, item, StringComparison.Ordinal))
                    .ToArray();
                if (matches.Length != 1)
                {
                    error = "Expected one verdict recorded by the conversion gate for " + item + ", found " + matches.Length + ".";
                    return false;
                }
                OmniConversionVerdict verdict = matches[0];
                if (!TryCheckVerdict(verdict, family, ruleId, unityVersion, out error)) return false;
                if (probe == null)
                {
                    error = "No fingerprint probe was given.";
                    return false;
                }
                if (!probe(verdict, out OmniFingerprint source, out OmniFingerprint output, out string probeError))
                {
                    error = "Could not recompute the fingerprints of " + item + ": " + probeError;
                    return false;
                }
                if (source == null || output == null ||
                    !string.Equals(source.Value, verdict.sourceFingerprint, StringComparison.Ordinal))
                {
                    error = "The source of " + item + " changed after it was generated.";
                    return false;
                }
                if (!string.Equals(output.Value, verdict.outputFingerprint, StringComparison.Ordinal))
                {
                    error = "The generated output of " + item + " changed on disk after it was generated.";
                    return false;
                }
                foreach (OmniFingerprintEntry entry in source.Entries.Concat(output.Entries))
                {
                    if (entry.Kind != OmniFingerprintEntryKind.File ||
                        entry.Key.StartsWith("Assets/Radial/", StringComparison.Ordinal)) continue;
                    if (hashes.TryGetValue(entry.Key, out string known) && !string.Equals(known, entry.Hash, StringComparison.Ordinal))
                    {
                        error = "The file " + entry.Key + " has two different hashes in one run.";
                        return false;
                    }
                    hashes[entry.Key] = entry.Hash;
                }

                string rowItem = string.IsNullOrEmpty(verdict.rowItem) ? verdict.item : verdict.rowItem;
                var row = new OmniConversionGuaranteeTable.Row
                {
                    Family = family,
                    Item = rowItem,
                    Rule = ruleId,
                    Contract = verdict.contract,
                    Source = verdict.sourceFingerprint,
                    Output = verdict.outputFingerprint,
                    Unity = unityVersion,
                    RunId = runId,
                    Outputs = (vfxOutputs ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal)
                        .OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                    Packages = (packages ?? Array.Empty<string>()).OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                };
                if (rowsByItem.TryGetValue(rowItem, out OmniConversionGuaranteeTable.Row existing))
                {
                    // Terrain の閉包の4本や VFX の資産は、同じ行を共有する。値が食い違えば、どれも書かない。
                    if (!string.Equals(existing.Contract, row.Contract, StringComparison.Ordinal) ||
                        !string.Equals(existing.Source, row.Source, StringComparison.Ordinal) ||
                        !string.Equals(existing.Output, row.Output, StringComparison.Ordinal))
                    {
                        error = "Items sharing the row " + rowItem + " disagree on their fingerprints.";
                        return false;
                    }
                    continue;
                }
                rowsByItem.Add(rowItem, row);
            }

            // 表は、変更していない組み込みパッケージを使う利用者の環境で照合されます。この領域が組み込みの原本と違う入力
            // （埋め込みで直した universal-config など）で作った行は、利用者の環境では一致しないので、書きません。
            var differing = new List<string>();
            foreach (KeyValuePair<string, string> pair in hashes)
            {
                string builtIn = BuiltInPackageHash(pair.Key);
                if (builtIn != null && !string.Equals(builtIn, pair.Value, StringComparison.Ordinal)) differing.Add(pair.Key);
            }
            if (differing.Count > 0)
            {
                error = "These input files differ from the built-in package originals of this Unity: " +
                    string.Join(", ", differing.Take(5)) + (differing.Count > 5 ? " (+" + (differing.Count - 5) + ")" : "") +
                    ". A table written here would not match a project that uses the unmodified packages. Run the update in a project " +
                    "that uses the unmodified built-in packages (for example, without an embedded com.unity.render-pipelines.universal-config).";
                return false;
            }

            rows = rowsByItem.Values.OrderBy(row => row.Item, StringComparer.Ordinal).ToList();
            files = hashes.Select(pair => new OmniConversionGuaranteeTable.FileEntry
            {
                Family = family,
                Key = pair.Key,
                Hash = pair.Value,
            }).ToList();
            error = null;
            return true;
        }

        private static Func<string, string> s_BuiltInHashOverride;

        /// <summary>試験用に、組み込みパッケージの原本の指紋の取り方を差し替えます（鍵 → hash。確かめられない物は null）。</summary>
        internal static IDisposable OverrideBuiltInPackageHashForTests(Func<string, string> hashOf)
        {
            Func<string, string> previous = s_BuiltInHashOverride;
            s_BuiltInHashOverride = hashOf;
            return new Restore(() => s_BuiltInHashOverride = previous);
        }

        private sealed class Restore : IDisposable
        {
            private Action m_Action;
            internal Restore(Action action) => m_Action = action;

            public void Dispose()
            {
                m_Action?.Invoke();
                m_Action = null;
            }
        }

        /// <summary>
        /// 論理パス <c>Packages/&lt;name&gt;/&lt;相対&gt;</c> のファイルを、この Unity の組み込みパッケージの原本から指紋にします。
        /// 組み込みでないパッケージや <c>Packages/</c> 以外の鍵は確かめられないので null、原本に無いファイルは空文字列（一致しない）です。
        /// </summary>
        private static string BuiltInPackageHash(string key)
        {
            if (s_BuiltInHashOverride != null) return s_BuiltInHashOverride(key);
            const string prefix = "Packages/";
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) return null;
            string rest = key.Substring(prefix.Length);
            int slash = rest.IndexOf('/');
            if (slash <= 0) return null;
            string folder = Path.Combine(EditorApplication.applicationContentsPath, "Resources", "PackageManager",
                "BuiltInPackages", rest.Substring(0, slash));
            if (!Directory.Exists(folder)) return null;
            string path = Path.Combine(folder, rest.Substring(slash + 1));
            return File.Exists(path) && OmniFingerprintText.TryHashFile(path, false, out string hash, out _) ? hash : string.Empty;
        }

        private static bool TryCheckVerdict(OmniConversionVerdict verdict, OmniConversionFamily family, string ruleId,
            string unityVersion, out string error)
        {
            string item = verdict.item;
            if (verdict.restored)
                error = item + ": the verdict was restored from the session, not recorded by the gate in this domain.";
            else if (verdict.family != family)
                error = item + ": the verdict belongs to " + verdict.family + ", not " + family + ".";
            else if (verdict.kind == OmniConversionVerdictKind.Unconvertible)
                error = item + ": unconvertible (" + string.Join(",", verdict.reasons) + " " + verdict.detail + ").";
            else if (verdict.match != OmniRuleMatch.InRange)
                error = item + ": the installed version is not in the range of a rule (" + verdict.match + ").";
            else if (!string.Equals(verdict.ruleId, ruleId, StringComparison.Ordinal))
                error = item + ": converted with " + verdict.ruleId + ", expected " + ruleId + ".";
            else if (!string.Equals(verdict.unityVersion, unityVersion, StringComparison.Ordinal))
                error = item + ": recorded on Unity " + verdict.unityVersion + ", expected " + unityVersion + ".";
            else if (string.IsNullOrEmpty(verdict.sourceFingerprint) || string.IsNullOrEmpty(verdict.outputFingerprint) ||
                     string.IsNullOrEmpty(verdict.contract))
                error = item + ": the fingerprints are incomplete (" + verdict.detail + ").";
            else if (verdict.reasons != null && verdict.reasons.Any(reason => !s_RowReasons.Contains(reason)))
                error = item + ": the verdict carries reasons that forbid a row (" + string.Join(",", verdict.reasons) + ").";
            else
                error = null;
            return error == null;
        }

        /// <summary>
        /// <paramref name="scored"/> の系統の行・除外・files を新しいもので丸ごと置き換え、他の系統は今の表のまま残します。
        /// 今の表が無効、または新しいものに採点していない系統が混ざるときは、無効な表を返します（書かせない）。
        /// </summary>
        internal static OmniConversionGuaranteeTable Merge(OmniConversionGuaranteeTable current,
            IReadOnlyCollection<OmniConversionFamily> scored,
            IEnumerable<OmniConversionGuaranteeTable.Row> rows,
            IEnumerable<OmniConversionGuaranteeTable.Exclusion> exclusions,
            IEnumerable<OmniConversionGuaranteeTable.FileEntry> files,
            IReadOnlyDictionary<string, OmniConversionFamily> knownRules)
        {
            if (current == null || !current.IsValid)
                return OmniConversionGuaranteeTable.Invalid("The current table is invalid: " + current?.Error);
            if (scored == null || scored.Count == 0)
                return OmniConversionGuaranteeTable.Invalid("No family was scored.");
            var newRows = (rows ?? Enumerable.Empty<OmniConversionGuaranteeTable.Row>()).ToList();
            var newExclusions = (exclusions ?? Enumerable.Empty<OmniConversionGuaranteeTable.Exclusion>()).ToList();
            var newFiles = (files ?? Enumerable.Empty<OmniConversionGuaranteeTable.FileEntry>()).ToList();
            if (newRows.Any(row => !scored.Contains(row.Family)) ||
                newExclusions.Any(exclusion => !scored.Contains(exclusion.Family)) ||
                newFiles.Any(file => !scored.Contains(file.Family)))
                return OmniConversionGuaranteeTable.Invalid("New entries belong to a family that was not scored.");

            return OmniConversionGuaranteeTable.Create(
                current.Rows.Where(row => !scored.Contains(row.Family)).Concat(newRows),
                current.Exclusions.Where(exclusion => !scored.Contains(exclusion.Family)).Concat(newExclusions),
                current.Files.Where(file => !scored.Contains(file.Family)).Concat(newFiles),
                knownRules);
        }

        private static FamilyWork CreateWork(Scope scope)
        {
            var work = new FamilyWork { Scope = scope };
            switch (scope)
            {
                case Scope.Urp:
                    work.Family = OmniConversionFamily.UrpShaderLab;
                    work.RuleId = OmniConversionRuleRegistry.UrpRuleId;
                    work.RowSources.AddRange(OmniStandardUrpSources.ModuleSources);
                    work.ExcludedSources.Add(OmniStandardUrpSources.Ssao);
                    work.ExcludedSources.Add(OmniStandardUrpSources.ScreenSpaceShadows);
                    work.ExcludedSources.Add(OmniStandardUrpSources.TerrainDetailLit);
                    break;
                case Scope.Graph:
                    work.Family = OmniConversionFamily.UrpShaderGraph;
                    work.RuleId = OmniConversionRuleRegistry.GraphRuleId;
                    work.RowSources.AddRange(OmniStandardUrpSources.StandardGraphs);
                    work.ExcludedSources.Add(OmniStandardUrpSources.DecalGraph);
                    break;
                default:
                    work.Family = OmniConversionFamily.Vfx;
                    work.RuleId = OmniConversionRuleRegistry.VfxRuleId;
                    foreach ((string module, string assetPath, _) in VfxModuleVerification.ModuleFixtures())
                    {
                        if (string.Equals(module, ExcludedVfxModule, StringComparison.Ordinal))
                            work.VfxExcludedAssets.Add(assetPath);
                        else
                            work.RowSources.Add(assetPath);
                    }
                    if (work.VfxExcludedAssets.Count != 1)
                        work.Fail("The excluded VFX module " + ExcludedVfxModule + " is not defined.");
                    break;
            }
            work.Report = new FamilyReport { family = work.Family.ToString() };
            return work;
        }

        // 門を通して生成し、項目 → 出力の指紋を返します。変換不能や記録の無い項目があれば、その系統を不合格にします。
        private static Dictionary<string, string> GenerateThroughGate(List<FamilyWork> works, bool first)
        {
            OmniConversionGuarantee.ClearForUpdater();
            var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (FamilyWork work in works.Where(work => work.Ok))
            {
                if (work.Scope == Scope.Vfx)
                {
                    // VFX の写しは、合っていれば作り直さない。最初の1回だけ評価して変換不能を先に見る。
                    if (first) EvaluateVfx(work);
                    continue;
                }

                var generated = new HashSet<string>(StringComparer.Ordinal);
                foreach (string source in work.RowSources.Concat(work.ExcludedSources))
                {
                    if (!OmniConversionRuleRegistry.TryClassify(source, out OmniConversionItem item))
                    {
                        work.Fail("The conversion rules do not classify " + source + ".");
                        break;
                    }
                    if (!generated.Contains(source))
                    {
                        string result = string.Equals(source, OmniStandardUrpSources.Ssao, StringComparison.Ordinal)
                            ? OmniShaderGenerator.GenerateSsao()
                            : string.Equals(source, OmniStandardUrpSources.ScreenSpaceShadows, StringComparison.Ordinal)
                                ? OmniShaderGenerator.GenerateScreenSpaceShadows()
                                : OmniShaderGenerator.Generate(source);
                        if (string.IsNullOrEmpty(result))
                        {
                            work.Fail("The conversion gate returned no output for " + source + ".");
                            break;
                        }
                        // Terrain は1回の生成で閉包の4本を記録する。
                        foreach (string unit in item.UnitSources) generated.Add(unit);
                        generated.Add(source);
                    }
                    if (!OmniConversionGuarantee.TryGetVerdict(item.Item, out OmniConversionVerdict verdict) || verdict == null)
                    {
                        work.Fail("The conversion gate recorded no verdict for " + source + ".");
                        break;
                    }
                    if (verdict.kind == OmniConversionVerdictKind.Unconvertible)
                    {
                        work.Fail(source + " is unconvertible: " + string.Join(",", verdict.reasons) + " " + verdict.detail);
                        break;
                    }
                    outputs[item.Item] = verdict.outputFingerprint;
                }
            }
            return outputs;
        }

        private static void EvaluateVfx(FamilyWork work)
        {
            string[] assetPaths = work.RowSources.Concat(work.VfxExcludedAssets).ToArray();
            if (!RadialVfxBackend.GenerateForAssetPaths(assetPaths, out string copyError)) work.Fail(copyError);
            OmniConversionGuarantee.EvaluateVfxAssets(assetPaths);
            foreach (string assetPath in work.RowSources.Concat(work.VfxExcludedAssets))
            {
                string item = OmniConversionRuleRegistry.ForVfxAsset(assetPath).Item;
                if (!OmniConversionGuarantee.TryGetVerdict(item, out OmniConversionVerdict verdict) || verdict == null)
                {
                    work.Fail("The VFX evaluation recorded no verdict for " + assetPath + ".");
                    return;
                }
                if (verdict.kind == OmniConversionVerdictKind.Unconvertible)
                {
                    work.Fail(assetPath + " is unconvertible: " + string.Join(",", verdict.reasons) + " " + verdict.detail);
                    return;
                }
            }
        }

        private static void CheckUrpScores(FamilyWork work,
            IReadOnlyList<OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore> scores)
        {
            work.Report.modules.AddRange(scores);
            string[] missing = work.RowSources
                .Where(source => !scores.Any(score => string.Equals(score.sourcePath, source, StringComparison.Ordinal)))
                .ToArray();
            if (missing.Length > 0)
                work.Fail("Modules were not scored: " + string.Join(", ", missing));
            string[] failed = scores.Where(score => !score.passed).Select(score => score.module + " (" + score.failure + ")").ToArray();
            if (failed.Length > 0)
                work.Fail("Modules failed: " + string.Join("; ", failed));
        }

        private static void CheckGraphResults(FamilyWork work, List<VfxModuleVerification.ModuleResult> results)
        {
            foreach (string graph in work.RowSources)
            {
                VfxModuleVerification.ModuleResult[] matches = results
                    .Where(result => string.Equals(result.context, graph, StringComparison.Ordinal)).ToArray();
                if (matches.Length != 1)
                    work.Fail("Shader Graph module was not scored exactly once: " + graph + " (" + matches.Length + ")");
                else if (!matches[0].passed)
                    work.Fail("Shader Graph module failed: " + graph);
            }
        }

        private static void CheckVfxResults(FamilyWork work, List<VfxModuleVerification.ModuleResult> results)
        {
            var outputs = new SortedSet<string>(StringComparer.Ordinal);
            foreach ((string module, string assetPath, _) in VfxModuleVerification.ModuleFixtures())
            {
                if (string.Equals(module, ExcludedVfxModule, StringComparison.Ordinal)) continue;
                VfxModuleVerification.ModuleResult[] matches = results
                    .Where(result => string.Equals(result.module, module, StringComparison.Ordinal)).ToArray();
                if (matches.Length != 1)
                {
                    work.Fail("VFX module was not scored exactly once: " + module + " (" + matches.Length + ")");
                    continue;
                }
                if (!matches[0].passed)
                {
                    work.Fail("VFX module failed: " + module);
                    continue;
                }
                if (!OmniSourceFingerprints.TryVfxOutputTypes(assetPath, out IReadOnlyList<string> types, out string error))
                {
                    work.Fail("Could not read the output types of " + assetPath + ": " + error);
                    continue;
                }
                outputs.UnionWith(types);
            }
            if (outputs.Count == 0) work.Fail("No VFX output type was verified.");
            work.VfxOutputs.AddRange(outputs);
        }

        private static void AddExclusions(FamilyWork work, string runId)
        {
            if (work.Scope == Scope.Vfx)
            {
                // 05 の資産だけが使う出力の種類を除外に載せる。合格した Module が使う種類は除外にしない。
                var excluded = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string assetPath in work.VfxExcludedAssets)
                {
                    if (!OmniSourceFingerprints.TryVfxOutputTypes(assetPath, out IReadOnlyList<string> types, out string error))
                    {
                        work.Fail("Could not read the output types of " + assetPath + ": " + error);
                        return;
                    }
                    excluded.UnionWith(types.Where(type => !work.VfxOutputs.Contains(type)));
                }
                foreach (string type in excluded)
                {
                    work.Exclusions.Add(new OmniConversionGuaranteeTable.Exclusion
                    {
                        Family = work.Family,
                        Item = type,
                        Rule = work.RuleId,
                        Reason = ExcludedVfxModule + ": known Unity-side issue (renders nothing even without Radial on VFX Graph 17.6)",
                        RunId = runId,
                    });
                }
                return;
            }

            foreach (string source in work.ExcludedSources)
            {
                OmniConversionRuleRegistry.TryClassify(source, out OmniConversionItem item);
                work.Exclusions.Add(new OmniConversionGuaranteeTable.Exclusion
                {
                    Family = work.Family,
                    Item = item != null && !string.IsNullOrEmpty(item.RowItem) ? item.RowItem : source,
                    Rule = work.RuleId,
                    Reason = NoScorerReason,
                    RunId = runId,
                });
            }
        }

        // 書いた表で、利用者と同じ門をもう一度通し、除外以外が全て「保証済み」になることを確かめます。
        private static bool VerifyGate(List<FamilyWork> works)
        {
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.LoadShipped();
            if (table == null || !table.IsValid)
            {
                foreach (FamilyWork work in works) work.Fail("The written table does not reload: " + table?.Error);
                return false;
            }

            var gateWorks = works.Select(work => work).ToList();
            GenerateThroughGate(gateWorks.Where(work => work.Scope != Scope.Vfx).ToList(), false);
            foreach (FamilyWork work in gateWorks.Where(work => work.Ok && work.Scope == Scope.Vfx)) EvaluateVfx(work);

            IReadOnlyList<OmniConversionVerdict> snapshot = OmniConversionGuarantee.Snapshot;
            bool passed = true;
            foreach (FamilyWork work in gateWorks)
            {
                work.Report.gate.AddRange(snapshot.Where(verdict => verdict.family == work.Family));
                IEnumerable<string> guaranteed = work.Scope == Scope.Vfx
                    ? work.RowSources.Select(path => OmniConversionRuleRegistry.ForVfxAsset(path).Item)
                    : work.RowSources.Select(ItemOf);
                IEnumerable<string> excluded = work.Scope == Scope.Vfx
                    ? work.VfxExcludedAssets.Select(path => OmniConversionRuleRegistry.ForVfxAsset(path).Item)
                    : work.ExcludedSources.Select(ItemOf);
                foreach (string item in guaranteed)
                {
                    OmniConversionVerdict verdict = snapshot.FirstOrDefault(value => value.item == item);
                    if (verdict == null || verdict.kind != OmniConversionVerdictKind.Guaranteed)
                    {
                        work.Fail("Gate: " + item + " is " + (verdict == null ? "missing" : verdict.kind + " (" +
                            string.Join(",", verdict.reasons) + ")") + " after the table was written.");
                        passed = false;
                    }
                }
                foreach (string item in excluded)
                {
                    OmniConversionVerdict verdict = snapshot.FirstOrDefault(value => value.item == item);
                    if (verdict == null || verdict.kind != OmniConversionVerdictKind.ValidatedOnly ||
                        !verdict.reasons.Contains(OmniVerdictReason.Excluded))
                    {
                        work.Fail("Gate: excluded " + item + " is " + (verdict == null ? "missing" : verdict.kind + " (" +
                            string.Join(",", verdict.reasons) + ")") + ".");
                        passed = false;
                    }
                }
            }
            return passed;
        }

        // 判定から、ディスク上の今の元と出力の指紋を取り直します。門と同じ公開の計算を使い、生成はしません。
        private static bool ProbeDisk(OmniConversionVerdict verdict, out OmniFingerprint source, out OmniFingerprint output,
            out string error)
        {
            source = null;
            output = null;
            if (!OmniConversionRuleRegistry.TryGet(verdict.ruleId, out OmniConversionRule rule))
            {
                error = "Unknown rule " + verdict.ruleId;
                return false;
            }
            if (verdict.family == OmniConversionFamily.Vfx)
            {
                if (!OmniSourceFingerprints.TryVfxSource(rule.TemplateSetId, OmniVfxCopyBuilder.Version,
                        out source, out error)) return false;
                output = OmniSourceFingerprints.VfxOutput(OmniVfxCopyBuilder.Version);
                error = output == null ? "No VFX output fingerprint." : null;
                return output != null;
            }

            if (!OmniConversionRuleRegistry.TryClassify(verdict.item, out OmniConversionItem item) ||
                item == null || item.UnitSources == null || item.UnitSources.Count == 0)
            {
                error = "Not classified: " + verdict.item;
                return false;
            }
            switch (verdict.family)
            {
                case OmniConversionFamily.UrpShaderLab:
                {
                    if (!OmniSourceFingerprints.TryShaderLabSource(item.UnitSources, out source, out error)) return false;
                    string[] outputs = item.UnitSources.Select(RadialMaterialConverter.GetOmniOutputPath).ToArray();
                    return OmniSourceFingerprints.TryShaderLabOutput(outputs, rule.OutputFormat, out output, out error);
                }
                case OmniConversionFamily.UrpShaderGraph:
                case OmniConversionFamily.Tmp:
                {
                    string graph = item.UnitSources[0];
                    if (!OmniSourceFingerprints.TryGraphSource(graph, rule.TemplateSetId, out source, out error)) return false;
                    return OmniSourceFingerprints.TryGraphOutput(RadialMaterialConverter.GetOmniOutputPath(graph),
                        rule.OutputFormat, out output, out error);
                }
                default:
                    error = "Unknown family " + verdict.family;
                    return false;
            }
        }

        private static string ItemOf(string source)
        {
            return OmniConversionRuleRegistry.TryClassify(source, out OmniConversionItem item) && item != null
                ? item.Item
                : source;
        }

        private static IReadOnlyDictionary<string, OmniConversionFamily> KnownRules()
        {
            return OmniConversionRuleRegistry.All.ToDictionary(rule => rule.Id, rule => rule.Family, StringComparer.Ordinal);
        }

        private static IReadOnlyList<string> InstalledPackages()
        {
            var packages = new List<string>();
            foreach (string name in s_VerifiedPackages)
            {
                UnityEditor.PackageManager.PackageInfo info =
                    UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + name + "/package.json");
                if (info != null) packages.Add(name + "@" + info.version);
            }
            packages.Sort(StringComparer.Ordinal);
            return packages;
        }

        private static string[] DirtySceneNames()
        {
            return Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
        }

        private static string ScopeName(Scope scope) => scope.ToString().ToLowerInvariant();

        /// <summary>
        /// 入れ子のコルーチンを自分で回し、例外を <paramref name="failed"/> へ渡します。例外のときは積んだコルーチンを全て
        /// Dispose して、各採点器の finally（Scene の構成と Enter Play Mode Options の復元）を走らせます。
        /// </summary>
        private static IEnumerator Catching(IEnumerator routine, Action<Exception> failed)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0)
            {
                IEnumerator current = stack.Peek();
                bool moved;
                try
                {
                    moved = current.MoveNext();
                }
                catch (Exception exception)
                {
                    while (stack.Count > 0) (stack.Pop() as IDisposable)?.Dispose();
                    failed(exception);
                    yield break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                if (current.Current is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }
                yield return null;
            }
        }

        private static void WriteEvidence(string evidence, RunReport report)
        {
            string path = Path.GetFullPath(evidence + "/result.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(report, true).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        }

        private static string Summarize(RunReport report)
        {
            var text = new StringBuilder();
            text.Append("Conversion guarantee update ").Append(report.runId)
                .Append(": families=").Append(report.families)
                .Append(" written=").Append(report.written)
                .Append(" gate=").Append(report.gatePassed)
                .Append(" evidence=").Append(EvidenceRoot).Append('/').Append(report.runId).Append("/result.json");
            foreach (FamilyReport family in report.results)
            {
                text.Append('\n').Append(family.family).Append(": ")
                    .Append(family.passed ? "passed" : "failed (" + family.failure + ")")
                    .Append(" rows=").Append(family.rows)
                    .Append(" exclusions=").Append(family.exclusions)
                    .Append(" files=").Append(family.files);
            }
            return text.ToString();
        }
    }
}
