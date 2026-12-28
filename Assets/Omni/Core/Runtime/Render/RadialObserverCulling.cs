using System;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni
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
                    renderCamera, out Vector3 sphereCenter, out float sphereRadius))
            {
                return false;
            }

            float distDriverToSphere = SafeDistance(sphereCenter, warpCenter);
            if (!IsFinite(distDriverToSphere))
            {
                return false;
            }

            // 三角不等式による安全な上限（上のremarks参照）。F内の任意の点のdriverからの
            // 実距離は、これを超えません。
            float maxRealDistanceInFrustum = distDriverToSphere + sphereRadius;
            if (!IsFinite(maxRealDistanceInFrustum))
            {
                return false;
            }

            Omni.Logical.Scalar maximumSourceDistance = Omni.Logical.Scalar.Zero;

            if (includeUnwarpedCullingVolume)
            {
                // ワープ前の実座標がそのままF内に現れる可能性（Standard=Shadingプロキシ等）。
                if (!Omni.Logical.Scalar.TryFromFloat(
                        maxRealDistanceInFrustum, out maximumSourceDistance))
                {
                    return false;
                }
            }

            // 到達距離の上限は論理 Far Clip です。MaxCullingExtent はその上に重ねる
            // float32 の安全上限で、意図を表す値ではありません（定数のコメント参照）。
            Omni.Logical.Scalar logicalFar = RadialSettings.FromDriver(driver).FarClip;

            // ワープ後にF内へ現れうる実距離の上限。maxRealDistanceInFrustumを「安全側に
            // 見積もったワープ後距離」とみなし、逆写像で実距離へ戻します。
            // 写像（Smooth Log、S = 1）は描画距離 1 ごとに論理距離が約2倍になるので、描画距離が
            // 百数十を超えると逆写像が Logical の表現域を超えます。そのときの上限は論理 Far Clip です
            // （BuildRadialCullingMatrix の逆写像失敗と同じ安全側の扱い）。
            if (maxRealDistanceInFrustum > 0.0f)
            {
                if (!RadialSettings.FromDriver(driver).TryUnmapDistance(
                        maxRealDistanceInFrustum, out Omni.Logical.Scalar unmappedMaximum) ||
                    unmappedMaximum.IsNegative)
                {
                    unmappedMaximum = logicalFar;
                }

                if (unmappedMaximum > maximumSourceDistance)
                    maximumSourceDistance = unmappedMaximum;
            }

            Omni.Logical.Scalar extentValue = maximumSourceDistance < logicalFar
                ? maximumSourceDistance
                : logicalFar;
            float extent = extentValue.TryToFloat(out float finiteExtent)
                ? Mathf.Clamp(
                    finiteExtent * SafetyMarginFactor,
                    MinimumCullingExtent,
                    MaxCullingExtent)
                : MaxCullingExtent;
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
        /// 理由は2つあります。1つは逆投影を<b>ワールド空間</b>で行うため、カメラの絶対座標が
        /// 式に入って桁落ちすること。もう1つは、引数で渡した深度を
        /// <see cref="Camera.projectionMatrix"/>のnear/far範囲に対して<b>検証</b>することです。
        /// 対数表示では<c>SceneViewLogicalViewportController.SyncClippingPlanes</c>が
        /// <c>cameraSettings.farClip</c>を固定する一方、
        /// <c>RadialGlobalRenderSystem.UpdateFarClipOverride</c>が<c>projectionMatrix</c>を
        /// 別途上書きするため、<see cref="Camera.farClipPlane"/>と実際の投影行列が食い違う
        /// フレームが存在し得ます。食い違うとConsoleへ
        /// <c>Screen position out of view frustum (screen pos 0, 0, 10000)</c> が
        /// 毎フレーム出続けます（screen posの左右端とfar clip値がそのまま現れるのが特徴）。
        /// </para>
        /// <para>
        /// <b><see cref="Camera.CalculateFrustumCorners"/>も使えません。</b>あれは補正前の生の
        /// <see cref="Camera.fieldOfView"/>から幾何学的に再計算するため、Physical Cameraの
        /// センサーサイズ・Gate Fit・レンズシフトを無視します（このプロジェクトは
        /// <c>SceneViewCameraSyncMath.TryResolveReferenceVerticalFov</c>で
        /// <c>GetGateFittedFieldOfView</c>を使う必要性を明記しており、基準カメラに
        /// Physical Cameraを選ぶと包含球が誤った画角で作られます）。
        /// </para>
        /// <para>
        /// そこで<b>実際の<see cref="Camera.projectionMatrix"/>を自前で逆投影します。</b>
        /// 投影行列は物理カメラ設定もレンズシフトも上書きも反映済みの実物なので、
        /// 常に<b>実際に描画へ使われている錐台</b>が得られます。深度を引数で渡さず行列自身の
        /// NDC範囲(z = ±1)を使うので、上記の「farClipPlaneと投影行列の食い違い」という
        /// 脆い前提そのものが消えます。計算はビュー空間で完結し、カメラの絶対座標が入るのは
        /// 最後の<see cref="Camera.cameraToWorldMatrix"/>変換1回だけです
        /// （<c>OmniEditorSpatialBoundary.TryProjectCameraRelativePoint</c>が
        /// 「平行移動列を通さないので桁落ちしない」としているのと同じ原則）。
        /// 平行投影でもそのまま正しく動きます（<c>w</c>が1になるだけ）。
        /// </para>
        /// </remarks>
        private static bool TryComputeFrustumBoundingSphere(
            Camera renderCamera, out Vector3 center, out float radius)
        {
            center = default;
            radius = default;

            Span<Vector3> corners = stackalloc Vector3[8];
            Vector3 sum = Vector3.zero;
            int index = 0;

            // C#から読む projectionMatrix はOpenGL規約（NDC z ∈ [-1, 1]）。
            // GL.GetGPUProjectionMatrix を通した platform 依存の値ではないので、
            // z = ±1 をそのまま near/far 平面として使えます。
            Matrix4x4 inverseProjection = renderCamera.projectionMatrix.inverse;
            Matrix4x4 cameraToWorld = renderCamera.cameraToWorldMatrix;

            for (int z = -1; z <= 1; z += 2)
            {
                for (int y = -1; y <= 1; y += 2)
                {
                    for (int x = -1; x <= 1; x += 2)
                    {
                        Vector4 view = inverseProjection * new Vector4(x, y, z, 1.0f);
                        if (!float.IsFinite(view.w) || Mathf.Approximately(view.w, 0.0f))
                        {
                            return false;
                        }

                        // cameraToWorldMatrix はビュー空間（-Z前方）→ワールド。
                        // projectionMatrix.inverse が返す空間と規約が一致します。
                        Vector3 corner = cameraToWorld.MultiplyPoint3x4(
                            new Vector3(view.x, view.y, view.z) / view.w);
                        if (!IsFinite(corner))
                        {
                            return false;
                        }

                        corners[index++] = corner;
                        sum += corner;
                    }
                }
            }

            center = sum / corners.Length;

            float maxDistance = 0.0f;
            for (int i = 0; i < corners.Length; i++)
            {
                float distance = SafeDistance(corners[i], center);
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

        private static float SafeDistance(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x;
            float y = a.y - b.y;
            float z = a.z - b.z;
            float maximum = Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z)));
            if (maximum == 0.0f)
            {
                return 0.0f;
            }

            x /= maximum;
            y /= maximum;
            z /= maximum;
            return maximum * Mathf.Sqrt((x * x) + (y * y) + (z * z));
        }

        internal static bool IsFinite(Matrix4x4 matrix)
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

    }
}
