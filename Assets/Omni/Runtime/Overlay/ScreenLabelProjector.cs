using ScaleSpace;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Overlay
{
    /// <summary>ワールド座標をカメラのビューポート正規化座標(0..1)へ投影した結果です。</summary>
    public readonly struct ScreenProjection
    {
        internal ScreenProjection(bool visible, Vector2 viewport01)
        {
            Visible = visible;
            Viewport01 = viewport01;
        }

        /// <summary>カメラの前方かつビューポート範囲内であればtrueです。</summary>
        public bool Visible { get; }

        /// <summary>ビューポート正規化座標。左下が(0,0)、右上が(1,1)です。</summary>
        public Vector2 Viewport01 { get; }
    }

    /// <summary>
    /// 対数(Radial)ワープを考慮して、3Dのワールド座標がカメラのどこに映るかを求めます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// ここでのワープ元解決は<see cref="RadialGlobalRenderSystem"/>が実際の描画で使う優先順位
    /// (1.カメラ自身のRadialCamera、2.RadialGlobalWarpSourceRegistry、3.SceneViewDriverProvider)
    /// と完全に一致させています。これを外すと、GPUが実際に描く位置とラベルの表示位置がずれます。
    /// </para>
    /// <para>
    /// ワープ後座標は<see cref="RadialSettings.TryMap"/>でCPU側からdouble精度で再現できるため、
    /// GPUのフレームバッファを読み戻す必要はありません。得られたワープ後のワールド座標を
    /// そのまま<see cref="Camera.WorldToViewportPoint(Vector3)"/>に渡してよいのは、
    /// <see cref="RadialGlobalRenderSystem"/>が上書きする<c>cullingMatrix</c>はCPU側の
    /// カリング判定専用でスクリーン投影に使われず、<c>projectionMatrix</c>の上書きはfar clip
    /// 面(depth/w)だけでx/y方向の投影項には影響しないためです。
    /// </para>
    /// </remarks>
    public static class ScreenLabelProjector
    {
        /// <summary>ワールド座標をカメラへ投影します。Radialカメラなら対数ワープ後の位置を使います。</summary>
        public static bool TryProject(Camera camera, double3 worldRenderPosition, out ScreenProjection result)
        {
            result = default;
            if (camera == null)
            {
                return false;
            }

            if (!TryResolveRenderPosition(camera, worldRenderPosition, out Vector3 renderPosition))
            {
                return false;
            }

            Vector3 viewport = camera.WorldToViewportPoint(renderPosition);
            bool visible = viewport.z > 0f &&
                viewport.x >= 0f && viewport.x <= 1f &&
                viewport.y >= 0f && viewport.y <= 1f;
            result = new ScreenProjection(visible, new Vector2(viewport.x, viewport.y));
            return true;
        }

        /// <summary>ビューポート正規化座標(左下原点)を、GUI座標系(左上原点)の矩形内の点へ変換します。</summary>
        public static Vector2 ToGuiPoint(Vector2 viewport01, Rect destinationRect)
        {
            float x = destinationRect.x + viewport01.x * destinationRect.width;
            float y = destinationRect.y + (1f - viewport01.y) * destinationRect.height;
            return new Vector2(x, y);
        }

        private static bool TryResolveRenderPosition(
            Camera camera, double3 worldRenderPosition, out Vector3 renderPosition)
        {
            RadialWarpSource source = ResolveWarpSource(camera);
            bool identity = !RadialGlobalRenderSystem.WarpEnabled || !source.HasDriver || camera.orthographic;
            if (identity)
            {
                renderPosition = ToVector3(worldRenderPosition);
                return true;
            }

            RadialCamera driver = source.Driver;
            RadialSettings settings = RadialSettings.FromDriver(driver);
            double3 center = ToDouble3(driver.transform.position);
            double3 relative = worldRenderPosition - center;
            if (!settings.TryMap(relative, out double3 mapped))
            {
                renderPosition = default;
                return false;
            }

            renderPosition = ToVector3(center + mapped);
            return true;
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.OnBeginCameraRendering"/>と同一の優先順位でワープ元を解決します。
        /// </summary>
        private static RadialWarpSource ResolveWarpSource(Camera camera)
        {
            RadialCamera ownDriver = camera.GetComponent<RadialCamera>();
            if (ownDriver != null && ownDriver.enabled)
            {
                return RadialWarpSource.Owner(ownDriver);
            }

            if (RadialGlobalWarpSourceRegistry.TryResolve(camera, out RadialWarpSource registered))
            {
                return registered;
            }

            return RadialGlobalRenderSystem.SceneViewDriverProvider != null
                ? RadialGlobalRenderSystem.SceneViewDriverProvider(camera)
                : RadialWarpSource.None;
        }

        private static double3 ToDouble3(Vector3 value) => new(value.x, value.y, value.z);

        private static Vector3 ToVector3(double3 value) =>
            new((float)value.x, (float)value.y, (float)value.z);
    }
}
