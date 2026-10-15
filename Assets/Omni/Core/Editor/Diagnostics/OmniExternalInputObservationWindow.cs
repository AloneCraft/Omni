using System.Collections.Generic;
using System.Text;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 外部入力・外部撮影を使う観測の、前面に関する観測窓です。<see cref="Begin"/> から
    /// <see cref="Evaluate(string)"/> までに完了した外部入力の全要求を、ブリッジの完了の記録
    /// （<see cref="OmniExternalInputBridge.CompletionRecorded"/>）から数えるので、観測者ごとの callback に
    /// 記録の呼び出しを書く必要はありません。窓は最初の要求が Unity を前面にして成功した時点で始まり
    /// （外部ランナーは要求の時点で初めて Unity を前面にするため、観測の開始時点の前面は問いません）、
    /// 終了時に窓の間の前面の喪失を判定します。要求の間に前面を失った完了と、Unity を前面にできなかった
    /// 完了（一度も前面にならなかった実行を含みます）も理由にします。
    /// </summary>
    internal sealed class OmniExternalInputObservationWindow
    {
        private readonly StringBuilder m_RequestDetail = new StringBuilder();
        private readonly OmniObservationSampler m_Sampler;
        private bool m_Subscribed;
        private bool m_Started;
        private OmniObservationWindowSample m_Begin;
        private bool m_RequestLostForeground;
        private bool m_ForegroundRefused;
        private int m_SucceededCompletionCount;

        /// <summary>ブリッジを購読せず、<see cref="Record"/> で記録を渡す窓を作ります。</summary>
        /// <param name="sampler">前面の値を読む口です。null なら実 Editor を読みます。</param>
        internal OmniExternalInputObservationWindow(OmniObservationSampler sampler = null)
        {
            m_Sampler = sampler ?? OmniObservationSampler.Live;
        }

        /// <summary>窓が始まっていれば true です。</summary>
        internal bool Started => m_Started;

        /// <summary>
        /// 窓の間に成功した外部要求の数です。外部撮影を使う観測者は、0 なら画像を 1 枚も撮っていないと分かります。
        /// </summary>
        internal int SucceededCompletionCount => m_SucceededCompletionCount;

        /// <summary>
        /// ブリッジの完了の記録を購読する窓を作ります。<see cref="Evaluate(string)"/> または <see cref="Close"/> で
        /// 購読を解きます。
        /// </summary>
        /// <param name="sampler">前面の値を読む口です。null なら実 Editor を読みます。</param>
        internal static OmniExternalInputObservationWindow Begin(OmniObservationSampler sampler = null)
        {
            var window = new OmniExternalInputObservationWindow(sampler);
            OmniExternalInputBridge.CompletionRecorded += window.OnCompletionRecorded;
            window.m_Subscribed = true;
            return window;
        }

        /// <summary>
        /// 完了の記録を 1 件取り込みます。<paramref name="now"/> は記録の時点の前面の値で、窓の開始点に使います。
        /// </summary>
        internal void Record(
            in OmniExternalInputCompletionRecord record, in OmniObservationWindowSample now)
        {
            if (record.Succeeded)
            {
                m_SucceededCompletionCount++;
            }
            if (record.LostForeground)
            {
                m_RequestLostForeground = true;
            }
            if (record.ForegroundRefused)
            {
                m_ForegroundRefused = true;
            }
            if ((record.LostForeground || record.ForegroundRefused) &&
                !string.IsNullOrEmpty(record.Detail))
            {
                if (m_RequestDetail.Length > 0)
                {
                    m_RequestDetail.Append("; ");
                }
                m_RequestDetail.Append(record.Detail);
            }
            if (!m_Started && record.OwnedForeground)
            {
                m_Started = true;
                m_Begin = now;
            }
        }

        /// <summary>窓の終了として現在の値を読み、購読を解いて、前面に関する前提を判定します。</summary>
        internal OmniObservationReport Evaluate(string observer)
        {
            Close();
            return Evaluate(observer, m_Sampler.SampleWindow(null, 0));
        }

        /// <summary><paramref name="end"/> を窓の終了の値として、前面に関する前提を判定します。</summary>
        internal OmniObservationReport Evaluate(string observer, in OmniObservationWindowSample end)
        {
            OmniObservationReport window = m_Started
                ? OmniObservationPreconditions.EvaluateWindow(
                    observer,
                    m_Begin,
                    end,
                    new OmniObservationWindowRequirements { requireForegroundThroughout = true })
                : null;
            var reasons = new List<OmniObservationReason>();
            if (m_RequestLostForeground)
            {
                reasons.Add(OmniObservationReason.ForegroundLostDuringObservation);
            }
            if (m_ForegroundRefused)
            {
                reasons.Add(OmniObservationReason.EditorNotForeground);
            }
            OmniObservationReport request = reasons.Count > 0
                ? OmniObservationReport.Create(
                    observer,
                    OmniObservationOutcome.Unavailable,
                    reasons,
                    m_RequestDetail.ToString())
                : null;
            return OmniObservationPreconditions.Merge(observer, window, request);
        }

        /// <summary>ブリッジの購読を解きます。何度呼んでもかまいません。</summary>
        internal void Close()
        {
            if (!m_Subscribed)
            {
                return;
            }

            OmniExternalInputBridge.CompletionRecorded -= OnCompletionRecorded;
            m_Subscribed = false;
        }

        private void OnCompletionRecorded(OmniExternalInputCompletionRecord record)
        {
            Record(record, m_Sampler.SampleWindow(null, 0));
        }
    }
}
