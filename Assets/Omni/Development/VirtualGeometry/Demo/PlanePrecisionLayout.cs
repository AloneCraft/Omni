using System;
using Unity.Mathematics;

namespace VirtualGeometry.Omni{
    /// <summary>2 枚の面。左が単純拡大の面、右が VG の面。</summary>
    public enum PlaneSide{Left=0,Right=1}

    /// <summary>
    /// 平面の精度シーンの幾何（倍精度）。2 枚の一辺 1000 km の面を、y=0 に、x 軸に沿って重ならないよう左右に並べる。
    /// 左 = 10 m の標準 Plane を 10^5 倍に拡大しただけの面（<c>RadialScaledPlane.shader</c>、分割しない）、右 = VG の面（<c>PlanarTerrainSource</c>）。
    /// 2 枚の内側の辺の間は <see cref="GapMeters"/>（ボールが 2 枚の間に立てる広さ）。ボールは半径 <see cref="BallRadius"/> の球で、面に食い込ませる量は
    /// 0.1 mm 単位の整数（<see cref="UnitMeters"/>）で指示する（正が面へめり込む向き）。
    /// </summary>
    public struct PlanePrecisionLayout{
        /// <summary>1 単位 = 0.1 mm。</summary>
        public const double UnitMeters=1e-4;
        /// <summary>ボールの半径（m）。CosmicScale のサッカーボールと同じ 0.11 m。</summary>
        public const double BallRadius=0.11;
        /// <summary>基準の Plane の一辺（m）。Unity の標準 Plane。</summary>
        public double BaseMeters;
        /// <summary>左の面の倍率 N（一辺 = BaseMeters × N）。</summary>
        public double ScaleLeft;
        /// <summary>右の VG の面の倍率 N（一辺 = BaseMeters × N）。</summary>
        public double ScaleRight;
        /// <summary>2 枚の内側の辺の間の広さ（m）。</summary>
        public double GapMeters;

        /// <summary>VG の Cell の目標の大きさ（m）。最大階層は Cell がこれ以下になる最小の階層。</summary>
        public const double TargetCellMeters=10;

        /// <summary>既定: 10 m の基準の面を 10^5 倍（一辺 1000 km）、2 枚の間は 1 m。</summary>
        public static PlanePrecisionLayout Default=>new PlanePrecisionLayout{BaseMeters=10,ScaleLeft=1e5,ScaleRight=1e5,GapMeters=1};

        public double FaceSize(PlaneSide side)=>this.BaseMeters*(side==PlaneSide.Left?this.ScaleLeft:this.ScaleRight);

        /// <summary>面の中心（y = 0）。内側の辺が x = ∓GapMeters/2 になるよう、一辺の半分だけ外へ。</summary>
        public double3 FaceCenter(PlaneSide side){
            double half=this.FaceSize(side)*0.5;
            double x=this.GapMeters*0.5+half;
            return new double3(side==PlaneSide.Left?-x:x,0,0);
        }

        /// <summary>面の、内側の辺の中点（ワールド）。格子と基準点をここに置く。</summary>
        public double3 InnerEdgeMidpoint(PlaneSide side){
            double3 center=this.FaceCenter(side);
            double half=this.FaceSize(side)*0.5;
            return new double3(center.x+(side==PlaneSide.Left?half:-half),0,0);
        }

        /// <summary>左の面（物体の倍率 N）の、内側の辺の中点の物体座標（メッシュの座標系。±BaseMeters/2）。格子の原点に使う。</summary>
        public double3 InnerEdgeInObject(PlaneSide side)=>new double3(side==PlaneSide.Left?this.BaseMeters*0.5:-this.BaseMeters*0.5,0,0);

        /// <summary>VG の面の、内側の辺の中点の惑星ローカル座標（面の中心が原点）。</summary>
        public double3 InnerEdgeLocal(PlaneSide side)=>this.InnerEdgeMidpoint(side)-this.FaceCenter(side);

        /// <summary>位置 x の下にある面（x &lt; 0 が左）。</summary>
        public static PlaneSide SideAt(double x)=>x<0?PlaneSide.Left:PlaneSide.Right;

        /// <summary>VG の面の最大階層: 一辺 ÷ 2^階層 が <see cref="TargetCellMeters"/> 以下になる最小の階層。</summary>
        public int VgMaximumLevel(int gpuMaximumLevel){
            double ratio=this.FaceSize(PlaneSide.Right)/TargetCellMeters;
            int level=(int)Math.Ceiling(Math.Log(ratio,2));
            return Math.Max(0,Math.Min(gpuMaximumLevel,level));
        }

