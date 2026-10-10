using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>見張りの純粋な規則です（Unity を使わない）。</summary>
    internal static class OmniAiWatcherRules
    {
        /// <summary>結果 JSON の更新時刻を見る間隔（秒）。依頼中だけ見ます。</summary>
        internal const double PollIntervalSeconds = 1.0;

        /// <summary>最後の変更からこの秒数、続けて静かだったら判定を始めます。</summary>
        internal const double QuietSeconds = 3.0;

        /// <summary>見張らない変更か。生成物（Assets/Radial）、.meta、Assets と Packages の外。</summary>
        internal static bool ShouldIgnore(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            string normalized = OmniAiPathRules.Normalize(path);
            if (normalized.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) return true;
            if (normalized.StartsWith("Assets/Radial/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "Assets/Radial", StringComparison.OrdinalIgnoreCase)) return true;
            return !normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                   !normalized.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 変更されたパスが、この依頼の見張る対象か。依頼のときに挙げたファイルと、対象と同じフォルダの新しい
        /// .shader／.hlsl／.shadergraph（AI が作るかもしれないファイル）です。
        /// </summary>
        internal static bool Matches(OmniAiRequest request, string changedPath)
        {
            if (request == null || ShouldIgnore(changedPath)) return false;
            string normalized = OmniAiPathRules.Normalize(changedPath);
            if (OmniAiPathRules.AreSame(request.source, normalized)) return true;
            if (request.watchedPaths != null)
            {
                foreach (string watched in request.watchedPaths)
                {
                    if (OmniAiPathRules.AreSame(watched, normalized)) return true;
                }
            }

            return OmniAiPathRules.IsNewFileNextToSource(normalized, request.source);
        }
    }

    /// <summary>
    /// 変更の連続通知を、静かになった後の 1 回の判定へまとめる、時間で数える待機です
    /// （<c>OmniManagerSceneRefreshState</c> が Editor の更新回数で数えるのに対し、こちらは秒で数える。判定は保存の途中を読まないようにしたいので 3 秒）。
    /// Unity を使わない状態機械で、時刻は呼び出し側が渡します。
    /// </summary>
    internal sealed class OmniAiDebounce
    {
        private readonly Dictionary<string, double> m_LastChange = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        internal int PendingCount => m_LastChange.Count;

        internal bool IsPending(string key) => key != null && m_LastChange.ContainsKey(key);

        /// <summary>変更があった。待ち時間を数え直す。</summary>
        internal void Touch(string key, double now)
        {
            if (string.IsNullOrEmpty(key)) return;
            m_LastChange[key] = now;
        }

        internal void Cancel(string key)
        {
            if (key != null) m_LastChange.Remove(key);
        }

        internal void Clear() => m_LastChange.Clear();

        /// <summary>
        /// 最後の変更から <paramref name="quietSeconds"/> 以上たったものを取り出します。<paramref name="canRun"/> が偽のとき
        /// （コンパイル中・更新中・Play 中）は何も取り出さず、待機を保ちます。
        /// </summary>
        internal void TakeReady(double now, double quietSeconds, bool canRun, List<string> into)
        {
            if (!canRun || m_LastChange.Count == 0) return;
            List<string> ready = null;
            foreach (KeyValuePair<string, double> pair in m_LastChange)
            {
                if (now - pair.Value < quietSeconds) continue;
                (ready ??= new List<string>()).Add(pair.Key);
            }

            if (ready == null) return;
            foreach (string key in ready)
            {
                m_LastChange.Remove(key);
                into.Add(key);
            }
        }
    }

    /// <summary>
    /// 結果 JSON（result.json）の更新を、書きかけを読まないよう「更新時刻が 1 回の見張りの間、変わらなかった」ときに取り込みます。
    /// Unity を使わない状態機械です。
    /// </summary>
    internal sealed class OmniAiResultPoller
    {
        private DateTime? m_LastSeen;
        private bool m_Pending;

        /// <summary>今の更新時刻を渡す。取り込みを試すべきなら真。</summary>
        internal bool Observe(DateTime? lastWriteUtc)
        {
            if (!lastWriteUtc.HasValue)
            {
                m_LastSeen = null;
                m_Pending = false;
                return false;
            }

            if (!m_LastSeen.HasValue || m_LastSeen.Value != lastWriteUtc.Value)
            {
                m_LastSeen = lastWriteUtc;
                m_Pending = true;
                return false;
            }

            if (!m_Pending) return false;
            m_Pending = false;
            return true;
        }
    }

    /// <summary>
    /// 見張りの本体（Unity の窓口は <see cref="IOmniAiConversionEnvironment"/> 越し）です。
    /// <list type="bullet">
    /// <item>AssetPostprocessor が積んだ変更と、依頼中だけ約 1 秒ごとに見る更新時刻から、依頼の対象の変更を検出します。</item>
    /// <item>Unity が背面のときは、更新時刻が変わった見張り対象のファイルを <c>ImportAsset</c> で 1 つずつ取り込みます。</item>
    /// <item>最後の変更から 3 秒静かになったら、その Shader の完全な判定を順番待ちへ積みます。コンパイル中・更新中・Play 中は待機を保ちます。</item>
    /// </list>
    /// </summary>
    internal sealed class OmniAiWatcherCore
    {
        private readonly OmniAiConversionCoordinator m_Coordinator;
        private readonly IOmniAiConversionEnvironment m_Env;
        private readonly OmniAiDebounce m_Debounce = new OmniAiDebounce();
        private readonly Dictionary<string, DateTime?> m_KnownTimes = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, OmniAiResultPoller> m_ResultPollers = new Dictionary<string, OmniAiResultPoller>(StringComparer.OrdinalIgnoreCase);
        private readonly List<OmniAiShaderView> m_Scratch = new List<OmniAiShaderView>();
        private readonly List<string> m_Ready = new List<string>();
        private double m_LastPoll = double.NegativeInfinity;

        internal OmniAiWatcherCore(OmniAiConversionCoordinator coordinator, IOmniAiConversionEnvironment environment)
        {
            m_Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            m_Env = environment ?? throw new ArgumentNullException(nameof(environment));
        }

        internal int PendingDebounceCount => m_Debounce.PendingCount;

        /// <summary>AssetPostprocessor から。変更を積むだけで、判定や入出力はしません。</summary>
        internal void OnAssetsChanged(IEnumerable<string> paths)
        {
            if (paths == null) return;
            double now = m_Env.Now;
            bool listed = false;
            foreach (string path in paths)
            {
                if (OmniAiWatcherRules.ShouldIgnore(path)) continue;
                if (!listed)
                {
                    m_Scratch.Clear();
                    m_Coordinator.CollectWatchedViews(m_Scratch);
                    listed = true;
                    if (m_Scratch.Count == 0) return;
                }

                foreach (OmniAiShaderView view in m_Scratch)
                {
                    if (OmniAiWatcherRules.Matches(view.Request, path)) m_Debounce.Touch(view.Path, now);
                }
            }
        }

        /// <summary>Editor の更新ごとに呼びます。見張るものが無ければ、ほぼ何もしません。</summary>
        internal void Tick()
        {
            double now = m_Env.Now;
            bool pollDue = now - m_LastPoll >= OmniAiWatcherRules.PollIntervalSeconds;
            if (!pollDue && m_Debounce.PendingCount == 0) return;
            bool canRun = m_Env.CanRunHeavyWork;
            if (!canRun) return;

            m_Coordinator.EnsureRestored();
            if (pollDue)
            {
                m_LastPoll = now;
                Poll(now);
            }

            m_Ready.Clear();
            m_Debounce.TakeReady(now, OmniAiWatcherRules.QuietSeconds, canRun, m_Ready);
            foreach (string path in m_Ready)
            {
                if (!m_Coordinator.ShouldRejudge(path)) continue;
                m_Coordinator.RequestJudge(path, full: true, showProgress: true, isCancelled: MakeCancelCheck(path));
            }
        }

        private void Poll(double now)
        {
            m_Scratch.Clear();
            m_Coordinator.CollectWatchedViews(m_Scratch);
            if (m_Scratch.Count == 0) return;

            bool background = !m_Env.IsApplicationActive;
            foreach (OmniAiShaderView view in m_Scratch)
            {
                PollResult(view);
                foreach (string file in WatchedFilesOf(view))
                {
                    DateTime? time = m_Env.LastWriteUtc(file);
                    bool known = m_KnownTimes.TryGetValue(file, out DateTime? previous);
                    m_KnownTimes[file] = time;
                    if (!known || previous == time) continue;

                    // 前面の Unity は自動で取り込む。背面では取り込まれないので、変わったファイルを 1 つずつ取り込む。
                    if (background && time.HasValue) m_Env.ImportAsset(file);
                    m_Debounce.Touch(view.Path, now);
                }
            }
        }

        private void PollResult(OmniAiShaderView view)
        {
            if (view.Request == null || view.Result != null || string.IsNullOrEmpty(view.Guid)) return;
            if (!m_ResultPollers.TryGetValue(view.Guid, out OmniAiResultPoller poller))
            {
                poller = new OmniAiResultPoller();
                m_ResultPollers[view.Guid] = poller;
            }

            if (poller.Observe(m_Coordinator.Store.ResultLastWriteUtc(view.Guid)))
                m_Coordinator.IngestResult(view.Path, null);
        }

        private static IEnumerable<string> WatchedFilesOf(OmniAiShaderView view)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (seen.Add(view.Path)) yield return view.Path;
            if (view.Request == null || view.Request.watchedPaths == null) yield break;
            foreach (string path in view.Request.watchedPaths)
            {
                string normalized = OmniAiPathRules.Normalize(path);
                if (!string.IsNullOrEmpty(normalized) && seen.Add(normalized)) yield return normalized;
            }
        }

        // 判定の途中で、見張る対象がさらに変わったら中断する（結果は合否不明になり、失敗として保存されない。続きは次の静かな時間に判定し直す）。
        private Func<bool> MakeCancelCheck(string path)
        {
            OmniAiShaderView view = m_Coordinator.TryGetView(path);
            if (view == null) return null;
            var snapshot = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in WatchedFilesOf(view)) snapshot[file] = m_Env.LastWriteUtc(file);
            return () =>
            {
                foreach (KeyValuePair<string, DateTime?> pair in snapshot)
                {
                    if (m_Env.LastWriteUtc(pair.Key) != pair.Value)
                    {
                        m_Debounce.Touch(path, m_Env.Now);
                        return true;
                    }
                }

                return false;
            };
        }
    }

    /// <summary>
    /// 見張りの Unity への取り付けです。<see cref="AssetPostprocessor"/> で変更を積み、<c>EditorApplication.update</c> で本体を回します
    /// （背面の Editor では <c>delayCall</c> が呼ばれないので使いません）。
    /// </summary>
    internal sealed class OmniAiConversionWatcher : AssetPostprocessor
    {
        private static OmniAiWatcherCore s_Core;
        private static bool s_ReportedFault;

        internal static OmniAiWatcherCore Core =>
            s_Core ??= new OmniAiWatcherCore(OmniAiConversionCoordinator.Shared, OmniAiConversionCoordinator.Shared.Environment);

        [InitializeOnLoadMethod]
        private static void Install()
        {
            EditorApplication.update -= OnUpdate;
            EditorApplication.update += OnUpdate;
        }

        private static void OnUpdate()
        {
            try
            {
                Core.Tick();
            }
            catch (Exception exception)
            {
                // 見張りの失敗で Editor の更新を壊さない。1 回だけ知らせる。
                if (s_ReportedFault) return;
                s_ReportedFault = true;
                Debug.LogWarning(OmniL10n.Tr("[OmniAiConversion] The watcher failed: {0}", exception.Message));
            }
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            try
            {
                Core.OnAssetsChanged(importedAssets);
                Core.OnAssetsChanged(deletedAssets);
                Core.OnAssetsChanged(movedAssets);
            }
            catch (Exception exception)
            {
                if (s_ReportedFault) return;
                s_ReportedFault = true;
                Debug.LogWarning(OmniL10n.Tr("[OmniAiConversion] The watcher failed: {0}", exception.Message));
            }
        }
    }
}
