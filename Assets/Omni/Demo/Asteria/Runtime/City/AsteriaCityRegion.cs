using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 中央都市区の全体（半径 150 km）の粗い計画（段 2）。窓（AsteriaCityRaster、26 km 四方）の外を、窓と同じ層の低解像度のラスタ（Cell m の升）で表します。
    /// 全土の詳しい計画は作れないので、窓の外は次の 3 つだけから決めます（設計書 AsteriaCityGeneration.md の拡張計画、4 段の段 2）:
    /// ・最寄りの幹線の駅の地区: 稼働は窓の中と同じ式（駅の番号のハッシュ &lt; 区の稼働の確率）、灯りの色温度の揺れも同じ駅の番号から。
    /// ・容積率の場（AsteriaCityBlocks.FarTarget の用途と緑地の項を除いた解析式。スパイアからの距離・幹線の駅・副中心）。
    /// ・窓の中の詳しいラスタの統計: 容積率 → 屋根・緑・水・平均の高さ・駅前広場の割合の表（窓で作る）。窓の外へ当てはめるので、境目で平均が合います（SCALE-1）。
    /// 幹線の軌道の線の灯りは、窓と同じ幅の帯が升に占める面積から求めます。
    /// 層と値の意味は AsteriaCityRaster と同じです（Plan: R 屋根と広場、G 緑、B 水、A 平均の高さ ÷ HeightScale。
    /// Lights: R 灯りの点いた高さ ÷ HeightScale、G 線の灯り、B 色温度の寄せ、A 駅前広場）。
    /// 生成は Step で升の行ごとに少しずつ進め、フレームを止めません（BUD-1）。
    /// </summary>
    public sealed class AsteriaCityRegion{
        /// <summary>升の 1 辺（m）。</summary>
        public const double DefaultCell=500.0;
        /// <summary>容積率の表の区間の数と範囲（対数）。</summary>
        public const int Bins=48;
        public const double FarMin=1.5,FarMax=150.0;
        private const double StationBucket=3000.0,BoostReach=6.0;

        public readonly CityGrid Grid;
        /// <summary>RGBA8（行優先）。</summary>
        public readonly byte[] Plan,Lights;
        /// <summary>全部の升を作り終えたか。</summary>
        public bool Done{get;private set;}
        /// <summary>これまでに作った行の数。</summary>
        public int RowsDone{get;private set;}

        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaLayout layout;
        private readonly List<CityStation> trunk=new List<CityStation>();
        private readonly List<CityCenter> subs=new List<CityCenter>();
        private readonly Dictionary<long,List<int>> buckets=new Dictionary<long,List<int>>();
        private readonly double farEdge,farCenter,decay,stationBoost,stationRadius,subBoost,subRadius,plaza;
        // 窓の統計（容積率の区間ごとの、升の値の平均）
        private readonly double[] roof=new double[Bins],green=new double[Bins],water=new double[Bins],height=new double[Bins],plazaShare=new double[Bins];
        private readonly double[] weight=new double[Bins];
        private double baseWarmth=0.5;
        private readonly Dictionary<long,(bool active,double jitter)> districts=new Dictionary<long,(bool,double)>();

        /// <summary>
        /// 窓の詳しいラスタ fine から統計を作ります（窓の中の歩ける升だけ）。trunkWidth は幹線の軌道の幅（m）。
        /// </summary>
        public AsteriaCityRegion(AsteriaCityEnvironment environment,AsteriaCitySkeleton skeleton,AsteriaLayout layout,AsteriaCityRaster fine,double trunkWidth,double cell=DefaultCell){
            this.env=environment??throw new ArgumentNullException(nameof(environment));
            if(skeleton==null){throw new ArgumentNullException(nameof(skeleton));}
            this.layout=layout??throw new ArgumentNullException(nameof(layout));
            if(fine==null){throw new ArgumentNullException(nameof(fine));}
            if(!(cell>0)){throw new ArgumentOutOfRangeException(nameof(cell));}
            AsteriaNode dens=environment.Plan.Child("density");
            this.farEdge=dens.Number("farEdge");this.farCenter=dens.Number("farCenter");this.decay=dens.Number("decay");
            this.stationBoost=dens.Number("stationBoost");this.stationRadius=dens.Number("stationRadius");
            this.subBoost=dens.Number("subCenterBoost");this.subRadius=dens.Number("subCenterRadius");
            this.plaza=environment.PlazaRadius;
            foreach(CityStation s in skeleton.Stations){
                if(s.Secondary){continue;}
                AddTo(this.buckets,Bucket(s.X,s.Y),this.trunk.Count);
                this.trunk.Add(s);
            }
            foreach(CityCenter c in skeleton.Centers){if(c.Kind=="sub"){this.subs.Add(c);}}
            double half=environment.RegionRadius+cell*2;
            int n=(int)Math.Ceiling(2*half/cell);
            this.Grid=new CityGrid(-n*cell/2,-n*cell/2,cell,n,n);
            this.Plan=new byte[n*n*4];
            this.Lights=new byte[n*n*4];
            this.Calibrate(fine);
            this.RasterizeTrunk(skeleton,trunkWidth);
        }

        private static long Bucket(double x,double y)=>((long)Math.Floor(x/StationBucket)<<32)^(uint)(long)Math.Floor(y/StationBucket);
        private static void AddTo(Dictionary<long,List<int>> map,long key,int value){
            if(!map.TryGetValue(key,out var list)){list=new List<int>();map[key]=list;}
            list.Add(value);
        }

        /// <summary>最寄りの幹線の駅（探す範囲は rings 個の升。無ければ -1）と、その距離（m）。</summary>
        private int Nearest(double x,double y,int rings,out double distance){
            int best=-1;
            distance=double.PositiveInfinity;
            long bx=(long)Math.Floor(x/StationBucket),by=(long)Math.Floor(y/StationBucket);
            for(int ring=0;ring<=rings;ring++){
                for(long gx=bx-ring;gx<=bx+ring;gx++){
                    for(long gy=by-ring;gy<=by+ring;gy++){
                        if(Math.Max(Math.Abs(gx-bx),Math.Abs(gy-by))!=ring){continue;}
                        if(!this.buckets.TryGetValue((gx<<32)^(uint)gy,out var list)){continue;}
                        foreach(int i in list){
                            double d=AsteriaCityMath.Hyp(x-this.trunk[i].X,y-this.trunk[i].Y);
                            if(d<distance){distance=d;best=i;}
                        }
                    }
                }
                // 次の輪の最小距離（ring × 升）より近い駅が見つかっていれば、それが最寄り
                if(best>=0&&distance<=ring*StationBucket){break;}
            }
            return best;
        }

        /// <summary>容積率の場（用途と緑地の項を除く。AsteriaCityBlocks.FarTarget と同じ式）。</summary>
        public double FarBase(double x,double y,double stationDistance){
            double r=this.env.SpireDistance(x,y);
            double far=this.farEdge+(this.farCenter-this.farEdge)*Math.Exp(-Math.Max(0.0,r-this.plaza)/this.decay);
            far*=1.0+(this.stationBoost-1.0)*Math.Exp(-stationDistance/this.stationRadius);
            foreach(CityCenter c in this.subs){far*=1.0+this.subBoost*Math.Exp(-AsteriaCityMath.Hyp(x-c.X,y-c.Y)/this.subRadius);}
            return far;
        }

        private static int BinOf(double far){
            double t=(Math.Log(Math.Max(far,FarMin))-Math.Log(FarMin))/(Math.Log(FarMax)-Math.Log(FarMin));
            return Math.Max(0,Math.Min(Bins-1,(int)Math.Floor(t*Bins)));
        }

        /// <summary>窓の詳しいラスタから、容積率の区間ごとの平均を作ります（窓の中の歩ける所を 100 m ごとに標本）。</summary>
        private void Calibrate(AsteriaCityRaster fine){
            CityGrid g=fine.Grid;
            int step=Math.Max(1,(int)Math.Round(100.0/g.Cell));
            double warmthSum=0,warmthWeight=0;
            for(int j=step/2;j<g.Ny;j+=step){
                double y=g.Y0+(j+0.5)*g.Cell;
                for(int i=step/2;i<g.Nx;i+=step){
                    double x=g.X0+(i+0.5)*g.Cell;
                    if(!this.env.Walkable(x,y)){continue;}
                    int s=this.Nearest(x,y,4,out double d);
                    double far=this.FarBase(x,y,s>=0?d:double.PositiveInfinity);
                    int bin=BinOf(far);
                    this.roof[bin]+=fine.Value(i,j,0);
                    this.green[bin]+=fine.Value(i,j,1);
                    this.water[bin]+=fine.Value(i,j,2);
                    this.height[bin]+=fine.Value(i,j,3);
                    this.plazaShare[bin]+=fine.Value(i,j,7);
                    this.weight[bin]+=1;
                    double lit=fine.Value(i,j,4);
                    warmthSum+=lit*fine.Value(i,j,6);
                    warmthWeight+=lit;
                }
            }
            for(int b=0;b<Bins;b++){
                if(this.weight[b]<=0){continue;}
                this.roof[b]/=this.weight[b];this.green[b]/=this.weight[b];this.water[b]/=this.weight[b];
                this.height[b]/=this.weight[b];this.plazaShare[b]/=this.weight[b];
            }
            if(warmthWeight>0){this.baseWarmth=warmthSum/warmthWeight;}
            this.FillGaps();
        }

        /// <summary>窓に標本が無かった区間を、近い区間の値で補います（線形補間、端は最寄りの値）。</summary>
        private void FillGaps(){
            int first=-1,last=-1;
            for(int b=0;b<Bins;b++){if(this.weight[b]>0){if(first<0){first=b;}last=b;}}
            if(first<0){return;}
            for(int b=0;b<Bins;b++){
                if(this.weight[b]>0){continue;}
                if(b<first){this.Copy(first,b);continue;}
                if(b>last){this.Copy(last,b);continue;}
                int lo=b,hi=b;
                while(lo>=0&&this.weight[lo]<=0){lo--;}
                while(hi<Bins&&this.weight[hi]<=0){hi++;}
                double t=(double)(b-lo)/(hi-lo);
                this.roof[b]=this.roof[lo]+(this.roof[hi]-this.roof[lo])*t;
                this.green[b]=this.green[lo]+(this.green[hi]-this.green[lo])*t;
                this.water[b]=this.water[lo]+(this.water[hi]-this.water[lo])*t;
                this.height[b]=this.height[lo]+(this.height[hi]-this.height[lo])*t;
                this.plazaShare[b]=this.plazaShare[lo]+(this.plazaShare[hi]-this.plazaShare[lo])*t;
            }
        }

        private void Copy(int from,int to){
            this.roof[to]=this.roof[from];this.green[to]=this.green[from];this.water[to]=this.water[from];
            this.height[to]=this.height[from];this.plazaShare[to]=this.plazaShare[from];
        }

        /// <summary>容積率 far の、窓の統計の値（R 屋根と広場、G 緑、B 水、A 平均の高さ、駅前広場）。</summary>
        public void Lookup(double far,out double roofShare,out double greenShare,out double waterShare,out double heightScaled,out double plazaFraction){
            int b=BinOf(far);
            roofShare=this.roof[b];greenShare=this.green[b];waterShare=this.water[b];heightScaled=this.height[b];plazaFraction=this.plazaShare[b];
        }

        /// <summary>幹線の軌道（幅 trunkWidth の帯）が升に占める面積の割合を、線の灯り（Lights.G）に足します。</summary>
        private void RasterizeTrunk(AsteriaCitySkeleton skeleton,double trunkWidth){
            CityGrid g=this.Grid;
            var area=new float[g.Nx*g.Ny];
            const double Step=25.0;
            foreach(CityEdge edge in skeleton.Edges){
                var pts=AsteriaCityMath.Resample(edge.Pts,Step);
                for(int k=0;k+1<pts.Count;k++){
                    double mx=(pts[k].X+pts[k+1].X)/2,my=(pts[k].Y+pts[k+1].Y)/2;
                    if(!g.TryIndex(mx,my,out int i,out int j)){continue;}
                    area[j*g.Nx+i]+=(float)(AsteriaCityMath.Hyp(pts[k+1].X-pts[k].X,pts[k+1].Y-pts[k].Y)*trunkWidth);
                }
            }
            double cell2=g.Cell*g.Cell;
            for(int k=0;k<area.Length;k++){
                this.Lights[4*k+1]=ToByte(area[k]/cell2);
            }
        }

        private static byte ToByte(double v)=>(byte)Math.Round(Math.Max(0,Math.Min(1,v))*255);

        /// <summary>升の行を rows 行ぶん進めます。全部作り終えたら Done が true になります。</summary>
        public void Step(int rows){
            CityGrid g=this.Grid;
            int end=Math.Min(g.Ny,this.RowsDone+rows);
            for(int j=this.RowsDone;j<end;j++){
                double y=g.Y0+(j+0.5)*g.Cell;
                for(int i=0;i<g.Nx;i++){
                    double x=g.X0+(i+0.5)*g.Cell;
                    this.Cell(i,j,x,y);
                }
            }
            this.RowsDone=end;
            if(end>=g.Ny){this.Done=true;}
        }

        /// <summary>升の行を、経過時間が milliseconds を超えるまで進めます（最低 1 行）。フレームを止めないための時間の予算です。</summary>
        public void StepFor(double milliseconds){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            do{this.Step(1);}while(!this.Done&&watch.Elapsed.TotalMilliseconds<milliseconds);
        }

        /// <summary>全部を一度に作ります（試験用）。</summary>
        public void Build(){while(!this.Done){this.Step(64);}}

        private void Cell(int i,int j,double x,double y){
            int k=j*this.Grid.Nx+i;
            if(this.env.SpireDistance(x,y)>this.env.RegionRadius+this.Grid.Cell/2||!this.env.Walkable(x,y)){return;}
            int s=this.Nearest(x,y,10,out double d);
            double boostDistance=s>=0&&d<BoostReach*this.stationRadius?d:double.PositiveInfinity;
            double far=this.FarBase(x,y,boostDistance);
            this.Lookup(far,out double roofShare,out double greenShare,out double waterShare,out double heightScaled,out double plazaFraction);
            bool active=false;
            double warmth=this.baseWarmth;
            // 地区ごと（0.8〜1.2）と升ごと（0.7〜1.3）のばらつき。平均は 1 なので、窓の統計の平均は変わらない（街らしい細かさを残す）
            double variation=0.7+0.6*AsteriaCityMath.Unit(i,j,0xC11);
            if(s>=0){
                (bool active,double jitter) dist=this.District(this.trunk[s].Id,this.trunk[s].X,this.trunk[s].Y);
                active=dist.active;
                warmth=Math.Max(0,Math.Min(1,this.baseWarmth+0.3*dist.jitter));
                variation*=0.8+0.4*AsteriaCityMath.Unit(this.trunk[s].Id,0x4E1);
            }
            heightScaled*=variation;
            roofShare=Math.Min(1.0,roofShare*(1.15-0.15*variation));
            this.Plan[4*k]=ToByte(roofShare);
            this.Plan[4*k+1]=ToByte(greenShare);
            this.Plan[4*k+2]=ToByte(waterShare);
            this.Plan[4*k+3]=ToByte(heightScaled);
            // 灯りの点いた高さ（稼働する地区の建物の平均の高さ。窓では灯りの点いた建物の体積だけを足しているので、稼働する地区は高さと同じ）
            this.Lights[4*k]=active?ToByte(heightScaled):(byte)0;
            this.Lights[4*k+2]=ToByte(warmth);
            this.Lights[4*k+3]=ToByte(plazaFraction);
        }

        /// <summary>幹線の駅の地区の稼働と色温度の揺れ（窓と同じ式。AsteriaCityDistricts・AsteriaCityLights）。</summary>
        private (bool active,double jitter) District(long id,double x,double y){
            if(this.districts.TryGetValue(id,out var value)){return value;}
            this.env.ToLatLon(x,y,out double lat,out double lon);
            AsteriaCube.FromLatLon(lat,lon,out double dx,out double dy,out double dz);
            AsteriaCube.Face(dx,dy,dz,out int face,out double a,out double b);
            AsteriaCube.Cell(a,b,8,out long ix8,out long iy8,out _,out _);
            double p=this.layout.ActiveProbability(face,ix8,iy8);
            value=(AsteriaCityMath.Unit(id,0xAC7,1,0)<p,AsteriaCityMath.Unit(id,0x3A7)-0.5);
            this.districts[id]=value;
            return value;
        }
    }
}
