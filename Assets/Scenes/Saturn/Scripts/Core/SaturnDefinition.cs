using System;

namespace Omni.Saturn{
    /// <summary>
    /// 土星リングの形状と時間窓セルの唯一の不変定義です。
    /// ScriptableObject側のSaturnRingDefinitionAssetはこの値へ変換してから、
    /// Assets/Scenes/Saturn/Saturn.unity のMeso粒子生成へ渡します。
    /// </summary>
    public readonly struct SaturnRingDefinition{
        /// <summary>リング内縁の半径（m）です。</summary>
        public readonly double InnerRadiusMeters;

        /// <summary>リング外縁の半径（m）です。</summary>
        public readonly double OuterRadiusMeters;

        /// <summary>リング平面から上下へ許す最大高さ（m）です。</summary>
        public readonly double VerticalHalfHeightMeters;

        /// <summary>角度セル数です。v1では65535以下で保持します。</summary>
        public readonly int AngularCellCount;

        /// <summary>粒子初期位相のsector数です。packedOrbitKeyの下位16bitへ格納します。</summary>
        public readonly int SectorCount;

        /// <summary>セル時間窓の安全側上限となる最大角速度（rad/mission秒）です。</summary>
        public readonly double MaximumAngularVelocityRadiansPerSecond;

        /// <summary>最大速度でも半セルを超えて動かないよう導出した時間窓（mission秒）です。</summary>
        public readonly double WindowMissionSeconds;

        /// <summary>角度セル1個の幅（rad）です。</summary>
        public double CellAngularWidthRadians{
            get{
                return SaturnMath.TwoPi/this.AngularCellCount;
            }
        }

        /// <summary>リング定義が時間窓セルに使える有限値かを返します。</summary>
        public bool IsValid{
            get{
                return SaturnMath.IsFinite(this.InnerRadiusMeters)&&
                    SaturnMath.IsFinite(this.OuterRadiusMeters)&&
                    SaturnMath.IsFinite(this.VerticalHalfHeightMeters)&&
                    SaturnMath.IsFinite(this.MaximumAngularVelocityRadiansPerSecond)&&
                    SaturnMath.IsFinite(this.WindowMissionSeconds)&&
                    this.InnerRadiusMeters>0.0&&
                    this.OuterRadiusMeters>this.InnerRadiusMeters&&
                    this.VerticalHalfHeightMeters>=0.0&&
                    this.AngularCellCount>1&&
                    this.SectorCount>0&&
                    this.MaximumAngularVelocityRadiansPerSecond>0.0&&
                    this.WindowMissionSeconds>0.0;
            }
        }

        /// <summary>
        /// リング形状と最大角速度から時間窓を作ります。
        /// </summary>
        /// <param name="innerRadiusMeters">リング内縁半径（m）。正の有限値を渡します。</param>
        /// <param name="outerRadiusMeters">リング外縁半径（m）。内縁より大きい有限値を渡します。</param>
        /// <param name="verticalHalfHeightMeters">平面から上下の高さ（m）。0以上を渡します。</param>
        /// <param name="angularCellCount">角度セル数。2〜65535を渡します。</param>
        /// <param name="sectorCount">初期位相sector数。1〜65535を渡します。</param>
        /// <param name="maximumAngularVelocityRadiansPerSecond">最大角速度（rad/mission秒）。正の有限値を渡します。</param>
        public SaturnRingDefinition(double innerRadiusMeters,double outerRadiusMeters,double verticalHalfHeightMeters,int angularCellCount,int sectorCount,double maximumAngularVelocityRadiansPerSecond){
            if(!SaturnMath.IsFinite(innerRadiusMeters)||innerRadiusMeters<=0.0){
                throw new ArgumentOutOfRangeException(nameof(innerRadiusMeters));
            }

            if(!SaturnMath.IsFinite(outerRadiusMeters)||outerRadiusMeters<=innerRadiusMeters){
                throw new ArgumentOutOfRangeException(nameof(outerRadiusMeters));
            }

            if(!SaturnMath.IsFinite(verticalHalfHeightMeters)||verticalHalfHeightMeters<0.0){
                throw new ArgumentOutOfRangeException(nameof(verticalHalfHeightMeters));
            }

            if(angularCellCount<2||angularCellCount>ushort.MaxValue){
                throw new ArgumentOutOfRangeException(nameof(angularCellCount));
            }

            if(sectorCount<1||sectorCount>ushort.MaxValue){
                throw new ArgumentOutOfRangeException(nameof(sectorCount));
            }

            if(!SaturnMath.IsFinite(maximumAngularVelocityRadiansPerSecond)||maximumAngularVelocityRadiansPerSecond<=0.0){
                throw new ArgumentOutOfRangeException(nameof(maximumAngularVelocityRadiansPerSecond));
            }

            this.InnerRadiusMeters=innerRadiusMeters;
            this.OuterRadiusMeters=outerRadiusMeters;
            this.VerticalHalfHeightMeters=verticalHalfHeightMeters;
            this.AngularCellCount=angularCellCount;
            this.SectorCount=sectorCount;
            this.MaximumAngularVelocityRadiansPerSecond=maximumAngularVelocityRadiansPerSecond;
            this.WindowMissionSeconds=CalculateWindowMissionSeconds(angularCellCount,maximumAngularVelocityRadiansPerSecond);
        }

        /// <summary>
        /// 最大角速度が時間窓全体で半セル以下しか進まないように窓幅を求めます。
        /// </summary>
        /// <param name="angularCellCount">角度セル数。2以上を渡します。</param>
        /// <param name="maximumAngularVelocityRadiansPerSecond">最大角速度（rad/mission秒）。正の有限値を渡します。</param>
        public static double CalculateWindowMissionSeconds(int angularCellCount,double maximumAngularVelocityRadiansPerSecond){
            if(angularCellCount<2||!SaturnMath.IsFinite(maximumAngularVelocityRadiansPerSecond)||maximumAngularVelocityRadiansPerSecond<=0.0){
                throw new ArgumentOutOfRangeException(nameof(maximumAngularVelocityRadiansPerSecond));
            }

            double halfCell=SaturnMath.TwoPi/angularCellCount*0.5;
            // 丸めで半セルを微小に超えることがないよう、導出値を安全側へ寄せます。
            return halfCell/maximumAngularVelocityRadiansPerSecond*(1.0-1e-12);
        }
    }

