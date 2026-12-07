using System;
using System.Collections.Generic;
using M=Omni.Asteria.AsteriaCityMath;
using G=Omni.Asteria.AsteriaCityGrammar;

namespace Omni.Asteria{
    public sealed class CityBlock{
        public int Id;
        /// <summary>場所から決まる鍵（近隣の駅・格子の番号・小街区の番号）。</summary>
        public uint Key;
        public long Hood;
        /// <summary>block（建物）・park（公園）・plaza（駅前の広場）。</summary>
        public string Kind;
        public CityPoint[] Corners;
        public double CenterX,CenterY,Theta,Size,Far;
        public bool Edge;
        public string Facility;
        public bool AddedPark,AddedFacility;
    }

    /// <summary>
    /// 都市の L4 街区と建築（基準実装 blocks.py）。近隣ごとの格子の街区、公園と施設の被覆（ACC-1）、容積率の場から敷地の床と建物の高さ、
    /// 細長比（FORM-1）、眺望（VIEW-1）・着陸艇（SAFE-1）・日照の包絡（ENV-3）の高さの上限、密度の補償。どれも近くの入力だけから決まります（DET-2）。
    /// </summary>
    public sealed class AsteriaCityBlocks{
        private const double FitMargin=12.0,WalkDetour=1.1,CoverShare=0.9;
        private static readonly Dictionary<string,string> FacilityType=new Dictionary<string,string>{
            {"school","campus"},{"market","hall"},{"medical","slab"},{"culture","hall"},
        };
        private static readonly Dictionary<string,int> SplitDepth=new Dictionary<string,int>{
            {"commercial",2},{"residential",2},{"civic",1},{"culture",1},{"research",1},{"production",1},{"energy",0},
        };
        private static readonly Dictionary<string,(string type,double weight)[]> Types=new Dictionary<string,(string,double)[]>{
            {"commercial",new[]{("tower",0.5),("slab",0.3),("block",0.2)}},
            {"residential",new[]{("court",0.35),("slab",0.3),("terrace",0.15),("stepcourt",0.2)}},
            {"civic",new[]{("civic",1.0)}},
            {"culture",new[]{("hall",0.6),("court",0.4)}},
            {"research",new[]{("campus",0.7),("slab",0.3)}},
            {"production",new[]{("works",1.0)}},
            {"energy",new[]{("works",1.0)}},
        };
        private static readonly (string type,double weight)[] CompactTypes={("court",0.4),("stepcourt",0.35),("block",0.25)};
        private static readonly Dictionary<int,(double height,double tone)> EraStyle=new Dictionary<int,(double,double)>{
            {0,(1.15,0.80)},{1,(1.0,0.70)},{2,(0.95,0.62)},{3,(0.9,0.55)},{4,(1.1,0.90)},
        };

        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaCitySkeleton sk;
        private readonly AsteriaCityDistricts ds;
        private readonly AsteriaNode dens;
        private readonly List<CityCenter> subs=new List<CityCenter>();
        private readonly Dictionary<double,(double[] a,double[] b,bool[] inside,int n)> probeCache=new Dictionary<double,(double[],double[],bool[],int)>();
        private Dictionary<long,List<CityBlock>> byHood;
        private double[] greenField;
        public readonly List<CityBlock> Blocks=new List<CityBlock>();
        public readonly List<CityBuilding> Buildings=new List<CityBuilding>();

        public AsteriaCityBlocks(AsteriaCityEnvironment env,AsteriaCitySkeleton skeleton,AsteriaCityDistricts districts){
            this.env=env??throw new ArgumentNullException(nameof(env));
            this.sk=skeleton??throw new ArgumentNullException(nameof(skeleton));
            this.ds=districts??throw new ArgumentNullException(nameof(districts));
            this.dens=env.Plan.Child("density");
            foreach(CityCenter c in skeleton.Centers){if(c.Kind=="sub"){this.subs.Add(c);}}
            this.BuildBlocks();
            this.GreenAccess();
            this.PlaceFacilities();
            this.ParcelsAndBuildings();
            this.Constraints();
            this.SunEnvelope();
            this.Compensate();
        }

        private double HeightMax=>this.env.World.Node("city","buildingHeights","centralCity").Number("max");

        // ------------------------------------------------------------ 街区
        private struct Fit{public CityPoint[] Corners;public bool CenterCorridor,Transit;}

