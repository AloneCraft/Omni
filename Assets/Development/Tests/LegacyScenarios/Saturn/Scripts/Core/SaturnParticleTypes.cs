using System;
using System.Runtime.InteropServices;

namespace Omni.Saturn{
    /// <summary>
    /// BRGのStructuredBufferへそのまま転送する32 byte固定のMeso粒子レコードです。
    /// Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity のSaturn Meso BRGは、この順序をshader側と
    /// 共有し、TransformやUnityEngine.Randomから状態を補完しません。
    /// </summary>
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    public struct SaturnParticleRecord:IEquatable<SaturnParticleRecord>{
        /// <summary>リング内縁から外縁までの半径比を表す符号なしQ32です。</summary>
        public uint RadialFractionQ32;

        /// <summary>所属sector内の初期位相を表す符号なしQ32です。</summary>
        public uint PhaseWithinSectorQ32;

        /// <summary>リング平面からの相対高を表す符号付きQ31です。</summary>
        public int HeightFractionQ31;

        /// <summary>下位16bitがsector、上位16bitが軌道速度係数のpacked keyです。</summary>
        public uint PackedOrbitKey;

        /// <summary>描画サイズ（m）です。</summary>
        public float SizeMeters;

        /// <summary>自転軸を表すhash由来のpacked値です。</summary>
        public uint PackedSpinAxis;

        /// <summary>CPU固定小数点から導出した軌道角速度（rad/mission秒）です。</summary>
        public float SpinRate;

        /// <summary>自転初期位相を表す符号なしQ32です。</summary>
        public uint SpinPhaseQ32;

        /// <summary>
        /// 8フィールドをGPUレイアウト順に設定します。
        /// </summary>
        /// <param name="radialFractionQ32">半径比Q32です。</param>
        /// <param name="phaseWithinSectorQ32">sector内位相Q32です。</param>
        /// <param name="heightFractionQ31">高さ比Q31です。</param>
        /// <param name="packedOrbitKey">sectorと速度係数のpacked keyです。</param>
        /// <param name="sizeMeters">粒子サイズ（m）です。</param>
        /// <param name="packedSpinAxis">自転軸のpacked値です。</param>
        /// <param name="spinRate">CPU由来の軌道角速度（rad/mission秒）です。</param>
        /// <param name="spinPhaseQ32">自転初期位相Q32です。</param>
        public SaturnParticleRecord(uint radialFractionQ32,uint phaseWithinSectorQ32,int heightFractionQ31,uint packedOrbitKey,float sizeMeters,uint packedSpinAxis,float spinRate,uint spinPhaseQ32){
            this.RadialFractionQ32=radialFractionQ32;
            this.PhaseWithinSectorQ32=phaseWithinSectorQ32;
            this.HeightFractionQ31=heightFractionQ31;
            this.PackedOrbitKey=packedOrbitKey;
            this.SizeMeters=sizeMeters;
            this.PackedSpinAxis=packedSpinAxis;
            this.SpinRate=spinRate;
            this.SpinPhaseQ32=spinPhaseQ32;
        }

        /// <inheritdoc/>
        public bool Equals(SaturnParticleRecord other){
            return this.RadialFractionQ32==other.RadialFractionQ32&&
                this.PhaseWithinSectorQ32==other.PhaseWithinSectorQ32&&
                this.HeightFractionQ31==other.HeightFractionQ31&&
                this.PackedOrbitKey==other.PackedOrbitKey&&
                BitConverter.SingleToInt32Bits(this.SizeMeters)==BitConverter.SingleToInt32Bits(other.SizeMeters)&&
                this.PackedSpinAxis==other.PackedSpinAxis&&
                BitConverter.SingleToInt32Bits(this.SpinRate)==BitConverter.SingleToInt32Bits(other.SpinRate)&&
                this.SpinPhaseQ32==other.SpinPhaseQ32;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj){
            return obj is SaturnParticleRecord other&&this.Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode(){
            unchecked{
                int hash=(int)this.RadialFractionQ32;
                hash=hash*31+(int)this.PhaseWithinSectorQ32;
                hash=hash*31+this.HeightFractionQ31;
                hash=hash*31+(int)this.PackedOrbitKey;
                hash=hash*31+BitConverter.SingleToInt32Bits(this.SizeMeters);
                hash=hash*31+(int)this.PackedSpinAxis;
                hash=hash*31+BitConverter.SingleToInt32Bits(this.SpinRate);
                return hash*31+(int)this.SpinPhaseQ32;
            }
        }
    }

    /// <summary>
    /// 32bit整数だけで生成する粒子hashです。UnityEngine.Randomや呼び出し順を使わず、
    /// seed・配列ID・revision・laneから各レコードフィールドを再現します。
    /// </summary>
    public static class SaturnIntegerHash{
        /// <summary>
        /// 4つの入力を混合して決定的な32bit値を返します。
        /// </summary>
        /// <param name="seed">ショー固定seedです。</param>
        /// <param name="id">粒子配列IDです。</param>
        /// <param name="revision">生成規則revisionです。</param>
        /// <param name="lane">同じ粒子内のフィールドを分離するlaneです。</param>
        public static uint Hash(uint seed,uint id,uint revision,uint lane){
            unchecked{
                uint value=seed+0x9E3779B9U;
                value=Mix(value^id*0x85EBCA6BU);
                value=Mix(value^revision*0xC2B2AE35U);
                return Mix(value^lane*0x27D4EB2FU);
            }
        }

        private static uint Mix(uint value){
            unchecked{
                value^=value>>16;
                value*=0x7FEB352DU;
                value^=value>>15;
                value*=0x846CA68BU;
                value^=value>>16;
                return value;
            }
        }
    }

    /// <summary>
    /// packedOrbitKeyのエンコード規約です。描画とCPU側の軌道評価が別々に
    /// sector値を解釈してずれることを防ぐため、操作をここへ集約します。
    /// </summary>
    public static class SaturnOrbitKey{
        /// <summary>
        /// sectorと速度係数を32bit keyへ詰めます。
        /// </summary>
        /// <param name="sectorIndex">0〜65535の初期位相sectorです。</param>
        /// <param name="orbitClassQ16">0〜65535の速度係数Q16です。</param>
        public static uint Pack(int sectorIndex,ushort orbitClassQ16){
            if(sectorIndex<0||sectorIndex>ushort.MaxValue){
                throw new ArgumentOutOfRangeException(nameof(sectorIndex));
            }

            return ((uint)orbitClassQ16<<16)|(uint)sectorIndex;
        }

        /// <summary>
        /// packed keyからsector索引を取り出します。
        /// </summary>
        /// <param name="packedOrbitKey">粒子レコードのpacked keyです。</param>
        public static int GetSectorIndex(uint packedOrbitKey){
            return (int)(packedOrbitKey&0xFFFFU);
        }

        /// <summary>
        /// packed keyから軌道速度係数Q16を取り出します。
        /// </summary>
        /// <param name="packedOrbitKey">粒子レコードのpacked keyです。</param>
        public static ushort GetOrbitClassQ16(uint packedOrbitKey){
            return (ushort)(packedOrbitKey>>16);
        }
    }
}
