using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 比較Sceneの列の印です。保存するSceneは全ての列で元（URP）のMaterialを参照し、
    /// Radialの列だけを撮影や確認の間に比較スコープ（<c>RadialComparisonScope</c>）がRadial版へ差し替えます。
    /// </summary>
    /// <remarks>
    /// 列は名前ではなくこの印で探します。印を持つSceneは全体の標準／対数の切替の対象外で、比較スコープで表示します
    /// （URPの列を常にURP原本で描くため）。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class RadialComparisonColumn : MonoBehaviour
    {
        /// <summary>列の種類です。</summary>
        public enum ColumnKind
        {
            /// <summary>URP原本のShaderで描く列です。</summary>
            Urp = 0,

            /// <summary>Radial版のShaderを恒等の写像で描く列です（<c>RadialIdentityWarp</c>を併用）。</summary>
            RadialIdentity = 1,

            /// <summary>Radial版のShaderを対数の写像で描く列です。</summary>
            RadialLog = 2,

            /// <summary>Radial版のShaderを対数の写像とScene BRGで描く列です。</summary>
            RadialLogBrg = 3,
        }

        [SerializeField] private ColumnKind m_Kind;

        /// <summary>列の種類です。</summary>
        public ColumnKind Kind => m_Kind;

        /// <summary>撮影や確認の間にRadial版のMaterialへ差し替える列ならtrueです。</summary>
        public bool UsesRadialMaterials => m_Kind != ColumnKind.Urp;

        /// <summary>Sceneを組み立てるときに列の種類を設定します。</summary>
        public void Configure(ColumnKind kind)
        {
            m_Kind = kind;
        }
    }
}