        private bool Fits(long hid,double ccx,double ccy,double half,double ux,double uy,double vx,double vy,out Fit fit){
            fit=default;
            CityGrid g=this.ds.Grid;
            int ci=M.FloorDivInt(ccx-g.X0,g.Cell),cj=M.FloorDivInt(ccy-g.Y0,g.Cell);
            if(!(0<=ci&&ci<g.Nx&&0<=cj&&cj<g.Ny)||this.ds.Owner[this.ds.Index(ci,cj)]!=hid){return false;}
            if(!this.probeCache.TryGetValue(half,out var probe)){
                double reach=half+FitMargin;
                int n=(int)Math.Ceiling(2*reach/g.Cell)+1;
                double step=2*reach/(n-1);
                var t=new double[n];
                for(int q=0;q<n-1;q++){t[q]=-reach+q*step;}
                t[n-1]=reach;
                var a=new double[n*n];var b=new double[n*n];var inside=new bool[n*n];
                for(int row=0;row<n;row++){
                    for(int col=0;col<n;col++){
                        a[row*n+col]=t[col];
                        b[row*n+col]=t[row];
                        inside[row*n+col]=Math.Abs(t[col])<=half&&Math.Abs(t[row])<=half;
                    }
                }
                probe=(a,b,inside,n);
                this.probeCache[half]=probe;
            }
            int count=probe.n*probe.n;
            var cellIndex=new int[count];
            for(int k=0;k<count;k++){
                double xs=ccx+ux*probe.a[k]+vx*probe.b[k];
                double ys=ccy+uy*probe.a[k]+vy*probe.b[k];
                int i=(int)Math.Floor((xs-g.X0)/g.Cell);
                int j=(int)Math.Floor((ys-g.Y0)/g.Cell);
                if(i<0||j<0||i>=g.Nx||j>=g.Ny){return false;}
                cellIndex[k]=this.ds.Index(i,j);
            }
            for(int k=0;k<count;k++){if(this.ds.Owner[cellIndex[k]]!=hid){return false;}}
            // 公園・広場も含め、すべての街区は建てられない所に置かない
            for(int k=0;k<count;k++){if(!this.ds.Buildable[cellIndex[k]]){return false;}}
            bool centerCorridor=this.ds.Corridor[this.ds.Index(ci,cj)]>=0;
            if(!centerCorridor){
                for(int k=0;k<count;k++){if(probe.inside[k]&&this.ds.Corridor[cellIndex[k]]>=0){return false;}}
            }
            bool transit=false;
            for(int k=0;k<count;k++){if(this.ds.Transit[cellIndex[k]]){transit=true;break;}}
            var corners=new CityPoint[4];
            int c=0;
            foreach((int p,int q) in new[]{(-1,-1),(1,-1),(1,1),(-1,1)}){
                corners[c++]=new CityPoint(ccx+ux*p*half+vx*q*half,ccy+uy*p*half+vy*q*half);
            }
            fit=new Fit{Corners=corners,CenterCorridor=centerCorridor,Transit=transit};
            return true;
        }

