using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>1段分の配置（Logical の中心、半径、見た目の半径、姿勢）。</summary>
    public readonly struct CosmicPlacement{
        public readonly L.Vector3 Center;
        public readonly double Radius,VisualRadius;
        public readonly Q Rotation;
        public CosmicPlacement(L.Vector3 center,double radius,double visualRadius,Q rotation){this.Center=center;this.Radius=radius;this.VisualRadius=visualRadius;this.Rotation=rotation;}
    }

    /// <summary>
    /// 梯子の配置（純関数）。Logical の原点は天の川銀河の中心です。
    /// 比較の並び（Row）: 下端（天体の半径）を共通の基準線に揃え、左（−X）から小さい順に、見た目の半径の和の 1.15 倍の間隔で並べます。
    /// 平面 Z=0 に並ぶので、カメラ（−Z 側）から見て互いに重なりません。中心の間隔は倍精度で求め、Logical で順に足します
    /// （各段の差は自分の大きさ程度なので倍精度で十分、絶対位置は Logical の固定小数点で誤差なく積み上がります）。
    /// 入れ子（Map）: 赤経・赤緯・距離を、おとめ座銀河団とグレートアトラクターの方向が画面の面（XY）に来る座標系へ回して置きます。
    /// </summary>
    public sealed class CosmicLayout{
        /// <summary>隣どうしの中心の間隔 = (見た目の半径の和) × この値。</summary>
        public const double SpacingFactor=1.15;
        private readonly CosmicPlacement[] m_Placements;
        private readonly L.Vector3[] m_Markers;
        public static CosmicLayout Default=>s_Default??=new CosmicLayout();
        private static CosmicLayout s_Default;

        public CosmicLayout(){
            int count=CosmicCatalog.Count;
            this.m_Placements=new CosmicPlacement[count];
            var x=new L.Scalar[count];
            int anchor=CosmicCatalog.AnchorIndex;
            if(anchor<0){throw new InvalidOperationException("天の川（原点）が梯子にありません。");}
            // 比較の並び: X を左から積み上げ、天の川の X を後で引いて原点に合わせます。
            L.Scalar cursor=L.Scalar.Zero;int previous=-1;
            for(int i=0;i<count;i++){
                CosmicEntry entry=CosmicCatalog.All[i];
                if(entry.Phase!=CosmicPhase.Row){continue;}
                if(previous>=0){
                    double step=SpacingFactor*(CosmicCatalog.All[previous].VisualRadiusMeters+entry.VisualRadiusMeters);
                    if(!L.Scalar.TryAdd(cursor,CosmicMath.Number(step),out cursor)){throw new ArithmeticException("並びの位置が範囲外です。");}
                }
                x[i]=cursor;previous=i;
            }
            L.Scalar anchorX=x[anchor];
            L.Scalar anchorRadius=CosmicMath.Number(CosmicCatalog.All[anchor].RadiusMeters);
            CosmicVector[] basis=MapBasis();
            for(int i=0;i<count;i++){
                CosmicEntry entry=CosmicCatalog.All[i];
                double radius=entry.RadiusMeters;
                L.Vector3 center;
                if(entry.Phase==CosmicPhase.Row){
                    if(!L.Scalar.TrySubtract(x[i],anchorX,out L.Scalar cx)){throw new ArithmeticException("並びの位置が範囲外です。");}
                    // 下端を揃える: 中心の高さ = 自分の半径 − 天の川の半径（天の川の中心が原点）。
                    if(!L.Scalar.TrySubtract(CosmicMath.Number(radius),anchorRadius,out L.Scalar cy)){throw new ArithmeticException("並びの高さが範囲外です。");}
                    center=new L.Vector3(cx,cy,L.Scalar.Zero);
                }else{
                    center=CosmicMath.Vector(MapPosition(entry.RaHours,entry.DecDegrees,entry.DistanceLightYears,basis));
                }
                this.m_Placements[i]=new CosmicPlacement(center,radius,entry.VisualRadiusMeters,OrientationOf(entry));
            }
            this.m_Markers=new L.Vector3[CosmicMapMarker.All.Length];
            for(int i=0;i<this.m_Markers.Length;i++){
                CosmicMapMarker marker=CosmicMapMarker.All[i];
                this.m_Markers[i]=CosmicMath.Vector(MapPosition(marker.RaHours,marker.DecDegrees,marker.DistanceLightYears,basis));
            }
        }

        public CosmicPlacement this[int index]=>this.m_Placements[index];
        public int Count=>this.m_Placements.Length;
        public L.Vector3 Marker(int index)=>this.m_Markers[index];

        /// <summary>
        /// 天体ごとの姿勢（見せ方として決めた傾き）。惑星は自転軸の傾き、ブラックホールは円盤の見え方、銀河は円盤の傾き。
        /// 自転や流れは姿勢を毎フレーム書き換えず、シェーダーが時間で描きます（Logical の書き込みは静止）。
        /// </summary>
        public static Q OrientationOf(CosmicEntry entry){
            switch(entry.Id){
                case "Earth":return Q.Euler(0,0,23.44f);
                case "Neptune":return Q.Euler(0,0,28.3f);
                case "Jupiter":return Q.Euler(0,0,3.1f);
                case "Sun":return Q.Euler(0,0,7.25f);
                // ブラックホール: 円盤（物体の XZ 面）をほぼ真横から（重力レンズで円盤の裏側が上下に見える角度）。
                case "SgrA":return Q.Euler(-58,0,0);
                case "M87":return Q.Euler(-73,0,0);
                case "CygnusA":return Q.Euler(-14,0,8);
                case "OJ287":return Q.Euler(-10,0,-6);
                case "TON618":return Q.Euler(-9,0,4);
                case "MilkyWay":return Q.Euler(-55,0,12);
                case "Malin1":return Q.Euler(-62,0,-20);
                case "LMC":return Q.Euler(-35,0,10);
                case "Barnard":return Q.Euler(-20,0,40);
                case "IC1101":return Q.Euler(0,0,35);
                case "Alcyoneus":return Q.Euler(0,0,-28);
                case "Ring":return Q.Euler(-80,0,0);
                case "Helix":return Q.Euler(-70,0,15);
                case "CatsEye":return Q.Euler(-20,0,25);
                default:return Q.identity;
            }
        }

        /// <summary>
        /// 入れ子の座標系の基底（赤道座標の単位ベクトルを Logical の XYZ へ写す行）。X = おとめ座銀河団の方向、
        /// Z = おとめ座銀河団とグレートアトラクター（じょうぎ座銀河団）の方向が張る面の法線。両者が画面の面に並びます。
        /// </summary>
        public static CosmicVector[] MapBasis(){
            CosmicVector virgo=Equatorial(12.45,12.72),norma=Equatorial(16.25,-60.9);
            CosmicVector e1=virgo.Normalized;
            CosmicVector e3=CosmicVector.Cross(virgo,norma).Normalized;
            CosmicVector e2=CosmicVector.Cross(e3,e1).Normalized;
            return new[]{e1,e2,e3};
        }

        public static CosmicVector Equatorial(double raHours,double decDegrees){
            double ra=raHours*Math.PI/12,dec=decDegrees*Math.PI/180;
            return new CosmicVector(Math.Cos(dec)*Math.Cos(ra),Math.Cos(dec)*Math.Sin(ra),Math.Sin(dec));
        }

        public static CosmicVector MapPosition(double raHours,double decDegrees,double distanceLightYears,CosmicVector[] basis){
            if(distanceLightYears<=0){return CosmicVector.Zero;}
            CosmicVector d=Equatorial(raHours,decDegrees);
            var local=new CosmicVector(CosmicVector.Dot(d,basis[0]),CosmicVector.Dot(d,basis[1]),CosmicVector.Dot(d,basis[2]));
            return local*(distanceLightYears*CosmicCatalog.LightYearMeters);
        }
    }
}
