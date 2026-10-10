using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 同じGameObjectのRendererまたはTerrainだけを、Radial Shaderのまま対数写像を恒等にして描画します。
    /// </summary>
    /// <remarks>
    /// URP本来のShader、Radial恒等、Radial対数を同じCamera・同じフレームで並べて比べる検証用です。
    /// 恒等のRendererは実Transformとnative Boundsで描くため、カリングはURPと同じ判定になります。
    /// Scene BRGのInstanceごとに恒等へ切り替える仕組みは無いため、Scene BRGの自動所有から常に外し、
    /// Legacy（RendererごとのMaterialPropertyBlock）経路で描きます。
    /// Terrainは非保存のpatchを作らず、Terrain本来の描画へ恒等の値を渡します。
    /// </remarks>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class RadialIdentityWarp : MonoBehaviour
    {
        /// <summary>
        /// Scene BRGが初期化時に登録する再構築要求です。Radial.RuntimeはScene BRGを参照できないため、
        /// 印の有効／無効をここから通知し、Scene BRGの自動所有から外す判定をやり直させます。
        /// </summary>
        internal static System.Action BatchRebuildRequest;

        /// <summary>有効な印を持つRendererかを返します。</summary>
        /// <param name="renderer">判定するRenderer。nullは対象外です。</param>
        public static bool IsApplied(Renderer renderer)
        {
            return renderer != null &&
                   renderer.TryGetComponent(out RadialIdentityWarp marker) &&
                   marker.isActiveAndEnabled;
        }

        /// <summary>有効な印を持つTerrainかを返します。</summary>
        /// <param name="terrain">判定するTerrain。nullは対象外です。</param>
        public static bool IsApplied(Terrain terrain)
        {
            return terrain != null &&
                   terrain.TryGetComponent(out RadialIdentityWarp marker) &&
                   marker.isActiveAndEnabled;
        }

        private void OnEnable()
        {
            RequestReevaluation();
        }

        private void OnDisable()
        {
            RequestReevaluation();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            RadialGlobalRenderSystem.MarkDirty();
        }
#endif

        private static void RequestReevaluation()
        {
            RadialGlobalRenderSystem.MarkDirty();
            BatchRebuildRequest?.Invoke();
        }
    }
}
