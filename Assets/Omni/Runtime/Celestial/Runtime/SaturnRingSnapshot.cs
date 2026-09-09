using System;
using System.Globalization;
using Omni.Logical;

namespace Omni.Celestial{
    /// <summary>
    /// Saturnリングの物理寸法だけを表す、Unity Objectを含まない不変値です。
    /// Authoringの唯一の正本は、<see cref="ISaturnRingDefinitionSource"/>を実装する
    /// 既存のSaturnRingDefinitionAssetです。Galaxyはその型に依存せず、この値だけを読みます。
    /// </summary>
    public readonly struct SaturnRingSnapshot{
        /// <summary>リング内縁半径（メートル）のCPU側固定精度値です。</summary>
        public readonly Scalar InnerRadius;

        /// <summary>リング外縁半径（メートル）のCPU側固定精度値です。</summary>
        public readonly Scalar OuterRadius;

        /// <summary>リング平面からの最大高さ（メートル）のCPU側固定精度値です。</summary>
        public readonly Scalar VerticalHalfHeight;

        /// <summary>互換・表示境界用の内縁半径（m）です。</summary>
        public double InnerRadiusMeters => ToDouble(this.InnerRadius);

        /// <summary>互換・表示境界用の外縁半径（m）です。</summary>
        public double OuterRadiusMeters => ToDouble(this.OuterRadius);

        /// <summary>互換・表示境界用の最大高さ（m）です。</summary>
        public double VerticalHalfHeightMeters => ToDouble(this.VerticalHalfHeight);

        /// <summary>
        /// 検証済みのリング物理値を構築します。
        /// </summary>
        /// <param name="innerRadiusMeters">内縁半径（m）。</param>
        /// <param name="outerRadiusMeters">外縁半径（m）。</param>
        /// <param name="verticalHalfHeightMeters">平面からの最大高さ（m）。</param>
        private SaturnRingSnapshot(Scalar innerRadius,Scalar outerRadius,Scalar verticalHalfHeight){
            this.InnerRadius=innerRadius;
            this.OuterRadius=outerRadius;
            this.VerticalHalfHeight=verticalHalfHeight;
        }

        /// <summary>物理寸法が有限かつ内外縁の順序を満たす場合はtrueです。</summary>
        public bool IsDefined{
            get{
                return this.InnerRadius>Scalar.Zero&&
                    this.OuterRadius>this.InnerRadius&&
                    this.VerticalHalfHeight>=Scalar.Zero;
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
            if(!TryParseScalar(innerRadiusMeters,out Scalar innerRadius)||
                !TryParseScalar(outerRadiusMeters,out Scalar outerRadius)||
                !TryParseScalar(verticalHalfHeightMeters,out Scalar verticalHalfHeight)){
                error="リング寸法を固定小数点値へ変換できません。";
                return false;
            }

            return TryCreate(innerRadius,outerRadius,verticalHalfHeight,out snapshot,out error);
        }

        /// <summary>固定精度の物理寸法を検証し、成功時だけSnapshotを作成します。</summary>
        public static bool TryCreate(Scalar innerRadius,Scalar outerRadius,Scalar verticalHalfHeight,out SaturnRingSnapshot snapshot,out string error){
            snapshot=default;
            error=string.Empty;
            if(innerRadius<=Scalar.Zero){
                error="リング内縁半径は有限の正数である必要があります。";
                return false;
            }

            if(outerRadius<=innerRadius){
                error="リング外縁半径は内縁より大きい有限値である必要があります。";
                return false;
            }

            if(verticalHalfHeight<Scalar.Zero){
                error="リングの最大高さは有限の0以上である必要があります。";
                return false;
            }

            snapshot=new SaturnRingSnapshot(innerRadius,outerRadius,verticalHalfHeight);
            return true;
        }

        private static bool TryParseScalar(double value,out Scalar result){
            result=Scalar.Zero;
            return double.IsFinite(value)&&Scalar.TryParse(
                value.ToString("R",CultureInfo.InvariantCulture),
                out result);
        }

        private static double ToDouble(Scalar value){
            return double.TryParse(
                value.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double result)?result:0.0;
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
