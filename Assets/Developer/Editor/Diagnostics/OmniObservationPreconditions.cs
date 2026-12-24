using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>Editor が OS の前面にあるかどうかです。</summary>
    public enum OmniForegroundState
    {
        Unknown = 0,
        Foreground = 1,
        Background = 2,
    }

    /// <summary>
    /// 前提の判定に使う Editor 環境の値です。実 Editor からは
    /// <see cref="OmniObservationEnvironmentReader"/> が読み、テストは偽の値を直接作ります。
    /// </summary>
    [Serializable]
    public struct OmniObservationEnvironment
    {
        public bool isPlaying;
        public bool isPlayingOrWillChangePlaymode;
        public bool isCompiling;
        public bool isUpdating;
        public bool scriptCompilationFailed;

        /// <summary>自動化の入口だけが知る値です。Reader は false を入れます。</summary>
        public bool testRunActive;

        /// <summary>自動化の入口だけが知る値です。Reader は false を入れます。</summary>
        public bool refreshPending;

        /// <summary>active Scene の path です。無題の Scene は "&lt;untitled&gt;" です。</summary>
        public string activeScenePath;

        public string[] loadedScenePaths;
        public string[] dirtyScenePaths;
        public OmniForegroundState foreground;
        public int foregroundLossCount;
        public bool hasSceneView;

        /// <summary>遮蔽を読んだときだけ意味を持ちます。Omni Overlay が表示かつ展開されていれば true です。</summary>
        public bool omniOverlayExpanded;

        /// <summary>
        /// 遮蔽を読んだときだけ意味を持ちます。Scene View に重なる浮いたウィンドウの "Type(rect)" で、診断用です。
        /// Scene View と重なるだけでは測定した画素を遮ったとは言えないので、前提にはしません（測定領域との重なりは
        /// <see cref="OmniObservationPreconditions.EvaluateRegionOcclusion"/> で判定します）。
        /// </summary>
        public string[] floatingWindowsOverSceneView;
    }

    /// <summary>画面や画像の上で観測を遮り得るもの（浮いたウィンドウなど）の名前と矩形です。</summary>
    [Serializable]
    public struct OmniScreenOccluder
    {
        public string name;

        /// <summary>測定領域と同じ座標系の矩形です。</summary>
        public RectInt rect;

        public OmniScreenOccluder(string name, RectInt rect)
        {
            this.name = name;
            this.rect = rect;
        }
    }

    /// <summary>観測を始める前に満たすべき前提です。</summary>
    [Serializable]
    public struct OmniObservationRequirements
    {
        /// <summary>
        /// 読み込まれているべき Scene の path の集合です。null なら照合しません。空配列は何も読み込まれて
        /// いないことを要求します。
        /// </summary>
        public string[] expectedScenePaths;

        public bool requireForeground;
        public bool allowPlayMode;
        public bool requireCleanScenes;
        public bool requireSceneView;

        /// <summary>
        /// Omni Overlay が展開されていないことを要求します。浮いたウィンドウは測定領域が分かる観測者が
        /// <see cref="OmniObservationPreconditions.EvaluateRegionOcclusion"/> で判定します。
        /// </summary>
        public bool requireNoOcclusion;
    }

    /// <summary>観測窓の開始と終了で読む値です。</summary>
    [Serializable]
    public struct OmniObservationWindowSample
    {
        public int foregroundLossCount;
        public bool applicationActive;

        /// <summary>呼び出し側が数えた、対象 View の描画回数などです。</summary>
        public long observedFrames;

        public bool hasBrgSample;
        public int brgBackendGeneration;
        public int brgCullingSequence;
    }

    /// <summary>観測窓の間に満たすべき前提です。</summary>
    [Serializable]
    public struct OmniObservationWindowRequirements
    {
        /// <summary>窓の間に進むべき描画回数の下限です。0 なら照合しません。</summary>
        public long minimumObservedFrames;

        public bool requireBrgAdvance;
        public bool requireForegroundThroughout;
    }

    /// <summary>テスト実行の集計値です。</summary>
    [Serializable]
    public struct OmniTestRunCounts
    {
        public int passed;
        public int failed;
        public int skipped;
        public int inconclusive;

        /// <summary>選ばれたテストの総数です。</summary>
        public int Total => passed + failed + skipped + inconclusive;
    }

    /// <summary>
    /// テスト結果の木の 1 節点です（名前空間・fixture・パラメーター化メソッド・test case のどれでも）。
    /// </summary>
    [Serializable]
    public struct OmniTestNode
    {
        public string fullName;

        /// <summary>この節点の配下（自身を含む）で、合格か不合格になった test case の数です。</summary>
        public int executedLeafCount;

        public OmniTestNode(string fullName, int executedLeafCount)
        {
            this.fullName = fullName;
            this.executedLeafCount = executedLeafCount;
        }
    }

    /// <summary>画像から数えた、比較の対象と背景の画素数です。</summary>
    [Serializable]
    public struct OmniImageEvidence
    {
        public bool hasTargetMask;
        public int totalPixels;

        /// <summary>mask 内の画素数です。mask が無い場合は全画素数です。</summary>
        public int targetPixels;

        /// <summary>背景色と閾値以上に違う画素数です（mask があれば mask 内だけを数えます）。</summary>
        public int nonBackgroundPixels;
    }

    /// <summary>入力到達ログを、入力の前後で読んだ値です。</summary>
    [Serializable]
    public struct OmniInputDeliveryEvidence
    {
        /// <summary>読んだセッションが、入力の前に始めたセッションと同じで、まだ有効でした。</summary>
        public bool sessionMatched;

        /// <summary>セッションが assembly の再読み込みで終わったことが記録されていました。</summary>
        public bool assemblyReloaded;

        /// <summary>入力の開始時刻以降に記録された、期待した操作のイベントの数です（期待が無ければ全イベント）。</summary>
        public int deliveredEventCount;

        /// <summary>リングバッファから捨てた記録の数です（診断用）。</summary>
        public long droppedEventCount;

        /// <summary>セッションの間にテスト実行が進行していました（合成イベントが混ざり得ます）。</summary>
        public bool testRunDuringSession;

        /// <summary>セッションの間に受理された、状態の照会とログの操作以外の自動化の要求の数です。</summary>
        public int otherAutomationRequestsDuringSession;
    }

    /// <summary>
    /// 観測の前提を判定する純粋関数です。入力は値だけで、静的な状態や Editor の API を読みません。
    /// 前提が 1 つでも崩れた観測は、計測が合格でも不合格でも <see cref="OmniObservationOutcome.Unavailable"/> です。
    /// </summary>
    public static class OmniObservationPreconditions
    {
        /// <summary>
        /// 落ち着きの更新を終えた観測が、描画の開始を待つ時間の上限（秒）です。Editor の更新と View の描画は
        /// 同じ頻度とは限らないため、更新の回数ではなくこの時間で待ちます。
        /// </summary>
        public const double RenderStartWaitSeconds = 5.0;

        /// <summary>
        /// 落ち着きの更新を終えた観測で、窓の開始の後の描画がまだ始まっていなければ、期限まで描画を待つかを返します。
        /// 最初に待つと決めた時点で <paramref name="deadline"/>（0 なら未設定）に期限を入れます。描画が始まっていれば、
        /// または期限を過ぎていれば false で、呼び出し側が <see cref="EvaluateWindow"/> で窓を判定します。
        /// </summary>
        /// <param name="begin">窓の開始の値です。</param>
        /// <param name="end">現在の窓の値です。</param>
        /// <param name="now">現在の Editor の時刻です。</param>
        /// <param name="deadline">描画を待つ期限です。窓を開始するたびに 0 へ戻します。</param>
        public static bool ShouldWaitForRender(
            in OmniObservationWindowSample begin,
            in OmniObservationWindowSample end,
            double now,
            ref double deadline)
        {
            if (end.observedFrames > begin.observedFrames)
            {
                return false;
            }

            if (deadline <= 0.0)
            {
                deadline = now + RenderStartWaitSeconds;
            }

            return now < deadline;
        }

        /// <summary>Editor 環境の前提を判定します。</summary>
        public static OmniObservationReport Evaluate(
            string observer,
            in OmniObservationEnvironment environment,
            in OmniObservationRequirements requirements)
        {
            var reasons = new List<OmniObservationReason>();
            var detail = new StringBuilder();
            string[] loaded = environment.loadedScenePaths ?? Array.Empty<string>();
            if (requirements.expectedScenePaths != null)
            {
                string[] expected = requirements.expectedScenePaths;
                List<string> extra = Except(loaded, expected);
                List<string> missing = Except(expected, loaded);
                if (extra.Count > 0)
                {
                    reasons.Add(OmniObservationReason.ExtraSceneLoaded);
                    AppendDetail(detail, "extraScenes=" + string.Join("|", extra));
                }
                if (missing.Count > 0)
                {
                    reasons.Add(OmniObservationReason.ExpectedSceneMissing);
                    AppendDetail(detail, "missingScenes=" + string.Join("|", missing));
                }
            }

            string[] dirty = environment.dirtyScenePaths ?? Array.Empty<string>();
            if (requirements.requireCleanScenes && dirty.Length > 0)
            {
                reasons.Add(OmniObservationReason.DirtySceneLoaded);
                AppendDetail(detail, "dirtyScenes=" + string.Join("|", dirty));
            }
            if (!requirements.allowPlayMode &&
                (environment.isPlaying || environment.isPlayingOrWillChangePlaymode))
            {
                reasons.Add(OmniObservationReason.PlayModeActive);
            }
            if (environment.isCompiling)
            {
                reasons.Add(OmniObservationReason.Compiling);
            }
            if (environment.isUpdating)
            {
                reasons.Add(OmniObservationReason.AssetDatabaseUpdating);
            }
            if (environment.scriptCompilationFailed)
            {
                reasons.Add(OmniObservationReason.ScriptCompilationFailed);
            }
            if (environment.testRunActive)
            {
                reasons.Add(OmniObservationReason.TestRunActive);
            }
            if (environment.refreshPending)
            {
                reasons.Add(OmniObservationReason.RefreshPending);
            }
            if (requirements.requireForeground)
            {
                if (environment.foreground == OmniForegroundState.Background)
                {
                    reasons.Add(OmniObservationReason.EditorNotForeground);
                }
                else if (environment.foreground != OmniForegroundState.Foreground)
                {
                    reasons.Add(OmniObservationReason.ForegroundUnknown);
                }
            }
            if (requirements.requireSceneView && !environment.hasSceneView)
            {
                reasons.Add(OmniObservationReason.SceneViewUnavailable);
            }
            if (requirements.requireNoOcclusion && environment.omniOverlayExpanded)
            {
                reasons.Add(OmniObservationReason.OccludedByOverlay);
            }

            OmniObservationReport report = CreateFromReasons(observer, reasons, detail.ToString());
            report.environment = environment;
            return report;
        }

        /// <summary>
        /// 観測窓の開始と終了の値から、窓の間の前提を判定します。前面は窓の開始の時点では問わず、
        /// 窓の間に前面を失っていないこと（喪失回数が同じで、終了時に前面）だけを要求します。
        /// BRG の前進は、描画が進んだことを確かめない窓（<see cref="OmniObservationWindowRequirements.minimumObservedFrames"/>
        /// が 0）か、描画も進まなかった窓では前提の崩れ（Unavailable）です。描画が進んだのに BRG の culling が
        /// 進まなかった窓は、BRG が描画された View を cull しなかったという製品の失敗の証拠なので、前提の報告ではなく
        /// <see cref="OmniObservationOutcome.Failed"/>（理由 <see cref="OmniObservationReason.BrgSequenceDidNotAdvance"/>
        /// と他の崩れを併記）を返します。呼び出し側は Failed を前提として記録せず、計測の不合格として扱います。
        /// </summary>
        public static OmniObservationReport EvaluateWindow(
            string observer,
            in OmniObservationWindowSample begin,
            in OmniObservationWindowSample end,
            in OmniObservationWindowRequirements requirements)
        {
            var reasons = new List<OmniObservationReason>();
            var detail = new StringBuilder();
            if (requirements.requireForegroundThroughout &&
                (end.foregroundLossCount != begin.foregroundLossCount || !end.applicationActive))
            {
                reasons.Add(OmniObservationReason.ForegroundLostDuringObservation);
                AppendDetail(
                    detail,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "foregroundLoss={0}->{1}, activeAtEnd={2}",
                        begin.foregroundLossCount,
                        end.foregroundLossCount,
                        end.applicationActive));
            }
            bool framesRequired = requirements.minimumObservedFrames > 0;
            bool framesAdvanced = framesRequired &&
                end.observedFrames - begin.observedFrames >= requirements.minimumObservedFrames;
            if (framesRequired && !framesAdvanced)
            {
                reasons.Add(OmniObservationReason.FramesDidNotAdvance);
                AppendDetail(
                    detail,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "frames={0}->{1}, minimum={2}",
                        begin.observedFrames,
                        end.observedFrames,
                        requirements.minimumObservedFrames));
            }
            // 開始の時点で対象の View の culling がまだ 1 回も無い（標本が無い）場合は、その世代の順番 0 として扱います
            // （backend を作り直した直後の撮影の設定など）。終了の時点に標本が無ければ進んでいません。
            bool renderedWithoutBrgAdvance = false;
            if (requirements.requireBrgAdvance &&
                (!end.hasBrgSample ||
                 !HasBrgAdvanced(
                     begin.brgBackendGeneration,
                     begin.hasBrgSample ? begin.brgCullingSequence : 0,
                     end.brgBackendGeneration,
                     end.brgCullingSequence)))
            {
                renderedWithoutBrgAdvance = framesAdvanced;
                reasons.Add(OmniObservationReason.BrgSequenceDidNotAdvance);
                AppendDetail(
                    detail,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "brg={0}:{1}/{2}->{3}:{4}/{5}",
                        begin.hasBrgSample,
                        begin.brgBackendGeneration,
                        begin.brgCullingSequence,
                        end.hasBrgSample,
                        end.brgBackendGeneration,
                        end.brgCullingSequence));
            }

            if (renderedWithoutBrgAdvance)
            {
                AppendDetail(detail, "the view rendered but BRG did not cull it");
                return OmniObservationReport.Create(
                    observer, OmniObservationOutcome.Failed, reasons, detail.ToString());
            }

            return CreateFromReasons(observer, reasons, detail.ToString());
        }

        /// <summary>
        /// BRG の culling が窓の間に進んだかを返します。同じ backend 世代なら順番が増えたこと、世代が進んだ
        /// なら新しい世代で 1 回以上 culling したことを要求します。世代が戻った場合は false です。
        /// </summary>
        public static bool HasBrgAdvanced(
            int beginGeneration, int beginSequence, int endGeneration, int endSequence)
        {
            if (endGeneration == beginGeneration)
            {
                return endSequence > beginSequence;
            }

            return endGeneration > beginGeneration && endSequence > 0;
        }

        /// <summary>
        /// テスト実行の結果を分類します。テスト実行は独立した観測の集まりとして扱い、実行されたテストに
        /// 不合格があれば、他の理由があっても <see cref="OmniObservationOutcome.Failed"/>（理由は併記）です。
        /// 不合格が無く理由があれば <see cref="OmniObservationOutcome.Unavailable"/> です。
        /// </summary>
        /// <param name="observer">観測した入口の名前です。</param>
        /// <param name="counts">実行全体の集計値です。</param>
        /// <param name="requestedFilters">要求したテスト名です。null なら照合しません。</param>
        /// <param name="nodes">結果の木の全節点です。</param>
        public static OmniObservationReport ClassifyTestRun(
            string observer,
            OmniTestRunCounts counts,
            IReadOnlyList<string> requestedFilters,
            IReadOnlyList<OmniTestNode> nodes)
        {
            return ClassifyTestRunCore(observer, counts, requestedFilters, false, nodes);
        }

        /// <summary>
        /// 要求したテスト名を読めたかを添えてテスト実行を分類します。読めなかった（<paramref name="filtersKnown"/> が false）
        /// 要求は、全件の実行か名前付きの実行かを区別できません。不合格が無ければ合格にせず、
        /// <see cref="OmniObservationReason.TestFilterStateUnknown"/> の Unavailable にします。
        /// </summary>
        public static OmniObservationReport ClassifyTestRunWithFilterState(
            string observer,
            OmniTestRunCounts counts,
            bool filtersKnown,
            IReadOnlyList<string> requestedFilters,
            IReadOnlyList<OmniTestNode> nodes)
        {
            return filtersKnown
                ? ClassifyTestRunCore(observer, counts, requestedFilters, false, nodes)
                : ClassifyTestRunCore(observer, counts, null, true, nodes);
        }

        private static OmniObservationReport ClassifyTestRunCore(
            string observer,
            OmniTestRunCounts counts,
            IReadOnlyList<string> requestedFilters,
            bool filtersUnknown,
            IReadOnlyList<OmniTestNode> nodes)
        {
            var reasons = new List<OmniObservationReason>();
            var detail = new StringBuilder();
            if (filtersUnknown)
            {
                reasons.Add(OmniObservationReason.TestFilterStateUnknown);
                AppendDetail(detail, "requested test names were not recorded; the name check was not evaluated");
            }

            if (counts.Total == 0)
            {
                reasons.Add(OmniObservationReason.ZeroTests);
            }
            else if (counts.passed + counts.failed == 0)
            {
                reasons.Add(OmniObservationReason.NoTestExecuted);
            }

            if (requestedFilters != null)
            {
                var unmatched = new List<string>();
                foreach (string filter in requestedFilters)
                {
                    if (!IsFilterMatched(filter, nodes))
                    {
                        unmatched.Add(filter ?? "<null>");
                    }
                }
                if (unmatched.Count > 0)
                {
                    reasons.Add(OmniObservationReason.UnmatchedTestFilter);
                    AppendDetail(detail, "unmatched=" + string.Join("|", unmatched));
                }
            }

            AppendDetail(
                detail,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "passed={0}, failed={1}, skipped={2}, inconclusive={3}",
                    counts.passed,
                    counts.failed,
                    counts.skipped,
                    counts.inconclusive));
            OmniObservationOutcome outcome = counts.failed > 0
                ? OmniObservationOutcome.Failed
                : reasons.Count > 0
                    ? OmniObservationOutcome.Unavailable
                    : OmniObservationOutcome.Passed;
            return OmniObservationReport.Create(observer, outcome, reasons, detail.ToString());
        }

        /// <summary>
        /// テスト名の要求が、結果の木のいずれかの節点の完全名と完全一致し、その配下で 1 件以上のテストが
        /// 実行されたかを返します。前方一致は使いません（"FooTests" は "FooTestsExtra" に一致しません）。
        /// </summary>
        public static bool IsFilterMatched(string filter, IReadOnlyList<OmniTestNode> nodes)
        {
            if (string.IsNullOrEmpty(filter) || nodes == null)
            {
                return false;
            }

            for (int index = 0; index < nodes.Count; index++)
            {
                OmniTestNode node = nodes[index];
                if (node.executedLeafCount > 0 &&
                    string.Equals(node.fullName, filter, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 画像の画素を数えます。<paramref name="targetMask"/> が null なら mask 無しとして全画素を対象にし、
        /// mask があれば 0 以外の画素だけを対象にします。背景と RGB のいずれかの差が
        /// <paramref name="channelThreshold"/> 以上の画素を背景以外と数えます。
        /// </summary>
        /// <exception cref="ArgumentNullException">pixels が null の場合。</exception>
        /// <exception cref="ArgumentException">mask と pixels の長さが違う場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException">閾値が 1 から 255 の外の場合。</exception>
        public static OmniImageEvidence MeasureImage(
            Color32[] pixels, byte[] targetMask, Color32 background, int channelThreshold)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }
            if (targetMask != null && targetMask.Length != pixels.Length)
            {
                throw new ArgumentException(
                    "The target mask must have one entry per pixel.", nameof(targetMask));
            }
            if (channelThreshold < 1 || channelThreshold > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(channelThreshold));
            }

            int target = 0;
            int nonBackground = 0;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (targetMask != null && targetMask[index] == 0)
                {
                    continue;
                }

                target++;
                Color32 pixel = pixels[index];
                int difference = Math.Max(
                    Math.Abs(pixel.r - background.r),
                    Math.Max(
                        Math.Abs(pixel.g - background.g),
                        Math.Abs(pixel.b - background.b)));
                if (difference >= channelThreshold)
                {
                    nonBackground++;
                }
            }

            return new OmniImageEvidence
            {
                hasTargetMask = targetMask != null,
                totalPixels = pixels.Length,
                targetPixels = target,
                nonBackgroundPixels = nonBackground,
            };
        }

        /// <summary>
        /// 比較型の観測で、画像が比較の証拠になるかを判定します。対象が見えること自体を検査する観測では
        /// この前提を使わず、画素 0 を不合格として扱います。
        /// </summary>
        public static OmniObservationReport EvaluateImage(
            string observer, in OmniImageEvidence evidence, int minimumTargetPixels)
        {
            var reasons = new List<OmniObservationReason>();
            int minimum = Math.Max(1, minimumTargetPixels);
            if (evidence.hasTargetMask && evidence.targetPixels < minimum)
            {
                reasons.Add(OmniObservationReason.ForegroundPixelsZero);
            }
            if (evidence.nonBackgroundPixels == 0)
            {
                reasons.Add(OmniObservationReason.BackgroundOnly);
            }

            return CreateFromReasons(
                observer,
                reasons,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "pixels={0}, target={1}, nonBackground={2}, minimumTarget={3}",
                    evidence.totalPixels,
                    evidence.targetPixels,
                    evidence.nonBackgroundPixels,
                    minimum));
        }

        /// <summary>
        /// 測定に使った画素の領域に重なる遮蔽物を前提として判定します。<paramref name="measuredRegion"/> と
        /// <paramref name="occluders"/> の矩形は同じ座標系で渡します。辺が接するだけの遮蔽物と、領域の外の遮蔽物
        /// （Scene View には重なるが測定した画素には重ならない浮いたウィンドウなど）は理由にしません。
        /// 領域が空の場合は何も測っていないので理由にしません（全体が隠れて測定量が 0 になり得る観測者は、
        /// 画像全体を領域として渡します）。
        /// </summary>
        public static OmniObservationReport EvaluateRegionOcclusion(
            string observer, RectInt measuredRegion, IReadOnlyList<OmniScreenOccluder> occluders)
        {
            var overlapping = new List<string>();
            if (measuredRegion.width > 0 && measuredRegion.height > 0 && occluders != null)
            {
                for (int index = 0; index < occluders.Count; index++)
                {
                    OmniScreenOccluder occluder = occluders[index];
                    if (Overlaps(measuredRegion, occluder.rect))
                    {
                        overlapping.Add(
                            (occluder.name ?? "<unnamed>") + FormatRect(occluder.rect));
                    }
                }
            }

            var reasons = new List<OmniObservationReason>();
            if (overlapping.Count > 0)
            {
                reasons.Add(OmniObservationReason.OccludedByFloatingWindow);
            }

            return CreateFromReasons(
                observer,
                reasons,
                overlapping.Count > 0
                    ? "region=" + FormatRect(measuredRegion) + ", occluders=" +
                      string.Join(";", overlapping)
                    : string.Empty);
        }

        /// <summary>既知の正解を持つ対照が期待どおりだったかを前提として判定します。</summary>
        public static OmniObservationReport EvaluateControl(
            string observer, bool controlMatchedExpectation, string controlDetail)
        {
            return controlMatchedExpectation
                ? OmniObservationReport.Create(
                    observer, OmniObservationOutcome.Passed, null, controlDetail)
                : OmniObservationReport.Create(
                    observer,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.ControlMismatch },
                    controlDetail);
        }

        /// <summary>
        /// 実入力が Unity に届いたかを判定します。再読み込みで中断した観測は
        /// <see cref="OmniObservationReason.AssemblyReloadInterrupted"/>、セッションが他の理由で失われた場合は
        /// 無効化の証拠が無いので理由なしの <see cref="OmniObservationOutcome.Failed"/> です。セッションが有効なら、
        /// テスト実行の進行（<see cref="OmniObservationReason.TestRunActive"/>）、他の自動化の要求の受理
        /// （<see cref="OmniObservationReason.ConcurrentAutomationRequest"/>）、期待した入力の 0 件
        /// （<see cref="OmniObservationReason.InputNotDelivered"/>）のどれかがあれば Unavailable で、
        /// 合成イベントが混ざり得る観測を届いた証拠にしません。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">件数が負の場合。</exception>
        public static OmniObservationReport EvaluateInputDelivery(
            string observer, in OmniInputDeliveryEvidence evidence)
        {
            if (evidence.deliveredEventCount < 0 || evidence.droppedEventCount < 0 ||
                evidence.otherAutomationRequestsDuringSession < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(evidence));
            }

            string detail = string.Format(
                CultureInfo.InvariantCulture,
                "delivered={0}, dropped={1}, sessionMatched={2}, testRun={3}, otherRequests={4}",
                evidence.deliveredEventCount,
                evidence.droppedEventCount,
                evidence.sessionMatched,
                evidence.testRunDuringSession,
                evidence.otherAutomationRequestsDuringSession);
            if (evidence.assemblyReloaded)
            {
                return OmniObservationReport.Create(
                    observer,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.AssemblyReloadInterrupted },
                    detail);
            }
            if (!evidence.sessionMatched)
            {
                return OmniObservationReport.Create(
                    observer, OmniObservationOutcome.Failed, null, detail + ", session=lost");
            }

            var reasons = new List<OmniObservationReason>();
            if (evidence.testRunDuringSession)
            {
                reasons.Add(OmniObservationReason.TestRunActive);
            }
            if (evidence.otherAutomationRequestsDuringSession > 0)
            {
                reasons.Add(OmniObservationReason.ConcurrentAutomationRequest);
            }
            if (evidence.deliveredEventCount == 0)
            {
                reasons.Add(OmniObservationReason.InputNotDelivered);
            }

            return reasons.Count == 0
                ? OmniObservationReport.Create(observer, OmniObservationOutcome.Passed, null, detail)
                : OmniObservationReport.Create(
                    observer, OmniObservationOutcome.Unavailable, reasons, detail);
        }

        /// <summary>
        /// 複数の前提の報告（Passed か Unavailable）を、理由の和集合で 1 つにまとめます。null は読み飛ばします。
        /// 環境は最初の報告のものを残します。判定は理由の一覧ではなく各報告の結果で行い、結果と理由が
        /// 食い違う報告（理由を持つ Passed、既知の理由を持たない Unavailable）は前提の報告として扱わず拒否します。
        /// </summary>
        /// <exception cref="ArgumentException">
        /// Failed の報告、または結果と理由が食い違う報告を渡した場合。前提の報告は Failed になりません。
        /// </exception>
        public static OmniObservationReport Merge(
            string observer, params OmniObservationReport[] preconditions)
        {
            var reasons = new List<OmniObservationReason>();
            var detail = new StringBuilder();
            bool hasEnvironment = false;
            OmniObservationEnvironment environment = default;
            if (preconditions != null)
            {
                foreach (OmniObservationReport report in preconditions)
                {
                    if (report == null)
                    {
                        continue;
                    }
                    if (!TryReadPreconditionReasons(report, out OmniObservationReason[] reportReasons))
                    {
                        throw new ArgumentException(
                            "Precondition reports are Passed without reasons or Unavailable with known reasons: " +
                            "outcome=" + report.outcome + ", reasons=" +
                            string.Join(",", report.reasons ?? Array.Empty<string>()),
                            nameof(preconditions));
                    }
                    if (!hasEnvironment)
                    {
                        environment = report.environment;
                        hasEnvironment = true;
                    }

                    reasons.AddRange(reportReasons);
                    if (report.Outcome == OmniObservationOutcome.Unavailable)
                    {
                        AppendDetail(detail, report.detail);
                    }
                }
            }

            OmniObservationReport merged = CreateFromReasons(observer, reasons, detail.ToString());
            merged.environment = environment;
            return merged;
        }

        /// <summary>
        /// 前提の報告と計測の合否を合成します。前提が崩れていれば計測の合否によらず Unavailable、
        /// 前提が満たされていれば計測の合否がそのまま Passed / Failed になります。判定は前提の報告の結果で行い、
        /// 前提の報告として読めないもの（Failed、理由を持つ Passed、既知の理由を持たない Unavailable）は成功側へ
        /// 倒さず Failed にします。
        /// </summary>
        public static OmniObservationReport Combine(
            OmniObservationReport preconditions, bool measurementPassed, string measurementDetail)
        {
            if (preconditions == null)
            {
                throw new ArgumentNullException(nameof(preconditions));
            }

            string measurement = measurementPassed ? "measurement=Passed" : "measurement=Failed";
            OmniObservationReport combined;
            if (!TryReadPreconditionReasons(preconditions, out OmniObservationReason[] reasons))
            {
                var detail = new StringBuilder();
                AppendDetail(
                    detail,
                    "precondition report is not usable: outcome=" + preconditions.outcome + ", reasons=" +
                    string.Join(",", preconditions.reasons ?? Array.Empty<string>()));
                AppendDetail(detail, preconditions.detail);
                AppendDetail(detail, measurement);
                combined = OmniObservationReport.Create(
                    preconditions.observer,
                    OmniObservationOutcome.Failed,
                    reasons,
                    detail.ToString());
            }
            else if (preconditions.Outcome == OmniObservationOutcome.Unavailable)
            {
                var detail = new StringBuilder();
                AppendDetail(detail, preconditions.detail);
                AppendDetail(detail, measurement);
                combined = OmniObservationReport.Create(
                    preconditions.observer,
                    OmniObservationOutcome.Unavailable,
                    reasons,
                    detail.ToString());
            }
            else
            {
                combined = OmniObservationReport.Create(
                    preconditions.observer,
                    measurementPassed ? OmniObservationOutcome.Passed : OmniObservationOutcome.Failed,
                    null,
                    string.IsNullOrEmpty(measurementDetail) ? measurement : measurementDetail);
            }

            combined.environment = preconditions.environment;
            return combined;
        }

        /// <summary>
        /// 観測者の終了で、前提の報告・計測の合否・後始末の失敗を 1 つの結果にします。前提を評価できなかった場合
        /// （<paramref name="preconditions"/> が null）と、後始末（Editor の状態の復元）に失敗した場合は、観測の外に
        /// ある基盤の失敗なので、前提が崩れていても Unavailable に隠さず Failed にします（崩れた前提の理由は併記します）。
        /// どちらも無ければ <see cref="Combine"/> と同じです。
        /// </summary>
        /// <param name="observer">観測した入口の名前です。</param>
        /// <param name="preconditions">終了時の前提の報告です。評価が例外になった場合は null です。</param>
        /// <param name="preconditionFailure">前提の評価の例外の記述です。無ければ null です。</param>
        /// <param name="measurementPassed">計測の合否です。</param>
        /// <param name="restoreFailure">後始末の失敗の記述です。無ければ null です。</param>
        internal static OmniObservationReport Conclude(
            string observer,
            OmniObservationReport preconditions,
            string preconditionFailure,
            bool measurementPassed,
            string restoreFailure)
        {
            OmniObservationReport combined;
            if (preconditions == null)
            {
                combined = OmniObservationReport.Create(
                    observer,
                    OmniObservationOutcome.Failed,
                    null,
                    "observation preconditions could not be evaluated: " +
                    FirstLine(preconditionFailure ?? "<no report>"));
            }
            else
            {
                combined = Combine(preconditions, measurementPassed, null);
            }

            if (string.IsNullOrEmpty(restoreFailure))
            {
                return combined;
            }

            var detail = new StringBuilder();
            AppendDetail(detail, combined.detail);
            AppendDetail(detail, "restore failed: " + FirstLine(restoreFailure));
            OmniObservationReport failed = OmniObservationReport.Create(
                observer,
                OmniObservationOutcome.Failed,
                combined.GetReasons(),
                detail.ToString());
            failed.environment = combined.environment;
            return failed;
        }

        // 前提の報告として読める（Passed で理由が無い、または Unavailable で既知の理由がある）ときだけ true です。
        // 既知の理由は false のときも返します（Failed の併記に使います）。
        private static bool TryReadPreconditionReasons(
            OmniObservationReport report, out OmniObservationReason[] reasons)
        {
            reasons = report.GetReasons();
            switch (report.Outcome)
            {
                case OmniObservationOutcome.Passed:
                    return report.reasons == null || report.reasons.Length == 0;
                case OmniObservationOutcome.Unavailable:
                    return reasons.Length > 0;
                default:
                    return false;
            }
        }

        private static string FirstLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            int lineBreak = value.IndexOfAny(new[] { '\r', '\n' });
            return lineBreak >= 0 ? value.Substring(0, lineBreak) : value;
        }

        /// <summary>
        /// 独立した複数の観測を集計します。Failed が 1 件でもあれば Failed、無ければ Unavailable が 1 件でも
        /// あれば Unavailable、全件 Passed のときだけ Passed です。0 件の集計は Unavailable です。
        /// </summary>
        public static OmniObservationOutcome Aggregate(IEnumerable<OmniObservationOutcome> outcomes)
        {
            if (outcomes == null)
            {
                return OmniObservationOutcome.Unavailable;
            }

            int count = 0;
            bool unavailable = false;
            foreach (OmniObservationOutcome outcome in outcomes)
            {
                count++;
                if (outcome == OmniObservationOutcome.Failed)
                {
                    return OmniObservationOutcome.Failed;
                }
                if (outcome != OmniObservationOutcome.Passed)
                {
                    unavailable = true;
                }
            }

            return count == 0 || unavailable
                ? OmniObservationOutcome.Unavailable
                : OmniObservationOutcome.Passed;
        }

        private static OmniObservationReport CreateFromReasons(
            string observer, List<OmniObservationReason> reasons, string detail)
        {
            return OmniObservationReport.Create(
                observer,
                reasons.Count > 0 ? OmniObservationOutcome.Unavailable : OmniObservationOutcome.Passed,
                reasons,
                detail);
        }

        private static bool Overlaps(RectInt left, RectInt right)
        {
            return right.width > 0 && right.height > 0 &&
                   right.x < left.x + left.width && right.x + right.width > left.x &&
                   right.y < left.y + left.height && right.y + right.height > left.y;
        }

        private static string FormatRect(RectInt rect)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "({0},{1},{2}x{3})",
                rect.x,
                rect.y,
                rect.width,
                rect.height);
        }

        private static List<string> Except(string[] source, string[] removed)
        {
            var result = new List<string>();
            var removedSet = new HashSet<string>(removed ?? Array.Empty<string>(), StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string value in source ?? Array.Empty<string>())
            {
                string key = value ?? string.Empty;
                if (!removedSet.Contains(key) && seen.Add(key))
                {
                    result.Add(key);
                }
            }

            return result;
        }

        private static void AppendDetail(StringBuilder builder, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }
            if (builder.Length > 0)
            {
                builder.Append("; ");
            }
            builder.Append(value);
        }
    }
}
