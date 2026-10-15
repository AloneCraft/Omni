using System;
using System.Collections.Generic;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    public sealed class CityDistrict{
        public long Id;public double X,Y;public int Era;public bool Active;public double ActiveProbability,Orientation;
    }

    public sealed class CityHood{
        public long Id,District;
        public double CentroidX,CentroidY,StationX,StationY,Area,Orientation;
        public int Cells,Era;
        public bool Active,Interchange;
        public double R,DGate,DAvenue,DRim,Green;
        public double[] Suitability;
        public string Role;
    }

    public sealed class CityFacility{
        public string Kind;
        /// <summary>近隣の施設なら近隣の番号、拠点（医療・文化）なら −1。</summary>
        public long Hood=-1;
        public double X,Y;
        public int Block=-1;
        public bool Added;
    }

    /// <summary>
    /// 都市の L3 地区と生活圏（基準実装 districts.py）。窓（中心と 1 辺）の中の 50 m の格子で、駅の生活圏（近隣）を最短路で分け、
    /// 近隣の用途を適性としきい値（寸法表 roleThresholds）で決め、施設を置きます。どの近隣も近くの入力だけから決まります（DET-2）。
    /// </summary>
    public sealed class AsteriaCityDistricts{
        public const double CellSize=50.0;
        /// <summary>用途の順（適性の配列の添字）。</summary>
        public static readonly string[] AllocatedRoles={"civic","culture","commercial","research","production"};
        private static readonly (int di,int dj,double w)[] Steps={
            (1,0,1.0),(-1,0,1.0),(0,1,1.0),(0,-1,1.0),
            (1,1,Math.Sqrt(2)),(1,-1,Math.Sqrt(2)),(-1,1,Math.Sqrt(2)),(-1,-1,Math.Sqrt(2)),
        };
        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaCitySkeleton sk;
        private readonly AsteriaCityCorridors cor;
        private readonly AsteriaLayout layout;
        public readonly CityGrid Grid;
        public bool[] Walk,Buildable,Canal,Transit;
        public int[] Corridor;
        public long[] Owner;
        public double[] Dist;
        public double TransitWidth;
        public readonly List<CityStation> TrunkStations=new List<CityStation>();
        public readonly List<CityStation> Stations=new List<CityStation>();
        public readonly Dictionary<long,CityDistrict> Districts=new Dictionary<long,CityDistrict>();
        /// <summary>近隣（駅の番号の小さい順）。</summary>
        public readonly List<CityHood> Hoods=new List<CityHood>();
        public readonly Dictionary<long,CityHood> HoodById=new Dictionary<long,CityHood>();
        public readonly List<CityFacility> Facilities=new List<CityFacility>();

        public AsteriaCityDistricts(AsteriaCityEnvironment env,AsteriaCitySkeleton skeleton,AsteriaCityCorridors corridors,CityPoint center,double size){
            this.env=env??throw new ArgumentNullException(nameof(env));
            this.sk=skeleton??throw new ArgumentNullException(nameof(skeleton));
            this.cor=corridors??throw new ArgumentNullException(nameof(corridors));
            this.layout=new AsteriaLayout(env.World);
            this.Grid=CityGrid.Around(center.X,center.Y,size,CellSize);
            this.RasterizeEnvironment();
            this.RasterizeCorridors();
            this.RasterizeTransit();
            skeleton.SecondaryLattice(this.Grid.X0,this.Grid.Y0,this.Grid.X1,this.Grid.Y1);
            foreach(CityStation st in this.StationsNear(12000.0)){if(!st.Secondary){this.TrunkStations.Add(st);}}
            this.Stations.AddRange(this.StationsNear(4000.0));
            this.Catchments(this.Stations,out this.Owner,out this.Dist);
            this.BuildDistricts();
            this.BuildHoods();
            this.PlaceFacilities();
        }

        public int Index(int i,int j)=>j*this.Grid.Nx+i;

        // ------------------------------------------------------------ 格子
        private void RasterizeEnvironment(){
            CityGrid g=this.Grid;
            this.Walk=new bool[g.Nx*g.Ny];
            this.Buildable=new bool[g.Nx*g.Ny];
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    g.Center(i,j,out double x,out double y);
                    this.Walk[this.Index(i,j)]=this.env.Walkable(x,y);
                    this.Buildable[this.Index(i,j)]=this.env.Blocked(x,y)==null;
                }
            }
        }

        private void Stamp(Action<int> set,IReadOnlyList<CityPoint> pts,double width){
            CityGrid g=this.Grid;
            double r=width/2;
            foreach(CityPoint q in M.Resample(pts,g.Cell/2)){
                double x=q.X,y=q.Y;
                int i0=M.FloorDivInt(x-r-g.X0,g.Cell),i1=M.FloorDivInt(x+r-g.X0,g.Cell);
                int j0=M.FloorDivInt(y-r-g.Y0,g.Cell),j1=M.FloorDivInt(y+r-g.Y0,g.Cell);
                for(int j=Math.Max(0,j0);j<Math.Min(g.Ny,j1+1);j++){
                    for(int i=Math.Max(0,i0);i<Math.Min(g.Nx,i1+1);i++){
                        g.Center(i,j,out double px,out double py);
                        if((px-x)*(px-x)+(py-y)*(py-y)<=r*r+(g.Cell*0.5)*(g.Cell*0.5)){set(this.Index(i,j));}
                    }
                }
            }
        }

        private void RasterizeTransit(){
            CityGrid g=this.Grid;
            this.Transit=new bool[g.Nx*g.Ny];
            double width=this.env.World.Node("landmarks","maglev").Number("trackWidth")+2*this.env.Plan.Child("clearances").Number("transitClearance");
            double x0=g.X0-500,y0=g.Y0-500,x1=g.X1+500,y1=g.Y1+500;
            foreach(CityEdge e in this.sk.Edges){
                for(int k=0;k+1<e.Pts.Count;k++){
                    CityPoint a=e.Pts[k],b=e.Pts[k+1];
                    if(Math.Max(a.X,b.X)>=x0&&Math.Min(a.X,b.X)<=x1&&Math.Max(a.Y,b.Y)>=y0&&Math.Min(a.Y,b.Y)<=y1){
                        this.Stamp(c=>this.Transit[c]=true,new[]{a,b},width);
                    }
                }
            }
            this.TransitWidth=width;
        }

        private void RasterizeCorridors(){
            CityGrid g=this.Grid;
            this.Corridor=new int[g.Nx*g.Ny];
            for(int c=0;c<this.Corridor.Length;c++){this.Corridor[c]=-1;}
            this.Canal=new bool[g.Nx*g.Ny];
            double x0=g.X0,y0=g.Y0,x1=g.X1,y1=g.Y1;
            foreach(CityCorridor it in this.cor.Items){
                bool near=false;
                foreach(CityPoint q in it.Pts){
                    if(x0-2000<=q.X&&q.X<=x1+2000&&y0-2000<=q.Y&&q.Y<=y1+2000){near=true;break;}
                }
                if(!near){continue;}
                int n=it.Pts.Count;
                int id=it.Id;
                if(it.Kind=="wedge"){
                    for(int k=0;k<n-1;k+=10){
                        var seg=it.Pts.GetRange(k,Math.Min(n,k+11)-k);
                        this.Stamp(c=>this.Corridor[c]=id,seg,AsteriaCityCorridors.WidthAt(it,(double)k/Math.Max(n-1,1)));
                    }
                }else{
                    this.Stamp(c=>this.Corridor[c]=id,it.Pts,it.Width);
                }
                if(it.Canal!=0){this.Stamp(c=>this.Canal[c]=true,it.Pts,it.Canal);}
            }
            for(int c=0;c<this.Corridor.Length;c++){
                if(!this.Walk[c]){this.Corridor[c]=-1;this.Canal[c]=false;}
            }
        }

        // ------------------------------------------------------------ 生活圏
        private List<CityStation> StationsNear(double reach){
            CityGrid g=this.Grid;
            var output=new List<CityStation>();
            foreach(CityStation s in this.sk.Stations){
                if(g.X0-reach<=s.X&&s.X<=g.X1+reach&&g.Y0-reach<=s.Y&&s.Y<=g.Y1+reach){output.Add(s);}
            }
            return output;
        }

        private void Catchments(List<CityStation> stations,out long[] owner,out double[] dist){
            CityGrid g=this.Grid;
            dist=new double[g.Nx*g.Ny];
            owner=new long[g.Nx*g.Ny];
            for(int c=0;c<dist.Length;c++){dist[c]=double.PositiveInfinity;owner[c]=-1;}
            var heap=new CityHeap();
            foreach(CityStation s in stations){
                int i=Math.Min(g.Nx-1,Math.Max(0,M.FloorDivInt(s.X-g.X0,g.Cell)));
                int j=Math.Min(g.Ny-1,Math.Max(0,M.FloorDivInt(s.Y-g.Y0,g.Cell)));
                g.Center(i,j,out double cx,out double cy);
                double d0=M.Hyp(cx-s.X,cy-s.Y);
                int c=this.Index(i,j);
                if(this.Walk[c]&&d0<dist[c]){
                    dist[c]=d0;
                    owner[c]=s.Id;
                    heap.Push(d0,i,j,s.Id);
                }
            }
            while(heap.Count>0){
                heap.Pop(out double d,out int i,out int j,out long sid);
                if(d>dist[this.Index(i,j)]){continue;}
                foreach(var (di,dj,w) in Steps){
                    int ni=i+di,nj=j+dj;
                    if(0<=ni&&ni<g.Nx&&0<=nj&&nj<g.Ny&&this.Walk[this.Index(ni,nj)]){
                        double nd=d+w*g.Cell;
                        int nc=this.Index(ni,nj);
                        if(nd<dist[nc]){
                            dist[nc]=nd;
                            owner[nc]=sid;
                            heap.Push(nd,ni,nj,sid);
                        }
                    }
                }
            }
        }

        /// <summary>歩ける升の上の多始点の最短距離（8 近傍）。sources は (i, j, 初期距離) の升。</summary>
        public double[] WalkField(IEnumerable<(int i,int j,double d0)> sources){
            CityGrid g=this.Grid;
            var dist=new double[g.Nx*g.Ny];
            for(int c=0;c<dist.Length;c++){dist[c]=double.PositiveInfinity;}
            var heap=new CityHeap();
            foreach(var (i,j,d0) in sources){
                if(0<=i&&i<g.Nx&&0<=j&&j<g.Ny&&this.Walk[this.Index(i,j)]&&d0<dist[this.Index(i,j)]){
                    dist[this.Index(i,j)]=d0;
                    heap.Push(d0,i,j,0);
                }
            }
            while(heap.Count>0){
                heap.Pop(out double d,out int i,out int j,out _);
                if(d>dist[this.Index(i,j)]){continue;}
                foreach(var (di,dj,w) in Steps){
                    int ni=i+di,nj=j+dj;
                    if(0<=ni&&ni<g.Nx&&0<=nj&&nj<g.Ny&&this.Walk[this.Index(ni,nj)]){
                        double nd=d+w*g.Cell;
                        int nc=this.Index(ni,nj);
                        if(nd<dist[nc]){
                            dist[nc]=nd;
                            heap.Push(nd,ni,nj,0);
                        }
                    }
                }
            }
            return dist;
        }

        // ------------------------------------------------------------ 地区
        private CityCenter Gate(){
            foreach(CityCenter c in this.sk.Centers){if(c.Name=="canyonGate"){return c;}}
            throw new InvalidOperationException("峡谷の門の中心がありません。");
        }

        private void BuildDistricts(){
            foreach(CityStation st in this.TrunkStations){
                long sid=st.Id;
                double r=this.env.SpireDistance(st.X,st.Y);
                int era=Math.Max(0,Math.Min(3,(int)((r-this.env.PlazaRadius)/25000)));
                if(M.Unit(sid,0xE7A,0,0)<0.2){era=4;}
                this.env.ToLatLon(st.X,st.Y,out double lat,out double lon);
                AsteriaCube.FromLatLon(lat,lon,out double dx,out double dy,out double dz);
                AsteriaCube.Face(dx,dy,dz,out int face,out double a,out double b);
                AsteriaCube.Cell(a,b,8,out long ix8,out long iy8,out _,out _);
                double p=this.layout.ActiveProbability(face,ix8,iy8);
                this.Districts[sid]=new CityDistrict{
                    Id=sid,X=st.X,Y=st.Y,Era=era,ActiveProbability=p,Active=M.Unit(sid,0xAC7,1,0)<p,Orientation=this.sk.StationDirection(st),
                };
            }
        }

        /// <summary>点の地区: 歩けない所をまたがずに直線で結べる、最も近い幹線の駅（無ければ最も近い駅）。</summary>
        public long DistrictOf(double x,double y){
            var cands=new List<(double d,int order,CityStation st)>();
            for(int k=0;k<this.TrunkStations.Count;k++){
                CityStation st=this.TrunkStations[k];
                cands.Add((M.Hyp(st.X-x,st.Y-y),k,st));
            }
            cands.Sort((u,v)=>u.d!=v.d?u.d.CompareTo(v.d):u.order.CompareTo(v.order));
            for(int c=0;c<Math.Min(12,cands.Count);c++){
                CityStation st=cands[c].st;
                int n=Math.Max(1,(int)(M.Hyp(st.X-x,st.Y-y)/200.0));
                bool clear=true;
                for(int q=1;q<n;q++){
                    if(!this.env.Walkable(x+(st.X-x)*q/n,y+(st.Y-y)*q/n)){clear=false;break;}
                }
                if(clear){return st.Id;}
            }
            return cands[0].st.Id;
        }

        // ------------------------------------------------------------ 近隣
        private double Noise(double x,double y,uint salt,double wavelength=8000.0){
            this.env.ToLatLon(x,y,out double lat,out double lon);
            AsteriaCube.FromLatLon(lat,lon,out double dx,out double dy,out double dz);
            double f=this.env.R*2*Math.PI/wavelength/(2*Math.PI);
            return AsteriaNoise.Fbm(dx,dy,dz,f,2,this.env.World.Seed^salt);
        }

        private double[] Suitability(CityHood h,CityStation st){
            double inter=st.Interchange?1.0:0.0;
            double n1=this.Noise(h.CentroidX,h.CentroidY,0x5A1),n2=this.Noise(h.CentroidX,h.CentroidY,0x5A2),n3=this.Noise(h.CentroidX,h.CentroidY,0x5A3);
            return new[]{
                Math.Exp(-h.DGate/2000.0)+0.3*inter,
                Math.Exp(-h.DAvenue/1000.0)+0.3*Math.Exp(-h.DGate/3000.0),
                0.6*inter+Math.Exp(-h.DGate/4000.0)+0.4*n1,
                Math.Exp(-h.DRim/1200.0)+0.4*n2,
                0.5*(1-Math.Exp(-h.DAvenue/6000.0))+0.5*(1-Math.Exp(-h.DGate/8000.0))+0.6*n3,
            };
        }

        private void BuildHoods(){
            CityGrid g=this.Grid;
            var byId=new Dictionary<long,CityStation>();
            foreach(CityStation s in this.Stations){byId[s.Id]=s;}
            // 近隣ごとの升の数・番号の和・回廊の升の数
            var cells=new SortedDictionary<long,(int count,long si,long sj,int green)>();
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    int c=this.Index(i,j);
                    long o=this.Owner[c];
                    if(o<0){continue;}
                    cells.TryGetValue(o,out var acc);
                    cells[o]=(acc.count+1,acc.si+i,acc.sj+j,acc.green+(this.Corridor[c]>=0?1:0));
                }
            }
            CityCenter gate=this.Gate();
            foreach(var kv in cells){
                long sid=kv.Key;
                var (count,si,sj,green)=kv.Value;
                if(count<8){continue;}
                CityStation st=byId[sid];
                double cx=g.X0+((double)si/count+0.5)*g.Cell;
                double cy=g.Y0+((double)sj/count+0.5)*g.Cell;
                var h=new CityHood{
                    Id=sid,CentroidX=cx,CentroidY=cy,Cells=count,Area=(double)count*g.Cell*g.Cell,StationX=st.X,StationY=st.Y,Interchange=st.Interchange,
                    R=this.env.SpireDistance(cx,cy),DGate=M.Hyp(cx-gate.X,cy-gate.Y),DAvenue=this.env.AvenueDistance(cx,cy),
                    DRim=Math.Max(0.0,this.env.CanyonDistance(cx,cy)-this.env.CanyonWallOuter),Green=(double)green/count,
                };
                long parent=this.DistrictOf(st.X,st.Y);
                if(!this.Districts.TryGetValue(parent,out CityDistrict d)){continue;}
                h.District=parent;
                h.Orientation=this.sk.StationDirection(st);
                h.Era=d.Era;
                h.Active=d.Active;
                h.Suitability=this.Suitability(h,st);
                this.Hoods.Add(h);
                this.HoodById[sid]=h;
            }
            this.Allocate();
        }

        private void Allocate(){
            AsteriaNode th=this.env.Plan.Child("roleThresholds");
            foreach(CityHood h in this.Hoods){
                h.Role=null;
                if(h.Green>0.6){h.Role="park";}
            }
            // 隣り合う近隣（升の上下左右が違う持ち主）
            CityGrid g=this.Grid;
            var adj=new Dictionary<long,HashSet<long>>();
            void Link(long a,long b){
                if(a==b||a<0||b<0){return;}
                if(!adj.TryGetValue(a,out var sa)){sa=new HashSet<long>();adj[a]=sa;}
                if(!adj.TryGetValue(b,out var sb)){sb=new HashSet<long>();adj[b]=sb;}
                sa.Add(b);sb.Add(a);
            }
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    long o=this.Owner[this.Index(i,j)];
                    if(i+1<g.Nx){Link(o,this.Owner[this.Index(i+1,j)]);}
                    if(j+1<g.Ny){Link(o,this.Owner[this.Index(i,j+1)]);}
                }
            }
            for(int r=0;r<AllocatedRoles.Length;r++){
                string role=AllocatedRoles[r];
                double threshold=th.Number(role);
                var order=new List<CityHood>();
                foreach(CityHood u in this.Hoods){if(u.Role==null&&u.Suitability[r]>=threshold){order.Add(u);}}
                foreach(CityHood h in order){
                    if(role=="production"&&adj.TryGetValue(h.Id,out var ns)){
                        bool bad=false;
                        foreach(long n in ns){
                            if(this.HoodById.TryGetValue(n,out CityHood other)&&(other.Role=="civic"||other.Role=="culture")){bad=true;break;}
                        }
                        if(bad){continue;}
                    }
                    h.Role=role;
                }
            }
            foreach(CityHood h in this.Hoods){if(h.Role==null){h.Role="residential";}}
        }

        // ------------------------------------------------------------ 施設
        private void PlaceFacilities(){
            foreach(CityHood h in this.Hoods){
                double ang=h.Orientation*M.DegToRad;
                double ox=Math.Sin(ang+Math.PI/2),oy=Math.Cos(ang+Math.PI/2);
                void Place(string kind,int k,double dist){
                    int side=k%2==0?1:-1;
                    this.Facilities.Add(new CityFacility{Kind=kind,Hood=h.Id,X=h.StationX+side*ox*dist,Y=h.StationY+side*oy*dist});
                }
                if(h.Role=="residential"){
                    Place("school",0,200);
                    Place("market",1,150);
                }
                if(h.Role=="culture"){Place("culture",3,250);}
            }
            // 医療と文化の拠点: 名所の塔を原点にした 4 km の格子点（文化は半格子ずらす）
            double s4=4*this.sk.SecondarySpacing();
            double hx=this.env.Hero.X,hy=this.env.Hero.Y;
            M.BearingVector(this.sk.AvenueBearing,out double ux,out double uy);
            double nx=-uy,ny=ux;
            CityGrid g=this.Grid;
            double x0=g.X0,y0=g.Y0,x1=g.X1,y1=g.Y1;
            int span=(int)(M.Hyp(x1-x0,y1-y0)/s4)+2;
            long ci=M.PyRound(((x0+x1)/2-hx)*ux/s4+((y0+y1)/2-hy)*uy/s4);
            long cj=M.PyRound(((x0+x1)/2-hx)*nx/s4+((y0+y1)/2-hy)*ny/s4);
            foreach((string kind,double off) in new[]{("medical",0.0),("culture",0.5)}){
                for(long i=ci-span;i<=ci+span;i++){
                    for(long j=cj-span;j<=cj+span;j++){
                        double px=hx+ux*(i+off)*s4+nx*(j+off)*s4;
                        double py=hy+uy*(i+off)*s4+ny*(j+off)*s4;
                        if(x0<=px&&px<=x1&&y0<=py&&py<=y1){this.Facilities.Add(new CityFacility{Kind=kind,X=px,Y=py});}
                    }
                }
            }
        }
    }
}
