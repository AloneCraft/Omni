using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 地表(VG の地形)を持つ天体の、地面の高さの問い合わせ口。カメラ(<see cref="SolarSystemCameraController"/>)はこれだけを見て、
    /// 地形の天体では「地面からの高度」でズーム・速度・最低高度を決める。実装は Omni.SolarSystem.Surface(SolarSurfaceController)。
    /// 地形が使えない天体・地面がまだ届いていない所では、偽の値を返さず false / 上界を返す(未知の地形の中へ降りない)。
    /// </summary>
    public interface ISolarSurfaceProbe{
        /// <summary>body に地表の定義があり、着陸できるか(地形がまだ有効でなくてもよい)。</summary>
        bool CanLand(SolarBody body);
        /// <summary>body の地形が有効(描画の準備ができた)か。false の天体は従来どおり R×(1+最低高度の比) が下限。</summary>
        bool IsSurfaceBody(SolarBody body);
        /// <summary>
        /// 天体固定座標(Mesh ローカル: X=本初子午線、Y=北極、Z=東経90°)の単位方向 direction の地面の、天体中心からの距離(メートル)。
        /// 地面の高さがまだ分からなければ false と、地面が取りうる最大の半径(R + 標高の上界)を返す。
        /// </summary>
        bool TryGroundRadius(SolarBody body,Double3 direction,out double radius);
        /// <summary>地面に立つときの目の高さ(メートル)。ズームの下限。</summary>
        double EyeHeightMeters{get;}
        /// <summary>
        /// 地形が落ち着いているか(未取得・未生成の Cell が無い)。着陸の降下は、落ち着くまで進みを遅くする（読み込みが追いつくのを待つ）。
        /// 地形が有効でない天体は true。
        /// </summary>
        bool Settled{get;}
        /// <summary>地表に描く色の平均反射率(線形)。地面の近くの露出に使う（球の画像と地表の色で明るさの基準が違う天体があるため）。</summary>
        double MeanAlbedo(SolarBody body);
    }

    /// <summary>天体固定座標から Unity 座標(LogicalWorld の軸)への回転(倍精度)。地表の近くでカメラを天体と一緒に回すのに使う。</summary>
    public interface ISolarBodyFrames{
        Matrix3 BodyToWorld(SolarBody body);
    }
}
