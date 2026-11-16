using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 地表の岩の配置と形(Unity のオブジェクトを作らない、決定論の部分)。
    /// 立方体球の各面を 2^17 × 2^17 の区画(一辺 約 76 m)に分け、区画ごとに seed と区画の番号だけから岩を決める。
    /// どの区画も他の区画に依存しないので、カメラの近くの区画だけを作れる。保存する資産は無い。
    /// 岩の数は、地形の細部と同じ重み(<see cref="EarthReliefHeightProvider.Weight"/>。標高の格子の高さから決まる)に比例する:
    /// 海と海岸には置かず、低い平地は少なく、山地ほど多い。区画ごとに 0.2〜1.8 倍のばらつきを掛けて、岩の多い所と少ない所を作る。
    /// 岩の足元は地表の高さの正本(地表のメッシュとカメラの接地と同じ値)。
    /// 形は、少しゆらした球を何枚かの平面で切り落とした角張った塊(面ごとに法線が違う)。
    /// メッシュの頂点には、縮めて消すための足元の点と大きさを持たせる(EarthRock.shader が遠くで地面へ縮める)。
    /// </summary>
    public sealed class EarthGroundScatterModel{
        /// <summary>1 つの面を分ける数(2 の累乗)。区画の一辺は約 π/2 · R / N ≈ 76 m。</summary>
        public const int TilesPerFace=1<<17;
        /// <summary>起伏の重みが 1 の区画の、ばらつきを掛ける前の岩の数。</summary>
        public const int MaximumRocks=360;
        /// <summary>小さな岩の半径(m)の範囲(小さいほど多い。半径の対数が一様)。</summary>
        public const double RockRadiusMin=0.04,RockRadiusMax=0.7;
        /// <summary>巨礫の半径(m)の範囲と、起伏の重みが 1 の区画に巨礫が出る確率。</summary>
        public const double BoulderRadiusMin=1.2,BoulderRadiusMax=3.0,BoulderChance=0.6;
        /// <summary>この半径(m)未満の岩は、細分しない正二十面体にして頂点を節約する。</summary>
        public const double PebbleRadius=0.2;
        /// <summary>この半径(m)以上の岩は、2 回細分して輪郭をなめらかにする。</summary>
        public const double BoulderMeshRadius=1.0;
        public const uint DefaultSeed=0x5ca77e12u;

        /// <summary>岩 1 つ。X・Y・Z は足元の地面(天体座標、m)。</summary>
        public readonly struct Rock{
            public readonly double X,Y,Z;
            public readonly float Radius,Flatten,Tone,Yaw;
            public readonly uint Seed;
            public Rock(double x,double y,double z,float radius,float flatten,float tone,float yaw,uint seed){
                this.X=x;this.Y=y;this.Z=z;this.Radius=radius;this.Flatten=flatten;this.Tone=tone;this.Yaw=yaw;this.Seed=seed;
            }
        }

        /// <summary>区画の置き方。原点は区画の中心の地面(天体座標、m)、回転は X 東・Y 上・Z 北(局所 → 天体座標)。</summary>
        public readonly struct Frame{
            public readonly double X,Y,Z;
            public readonly Quaternion Rotation;
            private readonly double rx,ry,rz,ux,uy,uz,fx,fy,fz;
            public Frame(double x,double y,double z,Quaternion rotation){
                this.X=x;this.Y=y;this.Z=z;this.Rotation=rotation;
                // 回転は float の値をそのまま Logical へ渡すので、局所座標もその float の軸で求める(置き方と頂点の食い違いを作らない)。
                Vector3 r=rotation*Vector3.right,u=rotation*Vector3.up,f=rotation*Vector3.forward;
                this.rx=r.x;this.ry=r.y;this.rz=r.z;this.ux=u.x;this.uy=u.y;this.uz=u.z;this.fx=f.x;this.fy=f.y;this.fz=f.z;
            }
            /// <summary>天体座標の点を局所座標へ(倍精度で差を取ってから float にする)。</summary>
            public Vector3 Local(double bx,double by,double bz){
                double dx=bx-this.X,dy=by-this.Y,dz=bz-this.Z;
                return new Vector3((float)(dx*this.rx+dy*this.ry+dz*this.rz),(float)(dx*this.ux+dy*this.uy+dz*this.uz),(float)(dx*this.fx+dy*this.fy+dz*this.fz));
            }
        }

        private readonly IThreadSafePlanetHeightProvider heights,basis;
        private readonly double radius;
        private readonly uint seed;

        /// <param name="heights">地表の高さの正本(地表のメッシュと同じ)。<see cref="EarthReliefHeightProvider"/> なら、岩の数は細部を足す前の高さで決める。</param>
        public EarthGroundScatterModel(IThreadSafePlanetHeightProvider heights,double radiusMeters,uint seed=DefaultSeed){
            this.heights=heights??throw new ArgumentNullException(nameof(heights));
            this.basis=heights is EarthReliefHeightProvider relief?relief.Basis:heights;
            this.radius=radiusMeters;
            this.seed=seed;
        }

        /// <summary>使っている高さの正本。</summary>
        public IThreadSafePlanetHeightProvider Heights=>this.heights;
        /// <summary>区画の一辺(面の中心での長さ、m。どの区画もこれ以下)。</summary>
        public double TileSize=>Math.PI/2*this.radius/TilesPerFace;
        /// <summary>区画の中心から角までの、地表に沿った距離の上限(m)。</summary>
        public double TileHalfDiagonal=>this.TileSize*Math.Sqrt(0.5);

        // ── 区画の番号 ──
        // 面は 6 つ: 軸 k(0 = X、1 = Y、2 = Z)と向き(+ なら 2k、− なら 2k + 1)。面の中の座標 a, b(−1〜1)は、
        // 接する 2 軸(k + 1、k + 2)の方向の角度を等分する(区画の大きさが面の中で大きく変わらない)。

        public static long Key(int face,int ix,int iy)=>((long)face*TilesPerFace+ix)*TilesPerFace+iy;

        public static void FromKey(long key,out int face,out int ix,out int iy){
            iy=(int)(key%TilesPerFace);
            long rest=key/TilesPerFace;
            ix=(int)(rest%TilesPerFace);
            face=(int)(rest/TilesPerFace);
        }

        private static double Axis(int k,double x,double y,double z)=>k==0?x:k==1?y:z;

        /// <summary>単位方向(天体座標)がある区画の番号。</summary>
        public static long KeyAt(double x,double y,double z){
            double ax=Math.Abs(x),ay=Math.Abs(y),az=Math.Abs(z);
            int k=ax>=ay&&ax>=az?0:ay>=az?1:2;
            double major=Axis(k,x,y,z);
            int face=k*2+(major<0?1:0);
            double s=Math.Abs(major);
            double a=Math.Atan(Axis((k+1)%3,x,y,z)/s)*(4/Math.PI),b=Math.Atan(Axis((k+2)%3,x,y,z)/s)*(4/Math.PI);
            int ix=Math.Clamp((int)Math.Floor((a+1)*0.5*TilesPerFace),0,TilesPerFace-1);
            int iy=Math.Clamp((int)Math.Floor((b+1)*0.5*TilesPerFace),0,TilesPerFace-1);
            return Key(face,ix,iy);
        }

        /// <summary>区画の中の点(u, v は 0〜1)の単位方向(天体座標)。</summary>
        public static void Direction(long key,double u,double v,out double x,out double y,out double z){
            FromKey(key,out int face,out int ix,out int iy);
            int k=face/2;
            double sign=(face&1)==0?1:-1;
            double a=-1+2.0*(ix+u)/TilesPerFace,b=-1+2.0*(iy+v)/TilesPerFace;
            double p=Math.Tan(a*Math.PI/4),q=Math.Tan(b*Math.PI/4);
            var c=new double[3];
            c[k]=sign;c[(k+1)%3]=p;c[(k+2)%3]=q;
            double length=Math.Sqrt(c[0]*c[0]+c[1]*c[1]+c[2]*c[2]);
            x=c[0]/length;y=c[1]/length;z=c[2]/length;
        }

        public static void Center(long key,out double x,out double y,out double z)=>Direction(key,0.5,0.5,out x,out y,out z);

        /// <summary>2 つの単位方向の間の、地表に沿った距離(m、海面の球の上)。</summary>
        public double SurfaceDistance(double ax,double ay,double az,double bx,double by,double bz){
            double dx=ax-bx,dy=ay-by,dz=az-bz;
            double chord=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            return 2*this.radius*Math.Asin(Math.Min(1,chord*0.5));
        }

        /// <summary>地表の点の高さ(m)。地表の高さの正本を、全部の細かさで読む。</summary>
        public double GroundMeters(double x,double y,double z)=>this.heights.SampleHeightMeters(x,y,z,0);

        /// <summary>その方向の岩の多さ(0〜1)。地形の細部と同じ重み(海と海岸で 0)。</summary>
        public double Density(double x,double y,double z)=>EarthReliefHeightProvider.Weight(this.basis.SampleHeightMeters(x,y,z,0));

        /// <summary>区画の置き方(原点は区画の中心の地面)。</summary>
        public Frame FrameOf(long key){
            Center(key,out double ux,out double uy,out double uz);
            double r=this.radius+this.GroundMeters(ux,uy,uz);
            var up=new Vector3((float)ux,(float)uy,(float)uz);
            // 北 = 地軸(+Y)を、上に垂直な面へ写した向き。極では東西の軸(+X)で代える。
            Vector3 north=Vector3.up-up*Vector3.Dot(Vector3.up,up);
            if(north.sqrMagnitude<1e-10f){north=Vector3.right-up*Vector3.Dot(Vector3.right,up);}
            return new Frame(ux*r,uy*r,uz*r,Quaternion.LookRotation(north.normalized,up));
        }

        /// <summary>区画の岩。海と海岸には置かない。</summary>
        public List<Rock> Rocks(long key){
            var rocks=new List<Rock>();
            Center(key,out double cx,out double cy,out double cz);
            double density=this.Density(cx,cy,cz);
            if(density<=0){return rocks;}
            double cluster=0.2+1.6*Unit(this.Hash(key,1u));
            int count=(int)Math.Round(MaximumRocks*density*cluster);
            int boulders=Unit(this.Hash(key,2u))<BoulderChance*density?1+(int)(this.Hash(key,3u)%2u):0;
            for(int i=0;i<count+boulders;i++){
                bool big=i>=count;
                uint n=(uint)i;
                double u=Unit(this.Hash(key,1000u+n)),v=Unit(this.Hash(key,2000u+n));
                Direction(key,u,v,out double x,out double y,out double z);
                if(this.Density(x,y,z)<=0){continue;}
                double t=Unit(this.Hash(key,3000u+n));
                double size=big?BoulderRadiusMin+t*(BoulderRadiusMax-BoulderRadiusMin):RockRadiusMin*Math.Pow(RockRadiusMax/RockRadiusMin,t);
                double r=this.radius+this.GroundMeters(x,y,z);
                rocks.Add(new Rock(x*r,y*r,z*r,(float)size,
                    0.5f+0.4f*(float)Unit(this.Hash(key,4000u+n)),
                    (float)Unit(this.Hash(key,5000u+n)),
                    (float)(Unit(this.Hash(key,6000u+n))*Math.PI*2),
                    this.Hash(key,7000u+n)));
            }
            return rocks;
        }

        /// <summary>区画のメッシュの中身(区画の局所座標)。</summary>
        public sealed class MeshData{
            public readonly List<Vector3> Positions=new List<Vector3>();
            public readonly List<Vector3> Normals=new List<Vector3>();
            /// <summary>xyz = 岩の足元の点(局所座標)、w = 岩の半径(m)。</summary>
            public readonly List<Vector4> Rock=new List<Vector4>();
            /// <summary>x = 石の色調(0〜1)。</summary>
            public readonly List<Vector2> Tone=new List<Vector2>();
            public readonly List<int> Indices=new List<int>();
            public int RockCount;

            public Mesh ToMesh(string name){
                var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave};
                if(this.Positions.Count>65535){mesh.indexFormat=IndexFormat.UInt32;}
                mesh.SetVertices(this.Positions);
                mesh.SetNormals(this.Normals);
                mesh.SetUVs(0,this.Rock);
                mesh.SetUVs(1,this.Tone);
                mesh.SetTriangles(this.Indices,0,true);
                return mesh;
            }
        }

        /// <summary>区画の岩を、区画の局所座標で組み立てる。</summary>
        public MeshData BuildTile(long key,out Frame frame){
            frame=this.FrameOf(key);
            var data=new MeshData();
            foreach(Rock rock in this.Rocks(key)){AddRock(data,frame,rock);data.RockCount++;}
            return data;
        }

        // ── 岩の形 ──

        private static readonly Vector3[][] SphereVertices=new Vector3[3][];
        private static readonly int[][] SphereTriangles=new int[3][];

        static EarthGroundScatterModel(){
            // 正二十面体(12 頂点・20 面)と、それを 1 回・2 回細分した球(42 頂点・80 面、162 頂点・320 面)。
            float g=(1f+Mathf.Sqrt(5f))*0.5f;
            var v=new List<Vector3>{new(-1,g,0),new(1,g,0),new(-1,-g,0),new(1,-g,0),new(0,-1,g),new(0,1,g),new(0,-1,-g),new(0,1,-g),new(g,0,-1),new(g,0,1),new(-g,0,-1),new(-g,0,1)};
            for(int i=0;i<v.Count;i++){v[i]=v[i].normalized;}
            int[] f={0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1};
            SphereVertices[0]=v.ToArray();SphereTriangles[0]=f;
            for(int level=1;level<3;level++){
                var mid=new Dictionary<(int,int),int>();
                int Mid(int a,int b){
                    var k=a<b?(a,b):(b,a);
                    if(mid.TryGetValue(k,out int m)){return m;}
                    v.Add(((v[a]+v[b])*0.5f).normalized);
                    mid[k]=v.Count-1;
                    return v.Count-1;
                }
                int[] previous=SphereTriangles[level-1];
                var tri=new List<int>();
                for(int i=0;i<previous.Length;i+=3){
                    int a=previous[i],b=previous[i+1],c=previous[i+2];
                    int ab=Mid(a,b),bc=Mid(b,c),ca=Mid(c,a);
                    tri.AddRange(new[]{a,ab,ca,b,bc,ab,c,ca,bc,ab,bc,ca});
                }
                SphereVertices[level]=v.ToArray();SphereTriangles[level]=tri.ToArray();
            }
        }

        /// <summary>岩の形の細かさ(0: 正二十面体、1: 1 回細分、2: 2 回細分)。</summary>
        public static int Detail(float radius)=>radius<PebbleRadius?0:radius>=BoulderMeshRadius?2:1;

        /// <summary>
        /// 岩: 少しゆらした球を、4〜7 枚の平面で切り落とす(角張った塊)。縦に縮め、向きを回し、半径の 2 割ほど地面へ沈める。
        /// 面ごとに頂点を分け、法線は面の向き(外向きにそろえる)。
        /// </summary>
        private static void AddRock(MeshData data,Frame frame,Rock rock){
            int detail=Detail(rock.Radius);
            Vector3[] sphere=SphereVertices[detail];
            int[] triangles=SphereTriangles[detail];
            Vector3 foot=frame.Local(rock.X,rock.Y,rock.Z);
            Quaternion spin=Quaternion.Euler(0,rock.Yaw*Mathf.Rad2Deg,0);
            int planes=4+(int)(HashSeed(rock.Seed,1u)%4u);
            var normals=new Vector3[planes];
            var depths=new float[planes];
            for(int k=0;k<planes;k++){
                // 切る面: 向きは球面上で一様、球の中心からの距離 0.65〜0.95(深く切ると、大きな岩が平らな面の多いテントのような形になった)
                float z=2f*(float)Unit(HashSeed(rock.Seed,10u+(uint)k))-1f;
                float a=2f*Mathf.PI*(float)Unit(HashSeed(rock.Seed,20u+(uint)k));
                float s=Mathf.Sqrt(Mathf.Max(0,1-z*z));
                normals[k]=new Vector3(s*Mathf.Cos(a),z,s*Mathf.Sin(a));
                depths[k]=0.65f+0.3f*(float)Unit(HashSeed(rock.Seed,30u+(uint)k));
            }
            float sink=rock.Radius*rock.Flatten*0.2f;
            Vector3 center=foot+Vector3.up*(-sink);
            var p=new Vector3[sphere.Length];
            for(int i=0;i<sphere.Length;i++){
                Vector3 d=sphere[i]*(0.93f+0.14f*(float)Unit(HashSeed(rock.Seed,100u+(uint)i)));
                for(int k=0;k<planes;k++){
                    float over=Vector3.Dot(d,normals[k])-depths[k];
                    if(over>0){d-=normals[k]*over;}
                }
                d.y*=rock.Flatten;
                p[i]=center+spin*(d*rock.Radius);
            }
            var rockAttribute=new Vector4(foot.x,foot.y,foot.z,rock.Radius);
            var tone=new Vector2(rock.Tone,0);
            for(int i=0;i<triangles.Length;i+=3){
                Vector3 a=p[triangles[i]],b=p[triangles[i+1]],c=p[triangles[i+2]];
                Vector3 normal=Vector3.Cross(b-a,c-a);
                // 平面で切った所は 3 頂点が同じ点へ寄ることがある(面積 0 の三角形は捨てる)。
                if(normal.sqrMagnitude<1e-12f){continue;}
                if(Vector3.Dot(normal,(a+b+c)/3f-center)<0){(b,c)=(c,b);normal=-normal;}
                normal.Normalize();
                int start=data.Positions.Count;
                data.Positions.Add(a);data.Positions.Add(b);data.Positions.Add(c);
                for(int j=0;j<3;j++){data.Normals.Add(normal);data.Rock.Add(rockAttribute);data.Tone.Add(tone);}
                data.Indices.Add(start);data.Indices.Add(start+1);data.Indices.Add(start+2);
            }
        }

        // ── 決定論の乱数 ──

        private uint Hash(long key,uint index)=>Mix(Mix(Mix(Mix(this.seed^(uint)(key&0xFFFFFFFFL))^(uint)(key>>32))^index));

        private static uint HashSeed(uint seed,uint index)=>Mix(Mix(seed^0x68e31da4u)^index);

        /// <summary>32 bit の整数の攪拌(lowbias32)。</summary>
        public static uint Mix(uint x){
            x^=x>>16;x*=0x7feb352du;
            x^=x>>15;x*=0x846ca68bu;
            x^=x>>16;
            return x;
        }

        /// <summary>0 以上 1 未満。</summary>
        public static double Unit(uint h)=>(h>>8)*(1.0/16777216.0);
    }
}
