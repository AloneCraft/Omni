using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Localization;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>操作の結果です（成否と、利用者へ見せる 1 行）。</summary>
    internal readonly struct OmniAiOperationResult
    {
        public OmniAiOperationResult(bool ok, string message)
        {
            Ok = ok;
            Message = message ?? string.Empty;
        }

        public bool Ok { get; }
        public string Message { get; }

        public static OmniAiOperationResult Success(string message = null) => new OmniAiOperationResult(true, message);
        public static OmniAiOperationResult Failure(string message) => new OmniAiOperationResult(false, message);
    }

    /// <summary>
    /// 判定の結果（<see cref="OmniJudgeReport"/>）が「変換済み」と見せてよいものか、の規則です。
    /// 事前判定（生成もコンパイルもしない）や、コンパイルを飛ばした判定の合格は、変換できたことを意味しません。
    /// </summary>
    internal static class OmniAiJudgeReportRules
    {
        private static readonly string[] s_ShaderLabStages =
        {
            OmniCustomShaderJudge.StageJ1, OmniCustomShaderJudge.StageJ2, OmniCustomShaderJudge.StageJ3,
            OmniCustomShaderJudge.StageJ4, OmniCustomShaderJudge.StageJ5, OmniCustomShaderJudge.StageJ6,
        };

        private static readonly string[] s_GraphStages =
        {
            OmniCustomShaderJudge.StageG1, OmniCustomShaderJudge.StageG2, OmniCustomShaderJudge.StageG3,
            OmniCustomShaderJudge.StageG4,
        };

        /// <summary>生成とコンパイルまで通った完全な合格か。</summary>
        internal static bool IsCompileVerified(OmniJudgeReport report)
        {
            if (report == null || !report.passed || report.stages == null) return false;
            bool graph = report.kind == OmniJudgeReport.KindGraph;
            foreach (string id in graph ? s_GraphStages : s_ShaderLabStages)
            {
                OmniJudgeStage stage = Find(report, id);
                if (stage == null || !stage.ok) return false;
                bool compileStage = id == OmniCustomShaderJudge.StageJ6 || id == OmniCustomShaderJudge.StageG4;
                if (compileStage && IsSkippedCompile(stage)) return false;
            }

            return true;
        }

        /// <summary>状態の判定に使ってよい結果か。失敗は途中の段でも確定、合格は完全なものだけ。</summary>
        internal static bool IsDefinitive(OmniJudgeReport report)
        {
            if (report == null) return false;
            return !report.passed || IsCompileVerified(report);
        }

        internal static bool SameFingerprint(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static OmniJudgeStage Find(OmniJudgeReport report, string id)
        {
            foreach (OmniJudgeStage stage in report.stages)
            {
                if (stage != null && string.Equals(stage.id, id, StringComparison.Ordinal)) return stage;
            }

            return null;
        }

        private static bool IsSkippedCompile(OmniJudgeStage stage)
        {
            string detail = stage.detail ?? string.Empty;
            return detail.IndexOf("SkipCompile", StringComparison.Ordinal) >= 0 ||
                   detail.IndexOf("未検査", StringComparison.Ordinal) >= 0;
        }
    }

    /// <summary>Shaders タブが 1 本の自作 Shader について覚えている、AI 変換依頼の状態です。GUI は読むだけで、更新はコーディネータだけが行います。</summary>
    internal sealed class OmniAiShaderView
    {
        public string Path;
        public string Guid;
        public bool IsGraph;

        public OmniAiRequest Request;

        /// <summary>今の依頼（試行回数が一致する）に対して取り込み済みで、検査を通った結果。</summary>
        public OmniAiConversionResult Result;

        /// <summary>結果 JSON を取り込めなかった理由（取り込めたら null）。</summary>
        public string ResultError;

        public OmniJudgeReport Report;

        /// <summary>生成とコンパイルまで通った合格か（<see cref="OmniAiJudgeReportRules.IsCompileVerified"/>）。</summary>
        public bool ReportComplete;

        public string CurrentSourceFingerprint;
        public string CurrentOutputFingerprint;
        public OmniCustomShaderConversionConfirmations.State Confirmation;

        /// <summary>判定の後に、生成物が変わった（判定を撮り直したほうがよい）。</summary>
        public bool OutputDrifted;

        public OmniAiConversionStatus Status;
        public bool ShowsBeta;
        public string FirstFailure;
        public string StatusTooltip;

        /// <summary>判定の順番待ち（または実行中）。</summary>
        public bool JudgeQueued;

        /// <summary>直近の操作の結果など、詳細欄に 1 行で見せる文。</summary>
        public string Message;

        public int Attempt => Request != null ? Request.attempt : 0;

        internal OmniAiConversionResult CurrentResult => Request != null && Result != null &&
            Result.attempt == Request.attempt && OmniAiPathRules.AreSame(Result.source, Path) ? Result : null;

        internal bool HasRepairInstructions => CurrentResult?.HasManualSteps == true;

        /// <summary>依頼があり、まだ確認済みでない（見張りの対象）。</summary>
        public bool IsWatched => Request != null && (Status != OmniAiConversionStatus.Confirmed || Result == null);
    }

    /// <summary>依頼の下ごしらえの結果です。利用者が内容を確かめてから <see cref="OmniAiConversionCoordinator.CommitRequest"/> で確定します。</summary>
    internal sealed class OmniAiPreparedRequest
    {
        public bool Success;
        public string Error;
        public string Path;
        public string Mode;
        public int Attempt;
        public string GraphMode;
        public bool Experimental;
        public string SourceFingerprint;
        public OmniAiPrompt Prompt;
        public List<string> SnapshotPaths = new List<string>();
    }

    /// <summary>
    /// 自作 Shader の AI 変換依頼の窓口です（GUI を持たない）。Shaders タブ・見張り・通知は、ここで覚えた結果（<see cref="OmniAiShaderView"/>）を読みます。
    /// <list type="bullet">
    /// <item><b>GUI の描画中に呼ぶのは <see cref="TryGetView"/> と件数の読み取りだけ</b>。判定・指紋・入出力は <see cref="Refresh"/>、
    /// <see cref="RequestJudge"/>、依頼・取り込みの操作が、描画の外で行います。</item>
    /// <item>判定（<see cref="OmniCustomShaderJudge"/>）は、元の指紋が変わったときと利用者が頼んだときだけ走ります。
    /// 事前判定は軽い順に順番待ちへ積み、Editor の更新で少しずつ消化します。完全な判定の合格だけが「変換済み」になります。</item>
    /// <item>入口はすべて main thread で、例外を投げません（失敗は <see cref="OmniAiOperationResult"/> か <see cref="OmniAiShaderView.Message"/> に残る）。</item>
    /// </list>
    /// </summary>
    internal sealed class OmniAiConversionCoordinator
    {
        internal const int InitialJobsPerRefresh = 6;
        internal const double InitialBudgetMs = 80.0;
        internal const int JobsPerTick = 2;
        internal const double TickBudgetMs = 25.0;

        private static OmniAiConversionCoordinator s_Shared;

        private readonly OmniAiConversionStore m_Store;
        private readonly IOmniAiConversionEnvironment m_Env;
        private readonly Dictionary<string, OmniAiShaderView> m_Views =
            new Dictionary<string, OmniAiShaderView>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, bool> m_OwnedCache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private readonly List<Job> m_Jobs = new List<Job>();
        private readonly Action m_Tick;
        private bool m_Restored;
        private bool m_Running;
        private int m_PendingRequestCount;
        private int m_UnconfirmedCount;
        private int m_NotSupportedCount;
        private int m_NotConvertibleCount;

        private struct Job
        {
            public string Path;
            public bool Full;
            public bool SkipCompile;
            public bool ShowProgress;
            public Func<bool> IsCancelled;
        }

        internal OmniAiConversionCoordinator(OmniAiConversionStore store, IOmniAiConversionEnvironment environment)
        {
            m_Store = store ?? throw new ArgumentNullException(nameof(store));
            m_Env = environment ?? throw new ArgumentNullException(nameof(environment));
            m_Tick = () => ProcessPending(JobsPerTick, TickBudgetMs);
            PromptBuilder = (request, chat) => chat ? OmniAiPromptBuilder.BuildChat(request) : OmniAiPromptBuilder.BuildAgent(request);
        }

        /// <summary>このプロジェクトの窓口。最初の参照は main thread で行う。</summary>
        internal static OmniAiConversionCoordinator Shared =>
            s_Shared ??= new OmniAiConversionCoordinator(OmniAiConversionStore.Default, new OmniAiConversionEnvironment());

        /// <summary>状態が変わったときに呼ばれます（描き直しの合図）。ここから走査や判定を始めてはいけません。</summary>
        internal event Action Changed;

        /// <summary>プロンプトの組み立て。テストで差し替えます（引数の bool はチャット用か）。</summary>
        internal Func<OmniAiPromptRequest, bool, OmniAiPrompt> PromptBuilder { get; set; }

        internal OmniAiConversionStore Store => m_Store;

        internal IOmniAiConversionEnvironment Environment => m_Env;

        /// <summary>依頼中（AI の結果か修正を待っている）の件数。通知に使います。</summary>
        internal int PendingRequestCount => m_PendingRequestCount;

        /// <summary>変換済み・未確認（青）の件数。通知に使います。</summary>
        internal int UnconfirmedCount => m_UnconfirmedCount;

        /// <summary>AI が「対応不可」と判定した（灰）自作 Shader の件数。切替が完了しても、これらを使う面は Radial で正しく描かれません。</summary>
        internal int NotSupportedCount => m_NotSupportedCount;

        /// <summary>機械判定が失敗している（赤。AI 修正後も失敗を含む）自作 Shader の件数。</summary>
        internal int NotConvertibleCount => m_NotConvertibleCount;

        internal bool HasPendingWork => m_Jobs.Count > 0;

        internal int ViewCountForTesting => m_Views.Count;

        // ── 読み取り（GUI から呼んでよい） ────────────────────────

        /// <summary>覚えている状態。無ければ null。入出力はしません。</summary>
        internal OmniAiShaderView TryGetView(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            m_Views.TryGetValue(Normalize(path), out OmniAiShaderView view);
            return view;
        }

        /// <summary>「利用者が編集できる自作 Shader」か。結果は <see cref="Refresh"/> のたびに作り直すまで覚えます。</summary>
        internal bool IsUserOwnedCached(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string key = Normalize(path);
            if (m_OwnedCache.TryGetValue(key, out bool owned)) return owned;
            try
            {
                owned = m_Env.IsUserOwnedCustom(key);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                owned = false;
            }

            m_OwnedCache[key] = owned;
            return owned;
        }

        /// <summary>依頼があり、見張る必要のある Shader を <paramref name="into"/> に足します。</summary>
        internal void CollectWatchedViews(List<OmniAiShaderView> into)
        {
            foreach (OmniAiShaderView view in m_Views.Values)
            {
                if (view.IsWatched) into.Add(view);
            }
        }

        internal bool HasWatchedViews()
        {
            foreach (OmniAiShaderView view in m_Views.Values)
            {
                if (view.IsWatched) return true;
            }

            return false;
        }

        // ── 更新（描画の外で呼ぶ） ───────────────────────────────

        /// <summary>
        /// 一覧にある Shader の状態を更新します。自作 Shader だけを対象にし、元の指紋が判定と食い違うものを事前判定の順番待ちへ積みます。
        /// 事前判定は少しだけここで消化し、残りは Editor の更新で消化します。
        /// </summary>
        internal void Refresh(IEnumerable<string> sourcePaths)
        {
            try
            {
                EnsureRestored();
                m_OwnedCache.Clear();
                if (sourcePaths != null)
                {
                    foreach (string raw in sourcePaths)
                    {
                        string path = Normalize(raw);
                        if (string.IsNullOrEmpty(path)) continue;
                        if (!IsUserOwnedCached(path))
                        {
                            m_Views.Remove(path);
                            continue;
                        }

                        OmniAiShaderView view = GetOrCreateView(path);
                        UpdateFingerprints(view);
                        bool reportIsCurrent = view.Report != null &&
                            OmniAiJudgeReportRules.SameFingerprint(view.Report.sourceFingerprint, view.CurrentSourceFingerprint);
                        if (!reportIsCurrent && !string.IsNullOrEmpty(view.CurrentSourceFingerprint) && !IsQueued(path))
                            Enqueue(path, full: false, skipCompile: false, showProgress: false, isCancelled: null);
                        Recompute(view);
                    }
                }

                RecountAll();
                ProcessPending(InitialJobsPerRefresh, InitialBudgetMs);
                RaiseChanged();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// 前回までの依頼（<c>UserSettings/Omni/AiConversion</c> の request.json）を読み込み直します。ドメインの再読み込みの後に、見張りが 1 回だけ呼びます。
        /// </summary>
        internal void EnsureRestored()
        {
            if (m_Restored) return;
            m_Restored = true;
            try
            {
                string root = Path.Combine(m_Store.ProjectRoot, "UserSettings", "Omni", "AiConversion");
                if (!Directory.Exists(root)) return;
                foreach (string directory in Directory.GetDirectories(root))
                {
                    string guid = Path.GetFileName(directory);
                    if (!OmniAiConversionStore.IsValidGuid(guid)) continue;
                    if (!File.Exists(Path.Combine(directory, OmniAiConversionStore.RequestFileName))) continue;
                    string path = Normalize(m_Env.PathOfGuid(guid));
                    if (string.IsNullOrEmpty(path) || !IsUserOwnedCached(path)) continue;
                    OmniAiShaderView view = GetOrCreateView(path);
                    UpdateFingerprints(view);
                    Recompute(view);
                }

                RecountAll();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>確認済みの表が変わった後に、状態だけを計算し直します（判定はしない）。</summary>
        internal void RecomputeAll()
        {
            try
            {
                foreach (OmniAiShaderView view in m_Views.Values) Recompute(view);
                RecountAll();
                RaiseChanged();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        // ── 判定 ───────────────────────────────────────────────

        /// <summary>
        /// 元や include が変わった後に、完全な判定をやり直す必要があるか。指紋を取り直し、今の内容に対する確定済みの判定が既にあれば
        /// （保存し直しただけで中身が同じ、など）偽を返します。判定を始めません。
        /// </summary>
        internal bool ShouldRejudge(string path)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null) return false;
                UpdateFingerprints(view);
                if (string.IsNullOrEmpty(view.CurrentSourceFingerprint)) return true;
                bool current = view.Report != null && OmniAiJudgeReportRules.IsDefinitive(view.Report) &&
                    OmniAiJudgeReportRules.SameFingerprint(view.Report.sourceFingerprint, view.CurrentSourceFingerprint);
                Recompute(view);
                return !current || view.OutputDrifted;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return false;
            }
        }

        /// <summary>判定を順番待ちへ積みます（GUI から呼んでよい。実行は Editor の更新で行う）。</summary>
        internal void RequestJudge(string path, bool full, bool skipCompile = false, bool showProgress = true, Func<bool> isCancelled = null)
        {
            try
            {
                string key = Normalize(path);
                OmniAiShaderView view = TryGetView(key);
                if (view == null) return;
                Enqueue(key, full, skipCompile, showProgress, isCancelled);
                RaiseChanged();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// 順番待ちの判定を、件数と時間の上限まで実行します。コンパイル中・更新中・Play 中は何もしません。
        /// 完全な判定 1 件は上限を超えて走り得ます（コンパイル検査が数十秒かかることがある）。実行した件数を返します。
        /// </summary>
        internal int ProcessPending(int maxJobs, double budgetMs)
        {
            if (m_Jobs.Count == 0 || m_Running) return 0;
            if (!m_Env.CanRunHeavyWork) return 0;

            int done = 0;
            double start = m_Env.Now;
            while (m_Jobs.Count > 0 && done < maxJobs)
            {
                if (done > 0 && (m_Env.Now - start) * 1000.0 > budgetMs) break;
                Job job = m_Jobs[0];
                m_Jobs.RemoveAt(0);
                OmniAiShaderView view = TryGetView(job.Path);
                if (view == null) continue;

                m_Running = true;
                try
                {
                    if (job.Full) RunJudgeCore(view, job.SkipCompile, job.ShowProgress, job.IsCancelled);
                    else PreJudgeCore(view);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    view.Message = OmniL10n.Tr("Judging failed with an exception: {0}", exception.Message);
                }
                finally
                {
                    m_Running = false;
                    view.JudgeQueued = IsQueued(view.Path);
                }

                done++;
            }

            if (m_Jobs.Count == 0) m_Env.RemoveUpdate(m_Tick);
            if (done > 0)
            {
                RecountAll();
                RaiseChanged();
            }

            return done;
        }

        /// <summary>完全な判定をその場で実行します（待たせない呼び出しはテストと内部用）。中断されたときは <c>Ok</c> が偽で、結果は変えません。</summary>
        internal OmniAiOperationResult RunJudgeNow(string path, bool skipCompile = false, bool showProgress = true, Func<bool> isCancelled = null)
        {
            try
            {
                string key = Normalize(path);
                if (!IsUserOwnedCached(key)) return OmniAiOperationResult.Failure(OmniL10n.Tr("This Shader is not an editable custom Shader."));
                OmniAiShaderView view = GetOrCreateView(key);
                if (m_Running) return OmniAiOperationResult.Failure(OmniL10n.Tr("A judgement is already running."));
                if (!m_Env.CanRunHeavyWork) return OmniAiOperationResult.Failure(OmniL10n.Tr("Cannot judge during Play Mode, compilation or asset import."));
                m_Running = true;
                bool completed;
                try
                {
                    completed = RunJudgeCore(view, skipCompile, showProgress, isCancelled);
                }
                finally
                {
                    m_Running = false;
                }

                RecountAll();
                RaiseChanged();
                return completed
                    ? OmniAiOperationResult.Success()
                    : OmniAiOperationResult.Failure(view.Message);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        private void PreJudgeCore(OmniAiShaderView view)
        {
            UpdateFingerprints(view);
            if (string.IsNullOrEmpty(view.CurrentSourceFingerprint))
            {
                Recompute(view);
                return;
            }

            // 今の内容に対する完全な判定が既にあるときは、軽い判定で上書きしない。
            if (view.Report != null && view.ReportComplete &&
                OmniAiJudgeReportRules.SameFingerprint(view.Report.sourceFingerprint, view.CurrentSourceFingerprint))
            {
                Recompute(view);
                return;
            }

            OmniJudgeReport report = m_Env.PreJudge(view.Path);
            if (report == null) return;
            view.Report = report;
            // 依頼があるときは、再読み込みの後も「修正後も変換不能」を出せるよう保存する。依頼の無い大量の Shader には書かない。
            if (view.Request != null && !string.IsNullOrEmpty(view.Guid)) m_Store.SaveJudge(view.Guid, report);
            Recompute(view);
        }

        private bool RunJudgeCore(OmniAiShaderView view, bool skipCompile, bool showProgress, Func<bool> isCancelled)
        {
            var run = new OmniAiJudgeRun { SkipCompile = skipCompile, ShowProgress = showProgress, IsCancelled = isCancelled };
            OmniJudgeReport report = m_Env.Judge(view.Path, run);
            if (run.Cancelled || report == null)
            {
                // 合否不明。失敗として保存しない（前の結果をそのまま残す）。
                view.Message = OmniL10n.Tr("The judgement was cancelled, so the result is unknown.");
                return false;
            }

            UpdateFingerprints(view);
            view.Report = report;
            view.Message = null;
            RecordAiOutputIfChanged(view);
            // コンパイルを飛ばした合格は完全な判定ではない。保存しない。
            if (!skipCompile && !string.IsNullOrEmpty(view.Guid)) m_Store.SaveJudge(view.Guid, report);
            Recompute(view);
            return true;
        }

        // AI が元を直した後の最初の判定で、その時点の各ファイルの状態を記録する（退避から戻すとき、AI の後に人が直した分を警告するため）。
        private void RecordAiOutputIfChanged(OmniAiShaderView view)
        {
            if (view.Request == null || string.IsNullOrEmpty(view.Guid)) return;
            if (OmniAiJudgeReportRules.SameFingerprint(view.Request.sourceFingerprintAtRequest, view.CurrentSourceFingerprint)) return;
            m_Store.RecordAiOutput(view.Guid, view.Request.attempt);
        }

        // ── 依頼 ───────────────────────────────────────────────

        /// <summary>
        /// Shader Graph の作業の形を決めます。ShaderLab は空。チャットは常に手順書。エージェントの 1 回目は直接編集で、
        /// 直接編集した依頼の後の判定が失敗した（AI 修正後も変換不能）ときと、前回が手順書へ切り替えたエージェント依頼のときは手順書。
        /// </summary>
        internal static string DecideGraphMode(string mode, bool isGraph, OmniAiRequest previous, OmniAiConversionStatus previousStatus)
        {
            if (!isGraph) return string.Empty;
            if (string.Equals(mode, OmniAiRequest.ModeChat, StringComparison.Ordinal)) return OmniAiRequest.GraphManual;
            if (previous == null) return OmniAiRequest.GraphDirect;
            bool previousWasAgent = string.Equals(previous.mode, OmniAiRequest.ModeAgent, StringComparison.Ordinal);
            if (previousWasAgent && string.Equals(previous.graphMode, OmniAiRequest.GraphManual, StringComparison.Ordinal))
                return OmniAiRequest.GraphManual;
            if (string.Equals(previous.graphMode, OmniAiRequest.GraphDirect, StringComparison.Ordinal) &&
                previousStatus == OmniAiConversionStatus.AiFailedAgain)
                return OmniAiRequest.GraphManual;
            return OmniAiRequest.GraphDirect;
        }

        /// <summary>次の依頼の試行回数。前の依頼と、残っている退避の最大の番号の、大きいほうの次。</summary>
        internal int NextAttempt(OmniAiShaderView view)
        {
            int highest = view.Request != null ? view.Request.attempt : 0;
            if (!string.IsNullOrEmpty(view.Guid))
            {
                try
                {
                    string snapshots = Path.Combine(m_Store.DirectoryFor(view.Guid), "snapshots");
                    if (Directory.Exists(snapshots))
                    {
                        foreach (string directory in Directory.GetDirectories(snapshots))
                        {
                            if (int.TryParse(Path.GetFileName(directory), out int number) && number > highest) highest = number;
                        }
                    }
                }
                catch (Exception)
                {
                    // 退避の一覧が読めなくても、前の依頼の次の番号で進められる。
                }
            }

            return highest + 1;
        }

        /// <summary>
        /// 依頼のプロンプトを組み立てます（まだ記録しない）。利用者へ含めるファイルと警告を見せて、了承されたら <see cref="CommitRequest"/> で確定します。
        /// </summary>
        internal OmniAiPreparedRequest PrepareRequest(string path, string mode, bool experimental,
            string switchFailure = null)
        {
            try
            {
                string key = Normalize(path);
                if (!IsUserOwnedCached(key))
                    return PrepareFailure(OmniL10n.Tr("This Shader is not an editable custom Shader, so no AI request can be made: {0}", key));
                OmniAiShaderView view = GetOrCreateView(key);
                if (string.IsNullOrEmpty(view.Guid))
                    return PrepareFailure(OmniL10n.Tr("The asset has no GUID yet. Import it first."));
                UpdateFingerprints(view);
                if (string.IsNullOrEmpty(view.CurrentSourceFingerprint))
                    return PrepareFailure(OmniL10n.Tr("Could not read the Shader to compute its fingerprint."));

                // 失敗の内容をプロンプトに正しく入れるため、判定が今の内容に対するものでなければ事前判定を撮り直す（軽い）。
                bool reportIsCurrent = view.Report != null &&
                    OmniAiJudgeReportRules.SameFingerprint(view.Report.sourceFingerprint, view.CurrentSourceFingerprint);
                if (!reportIsCurrent) PreJudgeCore(view);
                Recompute(view);

                bool chat = string.Equals(mode, OmniAiRequest.ModeChat, StringComparison.Ordinal);
                int attempt = NextAttempt(view);
                string graphMode = DecideGraphMode(chat ? OmniAiRequest.ModeChat : OmniAiRequest.ModeAgent, view.IsGraph, view.Request, view.Status);

                var files = new List<string>();
                m_Env.CollectOwnedFiles(key, view.IsGraph, files);
                m_Env.DetectVersions(out string unityVersion, out string urpVersion);
                var promptRequest = new OmniAiPromptRequest
                {
                    SourcePath = key,
                    ShaderName = m_Env.GetShaderName(key),
                    IsGraph = view.IsGraph,
                    UnityVersion = unityVersion,
                    UrpVersion = urpVersion,
                    Judge = view.Report,
                    SwitchFailure = switchFailure,
                    Attempt = attempt,
                    PreviousResult = attempt > 1 ? view.Result : null,
                    GraphMode = string.IsNullOrEmpty(graphMode) ? OmniAiRequest.GraphDirect : graphMode,
                    GraphSummary = view.IsGraph ? m_Env.BuildGraphSummary(key) : null,
                    ExperimentalDeferred = experimental,
                    ResultJsonPath = chat ? null : OmniAiConversionStore.ResultRelativePath(view.Guid),
                };
                foreach (string file in files)
                {
                    // Graph の JSON は全文を入れない（親の Graph も、使っている Sub Graph も、ノード要約と一覧だけ）。
                    bool graphSource = view.IsGraph && (OmniAiPathRules.AreSame(file, key) ||
                        file.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase));
                    promptRequest.OwnedFiles.Add(new OmniAiOwnedFile(file, chat && !graphSource ? m_Env.ReadText(file) : null));
                }

                OmniAiPrompt prompt = PromptBuilder(promptRequest, chat);
                if (prompt == null || !prompt.Success)
                    return PrepareFailure(prompt != null ? prompt.Error : OmniL10n.Tr("The prompt could not be built."));

                var prepared = new OmniAiPreparedRequest
                {
                    Success = true,
                    Path = key,
                    Mode = chat ? OmniAiRequest.ModeChat : OmniAiRequest.ModeAgent,
                    Attempt = attempt,
                    GraphMode = view.IsGraph ? graphMode : string.Empty,
                    Experimental = experimental,
                    SourceFingerprint = view.CurrentSourceFingerprint,
                    Prompt = prompt,
                };
                prepared.SnapshotPaths.AddRange(prompt.IncludedFiles);
                return prepared;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return PrepareFailure(exception.Message);
            }
        }

        private static OmniAiPreparedRequest PrepareFailure(string error) =>
            new OmniAiPreparedRequest { Success = false, Error = error };

        /// <summary>
        /// 依頼を確定します。前の結果 JSON を <c>result.&lt;n&gt;.json</c> へ移し、変更を許すファイルを退避し、request.json（見張るパスつき）を書いて、試行回数を進めます。
        /// 退避に失敗したら何も確定しません。
        /// </summary>
        internal OmniAiOperationResult CommitRequest(OmniAiPreparedRequest prepared)
        {
            try
            {
                if (prepared == null || !prepared.Success) return OmniAiOperationResult.Failure(prepared?.Error);
                OmniAiShaderView view = GetOrCreateView(prepared.Path);
                if (string.IsNullOrEmpty(view.Guid)) return OmniAiOperationResult.Failure(OmniL10n.Tr("The asset has no GUID yet. Import it first."));

                m_Store.ArchiveResult(view.Guid, Math.Max(0, prepared.Attempt - 1));
                if (!m_Store.TryCreateSnapshot(view.Guid, prepared.Attempt, prepared.SnapshotPaths, out _, out string snapshotError))
                    return OmniAiOperationResult.Failure(snapshotError ?? OmniL10n.Tr("Could not back up the files."));

                UpdateFingerprints(view);
                var watched = new List<string>(prepared.SnapshotPaths);
                if (!watched.Exists(p => OmniAiPathRules.AreSame(p, prepared.Path))) watched.Insert(0, prepared.Path);
                var request = new OmniAiRequest
                {
                    source = prepared.Path,
                    mode = prepared.Mode,
                    attempt = prepared.Attempt,
                    graphMode = view.IsGraph ? prepared.GraphMode : string.Empty,
                    experimental = prepared.Experimental,
                    sourceFingerprintAtRequest = view.CurrentSourceFingerprint ?? prepared.SourceFingerprint,
                    watchedPaths = watched,
                    createdUtc = DateTime.UtcNow.ToString("o"),
                };
                if (!m_Store.SaveRequest(view.Guid, request))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("Could not write the request record."));

                view.Request = request;
                view.Result = null;
                view.ResultError = null;
                view.Message = null;
                Recompute(view);
                RecountAll();
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Recorded AI request {0} for {1}.", request.attempt, prepared.Path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        // ── 結果の取り込み ──────────────────────────────────────

        /// <summary>
        /// AI の結果 JSON を取り込みます。<paramref name="pastedText"/> が null なら、決まったパスの result.json を読みます（エージェント）。
        /// 検査（source・試行回数・許可範囲・規則）に通ったものだけを取り込み、貼り付けは result.json へ保存します。
        /// </summary>
        internal OmniAiOperationResult IngestResult(string path, string pastedText)
        {
            try
            {
                string key = Normalize(path);
                OmniAiShaderView view = TryGetView(key);
                if (view == null || view.Request == null)
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("There is no AI request for this Shader. Copy a prompt first."));

                OmniAiConversionResult result;
                string error;
                if (pastedText != null)
                {
                    if (!OmniAiConversionResult.TryExtract(pastedText, out result, out error))
                        return Reject(view, error);
                }
                else if (!m_Store.TryReadResult(view.Guid, out result, out error))
                {
                    return Reject(view, error ?? OmniL10n.Tr("result.json is missing."));
                }

                if (!OmniAiConversionResult.TryValidate(result, key, view.Request.watchedPaths, out error,
                        view.Request.attempt, view.Request.experimental))
                    return Reject(view, error);

                if (pastedText != null && !m_Store.SaveResult(view.Guid, result))
                    return Reject(view, OmniL10n.Tr("Could not save the result."));

                var extra = new List<string>(result.modifiedFiles ?? new List<string>());
                if (result.graph != null && result.graph.customFunctionFiles != null) extra.AddRange(result.graph.customFunctionFiles);
                m_Store.RecordAiOutput(view.Guid, view.Request.attempt, extra, overwrite: true);

                view.Result = result;
                view.ResultError = null;
                view.Message = null;
                UpdateFingerprints(view);
                Recompute(view);
                RecountAll();
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Imported the AI result for {0} (attempt {1}).", key, result.attempt));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        private OmniAiOperationResult Reject(OmniAiShaderView view, string error)
        {
            view.ResultError = error;
            RaiseChanged();
            return OmniAiOperationResult.Failure(OmniL10n.Tr("The AI result was not imported: {0}", error));
        }

        // ── 確認済み・検出の承認 ─────────────────────────────────

        /// <summary>機械判定に合格した今の内容を「確認済み」にします。Undo できます。</summary>
        internal OmniAiOperationResult Confirm(string path)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null || view.Report == null || !view.ReportComplete)
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("The Shader has not passed the full judgement."));
                if (!m_Env.TryComputeSourceFingerprint(view.Path, out string sourceFingerprint) ||
                    !OmniAiJudgeReportRules.SameFingerprint(sourceFingerprint, view.Report.sourceFingerprint))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("The Shader changed after it was judged. Judge it again first."));

                string kind = view.IsGraph ? OmniCustomShaderConversionConfirmations.KindGraph : OmniCustomShaderConversionConfirmations.KindShaderLab;
                if (!m_Env.Confirm(view.Path, kind, sourceFingerprint, view.Report.outputFingerprint))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("Could not mark the Shader as confirmed."));
                UpdateFingerprints(view);
                Recompute(view);
                RecountAll();
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Marked {0} as confirmed.", view.Path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        /// <summary>確認済みを外します（変換済み・未確認の青へ戻る）。Undo できます。</summary>
        internal OmniAiOperationResult Unconfirm(string path)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null) return OmniAiOperationResult.Failure(OmniL10n.Tr("This Shader is not tracked yet."));
                bool removed = m_Env.Unconfirm(view.Path);
                Recompute(view);
                RecountAll();
                RaiseChanged();
                return removed
                    ? OmniAiOperationResult.Success(OmniL10n.Tr("Removed the confirmation of {0}.", view.Path))
                    : OmniAiOperationResult.Failure(OmniL10n.Tr("There was no confirmation to remove."));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        /// <summary>機械判定の検出を「誤り」と承認します。承認は判定に効くので、続けて完全な判定を順番待ちへ積みます。</summary>
        internal OmniAiOperationResult ApproveSilentHit(string path, string hitFingerprint)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null) return OmniAiOperationResult.Failure(OmniL10n.Tr("This Shader is not tracked yet."));
                string kind = view.IsGraph ? OmniCustomShaderConversionConfirmations.KindGraph : OmniCustomShaderConversionConfirmations.KindShaderLab;
                if (!m_Env.ApproveSilentHit(view.Path, kind, hitFingerprint))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("The detection was already approved."));
                Enqueue(view.Path, full: true, skipCompile: false, showProgress: true, isCancelled: null);
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Approved the detection. Judging {0} again…", view.Path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        /// <summary>承認した検出を取り消し、完全な判定を順番待ちへ積みます。</summary>
        internal OmniAiOperationResult RevokeSilentHit(string path, string hitFingerprint)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null) return OmniAiOperationResult.Failure(OmniL10n.Tr("This Shader is not tracked yet."));
                if (!m_Env.RevokeSilentHit(view.Path, hitFingerprint))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("There was no approval to revoke."));
                Enqueue(view.Path, full: true, skipCompile: false, showProgress: true, isCancelled: null);
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Revoked the approval. Judging {0} again…", view.Path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        // ── 退避から戻す ────────────────────────────────────────

        /// <summary>退避と今のファイルの差を説明します（戻す前の確認用）。退避が無ければ null。</summary>
        internal IReadOnlyList<OmniAiRestoreItem> DescribeRestore(string path)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null || view.Request == null || string.IsNullOrEmpty(view.Guid)) return null;
                return m_Store.DescribeRestore(view.Guid, view.Request.attempt, ExtraPathsOf(view));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return null;
            }
        }

        /// <summary>
        /// 依頼時の退避から戻します。AI が作ったファイルは Unity のごみ箱へ移します。戻した後は、依頼を取り下げ
        /// （request.json を消し、結果を <c>result.&lt;n&gt;.json</c> へ移す。試行回数は退避の番号から続く）、元の内容を判定し直します。
        /// </summary>
        internal OmniAiOperationResult Restore(string path)
        {
            try
            {
                OmniAiShaderView view = TryGetView(Normalize(path));
                if (view == null || view.Request == null || string.IsNullOrEmpty(view.Guid))
                    return OmniAiOperationResult.Failure(OmniL10n.Tr("There is no AI request to restore from."));

                int attempt = view.Request.attempt;
                OmniAiRestoreReport report = m_Store.Restore(view.Guid, attempt, null, ExtraPathsOf(view), m_Env.MoveToTrash);
                foreach (string restored in report.Restored) m_Env.ImportAsset(restored);
                foreach (string trashed in report.Trashed) m_Env.ImportAsset(trashed);

                if (!report.Succeeded)
                {
                    // 一部だけ戻せた。依頼は残し、失敗したファイルを知らせる。
                    view.Message = OmniL10n.Tr("Could not restore: {0}", string.Join(", ", report.Failed));
                    RaiseChanged();
                    return OmniAiOperationResult.Failure(view.Message);
                }

                m_Store.ArchiveResult(view.Guid, attempt);
                try
                {
                    string requestFile = m_Store.RequestPath(view.Guid);
                    if (File.Exists(requestFile)) File.Delete(requestFile);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }

                view.Request = null;
                view.Result = null;
                view.ResultError = null;
                view.Message = null;
                UpdateFingerprints(view);
                Enqueue(view.Path, full: false, skipCompile: false, showProgress: false, isCancelled: null);
                Recompute(view);
                RecountAll();
                RaiseChanged();
                return OmniAiOperationResult.Success(OmniL10n.Tr("Restored {0} file(s) and moved {1} created file(s) to the trash.",
                    report.Restored.Count, report.Trashed.Count));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return OmniAiOperationResult.Failure(exception.Message);
            }
        }

        private static List<string> ExtraPathsOf(OmniAiShaderView view)
        {
            var extra = new List<string>();
            if (view.Result == null) return extra;
            if (view.Result.modifiedFiles != null) extra.AddRange(view.Result.modifiedFiles);
            if (view.Result.graph != null && view.Result.graph.customFunctionFiles != null)
                extra.AddRange(view.Result.graph.customFunctionFiles);
            return extra;
        }

        // ── 状態の計算 ──────────────────────────────────────────

        /// <summary>保存済みのデータと現在の指紋から、状態を求めます（入出力は確認済みの表の参照だけ）。</summary>
        private void Recompute(OmniAiShaderView view)
        {
            view.Result = view.CurrentResult;
            view.ReportComplete = OmniAiJudgeReportRules.IsCompileVerified(view.Report);
            view.OutputDrifted = view.Report != null && view.ReportComplete &&
                !string.IsNullOrEmpty(view.Report.outputFingerprint) && !string.IsNullOrEmpty(view.CurrentOutputFingerprint) &&
                !string.Equals(view.Report.outputFingerprint, view.CurrentOutputFingerprint, StringComparison.OrdinalIgnoreCase);
            view.Confirmation = string.IsNullOrEmpty(view.CurrentSourceFingerprint)
                ? OmniCustomShaderConversionConfirmations.State.None
                : m_Env.GetConfirmation(view.Path, view.CurrentSourceFingerprint, view.CurrentOutputFingerprint);

            OmniAiConversionInputs inputs = BuildInputs(view);
            view.Status = OmniAiConversionState.Evaluate(in inputs);
            view.ShowsBeta = ComputeBeta(view);
            view.FirstFailure = ComputeFirstFailure(view);
            view.StatusTooltip = view.Status == OmniAiConversionStatus.None
                ? string.Empty
                : OmniAiConversionStatusText.Tooltip(view.Status, view.Attempt, view.ShowsBeta, view.FirstFailure);
        }

        /// <summary>状態の入力を組み立てます（純粋関数。テストから直接呼べる）。</summary>
        internal static OmniAiConversionInputs BuildInputs(OmniAiShaderView view)
        {
            var inputs = new OmniAiConversionInputs { CurrentSourceFingerprint = view.CurrentSourceFingerprint };
            if (view.Request != null)
            {
                inputs.HasRequest = true;
                inputs.Attempt = view.Request.attempt;
                inputs.RequestSourceFingerprint = view.Request.sourceFingerprintAtRequest;
                inputs.Experimental = view.Request.experimental;
                if (view.CurrentResult is { } result)
                {
                    inputs.HasResult = true;
                    inputs.ResultAction = result.action;
                    inputs.HasManualSteps = result.HasManualSteps;
                }
            }

            // 合否が確定していない結果（事前判定の合格、コンパイルを飛ばした合格）は、判定が無いものとして扱う。
            if (OmniAiJudgeReportRules.IsDefinitive(view.Report))
            {
                inputs.HasJudge = true;
                inputs.JudgePassed = view.Report.passed;
                inputs.JudgeSourceFingerprint = view.Report.sourceFingerprint;
                inputs.JudgeOutputFingerprint = view.Report.outputFingerprint;
            }

            if (view.Confirmation == OmniCustomShaderConversionConfirmations.State.Confirmed)
            {
                inputs.HasConfirmation = true;
                inputs.ConfirmedSourceFingerprint = view.CurrentSourceFingerprint;
                inputs.ConfirmedOutputFingerprint = view.Report != null ? view.Report.outputFingerprint : null;
            }

            return inputs;
        }

        private static bool ComputeBeta(OmniAiShaderView view)
        {
            if (view.Request == null || !view.Request.experimental) return false;
            if (view.Result == null) return true;
            return view.Result.experimental || string.Equals(view.Result.route, "I", StringComparison.Ordinal);
        }

        private static string ComputeFirstFailure(OmniAiShaderView view)
        {
            if (view.Status == OmniAiConversionStatus.AiNotApplicable && view.Result != null)
            {
                OmniAiRuleResult rule = view.Result.FirstFailedRule();
                string reason = !string.IsNullOrWhiteSpace(view.Result.routeReason)
                    ? view.Result.routeReason
                    : rule != null ? rule.reason : string.Empty;
                return string.IsNullOrWhiteSpace(reason)
                    ? OmniL10n.Tr("Route {0}", view.Result.route)
                    : OmniL10n.Tr("Route {0}: {1}", view.Result.route, reason);
            }

            if (view.Report != null && !view.Report.passed && !string.IsNullOrEmpty(view.Report.firstFailure))
                return view.Report.firstFailure;
            return string.Empty;
        }

        private void UpdateFingerprints(OmniAiShaderView view)
        {
            view.CurrentSourceFingerprint = m_Env.TryComputeSourceFingerprint(view.Path, out string source) ? source : null;
            view.CurrentOutputFingerprint = m_Env.TryComputeOutputFingerprint(view.Path, out string output) ? output : string.Empty;
        }

        private void RecountAll()
        {
            int pending = 0;
            int unconfirmed = 0;
            int notSupported = 0;
            int notConvertible = 0;
            foreach (OmniAiShaderView view in m_Views.Values)
            {
                switch (view.Status)
                {
                    case OmniAiConversionStatus.AiPending: pending++; break;
                    case OmniAiConversionStatus.ConvertedUnconfirmed: unconfirmed++; break;
                    case OmniAiConversionStatus.AiNotApplicable: notSupported++; break;
                    case OmniAiConversionStatus.Unconvertible:
                    case OmniAiConversionStatus.AiFailedAgain: notConvertible++; break;
                }
            }

            m_PendingRequestCount = pending;
            m_UnconfirmedCount = unconfirmed;
            m_NotSupportedCount = notSupported;
            m_NotConvertibleCount = notConvertible;
        }

        // ── 内部 ───────────────────────────────────────────────

        private OmniAiShaderView GetOrCreateView(string path)
        {
            string key = Normalize(path);
            if (m_Views.TryGetValue(key, out OmniAiShaderView existing)) return existing;
            var view = new OmniAiShaderView
            {
                Path = key,
                Guid = m_Env.GuidOf(key),
                IsGraph = key.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase),
            };
            LoadFromDisk(view);
            m_Views[key] = view;
            return view;
        }

        private void LoadFromDisk(OmniAiShaderView view)
        {
            if (string.IsNullOrEmpty(view.Guid)) return;
            view.Request = m_Store.LoadRequest(view.Guid);
            view.Report = m_Store.LoadJudge(view.Guid);
            if (view.Request == null) return;

            if (!m_Store.TryReadResult(view.Guid, out OmniAiConversionResult result, out string error))
            {
                view.ResultError = error;
                return;
            }
            if (OmniAiConversionResult.TryValidate(result, view.Path, view.Request.watchedPaths, out error,
                    view.Request.attempt, view.Request.experimental))
                view.Result = result;
            else
                view.ResultError = error;
        }

        private void Enqueue(string path, bool full, bool skipCompile, bool showProgress, Func<bool> isCancelled)
        {
            for (int i = 0; i < m_Jobs.Count; i++)
            {
                if (!string.Equals(m_Jobs[i].Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                Job existing = m_Jobs[i];
                if (full && !existing.Full)
                {
                    existing.Full = true;
                    existing.SkipCompile = skipCompile;
                    existing.ShowProgress = showProgress;
                    existing.IsCancelled = isCancelled;
                    m_Jobs[i] = existing;
                }

                return;
            }

            m_Jobs.Add(new Job { Path = path, Full = full, SkipCompile = skipCompile, ShowProgress = showProgress, IsCancelled = isCancelled });
            OmniAiShaderView view = TryGetView(path);
            if (view != null) view.JudgeQueued = true;
            m_Env.AddUpdate(m_Tick);
        }

        private bool IsQueued(string path)
        {
            foreach (Job job in m_Jobs)
            {
                if (string.Equals(job.Path, path, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private void RaiseChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        internal static string Normalize(string path) => OmniAiPathRules.Normalize(path);
    }
}
