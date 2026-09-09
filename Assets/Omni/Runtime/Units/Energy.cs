using System;
using Omni.Numerics;

namespace Omni.Units{
    /// <summary>
    /// ジュールをSI正規単位とする非負のエネルギーです。
    /// 光子、電子ボルト、質量エネルギー、宇宙規模の総エネルギーを同じ型で扱います。
    /// </summary>
    public readonly struct Energy:IEquatable<Energy>,IComparable<Energy>{
        // 1 eV = 1.602176634e-19 J（SIで正確）。
        private static readonly Scientific128 JoulesPerElectronVolt=
            Scientific128.FromCanonicalPositive(1602176634UL,0UL,-28);

        // c = 299792458 m/s（SIで正確）なので c^2 も正確です。
        private static readonly Scientific128 SpeedOfLightSquared=
            Scientific128.FromPositiveUInt64(89875517873681764UL);

        // h = 6.62607015e-34 J s（SIで正確）。
        private static readonly Scientific128 PlanckConstant=
            Scientific128.FromCanonicalPositive(662607015UL,0UL,-42);

        private readonly Scientific128 m_Joules;

        private Energy(Scientific128 joules){
            this.m_Joules=joules;
        }

        /// <summary>エネルギー0です。</summary>
        public static Energy Zero{
            get{
                return default;
            }
        }

        /// <summary>エネルギー0ならtrueです。</summary>
        public bool IsZero{
            get{
                return this.m_Joules.IsZero;
            }
        }

        /// <summary>ジュール表記を解析します。</summary>
        public static bool TryFromJoules(string text,out Energy energy){
            if(!Scientific128.TryParse(text,out Scientific128 value)||value.IsNegative){
                energy=Zero;
                return false;
            }
            energy=new Energy(value);
            return true;
        }

        /// <summary>電子ボルト表記を解析し、ジュールへ正確に変換します。</summary>
        public static bool TryFromElectronVolts(string text,out Energy energy){
            if(!Scientific128.TryParse(text,out Scientific128 electronVolts)||
                electronVolts.IsNegative||
                !Scientific128.TryMultiply(
                    electronVolts,JoulesPerElectronVolt,out Scientific128 joules)){
                energy=Zero;
                return false;
            }
            energy=new Energy(joules);
            return true;
        }

        /// <summary>メガ電子ボルト表記を解析し、ジュールへ正確に変換します。</summary>
        public static bool TryFromMegaElectronVolts(string text,out Energy energy){
            if(!Scientific128.TryParse(text,out Scientific128 megaElectronVolts)||
                megaElectronVolts.IsNegative||
                !Scientific128.TryScaleByPowerOfTen(
                    megaElectronVolts,6,out Scientific128 electronVolts)||
                !Scientific128.TryMultiply(
                    electronVolts,JoulesPerElectronVolt,out Scientific128 joules)){
                energy=Zero;
                return false;
            }
            energy=new Energy(joules);
            return true;
        }

        /// <summary>E=mc²により、静止質量をジュールへ変換します。</summary>
        public static bool TryFromRestMass(Mass mass,out Energy energy){
            if(!Scientific128.TryMultiply(
                    mass.Kilograms,SpeedOfLightSquared,out Scientific128 joules)){
                energy=Zero;
                return false;
            }
            energy=new Energy(joules);
            return true;
        }

        /// <summary>粒子と反粒子が同じ質量を持つ場合の完全対消滅エネルギー2mc²を返します。</summary>
        public static bool TryFromPairAnnihilation(Mass particleMass,out Energy energy){
            Scientific128 two=Scientific128.FromPositiveUInt64(2UL);
            if(!Scientific128.TryMultiply(
                    particleMass.Kilograms,two,out Scientific128 pairMass)||
                !Scientific128.TryMultiply(
                    pairMass,SpeedOfLightSquared,out Scientific128 joules)){
                energy=Zero;
                return false;
            }
            energy=new Energy(joules);
            return true;
        }

        /// <summary>E=hνにより、周波数Hzから単一光子のエネルギーを返します。</summary>
        public static bool TryFromPhotonFrequencyHertz(string text,out Energy energy){
            if(!Scientific128.TryParse(text,out Scientific128 frequency)||
                frequency.IsNegative||
                !Scientific128.TryMultiply(
                    frequency,PlanckConstant,out Scientific128 joules)){
                energy=Zero;
                return false;
            }
            energy=new Energy(joules);
            return true;
        }

        public int CompareTo(Energy other){
            return this.m_Joules.CompareTo(other.m_Joules);
        }

        public bool Equals(Energy other){
            return this.m_Joules.Equals(other.m_Joules);
        }

        public override bool Equals(object obj){
            return obj is Energy other&&this.Equals(other);
        }

        public override int GetHashCode(){
            return this.m_Joules.GetHashCode();
        }

        /// <summary>ジュール単位の正規化済み10進科学表記を返します。</summary>
        public override string ToString(){
            return this.m_Joules.ToString();
        }

        public static bool operator ==(Energy left,Energy right){
            return left.Equals(right);
        }

        public static bool operator !=(Energy left,Energy right){
            return !left.Equals(right);
        }

        public static bool operator <(Energy left,Energy right){
            return left.CompareTo(right)<0;
        }

        public static bool operator >(Energy left,Energy right){
            return left.CompareTo(right)>0;
        }

        public static bool operator <=(Energy left,Energy right){
            return left.CompareTo(right)<=0;
        }

        public static bool operator >=(Energy left,Energy right){
            return left.CompareTo(right)>=0;
        }
    }
}
