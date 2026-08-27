using System;

namespace Omni.Celestial{
    /// <summary>
    /// Saturnリングの物理寸法だけを表す、Unity Objectを含まない不変値です。
    /// Authoringの唯一の正本は、<see cref="ISaturnRingDefinitionSource"/>を実装する
    /// 既存のSaturnRingDefinitionAssetです。Galaxyはその型に依存せず、この値だけを読みます。
    /// </summary>
    public readonly struct SaturnRingSnapshot{
        /// <summary>リング内縁半径（メートル）です。</summary>
        public readonly double InnerRadiusMeters;

        /// <summary>リング外縁半径（メートル）です。</summary>
        public readonly double OuterRadiusMeters;

        /// <summary>リング平面からの最大高さ（メートル）です。</summary>
        public readonly double VerticalHalfHeightMeters;

        /// <summary>
        /// 検証済みのリング物理値を構築します。
        /// </summary>
        /// <param name="innerRadiusMeters">内縁半径（m）。</param>
        /// <param name="outerRadiusMeters">外縁半径（m）。</param>
        /// <param name="verticalHalfHeightMeters">平面からの最大高さ（m）。</param>
        private SaturnRingSnapshot(double innerRadiusMeters,double outerRadiusMeters,double verticalHalfHeightMeters){
            this.InnerRadiusMeters=innerRadiusMeters;
            this.OuterRadiusMeters=outerRadiusMeters;
            this.VerticalHalfHeightMeters=verticalHalfHeightMeters;
        }

        /// <summary>物理寸法が有限かつ内外縁の順序を満たす場合はtrueです。</summary>
        public bool IsDefined{
            get{
                return IsFinite(this.InnerRadiusMeters)&&
                    IsFinite(this.OuterRadiusMeters)&&
                    IsFinite(this.VerticalHalfHeightMeters)&&
                    this.InnerRadiusMeters>0.0&&
                    this.OuterRadiusMeters>this.InnerRadiusMeters&&
                    this.VerticalHalfHeightMeters>=0.0;
            }
        }

        /// <summary>
        /// 物理寸法を検証し、成功時だけSnapshotを作成します。
        /// </summary>
        /// <param name="innerRadiusMeters">内縁半径（m）。</param>
        /// <param name="outerRadiusMeters">外縁半径（m）。</param>
        /// <param name="verticalHalfHeightMeters">平面からの最大高さ（m）。</param>
        /// <param name="snapshot">成功時の不変Snapshot。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>物理寸法が有効な場合はtrue。</returns>
        public static bool TryCreate(double innerRadiusMeters,double outerRadiusMeters,double verticalHalfHeightMeters,out SaturnRingSnapshot snapshot,out string error){
            snapshot=default;
            error=string.Empty;
            if(!IsFinite(innerRadiusMeters)||innerRadiusMeters<=0.0){
                error="リング内縁半径は有限の正数である必要があります。";
                return false;
            }

            if(!IsFinite(outerRadiusMeters)||outerRadiusMeters<=innerRadiusMeters){
                error="リング外縁半径は内縁より大きい有限値である必要があります。";
                return false;
            }

            if(!IsFinite(verticalHalfHeightMeters)||verticalHalfHeightMeters<0.0){
                error="リングの最大高さは有限の0以上である必要があります。";
                return false;
            }

            snapshot=new SaturnRingSnapshot(innerRadiusMeters,outerRadiusMeters,verticalHalfHeightMeters);
            return true;
        }

        private static bool IsFinite(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }
    }

    /// <summary>
    /// Saturn RuntimeのAuthoring assetをCelestial層へ中立的に公開する境界です。
    /// Galaxyは具体的なSaturn型ではなく、このinterface経由で不変物理Snapshotを取得します。
    /// </summary>
    public interface ISaturnRingDefinitionSource{
        /// <summary>
        /// 現在のAuthoring値から物理Snapshotを検証付きで作成します。
        /// </summary>
        /// <param name="snapshot">成功時の物理Snapshot。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>物理寸法が有効な場合はtrue。</returns>
        bool TryCreateSnapshot(out SaturnRingSnapshot snapshot,out string error);
    }
}