    /// <summary>
    /// Saturnデモの不変Source of Truthです。RuntimeのAsset、Scene、GPUバッファは
    /// すべてこの定義から再生成でき、Galaxy型やUnity Objectへ依存しません。
    /// </summary>
    public sealed class SaturnDemoDefinition{
        /// <summary>整数hashの基点となる固定seedです。</summary>
        public uint Seed{get;}

        /// <summary>生成規則を更新したときだけ変えるrevisionです。</summary>
        public uint Revision{get;}

        /// <summary>Large/Residentで常駐する粒子数です。v1は1,000,000を設定します。</summary>
        public int ResidentParticleCount{get;}

        /// <summary>リング形状・セル窓の定義です。</summary>
        public SaturnRingDefinition Ring{get;}

        /// <summary>180秒ショーの時刻定義です。</summary>
        public SaturnShowDefinition Show{get;}

        /// <summary>粒子サイズの下限（m）です。</summary>
        public float MinimumParticleSizeMeters{get;}

        /// <summary>粒子サイズの上限（m）です。</summary>
        public float MaximumParticleSizeMeters{get;}

        /// <summary>自転速度の下限（rad/秒）です。</summary>
        public float MinimumSpinRateRadiansPerSecond{get;}

        /// <summary>自転速度の上限（rad/秒）です。</summary>
        public float MaximumSpinRateRadiansPerSecond{get;}

        /// <summary>土星の重力パラメータμ（m^3/s^2）です。</summary>
        public double GravitationalParameterMetersCubedPerSecondSquared{get;}

        /// <summary>全Resident粒子レコードの順序を含む64bit fingerprintです。</summary>
        public ulong ContentFingerprint{get;}

        /// <summary>すべてのCore計算に必要な定義値が有効かを返します。</summary>
        public bool IsValid{
            get{
                return this.ResidentParticleCount>0&&
                    this.Ring.IsValid&&
                    this.Show!=null&&
                    SaturnMath.IsFinite(this.GravitationalParameterMetersCubedPerSecondSquared)&&
                    this.GravitationalParameterMetersCubedPerSecondSquared>0.0&&
                    !float.IsNaN(this.MinimumParticleSizeMeters)&&
                    !float.IsInfinity(this.MinimumParticleSizeMeters)&&
                    !float.IsNaN(this.MaximumParticleSizeMeters)&&
                    !float.IsInfinity(this.MaximumParticleSizeMeters)&&
                    this.MinimumParticleSizeMeters>0.0f&&
                    this.MaximumParticleSizeMeters>=this.MinimumParticleSizeMeters&&
                    !float.IsNaN(this.MinimumSpinRateRadiansPerSecond)&&
                    !float.IsInfinity(this.MinimumSpinRateRadiansPerSecond)&&
                    !float.IsNaN(this.MaximumSpinRateRadiansPerSecond)&&
                    !float.IsInfinity(this.MaximumSpinRateRadiansPerSecond)&&
                    this.MaximumSpinRateRadiansPerSecond>=this.MinimumSpinRateRadiansPerSecond;
            }
        }

