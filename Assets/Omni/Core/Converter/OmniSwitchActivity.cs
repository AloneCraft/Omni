using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Omni.Converter
{
    /// <summary>
    /// 描画切替の最中に、進捗バーと段階ごとの所要時間を出します。
    /// 切替は1回の同期処理で数分かかることがあり、その間ウィンドウは再描画されないため、
    /// 固まっていないことを進捗バーで示します。途中までの適用は安全でないため、キャンセルは用意しません。
    /// 入れ子の呼び出しは最も外側の <see cref="Begin"/> / <see cref="End"/> だけが表示とログを担当します。
    /// </summary>
    public static class OmniSwitchActivity
    {
        private const long ProgressIntervalMilliseconds = 100;

        /// <summary>
        /// 切替がこれより長くかかったら、通常のログではなく警告にします。実測の目安は、プロジェクト全体の切替で
        /// 対数が約30〜45秒、標準が約15〜20秒です。メモリ不足や台帳の整理など、異常の兆候を見逃さないための監視です。
        /// </summary>
        internal const long SlowSwitchMilliseconds = 180000;

        private static int s_Depth;
        private static int s_Session;
        private static string s_Title;
        private static readonly Stopwatch s_Total = new Stopwatch();
        private static readonly Stopwatch s_Progress = new Stopwatch();
        private static readonly Dictionary<string, long> s_Milliseconds = new Dictionary<string, long>();
        private static readonly Dictionary<string, int> s_Counts = new Dictionary<string, int>();
        private static readonly List<string> s_Order = new List<string>();

        /// <summary>切替の開始です。最も外側の呼び出しだけが計測を開始します。</summary>
        public static void Begin(string title)
        {
            s_Depth++;
            if (s_Depth != 1)
            {
                return;
            }

            s_Title = title;
            s_Session++;
            s_Total.Restart();
            s_Progress.Restart();
            s_Milliseconds.Clear();
            s_Counts.Clear();
            s_Order.Clear();
        }

        /// <summary>切替の終了です。最も外側で、進捗バーを消して段階ごとの所要時間を1行でログに出します。</summary>
        public static void End()
        {
            if (s_Depth <= 0)
            {
                return;
            }

            s_Depth--;
            if (s_Depth != 0)
            {
                return;
            }

            s_Total.Stop();
            if (ShowsProgress)
            {
                EditorUtility.ClearProgressBar();
            }

            string line = FormatTimings(s_Title, s_Total.ElapsedMilliseconds, s_Order, s_Milliseconds, s_Counts);
            if (IsSlow(s_Total.ElapsedMilliseconds))
            {
                Debug.LogWarning(line);
            }
            else
            {
                Debug.Log(line);
            }
        }

        /// <summary>
        /// 進捗を表示します。<paramref name="total"/> が 0 以下のときは、段階名だけを出します。
        /// 表示は一定間隔に間引くので、繰り返しの中で毎回呼んで構いません。
        /// </summary>
        public static void Report(string stage, int done, int total)
        {
            if (s_Depth <= 0 || !ShowsProgress)
            {
                return;
            }

            bool last = total > 0 && done >= total;
            if (!last && s_Progress.ElapsedMilliseconds < ProgressIntervalMilliseconds)
            {
                return;
            }

            s_Progress.Restart();
            float fraction = total > 0 ? Math.Min(1f, (float)done / total) : 0f;
            EditorUtility.DisplayProgressBar(
                s_Title ?? "Omni",
                FormatStage(stage, done, total),
                fraction);
        }

        /// <summary>段階の所要時間を計ります。<c>using</c> で囲みます。計測中でなければ何もしません。</summary>
        public static IDisposable Measure(string stage)
        {
            return s_Depth > 0 ? new Scope(stage) : null;
        }

        /// <summary>切替の所要時間が、警告にする長さかどうかです（純関数）。</summary>
        internal static bool IsSlow(long totalMilliseconds)
        {
            return totalMilliseconds > SlowSwitchMilliseconds;
        }

        /// <summary>進捗の文言です。件数が分かるときは「段階 (n / 総数)」にします。</summary>
        internal static string FormatStage(string stage, int done, int total)
        {
            return total > 0 ? stage + " (" + done + " / " + total + ")" : stage;
        }

        /// <summary>
        /// 所要時間のログ1行です。段階は記録された順に並べ、同じ段階は合計と回数を出します。
        /// </summary>
        internal static string FormatTimings(
            string title,
            long totalMilliseconds,
            IReadOnlyList<string> order,
            IReadOnlyDictionary<string, long> milliseconds,
            IReadOnlyDictionary<string, int> counts)
        {
            var builder = new StringBuilder();
            builder.Append("[RadialSwitch][timing] ").Append(title ?? "switch")
                .Append(" total=").Append(totalMilliseconds).Append("ms");
            for (int index = 0; index < order.Count; index++)
            {
                string stage = order[index];
                builder.Append(" | ").Append(stage).Append('=').Append(milliseconds[stage]).Append("ms");
                if (counts.TryGetValue(stage, out int count) && count > 1)
                {
                    builder.Append(" x").Append(count);
                }
            }

            return builder.ToString();
        }

        /// <summary>切替（最も外側の Begin から End まで）の中かどうかです。</summary>
        public static bool IsActive => s_Depth > 0;

        /// <summary>切替1回ごとに増える番号です。索引などを、同じ切替の中だけで使い回すために使います。</summary>
        public static int Session => s_Session;

        private static bool ShowsProgress => !Application.isBatchMode;

        private static void AddMeasurement(string stage, long milliseconds)
        {
            if (!s_Milliseconds.ContainsKey(stage))
            {
                s_Order.Add(stage);
                s_Milliseconds[stage] = 0;
                s_Counts[stage] = 0;
            }

            s_Milliseconds[stage] += milliseconds;
            s_Counts[stage]++;
        }

        private sealed class Scope : IDisposable
        {
            private readonly string m_Stage;
            private readonly Stopwatch m_Stopwatch = Stopwatch.StartNew();

            internal Scope(string stage)
            {
                m_Stage = stage;
            }

            public void Dispose()
            {
                m_Stopwatch.Stop();
                if (s_Depth > 0)
                {
                    AddMeasurement(m_Stage, m_Stopwatch.ElapsedMilliseconds);
                }
            }
        }
    }
}
