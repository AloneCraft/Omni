using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// streaming archive(版 5)の page の中身。Nanite と同じく、頂点を cluster ごとに持ち、位置・UV は cluster の範囲に合わせた幅の整数、index は cluster 内の番号を必要な bit 数だけ詰める。
    /// 量子化の格子は asset 共通(位置は archive の bounds を 21 bit、UV は archive の UV の範囲を 16 bit)なので、同じ頂点はどの cluster・page でも同じ整数になり、段の境目で割れない。
    /// 範囲(最小と幅)だけが cluster ごとに変わる。復号は、cluster ごとの頂点を page の中で整数のまま重複排除して 1 本の頂点配列にまとめる(GPU の pool は従来の page 単位の形)。
    /// 並び: [segmentCount u32][uvMode u8 + 3 byte の 0][cluster の header × segmentCount][cluster のデータ × segmentCount(それぞれ byte の境目で終わる)]。
    /// cluster の header(26 byte): vertexCount u16、indexCount u16、位置の最小 x・y・z(各 u32)、位置の幅の bit 数 x・y・z(各 u8)、index の形 u8、UV の最小 u・v(各 u16)、UV の幅の bit 数 u・v(各 u8)。
    /// cluster のデータ: 頂点ごとに [位置 x・y・z(各 bit 数)][法線の八面体 x・y(各 <see cref="NormalBits"/>)][UV 格子 u・v(各 bit 数)、または UV の float 2 個(各 32 bit)]、続けて index。
    /// index の形(1 byte): 下位 7 bit が bit 数なら、cluster 内の番号をその bit 数ずつ。最上位 bit が立っていれば差分の形: 頂点が最初に使われた順に並んでいるので、これまでの最大 + 1(N)を基準に、各 index を
    /// 5 bit の「N − 番号」(新しい頂点は 0 で、使うたびに N が 1 増える)で持つ。cluster の全 index の差が 32 未満に収まり、差分の形の方が小さいときだけ使う。
    /// </summary>
    internal static class VirtualGeometryPayloadCoder{
        public const int NormalBits=10;
        private const int HeaderBytes=8;
        private const int SegmentHeaderBytes=26;
        private const int NormalMaximum=(1<<(NormalBits-1))-1;
        private const int NormalBias=1<<(NormalBits-1);

        /// <summary>1 つの cluster の頂点と index が、頂点配列・index 配列のどこにあるか(index は cluster 内の番号)。</summary>
        public struct Segment{
            public int VertexStart,VertexCount,IndexStart,IndexCount;
        }

        // 復号の後の頂点を区別する値。同じ整数の組なら同じ頂点(位置の格子、法線の量子化、UV の格子または float のビット列)。
        private readonly struct Key:IEquatable<Key>{
            public readonly ulong Position;public readonly uint Normal,UvA,UvB;
            public Key(ulong position,uint normal,uint uvA,uint uvB){this.Position=position;this.Normal=normal;this.UvA=uvA;this.UvB=uvB;}
            public bool Equals(Key other)=>this.Position==other.Position&&this.Normal==other.Normal&&this.UvA==other.UvA&&this.UvB==other.UvB;
            public override bool Equals(object obj)=>obj is Key other&&this.Equals(other);
            public override int GetHashCode(){
                ulong h=this.Position*0x9E3779B97F4A7C15ul;h^=((ulong)this.Normal<<32|this.UvA)*0xC2B2AE3D27D4EB4Ful;h^=(ulong)this.UvB*0x165667B19E3779F9ul;
                return (int)(h^(h>>32));
            }
        }

        private const int DeltaBits=5;
        private const int DeltaFlag=0x80;

        // 頂点が最初に使われた順に並んでいて(新しい頂点の番号は常に N)、すべての index が N から 31 以内にあるか。
        private static bool CanDeltaEncode(uint[] indices,Segment segment){
            uint nextNew=0;
            for(int i=segment.IndexStart;i<segment.IndexStart+segment.IndexCount;i++){
                uint v=indices[i];
                if(v>nextNew){return false;}
                if(v==nextNew){nextNew++;}else if(nextNew-v>=1u<<DeltaBits){return false;}
            }
            return true;
        }

        private static int Bits(uint range){int bits=0;while(range>0){bits++;range>>=1;}return bits;}

        private static uint EncodeNormalBits(Vector3 normal){
            VirtualGeometryVertexCompression.EncodeOctahedral(normal,out float x,out float y);
            uint qx=(uint)(Mathf.Round(Mathf.Clamp(x,-1f,1f)*NormalMaximum)+NormalBias);
            uint qy=(uint)(Mathf.Round(Mathf.Clamp(y,-1f,1f)*NormalMaximum)+NormalBias);
            return qx|(qy<<NormalBits);
        }

        private static Vector3 DecodeNormalBits(uint packed){
            uint mask=(1u<<NormalBits)-1u;
            float x=Mathf.Max(((int)(packed&mask)-NormalBias)/(float)NormalMaximum,-1f);
            float y=Mathf.Max(((int)((packed>>NormalBits)&mask)-NormalBias)/(float)NormalMaximum,-1f);
            return VirtualGeometryVertexCompression.DecodeOctahedral(x,y);
        }

        private sealed class BitWriter{
            private byte[] data=new byte[4096];private int length;private ulong accumulator;private int accumulated;
            public int Length=>this.length;
            public void Write(uint value,int bits){
                if(bits==0){return;}
                this.accumulator|=((ulong)value&((1ul<<bits)-1ul))<<this.accumulated;this.accumulated+=bits;
                while(this.accumulated>=8){this.Emit((byte)(this.accumulator&0xFF));this.accumulator>>=8;this.accumulated-=8;}
            }
            public void Align(){if(this.accumulated>0){this.Emit((byte)(this.accumulator&0xFF));this.accumulator=0;this.accumulated=0;}}
            private void Emit(byte value){if(this.length==this.data.Length){Array.Resize(ref this.data,this.data.Length*2);}this.data[this.length++]=value;}
            public void WriteBytes(byte[] source,int count){for(int i=0;i<count;i++){this.Emit(source[i]);}}
            public byte[] ToArray(){byte[] result=new byte[this.length];Array.Copy(this.data,result,this.length);return result;}
        }

        private ref struct BitReader{
            private readonly byte[] data;private int position;private readonly int end;private ulong accumulator;private int accumulated;
            public BitReader(byte[] data,int start,int end){this.data=data;this.position=start;this.end=end;this.accumulator=0;this.accumulated=0;}
            public uint Read(int bits){
                if(bits==0){return 0u;}
                while(this.accumulated<bits){
                    if(this.position>=this.end){throw new InvalidDataException("Geometry page bit stream is truncated.");}
                    this.accumulator|=(ulong)this.data[this.position++]<<this.accumulated;this.accumulated+=8;
                }
                uint value=(uint)(this.accumulator&((1ul<<bits)-1ul));this.accumulator>>=bits;this.accumulated-=bits;return value;
            }
        }

        /// <summary>
        /// vertices(cluster ごとに並べたもの)と indices(cluster 内の番号)を符号化する。decodedVertexCount は、<see cref="Decode"/> が返す頂点の数(整数で重複を除いた後)。
        /// uvGrid が false のときの UV は float のビット列のまま。
        /// </summary>
        public static byte[] Encode(VirtualGeometryPackedVertex[] vertices,uint[] indices,Segment[] segments,Vector3 positionMinimum,Vector3 positionExtent,bool uvGrid,Vector2 uvMinimum,float uvExtent,out int decodedVertexCount){
            int vertexTotal=vertices.Length;
            var x=new uint[vertexTotal];var y=new uint[vertexTotal];var z=new uint[vertexTotal];var normal=new uint[vertexTotal];var uvA=new uint[vertexTotal];var uvB=new uint[vertexTotal];
            for(int i=0;i<vertexTotal;i++){
                VirtualGeometryVertexCompression.QuantizePosition(vertices[i].Position,positionMinimum,positionExtent,out x[i],out y[i],out z[i]);
                normal[i]=EncodeNormalBits(vertices[i].Normal);
                if(uvGrid){
                    uvA[i]=VirtualGeometryVertexCompression.QuantizeUv(vertices[i].UV.x,uvMinimum.x,uvExtent);uvB[i]=VirtualGeometryVertexCompression.QuantizeUv(vertices[i].UV.y,uvMinimum.y,uvExtent);
                }else{
                    uvA[i]=unchecked((uint)BitConverter.SingleToInt32Bits(vertices[i].UV.x));uvB[i]=unchecked((uint)BitConverter.SingleToInt32Bits(vertices[i].UV.y));
                }
            }
            var distinct=new HashSet<Key>();
            for(int i=0;i<vertexTotal;i++){distinct.Add(new Key(x[i]|((ulong)y[i]<<21)|((ulong)z[i]<<42),normal[i],uvA[i],uvB[i]));}
            decodedVertexCount=distinct.Count;

            var headers=new BitWriter();var data=new BitWriter();
            foreach(Segment segment in segments){
                if(segment.VertexCount<=0||segment.VertexCount>ushort.MaxValue||segment.IndexCount<=0||segment.IndexCount>ushort.MaxValue||segment.IndexCount%3!=0){throw new InvalidDataException("A cluster is too large for the page payload format.");}
                uint lowX=uint.MaxValue,lowY=uint.MaxValue,lowZ=uint.MaxValue,highX=0,highY=0,highZ=0,lowU=uint.MaxValue,lowV=uint.MaxValue,highU=0,highV=0;
                for(int i=segment.VertexStart;i<segment.VertexStart+segment.VertexCount;i++){
                    lowX=Math.Min(lowX,x[i]);highX=Math.Max(highX,x[i]);lowY=Math.Min(lowY,y[i]);highY=Math.Max(highY,y[i]);lowZ=Math.Min(lowZ,z[i]);highZ=Math.Max(highZ,z[i]);
                    if(uvGrid){lowU=Math.Min(lowU,uvA[i]);highU=Math.Max(highU,uvA[i]);lowV=Math.Min(lowV,uvB[i]);highV=Math.Max(highV,uvB[i]);}
                }
                if(!uvGrid){lowU=0;lowV=0;}
                int bitsX=Bits(highX-lowX),bitsY=Bits(highY-lowY),bitsZ=Bits(highZ-lowZ);
                int bitsU=uvGrid?Bits(highU-lowU):0,bitsV=uvGrid?Bits(highV-lowV):0;
                int indexBits=Math.Max(1,Bits((uint)(segment.VertexCount-1)));
                bool deltaIndex=CanDeltaEncode(indices,segment)&&segment.IndexCount*DeltaBits<segment.IndexCount*indexBits;
                headers.Write((uint)segment.VertexCount,16);headers.Write((uint)segment.IndexCount,16);
                headers.Write(lowX,32);headers.Write(lowY,32);headers.Write(lowZ,32);
                headers.Write((uint)bitsX,8);headers.Write((uint)bitsY,8);headers.Write((uint)bitsZ,8);headers.Write((uint)(indexBits|(deltaIndex?DeltaFlag:0)),8);
                headers.Write(lowU,16);headers.Write(lowV,16);headers.Write((uint)bitsU,8);headers.Write((uint)bitsV,8);
                for(int i=segment.VertexStart;i<segment.VertexStart+segment.VertexCount;i++){
                    data.Write(x[i]-lowX,bitsX);data.Write(y[i]-lowY,bitsY);data.Write(z[i]-lowZ,bitsZ);
                    data.Write(normal[i]&((1u<<NormalBits)-1u),NormalBits);data.Write(normal[i]>>NormalBits,NormalBits);
                    if(uvGrid){data.Write(uvA[i]-lowU,bitsU);data.Write(uvB[i]-lowV,bitsV);}
                    else{data.Write(uvA[i],32);data.Write(uvB[i],32);}
                }
                uint nextNew=0;
                for(int i=segment.IndexStart;i<segment.IndexStart+segment.IndexCount;i++){
                    if(indices[i]>=(uint)segment.VertexCount){throw new InvalidDataException("A cluster index is outside the cluster vertices.");}
                    if(deltaIndex){
                        uint delta=indices[i]==nextNew?0u:nextNew-indices[i];
                        if(indices[i]==nextNew){nextNew++;}
                        data.Write(delta,DeltaBits);
                    }else{data.Write(indices[i],indexBits);}
                }
                data.Align();
            }
            var result=new BitWriter();
            result.Write((uint)segments.Length,32);result.Write(uvGrid?1u:0u,8);result.Write(0u,24);
            headers.Align();result.WriteBytes(headers.ToArray(),headers.Length);result.WriteBytes(data.ToArray(),data.Length);
            return result.ToArray();
        }

        /// <summary>
        /// 符号化した page を、頂点の配列と index の配列(頂点配列への番号)へ戻す。頂点の数と index の数は descriptor と一致しなければならない。
        /// 位置は <see cref="VirtualGeometryVertexCompression.DequantizePosition"/>、UV は格子の値から float へ復元する(GPU へ上げるとき、同じ格子へ丸め直す)。
        /// </summary>
        public static VirtualGeometryPagePayload Decode(byte[] bytes,VirtualGeometryPageDescriptor descriptor,Vector3 positionMinimum,Vector3 positionExtent,Vector2 uvMinimum,float uvExtent){
            if(bytes.Length<HeaderBytes){throw new InvalidDataException("Geometry page is shorter than its header.");}
            uint segmentCount=BitConverter.ToUInt32(bytes,0);bool uvGrid=bytes[4]==1;
            if(bytes[4]>1||bytes[5]!=0||bytes[6]!=0||bytes[7]!=0){throw new InvalidDataException("Geometry page header is invalid.");}
            if(uvGrid&&!VirtualGeometryVertexCompression.IsPackableExtent(uvExtent)){throw new InvalidDataException("Geometry page uses the UV grid but the archive has no UV range.");}
            long headerEnd=(long)HeaderBytes+(long)segmentCount*SegmentHeaderBytes;
            if(segmentCount==0||segmentCount>descriptor.IndexCount||headerEnd>bytes.Length){throw new InvalidDataException("Geometry page cluster table is invalid.");}
            var map=new Dictionary<Key,uint>();var vertices=new List<VirtualGeometryPackedVertex>(Math.Max(16,descriptor.VertexCount));
            var indices=new uint[descriptor.IndexCount];int indexCursor=0;
            int dataStart=(int)headerEnd;
            var local=new uint[256];
            for(int s=0;s<segmentCount;s++){
                int h=HeaderBytes+s*SegmentHeaderBytes;
                int vertexCount=BitConverter.ToUInt16(bytes,h),indexCount=BitConverter.ToUInt16(bytes,h+2);
                uint lowX=BitConverter.ToUInt32(bytes,h+4),lowY=BitConverter.ToUInt32(bytes,h+8),lowZ=BitConverter.ToUInt32(bytes,h+12);
                int bitsX=bytes[h+16],bitsY=bytes[h+17],bitsZ=bytes[h+18],indexForm=bytes[h+19];bool deltaIndex=(indexForm&DeltaFlag)!=0;int indexBits=deltaIndex?DeltaBits:indexForm;
                uint lowU=BitConverter.ToUInt16(bytes,h+20),lowV=BitConverter.ToUInt16(bytes,h+22);int bitsU=bytes[h+24],bitsV=bytes[h+25];
                if(vertexCount==0||indexCount==0||indexCount%3!=0||bitsX>21||bitsY>21||bitsZ>21||(indexForm&0x7F)<1||(indexForm&0x7F)>16||bitsU>16||bitsV>16||(!uvGrid&&(bitsU!=0||bitsV!=0))||
                    lowX>VirtualGeometryVertexCompression.PositionMask||lowY>VirtualGeometryVertexCompression.PositionMask||lowZ>VirtualGeometryVertexCompression.PositionMask||indexCursor+indexCount>indices.Length){
                    throw new InvalidDataException("Geometry page cluster header is invalid.");
                }
                long bits=(long)vertexCount*(bitsX+bitsY+bitsZ+2*NormalBits+(uvGrid?bitsU+bitsV:64))+(long)indexCount*indexBits;
                int length=checked((int)((bits+7)/8));
                if((long)dataStart+length>bytes.Length){throw new InvalidDataException("Geometry page cluster data is truncated.");}
                if(local.Length<vertexCount){local=new uint[Math.Max(vertexCount,local.Length*2)];}
                var reader=new BitReader(bytes,dataStart,dataStart+length);
                for(int v=0;v<vertexCount;v++){
                    uint x=lowX+reader.Read(bitsX),y=lowY+reader.Read(bitsY),z=lowZ+reader.Read(bitsZ);
                    if(x>VirtualGeometryVertexCompression.PositionMask||y>VirtualGeometryVertexCompression.PositionMask||z>VirtualGeometryVertexCompression.PositionMask){throw new InvalidDataException("Geometry page position is outside the grid.");}
                    uint normal=reader.Read(NormalBits);normal|=reader.Read(NormalBits)<<NormalBits;
                    uint uvA,uvB;
                    if(uvGrid){uvA=lowU+reader.Read(bitsU);uvB=lowV+reader.Read(bitsV);if(uvA>0xFFFF||uvB>0xFFFF){throw new InvalidDataException("Geometry page UV is outside the grid.");}}
                    else{uvA=reader.Read(32);uvB=reader.Read(32);}
                    var key=new Key(x|((ulong)y<<21)|((ulong)z<<42),normal,uvA,uvB);
                    if(!map.TryGetValue(key,out uint page)){
                        page=(uint)vertices.Count;map.Add(key,page);
                        Vector3 position=VirtualGeometryVertexCompression.DequantizePosition(x,y,z,positionMinimum,positionExtent);
                        Vector2 uv=uvGrid?new Vector2(VirtualGeometryVertexCompression.DequantizeUv(uvA,uvMinimum.x,uvExtent),VirtualGeometryVertexCompression.DequantizeUv(uvB,uvMinimum.y,uvExtent))
                            :new Vector2(BitConverter.Int32BitsToSingle(unchecked((int)uvA)),BitConverter.Int32BitsToSingle(unchecked((int)uvB)));
                        if(!float.IsFinite(uv.x)||!float.IsFinite(uv.y)){throw new InvalidDataException("Non-finite page vertex.");}
                        vertices.Add(new VirtualGeometryPackedVertex(position,DecodeNormalBits(normal),uv));
                    }
                    local[v]=page;
                }
                uint nextNew=0;
                for(int i=0;i<indexCount;i++){
                    uint index=reader.Read(indexBits);
                    if(deltaIndex){
                        if(index==0){index=nextNew++;}
                        else if(index>nextNew){throw new InvalidDataException("Page-local delta index is before the first vertex.");}
                        else{index=nextNew-index;}
                    }
                    if(index>=(uint)vertexCount){throw new InvalidDataException("Page-local index out of bounds.");}
                    indices[indexCursor++]=local[index];
                }
                dataStart+=length;
            }
            if(dataStart!=bytes.Length||indexCursor!=indices.Length||vertices.Count!=descriptor.VertexCount){throw new InvalidDataException("Geometry page counts do not match its descriptor.");}
            return new VirtualGeometryPagePayload(vertices.ToArray(),indices);
        }
    }
}
