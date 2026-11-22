using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>地表に置く物の種類。</summary>
    public enum EarthScatterKind{
        /// <summary>岩(約 76 m の区画、目の近く 40〜240 m)。</summary>
        Rocks=0,
        /// <summary>近くの木(同じ区画、60〜80 m。地域の実在の標高がある所だけ。森の形では手続きの木を 1 本ずつ)。</summary>
        Trees=1,
        /// <summary>遠くの木(近くの木と同じ配置・同じ種類の木を、木の絵(インポスター)で。近くの木が消える距離〜1.5 km)。</summary>
        TreesFar=2,
    }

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

        private readonly IThreadSafePlanetHeightProvider heights;
        private readonly IEarthBasisHeight basis;
        /// <summary>地域の実在の標高(森の濃さに使う)。降りる場所の侵食の高さ(EarthErodedHeightProvider)なら、その中の地域の高さ。無ければ null。</summary>
        private readonly EarthRegionalHeightProvider regional;
        private readonly double radius;
        private readonly uint seed;

        /// <param name="heights">地表の高さの正本(地表のメッシュと同じ)。<see cref="IEarthBasisHeight"/> なら、岩の数は細部を足す前の高さで決める。</param>
        /// <param name="kind">置く物(岩か木)。木は seed を変え、別の配置にする。</param>
        public EarthGroundScatterModel(IThreadSafePlanetHeightProvider heights,double radiusMeters,uint seed=DefaultSeed,EarthScatterKind kind=EarthScatterKind.Rocks){
            this.heights=heights??throw new ArgumentNullException(nameof(heights));
            this.basis=heights as IEarthBasisHeight;
            // 侵食の高さで包んでいても、森は地域の高さで決める(包んだ型を見分けずに 0 を返し、地球の全部で森が消えたことがある。R2)
            this.regional=heights as EarthRegionalHeightProvider??(heights as EarthErodedHeightProvider)?.Regional;
            this.radius=radiusMeters;
            this.Kind=kind;
            // 遠くの木は近くの木と同じ seed(同じ場所・同じ高さの木を、形だけ簡単にして描く)
            this.seed=kind==EarthScatterKind.Rocks?seed:seed^0x7EE5u;
        }

        /// <summary>置く物。</summary>
        public EarthScatterKind Kind{get;}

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
            // 軸 k が面の法線(±1)、(k+1)%3 が p、(k+2)%3 が q。配列を作らず、3 通りを直接書く(毎フレームの区画ごとに呼ばれる)。
            double c0,c1,c2;
            if(k==0){c0=sign;c1=p;c2=q;}else if(k==1){c1=sign;c2=p;c0=q;}else{c2=sign;c0=p;c1=q;}
            double length=Math.Sqrt(c0*c0+c1*c1+c2*c2);
            x=c0/length;y=c1/length;z=c2/length;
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
        public double Density(double x,double y,double z){
            if(this.basis==null){return EarthReliefHeightProvider.Weight(this.heights.SampleHeightMeters(x,y,z,0));}
            // 湖と川の上には置かない
            if(this.basis.WaterFraction(x,y,z)>0.25){return 0;}
            return EarthReliefHeightProvider.Weight(this.basis.BasisHeightMeters(x,y,z));
        }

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
        public List<Rock> Rocks(long key){var rocks=new List<Rock>();this.Rocks(key,rocks);return rocks;}

        /// <summary><see cref="Rocks(long)"/> と同じ岩を、渡した一覧へ詰める(一覧は先に空にする)。</summary>
        public void Rocks(long key,List<Rock> rocks){
            rocks.Clear();
            Center(key,out double cx,out double cy,out double cz);
            double density=this.Density(cx,cy,cz);
            if(density<=0){return;}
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
            /// <summary>木の影(2 つ目の submesh。EarthTreeShadow.shader が地面の上へ広げる)。空なら submesh は 1 つ。</summary>
            public readonly List<int> ShadowIndices=new List<int>();
            /// <summary>木の絵の値(UV2。<see cref="BuildImpostorTile"/>)。空なら UV2 なし。</summary>
            public readonly List<Vector4> Impostor=new List<Vector4>();
            /// <summary>外接箱を広げる幅(m。シェーダーが頂点を広げる分)。</summary>
            public float BoundsPadding;
            public int RockCount;

            /// <summary>中身を空にする(入れ物の大きさは残す)。Mesh へ写した後に使い回すため(区画ごとに作り直すと、降りる区間で 1 秒に数十 MB 確保した。2026-11-21)。</summary>
            public void Clear(){
                this.Positions.Clear();this.Normals.Clear();this.Rock.Clear();this.Tone.Clear();this.Indices.Clear();this.ShadowIndices.Clear();this.Impostor.Clear();
                this.BoundsPadding=0;this.RockCount=0;
            }

            public Mesh ToMesh(string name){
                var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave};
                if(this.Positions.Count>65535){mesh.indexFormat=IndexFormat.UInt32;}
                mesh.SetVertices(this.Positions);
                mesh.SetNormals(this.Normals);
                mesh.SetUVs(0,this.Rock);
                mesh.SetUVs(1,this.Tone);
                if(this.Impostor.Count>0){mesh.SetUVs(2,this.Impostor);}
                mesh.subMeshCount=this.ShadowIndices.Count>0?2:1;
                // 影の頂点は足元の 1 点に重なっているので、外接箱は計算し直さない(シェーダーが広げる分は、木の外接箱を下の Bounds で広げる)
                mesh.SetTriangles(this.Indices,0,true);
                if(this.ShadowIndices.Count>0){
                    mesh.SetTriangles(this.ShadowIndices,1,false);
                    // 影は木の高さの 4 倍まで伸びる
                    Bounds bounds=mesh.bounds;
                    bounds.Expand(new Vector3(1,0.2f,1)*(float)(TreeHeightMax*8));
                    mesh.bounds=bounds;
                }
                if(this.BoundsPadding>0){
                    Bounds bounds=mesh.bounds;
                    bounds.Expand(this.BoundsPadding*2);
                    mesh.bounds=bounds;
                }
                return mesh;
            }
        }

        // 岩の区画を作る中の内訳(置き場所を決める = 地面の高さ・水の量を調べる、形を作る)
        private static readonly Unity.Profiling.ProfilerMarker RockPlacementMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.RockPlacement");
        private static readonly Unity.Profiling.ProfilerMarker RockShapeMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.RockShape");

        /// <summary>区画の岩(または木)を、区画の局所座標で組み立てる。</summary>
        public MeshData BuildTile(long key,out Frame frame){
            frame=this.FrameOf(key);
            var data=new MeshData();
            if(this.Kind==EarthScatterKind.Trees){
                this.Trees(key,this.treeScratch);
                foreach(Rock tree in this.treeScratch){AddTree(data,frame,tree);AddTreeShadow(data,frame,tree);data.RockCount++;}
            }else if(this.Kind==EarthScatterKind.TreesFar){
                throw new InvalidOperationException("遠くの木の区画は BuildImpostorTile で作ります(木の絵の大きさが要る)。");
            }else{
                List<Rock> rocks;
                using(RockPlacementMarker.Auto()){rocks=this.Rocks(key);}
                return BuildRockMesh(frame,rocks);
            }
            return data;
        }

        /// <summary>
        /// 岩の一覧から、区画のメッシュの中身を組み立てる(<see cref="BuildTile"/> の岩と同じ結果)。
        /// Unity の物を触らない計算だけなので、別のスレッドで呼んでよい(岩の区画は 1 つ平均 11 ms かかり、主スレッドを止めていた。2026-11-21)。
        /// </summary>
        /// <param name="reuse">使い回す入れ物(空にしてから詰める)。null なら新しく作る。別のスレッドで呼ぶときは、ほかの誰も使っていない入れ物を渡す。</param>
        public static MeshData BuildRockMesh(Frame frame,List<Rock> rocks,MeshData reuse=null){
            var data=reuse??new MeshData();data.Clear();
            using(RockShapeMarker.Auto()){
                foreach(Rock rock in rocks){
                    AddRock(data,frame,rock);data.RockCount++;
                    // 半径 15 cm 以上の岩は、地面に影を落とす(影が無いと、草の上に乗せた物に見えた)
                    if(rock.Radius>=RockShadowMinimumRadius){AddRockShadow(data,frame,rock);}
                }
            }
            return data;
        }

        // ── 木 ──

        /// <summary>起伏の重み 1 の森の区画の、ばらつきを掛ける前の木の数(約 36 m² に 1 本)。</summary>
        public const int MaximumTrees=160;
        /// <summary>木の高さ(m)の範囲。</summary>
        public const double TreeHeightMin=12,TreeHeightMax=28;

        /// <summary>雪線(m)。地表のシェーダーの EarthSnowlineMeters と同じ式(変えるときは両方を変える)。</summary>
        public static double SnowlineMeters(double latitudeDegrees){
            double a=Math.Abs(latitudeDegrees);
            return a<25?5000:a<46?5000+(3100-5000)*(a-25)/21:Math.Max(0,3100-3100*(a-46)/24);
        }

        /// <summary>森林限界(m)。雪線の 1,100 m 下(地表のシェーダーと同じ)。</summary>
        public static double TreelineMeters(double latitudeDegrees)=>Math.Max(0,SnowlineMeters(latitudeDegrees)-1100);

        private static double Smooth(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0,1);
            return t*t*(3-2*t);
        }

        /// <summary>
        /// その方向の森の濃さ(0〜1)。地域の実在の標高がある所(縁の重み 0.5 以上)だけ(昼の画像の緑を CPU で読めないので、砂漠などに木を生やさない)。
        /// 森林限界より下、急な所(38〜46 度。細部を足す前の高さで測る。地表のシェーダーで森林限界より下を岩にする傾きと同じ)でない所、水の上でない所。
        /// </summary>
        public double ForestDensity(double x,double y,double z){
            EarthRegionalHeightProvider regional=this.regional;
            if(regional==null){return 0;}
            EarthRegionMath.LatitudeLongitude(x,y,z,out double latitude,out double longitude);
            if(EarthRegionalHeightProvider.EdgeWeight(regional.Coarse,latitude,longitude,EarthRegionalHeightProvider.FeatherMeters)<0.5){return 0;}
            if(regional.WaterFraction(x,y,z)>0.25){return 0;}
            double altitude=regional.BasisHeightMeters(x,y,z);
            double treeline=TreelineMeters(latitude);
            double density=1-Smooth(treeline-250,treeline+50,altitude);
            if(density<=0){return 0;}
            // 傾き: 東西・南北に ±25 m の、細部を足す前の高さの差
            double d=25.0/this.radius;
            double ex=-z,ez=x,el=Math.Sqrt(ex*ex+ez*ez);
            if(el<1e-9){return 0;}
            ex/=el;ez/=el;
            double nx=y*ez,ny=z*ex-x*ez,nz=-y*ex;
            double gEast=(regional.BasisHeightMeters(x+ex*d,y,z+ez*d)-regional.BasisHeightMeters(x-ex*d,y,z-ez*d))/50.0;
            double gNorth=(regional.BasisHeightMeters(x+nx*d,y+ny*d,z+nz*d)-regional.BasisHeightMeters(x-nx*d,y-ny*d,z-nz*d))/50.0;
            double slope=Math.Atan(Math.Sqrt(gEast*gEast+gNorth*gNorth))*180/Math.PI;
            // 地表のシェーダーで森林限界より下を岩にする傾き(38〜46 度)と同じ
            return density*(1-Smooth(38,46,slope));
        }

        /// <summary>区画の木(Radius = 木の高さ)。区画の 15% は空き地にする。</summary>
        public List<Rock> Trees(long key){var trees=new List<Rock>();this.Trees(key,trees);return trees;}

        // 区画を組み立てる間だけ使う木の一覧(主スレッド専用。組み立て中に呼び直さない)
        private readonly List<Rock> treeScratch=new List<Rock>();

        /// <summary><see cref="Trees(long)"/> と同じ木を、渡した一覧へ詰める(一覧は先に空にする)。</summary>
        public void Trees(long key,List<Rock> trees){
            trees.Clear();
            Center(key,out double cx,out double cy,out double cz);
            double density=this.ForestDensity(cx,cy,cz);
            if(density<=0||Unit(this.Hash(key,8u))<0.15){return;}
            double cluster=0.4+1.2*Unit(this.Hash(key,1u));
            int count=(int)Math.Round(MaximumTrees*density*cluster);
            for(int i=0;i<count;i++){
                uint n=(uint)i;
                double u=Unit(this.Hash(key,1000u+n)),v=Unit(this.Hash(key,2000u+n));
                Direction(key,u,v,out double x,out double y,out double z);
                if(this.basis.WaterFraction(x,y,z)>0.25){continue;}
                double height=TreeHeightMin+(TreeHeightMax-TreeHeightMin)*Unit(this.Hash(key,3000u+n));
                double r=this.radius+this.GroundMeters(x,y,z);
                trees.Add(new Rock(x*r,y*r,z*r,(float)height,1,(float)Unit(this.Hash(key,5000u+n)),
                    (float)(Unit(this.Hash(key,6000u+n))*Math.PI*2),this.Hash(key,7000u+n)));
            }
        }

        /// <summary>
        /// 針葉樹: 円錐を 5 段重ねた樹冠と、細い幹(4 角柱)。円錐は 6 角で、1 つおきに枝先を長くして縁をぎざぎざにする。頂点を共有し、法線は円錐の面の向き(なめらか)。
        /// 樹冠の半径は高さの 0.18〜0.24 倍。足元の点と、半径の欄には高さの半分を入れる(シェーダーが下ほど暗くする)。
        /// </summary>
        private const int Tiers=5;

        private static void AddTree(MeshData data,Frame frame,Rock tree){
            Vector3 foot=frame.Local(tree.X,tree.Y,tree.Z);
            float height=tree.Radius;
            float crown=height*(0.18f+0.06f*(float)Unit(HashSeed(tree.Seed,1u)));
            var attribute=new Vector4(foot.x,foot.y,foot.z,height*0.5f);
            var tone=new Vector2(tree.Tone,0);
            const int sides=6;
            // 幹
            float trunk=height*0.025f;
            int trunkStart=data.Positions.Count;
            for(int k=0;k<4;k++){
                float a=tree.Yaw+k*Mathf.PI*0.5f;
                var d=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                data.Positions.Add(foot+d*trunk+Vector3.down*0.5f);data.Normals.Add(d);
                data.Positions.Add(foot+d*trunk+Vector3.up*(height*0.35f));data.Normals.Add(d);
                data.Rock.Add(attribute);data.Rock.Add(attribute);data.Tone.Add(new Vector2(0,1));data.Tone.Add(new Vector2(0,1));
            }
            for(int k=0;k<4;k++){
                int a0=trunkStart+k*2,a1=a0+1,b0=trunkStart+((k+1)%4)*2,b1=b0+1;
                Quad(data,a0,b0,b1,a1,foot);
            }
            // 樹冠: 3 段の円錐
            for(int tier=0;tier<Tiers;tier++){
                float baseHeight=height*(0.16f+0.15f*tier);
                float top=tier==Tiers-1?height:baseHeight+height*0.30f;
                float r=crown*(1f-0.17f*tier);
                float h=top-baseHeight;
                Vector3 center=foot+Vector3.up*baseHeight;
                int ring=data.Positions.Count;
                for(int k=0;k<sides;k++){
                    float a=tree.Yaw+k*2*Mathf.PI/sides+0.2f*(float)(Unit(HashSeed(tree.Seed,10u+(uint)(tier*sides+k)))-0.5);
                    var d=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    // 枝先の出入り(1 つおきに長く)で、縁をぎざぎざにする
                    float wobble=((k&1)==0?1.05f:0.7f)+0.2f*(float)Unit(HashSeed(tree.Seed,40u+(uint)(tier*sides+k)));
                    data.Positions.Add(center+d*(r*wobble));
                    data.Normals.Add(new Vector3(d.x*h,r,d.z*h).normalized);
                    data.Rock.Add(attribute);data.Tone.Add(tone);
                }
                int apex=data.Positions.Count;
                data.Positions.Add(foot+Vector3.up*top);data.Normals.Add(Vector3.up);data.Rock.Add(attribute);data.Tone.Add(tone);
                int under=data.Positions.Count;
                data.Positions.Add(center);data.Normals.Add(Vector3.down);data.Rock.Add(attribute);data.Tone.Add(tone);
                Vector3 axis=center+Vector3.up*(h*0.3f);
                for(int k=0;k<sides;k++){
                    int i0=ring+k,i1=ring+(k+1)%sides;
                    Triangle(data,i0,i1,apex,axis);
                    // 下の面(下向き)
                    Triangle(data,i0,i1,under,center+Vector3.up*h);
                }
            }
        }

        /// <summary>地面に影を落とす岩の半径(m)の下限(小石まで付けると頂点が増えるだけで見えない)。</summary>
        public const float RockShadowMinimumRadius=0.15f;

        /// <summary>
        /// 岩の影: 木の影と同じ四角形(EarthTreeShadow.shader が太陽と反対の向きへ伸ばす)。高さは地面から出ている分(半径 × 平たさ × 0.6。
        /// 4 割を地面へ沈めるので)、幅は半径の 0.9 倍。
        /// </summary>
        private static void AddRockShadow(MeshData data,Frame frame,Rock rock){
            Vector3 foot=frame.Local(rock.X,rock.Y,rock.Z);
            Shape(rock,out _,out float flatten,out float sinkFraction);
            float exposed=rock.Radius*flatten*(1f-sinkFraction);
            var attribute=new Vector4(foot.x,foot.y,foot.z,exposed*0.5f);
            // 色調の 2 番目 = 3 は岩の影の印(EarthTreeShadow.shader が根元から始め、先を細くしすぎない)
            var tone=new Vector2(rock.Radius*0.9f,3);
            int start=data.Positions.Count;
            data.Positions.Add(foot);data.Normals.Add(new Vector3(0,-1,0));data.Rock.Add(attribute);data.Tone.Add(tone);
            data.Positions.Add(foot);data.Normals.Add(new Vector3(0,1,0));data.Rock.Add(attribute);data.Tone.Add(tone);
            data.Positions.Add(foot);data.Normals.Add(new Vector3(1,1,0));data.Rock.Add(attribute);data.Tone.Add(tone);
            data.Positions.Add(foot);data.Normals.Add(new Vector3(1,-1,0));data.Rock.Add(attribute);data.Tone.Add(tone);
            data.ShadowIndices.Add(start);data.ShadowIndices.Add(start+1);data.ShadowIndices.Add(start+2);
            data.ShadowIndices.Add(start);data.ShadowIndices.Add(start+2);data.ShadowIndices.Add(start+3);
        }

        /// <summary>
        /// 木の影: 四角形 1 つ(4 頂点)。位置は全部足元の点で、法線に (伸びる向きの割合 0/1, 横 −1/+1, 0) を入れる。
        /// 形(太陽と反対の向き、地面の傾き)は EarthTreeShadow.shader が頂点関数で決める(太陽の向きが変わっても区画を作り直さない)。UV1.x = 樹冠の半径。
        /// </summary>
        private static void AddTreeShadow(MeshData data,Frame frame,Rock tree){
            Vector3 foot=frame.Local(tree.X,tree.Y,tree.Z);
            float height=tree.Radius;
            float crown=height*(0.18f+0.06f*(float)Unit(HashSeed(tree.Seed,1u)));
            var attribute=new Vector4(foot.x,foot.y,foot.z,height*0.5f);
            int start=data.Positions.Count;
            foreach(var corner in ShadowCorners){
                data.Positions.Add(foot);data.Normals.Add(corner);data.Rock.Add(attribute);data.Tone.Add(new Vector2(crown,2));
            }
            data.ShadowIndices.Add(start);data.ShadowIndices.Add(start+1);data.ShadowIndices.Add(start+2);
            data.ShadowIndices.Add(start);data.ShadowIndices.Add(start+2);data.ShadowIndices.Add(start+3);
        }

        /// <summary>
        /// 遠くの木を木の絵(インポスター)で描く区画: 木 1 本 = 四角形 1 つ(4 頂点、2 三角形)。近くの森の木と同じ種類・種・大きさ・向き
        /// (<see cref="EarthForestLibrary.Pick"/>)。頂点の位置は全部、木の絵の中心(足元 + 上 × 中心の高さ)で、
        /// カメラへ向けて広げるのはシェーダー(EarthTreeImpostor.shader)。
        /// 頂点の値: 法線 = 角 (横 −1/+1, 縦 −1/+1, 0)、UV0 = 足元(局所座標)と中心の高さ(m)、UV1.x = 色調、UV1.y = 区画を作った時刻(秒)、
        /// UV2 = (木の絵の番号、向き(ラジアン)、横の半幅 m、縦の半幅 m)。
        /// </summary>
        /// <param name="speciesHeights">種類ごとの、資産の木の高さ(m)。</param>
        /// <param name="atlasBounds">木の絵の番号ごとの (中心の高さ、横の半幅、縦の半幅)(大きさ 1 の木の値。ProceduralTreeImpostorAtlas.Bounds)。</param>
        /// <param name="birthSeconds">区画を作った時刻(秒。シェーダーの _Time.y と同じ時計)。UV1.y に入れ、シェーダーが木を少しずつ現す。要らないときは大きな負の値。</param>
        /// <param name="reuse">使い回す入れ物(空にしてから詰める)。null なら新しく作る。</param>
        public MeshData BuildImpostorTile(long key,IReadOnlyList<float> speciesHeights,IReadOnlyList<Vector4> atlasBounds,out Frame frame,float birthSeconds=-1.0e4f,MeshData reuse=null){
            frame=this.FrameOf(key);
            var data=reuse??new MeshData();data.Clear();
            float padding=0;
            this.Trees(key,this.treeScratch);
            foreach(Rock tree in this.treeScratch){
                EarthForestLibrary.Pick(in tree,speciesHeights,out int kind,out int variant,out double scale);
                int index=EarthForestLibrary.ImpostorIndex(kind,variant);
                Vector4 b=atlasBounds[index];
                float s=(float)scale;
                Vector3 foot=frame.Local(tree.X,tree.Y,tree.Z);
                float centerHeight=b.x*s;
                var attribute=new Vector4(foot.x,foot.y,foot.z,centerHeight);
                var tone=new Vector2(tree.Tone,birthSeconds);
                var impostor=new Vector4(index,tree.Yaw,b.y*s,b.z*s);
                padding=Mathf.Max(padding,Mathf.Max(b.y,b.z)*s);
                int start=data.Positions.Count;
                foreach(var corner in ImpostorCorners){
                    data.Positions.Add(foot+Vector3.up*centerHeight);data.Normals.Add(corner);
                    data.Rock.Add(attribute);data.Tone.Add(tone);data.Impostor.Add(impostor);
                }
                data.Indices.Add(start);data.Indices.Add(start+1);data.Indices.Add(start+2);
                data.Indices.Add(start);data.Indices.Add(start+2);data.Indices.Add(start+3);
                data.RockCount++;
            }
            data.BoundsPadding=padding;
            return data;
        }

        // 三角形を、面の向き(巻き方の外積)が point から離れる側になるように足す。
        private static void Triangle(MeshData data,int a,int b,int c,Vector3 inside){
            Vector3 pa=data.Positions[a],pb=data.Positions[b],pc=data.Positions[c];
            Vector3 normal=Vector3.Cross(pb-pa,pc-pa);
            if(Vector3.Dot(normal,(pa+pb+pc)/3f-inside)<0){(b,c)=(c,b);}
            data.Indices.Add(a);data.Indices.Add(b);data.Indices.Add(c);
        }

        private static void Quad(MeshData data,int a,int b,int c,int d,Vector3 axisFoot){
            Vector3 inside=axisFoot+Vector3.up*((data.Positions[a].y+data.Positions[c].y)*0.5f-axisFoot.y);
            Triangle(data,a,b,c,inside);
            Triangle(data,a,c,d,inside);
        }

        // ── 岩の形 ──

        // 木 1 本ごとに配列を作らないよう、四角形の角は固定の配列を使う(区画ごとに数十〜160 本)。
        private static readonly Vector3[] ShadowCorners={new Vector3(0,-1,0),new Vector3(0,1,0),new Vector3(1,1,0),new Vector3(1,-1,0)};
        private static readonly Vector3[] ImpostorCorners={new Vector3(-1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0),new Vector3(1,-1,0)};
        private static readonly Vector3[][] SphereVertices=new Vector3[4][];
        private static readonly int[][] SphereTriangles=new int[4][];

        static EarthGroundScatterModel(){
            // 正二十面体(12 頂点・20 面)と、それを 1〜3 回細分した球(42 頂点・80 面、162 頂点・320 面、642 頂点・1,280 面)。
            float g=(1f+Mathf.Sqrt(5f))*0.5f;
            var v=new List<Vector3>{new(-1,g,0),new(1,g,0),new(-1,-g,0),new(1,-g,0),new(0,-1,g),new(0,1,g),new(0,-1,-g),new(0,1,-g),new(g,0,-1),new(g,0,1),new(-g,0,-1),new(-g,0,1)};
            for(int i=0;i<v.Count;i++){v[i]=v[i].normalized;}
            int[] f={0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1};
            SphereVertices[0]=v.ToArray();SphereTriangles[0]=f;
            for(int level=1;level<4;level++){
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

        /// <summary>岩の形の細かさ(0: 正二十面体、1〜3: 1〜3 回細分。3 回は大きな岩だけ)。</summary>
        public static int Detail(float radius)=>radius<PebbleRadius?0:radius>=BoulderRadiusMin?3:radius>=BoulderMeshRadius?2:1;

        /// <summary>
        /// 岩: なめらかな膨らみとへこみを付けた球を、4〜7 枚の平面で切り落とす(角張った塊)。縦に縮め、向きを回し、半径の 4 割ほど地面へ沈める。
        /// 面ごとに頂点を分け、法線はなめらかな向きと面の向きを角度で使い分ける(外向きにそろえる)。表面の模様は EarthRockSurface.hlsl。
        /// </summary>
        /// <summary>
        /// 岩の種類と、縦の縮め方・地面へ沈める割合(半径 × 縦の縮め方 に対する割合)。
        /// 角ばった岩(花崗岩の塊。大きな岩ほど多い): 6〜9 枚の平面で深めに切り、縦をあまり縮めず、2 割ほど沈める。
        /// 丸い岩(氷河が運んだ石): 3〜5 枚の浅い切り口と大きな膨らみで、3 割半沈める。
        /// (全部を同じ丸い形で 4 割沈めると、どの岩も低い饅頭の形になり、割れた面が見えなかった。2026-11-20)
        /// </summary>
        public static void Shape(Rock rock,out bool angular,out float flatten,out float sinkFraction){
            angular=Unit(HashSeed(rock.Seed,2u))<(rock.Radius>=BoulderRadiusMin?0.7:0.45);
            float t=Mathf.Clamp01((rock.Flatten-0.5f)/0.4f);
            flatten=angular?0.75f+0.25f*t:rock.Flatten;
            sinkFraction=angular?0.22f:0.35f;
        }

        /// <summary>岩の形づくりの作業用の配列(スレッドごと)。大きさは一番細かい球(642 頂点・1,280 面)と、切る面の最大(9 枚)に合わせる。</summary>
        private sealed class RockScratch{
            public readonly Vector3[] Normals=new Vector3[16];
            public readonly float[] Depths=new float[16];
            public readonly Vector3[] LobeDirections=new Vector3[6];
            public readonly float[] LobeAmounts=new float[6];
            public readonly Vector3[] Points=new Vector3[642];
            public readonly Vector3[] Smooth=new Vector3[642];
            public readonly Vector3[] FaceNormals=new Vector3[1280];
            public readonly bool[] Flipped=new bool[1280];
        }
        [ThreadStatic] private static RockScratch rockScratch;

        private static void AddRock(MeshData data,Frame frame,Rock rock){
            int detail=Detail(rock.Radius);
            Vector3[] sphere=SphereVertices[detail];
            int[] triangles=SphereTriangles[detail];
            Vector3 foot=frame.Local(rock.X,rock.Y,rock.Z);
            Quaternion spin=Quaternion.Euler(0,rock.Yaw*Mathf.Rad2Deg,0);
            Shape(rock,out bool angular,out float flatten,out float sinkFraction);
            int planes=angular?6+(int)(HashSeed(rock.Seed,1u)%4u):3+(int)(HashSeed(rock.Seed,1u)%3u);
            // 作業用の配列は、スレッドごとに 1 組を使い回す(岩 1 個ごとに 8 本作ると、1 区画で数千本になり、GC のスパイクの元になった。2026-11-21)
            RockScratch scratch=rockScratch??=new RockScratch();
            Vector3[] normals=scratch.Normals;
            float[] depths=scratch.Depths;
            for(int k=0;k<planes;k++){
                // 切る面: 向きは球面上で一様。中心からの距離は、角ばった岩で 0.55〜0.85、丸い岩で 0.72〜0.95
                // (全部を 0.55 より深く切ると、大きな岩が平らな面の多いテントのような形になった)
                float z=2f*(float)Unit(HashSeed(rock.Seed,10u+(uint)k))-1f;
                float a=2f*Mathf.PI*(float)Unit(HashSeed(rock.Seed,20u+(uint)k));
                float s=Mathf.Sqrt(Mathf.Max(0,1-z*z));
                normals[k]=new Vector3(s*Mathf.Cos(a),z,s*Mathf.Sin(a));
                float u=(float)Unit(HashSeed(rock.Seed,30u+(uint)k));
                depths[k]=angular?0.55f+0.3f*u:0.72f+0.23f*u;
            }
            float sink=rock.Radius*flatten*sinkFraction;
            Vector3 center=foot+Vector3.up*(-sink);
            // なめらかな膨らみとへこみ(向きを乱数で決めた 6 つの塊。角ばった岩 ±8%、丸い岩 ±15%)で、ごつごつした岩にする。頂点ごとのばらばらの揺らしは、
            // 細かい球ほど小さくする(3 回細分の球に ±7% を入れると、とげとげの表面になる)。
            const int Lobes=6;
            Vector3[] lobeDirections=scratch.LobeDirections;
            float[] lobeAmounts=scratch.LobeAmounts;
            for(int k=0;k<Lobes;k++){
                float z=2f*(float)Unit(HashSeed(rock.Seed,40u+(uint)k))-1f;
                float a=2f*Mathf.PI*(float)Unit(HashSeed(rock.Seed,50u+(uint)k));
                float s=Mathf.Sqrt(Mathf.Max(0,1-z*z));
                lobeDirections[k]=new Vector3(s*Mathf.Cos(a),z,s*Mathf.Sin(a));
                lobeAmounts[k]=(angular?0.16f:0.30f)*((float)Unit(HashSeed(rock.Seed,60u+(uint)k))-0.5f);
            }
            float jitter=0.14f/(1<<detail);
            Vector3[] p=scratch.Points;
            for(int i=0;i<sphere.Length;i++){
                float lumps=0f;
                for(int k=0;k<Lobes;k++){
                    float facing=Mathf.Max(0f,Vector3.Dot(sphere[i],lobeDirections[k]));
                    facing*=facing;
                    lumps+=lobeAmounts[k]*facing*facing;
                }
                Vector3 d=sphere[i]*(1f+lumps+jitter*((float)Unit(HashSeed(rock.Seed,100u+(uint)i))-0.5f));
                for(int k=0;k<planes;k++){
                    float over=Vector3.Dot(d,normals[k])-depths[k];
                    if(over>0){d-=normals[k]*over;}
                }
                d.y*=flatten;
                p[i]=center+spin*(d*rock.Radius);
            }
            var rockAttribute=new Vector4(foot.x,foot.y,foot.z,rock.Radius);
            var tone=new Vector2(rock.Tone,0);
            // 面の向きと、頂点ごとのなめらかな向き(まわりの面の平均)。面の向きとなめらかな向きが 25 度以内ならなめらかな向きを使い、
            // それより開いた所(平面で切り落とした縁)だけを角にする。全部を面の向きにすると、角ばった作り物の多面体に見えた。
            int count=triangles.Length/3;
            Vector3[] faceNormals=scratch.FaceNormals;
            bool[] flipped=scratch.Flipped;
            Vector3[] smooth=scratch.Smooth;
            // 足し合わせる・印を付ける配列は、使う範囲を毎回 0 に戻す(新しく作った配列と同じ始まりにする)
            Array.Clear(faceNormals,0,count);Array.Clear(flipped,0,count);Array.Clear(smooth,0,sphere.Length);
            for(int t=0;t<count;t++){
                Vector3 a=p[triangles[3*t]],b=p[triangles[3*t+1]],c=p[triangles[3*t+2]];
                Vector3 normal=Vector3.Cross(b-a,c-a);
                if(normal.sqrMagnitude<1e-12f){continue;}
                if(Vector3.Dot(normal,(a+b+c)/3f-center)<0){normal=-normal;flipped[t]=true;}
                faceNormals[t]=normal.normalized;
                for(int j=0;j<3;j++){smooth[triangles[3*t+j]]+=normal;}
            }
            for(int t=0;t<count;t++){
                Vector3 normal=faceNormals[t];
                // 平面で切った所は 3 頂点が同じ点へ寄ることがある(面積 0 の三角形は捨てる)。
                if(normal==Vector3.zero){continue;}
                int ia=triangles[3*t],ib=triangles[3*t+1],ic=triangles[3*t+2];
                if(flipped[t]){(ib,ic)=(ic,ib);}
                int start=data.Positions.Count;
                AddCorner(data,p[ia],smooth[ia],normal,rockAttribute,tone);
                AddCorner(data,p[ib],smooth[ib],normal,rockAttribute,tone);
                AddCorner(data,p[ic],smooth[ic],normal,rockAttribute,tone);
                data.Indices.Add(start);data.Indices.Add(start+1);data.Indices.Add(start+2);
            }
        }

        private static void AddCorner(MeshData data,Vector3 position,Vector3 smooth,Vector3 face,Vector4 rockAttribute,Vector2 tone){
            // 面の向きとなめらかな向きが 25 度より開いた所を角にする(40 度では、平面で切った割れ面の角まで丸まった)
            const float CreaseCosine=0.906f;
            Vector3 vertexNormal=smooth.normalized;
            data.Positions.Add(position);
            data.Normals.Add(Vector3.Dot(vertexNormal,face)>CreaseCosine?vertexNormal:face);
            data.Rock.Add(rockAttribute);data.Tone.Add(tone);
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
