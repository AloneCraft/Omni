using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;
using Debug = UnityEngine.Debug;

namespace Omni.Converter.Guarantees
{
    /// <summary>判定に使う外の世界（パッケージの版、指紋、保証表）です。テストが差し替えます。</summary>
    internal interface IOmniGuaranteeEnvironment
    {
        string InstalledVersion(string packageName);
        bool TrySource(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error);
        bool TryOutput(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error);
        bool TryContract(out OmniFingerprint fp, out string error);
        OmniConversionGuaranteeTable Table { get; }
    }

    internal readonly struct OmniEvaluationInput
    {
        public readonly OmniConversionItem Item;
        public readonly OmniRuleSelection Selection;
        public readonly bool ConverterSucceeded;
        public readonly string Failure;
        public readonly OmniFingerprint Source, Output, Contract;
        public readonly string FingerprintError;
        public readonly bool HookInstalled, VfxPatched;
        public readonly IReadOnlyList<string> VfxOutputTypes;

        public OmniEvaluationInput(OmniConversionItem item, OmniRuleSelection selection, bool converterSucceeded, string failure,
            OmniFingerprint source, OmniFingerprint output, OmniFingerprint contract, string fingerprintError,
            bool hookInstalled, bool vfxPatched, IReadOnlyList<string> vfxOutputTypes)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
            Selection = selection;
            ConverterSucceeded = converterSucceeded;
            Failure = failure;
            Source = source;
            Output = output;
            Contract = contract;
            FingerprintError = fingerprintError;
            HookInstalled = hookInstalled;
            VfxPatched = vfxPatched;
            VfxOutputTypes = vfxOutputTypes;
        }
    }

    /// <summary>
    /// 変換の判定（保証済み／検査のみ合格／変換不能）を作る「門」と、判定の置き場です。
    /// <para>
    /// 判定は、生成器（<c>OmniShaderGenerator.Generate</c> と <c>GenerateSsao</c>）を包む <see cref="RunGuarded"/> の中でだけ作ります。
    /// 判定がある ⇔ このドメインで、利用者と同じ変換器で生成して確かめた、が成り立つようにするためです（古い生成物に保証を付けない）。
    /// 変換不能と判定した元は null を返し、呼び出し側は古い生成物を使いません（部分変換をしない）。
    /// </para>
    /// <para>
    /// 置き場はドメイン内の辞書で、<see cref="SessionState"/> に写しを置きます（スクリプトを読み直しても警告が消えないように）。
    /// 写しから戻した判定は <c>restored=true</c> にし、パッケージの版が違う判定は捨てます。
    /// </para>
    /// </summary>
    public static class OmniConversionGuarantee
    {
        private const string SessionKey = "Omni.ConversionGuarantee.Verdicts/1";
        private const string TestSessionKey = SessionKey + "/Tests";
        private const int MaxDifferingFiles = 20;
        private const string GeneratedRootPrefix = "Assets/Radial/";

        /// <summary>判定に記録するパッケージの版です（版が変わったら SessionState の写しを使いません）。</summary>
        internal static readonly string[] TrackedPackages =
        {
            OmniConversionRuleRegistry.UrpPackage,
            OmniConversionRuleRegistry.ShaderGraphPackage,
            OmniConversionRuleRegistry.VfxPackage,
            "com.unity.render-pipelines.core",
            OmniConversionRuleRegistry.UguiPackage,
        };

        private static IOmniGuaranteeEnvironment s_Environment = new UnityGuaranteeEnvironment();
        private static Store s_Store = new Store(SessionKey);
        private static readonly HashSet<OmniConversionFamily> s_TimedFamilies = new HashSet<OmniConversionFamily>();

        public static event Action Changed;

        /// <summary>
        /// 分類された元だけを門で包んで変換し、判定を記録します。自作 Shader はそのまま <paramref name="convert"/> を呼びます。
        /// 引退した規約しか合わない元と、規約の無い元は、変換器を呼ばずに変換不能として null を返します。
        /// </summary>
        public static string RunGuarded(string sourcePath, Func<string, string> convert)
        {
            if (convert == null) throw new ArgumentNullException(nameof(convert));
            if (!OmniConversionRuleRegistry.TryClassify(sourcePath, out OmniConversionItem item)) return convert(sourcePath);

            IOmniGuaranteeEnvironment environment = s_Environment;
            OmniRuleSelection selection = Select(environment, item);
            if (selection.Rule == null || selection.Match == OmniRuleMatch.RetiredOnly || selection.Match == OmniRuleMatch.NoRule)
            {
                RecordUnit(environment, item, selection, false, NoRuleFailure(item, selection), null, null, null, null);
                return null;
            }

            string output = convert(sourcePath);
            bool succeeded = !string.IsNullOrEmpty(output);
            OmniFingerprint source = null, generated = null, contract = null;
            string fingerprintError = null;
            if (succeeded)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                fingerprintError = TryFingerprints(environment, item, selection.Rule, out source, out generated, out contract);
                stopwatch.Stop();
                ReportFirstTiming(item.Family, stopwatch.Elapsed.TotalMilliseconds);
            }

            bool unconvertible = RecordUnit(environment, item, selection, succeeded,
                succeeded ? null : "The converter returned no output (see [OmniShaderGen] in the Console): " + item.Item,
                source, generated, contract, fingerprintError);
            return unconvertible ? null : output;
        }

        /// <summary>
        /// VFX 資産の判定を記録します。VFX は取り込みのフックがパッチを当てるので、準備（取り込み直し）が済んだ後に呼びます。
        /// 系統の指紋（雛形の組と patcher の schema）は1回だけ取り、資産ごとに描画シェーダーのパッチと出力の種類を確かめます。
        /// </summary>
        public static void EvaluateVfxAssets(IEnumerable<string> vfxAssetPaths)
        {
            if (vfxAssetPaths == null) return;
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in vfxAssetPaths)
            {
                if (!string.IsNullOrEmpty(path)) paths.Add(path.Replace('\\', '/'));
            }
            if (paths.Count == 0) return;

            IOmniGuaranteeEnvironment environment = s_Environment;
            Store store = EnsureRestored(environment);
            OmniConversionGuaranteeTable table = LoadTable(environment, store);
            List<string> packages = CurrentPackageVersions(environment);
            bool fingerprinted = false;
            OmniFingerprint source = null, output = null, contract = null;
            string familyError = null;
            foreach (string path in paths)
            {
                OmniConversionItem item = OmniConversionRuleRegistry.ForVfxAsset(path);
                OmniRuleSelection selection = Select(environment, item);
                VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                int renderShaders = 0, patchedShaders = 0;
                if (asset != null) RadialVfxBackend.CountPatchedShaders(asset, out renderShaders, out patchedShaders);
                bool convertible = selection.Rule != null && selection.Match != OmniRuleMatch.RetiredOnly &&
                    selection.Match != OmniRuleMatch.NoRule;

                string error = null;
                IReadOnlyList<string> outputTypes = null;
                if (convertible)
                {
                    if (!fingerprinted)
                    {
                        fingerprinted = true;
                        Stopwatch stopwatch = Stopwatch.StartNew();
                        familyError = TryFingerprints(environment, item, selection.Rule, out source, out output, out contract);
                        stopwatch.Stop();
                        ReportFirstTiming(OmniConversionFamily.Vfx, stopwatch.Elapsed.TotalMilliseconds);
                    }

                    error = familyError;
                    if (!OmniSourceFingerprints.TryVfxOutputTypes(path, out outputTypes, out string typesError))
                    {
                        outputTypes = null;
                        error = Join(error, "output types: " + typesError);
                    }
                }

                string failure = !convertible
                    ? NoRuleFailure(item, selection)
                    : asset == null ? "The VFX asset cannot be loaded: " + path
                    : !RadialVfxImportHook.IsInstalled ? RadialVfxImportHook.Fault ?? "The VFX import hook is not installed."
                    : patchedShaders < renderShaders
                        ? "Radial patch on " + patchedShaders + "/" + renderShaders + " render shaders: " + path
                        : null;
                var input = new OmniEvaluationInput(item, selection, convertible && asset != null, failure,
                    convertible ? source : null, convertible ? output : null, convertible ? contract : null, error,
                    RadialVfxImportHook.IsInstalled, patchedShaders >= renderShaders, outputTypes);
                StoreVerdict(store, input, table, packages);
            }

            Save(store);
            Changed?.Invoke();
        }

        public static bool TryGetVerdict(string item, out OmniConversionVerdict verdict)
        {
            verdict = null;
            if (string.IsNullOrEmpty(item)) return false;
            Store store = EnsureCurrent();
            if (!store.Entries.TryGetValue(item.Replace('\\', '/'), out Entry entry)) return false;
            verdict = entry.Verdict;
            return true;
        }

        public static IReadOnlyList<OmniConversionVerdict> Snapshot
        {
            get
            {
                Store store = EnsureCurrent();
                var verdicts = new List<OmniConversionVerdict>(store.Entries.Count);
                foreach (Entry entry in store.Entries.Values) verdicts.Add(entry.Verdict);
                verdicts.Sort((left, right) =>
                {
                    int family = left.family.CompareTo(right.family);
                    return family != 0 ? family : string.CompareOrdinal(left.item, right.item);
                });
                return verdicts;
            }
        }

        // 未評価なら null。
        public static OmniConversionGuaranteeTable LoadedTable
        {
            get
            {
                Store store = EnsureCurrent();
                return store.Table;
            }
        }

        /// <summary>
        /// 判定の純関数です。変換不能（規約が無い・引退・変換器の失敗・VFX のフックやパッチの欠け）を先に決め、
        /// それ以外は保証表と指紋を照らして、理由が1つでもあれば「検査のみ合格」にします。
        /// </summary>
        internal static OmniConversionVerdict Evaluate(in OmniEvaluationInput input, OmniConversionGuaranteeTable table)
        {
            Evidence evidence = Evidence.From(input);
            return EvaluateEvidence(evidence, CollectFileEntries(input), null, table);
        }

        /// <summary>保証表の更新器が、利用者と同じ門で生成し直す前に、判定の置き場と写しを空にします。</summary>
        internal static void ClearForUpdater()
        {
            Store store = s_Store;
            store.Entries.Clear();
            store.Restored = true;
            store.Table = null;
            SessionState.EraseString(store.SessionKey);
            Changed?.Invoke();
        }

        /// <summary>
        /// 判定の環境を差し替えます。差し替えている間は、判定の置き場と SessionState の鍵もテスト専用にします
        /// （共有 Editor の判定を書き換えないため）。
        /// </summary>
        internal static IDisposable OverrideEnvironmentForTests(IOmniGuaranteeEnvironment environment)
        {
            var scope = new EnvironmentScope(s_Environment, s_Store);
            s_Environment = environment ?? throw new ArgumentNullException(nameof(environment));
            SessionState.EraseString(TestSessionKey);
            s_Store = new Store(TestSessionKey);
            return scope;
        }

        /// <summary>ドメインの読み直しを模します（置き場を捨て、次の読み取りで SessionState の写しから戻します）。</summary>
        internal static void SimulateDomainReloadForTests()
        {
            s_Store = new Store(s_Store.SessionKey);
        }

        private sealed class EnvironmentScope : IDisposable
        {
            private readonly IOmniGuaranteeEnvironment m_Environment;
            private readonly Store m_Store;
            private bool m_Disposed;

            internal EnvironmentScope(IOmniGuaranteeEnvironment environment, Store store)
            {
                m_Environment = environment;
                m_Store = store;
            }

            public void Dispose()
            {
                if (m_Disposed) return;
                m_Disposed = true;
                SessionState.EraseString(TestSessionKey);
                s_Environment = m_Environment;
                s_Store = m_Store;
            }
        }

        // ── 判定 ─────────────────────────────────────────

        private static OmniConversionVerdict EvaluateEvidence(Evidence evidence, IReadOnlyList<OmniFingerprintEntry> files,
            List<string> previousDifferingFiles, OmniConversionGuaranteeTable table)
        {
            var verdict = new OmniConversionVerdict
            {
                family = evidence.family,
                item = evidence.item,
                rowItem = evidence.rowItem,
                ruleId = evidence.ruleId,
                match = evidence.match,
                sourceFingerprint = NullIfEmpty(evidence.source),
                outputFingerprint = NullIfEmpty(evidence.output),
                contract = NullIfEmpty(evidence.contract),
                unityVersion = Application.unityVersion,
            };

            bool hasRule = !string.IsNullOrEmpty(evidence.ruleId);
            if (evidence.match == OmniRuleMatch.RetiredOnly) AddReason(verdict, OmniVerdictReason.RetiredRuleOnly);
            else if (evidence.match == OmniRuleMatch.NoRule || !hasRule) AddReason(verdict, OmniVerdictReason.NoRule);
            // 規約が無いときは変換器を呼ばないので、変換の失敗とは数えません。
            else if (!evidence.converterSucceeded) AddReason(verdict, OmniVerdictReason.ConversionFailed);
            if (evidence.family == OmniConversionFamily.Vfx)
            {
                if (!evidence.hookInstalled) AddReason(verdict, OmniVerdictReason.HookUnavailable);
                if (!evidence.vfxPatched) AddReason(verdict, OmniVerdictReason.NotPatched);
            }
            if (verdict.reasons.Count > 0)
            {
                verdict.kind = OmniConversionVerdictKind.Unconvertible;
                verdict.detail = Join(NullIfEmpty(evidence.failure),
                    evidence.converterSucceeded
                        ? null
                        : OmniVersionSupport.FailureHint(evidence.match, evidence.ruleId, evidence.installedVersion));
                return verdict;
            }

            string detail = null;
            if (evidence.match == OmniRuleMatch.NewerThanLatest) AddReason(verdict, OmniVerdictReason.NewerThanRange);

            bool fingerprintsComplete = verdict.sourceFingerprint != null && verdict.outputFingerprint != null &&
                verdict.contract != null &&
                (evidence.family != OmniConversionFamily.Vfx || evidence.hasVfxOutputTypes);
            if (!fingerprintsComplete)
            {
                AddReason(verdict, OmniVerdictReason.FingerprintUnavailable);
                detail = Join(detail, string.IsNullOrEmpty(evidence.fingerprintError)
                    ? "A fingerprint is unavailable."
                    : evidence.fingerprintError);
            }

            bool tableValid = table != null && table.IsValid;
            if (!tableValid)
            {
                AddReason(verdict, OmniVerdictReason.TableUnavailable);
                detail = Join(detail, table == null ? "The guarantee table is not loaded." : table.Error);
            }
            else
            {
                verdict.verifiedUnity = table.VerifiedUnityFor(evidence.family);
            }

            if (fingerprintsComplete && tableValid)
            {
                OmniConversionFamily family = evidence.family;
                // 除外は「採点器が無い」「Unity 側の既知の問題」など、利用者が直せない理由で保証の対象にしない項目です。
                // 除外の項目には表の行もファイルの記録も無いので、「未検証」や全ファイルが new: の差分は付けません
                // （付けると、標準の構成でも「入力が違います」と読める警告が消えない）。
                bool excluded = table.TryGetExclusion(family, evidence.rowItem, evidence.ruleId, out string exclusionReason);
                if (excluded)
                {
                    AddReason(verdict, OmniVerdictReason.Excluded);
                    detail = Join(detail, exclusionReason);
                }

                if (excluded)
                {
                    // 行の照合はしない。
                }
                else if (table.TryFindRow(family, evidence.rowItem, evidence.ruleId, verdict.contract, verdict.sourceFingerprint,
                        out OmniConversionGuaranteeTable.Row row))
                {
                    verdict.verifiedUnity = row.Unity;
                    verdict.runId = row.RunId;
                    if (!string.Equals(row.Output, verdict.outputFingerprint, StringComparison.Ordinal))
                        AddReason(verdict, OmniVerdictReason.OutputMismatch);
                    if (family == OmniConversionFamily.Vfx)
                        detail = Join(detail, EvaluateVfxOutputs(verdict, evidence, row, table));
                }
                else if (table.HasRowIgnoringContract(family, evidence.rowItem, evidence.ruleId, verdict.sourceFingerprint))
                {
                    AddReason(verdict, OmniVerdictReason.ContractChanged);
                }
                else
                {
                    AddReason(verdict, OmniVerdictReason.SourceNotVerified);
                    verdict.differingFiles = files != null
                        ? DiffFiles(files, table.FilesFor(family))
                        : new List<string>(previousDifferingFiles ?? new List<string>());
                }
            }

            verdict.detail = detail;
            verdict.kind = verdict.reasons.Count == 0
                ? OmniConversionVerdictKind.Guaranteed
                : OmniConversionVerdictKind.ValidatedOnly;
            return verdict;
        }

        private static string EvaluateVfxOutputs(OmniConversionVerdict verdict, Evidence evidence,
            OmniConversionGuaranteeTable.Row row, OmniConversionGuaranteeTable table)
        {
            var verified = new HashSet<string>(row.Outputs ?? Array.Empty<string>(), StringComparer.Ordinal);
            var unverified = new List<string>();
            foreach (string type in evidence.vfxOutputTypes)
            {
                // 除外した出力の種類（Unity 側の既知の問題で不合格のもの）を使う資産は、保証済みにしません。
                if (table.TryGetExclusion(OmniConversionFamily.Vfx, type, evidence.ruleId, out _))
                {
                    AddReason(verdict, OmniVerdictReason.Excluded);
                    continue;
                }
                if (!verified.Contains(type)) unverified.Add(type);
            }

            if (unverified.Count == 0) return null;
            AddReason(verdict, OmniVerdictReason.VfxOutputNotVerified);
            return "Unverified VFX outputs: " + string.Join(", ", unverified);
        }

        private static List<string> DiffFiles(IReadOnlyList<OmniFingerprintEntry> files, IReadOnlyDictionary<string, string> verified)
        {
            var differing = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (OmniFingerprintEntry entry in files)
            {
                if (entry.Kind != OmniFingerprintEntryKind.File || string.IsNullOrEmpty(entry.Key)) continue;
                // 生成物は環境ごとに違って当然なので、「違うファイル」の一覧には元の側だけを出します。
                if (entry.Key.StartsWith(GeneratedRootPrefix, StringComparison.Ordinal)) continue;
                if (!seen.Add(entry.Key)) continue;
                if (verified != null && verified.TryGetValue(entry.Key, out string hash))
                {
                    if (!string.Equals(hash, entry.Hash, StringComparison.Ordinal)) differing.Add("changed:" + entry.Key);
                }
                else
                {
                    differing.Add("new:" + entry.Key);
                }
            }

            var result = new List<string>(Math.Min(differing.Count, MaxDifferingFiles));
            foreach (string file in differing)
            {
                if (result.Count >= MaxDifferingFiles) break;
                result.Add(file);
            }
            return result;
        }

        private static IReadOnlyList<OmniFingerprintEntry> CollectFileEntries(in OmniEvaluationInput input)
        {
            var files = new List<OmniFingerprintEntry>();
            AddFileEntries(files, input.Source);
            AddFileEntries(files, input.Output);
            return files;
        }

        private static void AddFileEntries(List<OmniFingerprintEntry> files, OmniFingerprint fingerprint)
        {
            if (fingerprint?.Entries == null) return;
            foreach (OmniFingerprintEntry entry in fingerprint.Entries)
            {
                if (entry.Kind == OmniFingerprintEntryKind.File) files.Add(entry);
            }
        }

        private static void AddReason(OmniConversionVerdict verdict, OmniVerdictReason reason)
        {
            if (!verdict.reasons.Contains(reason)) verdict.reasons.Add(reason);
        }

        // ── 記録 ─────────────────────────────────────────

        private static OmniRuleSelection Select(IOmniGuaranteeEnvironment environment, OmniConversionItem item)
        {
            IReadOnlyList<OmniConversionRule> rules = OmniConversionRuleRegistry.All;
            string packageName = OmniConversionRuleRegistry.PackageNameFor(rules, item);
            string installed = string.IsNullOrEmpty(packageName) ? null : environment.InstalledVersion(packageName);
            return OmniConversionRuleRegistry.Select(rules, item.Family, installed, item.KnownSourceRuleId);
        }

        private static string NoRuleFailure(OmniConversionItem item, OmniRuleSelection selection)
        {
            if (selection.Match == OmniRuleMatch.RetiredOnly && selection.Rule != null)
                return "Only the retired rule " + selection.Rule.Id + " matches " + item.Item + "; the converter was not invoked.";
            return "No conversion rule covers " + item.Family + " " + (selection.InstalledVersion ?? "<unknown version>") +
                " for " + item.Item + "; the converter was not invoked.";
        }

        /// <summary>
        /// 元・出力・約束の版の指紋を取ります。取れなかったものは null にし、理由を返します（取れたら null）。
        /// 指紋の計算の例外も「取れない」として理由に残します（変換器はもう出力を書いた後なので、ここで例外を投げると
        /// 判定が記録されないまま呼び出し側が止まり、指紋が取れないときの「検査のみ合格」と食い違うため）。
        /// </summary>
        private static string TryFingerprints(IOmniGuaranteeEnvironment environment, OmniConversionItem item, OmniConversionRule rule,
            out OmniFingerprint source, out OmniFingerprint output, out OmniFingerprint contract)
        {
            string error = null;
            try
            {
                if (!environment.TrySource(item, rule, out source, out string sourceError))
                {
                    source = null;
                    error = Join(error, "source: " + sourceError);
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                source = null;
                error = Join(error, "source: " + exception.GetType().Name + ": " + exception.Message);
            }

            try
            {
                if (!environment.TryOutput(item, rule, out output, out string outputError))
                {
                    output = null;
                    error = Join(error, "output: " + outputError);
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                output = null;
                error = Join(error, "output: " + exception.GetType().Name + ": " + exception.Message);
            }

            try
            {
                if (!environment.TryContract(out contract, out string contractError))
                {
                    contract = null;
                    error = Join(error, "contract: " + contractError);
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                contract = null;
                error = Join(error, "contract: " + exception.GetType().Name + ": " + exception.Message);
            }

            return error;
        }

        /// <summary>1回の変換で一緒に生成した元（Terrain は4本）へ、同じ指紋で判定を記録します。変換不能が1つでもあれば true。</summary>
        private static bool RecordUnit(IOmniGuaranteeEnvironment environment, OmniConversionItem item, OmniRuleSelection selection,
            bool succeeded, string failure, OmniFingerprint source, OmniFingerprint output, OmniFingerprint contract,
            string fingerprintError)
        {
            Store store = EnsureRestored(environment);
            OmniConversionGuaranteeTable table = LoadTable(environment, store);
            List<string> packages = CurrentPackageVersions(environment);
            bool unconvertible = false;
            foreach (string member in item.UnitSources)
            {
                OmniConversionItem memberItem = string.Equals(member, item.Item, StringComparison.Ordinal)
                    ? item
                    : new OmniConversionItem(member, member, item.Family, item.UnitSources, item.KnownSourceRuleId);
                var input = new OmniEvaluationInput(memberItem, selection, succeeded, failure, source, output, contract,
                    fingerprintError, false, false, null);
                unconvertible |= StoreVerdict(store, input, table, packages).kind == OmniConversionVerdictKind.Unconvertible;
            }

            Save(store);
            Changed?.Invoke();
            return unconvertible;
        }

        private static OmniConversionVerdict StoreVerdict(Store store, in OmniEvaluationInput input, OmniConversionGuaranteeTable table,
            List<string> packages)
        {
            OmniConversionVerdict verdict = Evaluate(input, table);
            verdict.packageVersions = new List<string>(packages);
            store.Entries[verdict.item] = new Entry
            {
                Verdict = verdict,
                Evidence = Evidence.From(input),
                Files = CollectFileEntries(input),
            };
            return verdict;
        }

        private static OmniConversionGuaranteeTable LoadTable(IOmniGuaranteeEnvironment environment, Store store)
        {
            OmniConversionGuaranteeTable table = environment.Table;
            store.Table = table;
            return table;
        }

        private static List<string> CurrentPackageVersions(IOmniGuaranteeEnvironment environment)
        {
            var versions = new List<string>(TrackedPackages.Length);
            foreach (string package in TrackedPackages)
                versions.Add(package + "@" + (environment.InstalledVersion(package) ?? "missing"));
            return versions;
        }

        /// <summary>写しを戻し、保証表が読み直されていたら、保存してある入力で判定し直します（生成はしません）。</summary>
        private static Store EnsureCurrent()
        {
            IOmniGuaranteeEnvironment environment = s_Environment;
            Store store = EnsureRestored(environment);
            if (store.Table == null) return store;
            OmniConversionGuaranteeTable table = environment.Table;
            if (ReferenceEquals(table, store.Table)) return store;

            store.Table = table;
            var keys = new List<string>(store.Entries.Keys);
            foreach (string key in keys)
            {
                Entry entry = store.Entries[key];
                OmniConversionVerdict verdict = EvaluateEvidence(entry.Evidence, entry.Files, entry.Verdict.differingFiles, table);
                verdict.packageVersions = entry.Verdict.packageVersions;
                verdict.restored = entry.Verdict.restored;
                entry.Verdict = verdict;
            }
            Save(store);
            return store;
        }

        private static Store EnsureRestored(IOmniGuaranteeEnvironment environment)
        {
            Store store = s_Store;
            if (store.Restored) return store;
            store.Restored = true;

            string json = SessionState.GetString(store.SessionKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return store;
            SessionSnapshot snapshot;
            try
            {
                snapshot = JsonUtility.FromJson<SessionSnapshot>(json);
            }
            catch (ArgumentException exception)
            {
                // 壊れた写しは使わず、次の生成で判定を作り直します（古い判定で保証済みを出さない）。
                Debug.LogWarning("[OmniConversion] Discarded an unreadable session copy of the verdicts: " + exception.Message);
                SessionState.EraseString(store.SessionKey);
                return store;
            }
            if (snapshot?.records == null) return store;

            List<string> packages = CurrentPackageVersions(environment);
            var restored = new List<SessionRecord>();
            foreach (SessionRecord record in snapshot.records)
            {
                if (record?.verdict == null || record.evidence == null || string.IsNullOrEmpty(record.verdict.item)) continue;
                if (!SamePackages(record.verdict.packageVersions, packages)) continue;
                restored.Add(record);
            }
            if (restored.Count == 0)
            {
                SessionState.EraseString(store.SessionKey);
                return store;
            }

            // 写しの判定は前のドメインの表で作ったので、今の表で判定し直します（指紋の行は持たないので、違うファイルは前の一覧を使う）。
            OmniConversionGuaranteeTable table = LoadTable(environment, store);
            foreach (SessionRecord record in restored)
            {
                if (record.evidence.vfxOutputTypes == null) record.evidence.vfxOutputTypes = new List<string>();
                OmniConversionVerdict verdict = EvaluateEvidence(record.evidence, null, record.verdict.differingFiles, table);
                verdict.packageVersions = new List<string>(record.verdict.packageVersions);
                verdict.restored = true;
                store.Entries[verdict.item] = new Entry { Verdict = verdict, Evidence = record.evidence, Files = null };
            }
            return store;
        }

        private static bool SamePackages(List<string> recorded, List<string> current)
        {
            if (recorded == null || recorded.Count != current.Count) return false;
            for (int i = 0; i < current.Count; i++)
            {
                if (!string.Equals(recorded[i], current[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static void Save(Store store)
        {
            var snapshot = new SessionSnapshot();
            var keys = new List<string>(store.Entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                Entry entry = store.Entries[key];
                snapshot.records.Add(new SessionRecord { verdict = entry.Verdict, evidence = entry.Evidence });
            }
            SessionState.SetString(store.SessionKey, JsonUtility.ToJson(snapshot));
        }

        private static void ReportFirstTiming(OmniConversionFamily family, double milliseconds)
        {
            // 初回の切替で指紋を取る時間は未計測なので、開発環境でだけ系統ごとに1回出します。
            if (OmniProductPaths.IsPackage || !s_TimedFamilies.Add(family)) return;
            Debug.Log("[OmniConversion] fingerprint time family=" + family + " ms=" +
                milliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static string Join(string left, string right)
        {
            if (string.IsNullOrEmpty(right)) return left;
            return string.IsNullOrEmpty(left) ? right : left + "; " + right;
        }

        private static string NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

        // ── 置き場 ─────────────────────────────────────────

        private sealed class Store
        {
            public readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            public readonly string SessionKey;
            public bool Restored;
            public OmniConversionGuaranteeTable Table;

            public Store(string sessionKey)
            {
                SessionKey = sessionKey;
            }
        }

        private sealed class Entry
        {
            public OmniConversionVerdict Verdict;
            public Evidence Evidence;
            // 違うファイルの一覧を作り直すための F の行です。SessionState から戻した判定には無い。
            public IReadOnlyList<OmniFingerprintEntry> Files;
        }

        /// <summary>判定し直すために残す、判定の入力の値です（指紋は値だけ）。</summary>
        [Serializable]
        private sealed class Evidence
        {
            public OmniConversionFamily family;
            public string item, rowItem, ruleId, installedVersion, failure, source, output, contract, fingerprintError;
            public OmniRuleMatch match;
            public bool converterSucceeded, hookInstalled, vfxPatched, hasVfxOutputTypes;
            public List<string> vfxOutputTypes = new List<string>();

            public static Evidence From(in OmniEvaluationInput input)
            {
                var evidence = new Evidence
                {
                    family = input.Item.Family,
                    item = input.Item.Item,
                    rowItem = input.Item.RowItem,
                    ruleId = input.Selection.Rule?.Id,
                    installedVersion = input.Selection.InstalledVersion,
                    match = input.Selection.Match,
                    converterSucceeded = input.ConverterSucceeded,
                    failure = input.Failure,
                    source = input.Source?.Value,
                    output = input.Output?.Value,
                    contract = input.Contract?.Value,
                    fingerprintError = input.FingerprintError,
                    hookInstalled = input.HookInstalled,
                    vfxPatched = input.VfxPatched,
                    hasVfxOutputTypes = input.VfxOutputTypes != null,
                };
                if (input.VfxOutputTypes != null) evidence.vfxOutputTypes.AddRange(input.VfxOutputTypes);
                return evidence;
            }
        }

        [Serializable]
        private sealed class SessionRecord
        {
            public OmniConversionVerdict verdict;
            public Evidence evidence;
        }

        [Serializable]
        private sealed class SessionSnapshot
        {
            public List<SessionRecord> records = new List<SessionRecord>();
        }

        /// <summary>実際の Unity の環境です。</summary>
        private sealed class UnityGuaranteeEnvironment : IOmniGuaranteeEnvironment
        {
            public string InstalledVersion(string packageName) =>
                OmniConversionRuleRegistry.InstalledPackageVersion(packageName);

            public bool TrySource(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                switch (item.Family)
                {
                    case OmniConversionFamily.UrpShaderLab:
                        return OmniSourceFingerprints.TryShaderLabSource(item.UnitSources, out fp, out error);
                    case OmniConversionFamily.UrpShaderGraph:
                    case OmniConversionFamily.Tmp:
                        return OmniSourceFingerprints.TryGraphSource(item.Item, rule.TemplateSetId, out fp, out error);
                    case OmniConversionFamily.Vfx:
                        return OmniSourceFingerprints.TryVfxSource(rule.TemplateSetId, RadialVfxShaderPatcher.SchemaVersion,
                            out fp, out error);
                    default:
                        fp = null;
                        error = "Unknown family: " + item.Family;
                        return false;
                }
            }

            public bool TryOutput(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                switch (item.Family)
                {
                    case OmniConversionFamily.UrpShaderLab:
                    {
                        var outputs = new string[item.UnitSources.Count];
                        for (int i = 0; i < outputs.Length; i++)
                            outputs[i] = RadialMaterialConverter.GetOmniOutputPath(item.UnitSources[i]);
                        return OmniSourceFingerprints.TryShaderLabOutput(outputs, rule.OutputFormat, out fp, out error);
                    }
                    case OmniConversionFamily.UrpShaderGraph:
                    case OmniConversionFamily.Tmp:
                        return OmniSourceFingerprints.TryGraphOutput(
                            RadialMaterialConverter.GetOmniOutputPath(item.Item), rule.OutputFormat, out fp, out error);
                    case OmniConversionFamily.Vfx:
                        fp = OmniSourceFingerprints.VfxOutput(RadialVfxShaderPatcher.SchemaVersion);
                        error = fp == null ? "VFX output fingerprint is unavailable." : null;
                        return fp != null;
                    default:
                        fp = null;
                        error = "Unknown family: " + item.Family;
                        return false;
                }
            }

            public bool TryContract(out OmniFingerprint fp, out string error) =>
                OmniRadialContractVersion.TryCompute(out fp, out error);

            public OmniConversionGuaranteeTable Table => OmniConversionGuaranteeTable.LoadShipped();
        }
    }
}
