using System;
using Omni.Celestial;
using Omni.Localization;
using UnityEngine;

namespace Omni.Saturn{

    /// <summary>
    /// SaturnデモのAuthoring Source of Truthです。共有天体カタログ、リング、ショー、Seedを保持し、
    /// 起動時に<see cref="SaturnDemoDefinition"/>へ一度だけ変換します。
    /// </summary>
    [CreateAssetMenu(fileName="SaturnDemoDefinition",menuName="Omni/Saturn/Demo Definition")]
    public sealed class SaturnDemoDefinitionAsset:ScriptableObject{
        [SerializeField]private CelestialCatalogAsset m_CelestialCatalog;
        [SerializeField]private string m_SaturnBodyKey="Saturn";
        [SerializeField]private uint m_Seed=1369911334U;
        [SerializeField]private uint m_Revision=1U;
        [SerializeField]private int m_ResidentParticleCount=1000000;
        [SerializeField]private SaturnRingDefinitionAsset m_RingDefinition;
        [SerializeField]private SaturnShowDefinitionAsset m_ShowDefinition;
        [SerializeField]private float m_MinimumParticleSizeMeters=0.25f;
        [SerializeField]private float m_MaximumParticleSizeMeters=3.0f;
        [SerializeField]private float m_MinimumSpinRateRadiansPerSecond;
        [SerializeField]private float m_MaximumSpinRateRadiansPerSecond=2.0f;
        [SerializeField]private double m_GravitationalParameterMetersCubedPerSecondSquared=3.7931187e16;

        /// <summary>共有天体定数の唯一のAuthoringカタログです。</summary>
        public CelestialCatalogAsset CelestialCatalog{
            get{
                return this.m_CelestialCatalog;
            }
        }

        /// <summary>共有カタログ内の土星キーです。</summary>
        public string SaturnBodyKey{
            get{
                return this.m_SaturnBodyKey;
            }
        }

        /// <summary>決定的な粒子生成の固定Seedです。</summary>
        public uint Seed{
            get{
                return this.m_Seed;
            }
        }

        /// <summary>生成規則改訂番号です。</summary>
        public uint Revision{
            get{
                return this.m_Revision;
            }
        }

        /// <summary>Large/Residentの常駐粒子数です。v1では1,000,000です。</summary>
        public int ResidentParticleCount{
            get{
                return this.m_ResidentParticleCount;
            }
        }

        /// <summary>リングAuthoring定義です。</summary>
        public SaturnRingDefinitionAsset RingDefinition{
            get{
                return this.m_RingDefinition;
            }
        }

        /// <summary>ショーAuthoring定義です。</summary>
        public SaturnShowDefinitionAsset ShowDefinition{
            get{
                return this.m_ShowDefinition;
            }
        }

