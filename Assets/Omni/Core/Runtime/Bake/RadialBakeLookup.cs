using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Bake
{
    /// <summary>
    /// シーンから <see cref="RadialBakeBinding"/> を探す共通ヘルパーです。
    /// <c>RadialCullingSystem</c>（第2層カリング）と <c>RadialFarFieldCache</c>（遠景キャッシュ）の
    /// 両方が同じ探索ロジックを必要とするため、ここに切り出します。
    /// </summary>
    public static class RadialBakeLookup
    {
        /// <summary>
        /// シーンのルートGameObject群から <see cref="RadialBakeBinding"/> を探します。
        /// ベイクデータ（<see cref="RadialBakeBinding.Data"/>）を持たないものは見つからなかった扱いにします。
        /// </summary>
        public static bool TryFindBinding(Scene scene, out RadialBakeBinding binding)
        {
            binding = null;
            if (!scene.isLoaded)
                return false;

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                binding = roots[i].GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null)
                    break;
            }

            return binding != null && binding.Data != null;
        }
    }
}
