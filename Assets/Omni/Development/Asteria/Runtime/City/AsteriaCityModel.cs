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
    /// 建物の壁の頂点の UV2 に、足元からの高さ・路地の狭さ（壁の外 40 m 以内の別の箱までの距離）・建物の種・灯りの色温度の寄せを入れます
    /// （地面近くの暗さと、夜の窓の灯りのばらつき。AsteriaStructurePass.hlsl）。
    /// </summary>
    public sealed class AsteriaCityModel{
        /// <summary>区画の 1 辺（m）。</summary>
        public const double TileSize=2000;
        /// <summary>建物の足元を地面へ埋める深さ（m。斜面で浮かないように）と、公園・広場・回廊・運河の地面からの高さ（m）。</summary>
        public const double FootingDepth=10,GroundOffset=1.0,CanalOffset=1.5;
        /// <summary>
        /// 壁の外の、向かいの箱を探す距離（m）と、その距離で決める路地の狭さ（街路に面した壁の下限、向かいが接するときの上限）。
        /// 街路（幅 24 m 前後）に面した壁は約 0.6、敷地の間の細い隙間と中庭の壁は 1 に近く、開けた所に面した壁は下限です。
        /// </summary>
        public const double OcclusionReach=40,OcclusionOpen=0.3;
        /// <summary>都市の地面のメッシュの UV2.y の印（AsteriaStructurePass.hlsl がラスタの線の灯りを読む）。</summary>
        public const float GroundLightMark=-2;
        private const double BoxCell=50;

        private readonly AsteriaHeightSource height;
        private readonly double radius;
        private readonly double cx,cy,cz,ex,ey,ez,nx,ny,nz;
        public readonly AsteriaCityEnvironment Environment;
        public readonly AsteriaCitySkeleton Skeleton;
        public readonly AsteriaCityCorridors Corridors;
        public readonly AsteriaCityDistricts Districts;
        public readonly AsteriaCityBlocks Blocks;
        private readonly Dictionary<long,List<int>> buildingsByTile=new Dictionary<long,List<int>>();
        /// <summary>建物のある区画の番号（<see cref="FromKey"/> で ix・iy に戻す）。全体適用の見積もりに使う。</summary>
        public IReadOnlyCollection<long> BuildingTileKeys=>this.buildingsByTile.Keys;
        private readonly Dictionary<long,List<int>> blocksByTile=new Dictionary<long,List<int>>();
        private readonly Dictionary<long,List<CityStrip>> stripsByTile=new Dictionary<long,List<CityStrip>>();
        // 路地の狭さを求める箱の索引（建物 i の箱は boxStart[i] から、形状文法の展開と同じ順）
        private readonly List<CityPoint[]> boxCorners=new List<CityPoint[]>();
        private readonly int[] boxStart;
        private readonly Dictionary<long,List<int>> boxesByCell=new Dictionary<long,List<int>>();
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
            this.boxStart=new int[this.Blocks.Buildings.Count+1];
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
            var boxes=new List<CityBox>(8);
            for(int i=0;i<this.Blocks.Buildings.Count;i++){
                CityBuilding bd=this.Blocks.Buildings[i];
                TileOf(bd.X,bd.Y,out int ix,out int iy);
                AddTo(this.buildingsByTile,Key(ix,iy),i);
                this.boxStart[i]=this.boxCorners.Count;
                boxes.Clear();
                AsteriaCityGrammar.Parts(bd,boxes);
                foreach(CityBox box in boxes){
                    var corners=new CityPoint[4];
                    AsteriaCityGrammar.Corners(box,corners);
                    int id=this.boxCorners.Count;
                    this.boxCorners.Add(corners);
                    double x0=double.PositiveInfinity,y0=double.PositiveInfinity,x1=double.NegativeInfinity,y1=double.NegativeInfinity;
                    foreach(CityPoint c in corners){x0=Math.Min(x0,c.X);x1=Math.Max(x1,c.X);y0=Math.Min(y0,c.Y);y1=Math.Max(y1,c.Y);}
                    for(long gx=(long)Math.Floor(x0/BoxCell);gx<=(long)Math.Floor(x1/BoxCell);gx++){
                        for(long gy=(long)Math.Floor(y0/BoxCell);gy<=(long)Math.Floor(y1/BoxCell);gy++){AddTo(this.boxesByCell,(gx<<32)^(gy&0xFFFFFFFF),id);}
                    }
                }
            }
            this.boxStart[this.Blocks.Buildings.Count]=this.boxCorners.Count;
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

        /// <summary>
        /// 箱 box の壁（平面座標の a → b、外向き out）の路地の狭さ（OcclusionOpen〜1）。壁の中ほどから外へ OcclusionReach の光線を出し、
        /// 自分以外の箱（同じ建物の別の棟も含む。中庭の向かいの棟）に当たる距離 t から OcclusionOpen + (1 − OcclusionOpen)(1 − t / OcclusionReach)。
        /// </summary>
        public double WallOcclusion(int box,CityPoint a,CityPoint b,double outX,double outY){
            double ol=M.Hyp(outX,outY);
            if(!(ol>0)){return OcclusionOpen;}
            double dx=outX/ol,dy=outY/ol;
            double ox=(a.X+b.X)/2+dx*0.5,oy=(a.Y+b.Y)/2+dy*0.5;
            double ex=ox+dx*OcclusionReach,ey=oy+dy*OcclusionReach;
            double best=OcclusionReach;
            for(long gx=(long)Math.Floor(Math.Min(ox,ex)/BoxCell);gx<=(long)Math.Floor(Math.Max(ox,ex)/BoxCell);gx++){
                for(long gy=(long)Math.Floor(Math.Min(oy,ey)/BoxCell);gy<=(long)Math.Floor(Math.Max(oy,ey)/BoxCell);gy++){
                    if(!this.boxesByCell.TryGetValue((gx<<32)^(gy&0xFFFFFFFF),out var list)){continue;}
                    foreach(int other in list){
                        if(other==box){continue;}
                        CityPoint[] c=this.boxCorners[other];
                        for(int k=0;k<4;k++){
                            CityPoint p=c[k],q=c[(k+1)%4];
                            double sx=q.X-p.X,sy=q.Y-p.Y;
                            double denom=dx*sy-dy*sx;
                            if(Math.Abs(denom)<1e-12){continue;}
                            double px=p.X-ox,py=p.Y-oy;
                            double t=(px*sy-py*sx)/denom,u=(px*dy-py*dx)/denom;
                            if(t>0&&t<best&&u>=0&&u<=1){best=t;}
                        }
                    }
                }
            }
            return OcclusionOpen+(1-OcclusionOpen)*(1-best/OcclusionReach);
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
            // 公園・広場・回廊・運河は、遠景のラスタと同じ線の灯り（駅前広場・運河の岸・回廊の縁）を読んで光る印（UV2.y = −2）
            kit.Occlusion=GroundLightMark;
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
            kit.Occlusion=0;
            if(this.buildingsByTile.TryGetValue(key,out var buildings)){
                foreach(int i in buildings){
                    CityBuilding bd=this.Blocks.Buildings[i];
                    double ground=this.Ground(bd.X,bd.Y);
                    // 世代の素材の明るさ、灯りの消えた地区は負
                    kit.Tag=(float)(bd.Active?bd.Tone:-bd.Tone);
                    kit.Seed=(float)AsteriaCityLights.Seed(bd);
                    kit.Warmth=(float)AsteriaCityLights.Warmth(bd);
                    boxes.Clear();
                    AsteriaCityGrammar.Parts(bd,boxes);
                    for(int b=0;b<boxes.Count;b++){
                        CityBox box=boxes[b];
                        AsteriaCityGrammar.Corners(box,corners);
                        var bottom=new Vector3[4];
                        var top=new Vector3[4];
                        float groundY=0;
                        for(int k=0;k<4;k++){
                            Vector3 basePoint=this.Local(frame,corners[k].X,corners[k].Y,ground);
                            groundY+=basePoint.y*0.25f;
                            bottom[k]=basePoint+up*(float)(box.Z0>0?box.Z0:-FootingDepth);
                            top[k]=basePoint+up*(float)box.Z1;
                        }
                        kit.OcclusionGround=groundY;
                        double bcx=(corners[0].X+corners[1].X+corners[2].X+corners[3].X)/4,bcy=(corners[0].Y+corners[1].Y+corners[2].Y+corners[3].Y)/4;
                        Vector3 center=(bottom[0]+bottom[1]+bottom[2]+bottom[3])*0.25f;
                        for(int k=0;k<4;k++){
                            int n=(k+1)%4;
                            Vector3 mid=(bottom[k]+bottom[n])*0.5f;
                            Vector3 outward=mid-center;
                            outward.y=0;
                            double mx=(corners[k].X+corners[n].X)/2,my=(corners[k].Y+corners[n].Y)/2;
                            kit.Occlusion=(float)this.WallOcclusion(this.boxStart[i]+b,corners[k],corners[n],mx-bcx,my-bcy);
                            kit.Quad(bottom[k],bottom[n],top[n],top[k],outward,AsteriaPart.Structure);
                        }
                        kit.Occlusion=0;
                        kit.Quad(top[0],top[1],top[2],top[3],up,AsteriaPart.Light);
                    }
                }
            }
            kit.Tag=0;
            kit.Occlusion=kit.OcclusionGround=kit.Seed=kit.Warmth=0;
            return kit;
        }

        /// <summary>
        /// 区画 (ix, iy) の詳細（建物の屋根のパラペット・庇・屋上設備・マスト。AsteriaCityDetailKit）を、BuildTile と同じ局所座標で一度に組み立てます。
        /// 計画の高さは変えず、基本の区画（BuildTile）の上に重ねて描く（建物の形・壁の窓は基本の区画が受け持つ）。
        /// 長い停止を避けたいときは <see cref="BeginTileDetail"/> で少しずつ作ります。
        /// </summary>
        public AsteriaMeshKit BuildTileDetail(int ix,int iy,out AsteriaLocalFrame frame){
            TileDetailBuilder builder=this.BeginTileDetail(ix,iy);
            builder.Step(double.PositiveInfinity);
            frame=builder.Frame;
            return builder.Kit;
        }

        /// <summary>区画の詳細を、建物ごとに少しずつ作る手順を始めます（Step を呼ぶたびに、時間の予算が尽きるまで建物を進める）。</summary>
        public TileDetailBuilder BeginTileDetail(int ix,int iy){
            this.buildingsByTile.TryGetValue(Key(ix,iy),out List<int> buildings);
            return new TileDetailBuilder(this,this.TileFrame(ix,iy),buildings??new List<int>());
        }

        /// <summary>区画の詳細を、建物ごとに少しずつ作る手順（主スレッドで 1 フレームの停止を短くするため）。</summary>
        public sealed class TileDetailBuilder{
            private readonly AsteriaCityModel model;
            private readonly List<int> buildings;
            private readonly CityPoint[] corners=new CityPoint[4];
            private readonly List<CityBox> boxes=new(8);
            private readonly List<Vector3[]> tops=new(8);
            private int next;

            internal TileDetailBuilder(AsteriaCityModel model,AsteriaLocalFrame frame,List<int> buildings){
                this.model=model;this.Frame=frame;this.buildings=buildings;this.Kit=new AsteriaMeshKit();
            }

            public AsteriaLocalFrame Frame{get;}
            public AsteriaMeshKit Kit{get;}
            public bool Done=>this.next>=this.buildings.Count;
            /// <summary>作り終えた建物の割合（0〜1）。</summary>
            public float Progress=>this.buildings.Count==0?1f:(float)this.next/this.buildings.Count;

            /// <summary>建物を 1 棟ずつ進める。経過が milliseconds を超えたら止める（最低 1 棟は進める）。</summary>
            public void Step(double milliseconds){
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!this.Done){
                    this.AddBuilding(this.buildings[this.next++]);
                    if(watch.Elapsed.TotalMilliseconds>=milliseconds){break;}
                }
                if(this.Done){this.Kit.Tag=0;}
            }

            private void AddBuilding(int index){
                CityBuilding bd=this.model.Blocks.Buildings[index];
                double ground=this.model.Ground(bd.X,bd.Y);
                this.Kit.Tag=(float)(bd.Active?bd.Tone:-bd.Tone);
                this.boxes.Clear();
                this.tops.Clear();
                AsteriaCityGrammar.Parts(bd,this.boxes);
                for(int b=0;b<this.boxes.Count;b++){
                    AsteriaCityGrammar.Corners(this.boxes[b],this.corners);
                    var top=new Vector3[4];
                    for(int k=0;k<4;k++){top[k]=this.model.Local(this.Frame,this.corners[k].X,this.corners[k].Y,ground)+Vector3.up*(float)this.boxes[b].Z1;}
                    this.tops.Add(top);
                }
                for(int b=0;b<this.boxes.Count;b++){
                    int self=b;
                    // より高い別の箱の中の点は、屋根の上ではない（置かない）
                    bool Covered(Vector3 point){
                        for(int j=0;j<this.boxes.Count;j++){
                            if(j!=self&&this.boxes[j].Z1>this.boxes[self].Z1+0.01&&InsideXz(point,this.tops[j])){return true;}
                        }
                        return false;
                    }
                    // 縁のすぐ外が、同じかそれ以上の高さの別の箱の中なら、そこは棟の継ぎ目（屋根が続く、または壁が続く）なので縁を付けない
                    bool Abutting(Vector3 point){
                        for(int j=0;j<this.boxes.Count;j++){
                            if(j!=self&&this.boxes[j].Z1>=this.boxes[self].Z1-0.01&&InsideXz(point,this.tops[j])){return true;}
                        }
                        return false;
                    }
                    // 建物の鍵と箱の番号から決める（同寸の棟が同じ設備の並びにならない）
                    AsteriaCityDetailKit.Roof(this.Kit,this.tops[b],((long)bd.Key<<4)+b,(float)this.boxes[b].Z1,Covered,Abutting);
                }
            }
        }

        /// <summary>
        /// 区画の建物にキットの外装（<see cref="AsteriaKitFacade"/>。壁は 1 階 1 枚、屋根は 4 m ごとの帯）を、建物ごとに少しずつ敷く手順を始めます。
        /// 建物の箱は BuildTile と同じ（AsteriaCityGrammar.Parts）で、基本の区画の上に重ねて描く（基本の区画の箱は残る）。カタログに無い型・変種は何も足さない。
        /// </summary>
        public TileShellBuilder BeginTileShell(int ix,int iy,AsteriaKitCatalog catalog){
            this.buildingsByTile.TryGetValue(Key(ix,iy),out List<int> buildings);
            return new TileShellBuilder(this,this.TileFrame(ix,iy),buildings??new List<int>(),catalog,null);
        }

        /// <summary>
        /// 視点の近くの建物だけに、近景の細部（<see cref="AsteriaKitFacade.AddNearDetail"/>。各階の縁の出っ張りと縦のフィン）を敷く手順を始めます。
        /// 区画の局所座標で eye から水平 radius 以内の箱だけを対象にし、高さは視点の上下 halfWindow の階だけ（それ以外の階は作らない）。外装（<see cref="BeginTileShell"/>）の壁の外に重ねる。
        /// </summary>
        public TileShellBuilder BeginTileNear(int ix,int iy,AsteriaKitCatalog catalog,Vector3 eye,float radius,float halfWindow){
            this.buildingsByTile.TryGetValue(Key(ix,iy),out List<int> buildings);
            return new TileShellBuilder(this,this.TileFrame(ix,iy),buildings??new List<int>(),catalog,new NearView(eye,radius,halfWindow));
        }

        /// <summary>近景の細部を作る範囲（区画の局所座標。eye から水平 radius 以内の箱の、eye の高さの上下 halfWindow の範囲）。</summary>
        public readonly struct NearView{
            public readonly Vector3 Eye;
            public readonly float Radius,HalfWindow;
            public NearView(Vector3 eye,float radius,float halfWindow){this.Eye=eye;this.Radius=radius;this.HalfWindow=halfWindow;}
        }

        /// <summary>
        /// 区画の外装を、箱 1 つずつ少しずつ作る手順（主スレッドで 1 フレームの停止を短くするため）。
        /// 建物 1 棟は、実際の都市で数十〜数百階の壁になり（数千三角形）、1 棟ごとに止まると 1 フレームの停止が時間の予算を大きく超えるので、箱ごとに区切る。
        /// 区画全体は 15 万三角形・約 46 万頂点になり、1 つのメッシュにすると作る（メッシュの生成・転送）だけで 1 フレームが数百 ms 止まるので、
        /// 頂点が <see cref="ChunkVertices"/> に達した建物の切れ目でメッシュを分け（チャンク）、出来たチャンクから <see cref="TryTakeChunk"/> で取り出す。
        /// </summary>
        public sealed class TileShellBuilder{
            /// <summary>1 つのチャンクの頂点数の目安（建物の切れ目で切るので、これを少し超える）。</summary>
            public const int ChunkVertices=40000;
            private readonly AsteriaCityModel model;
            private readonly List<int> buildings;
            private readonly AsteriaKitCatalog catalog;
            private readonly NearView? near;
            private readonly CityPoint[] corners=new CityPoint[4];
            private readonly List<CityBox> boxes=new(8);
            private readonly Vector3[] bottom=new Vector3[4];
            private readonly Vector3[] top=new Vector3[4];
            private readonly Queue<AsteriaMeshKit> completed=new();
            private AsteriaMeshKit kit=new AsteriaMeshKit();
            private int next;
            // 作りかけの建物（箱の途中）
            private CityBuilding current;
            private AsteriaKitCatalog.FacadeStyle currentStyle;
            private double currentGround;
            private int nextBox;

            internal TileShellBuilder(AsteriaCityModel model,AsteriaLocalFrame frame,List<int> buildings,AsteriaKitCatalog catalog,NearView? near){
                this.model=model;this.Frame=frame;this.buildings=buildings;this.catalog=catalog;this.near=near;
            }

            public AsteriaLocalFrame Frame{get;}
            /// <summary>作りかけのチャンク（出来たチャンクは <see cref="TryTakeChunk"/> が返す）。</summary>
            public AsteriaMeshKit Kit=>this.kit;
            public bool Done=>this.current==null&&this.next>=this.buildings.Count;
            /// <summary>取り出せるチャンクがあるか（Done の後は、最後のチャンクも含めて取り出せる）。</summary>
            public bool HasChunk=>this.completed.Count>0;
            /// <summary>外装を敷いた建物の数と、カタログに無くて敷かなかった建物の数（診断用）。</summary>
            public int Dressed{get;private set;}
            public int Skipped{get;private set;}
            /// <summary>作り終えた建物の割合（0〜1）。</summary>
            public float Progress=>this.buildings.Count==0?1f:(float)this.next/this.buildings.Count;

            /// <summary>箱を 1 つずつ進める。経過が milliseconds を超えたら止める（最低 1 つの箱は進める）。</summary>
            public void Step(double milliseconds){
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!this.Done){
                    this.StepOneBox();
                    // 建物の切れ目（Tag は建物の始めに決める）で、頂点が目安に達したらチャンクを出す。出したら 1 回の Step をここで終える（作る時間を 1 回に集めない）
                    if(this.current==null&&this.kit.VertexCount>=ChunkVertices){this.Flush();break;}
                    if(watch.Elapsed.TotalMilliseconds>=milliseconds){break;}
                }
                if(this.Done){this.Flush();}
            }

            private void Flush(){
                if(this.kit.VertexCount==0){return;}
                this.kit.Tag=0;
                this.completed.Enqueue(this.kit);
                this.kit=new AsteriaMeshKit();
            }

            /// <summary>出来たチャンクを 1 つ取り出す。</summary>
            public bool TryTakeChunk(out AsteriaMeshKit chunk){
                if(this.completed.Count==0){chunk=null;return false;}
                chunk=this.completed.Dequeue();
                return true;
            }

            private void StepOneBox(){
                if(this.current==null){
                    CityBuilding bd=this.model.Blocks.Buildings[this.buildings[this.next++]];
                    if(!this.catalog.TryResolve(AsteriaKitFacade.KitType(bd.Type),bd.Key,out AsteriaKitCatalog.Variant variant)){this.Skipped++;return;}
                    double ground=this.model.Ground(bd.X,bd.Y);
                    if(this.near.HasValue&&!this.NearEnough(bd,ground)){return;}
                    this.current=bd;
                    this.currentStyle=variant.Style;
                    this.currentGround=ground;
                    this.boxes.Clear();
                    AsteriaCityGrammar.Parts(bd,this.boxes);
                    this.nextBox=0;
                    // 灯りの消えた地区は負（シェーダーが窓の灯りを弱める）
                    this.kit.Tag=(float)(bd.Active?bd.Tone:-bd.Tone);
                }
                int b=this.nextBox++;
                CityBox box=this.boxes[b];
                AsteriaCityGrammar.Corners(box,this.corners);
                for(int k=0;k<4;k++){
                    Vector3 basePoint=this.model.Local(this.Frame,this.corners[k].X,this.corners[k].Y,this.currentGround);
                    this.bottom[k]=basePoint+Vector3.up*(float)Math.Max(0.0,box.Z0);
                    this.top[k]=basePoint+Vector3.up*(float)box.Z1;
                }
                if(this.near.HasValue){
                    NearView view=this.near.Value;
                    // 箱の外接円（水平）が視点から radius の外なら作らない。高さは視点の上下 halfWindow の階だけ（箱の足元からの高さへ直す）
                    Vector3 center=(this.bottom[0]+this.bottom[1]+this.bottom[2]+this.bottom[3])*0.25f;
                    float reach=0;
                    for(int k=0;k<4;k++){reach=Mathf.Max(reach,Horizontal(this.bottom[k]-center));}
                    if(Horizontal(center-view.Eye)-reach<=view.Radius){
                        float low=view.Eye.y-this.bottom[0].y-view.HalfWindow,high=view.Eye.y-this.bottom[0].y+view.HalfWindow;
                        AsteriaKitFacade.AddNearDetail(this.kit,this.bottom,this.top,box.Z0<=0,((long)this.current.Key<<4)+b,this.currentStyle,low,high);
                    }
                }
                else{AsteriaKitFacade.AddBox(this.kit,this.bottom,this.top,box.Z0<=0,((long)this.current.Key<<4)+b,this.currentStyle);}
                if(this.nextBox>=this.boxes.Count){this.Dressed++;this.current=null;}
            }

            private static float Horizontal(Vector3 v)=>Mathf.Sqrt(v.x*v.x+v.z*v.z);

            /// <summary>建物の中心から、足元（余白に建物の外接円と台座を含める）が視点の範囲に入るか。入らない建物は箱の展開（AsteriaCityGrammar.Parts）もしない。</summary>
            private bool NearEnough(CityBuilding bd,double ground){
                NearView view=this.near.Value;
                Vector3 c=this.model.Local(this.Frame,bd.X,bd.Y,ground);
                double w=Math.Max(bd.W,bd.HasPodium?bd.PodiumW:0),d=Math.Max(bd.D,bd.HasPodium?bd.PodiumD:0);
                float reach=(float)(0.5*Math.Sqrt(w*w+d*d));
                return Horizontal(c-view.Eye)-reach<=view.Radius;
            }
        }

        /// <summary>平面座標 (x, y) にいちばん近い（区画の中心で測る）、建物が minimumBuildings 棟以上ある区画。無ければ false。</summary>
        public bool TryNearestBuildingTile(double x,double y,int minimumBuildings,out int ix,out int iy){
            ix=iy=0;
            double best=double.PositiveInfinity;
            bool found=false;
            foreach(KeyValuePair<long,List<int>> pair in this.buildingsByTile){
                if(pair.Value.Count<minimumBuildings){continue;}
                FromKey(pair.Key,out int tx,out int ty);
                TileCenter(tx,ty,out double cx,out double cy);
                double d=(cx-x)*(cx-x)+(cy-y)*(cy-y);
                // 同じ距離なら区画の番号の小さい方（辞書の順序に依らず決める）
                if(d<best||(d==best&&pair.Key<Key(ix,iy))){best=d;ix=tx;iy=ty;found=true;}
            }
            return found;
        }

        /// <summary>点が、4 隅の四角形（外周の順）の水平な面の中にあるか。</summary>
        private static bool InsideXz(Vector3 p,Vector3[] quad){
            bool positive=false,negative=false;
            for(int k=0;k<4;k++){
                Vector3 a=quad[k],b=quad[(k+1)%4];
                float cross=(b.x-a.x)*(p.z-a.z)-(b.z-a.z)*(p.x-a.x);
                if(cross>0){positive=true;}else if(cross<0){negative=true;}
            }
            return !(positive&&negative);
        }
    }
}
