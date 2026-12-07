using System;
using System.Collections.Generic;
using global::VirtualGeometry.World;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 地面の岩と遺跡の配置と形（Virtual Object の R3、DevelopmentDocs/Plans/AsteriaVirtualObject.md）。
    /// 惑星の自然の陸（AsteriaHeightSource.NaturalLand）に、立方体球の面を 2^17 に分けた約 78 m の区画ごとに、岩と遺跡を seed と区画の番号だけから決めて置く。
    /// どの区画も他の区画に依存しないので、カメラの近くの区画だけを作れる。保存する資産は無い。
    /// 部品の位置は区画の中心の地面を原点とする局所座標（X 東・Y 上・Z 北。AsteriaLocalFrame）で組み立てる。
    /// </summary>
    public sealed class AsteriaGroundScatterModel{
        /// <summary>1 つの面を分ける数（2 の累乗）。区画の一辺は約 π/2 · R / N ≈ 78 m（半径 6,500 km）。</summary>
        public const int TilesPerFace=1<<17;
        /// <summary>1 区画の小さな岩の数の範囲。</summary>
        public const int MinimumRocks=24,MaximumRocks=44;
        /// <summary>小さな岩の半径（m）の範囲、巨礫の半径（m）の範囲、巨礫の出る確率。</summary>
        public const double RockRadiusMin=0.04,RockRadiusMax=0.7,BoulderRadiusMin=1.4,BoulderRadiusMax=3.6,BoulderChance=0.22;
        /// <summary>遺跡が区画に出る確率。</summary>
        public const double RuinChance=0.05;

        private const uint Salt=0x6F5Cu;

        /// <summary>岩 1 つ。Base は岩の中心の地面（天体座標、m）、Radius は大きさ、Flatten は縦の縮み、Tone は石の色調、Seed は形のゆらぎ。</summary>
        public readonly struct Rock{
            public readonly double X,Y,Z;
            public readonly float Radius,Flatten,Tone,Yaw;
            public readonly uint Seed;
            public Rock(double x,double y,double z,float radius,float flatten,float tone,float yaw,uint seed){
                this.X=x;this.Y=y;this.Z=z;this.Radius=radius;this.Flatten=flatten;this.Tone=tone;this.Yaw=yaw;this.Seed=seed;
            }
        }

        /// <summary>遺跡の部材 1 つ（柱または壁片）。Base は足元の地面（天体座標、m）。</summary>
        public readonly struct RuinPiece{
            public readonly double X,Y,Z;
            /// <summary>柱なら true（半径 = SizeX、高さ = Height）。壁片は長さ SizeX・厚さ SizeZ・高さ Height。</summary>
            public readonly bool Column;
            public readonly float SizeX,SizeZ,Height,Yaw,Weathering;
            public RuinPiece(double x,double y,double z,bool column,float sizeX,float sizeZ,float height,float yaw,float weathering){
                this.X=x;this.Y=y;this.Z=z;this.Column=column;this.SizeX=sizeX;this.SizeZ=sizeZ;this.Height=height;this.Yaw=yaw;this.Weathering=weathering;
            }
        }

        private readonly AsteriaHeightSource height;
        private readonly uint seed;
        private readonly double radius;

        public AsteriaGroundScatterModel(AsteriaWorld world,AsteriaLayout layout,AsteriaHeightSource height){
            if(layout==null){throw new ArgumentNullException(nameof(layout));}
            this.height=height??throw new ArgumentNullException(nameof(height));
            this.seed=layout.Seed^Salt;
            this.radius=layout.Radius;
        }

        /// <summary>区画の一辺（赤道での約の長さ、m）。</summary>
        public double TileSize=>Math.PI/2*this.radius/TilesPerFace;

        /// <summary>区画の番号（面、東西、南北）。</summary>
        public static long Key(int face,int ix,int iy)=>((long)face*TilesPerFace+ix)*TilesPerFace+iy;

        public static void FromKey(long key,out int face,out int ix,out int iy){
            iy=(int)(key%TilesPerFace);
            long rest=key/TilesPerFace;
            ix=(int)(rest%TilesPerFace);
            face=(int)(rest/TilesPerFace);
        }

        /// <summary>天体座標の単位方向がある区画。</summary>
        public static long KeyAt(double bodyX,double bodyY,double bodyZ){
            AsteriaFrames.BodyToLayout(bodyX,bodyY,bodyZ,out double x,out double y,out double z);
            AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
            int ix=Math.Clamp((int)Math.Floor((a+1)*0.5*TilesPerFace),0,TilesPerFace-1);
            int iy=Math.Clamp((int)Math.Floor((b+1)*0.5*TilesPerFace),0,TilesPerFace-1);
            return Key(face,ix,iy);
        }

        /// <summary>区画の中の点（u, v は 0..1）の天体座標の単位方向。</summary>
        public static void Direction(long key,double u,double v,out double bx,out double by,out double bz){
            FromKey(key,out int face,out int ix,out int iy);
            double a=-1+2.0*(ix+u)/TilesPerFace,b=-1+2.0*(iy+v)/TilesPerFace;
            AsteriaCube.Direction(face,a,b,out double lx,out double ly,out double lz);
            AsteriaFrames.LayoutToBody(lx,ly,lz,out bx,out by,out bz);
        }

        /// <summary>区画の中心の天体座標の単位方向。</summary>
        public static void Center(long key,out double bx,out double by,out double bz)=>Direction(key,0.5,0.5,out bx,out by,out bz);

        /// <summary>区画の置き方（原点は中心の地面、X 東・Y 上・Z 北）。</summary>
        public AsteriaLocalFrame Frame(long key,out double ground){
            Center(key,out double ux,out double uy,out double uz);
            ground=this.height.SampleHeightMeters(ux,uy,uz,0);
            double r=this.radius+ground;
            double dot=uz;
            var north=new Vector3((float)(-ux*dot),(float)(-uy*dot),(float)(1-uz*dot));
            if(north.sqrMagnitude<1e-10f){north=new Vector3((float)(1-ux*ux),(float)(-uy*ux),(float)(-uz*ux));}
            return new AsteriaLocalFrame(ux*r,uy*r,uz*r,Quaternion.LookRotation(north,new Vector3((float)ux,(float)uy,(float)uz)));
        }

        /// <summary>区画の小さな岩と巨礫。自然の陸でない場所には置かない。</summary>
        public List<Rock> Rocks(long key){
            var rocks=new List<Rock>();
            int count=MinimumRocks+(int)(Hash(key,1u)%(uint)(MaximumRocks-MinimumRocks+1));
            bool boulder=Unit(Hash(key,2u))<BoulderChance;
            for(int i=0;i<count+(boulder?1:0);i++){
                bool big=boulder&&i==count;
                uint s=Hash(key,100u+(uint)i);
                double u=Unit(Hash(key,200u+(uint)i)),v=Unit(Hash(key,300u+(uint)i));
                Direction(key,u,v,out double bx,out double by,out double bz);
                var dir=new PlanetDouble3(bx,by,bz);
                if(this.height.NaturalLand(dir)<0.5){continue;}
                double t=Unit(Hash(key,400u+(uint)i));
                // 小さな岩は小さいほど多い（半径の対数一様）。巨礫は別の範囲。
                double r=big?BoulderRadiusMin+t*(BoulderRadiusMax-BoulderRadiusMin):RockRadiusMin*Math.Pow(RockRadiusMax/RockRadiusMin,t);
                double g=this.height.SampleHeightMeters(dir,0);
                double rr=this.radius+g;
                rocks.Add(new Rock(bx*rr,by*rr,bz*rr,(float)r,0.55f+0.35f*(float)Unit(Hash(key,500u+(uint)i)),(float)Unit(Hash(key,600u+(uint)i)),(float)(Unit(Hash(key,700u+(uint)i))*Math.PI*2),s));
            }
            return rocks;
        }

        /// <summary>遺跡の部材（遺跡が無い区画は空）。区画の中心の近くに、柱の列と壁片を置く。自然の陸でない場所には置かない。</summary>
        public List<RuinPiece> Ruin(long key){
            var pieces=new List<RuinPiece>();
            if(Unit(Hash(key,900u))>=RuinChance){return pieces;}
            double yaw=Unit(Hash(key,901u))*Math.PI;
            double cos=Math.Cos(yaw),sin=Math.Sin(yaw);
            double sizeM=this.TileSize;
            double weather=0.25+0.7*Unit(Hash(key,902u));
            // 柱廊: 2 列 × 3〜5 本（間隔 4.2 m、列の間 6 m）。折れた柱が混じる。
            int columns=3+(int)(Hash(key,903u)%3u);
            for(int row=0;row<2;row++){
                for(int k=0;k<columns;k++){
                    uint s=Hash(key,1000u+(uint)(row*10+k));
                    if(Unit(Hash(key,1100u+(uint)(row*10+k)))<0.12){continue;}
                    double lx=(k-(columns-1)*0.5)*4.2,lz=(row-0.5)*6.0;
                    double px=lx*cos-lz*sin,pz=lx*sin+lz*cos;
                    if(!this.Place(key,px,pz,sizeM,out double bx,out double by,out double bz)){continue;}
                    bool broken=Unit(Hash(key,1200u+(uint)(row*10+k)))<0.35;
                    float h=broken?(float)(0.6+1.6*Unit(s)):(float)(3.2+1.6*Unit(s));
                    pieces.Add(new RuinPiece(bx,by,bz,true,(float)(0.38+0.1*Unit(Hash(key,1300u+(uint)k))),0,h,0,(float)weather));
                }
            }
            // 壁片: 柱廊の端に 2〜3 枚（長さ 3〜7 m、厚さ 0.55 m、高さ 0.8〜2.8 m）
            int walls=2+(int)(Hash(key,1400u)%2u);
            for(int w=0;w<walls;w++){
                double lx=((w%2==0)?-1:1)*((columns-1)*0.5*4.2+3.0+2.5*w),lz=(Unit(Hash(key,1500u+(uint)w))-0.5)*8.0;
                double px=lx*cos-lz*sin,pz=lx*sin+lz*cos;
                if(!this.Place(key,px,pz,sizeM,out double bx,out double by,out double bz)){continue;}
                float length=(float)(3+4*Unit(Hash(key,1600u+(uint)w)));
                float wallHeight=(float)(0.8+2.0*Unit(Hash(key,1700u+(uint)w)));
                float wallYaw=(float)(yaw+(Unit(Hash(key,1800u+(uint)w))-0.5)*0.5+(w%2==0?Math.PI/2:0));
                pieces.Add(new RuinPiece(bx,by,bz,false,length,0.55f,wallHeight,wallYaw,(float)weather));
            }
            return pieces;
        }

        /// <summary>区画の中心から局所の東 px・北 pz（m）の点の足元（天体座標）。自然の陸でなければ false。</summary>
        private bool Place(long key,double px,double pz,double tileSize,out double bx,out double by,out double bz){
            bx=by=bz=0;
            // 区画の外へはみ出さない（隣の区画の岩と重ならず、区画ごとに独立に作れる）
            double limit=tileSize*0.5-1.0;
            if(Math.Abs(px)>limit||Math.Abs(pz)>limit){return false;}
            Direction(key,0.5+px/tileSize,0.5+pz/tileSize,out double ux,out double uy,out double uz);
            var dir=new PlanetDouble3(ux,uy,uz);
            if(this.height.NaturalLand(dir)<0.5){return false;}
            double r=this.radius+this.height.SampleHeightMeters(dir,0);
            bx=ux*r;by=uy*r;bz=uz*r;
            return true;
        }

        /// <summary>区画の形を、区画の局所座標で組み立てます（岩は Rock、遺跡は Ruin の部位）。</summary>
        public AsteriaMeshKit BuildTile(long key,out AsteriaLocalFrame frame){
            frame=this.Frame(key,out _);
            var kit=new AsteriaMeshKit{MaxEdge=1000};
            foreach(Rock rock in this.Rocks(key)){AddRock(kit,frame,rock);}
            foreach(RuinPiece piece in this.Ruin(key)){AddRuinPiece(kit,frame,piece);}
            return kit;
        }

        private static readonly Vector3[] IcoVertices;
        private static readonly int[] IcoTriangles;
        private static readonly int[] IcoBaseTriangles;
        /// <summary>正二十面体の頂点の数（細分した頂点の先頭に並ぶ）。</summary>
        private const int IcoBaseCount=12;

        static AsteriaGroundScatterModel(){
            // 正二十面体を 1 回細分（42 頂点・80 面）
            float t=(1f+Mathf.Sqrt(5f))*0.5f;
            var v=new List<Vector3>{
                new(-1,t,0),new(1,t,0),new(-1,-t,0),new(1,-t,0),new(0,-1,t),new(0,1,t),new(0,-1,-t),new(0,1,-t),new(t,0,-1),new(t,0,1),new(-t,0,-1),new(-t,0,1)};
            for(int i=0;i<v.Count;i++){v[i]=v[i].normalized;}
            int[] f={0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8, 3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1};
            IcoBaseTriangles=(int[])f.Clone();
            var mid=new Dictionary<(int,int),int>();
            int Mid(int a,int b){
                var k=a<b?(a,b):(b,a);
                if(mid.TryGetValue(k,out int m)){return m;}
                v.Add(((v[a]+v[b])*0.5f).normalized);
                mid[k]=v.Count-1;
                return v.Count-1;
            }
            var tri=new List<int>();
            for(int i=0;i<f.Length;i+=3){
                int a=f[i],b=f[i+1],c=f[i+2];
                int ab=Mid(a,b),bc=Mid(b,c),ca=Mid(c,a);
                tri.AddRange(new[]{a,ab,ca, b,bc,ab, c,ca,bc, ab,bc,ca});
            }
            IcoVertices=v.ToArray();
            IcoTriangles=tri.ToArray();
        }

        /// <summary>岩: 細分した正二十面体を頂点ごとにゆらし、縦に縮めて少し地面へ沈める（面ごとに法線が違う角張った形）。</summary>
        private static void AddRock(AsteriaMeshKit kit,AsteriaLocalFrame frame,Rock rock){
            Vector3 center=frame.Local(rock.X,rock.Y,rock.Z);
            Quaternion spin=Quaternion.Euler(0,rock.Yaw*Mathf.Rad2Deg,0);
            // 小石（半径 0.12 m 未満）は細分しない正二十面体（20 面）にして頂点を節約する
            bool pebble=rock.Radius<0.12f;
            var p=new Vector3[pebble?IcoBaseCount:IcoVertices.Length];
            for(int i=0;i<p.Length;i++){
                float noise=0.7f+0.6f*(float)Unit(HashSeed(rock.Seed,(uint)i));
                Vector3 d=IcoVertices[i]*noise;
                d.y*=rock.Flatten;
                p[i]=center+spin*(d*rock.Radius)+Vector3.down*(rock.Radius*0.25f);
            }
            kit.Tag=rock.Tone;
            int[] triangles=pebble?IcoBaseTriangles:IcoTriangles;
            for(int i=0;i<triangles.Length;i+=3){
                Vector3 a=p[triangles[i]],b=p[triangles[i+1]],c=p[triangles[i+2]];
                Vector3 outward=(a+b+c)/3f-(center+Vector3.down*(rock.Radius*0.25f));
                kit.Polygon(new[]{a,b,c},outward,AsteriaPart.Rock);
            }
        }

        private static void AddRuinPiece(AsteriaMeshKit kit,AsteriaLocalFrame frame,RuinPiece piece){
            // 足元は地面の起伏（±1 m）より深く沈める（浮いて見えない）。壁の上端は欠けて不揃い、柱の上端はわずかに傾く。
            Vector3 foot=frame.Local(piece.X,piece.Y,piece.Z)+Vector3.down*1.0f;
            kit.Tag=piece.Weathering;
            var bottom=new List<Vector3>();
            var top=new List<Vector3>();
            float full=piece.Height+1.0f;
            uint seed=AsteriaHash.Hash4((uint)(piece.X*7.0),(uint)(piece.Y*7.0),(uint)(piece.Z*7.0),0x4E1Du);
            if(piece.Column){
                const int sides=8;
                for(int k=0;k<sides;k++){
                    float a=2*Mathf.PI*k/sides;
                    var d=new Vector3(Mathf.Cos(a)*piece.SizeX,0,Mathf.Sin(a)*piece.SizeX);
                    float chip=1f-0.12f*(float)Unit(HashSeed(seed,(uint)k));
                    bottom.Add(foot+d);
                    top.Add(foot+d*0.9f+Vector3.up*(full*chip));
                }
            }else{
                Quaternion q=Quaternion.Euler(0,piece.Yaw*Mathf.Rad2Deg,0);
                float hx=piece.SizeX*0.5f,hz=piece.SizeZ*0.5f;
                int k=0;
                foreach(Vector2 c in new[]{new Vector2(hx,hz),new Vector2(-hx,hz),new Vector2(-hx,-hz),new Vector2(hx,-hz)}){
                    Vector3 d=q*new Vector3(c.x,0,c.y);
                    float chip=1f-0.45f*(float)Unit(HashSeed(seed,(uint)k++));
                    bottom.Add(foot+d);
                    top.Add(foot+d+Vector3.up*(full*chip));
                }
            }
            kit.Loft(bottom,top,AsteriaPart.Ruin);
        }

        private uint Hash(long key,uint index){
            return AsteriaHash.Hash4((uint)(key&0xFFFFFFFFL),(uint)(key>>32),index,this.seed);
        }

        private static uint HashSeed(uint seed,uint index)=>AsteriaHash.Hash4(seed,index,0x9E37u,0x7F4Au);

        private static double Unit(uint h)=>AsteriaHash.Unit(h);
    }
}
