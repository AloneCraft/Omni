using System;

namespace Omni.Saturn{
    /// <summary>
    /// Saturn粒子内容とepoch索引の64bit fingerprintを作る純粋関数です。
    /// Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity のベンチマークJSONはこの値を保存し、
    /// Resident／Streaming／FrustumOnly／Omniの比較が同一内容であることを検証します。
    /// </summary>
    public static class SaturnContentFingerprint{
        private const ulong OffsetBasis=14695981039346656037UL;
        private const ulong Prime=1099511628211UL;

        /// <summary>
        /// 全Resident粒子をID昇順でhashし、内容が異なる比較を検出できるfingerprintを返します。
        /// </summary>
        /// <param name="definition">固定seed・revision・粒子数を持つ定義です。nullは許可しません。</param>
        public static ulong Compute(SaturnDemoDefinition definition){
            if(definition==null){
                throw new ArgumentNullException(nameof(definition));
            }

            ulong hash=OffsetBasis;
            hash=Mix(hash,definition.Seed);
            hash=Mix(hash,definition.Revision);
            hash=Mix(hash,(uint)definition.ResidentParticleCount);
            for(uint id=0U;id<(uint)definition.ResidentParticleCount;id++){
                SaturnParticleRecord particle=SaturnParticleGenerator.GenerateUnchecked(definition,id);
                hash=Mix(hash,particle.RadialFractionQ32);
                hash=Mix(hash,particle.PhaseWithinSectorQ32);
                hash=Mix(hash,unchecked((uint)particle.HeightFractionQ31));
                hash=Mix(hash,particle.PackedOrbitKey);
                hash=Mix(hash,unchecked((uint)BitConverter.SingleToInt32Bits(particle.SizeMeters)));
                hash=Mix(hash,particle.PackedSpinAxis);
                hash=Mix(hash,unchecked((uint)BitConverter.SingleToInt32Bits(particle.SpinRate)));
                hash=Mix(hash,particle.SpinPhaseQ32);
            }

            return hash;
        }

        /// <summary>
        /// epochセル索引のオフセットとID並びをhashします。
        /// </summary>
        /// <param name="epochKey">索引が表すepochキーです。</param>
        /// <param name="offsets">セルごとの開始オフセットです。nullは許可しません。</param>
        /// <param name="particleIds">セル順に並んだ粒子IDです。nullは許可しません。</param>
        internal static ulong ComputeIndex(long epochKey,int[] offsets,uint[] particleIds){
            if(offsets==null){
                throw new ArgumentNullException(nameof(offsets));
            }

            if(particleIds==null){
                throw new ArgumentNullException(nameof(particleIds));
            }

            ulong hash=OffsetBasis;
            hash=Mix(hash,unchecked((uint)epochKey));
            hash=Mix(hash,unchecked((uint)(epochKey>>32)));
            for(int index=0;index<offsets.Length;index++){
                hash=Mix(hash,unchecked((uint)offsets[index]));
            }

            for(int index=0;index<particleIds.Length;index++){
                hash=Mix(hash,particleIds[index]);
            }

            return hash;
        }

        private static ulong Mix(ulong hash,uint value){
            unchecked{
                hash^=value;
                return hash*Prime;
            }
        }
    }
}
