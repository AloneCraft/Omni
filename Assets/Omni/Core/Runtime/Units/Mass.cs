using System;
using Omni.Numerics;

namespace Omni.Units{
    /// <summary>
    /// キログラムをSI正規単位とする非負の質量です。
    /// 座標用の固定小数点とは分離し、128-bit係数と10進指数で広い桁域を保持します。
    /// </summary>
    public readonly struct Mass:IEquatable<Mass>,IComparable<Mass>{
        private readonly Scientific128 m_Kilograms;

        private Mass(Scientific128 kilograms){
            this.m_Kilograms=kilograms;
        }

        /// <summary>質量0です。</summary>
        public static Mass Zero{
            get{
                return default;
            }
        }

        /// <summary>質量0ならtrueです。</summary>
        public bool IsZero{
            get{
                return this.m_Kilograms.IsZero;
            }
        }

        internal Scientific128 Kilograms{
            get{
                return this.m_Kilograms;
            }
        }

        /// <summary>キログラム表記を解析します。</summary>
        public static bool TryFromKilograms(string text,out Mass mass){
            if(!Scientific128.TryParse(text,out Scientific128 value)||value.IsNegative){
                mass=Zero;
                return false;
            }
            mass=new Mass(value);
            return true;
        }

        /// <summary>グラム表記を解析し、キログラムへ正規化します。</summary>
        public static bool TryFromGrams(string text,out Mass mass){
            if(!Scientific128.TryParse(text,out Scientific128 grams)||grams.IsNegative||
                !Scientific128.TryScaleByPowerOfTen(grams,-3,out Scientific128 kilograms)){
                mass=Zero;
                return false;
            }
            mass=new Mass(kilograms);
            return true;
        }

        public int CompareTo(Mass other){
            return this.m_Kilograms.CompareTo(other.m_Kilograms);
        }

        public bool Equals(Mass other){
            return this.m_Kilograms.Equals(other.m_Kilograms);
        }

        public override bool Equals(object obj){
            return obj is Mass other&&this.Equals(other);
        }

        public override int GetHashCode(){
            return this.m_Kilograms.GetHashCode();
        }

        /// <summary>キログラム単位の正規化済み10進科学表記を返します。</summary>
        public override string ToString(){
            return this.m_Kilograms.ToString();
        }

        public static bool operator ==(Mass left,Mass right){
            return left.Equals(right);
        }

        public static bool operator !=(Mass left,Mass right){
            return !left.Equals(right);
        }

        public static bool operator <(Mass left,Mass right){
            return left.CompareTo(right)<0;
        }

        public static bool operator >(Mass left,Mass right){
            return left.CompareTo(right)>0;
        }

        public static bool operator <=(Mass left,Mass right){
            return left.CompareTo(right)<=0;
        }

        public static bool operator >=(Mass left,Mass right){
            return left.CompareTo(right)>=0;
        }
    }
}
