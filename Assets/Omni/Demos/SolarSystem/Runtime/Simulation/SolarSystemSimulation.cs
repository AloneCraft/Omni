using System;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>
    /// 暦の1時刻分を Logical 座標（Unity 軸、メートル、太陽中心）の天体位置と姿勢へ変換します。
    /// 月は地球の Logical 位置へ地心ベクトルを足して置くので、地球と月の相対位置は巨大な日心座標の丸めを受けません。
    /// SolarSystemDirector（Play 中）と SolarSystemSceneBuilder（Scene 保存時の初期姿勢）が同じ経路で使います。
    /// </summary>
    public sealed class SolarSystemSimulation{
        private readonly SolarSystemFrame m_Frame=new SolarSystemFrame();
        private readonly L.Vector3[] m_Positions=new L.Vector3[SolarBodies.Count];
        private readonly L.Quaternion[] m_Rotations=new L.Quaternion[SolarBodies.Count];
        private readonly double m_MoonMassFraction;

        /// <param name="moonMassFraction">月質量 /（地球質量 + 月質量）。共有カタログの質量から求めます。</param>
        public SolarSystemSimulation(double moonMassFraction){this.m_MoonMassFraction=moonMassFraction;}

        public SolarSystemFrame Frame=>this.m_Frame;
        private L.Vector3[] m_Display;

        /// <summary>表示用の位置（大きさ比較）を使っているか。使っている間は暦の位置の代わりにこの位置を返し、天体へ書きます。</summary>
        public bool HasDisplayPoses=>this.m_Display!=null;
        public void SetDisplayPoses(L.Vector3[] positions){
            if(positions==null||positions.Length<SolarBodies.Count){throw new ArgumentException("位置の配列が短すぎます。",nameof(positions));}
            this.m_Display=positions;
        }
        public void ClearDisplayPoses(){this.m_Display=null;}

        public L.Vector3 Position(SolarBody body)=>this.m_Display!=null?this.m_Display[(int)body]:this.m_Positions[(int)body];
        public L.Quaternion Rotation(SolarBody body)=>this.m_Rotations[(int)body];

        /// <summary>J2000.0 TT からの経過秒で全天体を評価します。</summary>
        public void Evaluate(double ttSeconds){
            SolarSystemEphemeris.Evaluate(ttSeconds,this.m_MoonMassFraction,this.m_Frame);
            foreach(SolarBody body in SolarBodies.Primary){
                if(body==SolarBody.Moon){continue;}
                this.m_Positions[(int)body]=SolarSystemMath.Vector(this.m_Frame.UnityPosition(body));
            }
            // 準惑星（ケレス、冥王星）。冥王星の位置は系の重心ではなく中心（暦の評価が重心から求めたもの）。
            foreach(SolarBody body in SolarBodies.Dwarfs){
                this.m_Positions[(int)body]=SolarSystemMath.Vector(this.m_Frame.UnityPosition(body));
            }
            // 衛星（月を含む）は親の Logical 位置へ親中心の位置を足して置きます（相対位置が巨大な日心座標の丸めを受けないように）。
            foreach(SolarBody body in SolarBodies.All){
                if(!SolarBodies.IsSatellite(body)){continue;}
                this.m_Positions[(int)body]=SolarSystemMath.Add(this.m_Positions[(int)SolarBodies.Parent(body)],
                    SolarSystemMath.Vector(this.m_Frame.ParentRelativeEclipticMeters[(int)body].SwapYZ));
            }
            foreach(SolarBody body in SolarBodies.All){
                this.m_Rotations[(int)body]=SolarSystemMath.Rotation(this.m_Frame.UnityRotation(body));
            }
        }

        /// <summary>評価済みの位置と姿勢を天体へ書き込みます（配列の添字は SolarBody）。null の天体は飛ばします。</summary>
        public void Apply(SolarSystemBody[] bodies){
            if(bodies==null){throw new ArgumentNullException(nameof(bodies));}
            foreach(SolarSystemBody body in bodies){
                if(body==null){continue;}
                body.Apply(this.Position(body.Body),this.m_Rotations[(int)body.Body]);
            }
        }

        /// <summary>共有カタログの地球と月の質量から μ を求めます。カタログが読めなければ DE440 の値を使います。</summary>
        public static double MoonMassFractionFromCatalog(Celestial.CelestialCatalogAsset asset){
            try{
                Celestial.CelestialCatalogSnapshot catalog=Celestial.CelestialCatalogRuntime.GetSnapshotOrThrow(asset);
                // Mass は 10 進科学表記（kg）を正本に持つので、その文字列を倍精度へ読みます（比だけを使うため精度は十分）。
                if(catalog.TryGet("Earth",out Celestial.CelestialBodySnapshot earth)&&catalog.TryGet("Moon",out Celestial.CelestialBodySnapshot moon)&&
                   double.TryParse(earth.Physical.Mass.ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double earthMass)&&
                   double.TryParse(moon.Physical.Mass.ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double moonMass)&&
                   earthMass>0&&moonMass>0){
                    return moonMass/(earthMass+moonMass);
                }
            }catch(InvalidOperationException){
                // カタログが無効なときは下の既定値へ落とします（位置の差は約 1 km）。
            }
            return SolarSystemEphemeris.DefaultMoonMassFraction;
        }
    }
}
