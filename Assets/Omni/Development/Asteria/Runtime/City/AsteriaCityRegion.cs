using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 中央都市区の全体（半径 150 km）の粗い計画（段 2）。窓（AsteriaCityRaster、26 km 四方）の外を、窓と同じ層の低解像度のラスタ（Cell m の升）で表します。
    /// 全土の詳しい計画は作れないので、窓の外は次の 3 つだけから決めます（設計書 AsteriaCityGeneration.md の拡張計画、4 段の段 2）:
    /// ・最寄りの幹線の駅の地区: 稼働は窓の中と同じ式（駅の番号のハッシュ &lt; 区の稼働の確率）、灯りの色温度の揺れも同じ駅の番号から。
    /// ・容積率の場（AsteriaCityBlocks.FarTarget の用途と緑地の項を除いた解析式。スパイアからの距離・幹線の駅・副中心）。
    /// ・窓の中の詳しいラスタの統計: 容積率 → 屋根・緑・水・平均の高さ・駅前広場の割合の表。窓の端から 4 km（DET-2。窓の外が欠けて不完全な帯）を除いた内側で作ります。
    ///   窓の外へ当てはめるので、窓の内側と平均が合います（SCALE-1）。
    /// 幹線の軌道の線の灯りは、窓と同じ幅の帯が升に占める面積から求めます。
    /// 層と値の意味は AsteriaCityRaster と同じです（Plan: R 屋根と広場、G 緑、B 水、A 平均の高さ ÷ HeightScale。
    /// Lights: R 灯りの点いた高さ ÷ HeightScale、G 線の灯り、B 色温度の寄せ、A 駅前広場）。
    /// 升（500 m）より細かい模様（近隣・街路・街区）は、升の値の平均を保ったまま地表のシェーダーが足します（Detail。C# 版は AsteriaCityDetail）。
    /// 生成は Step で升の行ごとに少しずつ進め、フレームを止めません（BUD-1）。
    /// 計画が覆うのは中央都市区の円（半径 150 km）に升の半分の余白を足した範囲までです。縁の外へは広げません: 地表のシェーダーが、縁の手前の
    /// 16 km で計画の色を外側の区域の模様へつなぎ、縁では外側の模様と一致するので、計画が縁で途切れても継ぎ目になりません。
    /// </summary>
    public sealed class AsteriaCityRegion{
        /// <summary>升の 1 辺（m）。</summary>
        public const double DefaultCell=500.0;
        /// <summary>容積率の表の区間の数と範囲（対数）。</summary>
        public const int Bins=48;
        public const double FarMin=1.5,FarMax=150.0;
        private const double StationBucket=3000.0,BoostReach=6.0;
        /// <summary>容積率の表の区間を信頼する標本の数（全標本の割合と、最低の標本の数）。これ未満の区間は偶然の値なので使わない。</summary>
        private const double ReliableShare=0.02;
        private const int ReliableMinimum=8;
        /// <summary>
        /// 局所性の範囲（m。設計書 DET-2）。窓の端からこれより内側の結果は窓に依らないので、窓の端からこの範囲の中は、窓の外が欠けた不完全な値で、窓の統計に使えない。
        /// </summary>
        public const double LocalityRange=4000.0;

        public readonly CityGrid Grid;
        /// <summary>RGBA8（行優先）。</summary>
        public readonly byte[] Plan,Lights;
        /// <summary>升より細かい模様（近隣・街路・街区）の規則。地表のシェーダーへ渡し、試験でも使います。</summary>
        public readonly AsteriaCityDetail Detail;
        /// <summary>全部の升を作り終えたか。</summary>
        public bool Done{get;private set;}
        /// <summary>これまでに作った行の数。</summary>
        public int RowsDone{get;private set;}

        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaLayout layout;
        private readonly List<CityStation> trunk=new List<CityStation>();
        private readonly List<CityCenter> subs=new List<CityCenter>();
        // 幹線の駅の索引（StationBucket 四方の升ごとの駅の番号。bucketStart[k]..bucketStart[k+1] が升 k の駅で、番号の小さい順）
        // 升ごとの駅の数の累積和（bucketPrefix[iy * (bucketNx + 1) + ix] = 升 (0..ix-1, 0..iy-1) の駅の数）。範囲に駅が無いことを一度で判定する
        private readonly int bucketX0,bucketY0,bucketNx,bucketNy;
        private readonly int[] bucketStart,bucketItems,bucketPrefix;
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
                this.trunk.Add(s);
            }
            this.BuildStationIndex(out this.bucketX0,out this.bucketY0,out this.bucketNx,out this.bucketNy,out this.bucketStart,out this.bucketItems,out this.bucketPrefix);
            foreach(CityCenter c in skeleton.Centers){if(c.Kind=="sub"){this.subs.Add(c);}}
            double half=environment.RegionRadius+cell*2;
            int n=(int)Math.Ceiling(2*half/cell);
            this.Grid=new CityGrid(-n*cell/2,-n*cell/2,cell,n,n);
            this.Plan=new byte[n*n*4];
            this.Lights=new byte[n*n*4];
            this.Detail=new AsteriaCityDetail(environment,skeleton);
            this.Calibrate(fine);
            this.RasterizeTrunk(skeleton,trunkWidth);
        }

        private static int BucketOf(double v)=>(int)Math.Floor(v/StationBucket);

        /// <summary>幹線の駅を StationBucket 四方の升へ振り分けた索引（升は駅のある範囲だけ。番号の小さい順を保つ）。</summary>
        private void BuildStationIndex(out int x0,out int y0,out int nx,out int ny,out int[] start,out int[] items,out int[] prefix){
            x0=y0=0;nx=ny=1;
            if(this.trunk.Count>0){
                int x1,y1;
                x0=x1=BucketOf(this.trunk[0].X);
                y0=y1=BucketOf(this.trunk[0].Y);
                foreach(CityStation st in this.trunk){
                    x0=Math.Min(x0,BucketOf(st.X));x1=Math.Max(x1,BucketOf(st.X));
                    y0=Math.Min(y0,BucketOf(st.Y));y1=Math.Max(y1,BucketOf(st.Y));
                }
                nx=x1-x0+1;ny=y1-y0+1;
            }
            start=new int[nx*ny+1];
            items=new int[this.trunk.Count];
            for(int i=0;i<this.trunk.Count;i++){start[(BucketOf(this.trunk[i].Y)-y0)*nx+BucketOf(this.trunk[i].X)-x0+1]++;}
            for(int k=0;k<nx*ny;k++){start[k+1]+=start[k];}
            var fill=new int[nx*ny];
            for(int i=0;i<this.trunk.Count;i++){
                int k=(BucketOf(this.trunk[i].Y)-y0)*nx+BucketOf(this.trunk[i].X)-x0;
                items[start[k]+fill[k]++]=i;
            }
            prefix=new int[(nx+1)*(ny+1)];
            for(int iy=0;iy<ny;iy++){
                for(int ix=0;ix<nx;ix++){
                    prefix[(iy+1)*(nx+1)+ix+1]=start[iy*nx+ix+1]-start[iy*nx+ix]+prefix[iy*(nx+1)+ix+1]+prefix[(iy+1)*(nx+1)+ix]-prefix[iy*(nx+1)+ix];
                }
            }
        }

        /// <summary>升 (gx0..gx1, gy0..gy1)（両端を含む）にある幹線の駅の数。</summary>
        private int StationsIn(int gx0,int gy0,int gx1,int gy1){
            int x0=Math.Max(gx0-this.bucketX0,0),x1=Math.Min(gx1-this.bucketX0,this.bucketNx-1);
            int y0=Math.Max(gy0-this.bucketY0,0),y1=Math.Min(gy1-this.bucketY0,this.bucketNy-1);
            if(x0>x1||y0>y1){return 0;}
            int w=this.bucketNx+1;
            return this.bucketPrefix[(y1+1)*w+x1+1]-this.bucketPrefix[y0*w+x1+1]-this.bucketPrefix[(y1+1)*w+x0]+this.bucketPrefix[y0*w+x0];
        }

        /// <summary>升 (gx, gy) の駅を調べ、x, y からの距離が distance より近ければ best と distance を更新します。</summary>
        private void ScanBucket(int gx,int gy,double x,double y,ref int best,ref double distance){
            int ix=gx-this.bucketX0,iy=gy-this.bucketY0;
            if(ix<0||iy<0||ix>=this.bucketNx||iy>=this.bucketNy){return;}
            int k=iy*this.bucketNx+ix;
            // 平方根は、いまの最短より明らかに遠い駅では取らない（距離の 2 乗の比べ。丸めの余裕を 1e-12 取るので、近い方を選ぶ結果は平方根どうしの比べと同じ）
            double limit=distance*distance*(1.0+1e-12);
            for(int n=this.bucketStart[k];n<this.bucketStart[k+1];n++){
                int i=this.bucketItems[n];
                double dx=x-this.trunk[i].X,dy=y-this.trunk[i].Y;
                if(dx*dx+dy*dy>limit){continue;}
                double d=AsteriaCityMath.Hyp(dx,dy);
                if(d<distance){distance=d;best=i;limit=d*d*(1.0+1e-12);}
            }
        }

        /// <summary>
        /// 最寄りの幹線の駅（探す範囲は rings 個の升。無ければ -1）と、その距離（m）。
        /// 升は中心の升から外へ、輪（中心から升 ring 個離れた升。輪の上の升だけ）ごとに、x・y の小さい順に調べ、距離が同じ駅は先に見つけたものを取ります。
        /// 探す範囲に駅が無いことは、升ごとの駅の数の累積和で先に判定します。
        /// </summary>
        private int Nearest(double x,double y,int rings,out double distance){
            int best=-1;
            distance=double.PositiveInfinity;
            int bx=BucketOf(x),by=BucketOf(y);
            if(this.StationsIn(bx-rings,by-rings,bx+rings,by+rings)==0){return -1;}
            for(int ring=0;ring<=rings;ring++){
                for(int gx=bx-ring;gx<=bx+ring;gx++){
                    if(Math.Abs(gx-bx)==ring){
                        for(int gy=by-ring;gy<=by+ring;gy++){this.ScanBucket(gx,gy,x,y,ref best,ref distance);}
                    }else{
                        this.ScanBucket(gx,by-ring,x,y,ref best,ref distance);
                        this.ScanBucket(gx,by+ring,x,y,ref best,ref distance);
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

        /// <summary>容積率 far の区間の番号（対数で Bins 等分）。</summary>
        public static int BinOf(double far){
            double t=(Math.Log(Math.Max(far,FarMin))-Math.Log(FarMin))/(Math.Log(FarMax)-Math.Log(FarMin));
            return Math.Max(0,Math.Min(Bins-1,(int)Math.Floor(t*Bins)));
        }

        /// <summary>
        /// 窓の統計に使う範囲を、窓の端から内側へ何 m 縮めるか。窓の端からの LocalityRange（DET-2）です。
        /// 窓が小さくて内側が残らなくなる（幅の半分以下になる）のを避けるため、窓の幅の 1/4 を上限にします（実際の窓は 26 km なので 4 km のまま。試験の小さな窓だけが縮む）。
        /// </summary>
        public static double CalibrationReach(CityGrid fine){
            if(fine==null){throw new ArgumentNullException(nameof(fine));}
            return Math.Min(LocalityRange,0.25*Math.Min(fine.Nx,fine.Ny)*fine.Cell);
        }

        /// <summary>
        /// 窓の詳しいラスタから、容積率の区間ごとの平均を作ります（窓の中の歩ける所を 100 m ごとに標本）。
        /// 窓の端から CalibrationReach の中は標本にしません。そこは窓の外が欠けた不完全な値で、同じ容積率の区間でも、端から 4 km を除いた値より平均の高さが 1 割〜半分低く、
        /// 窓の外全体（半径約 90 km より外側、中央都市区の面積の約 6 割）の高さの基準になる低い容積率の区間が、ほぼ端の値で決まって表に段ができていた。
        /// 窓の中の合計との比べは、窓の端から CalibrationReach の内側の升で行います（試験 RegionPlanAgreesWithTheFineRasterInsideTheWindow）。
        /// </summary>
        private void Calibrate(AsteriaCityRaster fine){
            CityGrid g=fine.Grid;
            int step=Math.Max(1,(int)Math.Round(100.0/g.Cell));
            double reach=CalibrationReach(g);
            double xMin=g.X0+reach,xMax=g.X1-reach,yMin=g.Y0+reach,yMax=g.Y1-reach;
            double warmthSum=0,warmthWeight=0;
            for(int j=step/2;j<g.Ny;j+=step){
                double y=g.Y0+(j+0.5)*g.Cell;
                if(y<yMin||y>yMax){continue;}
                for(int i=step/2;i<g.Nx;i+=step){
                    double x=g.X0+(i+0.5)*g.Cell;
                    if(x<xMin||x>xMax||!this.env.Walkable(x,y)){continue;}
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

        /// <summary>容積率の区間 b の中心の容積率（BinOf の逆）。</summary>
        private static double BinFar(int b)=>Math.Exp(Math.Log(FarMin)+(b+0.5)/Bins*(Math.Log(FarMax)-Math.Log(FarMin)));

        /// <summary>
        /// 窓の標本が少ない区間（全標本の ReliableShare 未満）は偶然の値なので捨て、信頼できる区間から補います。
        /// 信頼できる区間の間は線形補間。窓の範囲の外（容積率が窓より低い外縁・高い中心）は、端の信頼できる区間の値を写し、
        /// 高さだけ容積率に比例させます（容積率は床面積の比なので、屋根の割合が同じなら平均の高さは容積率に比例する）。
        /// 以前は標本の数によらず端の区間を写したので、窓に 1〜2 標本しかない区間（駅前の広場や名所の塔の足元）の値が窓の外の全域へ広がり、
        /// 中心の近くは緑 100%・屋根 0%、外縁（半径 120 km より外）は緑 0%・高さ 5 m の平らな面になっていました。
        /// </summary>
        private void FillGaps(){
            double total=0,peak=0;
            for(int b=0;b<Bins;b++){total+=this.weight[b];peak=Math.Max(peak,this.weight[b]);}
            if(!(peak>0)){return;}
            double need=Math.Min(peak,Math.Max(ReliableMinimum,ReliableShare*total));
            int first=-1,last=-1;
            for(int b=0;b<Bins;b++){if(this.weight[b]>=need){if(first<0){first=b;}last=b;}}
            for(int b=0;b<Bins;b++){
                if(b<first||b>last){
                    int edge=b<first?first:last;
                    this.roof[b]=this.roof[edge];this.green[b]=this.green[edge];this.water[b]=this.water[edge];this.plazaShare[b]=this.plazaShare[edge];
                    this.height[b]=this.height[edge]*BinFar(b)/BinFar(edge);
                }else if(this.weight[b]<need){
                    int lo=b,hi=b;
                    while(this.weight[lo]<need){lo--;}
                    while(this.weight[hi]<need){hi++;}
                    double t=(double)(b-lo)/(hi-lo);
                    this.roof[b]=this.roof[lo]+(this.roof[hi]-this.roof[lo])*t;
                    this.green[b]=this.green[lo]+(this.green[hi]-this.green[lo])*t;
                    this.water[b]=this.water[lo]+(this.water[hi]-this.water[lo])*t;
                    this.height[b]=this.height[lo]+(this.height[hi]-this.height[lo])*t;
                    this.plazaShare[b]=this.plazaShare[lo]+(this.plazaShare[hi]-this.plazaShare[lo])*t;
                }
            }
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

    /// <summary>AsteriaCityDetail.Apply の結果（升の値と同じ単位。HeightScale で割った高さ）。</summary>
    public readonly struct AsteriaCityDetailValues{
        /// <summary>屋根と広場・緑の割合（0..1）。水は変わりません。</summary>
        public readonly double Roof,Green;
        /// <summary>建物の平均の高さと、灯りの点いた建物の平均の高さ（どちらも ÷ HeightScale）。</summary>
        public readonly double Height,Lit;
        /// <summary>窓の灯りの倍率（街区ごとのばらつき。平均 1）。</summary>
        public readonly double WindowGain;
        public AsteriaCityDetailValues(double roof,double green,double height,double lit,double windowGain){
            this.Roof=roof;this.Green=green;this.Height=height;this.Lit=lit;this.WindowGain=windowGain;
        }
    }

    /// <summary>
    /// 窓の外の粗い計画（升の 1 辺 500 m）へ、画素より細かい模様を足す規則。地表のシェーダー（AsteriaSurfaceShading.hlsl の AsteriaCityRegionDetail）と
    /// 同じ式の C# 版で、シェーダーへ渡す値（近隣の格子・用途の表）を決め、試験で平均の保存を確かめます。
    /// 三つの尺度で足します。どれも升の値の平均を変えません（SCALE-1）。画素が模様より小さいときは係数が 1 へ戻り、計画の平均のままです。
    /// ・近隣（支線の駅の格子、間隔 Pitch = 1 km。原点は名所の塔、向きは大通りの軸。窓の中の実際の近隣と同じ格子）: 近隣ごとに用途（寸法表 city.plan.landUse の割合）を引き、
    ///   高さと灯りに用途の係数（density.roleFactor。用途の確率で重みを付けた平均が 1）を掛けます。landUse.park の割合の近隣は公園で、緑が広がり屋根・高さ・灯りが減ります
    ///   （公園の強さは計画の緑に比例し、緑が無い所では公園の近隣も他と同じ。緑の平均は計画の値のまま、減らした分の屋根・高さ・灯りは他の近隣へ配り直します）。
    /// ・街路（近隣の中の街区の格子。近隣の駅が中心の街区の格子で、街区の 1 辺は用途の範囲から近隣ごとに決まり、街路の幅は city.plan.streetWidth）:
    ///   街路の上は屋根・緑・高さ・灯りが 0、街区の中は 1 / (1 − 街路の割合の平均) 倍（公園の強さに応じて弱まり、完全な公園には街路が無い）。街路の割合の平均は、近隣の中の線の面積（箱フィルターの積分）で正確に求め、
    ///   計画の舗装の割合（1 − 屋根 − 緑 − 水）を超えないようにします（超えると屋根と緑が 1 を超える）。
    /// ・街区: 高さ（0.5〜1.5 倍）と窓の灯り（0.4〜1.6 倍）のばらつき（一様な乱数なので平均 1）。
    /// 区画の位置と乱数は整数のハッシュ（C#・HLSL・Python で同じ値）で決まるので、同じ場所は同じ模様になります（決定論）。
    /// </summary>
    public sealed class AsteriaCityDetail{
        /// <summary>用途の表の枠の数（シェーダーの ASTERIA_CITY_ROLE_COUNT と同じ。使わない枠は最後の用途の複製）。</summary>
        public const int RoleSlots=8;
        /// <summary>
        /// 公園の近隣の緑の割合の上限（残りは園路・回廊の縁などの舗装と建物）。窓の詳しいラスタでは、緑が 0.3 を超える 1 km の近隣が約 6%（寸法表 landUse.park と同じ）で、その緑の割合の平均が 0.49、
        /// 緑の合計の約 3 割を持つ（デモの窓 26 km で測った）。
        /// </summary>
        public const double ParkGreen=0.5;
        /// <summary>寸法表 city.plan の roles の順（landUse・blockSize・density.roleFactor が全部ある用途だけを使う。energy は landUse が無く、park は ParkShare で別に扱う）。</summary>
        private static readonly string[] RoleNames={"civic","commercial","research","residential","culture","production","energy"};

        /// <summary>近隣の格子の間隔（m。支線の駅の格子と同じ）、街路の幅（m）、公園の近隣の割合（0..1）。</summary>
        public readonly double Pitch,StreetWidth,ParkShare;
        /// <summary>大通りの軸の向き（東・北の単位ベクトル）と、近隣の格子の原点（名所の塔。平面座標 m）。</summary>
        public readonly double AxisX,AxisY,OriginX,OriginY;
        /// <summary>乱数の種（寸法表の seed。シェーダーの AsteriaSeed と同じ）。</summary>
        public readonly uint Seed;
        // 用途ごと（公園を除く）: 累積確率（最後は 2）、街区の 1 辺の範囲（m）、高さの係数
        private readonly double[] cumulative,blockLow,blockHigh,density;

        /// <summary>用途の数（公園を除く）。</summary>
        public int RoleCount=>this.cumulative.Length;

        public AsteriaCityDetail(AsteriaCityEnvironment environment,AsteriaCitySkeleton skeleton){
            if(environment==null){throw new ArgumentNullException(nameof(environment));}
            if(skeleton==null){throw new ArgumentNullException(nameof(skeleton));}
            AsteriaNode plan=environment.Plan;
            AsteriaNode landUse=plan.Child("landUse"),sizes=plan.Child("blockSize"),factors=plan.Child("density").Child("roleFactor");
            var names=new List<string>();
            double total=0,weighted=0;
            foreach(string name in RoleNames){
                if(!landUse.TryNumber(name,out double share)||!(share>0)||!factors.TryNumber(name,out double factor)||!sizes.Has(name)){continue;}
                names.Add(name);
                total+=share;
                weighted+=share*factor;
            }
            if(names.Count==0||names.Count>RoleSlots){throw new InvalidOperationException($"寸法表 city.plan の近隣の用途が {names.Count} 個です（1〜{RoleSlots}）。");}
            double park=landUse.TryNumber("park",out double parkShare)?Math.Max(0.0,parkShare):0.0;
            this.ParkShare=park/(park+total);
            this.cumulative=new double[names.Count];
            this.blockLow=new double[names.Count];
            this.blockHigh=new double[names.Count];
            this.density=new double[names.Count];
            double mean=weighted/total,running=0;
            for(int i=0;i<names.Count;i++){
                running+=landUse.Number(names[i])/total;
                this.cumulative[i]=i==names.Count-1?2.0:running;
                double[] range=sizes.Numbers(names[i]);
                this.blockLow[i]=range[0];
                this.blockHigh[i]=range[1];
                this.density[i]=factors.Number(names[i])/mean;
            }
            this.Pitch=skeleton.SecondarySpacing();
            this.StreetWidth=plan.Number("streetWidth");
            AsteriaCityMath.BearingVector(skeleton.AvenueBearing,out this.AxisX,out this.AxisY);
            this.OriginX=environment.Hero.X;
            this.OriginY=environment.Hero.Y;
            this.Seed=environment.World.Seed;
        }

        /// <summary>用途の表の枠 slot（0..RoleSlots-1）の行。枠が用途の数より後ろなら最後の用途の複製（累積確率は 2）。シェーダーの _AsteriaCityRegionRoles と同じ並びです。</summary>
        public void RoleRow(int slot,out double cumulativeShare,out double low,out double high,out double heightFactor){
            int i=Math.Max(0,Math.Min(this.cumulative.Length-1,slot));
            cumulativeShare=this.cumulative[i];
            low=this.blockLow[i];
            high=this.blockHigh[i];
            heightFactor=this.density[i];
        }

        /// <summary>
        /// 地表のシェーダーのグローバルへ渡す値（float）。frame は _AsteriaCityRegionFrame（xy = 大通りの軸、zw = 近隣の格子の原点）、
        /// parameters は _AsteriaCityRegionDetail（x = 近隣の格子の間隔、y = 街路の幅、z = 公園の近隣の割合、w = 0）、
        /// roles は _AsteriaCityRegionRoles（RoleSlots 行 × 4 = RoleRow の並び）。AsteriaCity が渡し、シェーダーの鏡を使う試験も同じ値を読みます。
        /// </summary>
        public void ShaderValues(out float[] frame,out float[] parameters,out float[] roles){
            frame=new[]{(float)this.AxisX,(float)this.AxisY,(float)this.OriginX,(float)this.OriginY};
            parameters=new[]{(float)this.Pitch,(float)this.StreetWidth,(float)this.ParkShare,0f};
            roles=new float[RoleSlots*4];
            for(int slot=0;slot<RoleSlots;slot++){
                this.RoleRow(slot,out double cumulativeShare,out double low,out double high,out double heightFactor);
                roles[4*slot]=(float)cumulativeShare;
                roles[4*slot+1]=(float)low;
                roles[4*slot+2]=(float)high;
                roles[4*slot+3]=(float)heightFactor;
            }
        }

        /// <summary>用途 role（0..RoleCount-1）の確率（公園を除く近隣の中の割合）。</summary>
        public double RoleProbability(int role){
            double upper=role==this.cumulative.Length-1?1.0:this.cumulative[role];
            double lower=role==0?0.0:this.cumulative[role-1];
            return upper-lower;
        }

        /// <summary>用途の高さの係数（公園を除く近隣の確率で重みを付けた平均が 1）。</summary>
        public double RoleHeightFactor(int role)=>this.density[role];

        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
        private static double Saturate(double v)=>Math.Max(0.0,Math.Min(1.0,v));
        private static uint Cast(double v)=>unchecked((uint)(int)v);

        /// <summary>模様を画素の大きさ footprint（m）に対してそのまま見せる重み（AsteriaPatterns.hlsl の AsteriaResolved）。</summary>
        public static double Resolved(double cellSize,double footprint)=>Saturate(cellSize/Math.Max(footprint*4.0,1e-3)-1.0);

        private static double LineIntegral(double x,double period,double width){
            double q=x/period;
            return Math.Floor(q)*width+Math.Min((q-Math.Floor(q))*period,width);
        }

        /// <summary>周期 period ごとに幅 width の線（x = 0 が線の中心）が、中心 x・幅 filter の画素に占める割合（AsteriaPatterns.hlsl の AsteriaLineCoverage。箱フィルター）。</summary>
        public static double LineCoverage(double x,double period,double width,double filter){
            double f=Math.Max(filter,1e-3);
            double x0=x+0.5*width-0.5*f;
            return Saturate((LineIntegral(x0+f,period,width)-LineIntegral(x0,period,width))/f);
        }

        /// <summary>
        /// 平面座標 (x, y)（m）の画素（大きさ footprint m）の、細部を足した値。入力は升の値（屋根と広場・緑・水の割合、平均の高さ・灯りの点いた高さ ÷ HeightScale）。
        /// シェーダーの AsteriaCityRegionDetail と同じ式です。
        /// </summary>
        public AsteriaCityDetailValues Apply(double x,double y,double footprint,double roof,double green,double water,double height,double lit){
            double pitch=this.Pitch,width=this.StreetWidth,rest=1.0-this.ParkShare;
            double rx=x-this.OriginX,ry=y-this.OriginY;
            double u=rx*this.AxisX+ry*this.AxisY,v=-rx*this.AxisY+ry*this.AxisX;
            double hoodX=Math.Floor(u/pitch+0.5),hoodY=Math.Floor(v/pitch+0.5);
            double localX=u-hoodX*pitch,localY=v-hoodY*pitch;
            uint hx=Cast(hoodX),hy=Cast(hoodY);
            bool park=AsteriaHash.Unit(AsteriaHash.Hash4(hx,hy,this.Seed^0x4F0Du,0u))<this.ParkShare;
            double roleDraw=AsteriaHash.Unit(AsteriaHash.Hash4(hx,hy,this.Seed^0x70E1u,1u));
            int role=this.cumulative.Length-1;
            for(int i=this.cumulative.Length-1;i>=0;i--){if(roleDraw<this.cumulative[i]){role=i;}}
            double period=Lerp(this.blockLow[role],this.blockHigh[role],AsteriaHash.Unit(AsteriaHash.Hash4(hx,hy,this.Seed^0xB10Cu,2u)))+width;
            double resolvedHood=Resolved(pitch,footprint),resolvedBlock=Resolved(period,footprint);

            // 近隣
            double parkGreen=Math.Min(ParkGreen,green/Math.Max(this.ParkShare,1e-4));
            double parkness=parkGreen/ParkGreen;
            double keep=1.0-this.ParkShare*parkness;
            double restGreen=(green-this.ParkShare*parkGreen)/rest;
            double roofScale=(park?1.0-parkness:1.0)/keep;
            double heightScale=(park?1.0-parkness:this.density[role])/keep;
            double roof1=Lerp(roof,roof*roofScale,resolvedHood);
            double green1=Lerp(green,park?parkGreen:restGreen,resolvedHood);
            double height1=Lerp(height,height*heightScale,resolvedHood);
            double lit1=Lerp(lit,lit*heightScale,resolvedHood);

            // 街路と街区
            double streetKeep=1.0,heightJitter=1.0,windowGain=1.0;
            double blockWeight=resolvedBlock*(park?1.0-parkness:1.0);
            if(blockWeight>0.0){
                double lineMean=LineCoverage(0.5*period,period,width,pitch);
                double streetMean=1.0-(1.0-lineMean)*(1.0-lineMean);
                double paving=Math.Max(0.0,1.0-roof1-green1-water);
                double usable=Math.Min(streetMean,paving);
                double fraction=streetMean>1e-6?usable/streetMean:0.0;
                double lineX=LineCoverage(localX+0.5*period,period,width,footprint);
                double lineY=LineCoverage(localY+0.5*period,period,width,footprint);
                double streets=(1.0-(1.0-lineX)*(1.0-lineY))*fraction;
                double blockInside=(1.0-streets)/Math.Max(1.0-usable,1e-3);
                uint bx=Cast(Math.Floor((localX+0.5*period)/period)),by=Cast(Math.Floor((localY+0.5*period)/period));
                double heightDraw=AsteriaHash.Unit(AsteriaHash.Hash4(hx,hy,AsteriaHash.Hash4(bx,by,0u,3u),this.Seed^0xB10Du));
                double lightDraw=AsteriaHash.Unit(AsteriaHash.Hash4(hx,hy,AsteriaHash.Hash4(bx,by,0u,4u),this.Seed^0xB10Eu));
                streetKeep=Lerp(1.0,blockInside,blockWeight);
                heightJitter=Lerp(1.0,0.5+heightDraw,blockWeight);
                windowGain=Lerp(1.0,0.4+1.2*lightDraw,blockWeight);
            }
            double roof2=roof1*streetKeep,green2=green1*streetKeep;
            double room=Math.Max(1.0-water,0.0);
            double fit=roof2+green2>room?room/Math.Max(roof2+green2,1e-6):1.0;
            return new AsteriaCityDetailValues(roof2*fit,green2*fit,height1*streetKeep*heightJitter,lit1*streetKeep*heightJitter,windowGain);
        }
    }
}
