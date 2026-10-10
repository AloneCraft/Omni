using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace Omni.Observer
{
    /// <summary>
    /// 変形後の世界を俯瞰するための枠取り結果です。Focusはワープ中心Cを原点とした
    /// 有限の描画座標（メートル＝描画単位）、BoundingRadiusは近遠クリップ用の球の半径です。
    /// </summary>
    public readonly struct ObserverFrame
    {
        public readonly float3 Focus;
        public readonly float BoundingRadius;

        /// <summary>
        /// カメラ距離です。Radialの尺度Sに比例した一定距離で俯瞰します。
        /// </summary>
        public readonly float FixedDistance;

        public ObserverFrame(float3 focus, float boundingRadius, float fixedDistance)
        {
            Focus = focus;
            BoundingRadius = boundingRadius;
            FixedDistance = fixedDistance;
        }
    }

    /// <summary>
    /// 変形後の世界を俯瞰するカメラの枠取り数学です。Unity型へ依存する副作用を持ちません。
    /// <para>
    /// 変形後の世界は有限です（<c>F(M*d)</c>は距離の対数に比例）。巨大・遠距離の対象も、
    /// Logical差分を<see cref="RadialSettings.TryMap"/>で有限の描画座標へ落としてから扱うため、
    /// 絶対座標をfloatへ狭小化しません。
    /// </para>
    /// </summary>
    public static class RadialObserverFraming
    {
        /// <summary>
        /// 注視点をC（原点）に置き、カメラ距離を <c>distanceInScale × S</c> に固定する枠を返します。
        /// 変形後の世界の広がりは <c>S × log2(…)</c> の桁（Sは1オクターブあたりの描画単位）なので、
        /// 距離をSに比例させれば、Sが0.01でも10でも同じ見え方になります。
        /// 境界球の半径は近遠クリップ用で、距離の0.4倍です。
        /// </summary>
        public static ObserverFrame CreateFixedDistanceFrame(float radialScale, float distanceInScale)
        {
            float scale = float.IsFinite(radialScale) && radialScale > 0f ? radialScale : 1f;
            float multiplier = float.IsFinite(distanceInScale) && distanceInScale > 0f ? distanceInScale : 40f;
            float distance = scale * multiplier;
            return new ObserverFrame(float3.zero, distance * 0.4f, distance);
        }
    }
}
