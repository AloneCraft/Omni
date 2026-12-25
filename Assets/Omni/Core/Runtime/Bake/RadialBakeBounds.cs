using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// Rendererの現在の姿勢とMeshから、ベイクと同じ方法でLogicalワールドAABBを求めます。
    /// ベイクする側と、ベイクが今も正しいかを確かめる側が、同じ計算を使うための共通部品です。
    /// </summary>
    internal static class RadialBakeBounds
    {
        /// <summary>Rendererの現在のLogicalワールドAABBを求めます。求められなければfalseです。</summary>
        internal static bool TryResolve(Renderer renderer, out Omni.Logical.Aabb bounds)
        {
            bounds = default;
            return renderer != null &&
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) &&
                TryResolve(renderer, in pose, out bounds);
        }

        /// <summary>解決済みの姿勢を使って、RendererのLogicalワールドAABBを求めます。</summary>
        internal static bool TryResolve(
            Renderer renderer, in Omni.Logical.RenderPose pose, out Omni.Logical.Aabb bounds)
        {
            // ordinary MeshRendererのlocalBoundsはfast-pathが一時的なfail-open値へ広げる場合がある。
            // 描画派生状態でなくMesh assetの正本Boundsを読み、MPB/localBoundsを変更しない。
            Bounds sourceLocalBounds = renderer.localBounds;
            if (renderer is MeshRenderer &&
                renderer.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
            {
                sourceLocalBounds = filter.sharedMesh.bounds;
            }

            return pose.TryGetWorldAabb(sourceLocalBounds, out bounds);
        }
    }
}