        private void BuildBlocks(){
            double sw=this.env.Plan.Number("streetWidth");
            AsteriaNode sizes=this.env.Plan.Child("blockSize");
            foreach(CityHood h in this.ds.Hoods){
                if(h.Role=="park"){continue;}
                double[] range=sizes.Numbers(h.Role);
                double lo=range[0],hi=range[1];
                double size=lo+(hi-lo)*M.Unit(h.Id,0xB10C,0,0);
                double module=size+sw;
                double sub=(size-sw)/2;
                double theta=h.Orientation*M.DegToRad;
                double ux=Math.Sin(theta),uy=Math.Cos(theta);
                double vx=-uy,vy=ux;
                double ox=h.StationX,oy=h.StationY;
                const double reach=1800.0;
                int n=(int)(reach/module)+1;
                double cx0=h.CentroidX,cy0=h.CentroidY;
                long ka0=M.PyRound(((cx0-ox)*ux+(cy0-oy)*uy)/module);
                long kb0=M.PyRound(((cx0-ox)*vx+(cy0-oy)*vy)/module);
                var mine=new List<CityBlock>();
                for(long ka=ka0-n;ka<=ka0+n;ka++){
                    for(long kb=kb0-n;kb<=kb0+n;kb++){
                        double ccx=ox+ux*ka*module+vx*kb*module;
                        double ccy=oy+uy*ka*module+vy*kb*module;
                        bool ok=this.Fits(h.Id,ccx,ccy,size/2,ux,uy,vx,vy,out Fit fit);
                        bool plaza=ka==0&&kb==0;
                        if(ok&&fit.Transit&&!fit.CenterCorridor&&!plaza){ok=false;}   // 幹線の高架の帯（SAFE-2）
                        var cells=new List<(double x,double y,double size,CityPoint[] corners,string kind,int q)>();
                        if(ok){
                            string kind=fit.CenterCorridor?"park":"block";
                            if(plaza){kind="plaza";}
                            cells.Add((ccx,ccy,size,fit.Corners,kind,0));
                        }else if(sub>=50.0){
                            int q=1;
                            foreach((int a,int b) in new[]{(-1,-1),(1,-1),(-1,1),(1,1)}){
                                double sx=ccx+(ux*a+vx*b)*(sub+sw)/2;
                                double sy=ccy+(uy*a+vy*b)*(sub+sw)/2;
                                if(this.Fits(h.Id,sx,sy,sub/2,ux,uy,vx,vy,out Fit f2)&&!(f2.Transit&&!f2.CenterCorridor)){
                                    cells.Add((sx,sy,sub,f2.Corners,f2.CenterCorridor?"park":"block",q));
                                }
                                q++;
                            }
                        }
                        foreach(var cell in cells){
                            var blk=new CityBlock{
                                Id=this.Blocks.Count,Key=M.Key(h.Id,ka,kb,cell.q),Hood=h.Id,Kind=cell.kind,Corners=cell.corners,
                                CenterX=cell.x,CenterY=cell.y,Theta=h.Orientation,Size=cell.size,Edge=cell.size<size,
                            };
                            this.Blocks.Add(blk);
                            mine.Add(blk);
                        }
                    }
                }
                // 近隣の公園: 重心に最も近い全幅の街区（居住・文化・行政）
                if(h.Role=="residential"||h.Role=="culture"||h.Role=="civic"){
                    CityBlock best=null;
                    double bestD=0;
                    foreach(CityBlock b in mine){
                        if(b.Kind!="block"||b.Edge){continue;}
                        double d=M.Hyp(b.CenterX-cx0,b.CenterY-cy0);
                        if(best==null||d<bestD){best=b;bestD=d;}
                    }
                    if(best!=null){best.Kind="park";}
                }
            }
        }

        // ------------------------------------------------------------ 公園と施設の被覆（ACC-1）
        private List<CityBlock> HoodBlocks(long hid){
            if(this.byHood==null){
                this.byHood=new Dictionary<long,List<CityBlock>>();
                foreach(CityBlock b in this.Blocks){
                    if(!this.byHood.TryGetValue(b.Hood,out var list)){list=new List<CityBlock>();this.byHood[b.Hood]=list;}
                    list.Add(b);
                }
            }
            return this.byHood.TryGetValue(hid,out var found)?found:new List<CityBlock>();
        }

        private List<CityBlock> ResidentialBlocks(){
            var output=new List<CityBlock>();
            foreach(CityBlock b in this.Blocks){
                if(b.Kind=="block"&&this.ds.HoodById[b.Hood].Role=="residential"){output.Add(b);}
            }
            return output;
        }

        private static double CoverDistance(double tx,double ty,double sx,double sy)=>Math.Sqrt((tx-sx)*(tx-sx)+(ty-sy)*(ty-sy));

        /// <summary>
        /// 貪欲な被覆: targets から sources（中心と半幅）まで直線 × WalkDetour − 半幅 が reach を超える街区を、
        /// 遠い順に、同じ近隣の街区を convert して覆う。覆った数を返す。
        /// </summary>
        private int Cover(List<CityBlock> targets,List<(double x,double y,double half)> sources,double reach,Action<CityBlock> convert){
            if(targets.Count==0){return 0;}
            int n=targets.Count;
            var d=new double[n];
            for(int k=0;k<n;k++){d[k]=double.PositiveInfinity;}
            foreach(var (sx,sy,half) in sources){
                for(int k=0;k<n;k++){d[k]=Math.Min(d[k],CoverDistance(targets[k].CenterX,targets[k].CenterY,sx,sy)*WalkDetour-half);}
            }
            int added=0;
            while(true){
                var over=new List<int>();
                for(int k=0;k<n;k++){if(d[k]>reach){over.Add(k);}}
                if(over.Count==0){break;}
                int f=over[0];
                foreach(int k in over){if(d[k]>d[f]){f=k;}}
                CityBlock fb=targets[f];
                var cand=new List<int>();
                for(int k=0;k<n;k++){
                    CityBlock b=targets[k];
                    if(b.Hood==fb.Hood&&b.Kind=="block"&&b.Facility==null
                       &&M.Hyp(b.CenterX-fb.CenterX,b.CenterY-fb.CenterY)*WalkDetour-b.Size/2<=reach){cand.Add(k);}
                }
                if(cand.Count==0){
                    d[f]=double.NegativeInfinity;
                    continue;
                }
                int Gain(int k){
                    CityBlock b=targets[k];
                    int g=0;
                    foreach(int o in over){
                        if(CoverDistance(targets[o].CenterX,targets[o].CenterY,b.CenterX,b.CenterY)*WalkDetour-b.Size/2<=reach){g++;}
                    }
                    return g;
                }
                int best=cand[0];
                int bestGain=Gain(best);
                double bestNear=-M.Hyp(targets[best].CenterX-targets[f].CenterX,targets[best].CenterY-targets[f].CenterY);
                for(int c=1;c<cand.Count;c++){
                    int k=cand[c];
                    int gain=Gain(k);
                    double near=-M.Hyp(targets[k].CenterX-targets[f].CenterX,targets[k].CenterY-targets[f].CenterY);
                    if(gain>bestGain||(gain==bestGain&&near>bestNear)){best=k;bestGain=gain;bestNear=near;}
                }
                CityBlock chosen=targets[best];
                convert(chosen);
                for(int k=0;k<n;k++){
                    d[k]=Math.Min(d[k],CoverDistance(targets[k].CenterX,targets[k].CenterY,chosen.CenterX,chosen.CenterY)*WalkDetour-chosen.Size/2);
                }
                d[best]=double.NegativeInfinity;
                added++;
            }
            return added;
        }

