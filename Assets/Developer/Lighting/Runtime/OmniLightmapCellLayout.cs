using System;

namespace Omni.Development.Lighting
{
    /// <summary>
    /// Cellごとの Lightmap を1本の配列へ連結するときの index 配置と、
    /// ちらつきを抑える Cell 選択を扱う純粋ロジックです。
    /// </summary>
    internal static class OmniLightmapCellLayout
    {
        /// <summary>各Cellの先頭 index と総数を返します。負数は失敗です。</summary>
        internal static bool TryBuildOffsets(
            int[] cellLightmapCounts,
            out int[] offsets,
            out int total,
            out string reason)
        {
            offsets = Array.Empty<int>();
            total = 0;
            reason = string.Empty;
            if (cellLightmapCounts == null || cellLightmapCounts.Length == 0)
            {
                reason = "At least one cell is required.";
                return false;
            }

            offsets = new int[cellLightmapCounts.Length];
            long sum = 0;
            for (int i = 0; i < cellLightmapCounts.Length; i++)
            {
                if (cellLightmapCounts[i] < 0)
                {
                    reason = $"Cell {i} has a negative lightmap count.";
                    offsets = Array.Empty<int>();
                    return false;
                }

                if (sum > int.MaxValue)
                {
                    reason = "Total lightmap count overflows.";
                    offsets = Array.Empty<int>();
                    return false;
                }

                offsets[i] = (int)sum;
                sum += cellLightmapCounts[i];
            }

            if (sum > int.MaxValue)
            {
                reason = "Total lightmap count overflows.";
                offsets = Array.Empty<int>();
                return false;
            }

            total = (int)sum;
            return true;
        }

        /// <summary>Cell内の局所 index を連結配列の index へ変換します。範囲外は -1（未使用）。</summary>
        internal static int ToGlobalIndex(int[] offsets, int[] counts, int cell, int localIndex)
        {
            if (offsets == null || counts == null || cell < 0 || cell >= offsets.Length ||
                localIndex < 0 || localIndex >= counts[cell])
            {
                return -1;
            }

            return offsets[cell] + localIndex;
        }

        /// <summary>
        /// 最近Cellを選びます。現在Cellは、他Cellがhysteresisより近づくまで維持します。
        /// distances は非有限なら無効Cellとして扱います。全て無効なら -1。
        /// </summary>
        internal static int Choose(double[] distances, int current, double hysteresis)
        {
            if (distances == null)
                return -1;

            int best = -1;
            for (int i = 0; i < distances.Length; i++)
            {
                if (!double.IsFinite(distances[i]))
                    continue;
                if (best < 0 || distances[i] < distances[best])
                    best = i;
            }

            if (best < 0)
                return -1;

            bool currentValid = current >= 0 && current < distances.Length &&
                double.IsFinite(distances[current]);
            if (currentValid && hysteresis > 0 &&
                distances[current] <= distances[best] + hysteresis)
            {
                return current;
            }

            return best;
        }
    }
}
