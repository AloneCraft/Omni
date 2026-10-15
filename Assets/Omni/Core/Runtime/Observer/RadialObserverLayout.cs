using System;
using UnityEngine;

namespace Omni.Observer
{
    /// <summary>観察枠の並べ方です。</summary>
    public enum ObserverLayoutPreset
    {
        /// <summary>周回枠1つを画面の隅に小さく置きます。時間変化する異常を探す用途です。</summary>
        OrbitWipe = 0,

        /// <summary>固定角度の4枠（Front／Right／Top／Iso）を2x2で大きく置きます。角度ごとの静止確認と画像回帰の用途です。</summary>
        FixedGrid = 1,

        /// <summary>周回枠を大きく、固定4枠をその横に小さく縦に並べます。</summary>
        Combined = 2,
    }

    /// <summary>枠を寄せる画面の隅です。</summary>
    public enum ObserverCorner
    {
        BottomRight = 0,
        BottomLeft = 1,
        TopRight = 2,
        TopLeft = 3,
    }

    /// <summary>
    /// 観察枠のCamera.rect（正規化viewport）を計算します。副作用を持たない純粋関数です。
    /// 枠0が周回、枠1〜4が固定（Front／Right／Top／Iso）です。
    /// </summary>
    public static class RadialObserverLayout
    {
        public const int SlotCount = 5;
        public const int OrbitSlot = 0;
        public const int FirstFixedSlot = 1;
        public const int FixedSlotCount = 4;

        /// <summary>表示する枠の占有面積の下限（画面幅・高さに対する比）です。</summary>
        public const float MinimumArea = 0.05f;

        /// <summary>
        /// rectsとvisibleを埋めます。非表示の枠のrectは幅・高さ0です。
        /// </summary>
        /// <param name="orbitWipeArea">OrbitWipeの周回枠の一辺（画面幅・高さに対する比）。</param>
        /// <param name="gridArea">FixedGrid／Combinedが占める正方ブロックの一辺（同上）。</param>
        public static void Compute(
            ObserverLayoutPreset preset,
            ObserverCorner corner,
            float orbitWipeArea,
            float gridArea,
            Span<Rect> rects,
            Span<bool> visible)
        {
            if (rects.Length < SlotCount || visible.Length < SlotCount)
            {
                throw new ArgumentException("rects/visible must hold " + SlotCount + " slots.");
            }

            for (int i = 0; i < SlotCount; i++)
            {
                rects[i] = default;
                visible[i] = false;
            }

            bool right = corner == ObserverCorner.BottomRight || corner == ObserverCorner.TopRight;
            bool top = corner == ObserverCorner.TopRight || corner == ObserverCorner.TopLeft;

            switch (preset)
            {
                case ObserverLayoutPreset.OrbitWipe:
                {
                    float a = ClampArea(orbitWipeArea, 1f);
                    rects[OrbitSlot] = Place(right, top, a, a);
                    visible[OrbitSlot] = true;
                    break;
                }
                case ObserverLayoutPreset.FixedGrid:
                {
                    float g = ClampArea(gridArea, 1f);
                    Rect block = Place(right, top, g, g);
                    float cell = g * 0.5f;
                    for (int i = 0; i < FixedSlotCount; i++)
                    {
                        int column = i % 2;
                        int row = i / 2;
                        rects[FirstFixedSlot + i] = new Rect(
                            block.x + column * cell,
                            block.y + (1 - row) * cell,
                            cell,
                            cell);
                        visible[FirstFixedSlot + i] = true;
                    }

                    break;
                }
                case ObserverLayoutPreset.Combined:
                {
                    // 固定4枠の列(一辺g/4)が周回ブロック(一辺g)の横に入るよう、全体幅 1.25g を 1 以内へ収める。
                    float g = ClampArea(gridArea, 0.8f);
                    float cell = g * 0.25f;
                    Rect orbit = Place(right, top, g, g);
                    rects[OrbitSlot] = orbit;
                    visible[OrbitSlot] = true;
                    float columnX = right ? orbit.x - cell : orbit.x + g;
                    for (int i = 0; i < FixedSlotCount; i++)
                    {
                        rects[FirstFixedSlot + i] = new Rect(
                            columnX,
                            orbit.y + (FixedSlotCount - 1 - i) * cell,
                            cell,
                            cell);
                        visible[FirstFixedSlot + i] = true;
                    }

                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(preset));
            }
        }

        private static float ClampArea(float area, float maximum)
        {
            if (!float.IsFinite(area))
            {
                area = MinimumArea;
            }

            return Mathf.Clamp(area, MinimumArea, maximum);
        }

        private static Rect Place(bool right, bool top, float width, float height)
        {
            return new Rect(right ? 1f - width : 0f, top ? 1f - height : 0f, width, height);
        }
    }
}
