using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial 頂点ワープ後の Renderer 候補を Unity 標準カリングへ渡すための結果状態です。
    /// </summary>
    public enum RadialCullingBoundsStatus
    {
        /// <summary>写像後の保守 Bounds を正常に構築できました。</summary>
        Ready,

        /// <summary>呼び出し側の shell 判定で完全に範囲外と確定した状態です。</summary>
        OutsideShell,

        /// <summary>厳密な構築に失敗したため、カメラ近傍の有限 Bounds へ可視側に倒した状態です。</summary>
        FailOpen,
    }

    /// <summary>
    /// 保守 Bounds を厳密に構築できなかった理由です。診断画面では原因別の件数集計に使います。
    /// </summary>
    public enum RadialCullingBoundsFailure
    {
        /// <summary>失敗はありません。</summary>
        None,

        /// <summary>物理ワープ中心が有限な Unity 座標でありません。</summary>
        InvalidPhysicalWarpCenter,

        /// <summary>Logical AABB の最小・最大座標を解決できません。</summary>
        InvalidBounds,

        /// <summary>Logical AABB とワープ中心の距離範囲を計算できません。</summary>
        DistanceRangeUnavailable,

        /// <summary>最大論理距離を描画距離へ写像できません。</summary>
        MappedDistanceUnavailable,

        /// <summary>写像済み Bounds が Unity に渡せる有限範囲を超えました。</summary>
        MappedBoundsOutOfRange,

        /// <summary>ObserverのLogical eyeとワープ中心の距離、またはその写像を解決できません。</summary>
        EyeDistanceUnavailable,

        /// <summary>診断でカリングを使用しないため、可視側Boundsを強制しました。</summary>
        CullingDisabled,

        /// <summary>要求された非ワープ Bounds を有限な物理座標へ解決できません。</summary>
        UnwarpedVolumeUnavailable,
    }

    /// <summary>
    /// 1 Renderer・1 カメラ描画スコープに対する標準カリング用 Bounds の不変結果です。
    /// </summary>
    public readonly struct RadialCullingBoundsResult
    {
        /// <summary>構築の最終状態です。</summary>
        public readonly RadialCullingBoundsStatus Status;

        /// <summary>Unity の標準カリングへ設定する有限なワールド AABB です。</summary>
        public readonly Bounds WorldBounds;

        /// <summary>FailOpen の原因です。<see cref="RadialCullingBoundsStatus.Ready"/>ではNoneです。</summary>
        public readonly RadialCullingBoundsFailure Failure;

        /// <summary>呼び出し側が渡したカメラ状態の revision です。</summary>
        public readonly ulong CameraRevision;

        /// <summary>呼び出し側が渡した Renderer 論理姿勢の revision です。</summary>
        public readonly ulong ContentRevision;

        /// <summary>厳密な保守 Bounds を使える場合はtrueです。</summary>
        public bool IsReady => Status == RadialCullingBoundsStatus.Ready;

        /// <summary>可視候補として Unity カリングへ渡してよい場合はtrueです。</summary>
        public bool IsVisibleCandidate => Status != RadialCullingBoundsStatus.OutsideShell;

        internal RadialCullingBoundsResult(
            RadialCullingBoundsStatus status,
            in Bounds worldBounds,
            RadialCullingBoundsFailure failure,
            ulong cameraRevision,
            ulong contentRevision)
        {
            Status = status;
            WorldBounds = worldBounds;
            Failure = failure;
            CameraRevision = cameraRevision;
            ContentRevision = contentRevision;
        }
    }

    /// <summary>
    /// Logical AABB を GPU の Radial 写像後にも必ず包む、Unity 標準カリング用のワールド Bounds を構築します。
    /// Galaxy と Saturn の通常 MeshRenderer 経路で使い、BRG の独自カリングには使いません。
    /// </summary>
    public static class RadialCullingBoundsBuilder
    {
        // Unity の内部ソートで distance の二乗が overflow しない上限です。
        // 1e18 の二乗は 1e36 であり float.MaxValue より十分小さい値です。
        private const float MaximumFiniteCenterMagnitude = 1.0e18f;
        private const float MaximumFiniteExtent = 1.0e18f;

        // 厳密な Bounds を構築できない場合も、カメラ近傍に有限の箱を置くことで
        // Unity の標準錐台カリングから対象を落とさない可視側の既定値です。
        private const float FailOpenExtent = 8.0f;
        private const float MinimumExtent = 0.001f;
        private const float RelativePadding = 1.0e-4f;
        private const float AbsolutePadding = 0.001f;

        /// <summary>
        /// Logical AABB をRadial頂点ワープ後に包むワールド Bounds を構築します。
        /// </summary>
        /// <param name="logicalBounds">Renderer の Logical ワールド AABB。null相当の値は持てないため、構築不能ならfail-openになります。</param>
        /// <param name="logicalWarpCenter">GPUが距離計算の基準にする Logical ワープ中心です。</param>
        /// <param name="physicalWarpCenter">描画空間における同じワープ中心です。通常は描画中 Camera の物理位置を渡します。</param>
        /// <param name="settings">GPUと同一のRadial写像設定です。</param>
        /// <param name="includeUnwarpedCullingVolume">Observerなどで非ワープの候補範囲も保持する場合はtrueです。</param>
        /// <param name="result">常に有限な Bounds を返します。falseの場合もFailOpen Boundsを適用して可視側へ倒します。</param>
        /// <returns>厳密な保守 Bounds を構築できた場合はtrueです。</returns>
        public static bool TryBuild(
            in Omni.Logical.Aabb logicalBounds,
            in Omni.Logical.Position3 logicalWarpCenter,
            Vector3 physicalWarpCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            out RadialCullingBoundsResult result)
        {
            return TryBuild(
                in logicalBounds,
                in logicalWarpCenter,
                physicalWarpCenter,
                in settings,
                includeUnwarpedCullingVolume,
                0UL,
                0UL,
                out result);
        }

        /// <summary>
        /// revision付きでLogical AABBをRadial頂点ワープ後に包むワールド Bounds を構築します。
        /// </summary>
        /// <param name="logicalBounds">Renderer の Logical ワールド AABBです。</param>
        /// <param name="logicalWarpCenter">GPUが距離計算の基準にする Logical ワープ中心です。</param>
        /// <param name="physicalWarpCenter">描画空間における同じワープ中心です。</param>
        /// <param name="settings">GPUと同一のRadial写像設定です。</param>
        /// <param name="includeUnwarpedCullingVolume">非ワープ候補範囲もBoundsへ和集合で含める場合はtrueです。</param>
        /// <param name="cameraRevision">カメラ状態の単調増加revisionです。不明な呼び出しでは0を渡します。</param>
        /// <param name="contentRevision">Renderer論理姿勢のrevisionです。不明な呼び出しでは0を渡します。</param>
        /// <param name="result">常に有限な Bounds を返します。falseの場合もFailOpen Boundsを適用して可視側へ倒します。</param>
        /// <returns>厳密な保守 Bounds を構築できた場合はtrueです。</returns>
        public static bool TryBuild(
            in Omni.Logical.Aabb logicalBounds,
            in Omni.Logical.Position3 logicalWarpCenter,
            Vector3 physicalWarpCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision,
            ulong contentRevision,
            out RadialCullingBoundsResult result)
        {
            if (!IsUsableCenter(physicalWarpCenter))
            {
                result = CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.InvalidPhysicalWarpCenter,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            if (!RadialDistanceBounds.TryGetMaximumDistanceUpperBound(
                    logicalWarpCenter,
                    logicalBounds,
                    out Omni.Logical.Scalar maximumDistance))
            {
                result = CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.DistanceRangeUnavailable,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            if (!settings.TryMapDistance(maximumDistance, out float mappedMaximumDistance) ||
                !float.IsFinite(mappedMaximumDistance) ||
                mappedMaximumDistance < 0.0f)
            {
                result = CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.MappedDistanceUnavailable,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            if (!TryCreateMappedSphereBounds(
                    physicalWarpCenter,
                    mappedMaximumDistance,
                    out Bounds bounds))
            {
                result = CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.MappedBoundsOutOfRange,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            if (includeUnwarpedCullingVolume)
            {
                if (!TryCreateUnwarpedBounds(
                        logicalBounds,
                        logicalWarpCenter,
                        physicalWarpCenter,
                        out Bounds unwarpedBounds) ||
                    !TryUnion(in bounds, in unwarpedBounds, out bounds))
                {
                    result = CreateFailOpen(
                        physicalWarpCenter,
                        RadialCullingBoundsFailure.UnwarpedVolumeUnavailable,
                        cameraRevision,
                        contentRevision);
                    return false;
                }
            }

            result = new RadialCullingBoundsResult(
                RadialCullingBoundsStatus.Ready,
                in bounds,
                RadialCullingBoundsFailure.None,
                cameraRevision,
                contentRevision);
            return true;
        }

        /// <summary>
        /// Observerのcamera-relative写像を包むBoundsを構築します。
        /// object側の写像距離に加え、GPUが引くeye側の写像距離も半径へ加算します。
        /// </summary>
        /// <param name="logicalBounds">Renderer の Logical ワールド AABBです。</param>
        /// <param name="logicalWarpCenter">GPUが距離計算の基準にするLogicalワープ中心です。</param>
        /// <param name="logicalEye">描画中CameraのLogical eye位置です。</param>
        /// <param name="physicalCameraCenter">Unity標準カリング上でBoundsを置く描画Cameraの物理位置です。</param>
        /// <param name="settings">GPUと同一のRadial写像設定です。</param>
        /// <param name="includeUnwarpedCullingVolume">非ワープ候補範囲も和集合へ含める場合はtrueです。</param>
        /// <param name="cameraRevision">カメラ状態のrevisionです。</param>
        /// <param name="contentRevision">Renderer論理姿勢のrevisionです。</param>
        /// <param name="result">常に有限な結果です。失敗時はcamera近傍へfail-openします。</param>
        /// <returns>厳密な保守Boundsを構築できた場合はtrueです。</returns>
        public static bool TryBuild(
            in Omni.Logical.Aabb logicalBounds,
            in Omni.Logical.Position3 logicalWarpCenter,
            in Omni.Logical.Position3 logicalEye,
            Vector3 physicalCameraCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision,
            ulong contentRevision,
            out RadialCullingBoundsResult result)
        {
            if (!TryGetMappedEyeDistance(
                    in logicalWarpCenter,
                    in logicalEye,
                    in settings,
                    out float mappedEyeDistance))
            {
                result = CreateFailOpen(
                    physicalCameraCenter,
                    RadialCullingBoundsFailure.EyeDistanceUnavailable,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            return TryBuildWithMappedEyeDistance(
                in logicalBounds,
                in logicalWarpCenter,
                mappedEyeDistance,
                physicalCameraCenter,
                in settings,
                includeUnwarpedCullingVolume,
                cameraRevision,
                contentRevision,
                out result);
        }

        /// <summary>
        /// Camera内で不変なobserver距離を一度だけ計算します。
        /// Rendererループから任意精度の長さ計算を除外するための内部経路です。
        /// </summary>
        internal static bool TryGetMappedEyeDistance(
            in Omni.Logical.Position3 logicalWarpCenter,
            in Omni.Logical.Position3 logicalEye,
            in RadialSettings settings,
            out float mappedEyeDistance)
        {
            mappedEyeDistance = 0.0f;
            return Omni.Logical.Position3.TryDifference(
                    logicalEye,
                    logicalWarpCenter,
                    out Omni.Logical.Vector3 eyeRelative) &&
                Omni.Logical.Vector3.TryLength(
                    eyeRelative,
                    out Omni.Logical.Scalar eyeDistance) &&
                settings.TryMapDistance(
                    eyeDistance,
                    out mappedEyeDistance) &&
                float.IsFinite(mappedEyeDistance) &&
                mappedEyeDistance >= 0.0f;
        }

        /// <summary>
        /// Camera単位で事前計算したobserver距離を使ってBoundsを構築します。
        /// </summary>
        internal static bool TryBuildWithMappedEyeDistance(
            in Omni.Logical.Aabb logicalBounds,
            in Omni.Logical.Position3 logicalWarpCenter,
            float mappedEyeDistance,
            Vector3 physicalCameraCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision,
            ulong contentRevision,
            out RadialCullingBoundsResult result)
        {
            if (!TryBuild(
                    in logicalBounds,
                    in logicalWarpCenter,
                    physicalCameraCenter,
                    in settings,
                    includeUnwarpedCullingVolume,
                    cameraRevision,
                    contentRevision,
                    out result))
            {
                return false;
            }

            if (!float.IsFinite(mappedEyeDistance) ||
                mappedEyeDistance < 0.0f ||
                !TryExpandMappedBounds(
                    in result.WorldBounds,
                    mappedEyeDistance,
                    out Bounds observerBounds))
            {
                result = CreateFailOpen(
                    physicalCameraCenter,
                    RadialCullingBoundsFailure.EyeDistanceUnavailable,
                    cameraRevision,
                    contentRevision);
                return false;
            }

            result = new RadialCullingBoundsResult(
                RadialCullingBoundsStatus.Ready,
                in observerBounds,
                RadialCullingBoundsFailure.None,
                cameraRevision,
                contentRevision);
            return true;
        }
        /// <summary>
        /// shell判定で完全範囲外と確定した場合の結果を作成します。
        /// 呼び出し側はこの結果をRegistryへ適用せず、既存の一時Boundsを復元します。
        /// </summary>
        /// <param name="cameraRevision">カメラ状態のrevisionです。</param>
        /// <param name="contentRevision">Renderer論理姿勢のrevisionです。</param>
        /// <returns>範囲外を表す不変結果です。</returns>
        public static RadialCullingBoundsResult CreateOutsideShell(
            ulong cameraRevision,
            ulong contentRevision)
        {
            Bounds empty = new Bounds(Vector3.zero, Vector3.zero);
            return new RadialCullingBoundsResult(
                RadialCullingBoundsStatus.OutsideShell,
                in empty,
                RadialCullingBoundsFailure.None,
                cameraRevision,
                contentRevision);
        }

        /// <summary>
        /// camera-relativeで投影するObserverのeye写像分だけ、既存のobject保守Boundsを外側へ広げます。
        /// </summary>
        private static bool TryExpandMappedBounds(
            in Bounds source,
            float mappedEyeDistance,
            out Bounds expanded)
        {
            expanded = default;
            float eyeExtent = ExpandOutward(mappedEyeDistance);
            if (!float.IsFinite(eyeExtent) || eyeExtent < 0.0f)
            {
                return false;
            }

            Vector3 extents = source.extents + new Vector3(eyeExtent, eyeExtent, eyeExtent);
            return TryCreateBounds(source.center, extents, out expanded);
        }
        private static bool TryCreateMappedSphereBounds(
            Vector3 center,
            float mappedMaximumDistance,
            out Bounds bounds)
        {
            bounds = default;
            float paddedExtent = ExpandOutward(mappedMaximumDistance);
            if (!float.IsFinite(paddedExtent) || paddedExtent > MaximumFiniteExtent)
            {
                return false;
            }

            Vector3 extents = new Vector3(paddedExtent, paddedExtent, paddedExtent);
            return TryCreateBounds(center, extents, out bounds);
        }

        private static bool TryCreateUnwarpedBounds(
            in Omni.Logical.Aabb logicalBounds,
            in Omni.Logical.Position3 logicalWarpCenter,
            Vector3 physicalWarpCenter,
            out Bounds bounds)
        {
            bounds = default;
            if (!logicalBounds.TryGetMinimum(out Omni.Logical.Position3 logicalMinimum) ||
                !logicalBounds.TryGetMaximum(out Omni.Logical.Position3 logicalMaximum) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalMinimum,
                    logicalWarpCenter,
                    out Omni.Logical.Vector3 minimumRelative) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalMaximum,
                    logicalWarpCenter,
                    out Omni.Logical.Vector3 maximumRelative) ||
                !minimumRelative.TryToFloat3(out float3 minimumRelativeFloat) ||
                !maximumRelative.TryToFloat3(out float3 maximumRelativeFloat))
            {
                return false;
            }

            Vector3 first = physicalWarpCenter + ToVector3(minimumRelativeFloat);
            Vector3 second = physicalWarpCenter + ToVector3(maximumRelativeFloat);
            if (!IsFinite(first) || !IsFinite(second))
            {
                return false;
            }

            Vector3 minimum = Vector3.Min(first, second);
            Vector3 maximum = Vector3.Max(first, second);
            return TryCreateBoundsFromMinimumMaximum(minimum, maximum, out bounds);
        }

        private static bool TryUnion(
            in Bounds left,
            in Bounds right,
            out Bounds result)
        {
            Vector3 minimum = Vector3.Min(left.min, right.min);
            Vector3 maximum = Vector3.Max(left.max, right.max);
            return TryCreateBoundsFromMinimumMaximum(minimum, maximum, out result);
        }

        private static bool TryCreateBoundsFromMinimumMaximum(
            Vector3 minimum,
            Vector3 maximum,
            out Bounds bounds)
        {
            bounds = default;
            if (!IsFinite(minimum) || !IsFinite(maximum) ||
                minimum.x > maximum.x ||
                minimum.y > maximum.y ||
                minimum.z > maximum.z)
            {
                return false;
            }

            Vector3 center = (minimum + maximum) * 0.5f;
            Vector3 extents = (maximum - minimum) * 0.5f;
            extents = ExpandOutward(extents);
            return TryCreateBounds(center, extents, out bounds);
        }

        private static bool TryCreateBounds(
            Vector3 center,
            Vector3 extents,
            out Bounds bounds)
        {
            bounds = default;
            if (!IsUsableCenter(center) || !IsFinite(extents) ||
                extents.x < 0.0f || extents.y < 0.0f || extents.z < 0.0f ||
                extents.x > MaximumFiniteExtent ||
                extents.y > MaximumFiniteExtent ||
                extents.z > MaximumFiniteExtent)
            {
                return false;
            }

            bounds = new Bounds(center, extents * 2.0f);
            return IsFinite(bounds.center) && IsFinite(bounds.extents);
        }

        public static RadialCullingBoundsResult CreateFailOpen(
            Vector3 requestedCenter,
            RadialCullingBoundsFailure failure,
            ulong cameraRevision,
            ulong contentRevision)
        {
            Vector3 center = ClampToFiniteCenter(requestedCenter);
            Vector3 extents = new Vector3(FailOpenExtent, FailOpenExtent, FailOpenExtent);
            Bounds bounds = new Bounds(center, extents * 2.0f);
            return new RadialCullingBoundsResult(
                RadialCullingBoundsStatus.FailOpen,
                in bounds,
                failure,
                cameraRevision,
                contentRevision);
        }

        private static float ExpandOutward(float value)
        {
            if (!float.IsFinite(value) || value < 0.0f)
            {
                return float.NaN;
            }

            float padding = Mathf.Max(AbsolutePadding, value * RelativePadding);
            return Mathf.Max(MinimumExtent, value + padding);
        }

        private static Vector3 ExpandOutward(Vector3 value)
        {
            return new Vector3(
                ExpandOutward(value.x),
                ExpandOutward(value.y),
                ExpandOutward(value.z));
        }

        private static bool IsUsableCenter(Vector3 value)
        {
            return IsFinite(value) &&
                Mathf.Abs(value.x) <= MaximumFiniteCenterMagnitude &&
                Mathf.Abs(value.y) <= MaximumFiniteCenterMagnitude &&
                Mathf.Abs(value.z) <= MaximumFiniteCenterMagnitude;
        }

        private static Vector3 ClampToFiniteCenter(Vector3 value)
        {
            if (!IsFinite(value))
            {
                return Vector3.zero;
            }

            float maximumComponent = Mathf.Max(
                Mathf.Abs(value.x),
                Mathf.Max(Mathf.Abs(value.y), Mathf.Abs(value.z)));
            if (maximumComponent <= MaximumFiniteCenterMagnitude)
            {
                return value;
            }

            return value * (MaximumFiniteCenterMagnitude / maximumComponent);
        }

        private static Vector3 ToVector3(float3 value)
        {
            return new Vector3(value.x, value.y, value.z);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) &&
                float.IsFinite(value.y) &&
                float.IsFinite(value.z);
        }
    }
}
