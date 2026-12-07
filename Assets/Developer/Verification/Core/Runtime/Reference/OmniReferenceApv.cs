using System;
using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>APV 比較の対数列ルートで、Unity のベイク済み L1 を CPU の見本に渡します。</summary>
    [DisallowMultipleComponent]
    public sealed class OmniReferenceApv : MonoBehaviour
    {
        [SerializeField] private TextAsset m_Bricks;
        [SerializeField] private TextAsset m_Coefficients;
        [SerializeField] private TextAsset m_Validity;
        [SerializeField] private int[] m_BrickCounts;
        [SerializeField] private int m_ProbesPerChunk;
        [SerializeField] private float m_MinBrickSize;
        [SerializeField] private Vector3 m_BakeOrigin;
        private Bake m_Bake;

        /// <summary>APV 比較の生成器から、同じベイクのセル順と元データの参照を設定します。</summary>
        public void Configure(TextAsset bricks, TextAsset coefficients, TextAsset validity, int[] brickCounts,
            int probesPerChunk, float minBrickSize, Vector3 bakeOrigin)
        {
            m_Bricks = bricks;
            m_Coefficients = coefficients;
            m_Validity = validity;
            m_BrickCounts = brickCounts;
            m_ProbesPerChunk = probesPerChunk;
            m_MinBrickSize = minBrickSize;
            m_BakeOrigin = bakeOrigin;
            m_Bake = null;
        }

        internal Bake Capture()
        {
            if (m_Bricks == null || m_Coefficients == null || m_Validity == null || m_BrickCounts == null)
                throw new InvalidOperationException("CPU 見本に必要な APV ベイク資産が見つかりません。");
            return m_Bake ??= new Bake(m_Bricks.bytes, m_Coefficients.bytes, m_Validity.bytes,
                m_BrickCounts, m_ProbesPerChunk, m_MinBrickSize, m_BakeOrigin);
        }

        private void OnValidate() => m_Bake = null;

        /// <summary>焼成済みの係数と配置を、CPU の描画スレッドから読むためのスナップショットです。</summary>
        internal sealed class Bake
        {
            private const int ProbesPerAxis = 4;
            private const int ProbesPerBrick = 64;
            private readonly byte[] m_Coefficients;
            private readonly byte[] m_Validity;
            private readonly int m_ProbesPerChunk;
            private readonly Brick[] m_Bricks;
            private readonly D3 m_BakeOrigin;

            private readonly struct Brick
            {
                internal readonly D3 Origin;
                internal readonly double Size;
                internal readonly int Cell, Index;

                internal Brick(D3 origin, double size, int cell, int index)
                {
                    Origin = origin;
                    Size = size;
                    Cell = cell;
                    Index = index;
                }
            }

            internal Bake(byte[] bricks, byte[] coefficients, byte[] validity, int[] brickCounts,
                int probesPerChunk, float minBrickSize, Vector3 bakeOrigin)
            {
                // 比較用ベイクは 1 セルにつき 1 SH チャンク。各ブリックは 4×4×4 点です。
                if (probesPerChunk <= 0 || probesPerChunk % ProbesPerBrick != 0 || minBrickSize <= 0 ||
                    validity.Length != brickCounts.Length * probesPerChunk || coefficients.Length != validity.Length * 16)
                    throw new InvalidOperationException("CPU 見本が対応する APV の L1 チャンク配置と一致しません。");
                m_Coefficients = coefficients;
                m_Validity = validity;
                m_ProbesPerChunk = probesPerChunk;
                m_BakeOrigin = new D3(bakeOrigin.x, bakeOrigin.y, bakeOrigin.z);
                m_Bricks = new Brick[bricks.Length / 16];
                int offset = 0;
                for (int cell = 0; cell < brickCounts.Length; cell++)
                {
                    if (brickCounts[cell] < 0 || brickCounts[cell] > probesPerChunk / ProbesPerBrick)
                        throw new InvalidOperationException("CPU 見本の APV セルのブリック数が範囲外です。");
                    for (int index = 0; index < brickCounts[cell]; index++, offset += 16)
                    {
                        if (offset > bricks.Length - 16)
                            throw new InvalidOperationException("CPU 見本の APV ブリックデータが不足しています。");
                        int subdivision = BitConverter.ToInt32(bricks, offset + 12);
                        var origin = new D3(BitConverter.ToInt32(bricks, offset), BitConverter.ToInt32(bricks, offset + 4),
                            BitConverter.ToInt32(bricks, offset + 8));
                        m_Bricks[offset / 16] = new Brick(origin * minBrickSize,
                            minBrickSize * Math.Pow(3, subdivision), cell, index);
                    }
                }
                if (offset != bricks.Length)
                    throw new InvalidOperationException("CPU 見本の APV ブリックデータに余分なレコードがあります。");
                Array.Sort(m_Bricks, (left, right) => left.Size.CompareTo(right.Size));
            }

            internal bool TryEvaluate(D3 position, D3 normal, D3 view, out D3 irradiance)
            {
                // URP の既定の法線・視線バイアスをベイク座標に適用します。
                D3 lookup = position - m_BakeOrigin + normal * 0.05 + view * 0.1;
                foreach (Brick brick in m_Bricks)
                {
                    D3 fraction = (lookup - brick.Origin) * (1 / brick.Size);
                    if (fraction.X < 0 || fraction.X >= 1 || fraction.Y < 0 || fraction.Y >= 1 ||
                        fraction.Z < 0 || fraction.Z >= 1)
                        continue;
                    return Interpolate(brick, fraction * (ProbesPerAxis - 1), normal, out irradiance);
                }
                irradiance = D3.Zero;
                return false;
            }

            private bool Interpolate(Brick brick, D3 grid, D3 normal, out D3 irradiance)
            {
                int x = (int)grid.X, y = (int)grid.Y, z = (int)grid.Z;
                int rowStride = m_ProbesPerChunk / (ProbesPerAxis * ProbesPerAxis);
                int sliceStride = rowStride * ProbesPerAxis;
                int cellStart = brick.Cell * m_ProbesPerChunk;
                int first = brick.Index * ProbesPerAxis + x + rowStride * y + sliceStride * z;
                int mask = m_Validity[cellStart + first];
                double fx = grid.X - x, fy = grid.Y - y, fz = grid.Z - z;
                D3 l0 = D3.Zero, encodedR = D3.Zero, encodedG = D3.Zero, encodedB = D3.Zero;
                double total = 0;
                for (int corner = 0; corner < 8; corner++)
                {
                    if ((mask & (1 << corner)) == 0) continue;
                    int dx = corner & 1, dy = (corner >> 1) & 1, dz = (corner >> 2) & 1;
                    double weight = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy) * (dz == 0 ? 1 - fz : fz);
                    int probe = first + dx + rowStride * dy + sliceStride * dz;
                    int l0Index = cellStart * 16 + probe * 8;
                    int green = cellStart * 16 + m_ProbesPerChunk * 8 + probe * 4;
                    int blue = green + m_ProbesPerChunk * 4;
                    l0 += new D3(HalfAt(l0Index), HalfAt(l0Index + 2), HalfAt(l0Index + 4)) * weight;
                    encodedR += new D3(HalfAt(l0Index + 6), ByteAt(green + 3), ByteAt(blue + 3)) * weight;
                    encodedG += new D3(ByteAt(green), ByteAt(green + 1), ByteAt(green + 2)) * weight;
                    encodedB += new D3(ByteAt(blue), ByteAt(blue + 1), ByteAt(blue + 2)) * weight;
                    total += weight;
                }

                if (total <= 0)
                {
                    irradiance = D3.Zero;
                    return false;
                }
                // URP と同じ順序で、補間した L1 を L0 で復号し法線方向の照度を評価します。
                double inverse = 1 / total;
                D3 neutral = new D3(0.5, 0.5, 0.5);
                irradiance = new D3(
                    l0.X * (1 + 4 * D3.Dot(encodedR * inverse - neutral, normal)),
                    l0.Y * (1 + 4 * D3.Dot(encodedG * inverse - neutral, normal)),
                    l0.Z * (1 + 4 * D3.Dot(encodedB * inverse - neutral, normal))) * inverse;
                return true;
            }

            private double HalfAt(int offset) => Mathf.HalfToFloat(BitConverter.ToUInt16(m_Coefficients, offset));
            private double ByteAt(int offset) => m_Coefficients[offset] / 255.0;
        }
    }
}
