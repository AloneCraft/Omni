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
        //
        // これは「どこまで見せるか」を決める値ではありません。到達距離の意図は
        // RadialCamera.farClip（論理 Far Clip）が持ち、この定数はその要求を
        // BuildBoxCullingMatrix が float32 で表現できる範囲へ収めるための最終防波堤です。
        // BuildBoxCullingMatrixが作る仮想カメラは中心からextentだけ離れます。UnityのRenderer
        // ソートはその距離をfloatで二乗するため、行列要素が有限でもextentがsqrt(float.MaxValue)
        // 級を超えるとdistanceForSortがInfinityになります。巨大Renderer本体は
        // RadialGlobalRenderSystemがワープ後の有限な代理Boundsへ置き換えるため、この物理錐台は
        // 1e18まであれば十分です。論理FarはRadialCamera側で1e30以上を保持できます。
        // 失敗時はこの範囲を使うfail-openへ倒します。
        internal const float MaxCullingExtent = 1.0e18f;

        // 逆写像した球を丸め誤差やカメラ投影の境界差から保護する安全マージンです。
        internal const float SafetyMarginFactor = 1.05f;

        private const float MinimumCullingExtent = 1.0e-4f;

        // Camera.CalculateFrustumCorners の出力先。長さ4の配列を要求されるため、
        // カメラごと毎フレームの確保を避けて使い回します。呼び出し元は
        // RadialGlobalRenderSystem.OnBeginCameraRendering だけでメインスレッド専用なので、
        // 共有しても競合しません。
        private static readonly Vector3[] s_FrustumCorners = new Vector3[4];

        // CalculateFrustumCorners へ渡すビューポート矩形。常に画面全体です。
        private static readonly Rect s_ViewportRect = new Rect(0.0f, 0.0f, 1.0f, 1.0f);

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
        /// <remarks>
        /// <para>
        /// <b>設計方針（三角不等式による安全な上限）。</b>
        /// 描画カメラの視錐台 F は8個のコーナーの凸包です。球（球は凸集合）は「コーナー全てを
        /// 含む」だけで自動的に F 全体を含むため、コーナーを包む1つの球（中心 <c>Cf</c>、半径
        /// <c>Rf</c>）さえ求めれば十分です。F 内の任意の点 p について、三角不等式から
        /// <c>|p-driver| &lt;= |p-Cf| + |Cf-driver| &lt;= Rf + |Cf-driver|</c> が必ず成り立ちます。
        /// つまり <c>tMax = |Cf-driver| + Rf</c> は「F内のどの点であっても、driverからの距離は
        /// tMax を超えない」という保証付きの上限です。
        /// </para>
        /// <para>
        /// これを1回だけ逆写像（<see cref="RadialSettings.TryUnmapDistance"/>）すれば、
        /// 「ワープ後に F 内へ現れうる実距離の上限」が求まります。<c>unmap</c> は単調増加なので
        /// <c>max_i(unmap(d_i)) == unmap(max_i(d_i))</c> が成り立ち、逆写像を先に1回行っても
        /// コーナーごとに行っても数学的に同じ結果になります。旧実装はコーナーごとに8回
        /// 逆写像していましたが、球1個・逆写像1回の方が同じ安全性を数値的に単純な計算で
        /// 保証できます（本メソッドはドライバが描画カメラから大きく離れる Scene View で
        /// シーン全体を誤ってカリングする不具合を修正するために書き直されました）。
        /// </para>
        /// <para>
        /// GPU/シェーダー側は一切変更しません。<see cref="Camera.cullingMatrix"/> は
        /// CPU 側の可視判定にのみ使われる行列で、この計算はカメラ1台につき1回（対象
        /// Renderer 数に依存しない O(1)）だけ実行されます。
        /// </para>
        /// </remarks>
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

            if (!TryComputeFrustumBoundingSphere(
                    renderCamera, out Vector3 sphereCenter, out double sphereRadius))
            {
                return false;
            }

            double distDriverToSphere = SafeDistance(sphereCenter, warpCenter);
            if (!IsFinite(distDriverToSphere))
            {
                return false;
            }

            // 三角不等式による安全な上限（上のremarks参照）。F内の任意の点のdriverからの
            // 実距離は、これを超えません。
            double maxRealDistanceInFrustum = distDriverToSphere + sphereRadius;
            if (!IsFinite(maxRealDistanceInFrustum))
            {
                return false;
            }

            double maximumSourceDistance = 0.0;

            if (includeUnwarpedCullingVolume)
            {
                // ワープ前の実座標がそのままF内に現れる可能性（Standard=Shadingプロキシ等）。
                maximumSourceDistance = Math.Max(maximumSourceDistance, maxRealDistanceInFrustum);
            }

            // ワープ後にF内へ現れうる実距離の上限。maxRealDistanceInFrustumを「安全側に
            // 見積もったワープ後距離」とみなし、逆写像で実距離へ戻します。
            if (maxRealDistanceInFrustum > 0.0)
            {
                if (!RadialSettings.FromDriver(driver).TryUnmapDistance(
                        maxRealDistanceInFrustum, out double unmappedMax) ||
                    !IsFinite(unmappedMax) || unmappedMax < 0.0)
                {
                    return false;
                }

                maximumSourceDistance = Math.Max(maximumSourceDistance, unmappedMax);
            }

            if (!IsFinite(maximumSourceDistance))
            {
                return false;
            }

            // 到達距離の上限は論理 Far Clip です。MaxCullingExtent はその上に重ねる
            // float32 の安全上限で、意図を表す値ではありません（定数のコメント参照）。
            double logicalFar = RadialSettings.FromDriver(driver).LogicalFarClip;
            double extentCandidate = Math.Max(
                MinimumCullingExtent,
                Math.Min(maximumSourceDistance, logicalFar) * SafetyMarginFactor);
            float extent = (float)Math.Min(extentCandidate, MaxCullingExtent);
            if (!IsFinite(extent) || extent < MinimumCullingExtent)
            {
                return false;
            }

            cullingMatrix = BuildBoxCullingMatrix(renderCamera, warpCenter, extent);
            return IsFinite(cullingMatrix);
        }

        /// <summary>
        /// 描画カメラの視錐台（8コーナー）を包む球を、重心＋最大距離の方式で求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 球は凸集合なので、8コーナー全てを含む球は自動的に視錐台全体（8コーナーの凸包）を
        /// 含みます。重心を中心に取り、最遠コーナーまでの距離を半径にするだけで、
        /// 最小包含球ではありませんが「全コーナーを含む」という必要十分な性質は保証されます。
        /// </para>
        /// <para>
        /// <b>コーナーの算出に<c>Camera.ViewportToWorldPoint</c>を使ってはいけません。</b>
        /// あれは逆投影を<b>ワールド空間</b>で行うため、カメラの絶対座標が式に入ります。
        /// 対数表示ではシーンビューカメラの実座標が1e6級まで離れることがあり、near=0.01と
        /// 組み合わさるとfloat32で桁落ちして、Unityが内部で行う「逆投影結果が錐台内へ戻るか」の
        /// 検証に失敗します（Console へ
        /// <c>Screen position out of view frustum (screen pos 0, 0, 10000)</c> が
        /// 毎フレーム出続ける回帰。screen posの左右端とfar clip値がそのまま現れるのが特徴）。
        /// <see cref="Camera.CalculateFrustumCorners"/>は<b>カメラローカル空間</b>で4隅を返し、
        /// この検証も行わないため、絶対座標が式に入るのは最後のワールド変換1回だけになります。
        /// これは<c>OmniEditorSpatialBoundary.TryProjectCameraRelativePoint</c>が
        /// 「平行移動列を通さないので桁落ちしない」としているのと同じ原則です。
        /// </para>
        /// <para>
        /// <see cref="Camera.CalculateFrustumCorners"/>はカメラの
        /// <see cref="Camera.fieldOfView"/>/<see cref="Camera.aspect"/>/near/farを使い、
        /// 上書きされた<see cref="Camera.projectionMatrix"/>は参照しません。呼び出し元の
        /// <c>RadialGlobalRenderSystem.OnBeginCameraRendering</c>は
        /// <c>UpdateObserverCullingMatrix</c>の<b>後</b>に<c>RestoreFarClipOverride</c>を
        /// 呼ぶため、前フレームの上書きが残った状態でここへ来る可能性がありますが、
        /// この実装はその影響を受けません。
        /// </para>
        /// </remarks>
        private static bool TryComputeFrustumBoundingSphere(
            Camera renderCamera, out Vector3 center, out double radius)
        {
            center = default;
            radius = default;

            Span<Vector3> corners = stackalloc Vector3[8];
            Vector3 sum = Vector3.zero;
            float[] depths = { renderCamera.nearClipPlane, renderCamera.farClipPlane };
            int index = 0;

            Matrix4x4 cameraToWorld = renderCamera.transform.localToWorldMatrix;
            for (int depthIndex = 0; depthIndex < depths.Length; depthIndex++)
            {
                renderCamera.CalculateFrustumCorners(
                    s_ViewportRect, depths[depthIndex],
                    Camera.MonoOrStereoscopicEye.Mono, s_FrustumCorners);

                for (int cornerIndex = 0; cornerIndex < s_FrustumCorners.Length; cornerIndex++)
                {
                    Vector3 corner = cameraToWorld.MultiplyPoint3x4(s_FrustumCorners[cornerIndex]);
                    if (!IsFinite(corner))
                    {
                        return false;
                    }

                    corners[index++] = corner;
                    sum += corner;
                }
            }

            center = sum / corners.Length;

            double maxDistance = 0.0;
            for (int i = 0; i < corners.Length; i++)
            {
                double distance = SafeDistance(corners[i], center);
                if (distance > maxDistance)
                {
                    maxDistance = distance;
                }
            }

            radius = maxDistance;
            return IsFinite(center) && IsFinite(radius);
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

            // Unity のカメラ空間は OpenGL 規約で「前方が -Z」だが、TRS(...).inverse が返す
            // world→local 変換は「前方が +Z」のまま（回転行列の逆は転置なだけでZ軸の向きは
            // 反転しない）。Matrix4x4.Ortho は前者（-Z前方）を前提にしているため、この
            // 反転を挟まないと center が z_clip の範囲外に落ち、意図したボリュームの中身が
            // 丸ごとカリングされる（camera.worldToCameraMatrix が内部で行っているのと同じ
            // 変換。実際にScene ViewでShading表示が全消えする回帰として顕在化した）。
            Matrix4x4 virtualWorldToCamera =
                Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(virtualCameraPosition, rotation, Vector3.one).inverse;

            Matrix4x4 orthographicProjection = Matrix4x4.Ortho(
                -extent, extent, -extent, extent, 0.0f, extent * 2.0f);
            Matrix4x4 culling = orthographicProjection * virtualWorldToCamera;

            // ±1e12級ではOrthoの法線係数が約1e-12となり、Unity 6.5の
            // GeometryUtility/Cameraカリング平面抽出が退化させることがあります。
            // 同次クリップの不等式は行列全体を正の定数倍しても変わらないため、
            // extent倍して法線係数を1前後へ戻し、巨大ボックスでも安定させます。
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    culling[row, column] *= extent;
                }
            }

            return culling;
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
