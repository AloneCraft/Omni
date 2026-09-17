using System;
using UnityEngine;
using Omni.Celestial;
using Omni.Localization;
using Omni.Logical;
using Omni.Units;
using System.Globalization;

namespace Omni.Saturn{
    /// <summary>
    /// SaturnリングのAuthoring値を保持し、実行時に不変な<see cref="SaturnRingDefinition"/>へ変換します。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Demo</c> が参照する
    /// <see cref="SaturnDemoDefinitionAsset"/>から利用します。Meshの表示倍率ではなく、ここに
    /// 実メートル値を保持するため、セル窓と軌道評価の唯一の正本になります。
    /// </para>
    /// </summary>
    [CreateAssetMenu(fileName="SaturnRingDefinition",menuName="Omni/Saturn/Ring Definition")]
    public sealed class SaturnRingDefinitionAsset:ScriptableObject,ISaturnRingDefinitionSource{
        [SerializeField]private string m_InnerRadiusMeters="74658000";
        [SerializeField]private string m_OuterRadiusMeters="136780000";
        [SerializeField]private string m_VerticalHalfHeightMeters="5000";
        [SerializeField]private int m_AngularCellCount=2048;
        [SerializeField]private int m_SectorCount=1024;
        [SerializeField]private string m_MaximumAngularVelocityRadiansPerSecond="0.000325";

        /// <summary>リング内縁半径（m）です。</summary>
        public double InnerRadiusMeters{
            get{
                return ParseDouble(this.m_InnerRadiusMeters);
            }
        }

        /// <summary>リング外縁半径（m）です。</summary>
        public double OuterRadiusMeters{
            get{
                return ParseDouble(this.m_OuterRadiusMeters);
            }
        }

        /// <summary>リング平面からの最大高さ（m）です。</summary>
        public double VerticalHalfHeightMeters{
            get{
                return ParseDouble(this.m_VerticalHalfHeightMeters);
            }
        }

        /// <summary>時間窓セルに使う角度セル数です。</summary>
        public int AngularCellCount{
            get{
                return this.m_AngularCellCount;
            }
        }

        /// <summary>生成位相のsector数です。</summary>
        public int SectorCount{
            get{
                return this.m_SectorCount;
            }
        }

        /// <summary>時間窓の安全性を導く最大角速度（rad/mission秒）です。</summary>
        public double MaximumAngularVelocityRadiansPerSecond{
            get{
                return ParseDouble(this.m_MaximumAngularVelocityRadiansPerSecond);
            }
        }

        /// <summary>
        /// GalaxyなどSaturn Runtimeに依存しない利用者へ、同じAuthoring値の物理Snapshotを公開します。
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

        /// <summary>
        /// Authoring値を検証して不変のCore定義へ変換します。
        /// </summary>
        /// <param name="definition">成功時のリング定義。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>変換に成功した場合はtrue。</returns>
        public bool TryCreateCoreDefinition(out SaturnRingDefinition definition,out string error){
            definition=default;
            if(!Scalar.TryParse(this.m_InnerRadiusMeters,out Scalar inner)||
                !Scalar.TryParse(this.m_OuterRadiusMeters,out Scalar outer)||
                !Scalar.TryParse(this.m_VerticalHalfHeightMeters,out Scalar height)||
                !AngularVelocity.TryFromRadiansPerSecond(
                    this.m_MaximumAngularVelocityRadiansPerSecond,
                    out AngularVelocity maximumVelocity)){
                error=OmniL10n.Tr("The Saturn ring fixed-point authoring values are invalid.");
                return false;
            }

            error=string.Empty;
            try{
                definition=new SaturnRingDefinition(
                    inner,
                    outer,
                    height,
                    this.m_AngularCellCount,
                    this.m_SectorCount,
                    maximumVelocity);
                return true;
            }catch(ArgumentException exception){
                error=OmniL10n.Tr("The Saturn ring definition is invalid: {0}",exception.Message);
                return false;
            }
        }

        /// <summary>
        /// Saturn Scene BuilderとEditModeテストが、すべてのリングAuthoring値を原子的に設定します。
        /// </summary>
        /// <param name="innerRadiusMeters">リング内縁半径（m）。</param>
        /// <param name="outerRadiusMeters">リング外縁半径（m）。</param>
        /// <param name="verticalHalfHeightMeters">平面からの最大高さ（m）。</param>
        /// <param name="angularCellCount">角度セル数。</param>
        /// <param name="sectorCount">位相sector数。</param>
        /// <param name="maximumAngularVelocityRadiansPerSecond">最大角速度（rad/mission秒）。</param>
        public void ConfigureForEditor(double innerRadiusMeters,double outerRadiusMeters,double verticalHalfHeightMeters,int angularCellCount,int sectorCount,double maximumAngularVelocityRadiansPerSecond){
            this.m_InnerRadiusMeters=innerRadiusMeters.ToString("R",CultureInfo.InvariantCulture);
            this.m_OuterRadiusMeters=outerRadiusMeters.ToString("R",CultureInfo.InvariantCulture);
            this.m_VerticalHalfHeightMeters=verticalHalfHeightMeters.ToString("R",CultureInfo.InvariantCulture);
            this.m_AngularCellCount=angularCellCount;
            this.m_SectorCount=sectorCount;
            this.m_MaximumAngularVelocityRadiansPerSecond=
                maximumAngularVelocityRadiansPerSecond.ToString("R",CultureInfo.InvariantCulture);
        }

        private static double ParseDouble(string text){
            return double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value)?value:0.0;
        }
    }
}