        /// <summary>
        /// Saturnの固定定義を作ります。BuilderはAsset値を検証後、この型へ一度だけ変換します。
        /// </summary>
        /// <param name="seed">整数hashの固定seedです。</param>
        /// <param name="revision">生成規則revisionです。</param>
        /// <param name="residentParticleCount">常駐粒子数。v1 Largeでは1,000,000を渡します。</param>
        /// <param name="ring">リング形状とセル窓の定義です。</param>
        /// <param name="show">Standard 180秒の時刻写像です。nullは許可しません。</param>
        /// <param name="minimumParticleSizeMeters">粒子サイズ下限（m）です。</param>
        /// <param name="maximumParticleSizeMeters">粒子サイズ上限（m）です。</param>
        /// <param name="minimumSpinRateRadiansPerSecond">自転速度下限（rad/秒）です。</param>
        /// <param name="maximumSpinRateRadiansPerSecond">自転速度上限（rad/秒）です。</param>
        /// <param name="gravitationalParameterMetersCubedPerSecondSquared">土星μ（m^3/s^2）です。</param>
        public SaturnDemoDefinition(uint seed,uint revision,int residentParticleCount,SaturnRingDefinition ring,SaturnShowDefinition show,float minimumParticleSizeMeters,float maximumParticleSizeMeters,float minimumSpinRateRadiansPerSecond,float maximumSpinRateRadiansPerSecond,double gravitationalParameterMetersCubedPerSecondSquared){
            if(residentParticleCount<=0){
                throw new ArgumentOutOfRangeException(nameof(residentParticleCount));
            }

            if(!ring.IsValid){
                throw new ArgumentException("リング定義が無効です。",nameof(ring));
            }

            if(show==null){
                throw new ArgumentNullException(nameof(show));
            }

            if(!SaturnMath.IsFinite(gravitationalParameterMetersCubedPerSecondSquared)||gravitationalParameterMetersCubedPerSecondSquared<=0.0){
                throw new ArgumentOutOfRangeException(nameof(gravitationalParameterMetersCubedPerSecondSquared));
            }

            if(!IsFinitePositive(minimumParticleSizeMeters)||!IsFinitePositive(maximumParticleSizeMeters)||maximumParticleSizeMeters<minimumParticleSizeMeters){
                throw new ArgumentOutOfRangeException(nameof(minimumParticleSizeMeters));
            }

            if(!IsFinite(minimumSpinRateRadiansPerSecond)||!IsFinite(maximumSpinRateRadiansPerSecond)||maximumSpinRateRadiansPerSecond<minimumSpinRateRadiansPerSecond){
                throw new ArgumentOutOfRangeException(nameof(minimumSpinRateRadiansPerSecond));
            }

            double physicalMaximum=Math.Sqrt(gravitationalParameterMetersCubedPerSecondSquared/(ring.InnerRadiusMeters*ring.InnerRadiusMeters*ring.InnerRadiusMeters));
            if(ring.MaximumAngularVelocityRadiansPerSecond<physicalMaximum){
                throw new ArgumentException("最大角速度が内縁の軌道角速度を下回っています。",nameof(ring));
            }

            this.Seed=seed;
            this.Revision=revision;
            this.ResidentParticleCount=residentParticleCount;
            this.Ring=ring;
            this.Show=show;
            this.MinimumParticleSizeMeters=minimumParticleSizeMeters;
            this.MaximumParticleSizeMeters=maximumParticleSizeMeters;
            this.MinimumSpinRateRadiansPerSecond=minimumSpinRateRadiansPerSecond;
            this.MaximumSpinRateRadiansPerSecond=maximumSpinRateRadiansPerSecond;
            this.GravitationalParameterMetersCubedPerSecondSquared=gravitationalParameterMetersCubedPerSecondSquared;
            this.ContentFingerprint=SaturnContentFingerprint.Compute(this);
        }

        private static bool IsFinite(float value){
            return !float.IsNaN(value)&&!float.IsInfinity(value);
        }

        private static bool IsFinitePositive(float value){
            return IsFinite(value)&&value>0.0f;
        }
    }
}
