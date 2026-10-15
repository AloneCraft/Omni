using UnityEngine;
using Omni.Celestial;
using Omni.Localization;
using Omni.Logical;

namespace Omni.Saturn{
    /// <summary>
    /// Saturnリングの寸法（メートル）を保持するAuthoring assetです。
    /// <para>
    /// Galaxyは具体的なこの型ではなく <see cref="ISaturnRingDefinitionSource"/> 経由で
    /// <c>Resources/Omni/SaturnRingDefinition</c> を読み、リング寸法の唯一の正本として使います
    /// （<c>SaturnRingSnapshotProvider</c>）。Saturn Demo本体は削除済みで、このassetとそれを含む
    /// <c>Omni.Saturn.Runtime</c> アセンブリだけを残しています。
    /// </para>
    /// </summary>
    public sealed class SaturnRingDefinitionAsset:ScriptableObject,ISaturnRingDefinitionSource{
        [SerializeField]private string m_InnerRadiusMeters="74658000";
        [SerializeField]private string m_OuterRadiusMeters="136780000";
        [SerializeField]private string m_VerticalHalfHeightMeters="5000";

        /// <summary>
        /// 現在のAuthoring値から不変の物理Snapshotを検証付きで作成します。
        /// </summary>
        /// <param name="snapshot">成功時の不変リング物理Snapshot。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>内外縁と厚みが物理的に有効な場合はtrue。</returns>
        public bool TryCreateSnapshot(out SaturnRingSnapshot snapshot,out string error){
            snapshot=default;
            if(!Scalar.TryParse(this.m_InnerRadiusMeters,out Scalar inner)||
                !Scalar.TryParse(this.m_OuterRadiusMeters,out Scalar outer)||
                !Scalar.TryParse(this.m_VerticalHalfHeightMeters,out Scalar height)){
                error=OmniL10n.Tr("The Saturn ring fixed-point authoring values are invalid.");
                return false;
            }

            return SaturnRingSnapshot.TryCreate(inner,outer,height,out snapshot,out error);
        }
    }
}
