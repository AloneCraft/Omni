using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Development.Lighting
{
    /// <summary>
    /// 巨大Logical位置から、照明Cellの選択・有限ローカル座標・対数半径を求めます。
    /// 絶対座標はfloatへ変換せず、Logical差分を取ってから有限値へ変換します。
    /// </summary>
    internal static class OmniLogLightingContract
    {
        internal readonly struct Result
        {
            public Result(int cellIndex, Vector3 localPosition, float logRadius)
            {
                CellIndex = cellIndex;
                LocalPosition = localPosition;
                LogRadius = logRadius;
            }

            public int CellIndex { get; }
            public Vector3 LocalPosition { get; }
            /// <summary>log2(1 + d * M)。dは選択Cell原点からのLogical距離です。</summary>
            public float LogRadius { get; }
        }

        /// <summary>
        /// 最近Cellを選びます。cellRadius内にCellが無い、または値が非有限なら失敗します
        /// （もっともらしい照明を作らない）。距離が同じ場合は先のindexを選びます。
        /// </summary>
        internal static bool TryEvaluate(
            in Omni.Logical.Position3 position,
            IReadOnlyList<Omni.Logical.Position3> cellOrigins,
            float cellRadius,
            float viewScale,
            out Result result,
            out string reason)
        {
            result = default;
            reason = string.Empty;
            if (cellOrigins == null || cellOrigins.Count == 0)
            {
                reason = "At least one lighting cell is required.";
                return false;
            }

            if (!float.IsFinite(cellRadius) || cellRadius <= 0f ||
                !float.IsFinite(viewScale) || viewScale <= 0f)
            {
                reason = "Cell radius and view scale must be finite and positive.";
                return false;
            }

            int best = -1;
            double bestDistance = double.PositiveInfinity;
            Omni.Logical.Vector3 bestRelative = default;
            for (int i = 0; i < cellOrigins.Count; i++)
            {
                if (!TryDistance(position, cellOrigins[i], out Omni.Logical.Vector3 relative, out double distance))
                {
                    reason = "Logical distance to a lighting cell is out of range.";
                    return false;
                }

                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                    bestRelative = relative;
                }
            }

            if (bestDistance > cellRadius)
            {
                reason = "No lighting cell contains the position.";
                return false;
            }

            if (!bestRelative.TryToFloat3(out Unity.Mathematics.float3 local))
            {
                reason = "Cell local position is not representable as float.";
                return false;
            }

            float logRadius = (float)Math.Log(1.0 + bestDistance * viewScale, 2.0);
            if (!float.IsFinite(logRadius))
            {
                reason = "Log radius is non-finite.";
                return false;
            }

            result = new Result(best, new Vector3(local.x, local.y, local.z), logRadius);
            return true;
        }

        private static bool TryDistance(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Position3 origin,
            out Omni.Logical.Vector3 relative,
            out double distance)
        {
            distance = 0;
            if (!Omni.Logical.Position3.TryDifference(position, origin, out relative) ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar length) ||
                !length.TryToDouble(out distance))
            {
                return false;
            }

            return double.IsFinite(distance);
        }
    }
}
