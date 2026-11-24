using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>箱の面 1 枚(外を向く面)。</summary>
    public struct BoxFace{
        /// <summary>箱の中心(配置の空間の座標)。</summary>
        public double3 Center;
        /// <summary>箱の 3 辺の半分。</summary>
        public double3 HalfSize;
        /// <summary>面の向き(0:+x、1:-x、2:+y、3:-y、4:+z、5:-z)。</summary>
        public int Direction;
        /// <summary>箱の分割数。</summary>
        public int Level;
        /// <summary>箱の役(<see cref="SubdivideNode"/> の Prototype)。</summary>
        public int Role;
        public ulong StableId;
    }

    /// <summary>
    /// <see cref="SubdivideNode"/> が出した箱の集まりから、隠れない面だけを取り出し、三角形にする。
    /// 立方体の箱どうしでは、面の先の升目が、同じ分割数の箱か、それを含むもっと大きい箱で埋まっていれば、その面は隠れるので作らない。
    /// 小さい箱が大きい箱の面に接していても、大きい箱の面は残す(一部しか覆われないため)。
    /// 立方体でない箱(割るのを止めた所の、残す子を囲む箱)は、面を隠さず、自分の面も隠さない(多めに作るが、穴は開かない)。
    /// 見るのは同じ集まりの箱だけ(区画の外は見ない。区画の境目の面は、隠れていても作る)。
    /// </summary>
    public static class BoxSurface{
        private static readonly int3[] Normals={new int3(1,0,0),new int3(-1,0,0),new int3(0,1,0),new int3(0,-1,0),new int3(0,0,1),new int3(0,0,-1)};
        // 面ごとに、cross(U, V) = 法線 となる 2 本の軸。この順で頂点を回すと、外から見て時計回り(Unity の表)になる。
        private static readonly int3[] AxisU={new int3(0,1,0),new int3(0,0,1),new int3(0,0,1),new int3(1,0,0),new int3(1,0,0),new int3(0,1,0)};
        private static readonly int3[] AxisV={new int3(0,0,1),new int3(0,1,0),new int3(1,0,0),new int3(0,0,1),new int3(0,1,0),new int3(1,0,0)};

        private readonly struct Key:IEquatable<Key>{
            public readonly long X,Y,Z;public readonly int Level;
            public Key(int level,long x,long y,long z){Level=level;X=x;Y=y;Z=z;}
            public bool Equals(Key other)=>X==other.X&&Y==other.Y&&Z==other.Z&&Level==other.Level;
            public override bool Equals(object obj)=>obj is Key other&&Equals(other);
            public override int GetHashCode()=>HashCode.Combine(X,Y,Z,Level);
        }

        /// <summary>
        /// 隠れない面を faces に足す。points の Rank を分割数、World を箱の中心、Scale を箱の 3 辺、Prototype を役として読む
        /// (<see cref="SubdivideNode"/> の出力)。足した面の数を返す。
        /// </summary>
        public static int CollectFaces(GridLayout3D layout,in PointSet points,List<BoxFace> faces){
            if(faces==null){throw new ArgumentNullException(nameof(faces));}
            int count=points.Length;
            if(count==0){return 0;}
            var keys=new Key[count];
            var cube=new bool[count];
            var set=new HashSet<Key>();
            int minLevel=int.MaxValue;
            for(int i=0;i<count;i++){
                int level=(int)points.Rank[i];
                double size=layout.RegionSize(level);
                double3 c=points.World[i]/size;
                keys[i]=new Key(level,(long)math.floor(c.x),(long)math.floor(c.y),(long)math.floor(c.z));
                float3 s=points.Scale[i];
                cube[i]=s.x==(float)size&&s.y==(float)size&&s.z==(float)size;
                if(cube[i]){set.Add(keys[i]);minLevel=math.min(minLevel,level);}
            }
            int added=0;
            for(int i=0;i<count;i++){
                Key key=keys[i];
                for(int d=0;d<6;d++){
                    int3 n=Normals[d];
                    if(cube[i]&&Covered(set,key.Level,minLevel,key.X+n.x,key.Y+n.y,key.Z+n.z)){continue;}
                    faces.Add(new BoxFace{
                        Center=points.World[i],HalfSize=(double3)points.Scale[i]*0.5,Direction=d,Level=key.Level,
                        Role=points.Prototype[i],StableId=points.StableId[i],
                    });
                    added++;
                }
            }
            return added;
        }

        private static bool Covered(HashSet<Key> set,int level,int minLevel,long x,long y,long z){
            for(int l=level;l>=minLevel;l--){
                int shift=level-l;
                if(set.Contains(new Key(l,x>>shift,y>>shift,z>>shift))){return true;}
            }
            return false;
        }

        /// <summary>
        /// 面 1 枚を、頂点 4 つと三角形 2 つとして足す。位置は origin からの差(float)。法線は面の向き。
        /// 足した頂点の番号は vertices の今の長さから始まる。
        /// </summary>
        public static void AppendFace(in BoxFace face,double3 origin,List<float3> vertices,List<float3> normals,List<int> indices){
            int d=face.Direction;
            if((uint)d>5u){throw new ArgumentOutOfRangeException(nameof(face),"面の向きは 0〜5 です。");}
            double3 n=(double3)Normals[d],u=(double3)AxisU[d]*face.HalfSize,v=(double3)AxisV[d]*face.HalfSize;
            double3 c=face.Center+n*face.HalfSize-origin;
            int start=vertices.Count;
            vertices.Add((float3)(c-u-v));vertices.Add((float3)(c+u-v));vertices.Add((float3)(c+u+v));vertices.Add((float3)(c-u+v));
            var normal=(float3)n;
            normals.Add(normal);normals.Add(normal);normals.Add(normal);normals.Add(normal);
            indices.Add(start);indices.Add(start+1);indices.Add(start+2);
            indices.Add(start);indices.Add(start+2);indices.Add(start+3);
        }
    }
}
