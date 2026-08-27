using System;

namespace Omni.Saturn{
    /// <summary>
    /// 32 byte粒子レコードを指定mission timeの解析的な軌道状態へ評価します。
    /// Assets/Scenes/Saturn/Saturn.unity のCPU OmniカリングとBRG instance書き込みは
    /// 前フレームを積分せず、この純粋評価結果だけを使います。
    /// </summary>
    public static class SaturnOrbitEvaluator{
        /// <summary>
        /// 粒子を解析的に評価します。
        /// </summary>
        /// <param name="definition">土星μとリング定義を持つ不変定義です。nullまたは無効ならinvalid状態を返します。</param>
        /// <param name="particle">32 byteの粒子レコードです。</param>
        /// <param name="missionTimeSeconds">軌道評価するmission time（秒）。非有限値ならinvalid状態を返します。</param>
        public static SaturnParticleState Evaluate(SaturnDemoDefinition definition,in SaturnParticleRecord particle,double missionTimeSeconds){
            if(definition==null||!definition.IsValid||!SaturnMath.IsFinite(missionTimeSeconds)){
                return SaturnParticleState.Invalid;
            }

            double radius=definition.Ring.InnerRadiusMeters+
                (definition.Ring.OuterRadiusMeters-definition.Ring.InnerRadiusMeters)*SaturnMath.Q32ToUnit(particle.RadialFractionQ32);
            if(!SaturnMath.IsFinite(radius)||radius<=0.0){
                return SaturnParticleState.Invalid;
            }

            int sector=SaturnOrbitKey.GetSectorIndex(particle.PackedOrbitKey);
            if(sector>=definition.Ring.SectorCount){
                return SaturnParticleState.Invalid;
            }

            double sectorWidth=SaturnMath.TwoPi/definition.Ring.SectorCount;
            double initialPhase=sector*sectorWidth+SaturnMath.Q32ToUnit(particle.PhaseWithinSectorQ32)*sectorWidth;
            double keplerianAngularVelocity=Math.Sqrt(definition.GravitationalParameterMetersCubedPerSecondSquared/(radius*radius*radius));
            double orbitClass=SaturnOrbitKey.GetOrbitClassQ16(particle.PackedOrbitKey)/65535.0;
            // 内縁の真円Kepler速度を超えず、速度のばらつきだけを与えます。
            double angularVelocity=keplerianAngularVelocity*(0.9+0.1*orbitClass);
            if(!SaturnMath.IsFinite(angularVelocity)||angularVelocity<=0.0||angularVelocity>definition.Ring.MaximumAngularVelocityRadiansPerSecond){
                return SaturnParticleState.Invalid;
            }

            double phase=SaturnMath.NormalizeRadians(initialPhase+angularVelocity*missionTimeSeconds);
            double height=SaturnMath.Q31ToSignedUnit(particle.HeightFractionQ31)*definition.Ring.VerticalHalfHeightMeters;
            double x=Math.Cos(phase)*radius;
            double z=Math.Sin(phase)*radius;
            if(!SaturnMath.IsFinite(x)||!SaturnMath.IsFinite(height)||!SaturnMath.IsFinite(z)){
                return SaturnParticleState.Invalid;
            }

            return new SaturnParticleState(radius,phase,height,x,z,angularVelocity,true);
        }
    }

    /// <summary>
    /// 解析的に評価済みの粒子状態です。UnityのTransformへは書き込まず、
    /// BRGとカリング用の安全な入力データとしてのみ保持します。
    /// </summary>
    public readonly struct SaturnParticleState{
        /// <summary>土星中心からの半径（m）です。</summary>
        public double RadiusMeters{get;}

        /// <summary>リング平面の正規化済み位相（rad）です。</summary>
        public double PhaseRadians{get;}

        /// <summary>リング平面からの高さ（m）です。</summary>
        public double HeightMeters{get;}

        /// <summary>土星中心基準のX座標（m）です。</summary>
        public double XMeters{get;}

        /// <summary>土星中心基準のZ座標（m）です。</summary>
        public double ZMeters{get;}

        /// <summary>この粒子の解析的な角速度（rad/mission秒）です。</summary>
        public double AngularVelocityRadiansPerSecond{get;}

        /// <summary>有限値として評価できたかを示します。</summary>
        public bool IsValid{get;}

        internal SaturnParticleState(double radiusMeters,double phaseRadians,double heightMeters,double xMeters,double zMeters,double angularVelocityRadiansPerSecond,bool isValid){
            this.RadiusMeters=radiusMeters;
            this.PhaseRadians=phaseRadians;
            this.HeightMeters=heightMeters;
            this.XMeters=xMeters;
            this.ZMeters=zMeters;
            this.AngularVelocityRadiansPerSecond=angularVelocityRadiansPerSecond;
            this.IsValid=isValid;
        }

        /// <summary>非有限入力などで評価を中止した際の状態です。</summary>
        public static SaturnParticleState Invalid{
            get{
                return new SaturnParticleState(0.0,0.0,0.0,0.0,0.0,0.0,false);
            }
        }
    }
}
