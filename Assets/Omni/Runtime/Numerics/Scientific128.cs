using System;
using System.Globalization;

namespace Omni.Numerics{
    /// <summary>
    /// 128-bitの10進係数と固定仕様の10進指数で、非常に広い桁域を表す内部数値です。
    /// 係数は最大38桁、39桁目以降は最近接偶数へ丸めます。
    /// </summary>
    internal readonly struct Scientific128:IEquatable<Scientific128>,IComparable<Scientific128>{
        private const int MaxSignificantDigits=38;
        private const int MaxInputLength=4096;
        private const ulong PowerOfTen38Low=687399551400673280UL;
        private const ulong PowerOfTen38High=5421010862427522170UL;

        private readonly ulong m_CoefficientLow;
        private readonly ulong m_CoefficientHigh;
        private readonly int m_Exponent10;
        private readonly bool m_IsNegative;

        private Scientific128(ulong coefficientLow,ulong coefficientHigh,int exponent10,bool isNegative){
            this.m_CoefficientLow=coefficientLow;
            this.m_CoefficientHigh=coefficientHigh;
            this.m_Exponent10=exponent10;
            this.m_IsNegative=isNegative&&(coefficientLow!=0UL||coefficientHigh!=0UL);
        }

        public static Scientific128 Zero{
            get{
                return default;
            }
        }

        public bool IsZero{
            get{
                return this.m_CoefficientLow==0UL&&this.m_CoefficientHigh==0UL;
            }
        }

        public bool IsNegative{
            get{
                return this.m_IsNegative;
            }
        }

        public static Scientific128 FromPositiveUInt64(ulong value){
            if(value==0UL){
                return Zero;
            }

            return CreateCanonical(value,0UL,0,false);
        }

        public static Scientific128 FromCanonicalPositive(
            ulong coefficientLow,ulong coefficientHigh,int exponent10){
            if(coefficientLow==0UL&&coefficientHigh==0UL){
                return Zero;
            }

            return new Scientific128(coefficientLow,coefficientHigh,exponent10,false);
        }

        public static bool TryParse(string text,out Scientific128 value){
            value=Zero;
            if(text==null||text.Length==0||text.Length>MaxInputLength){
                return false;
            }

            int start=0;
            int end=text.Length;
            while(start<end&&char.IsWhiteSpace(text[start])){
                start++;
            }
            while(end>start&&char.IsWhiteSpace(text[end-1])){
                end--;
            }
            if(start==end){
                return false;
            }

            bool isNegative=false;
            if(text[start]=='+'||text[start]=='-'){
                isNegative=text[start]=='-';
                start++;
                if(start==end){
                    return false;
                }
            }

            ulong coefficientLow=0UL;
            ulong coefficientHigh=0UL;
            int significantDigitCount=0;
            int fractionalDigitCount=0;
            int droppedDigitCount=0;
            int firstDroppedDigit=-1;
            bool droppedTailIsNonZero=false;
            bool hasDigit=false;
            bool hasDecimalPoint=false;
            bool significantStarted=false;
            int index=start;
            for(;index<end;index++){
                char current=text[index];
                if(current=='e'||current=='E'){
                    break;
                }
                if(current=='.'){
                    if(hasDecimalPoint){
                        return false;
                    }
                    hasDecimalPoint=true;
                    continue;
                }
                if(current<'0'||current>'9'){
                    return false;
                }

                hasDigit=true;
                int digit=current-'0';
                if(hasDecimalPoint){
                    fractionalDigitCount++;
                }
                if(!significantStarted){
                    if(digit==0){
                        continue;
                    }
                    significantStarted=true;
                }

                significantDigitCount++;
                if(significantDigitCount<=MaxSignificantDigits){
                    if(!TryMultiplyByTenAndAdd(
                            coefficientLow,coefficientHigh,(uint)digit,
                            out coefficientLow,out coefficientHigh)){
                        return false;
                    }
                }else{
                    droppedDigitCount++;
                    if(firstDroppedDigit<0){
                        firstDroppedDigit=digit;
                    }else if(digit!=0){
                        droppedTailIsNonZero=true;
                    }
                }
            }

            if(!hasDigit){
                return false;
            }

            long explicitExponent=0L;
            if(index<end){
                index++;
                if(index==end){
                    return false;
                }

                bool exponentIsNegative=false;
                if(text[index]=='+'||text[index]=='-'){
                    exponentIsNegative=text[index]=='-';
                    index++;
                    if(index==end){
                        return false;
                    }
                }

                long exponentMagnitude=0L;
                bool hasExponentDigit=false;
                for(;index<end;index++){
                    char current=text[index];
                    if(current<'0'||current>'9'){
                        return false;
                    }
                    hasExponentDigit=true;
                    int digit=current-'0';
                    if(exponentMagnitude>((long)int.MaxValue-digit)/10L){
                        return false;
                    }
                    exponentMagnitude=exponentMagnitude*10L+digit;
                }
                if(!hasExponentDigit){
                    return false;
                }
                explicitExponent=exponentIsNegative?-exponentMagnitude:exponentMagnitude;
            }

            if(!significantStarted){
                value=Zero;
                return true;
            }

            long exponent10=explicitExponent-fractionalDigitCount+droppedDigitCount;
            if(ShouldRoundUp(
                    firstDroppedDigit,droppedTailIsNonZero,(coefficientLow&1UL)!=0UL)){
                if(!TryIncrement(
                        coefficientLow,coefficientHigh,
                        out coefficientLow,out coefficientHigh)){
                    return false;
                }
                if(coefficientLow==PowerOfTen38Low&&coefficientHigh==PowerOfTen38High){
                    coefficientLow=1UL;
                    coefficientHigh=0UL;
                    exponent10+=MaxSignificantDigits;
                }
            }

            if(!TryCreateCanonical(
                    coefficientLow,coefficientHigh,exponent10,isNegative,out value)){
                value=Zero;
                return false;
            }
            return true;
        }

        public static bool TryScaleByPowerOfTen(
            Scientific128 source,int power,out Scientific128 result){
            if(source.IsZero){
                result=Zero;
                return true;
            }

            long exponent=(long)source.m_Exponent10+power;
            if(exponent<int.MinValue||exponent>int.MaxValue){
                result=Zero;
                return false;
            }
            result=new Scientific128(
                source.m_CoefficientLow,source.m_CoefficientHigh,(int)exponent,source.m_IsNegative);
            return true;
        }

        public static bool TryMultiply(
            Scientific128 left,Scientific128 right,out Scientific128 result){
            if(left.IsZero||right.IsZero){
                result=Zero;
                return true;
            }

            Span<byte> leftDigits=stackalloc byte[MaxSignificantDigits];
            Span<byte> rightDigits=stackalloc byte[MaxSignificantDigits];
            int leftLength=WriteDigits(
                left.m_CoefficientLow,left.m_CoefficientHigh,leftDigits);
            int rightLength=WriteDigits(
                right.m_CoefficientLow,right.m_CoefficientHigh,rightDigits);

            Span<int> product=stackalloc int[MaxSignificantDigits*2];
            product.Clear();
            for(int leftIndex=0;leftIndex<leftLength;leftIndex++){
                int leftPlace=leftLength-1-leftIndex;
                for(int rightIndex=0;rightIndex<rightLength;rightIndex++){
                    int rightPlace=rightLength-1-rightIndex;
                    product[leftPlace+rightPlace]+=leftDigits[leftIndex]*rightDigits[rightIndex];
                }
            }
            for(int place=0;place<product.Length-1;place++){
                product[place+1]+=product[place]/10;
                product[place]%=10;
            }

            int highest=product.Length-1;
            while(highest>0&&product[highest]==0){
                highest--;
            }
            int productDigitCount=highest+1;
            int droppedDigitCount=Math.Max(0,productDigitCount-MaxSignificantDigits);
            int lowestRetainedPlace=droppedDigitCount;
            ulong coefficientLow=0UL;
            ulong coefficientHigh=0UL;
            for(int place=highest;place>=lowestRetainedPlace;place--){
                if(!TryMultiplyByTenAndAdd(
                        coefficientLow,coefficientHigh,(uint)product[place],
                        out coefficientLow,out coefficientHigh)){
                    result=Zero;
                    return false;
                }
            }

            if(droppedDigitCount>0){
                int firstDroppedDigit=product[droppedDigitCount-1];
                bool droppedTailIsNonZero=false;
                for(int place=droppedDigitCount-2;place>=0;place--){
                    if(product[place]!=0){
                        droppedTailIsNonZero=true;
                        break;
                    }
                }
                if(ShouldRoundUp(
                        firstDroppedDigit,droppedTailIsNonZero,(coefficientLow&1UL)!=0UL)){
                    if(!TryIncrement(
                            coefficientLow,coefficientHigh,
                            out coefficientLow,out coefficientHigh)){
                        result=Zero;
                        return false;
                    }
                }
            }

            long exponent10=(long)left.m_Exponent10+right.m_Exponent10+droppedDigitCount;
            if(coefficientLow==PowerOfTen38Low&&coefficientHigh==PowerOfTen38High){
                coefficientLow=1UL;
                coefficientHigh=0UL;
                exponent10+=MaxSignificantDigits;
            }
            return TryCreateCanonical(
                coefficientLow,coefficientHigh,exponent10,
                left.m_IsNegative!=right.m_IsNegative,out result);
        }

        public int CompareTo(Scientific128 other){
            if(this.IsZero){
                return other.IsZero?0:(other.m_IsNegative?1:-1);
            }
            if(other.IsZero){
                return this.m_IsNegative?-1:1;
            }
            if(this.m_IsNegative!=other.m_IsNegative){
                return this.m_IsNegative?-1:1;
            }

            int magnitudeComparison=CompareMagnitude(this,other);
            return this.m_IsNegative?-magnitudeComparison:magnitudeComparison;
        }

        public bool Equals(Scientific128 other){
            return this.m_CoefficientLow==other.m_CoefficientLow&&
                this.m_CoefficientHigh==other.m_CoefficientHigh&&
                this.m_Exponent10==other.m_Exponent10&&
                this.m_IsNegative==other.m_IsNegative;
        }

        public override bool Equals(object obj){
            return obj is Scientific128 other&&this.Equals(other);
        }

        public override int GetHashCode(){
            unchecked{
                int hash=this.m_CoefficientLow.GetHashCode();
                hash=(hash*397)^this.m_CoefficientHigh.GetHashCode();
                hash=(hash*397)^this.m_Exponent10;
                hash=(hash*397)^this.m_IsNegative.GetHashCode();
                return hash;
            }
        }

        public override string ToString(){
            if(this.IsZero){
                return "0";
            }

            var buffer=new char[MaxSignificantDigits];
            int start=WriteDigits(
                this.m_CoefficientLow,this.m_CoefficientHigh,buffer);
            string coefficient=new string(buffer,start,buffer.Length-start);
            string sign=this.m_IsNegative?"-":string.Empty;
            if(this.m_Exponent10==0){
                return sign+coefficient;
            }
            return sign+coefficient+"e"+
                this.m_Exponent10.ToString(CultureInfo.InvariantCulture);
        }

        public static bool operator ==(Scientific128 left,Scientific128 right){
            return left.Equals(right);
        }

        public static bool operator !=(Scientific128 left,Scientific128 right){
            return !left.Equals(right);
        }

        private static Scientific128 CreateCanonical(
            ulong coefficientLow,ulong coefficientHigh,int exponent10,bool isNegative){
            if(!TryCreateCanonical(
                    coefficientLow,coefficientHigh,exponent10,isNegative,out Scientific128 value)){
                throw new OverflowException("Scientific128 exponent is outside the fixed Int32 range.");
            }
            return value;
        }

        private static bool TryCreateCanonical(
            ulong coefficientLow,
            ulong coefficientHigh,
            long exponent10,
            bool isNegative,
            out Scientific128 value){
            if(coefficientLow==0UL&&coefficientHigh==0UL){
                value=Zero;
                return true;
            }

            while(true){
                DivideByTen(
                    coefficientLow,coefficientHigh,
                    out ulong quotientLow,out ulong quotientHigh,out uint remainder);
                if(remainder!=0U){
                    break;
                }
                coefficientLow=quotientLow;
                coefficientHigh=quotientHigh;
                exponent10++;
            }
            if(exponent10<int.MinValue||exponent10>int.MaxValue){
                value=Zero;
                return false;
            }

            value=new Scientific128(
                coefficientLow,coefficientHigh,(int)exponent10,isNegative);
            return true;
        }

        private static bool ShouldRoundUp(
            int firstDroppedDigit,bool droppedTailIsNonZero,bool retainedIsOdd){
            return firstDroppedDigit>5||
                firstDroppedDigit==5&&(droppedTailIsNonZero||retainedIsOdd);
        }

        private static int CompareMagnitude(Scientific128 left,Scientific128 right){
            Span<byte> leftDigits=stackalloc byte[MaxSignificantDigits];
            Span<byte> rightDigits=stackalloc byte[MaxSignificantDigits];
            int leftLength=WriteDigits(
                left.m_CoefficientLow,left.m_CoefficientHigh,leftDigits);
            int rightLength=WriteDigits(
                right.m_CoefficientLow,right.m_CoefficientHigh,rightDigits);
            long leftOrder=(long)leftLength+left.m_Exponent10;
            long rightOrder=(long)rightLength+right.m_Exponent10;
            if(leftOrder!=rightOrder){
                return leftOrder<rightOrder?-1:1;
            }

            int compareLength=Math.Max(leftLength,rightLength);
            for(int index=0;index<compareLength;index++){
                int leftDigit=index<leftLength?leftDigits[index]:0;
                int rightDigit=index<rightLength?rightDigits[index]:0;
                if(leftDigit!=rightDigit){
                    return leftDigit<rightDigit?-1:1;
                }
            }
            return 0;
        }

        private static int WriteDigits(ulong low,ulong high,Span<byte> destination){
            int start=destination.Length;
            do{
                DivideByTen(low,high,out low,out high,out uint remainder);
                destination[--start]=(byte)remainder;
            }while(low!=0UL||high!=0UL);

            int length=destination.Length-start;
            destination.Slice(start,length).CopyTo(destination);
            return length;
        }

        private static int WriteDigits(ulong low,ulong high,char[] destination){
            int start=destination.Length;
            do{
                DivideByTen(low,high,out low,out high,out uint remainder);
                destination[--start]=(char)('0'+remainder);
            }while(low!=0UL||high!=0UL);
            return start;
        }

        private static bool TryMultiplyByTenAndAdd(
            ulong low,
            ulong high,
            uint addend,
            out ulong resultLow,
            out ulong resultHigh){
            uint word0=(uint)low;
            uint word1=(uint)(low>>32);
            uint word2=(uint)high;
            uint word3=(uint)(high>>32);

            ulong current=(ulong)word0*10UL+addend;
            uint resultWord0=(uint)current;
            ulong carry=current>>32;
            current=(ulong)word1*10UL+carry;
            uint resultWord1=(uint)current;
            carry=current>>32;
            current=(ulong)word2*10UL+carry;
            uint resultWord2=(uint)current;
            carry=current>>32;
            current=(ulong)word3*10UL+carry;
            uint resultWord3=(uint)current;
            carry=current>>32;

            resultLow=resultWord0|((ulong)resultWord1<<32);
            resultHigh=resultWord2|((ulong)resultWord3<<32);
            return carry==0UL;
        }

        private static bool TryIncrement(
            ulong low,ulong high,out ulong resultLow,out ulong resultHigh){
            resultLow=low+1UL;
            resultHigh=high;
            if(resultLow==0UL){
                resultHigh++;
                if(resultHigh==0UL){
                    return false;
                }
            }
            return true;
        }

        private static void DivideByTen(
            ulong low,
            ulong high,
            out ulong quotientLow,
            out ulong quotientHigh,
            out uint remainder){
            uint word0=(uint)low;
            uint word1=(uint)(low>>32);
            uint word2=(uint)high;
            uint word3=(uint)(high>>32);
            ulong carry=0UL;

            ulong current=(carry<<32)|word3;
            uint quotientWord3=(uint)(current/10UL);
            carry=current%10UL;
            current=(carry<<32)|word2;
            uint quotientWord2=(uint)(current/10UL);
            carry=current%10UL;
            current=(carry<<32)|word1;
            uint quotientWord1=(uint)(current/10UL);
            carry=current%10UL;
            current=(carry<<32)|word0;
            uint quotientWord0=(uint)(current/10UL);
            carry=current%10UL;

            quotientLow=quotientWord0|((ulong)quotientWord1<<32);
            quotientHigh=quotientWord2|((ulong)quotientWord3<<32);
            remainder=(uint)carry;
        }
    }
}