        /// <summary>
        /// 食い込ませる量 embedUnits（0.1 mm 単位。正がめり込み）のときのボールの中心の高さ（面の高さ 0 に対して。m）。
        /// ボールの底は面から embed だけ下にある: 中心の高さ = 半径 − embed。
        /// </summary>
        public static double BallCenterHeight(long embedUnits)=>BallRadius-embedUnits*UnitMeters;

        /// <summary>ボールの底の高さ（面の高さ 0 に対して。m）。負が面の下。</summary>
        public static double BallBottomHeight(long embedUnits)=>-embedUnits*UnitMeters;
    }

    /// <summary>
    /// 画像でボールと面の境目を測るときの視点（望遠）。ボールと面の交線（水平な円）が見えるのは、食い込み e が r(1 − cos ψ) より大きいとき
    /// （ψ = 見下ろす角 θ + ボールの視半径 φ = asin(r / 距離)。距離が近いと φ が大きく、輪郭の下端が高くなって交線が隠れる）。
    /// そこで測定のときだけ、遠く（<see cref="Distance"/>）から狭い視野角（<see cref="Fov"/>）で撮り、φ を約 3° に抑える。
    /// 見下ろす角は、見える下限が食い込みの 3 割になる ψ = acos(1 − 0.3 e / r)（4° 〜 通常の見下ろしの角）から φ を引いた値。
    /// ボールは画面の高さの約 4 割の半径で写り、1 画素 ≈ 0.19 mm（2560×1440）。
    /// </summary>
    public static class PlaneMeasurementPose{
        /// <summary>測定の camera の、ボールの中心までの距離（m）。</summary>
        public const double Distance=2.1;
        /// <summary>測定の縦の視野角（度）。</summary>
        public const double Fov=7.5;
        /// <summary>画像で測れる食い込みの下限（0.1 mm 単位。10 = 1 mm）。これより小さいと、交線の円の半径（√(2 r e)）が数画素で、測定の誤差が指示の量を超える。</summary>
        public const long MinimumEmbedUnits=10;
        public const double MinimumPitch=0.5;
        public const double MinimumSightAngle=4;

        /// <summary>ボールの視半径 φ（度）。</summary>
        public static double HalfAngleDegrees=>Math.Asin(PlanePrecisionLayout.BallRadius/Distance)*180.0/Math.PI;

        public static double Pitch(long embedUnits,double maximumPitch){
            if(embedUnits<=0){return maximumPitch;}
            double e=embedUnits*PlanePrecisionLayout.UnitMeters;
            double cosine=Math.Max(-1,Math.Min(1,1-0.3*e/PlanePrecisionLayout.BallRadius));
            double sight=Math.Max(MinimumSightAngle,Math.Acos(cosine)*180.0/Math.PI);
            return Math.Max(MinimumPitch,Math.Min(maximumPitch,sight-HalfAngleDegrees));
        }

        /// <summary>見える下限（m）: 食い込みがこれより大きいと、交線の一部が見える（輪郭の下端 = ボールの中心 − r cos(θ + φ) より交線が高い）。</summary>
        public static double VisibilityThreshold(double pitchDegrees)=>PlanePrecisionLayout.BallRadius*(1-Math.Cos((pitchDegrees+HalfAngleDegrees)*Math.PI/180.0));
    }

    /// <summary>三人称の視点: ボールの中心を向き、後ろへ距離 distance、水平から pitch 度だけ見下ろす。ボールは常に画面の中央に出る。</summary>
    public static class PlaneThirdPerson{
        public static double3 CameraPosition(double3 ballCenter,double yawDegrees,double pitchDegrees,double distance){
            return ballCenter-DemoLogical.Forward(yawDegrees,pitchDegrees)*distance;
        }

        /// <summary>水平な移動: カメラの向き（yaw）に対する前後・左右。forwardAmount は前が正、rightAmount は右が正（m）。</summary>
        public static double3 HorizontalMove(double yawDegrees,double forwardAmount,double rightAmount){
            double y=yawDegrees*math.PI_DBL/180.0;
            double3 forward=new double3(math.sin(y),0,math.cos(y));
            return forward*forwardAmount+DemoLogical.Right(yawDegrees)*rightAmount;
        }
    }
}
