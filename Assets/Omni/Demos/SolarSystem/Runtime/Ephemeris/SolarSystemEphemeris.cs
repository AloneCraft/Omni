using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>ある時刻の全天体の位置と姿勢。配列の添字は <see cref="SolarBody"/> です。</summary>
    public sealed class SolarSystemFrame{
        /// <summary>J2000.0 TT からの経過秒。</summary>
        public double TtSeconds;
        /// <summary>日心の J2000 黄道位置（メートル、右手系）。太陽は原点。</summary>
        public readonly Double3[] EclipticPositionMeters=new Double3[SolarBodies.Count];
        /// <summary>天体固定座標から J2000 黄道座標への回転。</summary>
        public readonly Matrix3[] BodyToEcliptic=new Matrix3[SolarBodies.Count];
        /// <summary>月の地心位置（J2000 黄道、メートル）。地球の Logical 位置へ足して月を置くのに使います。</summary>
        public Double3 MoonGeocentricMeters;
        /// <summary>
        /// 衛星（月を含む）の親の天体の中心から見た位置（J2000 黄道、メートル）。親の Logical 位置へ足して衛星を置くので、
        /// 親と衛星の相対位置は巨大な日心座標の丸めを受けません。惑星・太陽は 0。
        /// </summary>
        public readonly Double3[] ParentRelativeEclipticMeters=new Double3[SolarBodies.Count];
        /// <summary>地球月系の重心の日心位置（J2000 黄道、メートル）。</summary>
        public Double3 EarthMoonBarycenterMeters;

        /// <summary>Unity 座標（左手系、Y=黄道北、X=春分点、Z=黄経90°）での日心位置（メートル）。</summary>
        public Double3 UnityPosition(SolarBody body)=>this.EclipticPositionMeters[(int)body].SwapYZ;
        /// <summary>
        /// 天体の Mesh ローカル座標（X=本初子午線、Y=北極、Z=東経90°）から Unity 座標への回転。
        /// Mesh ローカルは天体固定座標の y と z を入れ替えたものなので、黄道の回転を入れ替えで挟みます。
        /// </summary>
        public Matrix3 UnityRotation(SolarBody body)=>this.BodyToEcliptic[(int)body].SwapYZConjugated;
    }

    /// <summary>
    /// SolarSystem デモの暦。惑星は Standish Table 1、月は JPL 平均要素、姿勢は IAU WGCCRE 2015 で評価します。
    /// 地球 = 地球月系の重心 − 月の地心ベクトル × μ（μ = 月質量 /（地球質量 + 月質量））。
    /// 計算は倍精度で行い、表示側は評価直後に Logical 座標へ変換します（30 AU で倍精度の刻みは約 1 mm）。
    /// </summary>
    public static class SolarSystemEphemeris{
        /// <summary>DE440 の GM 比 GM_Moon/GM_Earth = 0.0123000371 から求めた μ。テストと既定値に使います。</summary>
        public const double DefaultMoonMassFraction=0.0123000371/1.0123000371;

        internal static IauRotationModel Rotation(SolarBody body)=>IauRotationTable.Models[(int)body];

        /// <summary>三軸半径（メートル、IAU/NAIF pck00011）。</summary>
        public static Double3 RadiiMeters(SolarBody body)=>Rotation(body).RadiiMeters;

        /// <summary>
        /// 軌道線用の楕円（黄道座標、メートル）。惑星は日心（地球は地球月系の重心の軌道）、月は地心。太陽は軌道を持ちません。
        /// </summary>
        public static OrbitEllipse Orbit(SolarBody body,double ttSeconds){
            if(body==SolarBody.Sun){throw new ArgumentOutOfRangeException(nameof(body));}
            if(body==SolarBody.Moon){return MoonEphemeris.Orbit(SolarTime.Days(ttSeconds));}
            if(body==SolarBody.Charon){
                // 冥王星の中心まわりの円軌道。位置と速度（中心差分）から接触楕円を求めます（衛星と同じ）。
                double step=60.0;
                Double3 position=CharonRelative(ttSeconds);
                Double3 velocity=(CharonRelative(ttSeconds+step)-CharonRelative(ttSeconds-step))*(1.0/(2*step));
                return OrbitEllipse.FromState(position,velocity,BodyGm.SystemGmM3PerS2(SolarBody.Charon));
            }
            if(SolarBodies.IsSatellite(body)){return SatelliteEphemeris.Orbit(body,SolarTime.Days(ttSeconds));}
            if(SolarBodies.IsDwarf(body)){return DwarfEphemeris.HeliocentricOrbit(DwarfEphemeris.Row(body),ttSeconds);}
            PlanetEphemeris.TryGetRow(body,out StandishBody row);
            return PlanetEphemeris.Orbit(row,SolarTime.JulianCenturies(ttSeconds));
        }

        /// <summary>全天体の位置と姿勢を評価して frame へ書き込みます。</summary>
        public static void Evaluate(double ttSeconds,double moonMassFraction,SolarSystemFrame frame){
            if(frame==null){throw new ArgumentNullException(nameof(frame));}
            if(double.IsNaN(ttSeconds)||double.IsInfinity(ttSeconds)){throw new ArgumentOutOfRangeException(nameof(ttSeconds));}
            if(!(moonMassFraction>0&&moonMassFraction<0.1)){throw new ArgumentOutOfRangeException(nameof(moonMassFraction));}
            double centuries=SolarTime.JulianCenturies(ttSeconds);
            frame.TtSeconds=ttSeconds;
            frame.EclipticPositionMeters[(int)SolarBody.Sun]=Double3.Zero;
            foreach(SolarBody body in SolarBodies.Primary){
                if(PlanetEphemeris.TryGetRow(body,out StandishBody row)){
                    frame.EclipticPositionMeters[(int)body]=PlanetEphemeris.HeliocentricPosition(row,centuries);
                }
            }
            Double3 barycenter=PlanetEphemeris.HeliocentricPosition(StandishBody.EarthMoonBarycenter,centuries);
            Double3 moon=MoonEphemeris.GeocentricPosition(SolarTime.Days(ttSeconds));
            Double3 earth=barycenter-moon*moonMassFraction;
            frame.EarthMoonBarycenterMeters=barycenter;
            frame.MoonGeocentricMeters=moon;
            frame.EclipticPositionMeters[(int)SolarBody.Earth]=earth;
            frame.EclipticPositionMeters[(int)SolarBody.Moon]=earth+moon;
            frame.ParentRelativeEclipticMeters[(int)SolarBody.Moon]=moon;
            double days=SolarTime.Days(ttSeconds);
            foreach(SolarBody satellite in SolarBodies.Satellites){
                Double3 relative=SatelliteEphemeris.PlanetocentricPosition(satellite,days);
                frame.ParentRelativeEclipticMeters[(int)satellite]=relative;
                frame.EclipticPositionMeters[(int)satellite]=frame.EclipticPositionMeters[(int)SolarBodies.Parent(satellite)]+relative;
            }
            foreach(SolarBody body in SolarBodies.All){
                frame.BodyToEcliptic[(int)body]=Rotation(body).BodyToEcliptic(ttSeconds);
            }
            // 準惑星。ケレスは日心位置。冥王星とカロンは重心のまわり: 冥王星 = 重心 − μ·r、カロン = 冥王星 + r（r は冥王星から見たカロン、
            // 冥王星の経度 0° の方向。地球と月と同じ扱い）。
            frame.EclipticPositionMeters[(int)SolarBody.Ceres]=DwarfEphemeris.HeliocentricPosition(DwarfEphemeris.CeresRow,ttSeconds);
            Double3 plutoBarycenter=DwarfEphemeris.HeliocentricPosition(DwarfEphemeris.PlutoBarycenterRow,ttSeconds);
            Double3 charon=DwarfEphemeris.CharonRelativePosition(frame.BodyToEcliptic[(int)SolarBody.Pluto]);
            Double3 pluto=plutoBarycenter-charon*DwarfEphemeris.CharonMassFraction;
            frame.EclipticPositionMeters[(int)SolarBody.Pluto]=pluto;
            frame.EclipticPositionMeters[(int)SolarBody.Charon]=pluto+charon;
            frame.ParentRelativeEclipticMeters[(int)SolarBody.Charon]=charon;
        }

        /// <summary>冥王星の中心から見たカロンの位置（J2000 黄道、メートル）。軌道線と速度の計算に使います。</summary>
        private static Double3 CharonRelative(double ttSeconds)=>DwarfEphemeris.CharonRelativePosition(Rotation(SolarBody.Pluto).BodyToEcliptic(ttSeconds));
    }
}
