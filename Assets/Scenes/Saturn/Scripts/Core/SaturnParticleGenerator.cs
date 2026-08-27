using System;

namespace Omni.Saturn{
    /// <summary>
    /// 不変SaturnDemoDefinitionからMeso粒子レコードを生成します。
    /// Assets/Scenes/Saturn/Saturn.unity のResident 100万粒子はID=配列indexを渡すだけで、
    /// Streaming／Resident／診断backendのいずれでも同じ32 byte内容を得られます。
    /// </summary>
    public static class SaturnParticleGenerator{
        /// <summary>
        /// 指定IDの32 byte粒子レコードを決定的に生成します。
        /// </summary>
        /// <param name="definition">固定seed・revision・リング定義を持つSource of Truthです。nullは許可しません。</param>
        /// <param name="particleId">0〜ResidentParticleCount-1の配列IDです。</param>
        public static SaturnParticleRecord Generate(SaturnDemoDefinition definition,uint particleId){
            if(definition==null){
                throw new ArgumentNullException(nameof(definition));
            }

            if(!definition.IsValid){
                throw new ArgumentException("Saturnデモ定義が無効です。",nameof(definition));
            }

            if(particleId>=(uint)definition.ResidentParticleCount){
                throw new ArgumentOutOfRangeException(nameof(particleId));
            }

            return GenerateUnchecked(definition,particleId);
        }

        internal static SaturnParticleRecord GenerateUnchecked(SaturnDemoDefinition definition,uint particleId){
            uint radial=SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,0U);
            uint phase=SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,1U);
            int height=unchecked((int)SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,2U));
            int sector=(int)(SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,3U)%(uint)definition.Ring.SectorCount);
            ushort orbitClass=(ushort)(SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,4U)>>16);
            float size=Lerp(definition.MinimumParticleSizeMeters,definition.MaximumParticleSizeMeters,SaturnMath.Q32ToUnit(SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,5U)));
            uint spinAxis=SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,6U);
            float spinRate=Lerp(definition.MinimumSpinRateRadiansPerSecond,definition.MaximumSpinRateRadiansPerSecond,SaturnMath.Q32ToUnit(SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,7U)));
            uint spinPhase=SaturnIntegerHash.Hash(definition.Seed,particleId,definition.Revision,8U);
            return new SaturnParticleRecord(radial,phase,height,SaturnOrbitKey.Pack(sector,orbitClass),size,spinAxis,spinRate,spinPhase);
        }

        private static float Lerp(float minimum,float maximum,double normalized){
            return (float)(minimum+(maximum-minimum)*normalized);
        }
    }
}
