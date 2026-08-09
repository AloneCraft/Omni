using System;
using Omni;
using UnityEngine;

namespace ScaleSpace.Render
{
    /// <summary>
    /// 描画カメラとワープ中心カメラが異なるObserver経路向けに、
    /// 変形後の視錘台を取りこぼしなく包むcullingMatrixを構築します。
    /// </summary>
    internal static class RadialObserverCulling
    {
        // Observerの逆写像が極端に広がった場合でも、float行列が退化しない範囲に留めます。
        // 通常のOmniシーンの座標範囲を十分に包み、失敗時はこの範囲を使うfail-openへ倒します。
        internal const float MaxCullingExtent = 1.0e12f;

        // 逆写像した球を丸め誤差やカメラ投影の境界差から保護する安全マージンです。
        internal const float SafetyMarginFactor = 1.05f;

        private const float MinimumCullingExtent = 1.0e-4f;

        /// <summary>
        /// Observerの描画カメラで変形後に見える可能性がある領域を包む行列を作ります。
        /// </summary>
        /// <param name="renderCamera">
        /// 実際に画面を描画するカメラ。Scene Viewや外部観察カメラなど、
        /// ワープ中心とは別のカメラを渡します。
        /// </param>
        /// <param name="driver">
        /// ワープ中心とRadial設定を持つ基準カメラのドライバ。null、無効、
        /// 逆写像不能な設定ではfalseを返します。平行投影も保守的な直交ボリュームで扱います。
        /// </param>
        /// <param name="includeUnwarpedCullingVolume">
        /// 通常の非ワープ視錘台も同じカリングボリュームへ含めるかどうかです。
        /// Scene Viewの標準Shadingプロキシではtrue、外部Observerではfalseにします。
        /// </param>
        /// <param name="cullingMatrix">作成した保守的なカリング行列。</param>
        /// <returns>有効なObserver行列を作れた場合はtrue。</returns>
        internal static bool TryBuildCullingMatrix(
            Camera renderCamera,
            RadialCamera driver,
            bool includeUnwarpedCullingVolume,
            out Matrix4x4 cullingMatrix)
        {
            cullingMatrix = default;
            if (renderCamera == null || driver == null || !driver.enabled ||
                !IsFinite(renderCamera.nearClipPlane) ||
                !IsFinite(renderCamera.farClipPlane) ||
                renderCamera.nearClipPlane <= 0.0f ||
                renderCamera.farClipPlane <= renderCamera.nearClipPlane)
            {
                return false;
            }

            Vector3 warpCenter = driver.transform.position;
            if (!IsFinite(warpCenter))
            {
                return false;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            double maximumSourceDistance = 0.0;
            float[] depths = { renderCamera.nearClipPlane, renderCamera.farClipPlane };

            for (int depthIndex = 0; depthIndex < depths.Length; depthIndex++)
            {
                float depth = depths[depthIndex];
                for (int y = 0; y <= 1; y++)
                {
                    for (int x = 0; x <= 1; x++)
                    {
                        Vector3 mappedWorld = renderCamera.ViewportToWorldPoint(
                            new Vector3(x, y, depth));
                        if (!IsFinite(mappedWorld))
                        {
                            return false;
                        }

                        if (includeUnwarpedCullingVolume)
                        {
                            double unwarpedDistance = SafeDistance(mappedWorld, warpCenter);
                            if (!IsFinite(unwarpedDistance))
                            {
                                return false;
                            }

                            maximumSourceDistance = Math.Max(
                                maximumSourceDistance, unwarpedDistance);
                        }

                        double mappedDistance = SafeDistance(mappedWorld, warpCenter);
                        if (!IsFinite(mappedDistance))
                        {
                            return false;
                        }

                        double sourceDistance = 0.0;
                        if (mappedDistance > 0.0 &&
                            !settings.TryUnmapDistance(mappedDistance, out sourceDistance))
                        {
                            return false;
                        }

                        if (!IsFinite(sourceDistance) || sourceDistance < 0.0)
                        {
                            return false;
                        }

                        maximumSourceDistance = Math.Max(
                            maximumSourceDistance, sourceDistance);
                    }
                }
            }

            if (!IsFinite(maximumSourceDistance))
            {
                return false;
            }

            double extentCandidate = Math.Max(
                MinimumCullingExtent,
                maximumSourceDistance * SafetyMarginFactor);
            float extent = (float)Math.Min(extentCandidate, MaxCullingExtent);
            if (!IsFinite(extent) || extent < MinimumCullingExtent)
            {
                return false;
            }

            cullingMatrix = BuildBoxCullingMatrix(renderCamera, warpCenter, extent);
            return IsFinite(cullingMatrix);
        }

        /// <summary>
        /// 対数側だけを含む従来のObserverカリング行列を構築します。
        /// </summary>
        /// <param name="renderCamera">実際に画面を描画するカメラ。</param>
        /// <param name="driver">ワープ中心を持つ基準カメラのドライバ。</param>
        /// <param name="cullingMatrix">作成した保守的なカリング行列。</param>
        /// <returns>有効なObserver行列を作れた場合はtrue。</returns>
        internal static bool TryBuildCullingMatrix(
            Camera renderCamera,
            RadialCamera driver,
            out Matrix4x4 cullingMatrix)
        {
            return TryBuildCullingMatrix(
                renderCamera,
                driver,
                includeUnwarpedCullingVolume: false,
                out cullingMatrix);
        }

        /// <summary>
        /// 逆写像失敗時に使う、基準カメラ中心の広いfail-open行列を作ります。
        /// </summary>
        /// <param name="renderCamera">実際に画面を描画するカメラ。</param>
        /// <param name="driver">ワープ中心を持つ基準カメラのドライバ。</param>
        /// <returns>有限値で構成された広いカリング行列。</returns>
        internal static Matrix4x4 BuildFailOpenCullingMatrix(
            Camera renderCamera,
            RadialCamera driver)
        {
            Vector3 center = driver != null && IsFinite(driver.transform.position)
                ? driver.transform.position
                : renderCamera != null ? renderCamera.transform.position : Vector3.zero;
            Quaternion rotation = renderCamera != null
                ? renderCamera.transform.rotation
                : Quaternion.identity;
            return BuildBoxCullingMatrix(renderCamera, center, MaxCullingExtent, rotation);
        }

        private static Matrix4x4 BuildBoxCullingMatrix(
            Camera renderCamera,
            Vector3 center,
            float extent)
        {
            Quaternion rotation = renderCamera != null
                ? renderCamera.transform.rotation
                : Quaternion.identity;
            return BuildBoxCullingMatrix(renderCamera, center, extent, rotation);
        }

        private static Matrix4x4 BuildBoxCullingMatrix(
            Camera renderCamera,
            Vector3 center,
            float extent,
            Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            Vector3 virtualCameraPosition = center - (forward * extent);
            Matrix4x4 virtualWorldToCamera = Matrix4x4.TRS(
                virtualCameraPosition, rotation, Vector3.one).inverse;
            Matrix4x4 orthographicProjection = Matrix4x4.Ortho(
                -extent, extent, -extent, extent, 0.0f, extent * 2.0f);
            return orthographicProjection * virtualWorldToCamera;
        }

        private static double SafeDistance(Vector3 a, Vector3 b)
        {
            double x = a.x - b.x;
            double y = a.y - b.y;
            double z = a.z - b.z;
            double maximum = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            if (maximum == 0.0)
            {
                return 0.0;
            }

            x /= maximum;
            y /= maximum;
            z /= maximum;
            return maximum * Math.Sqrt((x * x) + (y * y) + (z * z));
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!IsFinite(matrix[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