        private void GreenAccess(){
            double reach=CoverShare*this.env.Plan.Child("access").Number("walkGreen");
            var sources=new List<(int,int,double)>();
            CityGrid g=this.ds.Grid;
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    int c=this.ds.Index(i,j);
                    if(this.ds.Corridor[c]>=0&&this.ds.Walk[c]){sources.Add((i,j,0.0));}
                }
            }
            this.greenField=this.ds.WalkField(sources);
            var far=new List<(long hood,List<CityBlock> blocks)>();
            var farIndex=new Dictionary<long,int>();
            foreach(CityBlock b in this.ResidentialBlocks()){
                g.TryIndex(b.CenterX,b.CenterY,out int i,out int j);
                if(this.greenField[this.ds.Index(i,j)]>reach){
                    if(!farIndex.TryGetValue(b.Hood,out int at)){at=far.Count;farIndex[b.Hood]=at;far.Add((b.Hood,new List<CityBlock>()));}
                    far[at].blocks.Add(b);
                }
            }
            // 基本の公園（どの近隣でもその近隣だけで決まる）と、自分の近隣で足した公園を数える
            var baseParks=new List<(double,double,double)>();
            foreach(CityBlock b in this.Blocks){if(b.Kind=="park"){baseParks.Add((b.CenterX,b.CenterY,b.Size/2));}}
            foreach(var (hid,targets) in far){
                var sources2=new List<(double,double,double)>(baseParks);
                foreach(CityBlock b in this.HoodBlocks(hid)){if(b.AddedPark){sources2.Add((b.CenterX,b.CenterY,b.Size/2));}}
                this.Cover(targets,sources2,reach,b=>{b.Kind="park";b.AddedPark=true;});
            }
        }

        private void PlaceFacilities(){
            foreach(CityFacility f in this.ds.Facilities){
                CityBlock best=null;
                double bestD=0;
                foreach(CityBlock b in this.Blocks){
                    if(b.Kind!="block"||b.Facility!=null){continue;}
                    double d=M.Hyp(b.CenterX-f.X,b.CenterY-f.Y);
                    if(f.Hood>=0){
                        if(b.Hood!=f.Hood){continue;}
                    }else if(!(d<1500)){
                        continue;
                    }
                    if(best==null||d<bestD){best=b;bestD=d;}
                }
                if(best==null){f.Block=-1;continue;}
                best.Facility=f.Kind;
                f.Block=best.Id;
                f.X=best.CenterX;f.Y=best.CenterY;
            }
            double reach=CoverShare*this.env.Plan.Child("access").Number("walkDaily");
            foreach(string kind in new[]{"school","market"}){
                var byHoodTargets=new List<(long hood,List<CityBlock> blocks)>();
                var index=new Dictionary<long,int>();
                foreach(CityBlock b in this.ResidentialBlocks()){
                    if(b.Facility!=null){continue;}
                    if(!index.TryGetValue(b.Hood,out int at)){at=byHoodTargets.Count;index[b.Hood]=at;byHoodTargets.Add((b.Hood,new List<CityBlock>()));}
                    byHoodTargets[at].blocks.Add(b);
                }
                // L3 の施設（どの近隣でもその近隣だけで決まる）と、自分の近隣で足した施設を数える
                var baseSources=new List<(double,double,double)>();
                foreach(CityBlock b in this.Blocks){if(b.Facility==kind){baseSources.Add((b.CenterX,b.CenterY,0.0));}}
                foreach(var (hid,targets) in byHoodTargets){
                    var sources=new List<(double,double,double)>(baseSources);
                    foreach(CityBlock b in this.HoodBlocks(hid)){if(b.Facility==kind&&b.AddedFacility){sources.Add((b.CenterX,b.CenterY,0.0));}}
                    string k2=kind;
                    this.Cover(targets,sources,reach,b=>{
                        b.Facility=k2;
                        b.AddedFacility=true;
                        this.ds.Facilities.Add(new CityFacility{Kind=k2,Hood=b.Hood,X=b.CenterX,Y=b.CenterY,Block=b.Id,Added=true});
                    });
                }
            }
        }

        // ------------------------------------------------------------ 敷地と建物
        /// <summary>容積率の目標（寸法表 density）。</summary>
        public double FarTarget(double x,double y,string role){
            double farEdge=this.dens.Number("farEdge"),farCenter=this.dens.Number("farCenter");
            double r=this.env.SpireDistance(x,y);
            double far=farEdge+(farCenter-farEdge)*Math.Exp(-Math.Max(0.0,r-this.env.PlazaRadius)/this.dens.Number("decay"));
            double dst=double.PositiveInfinity;
            foreach(CityStation s in this.ds.TrunkStations){dst=Math.Min(dst,M.Hyp(x-s.X,y-s.Y));}
            far*=1.0+(this.dens.Number("stationBoost")-1.0)*Math.Exp(-dst/this.dens.Number("stationRadius"));
            foreach(CityCenter c in this.subs){
                far*=1.0+this.dens.Number("subCenterBoost")*Math.Exp(-M.Hyp(x-c.X,y-c.Y)/this.dens.Number("subCenterRadius"));
            }
            if(this.ds.Grid.TryIndex(x,y,out int i,out int j)){
                AsteriaNode ge=this.dens.Child("greenEdge");
                double t=Math.Min(1.0,this.greenField[this.ds.Index(i,j)]/ge.Number("radius"));
                double factor=ge.Number("factor");
                far*=factor+(1.0-factor)*t*t*(3-2*t);
            }
            return far*this.dens.Child("roleFactor").Number(role);
        }

        private static void Split(double cx,double cy,double a,double b,int depth,uint key,List<(double cx,double cy,double a,double b)> output){
            if(depth<=0){output.Add((cx,cy,a,b));return;}
            double t=0.4+0.2*M.Unit(key,depth,0x5B1,0);
            if(a>=b){
                double a1=a*t,a2=a*(1-t);
                Split(cx-a/2+a1/2,cy,a1,b,depth-1,unchecked(key*2+1),output);
                Split(cx+a/2-a2/2,cy,a2,b,depth-1,unchecked(key*2+2),output);
            }else{
                double b1=b*t,b2=b*(1-t);
                Split(cx,cy-b/2+b1/2,a,b1,depth-1,unchecked(key*2+1),output);
                Split(cx,cy+b/2-b2/2,a,b2,depth-1,unchecked(key*2+2),output);
            }
        }

        private static string PickType(string role,uint key){
            double u=M.Unit(key,0x7E9,0,0);
            double acc=0.0;
            var list=Types[role];
            foreach(var (t,w) in list){
                acc+=w;
                if(u<acc){return t;}
            }
            return list[list.Length-1].type;
        }

        private void ParcelsAndBuildings(){
            double hmax=this.HeightMax;
            double fh=this.dens.Number("floorHeight");
            foreach(CityBlock blk in this.Blocks){
                if(blk.Kind!="block"){continue;}
                CityHood h=this.ds.HoodById[blk.Hood];
                string role=h.Role;
                string facility=blk.Facility;
                int depth=SplitDepth.TryGetValue(role,out int sd)?sd:1;
                if(role=="residential"&&M.Unit(blk.Key,0xDE7,0,0)<0.4){depth=3;}
                if(blk.Edge){depth=Math.Max(0,depth-2);}
                if(facility!=null){depth=0;}
                double far=this.FarTarget(blk.CenterX,blk.CenterY,facility!=null?"civic":role);
                blk.Far=far;
                List<CityBuilding> made;
                // FORM-1: 細長比を超える建物があれば、敷地の分割を 1 段ずつ減らす。分割 0 でも超えれば高さを切る
                while(true){
                    made=this.MakeBuildings(blk,h,role,facility,depth,far,hmax,fh);
                    bool allOk=true;
                    foreach(CityBuilding bd in made){if(!(bd.H<=G.MaxHeight(bd))){allOk=false;break;}}
                    if(depth==0||allOk){break;}
                    depth--;
                }
                foreach(CityBuilding bd in made){
                    if(bd.H>G.MaxHeight(bd)){
                        bd.H=G.MaxHeight(bd);
                        if(bd.HasPodium){bd.PodiumH=Math.Min(bd.PodiumH,bd.H);}
                    }
                    bd.Id=this.Buildings.Count;
                    this.Buildings.Add(bd);
                }
            }
        }

        private List<CityBuilding> MakeBuildings(CityBlock blk,CityHood h,string role,string facility,int depth,double far,double hmax,double fh){
            var parcels=new List<(double cx,double cy,double a,double b)>();
            Split(0.0,0.0,blk.Size,blk.Size,depth,blk.Key,parcels);
            double theta=blk.Theta*M.DegToRad;
            double ux=Math.Sin(theta),uy=Math.Cos(theta);
            double vx=-uy,vy=ux;
            var (eraH,eraTone)=EraStyle[h.Era];
            var output=new List<CityBuilding>();
            for(int k=0;k<parcels.Count;k++){
                var (pa,pb,la,lb)=parcels[k];
                uint key=M.Key(blk.Key,k);
                double x=blk.CenterX+ux*pa+vx*pb;
                double y=blk.CenterY+uy*pa+vy*pb;
                double target=far*la*lb;
                double jitter=Math.Exp(0.3*(2*M.Unit(key,0x10F,0,0)-1));
                CityBuilding Build(string type)=>this.Building(blk,h,role,facility,type,x,y,la,lb,target,jitter*eraH,hmax,fh,eraTone,key);
                if(facility!=null||depth>0){
                    output.Add(Build(facility!=null?FacilityType[facility]:PickType(role,key)));
                    continue;
                }
                // 分割 0: 用途の語彙と小さな敷地の型のうち、容積率を細長比の内に収められる型から、ハッシュの重みで選ぶ
                var names=new List<string>();
                var weights=new Dictionary<string,double>();
                foreach(var (t,w) in Types[role]){names.Add(t);weights[t]=w;}
                foreach(var (t,w) in CompactTypes){
                    if(!weights.ContainsKey(t)){names.Add(t);weights[t]=0.0;}
                    weights[t]=Math.Max(weights[t],w*0.5);
                }
                var built=new Dictionary<string,CityBuilding>();
                foreach(string t in names){built[t]=Build(t);}
                var feasible=new List<string>();
                foreach(string t in names){if(built[t].H<=G.MaxHeight(built[t])){feasible.Add(t);}}
                if(feasible.Count==0){
                    CityBuilding best=null;
                    double bestRatio=0;
                    foreach(string t in names){
                        double ratio=built[t].H/G.MaxHeight(built[t]);
                        if(best==null||ratio<bestRatio){best=built[t];bestRatio=ratio;}
                    }
                    output.Add(best);
                    continue;
                }
                string first=PickType(role,key);
                if(feasible.Contains(first)){output.Add(built[first]);continue;}
                double total=0;
                foreach(string t in feasible){total+=weights[t];}
                double u=M.Unit(key,0x7EA,0,0)*total;
                double acc=0.0;
                string pick=feasible[feasible.Count-1];
                foreach(string t in feasible){
                    acc+=weights[t];
                    if(u<acc){pick=t;break;}
                }
                output.Add(built[pick]);
            }
            return output;
        }

        private CityBuilding Building(CityBlock blk,CityHood h,string role,string facility,string type,double x,double y,double la,double lb,
                                      double target,double scale,double hmax,double fh,double eraTone,uint key){
            double setback=type!="works"?8.0:12.0;
            double w=Math.Max(10.0,la-2*setback),d=Math.Max(10.0,lb-2*setback);
            var bd=new CityBuilding{
                Key=key,Block=blk.Id,Hood=h.Id,District=h.District,Type=type,Role=role,Facility=facility,Era=h.Era,Tone=eraTone,Active=h.Active,
                X=x,Y=y,Theta=blk.Theta,Parcel=la*lb,
            };
            if(type=="tower"){
                // 基壇（敷地の 85%、高さは塔の 8%、最低 20 m）
                bd.HasPodium=true;
                bd.PodiumW=w*0.85;bd.PodiumD=d*0.85;bd.PodiumH=20.0;
                w*=0.55;d*=0.55;
            }
            bd.W=w;bd.D=d;
            bd.H=Math.Max(12.0,Math.Min(hmax,target*fh/G.FloorCoefficient(bd)*scale));
            bd.FloorTarget=target;
            if(bd.HasPodium){bd.PodiumH=Math.Min(bd.H,Math.Max(20.0,bd.H*0.08));}
            return bd;
        }

        // ------------------------------------------------------------ 制約
        private void Constraints(){
            double spireTop=this.env.World.Node("landmarks","centralSpire","crown").Number("top");
            CityPoint hero=this.env.Hero;
            AsteriaNode view=this.env.Plan.Child("view");
            double walkH=view.Number("walkwayHeight"),viewHalf=view.Number("corridorHalfWidth");
            var approach=new CityPoint(hero.X-3000.0,hero.Y);
            foreach(CityBuilding bd in this.Buildings){
                double limit=double.PositiveInfinity;
                // VIEW-1: 空中通路 → スパイアの頂部の視線
                double dLine=M.SegDistance(bd.X,bd.Y,hero.X,hero.Y,this.env.Spire.X,this.env.Spire.Y,out double t);
                if(dLine<viewHalf+Math.Max(bd.W,bd.D)/2){
                    double dist=t*M.Hyp(hero.X-this.env.Spire.X,hero.Y-this.env.Spire.Y);
                    double sight=walkH+(spireTop-walkH)*t-dist*dist/(2*this.env.R);
                    if(sight-20<limit){limit=sight-20;}
                }
                // SAFE-1: 着陸艇の経路の下
                double dApp=M.SegDistance(bd.X,bd.Y,approach.X,approach.Y,hero.X,hero.Y,out double t2);
                if(dApp<200+Math.Max(bd.W,bd.D)/2){
                    double pathH=1100.0+(900.0-1100.0)*t2;
                    if(pathH-50<limit){limit=pathH-50;}
                }
                bd.Limit=limit;
                if(bd.H>limit){
                    bd.H=Math.Max(10.0,limit);
                    if(bd.HasPodium){bd.PodiumH=Math.Min(bd.PodiumH,bd.H);}
                }
            }
        }

        /// <summary>凸多角形（(t, w) の点の列）を t ≥ tmin、w0 ≤ w ≤ w1 で切り、残りの最小の t（空なら NaN）。</summary>
        private static double FirstHit(CityPoint[] poly,double tmin,double w0,double w1){
            List<CityPoint> Clip(List<CityPoint> pts,Func<CityPoint,bool> inside,Func<CityPoint,CityPoint,CityPoint> cross){
                var output=new List<CityPoint>();
                for(int k=0;k<pts.Count;k++){
                    CityPoint a=pts[k],b=pts[(k+1)%pts.Count];
                    bool ia=inside(a),ib=inside(b);
                    if(ia){output.Add(a);}
                    if(ia!=ib){output.Add(cross(a,b));}
                }
                return output;
            }
            CityPoint AtT(CityPoint a,CityPoint b,double v){double f=(v-a.X)/(b.X-a.X);return new CityPoint(v,a.Y+f*(b.Y-a.Y));}
            CityPoint AtW(CityPoint a,CityPoint b,double v){double f=(v-a.Y)/(b.Y-a.Y);return new CityPoint(a.X+f*(b.X-a.X),v);}
            var pts=new List<CityPoint>(poly);
            pts=Clip(pts,q=>q.X>=tmin,(a,b)=>AtT(a,b,tmin));
            if(pts.Count>0){pts=Clip(pts,q=>q.Y>=w0,(a,b)=>AtW(a,b,w0));}
            if(pts.Count>0){pts=Clip(pts,q=>q.Y<=w1,(a,b)=>AtW(a,b,w1));}
            if(pts.Count==0){return double.NaN;}
            double min=pts[0].X;
            foreach(CityPoint q in pts){if(q.X<min){min=q.X;}}
            return min;
        }

        /// <summary>
        /// ENV-3 の日照の包絡: 公園・広場ごとに太陽の側から奥行き (1 − parkSunFraction) の線を引き、線より奥の部分へどの建物の影も入らない高さまで抑える。
        /// 上限は公園の位置だけで決まり、他の建物の高さに依存しない（局所性）。
        /// </summary>
        private void SunEnvelope(){
            double tanE=Math.Tan(this.env.SunElevation);
            M.BearingVector(this.env.SunAzimuth,out double sx,out double sy);
            double dx=-sx,dy=-sy;
            double nx=-dy,ny=dx;
            double keep=this.env.Plan.Child("sun").Number("parkSunFraction");
            double hmax=this.HeightMax;
            var polys=new List<(CityPoint[] pts,double line)>();
            var boxes=new List<(double line,double t1,double w0,double w1)>();
            foreach(CityBlock b in this.Blocks){
                if(b.Kind!="park"&&b.Kind!="plaza"){continue;}
                var pts=new CityPoint[4];
                double t0=double.PositiveInfinity,t1=double.NegativeInfinity,w0=double.PositiveInfinity,w1=double.NegativeInfinity;
                for(int k=0;k<4;k++){
                    CityPoint c=b.Corners[k];
                    pts[k]=new CityPoint(c.X*dx+c.Y*dy,c.X*nx+c.Y*ny);
                    t0=Math.Min(t0,pts[k].X);t1=Math.Max(t1,pts[k].X);w0=Math.Min(w0,pts[k].Y);w1=Math.Max(w1,pts[k].Y);
                }
                double line=t0+(1-keep)*(t1-t0);
                polys.Add((pts,line));
                boxes.Add((line,t1,w0,w1));
            }
            if(polys.Count==0){return;}
            var parts=new List<CityBox>(8);
            foreach(CityBuilding bd in this.Buildings){
                double limitH=double.PositiveInfinity;
                // 影が届きうる距離は、その建物がなりうる最大の高さから（それより遠い公園の上限は効かない）
                double reach=Math.Min(hmax,G.MaxHeight(bd))*1.25/tanE+50.0;
                parts.Clear();
                G.Parts(bd,parts);
                foreach(CityBox bx in parts){
                    double t=bx.Theta*M.DegToRad;
                    double ux=Math.Sin(t),uy=Math.Cos(t),vx=-Math.Cos(t),vy=Math.Sin(t);
                    double ct=bx.X*dx+bx.Y*dy,cw=bx.X*nx+bx.Y*ny;
                    double et=(bx.W*Math.Abs(ux*dx+uy*dy)+bx.D*Math.Abs(vx*dx+vy*dy))/2;
                    double ew=(bx.W*Math.Abs(ux*nx+uy*ny)+bx.D*Math.Abs(vx*nx+vy*ny))/2;
                    double east=ct+et,w0=cw-ew,w1=cw+ew;
                    for(int k=0;k<boxes.Count;k++){
                        var bb=boxes[k];
                        if(!(bb.t1>east&&bb.line<east+reach&&bb.w1>w0&&bb.w0<w1)){continue;}
                        double hit=FirstHit(polys[k].pts,Math.Max(polys[k].line,east),w0,w1);
                        if(double.IsNaN(hit)){continue;}
                        double top=(hit-east)*tanE;
                        double ratio=bx.Z1/Math.Max(bd.H,1e-6);
                        limitH=Math.Min(limitH,top/Math.Max(ratio,1e-6));
                    }
                }
                bd.Limit=Math.Min(bd.Limit,limitH);
                if(bd.H>bd.Limit){
                    bd.H=Math.Max(10.0,bd.Limit);
                    if(bd.HasPodium){bd.PodiumH=Math.Min(bd.PodiumH,bd.H);}
                }
            }
        }

        /// <summary>制約で失った床の面積を、同じ近隣の上限に余裕のある建物へ移す（1 棟あたり 2 倍まで）。</summary>
        private void Compensate(){
            double hmax=this.HeightMax;
            double fh=this.dens.Number("floorHeight");
            var groups=new List<List<CityBuilding>>();
            var index=new Dictionary<long,int>();
            foreach(CityBuilding bd in this.Buildings){
                if(!index.TryGetValue(bd.Hood,out int at)){at=groups.Count;index[bd.Hood]=at;groups.Add(new List<CityBuilding>());}
                groups[at].Add(bd);
            }
            foreach(var bds in groups){
                double deficit=0;
                foreach(CityBuilding b in bds){deficit+=Math.Max(0.0,b.FloorTarget-G.FloorArea(b,fh));}
                var free=new List<CityBuilding>();
                foreach(CityBuilding b in bds){if(b.H<Math.Min(Math.Min(hmax,G.MaxHeight(b)),b.Limit)-1.0){free.Add(b);}}
                if(deficit<=0||free.Count==0){continue;}
                double baseArea=0;
                foreach(CityBuilding b in free){baseArea+=G.FloorArea(b,fh);}
                double scale=Math.Min(2.0,1.0+deficit/Math.Max(baseArea,1.0));
                foreach(CityBuilding b in free){
                    b.H=Math.Min(Math.Min(Math.Min(hmax,G.MaxHeight(b)),b.Limit),b.H*scale);
                    if(b.HasPodium){b.PodiumH=Math.Min(b.H,Math.Max(20.0,b.H*0.08));}
                }
            }
        }
    }
}
