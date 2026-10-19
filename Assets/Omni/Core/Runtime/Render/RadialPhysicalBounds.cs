using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Rendererの物理（Radialで圧縮する前）のworld Boundsを返します。
    /// Radial有効中の <see cref="Renderer.bounds"/> は、描画するCameraごとに <see cref="RadialRendererBoundsRegistry"/> が
    /// カリング用の保守Boundsへ書き換えるため、物理の位置関係（交差、包含、可視判定、画面上の大きさ）には使えません。
    /// 直前に描いたCamera次第で物理から離れた値になります。
    /// </summary>
    public static class RadialPhysicalBounds
    {
        /// <summary>元Meshのboundsを、Transformのlocal-to-worldで変換した物理のBoundsです。</summary>
        public static Bounds Transform(Matrix4x4 localToWorld, Bounds local)
        {
            Vector3 min = local.min;
            Vector3 max = local.max;
            Bounds world = new Bounds(localToWorld.MultiplyPoint3x4(min), Vector3.zero);
            for (int corner = 1; corner < 8; corner++)
            {
                world.Encapsulate(localToWorld.MultiplyPoint3x4(new Vector3(
                    (corner & 1) != 0 ? max.x : min.x,
                    (corner & 2) != 0 ? max.y : min.y,
                    (corner & 4) != 0 ? max.z : min.z)));
            }

            return world;
        }

        /// <summary>
        /// MeshFilterまたはSkinnedMeshRendererを持つRendererは、元Meshのboundsから物理のBoundsを作ります。
        /// それ以外（Particleなど）は元のMeshが無いので、<see cref="Renderer.bounds"/> をそのまま返し、false を返します
        /// （この値は物理とは限りません）。
        /// </summary>
        public static bool TryGet(Renderer renderer, out Bounds bounds)
        {
            bounds = default;
            if (renderer == null)
            {
                return false;
            }

            Mesh mesh = null;
            if (renderer is SkinnedMeshRenderer skinned)
            {
                mesh = skinned.sharedMesh;
            }
            else if (renderer.TryGetComponent(out MeshFilter filter))
            {
                mesh = filter.sharedMesh;
            }

            if (mesh == null)
            {
                bounds = renderer.bounds;
                return false;
            }

            bounds = Transform(renderer.transform.localToWorldMatrix, mesh.bounds);
            return true;
        }
    }
}
