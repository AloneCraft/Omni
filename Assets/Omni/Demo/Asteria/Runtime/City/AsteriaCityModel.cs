using System;
using System.Collections.Generic;
using UnityEngine;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    /// <summary>緑地回廊・運河の帯の 1 区間（線分 A→B と幅、m）。</summary>
    public readonly struct CityStrip{
        public readonly CityPoint A,B;
        public readonly double Width;
        public readonly bool Canal;
        public CityStrip(CityPoint a,CityPoint b,double width,bool canal){this.A=a;this.B=b;this.Width=width;this.Canal=canal;}

        /// <summary>帯の 4 隅（A の右・B の右・B の左・A の左）。長さ 0 なら false。</summary>
        public bool TryCorners(CityPoint[] output){
            double dx=this.B.X-this.A.X,dy=this.B.Y-this.A.Y,ll=M.Hyp(dx,dy);
            if(!(ll>0)){return false;}
            double ox=-dy/ll*this.Width/2,oy=dx/ll*this.Width/2;
            output[0]=new CityPoint(this.A.X-ox,this.A.Y-oy);
            output[1]=new CityPoint(this.B.X-ox,this.B.Y-oy);
            output[2]=new CityPoint(this.B.X+ox,this.B.Y+oy);
            output[3]=new CityPoint(this.A.X+ox,this.A.Y+oy);
            return true;
        }
    }

    /// <summary>
    /// 中央都市区の都市の計画（AsteriaCityDistricts・AsteriaCityBlocks）から、近景の区画（TileSize 四方）のメッシュを作ります。
    /// 平面座標はスパイアを中心にした心射図法（x = R (d·E)/(d·C)、y = R (d·N)/(d·C)）で、計画の点を天体座標の方向と地面の高さへ写し、
    /// 区画の局所座標（原点は区画の中心の地面、X 東・Y 上・Z 北）へ置きます。建物の足元は計画の 4 隅をそのまま写し、上は区画の上向きへ伸ばします。
    /// 物はその中心がある区画に入れます（区画の境をまたいでよい）。
    /// </summary>
    public sealed class AsteriaCityModel{
        /// <summary>区画の 1 辺（m）。</summary>
        public const double TileSize=2000;
        /// <summary>建物の足元を地面へ埋める深さ（m。斜面で浮かないように）と、公園・広場・回廊・運河の地面からの高さ（m）。</summary>
        public const double FootingDepth=10,GroundOffset=1.0,CanalOffset=1.5;

        private readonly AsteriaHeightSource height;
        private readonly double radius;
        private readonly double cx,cy,cz,ex,ey,ez,nx,ny,nz;
        public readonly AsteriaCityEnvironment Environment;
        public readonly AsteriaCitySkeleton Skeleton;
        public readonly AsteriaCityCorridors Corridors;
        public readonly AsteriaCityDistricts Districts;
        public readonly AsteriaCityBlocks Blocks;
        private readonly Dictionary<long,List<int>> buildingsByTile=new Dictionary<long,List<int>>();
        private readonly Dictionary<long,List<int>> blocksByTile=new Dictionary<long,List<int>>();
        private readonly Dictionary<long,List<CityStrip>> stripsByTile=new Dictionary<long,List<CityStrip>>();
        /// <summary>計画を作るのにかかった時間（ミリ秒、診断用）。</summary>
        public readonly double PlanMilliseconds;

        /// <summary>窓（中心と 1 辺、平面座標の m）の都市の計画を作ります。</summary>
        public AsteriaCityModel(AsteriaWorld world,AsteriaHeightSource height,CityPoint center,double size){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            this.height=height??throw new ArgumentNullException(nameof(height));
            this.radius=world.PlanetRadius;
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            double lat=cs.Number("latitudeDeg")*(Math.PI/180),lon=cs.Number("longitudeDeg")*(Math.PI/180);
            AsteriaFrames.BodyFromLatLon(cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),out this.cx,out this.cy,out this.cz);
            // 天体座標の東（経度の増える向き）と北（緯度の増える向き）。レイヤードシティと同じ式
            this.ex=Math.Cos(lon);this.ey=-Math.Sin(lon);this.ez=0;
            this.nx=-Math.Sin(lat)*Math.Sin(lon);this.ny=-Math.Sin(lat)*Math.Cos(lon);this.nz=Math.Cos(lat);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            this.Environment=new AsteriaCityEnvironment(world);
            this.Skeleton=new AsteriaCitySkeleton(this.Environment);
            this.Corridors=new AsteriaCityCorridors(this.Environment,this.Skeleton);
            this.Districts=new AsteriaCityDistricts(this.Environment,this.Skeleton,this.Corridors,center,size);
            this.Blocks=new AsteriaCityBlocks(this.Environment,this.Skeleton,this.Districts);
            this.PlanMilliseconds=watch.Elapsed.TotalMilliseconds;
            this.Index();
        }

        /// <summary>区画の番号を 1 つの整数にします。</summary>
        public static long Key(int ix,int iy)=>((long)ix<<32)|(uint)iy;
        public static void FromKey(long key,out int ix,out int iy){ix=(int)(key>>32);iy=(int)(key&0xFFFFFFFF);}
        public static void TileOf(double x,double y,out int ix,out int iy){ix=(int)Math.Floor(x/TileSize);iy=(int)Math.Floor(y/TileSize);}
        public static void TileCenter(int ix,int iy,out double x,out double y){x=(ix+0.5)*TileSize;y=(iy+0.5)*TileSize;}

        /// <summary>計画のある区画の番号。</summary>
        public IEnumerable<long> TileKeys{
            get{
                var keys=new HashSet<long>(this.buildingsByTile.Keys);
                keys.UnionWith(this.blocksByTile.Keys);
                keys.UnionWith(this.stripsByTile.Keys);
                return keys;
            }
        }

        private static void AddTo<T>(Dictionary<long,List<T>> map,long key,T value){
            if(!map.TryGetValue(key,out var list)){list=new List<T>();map[key]=list;}
            list.Add(value);
        }

        private void Index(){
            for(int i=0;i<this.Blocks.Buildings.Count;i++){
                CityBuilding bd=this.Blocks.Buildings[i];
                TileOf(bd.X,bd.Y,out int ix,out int iy);
                AddTo(this.buildingsByTile,Key(ix,iy),i);
            }
            for(int i=0;i<this.Blocks.Blocks.Count;i++){
                CityBlock b=this.Blocks.Blocks[i];
                if(b.Kind!="park"&&b.Kind!="plaza"){continue;}
                TileOf(b.CenterX,b.CenterY,out int ix,out int iy);
                AddTo(this.blocksByTile,Key(ix,iy),i);
            }
            foreach(CityStrip strip in Strips(this.Environment,this.Corridors,this.Districts.Grid)){
                TileOf((strip.A.X+strip.B.X)/2,(strip.A.Y+strip.B.Y)/2,out int ix,out int iy);
                AddTo(this.stripsByTile,Key(ix,iy),strip);
            }
        }

        /// <summary>
        /// 緑地回廊と運河を、100 m ごとの帯（線分と幅）に分けます（窓 grid の中で、歩ける所だけ）。近景のメッシュと遠景のラスタが同じ帯を使います。
        /// </summary>
        public static IEnumerable<CityStrip> Strips(AsteriaCityEnvironment environment,AsteriaCityCorridors corridors,CityGrid grid){
            foreach(CityCorridor it in corridors.Items){
                var pts=M.Resample(it.Pts,100.0);
                for(int k=0;k+1<pts.Count;k++){
                    CityPoint a=pts[k],b=pts[k+1];
                    double mx=(a.X+b.X)/2,my=(a.Y+b.Y)/2;
                    if(mx<grid.X0||mx>grid.X1||my<grid.Y0||my>grid.Y1){continue;}
                    if(!environment.Walkable(mx,my)){continue;}
                    double fraction=pts.Count>1?(double)k/(pts.Count-1):0;
                    yield return new CityStrip(a,b,AsteriaCityCorridors.WidthAt(it,fraction),false);
                    if(it.Canal>0){yield return new CityStrip(a,b,it.Canal,true);}
                }
            }
        }

        /// <summary>平面座標（m）→ 天体座標の単位方向。</summary>
        public void Direction(double x,double y,out double bx,out double by,out double bz){
            double u=x/this.radius,v=y/this.radius;
            bx=this.cx+this.ex*u+this.nx*v;by=this.cy+this.ey*u+this.ny*v;bz=this.cz+this.ez*u+this.nz*v;
            double l=Math.Sqrt(bx*bx+by*by+bz*bz);
            bx/=l;by/=l;bz/=l;
        }

        /// <summary>天体座標の単位方向 → 平面座標（m）。中心の反対側の半球では false。</summary>
        public bool TryPlane(double bx,double by,double bz,out double x,out double y){
            double c=bx*this.cx+by*this.cy+bz*this.cz;
            x=y=0;
            if(!(c>0)){return false;}
            x=this.radius*(bx*this.ex+by*this.ey+bz*this.ez)/c;
            y=this.radius*(bx*this.nx+by*this.ny+bz*this.nz)/c;
            return true;
        }

        /// <summary>
        /// 平面座標の軸を、シェーダーの配置の座標（天体座標の X と Y の入れ替え）で返します。
        /// center.xyz = スパイアの単位方向、w = 半径（m）。east・north.xyz = 東・北の単位方向。
        /// </summary>
        public void LayoutAxes(out Vector4 center,out Vector4 east,out Vector4 north){
            center=new Vector4((float)this.cy,(float)this.cx,(float)this.cz,(float)this.radius);
            east=new Vector4((float)this.ey,(float)this.ex,(float)this.ez,0);
            north=new Vector4((float)this.ny,(float)this.nx,(float)this.nz,0);
        }

        /// <summary>平面座標の点の地面の高さ（m、基準半径から）。</summary>
        public double Ground(double x,double y){
            this.Direction(x,y,out double ux,out double uy,out double uz);
            return this.height.SampleHeightMeters(ux,uy,uz);
        }

        /// <summary>区画の置き方（原点は区画の中心の地面、X 東・Y 上・Z 北）。</summary>
        public AsteriaLocalFrame TileFrame(int ix,int iy){
            TileCenter(ix,iy,out double px,out double py);
            this.Direction(px,py,out double ux,out double uy,out double uz);
            double r=this.radius+this.height.SampleHeightMeters(ux,uy,uz);
            double dot=this.nx*ux+this.ny*uy+this.nz*uz;
            var north=new Vector3((float)(this.nx-ux*dot),(float)(this.ny-uy*dot),(float)(this.nz-uz*dot));
            var rotation=Quaternion.LookRotation(north,new Vector3((float)ux,(float)uy,(float)uz));
            return new AsteriaLocalFrame(ux*r,uy*r,uz*r,rotation);
        }

        /// <summary>平面座標の点（高さ h）を区画の局所座標へ。</summary>
        private Vector3 Local(in AsteriaLocalFrame frame,double x,double y,double h){
            this.Direction(x,y,out double ux,out double uy,out double uz);
            double r=this.radius+h;
            return frame.Local(ux*r,uy*r,uz*r);
        }

        /// <summary>区画 (ix, iy) を局所座標で組み立てます。</summary>
        public AsteriaMeshKit BuildTile(int ix,int iy,out AsteriaLocalFrame frame){
            frame=this.TileFrame(ix,iy);
            AsteriaLocalFrame f=frame;
            var kit=new AsteriaMeshKit();
            long key=Key(ix,iy);
            Vector3 up=Vector3.up;
            var corners=new CityPoint[4];
            var boxes=new List<CityBox>(8);
            if(this.blocksByTile.TryGetValue(key,out var blocks)){
                foreach(int i in blocks){
                    CityBlock b=this.Blocks.Blocks[i];
                    var q=new Vector3[4];
                    for(int k=0;k<4;k++){q[k]=this.Local(frame,b.Corners[k].X,b.Corners[k].Y,this.Ground(b.Corners[k].X,b.Corners[k].Y)+GroundOffset);}
                    kit.Tag=0;
                    kit.Quad(q[0],q[1],q[2],q[3],up,b.Kind=="park"?AsteriaPart.Park:AsteriaPart.Light);
                }
            }
            if(this.stripsByTile.TryGetValue(key,out var strips)){
                foreach(CityStrip strip in strips){
                    if(!strip.TryCorners(corners)){continue;}
                    double offset=strip.Canal?CanalOffset:GroundOffset*0.5;
                    Vector3 Corner(CityPoint p)=>this.Local(f,p.X,p.Y,this.Ground(p.X,p.Y)+offset);
                    kit.Tag=0;
                    kit.Quad(Corner(corners[0]),Corner(corners[1]),Corner(corners[2]),Corner(corners[3]),up,strip.Canal?AsteriaPart.Water:AsteriaPart.Park);
                }
            }
            if(this.buildingsByTile.TryGetValue(key,out var buildings)){
                foreach(int i in buildings){
                    CityBuilding bd=this.Blocks.Buildings[i];
                    double ground=this.Ground(bd.X,bd.Y);
                    // 世代の素材の明るさ、灯りの消えた地区は負
                    kit.Tag=(float)(bd.Active?bd.Tone:-bd.Tone);
                    boxes.Clear();
                    AsteriaCityGrammar.Parts(bd,boxes);
                    foreach(CityBox box in boxes){
                        AsteriaCityGrammar.Corners(box,corners);
                        var bottom=new Vector3[4];
                        var top=new Vector3[4];
                        for(int k=0;k<4;k++){
                            Vector3 basePoint=this.Local(frame,corners[k].X,corners[k].Y,ground);
                            bottom[k]=basePoint+up*(float)(box.Z0>0?box.Z0:-FootingDepth);
                            top[k]=basePoint+up*(float)box.Z1;
                        }
                        Vector3 center=(bottom[0]+bottom[1]+bottom[2]+bottom[3])*0.25f;
                        for(int k=0;k<4;k++){
                            int n=(k+1)%4;
                            Vector3 mid=(bottom[k]+bottom[n])*0.5f;
                            Vector3 outward=mid-center;
                            outward.y=0;
                            kit.Quad(bottom[k],bottom[n],top[n],top[k],outward,AsteriaPart.Structure);
                        }
                        kit.Quad(top[0],top[1],top[2],top[3],up,AsteriaPart.Light);
                    }
                }
            }
            kit.Tag=0;
            return kit;
        }
    }
}
