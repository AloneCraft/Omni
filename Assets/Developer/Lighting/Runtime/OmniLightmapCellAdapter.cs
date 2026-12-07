using System;
using System.Collections.Generic;
using Omni.Lighting;
using UnityEngine;

namespace Omni.Development.Lighting
{
    /// <summary>
    /// 巨大Logical座標に配置した複数の有限ベイクCellを束ねるAdapterです。
    /// Lightmapは通常のUnity Lightmapのままで、Logical位置からCellと有限ベイク位置を選ぶだけです。
    /// LightmapSettings.lightmaps は差し替えないため、BRGのLightmapキャッシュを失効させません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OmniLightmapCellAdapter : MonoBehaviour
    {
        [Serializable]
        public sealed class Cell
        {
            public string name;
            public OmniLightingSpace space;
            public Renderer[] renderers = Array.Empty<Renderer>();
        }

        [SerializeField] private List<Cell> cells = new List<Cell>();
        [SerializeField, Min(0f)] private float cellRadius = 5000f;
        [SerializeField, Min(0f)] private float hysteresis = 50f;

        private int currentCell = -1;

        public IReadOnlyList<Cell> Cells => cells;
        public float CellRadius => cellRadius;
        public int CurrentCell => currentCell;

        public void Configure(IEnumerable<Cell> newCells, float radius, float hysteresisDistance)
        {
            cells = new List<Cell>(newCells);
            cellRadius = radius;
            hysteresis = hysteresisDistance;
            currentCell = -1;
        }

        /// <summary>
        /// Logical位置から最近Cellを選び、そのCellの有限ベイク位置を返します。
        /// Cell無し・範囲外・非有限は失敗し、近似値を返しません。
        /// </summary>
        public bool TrySelect(
            in Omni.Logical.Position3 viewer,
            out int cellIndex,
            out Vector3 bakedPosition,
            out string reason)
        {
            cellIndex = -1;
            bakedPosition = default;
            reason = string.Empty;
            if (cells.Count == 0)
            {
                reason = "No lighting cell is registered.";
                return false;
            }

            var distances = new double[cells.Count];
            for (int i = 0; i < cells.Count; i++)
            {
                distances[i] = TryDistance(viewer, cells[i], out double d)
                    ? d
                    : double.NaN;
            }

            int chosen = OmniLightmapCellLayout.Choose(distances, currentCell, hysteresis);
            if (chosen < 0)
            {
                reason = "Logical distance to every lighting cell is out of range.";
                return false;
            }

            if (distances[chosen] > cellRadius)
            {
                reason = "No lighting cell contains the position.";
                return false;
            }

            if (!cells[chosen].space.TryToLightingPosition(viewer, out bakedPosition))
            {
                reason = "Cell baked position is not representable.";
                return false;
            }

            currentCell = chosen;
            cellIndex = chosen;
            return true;
        }

        /// <summary>全Rendererの lightmapIndex が有効な Lightmap を指しているか検証します。</summary>
        public bool TryValidateLightmaps(out string reason)
        {
            reason = string.Empty;
            LightmapData[] lightmaps = LightmapSettings.lightmaps;
            for (int c = 0; c < cells.Count; c++)
            {
                Cell cell = cells[c];
                if (cell.space == null)
                {
                    reason = $"Cell {c} has no OmniLightingSpace.";
                    return false;
                }

                foreach (Renderer renderer in cell.renderers)
                {
                    if (renderer == null)
                        continue;
                    int index = renderer.lightmapIndex;
                    if (index < 0 || index >= 0xFFFE)
                    {
                        reason = $"{renderer.name} in cell {c} has no baked lightmap.";
                        return false;
                    }

                    if (index >= lightmaps.Length || lightmaps[index].lightmapColor == null)
                    {
                        reason = $"{renderer.name} in cell {c} references missing lightmap {index}.";
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool TryDistance(
            in Omni.Logical.Position3 viewer, Cell cell, out double distance)
        {
            distance = 0;
            if (cell.space == null || cell.space.LogicalOrigin == null ||
                !cell.space.LogicalOrigin.TryGetWorldTrs(
                    out Omni.Logical.Position3 origin,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _) ||
                !Omni.Logical.Position3.TryDifference(viewer, origin, out Omni.Logical.Vector3 relative) ||
                !Omni.Logical.Vector3.TryLength(relative, out Omni.Logical.Scalar length) ||
                !length.TryToDouble(out distance))
            {
                return false;
            }

            return double.IsFinite(distance);
        }
    }
}