        /// <summary>
        /// Shared Catalogを含むAuthoring値を検証し、起動時用の不変Core定義へ変換します。
        /// </summary>
        /// <param name="definition">成功時の不変Core定義。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>変換に成功した場合はtrue。</returns>
        public bool TryCreateCoreDefinition(out SaturnDemoDefinition definition,out string error){
            definition=null;
            if(!this.TryValidate(out error)){
                return false;
            }

            this.m_RingDefinition.TryCreateCoreDefinition(out SaturnRingDefinition ring,out _);
            this.m_ShowDefinition.TryCreateCoreDefinition(out SaturnShowDefinition show,out _);
            try{
                definition=new SaturnDemoDefinition(
                    this.m_Seed,
                    this.m_Revision,
                    this.m_ResidentParticleCount,
                    ring,
                    show,
                    this.m_MinimumParticleSizeMeters,
                    this.m_MaximumParticleSizeMeters,
                    this.m_MinimumSpinRateRadiansPerSecond,
                    this.m_MaximumSpinRateRadiansPerSecond,
                    this.m_GravitationalParameterMetersCubedPerSecondSquared);
                error=string.Empty;
                return true;
            }catch(ArgumentException exception){
                error=OmniL10n.Tr("The Saturn demo definition is invalid: {0}",exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 100万粒子のfingerprint計算を行わずにAuthoring値を検証します。
        /// BuilderとScene ValidatorはこのAPIを使い、重いResident生成を意図せず発生させません。
        /// </summary>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>Core定義を構築できる前提がそろっている場合はtrue。</returns>
        public bool TryValidate(out string error){
            error=string.Empty;
            if(this.m_CelestialCatalog==null){
                error=OmniL10n.Tr("The shared CelestialCatalogAsset is not set.");
                return false;
            }

            if(!this.m_CelestialCatalog.TryCreateSnapshot(out CelestialCatalogSnapshot catalog,out CelestialCatalogValidationResult validation)){
                error=OmniL10n.Tr("The shared CelestialCatalogAsset is invalid: {0}",validation.ToDisplayString());
                return false;
            }

            if(string.IsNullOrWhiteSpace(this.m_SaturnBodyKey)||!catalog.TryGet(this.m_SaturnBodyKey,out _)){
                error=OmniL10n.Tr("The shared CelestialCatalogAsset is missing the Saturn key.");
                return false;
            }

            string ringError=string.Empty;
            if(this.m_RingDefinition==null||!this.m_RingDefinition.TryCreateCoreDefinition(out _,out ringError)){
                error=this.m_RingDefinition==null?OmniL10n.Tr("SaturnRingDefinitionAsset is not set."):ringError;
                return false;
            }

            string showError=string.Empty;
            if(this.m_ShowDefinition==null||!this.m_ShowDefinition.TryCreateCoreDefinition(out _,out showError)){
                error=this.m_ShowDefinition==null?OmniL10n.Tr("SaturnShowDefinitionAsset is not set."):showError;
                return false;
            }

            if(this.m_ResidentParticleCount<=0||!IsFinitePositive(this.m_MinimumParticleSizeMeters)||
                !IsFinitePositive(this.m_MaximumParticleSizeMeters)||this.m_MaximumParticleSizeMeters<this.m_MinimumParticleSizeMeters||
                !IsFinite(this.m_MinimumSpinRateRadiansPerSecond)||!IsFinite(this.m_MaximumSpinRateRadiansPerSecond)||
                this.m_MaximumSpinRateRadiansPerSecond<this.m_MinimumSpinRateRadiansPerSecond||
                !IsFinitePositive(this.m_GravitationalParameterMetersCubedPerSecondSquared)){
                error=OmniL10n.Tr("The particle count, size, spin, or Saturn gravity parameters are invalid.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Saturn Scene BuilderとEditModeテストがAuthoring参照・定数を原子的に設定します。
        /// </summary>
        /// <param name="celestialCatalog">共有天体カタログ。</param>
        /// <param name="saturnBodyKey">カタログ内の土星キー。</param>
        /// <param name="seed">固定Seed。</param>
        /// <param name="revision">生成規則改訂番号。</param>
        /// <param name="residentParticleCount">常駐粒子数。</param>
        /// <param name="ringDefinition">リングAuthoring定義。</param>
        /// <param name="showDefinition">ショーAuthoring定義。</param>
        /// <param name="minimumParticleSizeMeters">最小粒子サイズ（m）。</param>
        /// <param name="maximumParticleSizeMeters">最大粒子サイズ（m）。</param>
        /// <param name="minimumSpinRateRadiansPerSecond">最小spin角速度（rad/秒）。</param>
        /// <param name="maximumSpinRateRadiansPerSecond">最大spin角速度（rad/秒）。</param>
        /// <param name="gravitationalParameterMetersCubedPerSecondSquared">土星μ（m^3/s^2）。</param>
        public void ConfigureForEditor(
            CelestialCatalogAsset celestialCatalog,
            string saturnBodyKey,
            uint seed,
            uint revision,
            int residentParticleCount,
            SaturnRingDefinitionAsset ringDefinition,
            SaturnShowDefinitionAsset showDefinition,
            float minimumParticleSizeMeters,
            float maximumParticleSizeMeters,
            float minimumSpinRateRadiansPerSecond,
            float maximumSpinRateRadiansPerSecond,
            double gravitationalParameterMetersCubedPerSecondSquared){
            this.m_CelestialCatalog=celestialCatalog;
            this.m_SaturnBodyKey=saturnBodyKey;
            this.m_Seed=seed;
            this.m_Revision=revision;
            this.m_ResidentParticleCount=residentParticleCount;
            this.m_RingDefinition=ringDefinition;
            this.m_ShowDefinition=showDefinition;
            this.m_MinimumParticleSizeMeters=minimumParticleSizeMeters;
            this.m_MaximumParticleSizeMeters=maximumParticleSizeMeters;
            this.m_MinimumSpinRateRadiansPerSecond=minimumSpinRateRadiansPerSecond;
            this.m_MaximumSpinRateRadiansPerSecond=maximumSpinRateRadiansPerSecond;
            this.m_GravitationalParameterMetersCubedPerSecondSquared=gravitationalParameterMetersCubedPerSecondSquared;
        }

        private static bool IsFinite(float value){
            return !float.IsNaN(value)&&!float.IsInfinity(value);
        }

        private static bool IsFinite(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }

        private static bool IsFinitePositive(float value){
            return IsFinite(value)&&value>0.0f;
        }

        private static bool IsFinitePositive(double value){
            return IsFinite(value)&&value>0.0;
        }
    }

}
