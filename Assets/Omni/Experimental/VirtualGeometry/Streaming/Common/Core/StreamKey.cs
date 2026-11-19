using System;

namespace Omni.Streaming{
    /// <summary>
    /// ストリーミングするデータの論理キー(どこ)。層(高さ・色などの種類)+ 空間キー(面・階層・格子番号)。
    /// 空間キーは四分木の1マス: 面 Face、階層 Level(0〜<see cref="MaximumLevel"/>)、格子番号 X・Y(0〜2^Level−1)。
    /// 面の番号の意味は利用者が決める(VG の地形は、球が cube-sphere の 0〜5、平面が 2 を使い、そのまま写す)。階層が 31 を超える Cell は表せない(<see cref="TryChild"/> が false を返す)。
    /// 中身(何)を指す <see cref="ContentId"/> とは別: 同じ中身を複数のキーが共有できる。
    /// </summary>
    public readonly struct StreamKey:IEquatable<StreamKey>,IComparable<StreamKey>{
        public const int MaximumLevel=31;

        public readonly uint Layer;
        public readonly byte Face;
        public readonly byte Level;
        public readonly uint X;
        public readonly uint Y;

        public StreamKey(uint layer,int face,int level,uint x,uint y){
            if(face<0||face>byte.MaxValue){throw new ArgumentOutOfRangeException(nameof(face));}
            if(level<0||level>MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            ulong side=1UL<<level;
            if(x>=side){throw new ArgumentOutOfRangeException(nameof(x),"x is outside the level.");}
            if(y>=side){throw new ArgumentOutOfRangeException(nameof(y),"y is outside the level.");}
            this.Layer=layer;this.Face=(byte)face;this.Level=(byte)level;this.X=x;this.Y=y;
        }

        public static StreamKey Root(uint layer,int face)=>new StreamKey(layer,face,0,0,0);

        /// <summary>子(index は 0〜3。bit0 が x、bit1 が y)。階層が上限なら false。</summary>
        public bool TryChild(int index,out StreamKey child){
            child=default;
            if(index<0||index>3||this.Level>=MaximumLevel){return false;}
            child=new StreamKey(this.Layer,this.Face,this.Level+1,(this.X<<1)|(uint)(index&1),(this.Y<<1)|(uint)((index>>1)&1));
            return true;
        }

        public StreamKey Child(int index){
            if(!this.TryChild(index,out StreamKey child)){throw new InvalidOperationException("The key has no such child.");}
            return child;
        }

        public bool TryParent(out StreamKey parent){
            parent=default;
            if(this.Level==0){return false;}
            parent=new StreamKey(this.Layer,this.Face,this.Level-1,this.X>>1,this.Y>>1);
            return true;
        }

        /// <summary>この階層の親から見て何番目の子か(0〜3)。root は 0。</summary>
        public int ChildIndex=>(int)((this.X&1u)|((this.Y&1u)<<1));

        /// <summary>同じ面・階層・格子で、層だけ違うキー。</summary>
        public StreamKey WithLayer(uint layer)=>new StreamKey(layer,this.Face,this.Level,this.X,this.Y);

        /// <summary>このキーが ancestor の子孫(または同じ)か。層と面が同じで、階層が深く、格子番号が祖先の範囲に入る。</summary>
        public bool IsWithin(in StreamKey ancestor){
            if(this.Layer!=ancestor.Layer||this.Face!=ancestor.Face||this.Level<ancestor.Level){return false;}
            int shift=this.Level-ancestor.Level;
            return (this.X>>shift)==ancestor.X&&(this.Y>>shift)==ancestor.Y;
        }

        public bool Equals(StreamKey other)=>this.Layer==other.Layer&&this.Face==other.Face&&this.Level==other.Level&&this.X==other.X&&this.Y==other.Y;
        public override bool Equals(object obj)=>obj is StreamKey other&&this.Equals(other);
        public override int GetHashCode(){
            unchecked{
                uint h=this.Layer*0x9e3779b1u;
                h^=((uint)this.Face<<24)|((uint)this.Level<<16);
                h=(h^(h>>15))*0x85ebca6bu;h^=this.X;
                h=(h^(h>>13))*0xc2b2ae35u;h^=this.Y;
                h^=h>>16;
                return (int)h;
            }
        }

        /// <summary>層・面・階層・Y・X の順(整列と再現性のため。コンテナの並びは <see cref="SpatialOrder"/> が決める)。</summary>
        public int CompareTo(StreamKey other){
            int c=this.Layer.CompareTo(other.Layer);if(c!=0){return c;}
            c=this.Face.CompareTo(other.Face);if(c!=0){return c;}
            c=this.Level.CompareTo(other.Level);if(c!=0){return c;}
            c=this.Y.CompareTo(other.Y);if(c!=0){return c;}
            return this.X.CompareTo(other.X);
        }

        public static bool operator==(StreamKey a,StreamKey b)=>a.Equals(b);
        public static bool operator!=(StreamKey a,StreamKey b)=>!a.Equals(b);
        public override string ToString()=>"L"+this.Layer+"/F"+this.Face+"/"+this.Level+"/"+this.X+"/"+this.Y;
    }

    /// <summary>四分木の1マスの並び順。近いマスを連続させて、1回の範囲取得でまとめて取れるようにする(コンテナの並べ方)。</summary>
    public static class SpatialOrder{
        /// <summary>階層 level の格子 (x, y) の Hilbert 曲線上の位置(0〜4^level−1)。隣り合う位置は空間でも隣り合う。</summary>
        public static ulong Hilbert(int level,uint x,uint y){
            if(level<0||level>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            ulong side=1UL<<level;
            if(x>=side||y>=side){throw new ArgumentOutOfRangeException(nameof(x));}
            ulong rx,ry,d=0;
            ulong px=x,py=y;
            for(ulong s=side>>1;s>0;s>>=1){
                rx=(px&s)>0?1UL:0UL;
                ry=(py&s)>0?1UL:0UL;
                d+=s*s*((3UL*rx)^ry);
                // 象限の向きを揃える(回転・反転)。
                if(ry==0){
                    if(rx==1){px=side-1-px;py=side-1-py;}
                    ulong t=px;px=py;py=t;
                }
            }
            return d;
        }

        /// <summary>Hilbert の位置から格子 (x, y) へ戻す。</summary>
        public static void InverseHilbert(int level,ulong d,out uint x,out uint y){
            if(level<0||level>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            ulong side=1UL<<level;
            if(d>=side*side){throw new ArgumentOutOfRangeException(nameof(d));}
            ulong rx,ry,t=d,px=0,py=0;
            for(ulong s=1;s<side;s<<=1){
                rx=1&(t/2);
                ry=1&(t^rx);
                if(ry==0){
                    if(rx==1){px=s-1-px;py=s-1-py;}
                    ulong tmp=px;px=py;py=tmp;
                }
                px+=s*rx;py+=s*ry;
                t/=4;
            }
            x=(uint)px;y=(uint)py;
        }
    }
}
