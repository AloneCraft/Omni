using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World{
    /// <summary>面IDを含まない、等角cubeのdyadic標本。面境界・角・異LODの同じ点は同じkeyへ正規化する。</summary>
    public readonly struct PlanetSharedVertexKey:IEquatable<PlanetSharedVertexKey>{
        // 格子座標は固定長の 128 ビット整数で持つ(BigInteger だと 1 回の Create で約 22 回ヒープを確保した)。
        internal readonly PlanetLatticeInt LatticeX,LatticeY,LatticeZ;
        public BigInteger X=>LatticeX.ToBigInteger();
        public BigInteger Y=>LatticeY.ToBigInteger();
        public BigInteger Z=>LatticeZ.ToBigInteger();
        public readonly int Shift;
        private PlanetSharedVertexKey(PlanetLatticeInt x,PlanetLatticeInt y,PlanetLatticeInt z,int shift){
            while(shift>0&&x.IsEven&&y.IsEven&&z.IsEven){x=x.ShiftRightOne();y=y.ShiftRightOne();z=z.ShiftRightOne();shift--;}
            LatticeX=x;LatticeY=y;LatticeZ=z;Shift=shift;
        }
        public static PlanetSharedVertexKey Create(in PlanetCellKey cell,int quads,int x,int y){
            if(quads<1||(quads&(quads-1))!=0||x<0||x>quads||y<0||y>quads||cell.Face<0||cell.Face>=6){throw new ArgumentException("A dyadic planet lattice point is required.");}
            int bits=0;for(int q=quads;q>1;q>>=1){bits++;}int shift=cell.Level+bits;
            if(shift+2>L.Scalar.FractionalBits){throw new ArgumentOutOfRangeException(nameof(quads));}
            PlanetLatticeInt cells=PlanetLatticeInt.PowerOfTwo(shift);
            PlanetLatticeInt cx=PlanetLatticeInt.FromCoordinate(in cell.X),cy=PlanetLatticeInt.FromCoordinate(in cell.Y);
            // u = 2*(cx*quads+x) - cells、v = 2*(cy*quads+y) - cells(quads は 2 のべきなので乗算はシフト)。
            PlanetLatticeInt u=Subtract(PlanetLatticeInt.Add(cx.ShiftLeft(bits),PlanetLatticeInt.FromInt(x)).ShiftLeft(1),in cells);
            PlanetLatticeInt v=Subtract(PlanetLatticeInt.Add(cy.ShiftLeft(bits),PlanetLatticeInt.FromInt(y)).ShiftLeft(1),in cells);
            var normal=CubeSphere.Normal(cell.Face);var axisU=CubeSphere.U(cell.Face);var axisV=CubeSphere.V(cell.Face);
            return new PlanetSharedVertexKey(Component(in cells,in u,in v,normal.x,axisU.x,axisV.x),Component(in cells,in u,in v,normal.y,axisU.y,axisV.y),Component(in cells,in u,in v,normal.z,axisU.z,axisV.z),shift);
        }
        private static PlanetLatticeInt Subtract(PlanetLatticeInt a,in PlanetLatticeInt b)=>PlanetLatticeInt.Add(in a,b.Negate());
        private static PlanetLatticeInt Component(in PlanetLatticeInt cells,in PlanetLatticeInt u,in PlanetLatticeInt v,int normal,int axisU,int axisV){
            var sum=PlanetLatticeInt.Add(cells.Times(normal),u.Times(axisU));return PlanetLatticeInt.Add(in sum,v.Times(axisV));
        }
        public bool Equals(PlanetSharedVertexKey other)=>Shift==other.Shift&&LatticeX.Equals(other.LatticeX)&&LatticeY.Equals(other.LatticeY)&&LatticeZ.Equals(other.LatticeZ);
        public override bool Equals(object obj)=>obj is PlanetSharedVertexKey other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(LatticeX,LatticeY,LatticeZ,Shift);
        public bool TryDirection(out L.Vector3 direction){
            direction=default;BigInteger one=BigInteger.One<<Shift;
            if(!Component(X,one,Shift,out var x)||!Component(Y,one,Shift,out var y)||!Component(Z,one,Shift,out var z)||
                !L.Scalar.TryMultiply(in x,in x,out var xx)||!L.Scalar.TryMultiply(in y,in y,out var yy)||!L.Scalar.TryMultiply(in z,in z,out var zz)||
                !L.Scalar.TryAdd(in xx,in yy,out var xy)||!L.Scalar.TryAdd(in xy,in zz,out var squared)||!L.Scalar.TryReciprocalSqrt(in squared,out var inverse)||
                !L.Scalar.TryMultiply(in x,in inverse,out var nx)||!L.Scalar.TryMultiply(in y,in inverse,out var ny)||!L.Scalar.TryMultiply(in z,in inverse,out var nz)){return false;}
            direction=new L.Vector3(in nx,in ny,in nz);return true;
        }
        private static bool Component(BigInteger numerator,BigInteger one,int shift,out L.Scalar value){
            if(numerator==one){value=L.Scalar.One;return true;}
            if(numerator== -one){return L.Scalar.TrySubtract(L.Scalar.Zero,L.Scalar.One,out value);}
            return PlanetCellFrame.TryDyadicTangent(numerator,shift+2,out value);
        }
        /// <summary>
        /// 安定した頂点 ID(FNV-1a 64bit)。入力は「int 1、Shift、X/Y/Z それぞれの(長さ int、最小の 2 の補数・リトルエンディアン)」の順で、
        /// 以前のバイト列と 1 バイトも変えない(読み込み直しや要求順で ID が変わらない約束)。割り当てを出さないよう、バイト列は作らず、その場で畳み込む。
        /// </summary>
        internal ulong IdentityHash(){
            ulong hash=14695981039346656037UL;
            hash=MixInt(hash,1);hash=MixInt(hash,Shift);
            hash=MixPart(hash,in LatticeX);hash=MixPart(hash,in LatticeY);return MixPart(hash,in LatticeZ);
        }
        private static ulong MixByte(ulong hash,byte value)=>unchecked((hash^value)*1099511628211UL);
        private static ulong MixInt(ulong hash,int value){for(int i=0;i<4;i++){hash=MixByte(hash,unchecked((byte)(value>>(8*i))));}return hash;}
        private static ulong MixPart(ulong hash,in PlanetLatticeInt part){
            Span<byte> buffer=stackalloc byte[16];int length=part.WriteMinimalBytes(buffer);
            hash=MixInt(hash,length);for(int i=0;i<length;i++){hash=MixByte(hash,buffer[i]);}return hash;
        }
    }
    /// <summary>惑星固有の正本keyを汎用ID/Logical位置へ供給する。高さ未準備の頂点は登録しない。</summary>
    public sealed class PlanetSharedVertexCatalog{
        public delegate bool HeightQuery(in PlanetSharedVertexKey key,in L.Vector3 direction,out L.Scalar height);
        private readonly Guid domain;
        private readonly L.Vector3 origin;
        private readonly L.Scalar radius;
        public int Capacity{get;}
        private readonly Dictionary<ulong,PlanetSharedVertexKey> identities=new Dictionary<ulong,PlanetSharedVertexKey>();
        private readonly Dictionary<PlanetSharedVertexKey,L.Vector3> directions=new Dictionary<PlanetSharedVertexKey,L.Vector3>();
        public PlanetSharedVertexCatalog(Guid domain,in L.Vector3 origin,in L.Scalar radius,int capacity){
            if(domain==Guid.Empty||radius.CompareTo(L.Scalar.Zero)<=0||capacity<1){throw new ArgumentException("Planet identity, positive radius and capacity are required.");}this.domain=domain;this.origin=origin;this.radius=radius;Capacity=capacity;
        }
        public bool TryCreate(in PlanetSharedVertexKey key,ulong revision,HeightQuery query,out VirtualGeometrySharedVertex vertex){
            vertex=default;if(query==null){throw new ArgumentNullException(nameof(query));}
            if(!directions.TryGetValue(key,out var direction)){
                if(directions.Count>=Capacity){return false;}
                if(!key.TryDirection(out direction)){return false;}directions.Add(key,direction);
            }
            if(!query(in key,in direction,out L.Scalar height)){return false;}
            if(!L.Scalar.TryAdd(in radius,in height,out var distance)||distance.CompareTo(L.Scalar.Zero)<=0||
                !L.Vector3.TryScale(in direction,in distance,out var local)||!L.Vector3.TryAdd(in origin,in local,out var absolute)){return false;}
            // Stable across request order and reload. A collision is detected against the full exact key, never silently welded.
            ulong hash=key.IdentityHash();
            if(identities.TryGetValue(hash,out var previous)&&!previous.Equals(key)){throw new InvalidDataException("Planet shared vertex identity collision.");}
            identities[hash]=key;vertex=new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(domain,hash),revision,in absolute);return true;
        }
    }
}
