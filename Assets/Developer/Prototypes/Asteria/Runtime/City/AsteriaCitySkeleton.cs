using System;
using System.Collections.Generic;
using System.Globalization;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    public sealed class CityLine{
        public int Id;public string Kind,Name;public List<CityPoint> Pts;
    }

    public sealed class CityNode{
        public int Id;public double X,Y;public string Kind;public readonly SortedSet<int> Lines=new SortedSet<int>();
    }

    public sealed class CityEdge{
        public int Id,A,B,Line;public List<CityPoint> Pts;public double Length;public string Kind;
    }

    public sealed class CityStation{
        /// <summary>番号（幹線の駅は通し番号、支線の駅は格子点から決まる 10,000,000 以上の数）。</summary>
        public long Id;
        public double X,Y;
        /// <summary>節点の駅なら節点の番号、辺の上の駅なら辺の番号（無ければ −1）。</summary>
        public int Node=-1,Edge=-1;
        public bool Interchange,Express,Secondary;
        public double Arc;
        public int LatticeI,LatticeJ;
        public double Bearing;
    }

    public sealed class CityCenter{
        public string Name,Kind;public double X,Y;public int Node=-1;
    }

    /// <summary>
    /// 都市の L2 骨格（基準実装 skeleton.py）: 幹線（放射・環状・大通りの軸）、節点と辺、2 辺連結の修復（NET-1）、中心、駅（急行の停車を含む）、
    /// 支線（地下）の格子。中央都市区の全体で作ります（線と駅だけなので軽い）。支線の駅は窓ごとに SecondaryLattice で足します。
    /// </summary>
    public sealed class AsteriaCitySkeleton{
        private const double Step=250.0;
        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaNode p;
        public readonly List<CityLine> Lines=new List<CityLine>();
        public readonly List<CityNode> Nodes=new List<CityNode>();
        public readonly List<CityEdge> Edges=new List<CityEdge>();
        public readonly List<CityStation> Stations=new List<CityStation>();
        public readonly List<CityCenter> Centers=new List<CityCenter>();
        public readonly List<string> Log=new List<string>();
        public List<double> RadialBearings{get;private set;}
        public double AvenueBearing{get;private set;}
        public int GateNode{get;private set;}
        public List<int> RemainingBridges{get;private set;}
        /// <summary>幹線の駅の数（それより後ろは支線の駅）。</summary>
        public int TrunkStationCount{get;private set;}
        /// <summary>窓に掛かる支線の切れ端（描画用）。</summary>
        public List<List<CityPoint>> Secondary{get;private set;}=new List<List<CityPoint>>();
        private List<(CityPoint end,CityPoint q,int line)> joins;

        public AsteriaCitySkeleton(AsteriaCityEnvironment env){
            this.env=env??throw new ArgumentNullException(nameof(env));
            this.p=env.Plan.Child("skeleton");
            this.BuildLines();
            this.BuildGraph();
            this.RepairDeadEnds();
            this.CheckAndRepairBridges();
            this.PlaceCenters();
            this.PlaceStations();
            this.TrunkStationCount=this.Stations.Count;
        }

        // ------------------------------------------------------------ 線
        private void BuildLines(){
            var rings=new List<double>(this.p.Numbers("ringRadii"));
            rings.Sort();
            double rIn=rings[0],rOut=rings[rings.Count-1];
            CityPoint ax0=this.env.Avenue[0],ax1=this.env.Avenue[1];
            double avenueBearing=M.BearingOf(ax1.X-ax0.X,ax1.Y-ax0.Y);
            double layeredBearing=M.BearingOf(this.env.Layered.X-this.env.Spire.X,this.env.Layered.Y-this.env.Spire.Y);
            var baseBearings=new List<double>(this.p.Numbers("radialBearingsDeg"));
            double snap=this.p.Number("snapToAxesDeg");
            var replace=new Dictionary<double,(double axis,string name)>();
            var extra=new List<double>();
            foreach((double axisBearing,string name) in new[]{(avenueBearing,"avenue"),(layeredBearing,"layered")}){
                double nearest=baseBearings[0];
                foreach(double b in baseBearings){if(M.AngleDiff(b,axisBearing)<M.AngleDiff(nearest,axisBearing)){nearest=b;}}
                if(M.AngleDiff(nearest,axisBearing)<snap&&!replace.ContainsKey(nearest)){
                    replace[nearest]=(axisBearing,name);
                }else if(name=="layered"){
                    extra.Add(axisBearing);
                }
            }
            var bearings=new List<double>();
            foreach(double b0 in baseBearings){
                double b=b0;
                if(replace.TryGetValue(b,out var r)){
                    if(r.name=="avenue"){continue;}
                    b=r.axis;
                }
                bearings.Add(b);
            }
            bearings.AddRange(extra);
            bearings.Sort();
            this.RadialBearings=bearings;
            this.AvenueBearing=avenueBearing;
            var raw=new List<(string kind,string name,List<CityPoint> pts,bool closed)>();
            foreach(double b in bearings){
                M.BearingVector(b,out double vx,out double vy);
                int n=(int)((rOut-rIn)/Step);
                var pts=new List<CityPoint>(n+1);
                for(int k=0;k<=n;k++){
                    pts.Add(new CityPoint(this.env.Spire.X+vx*(rIn+k*(rOut-rIn)/n),this.env.Spire.Y+vy*(rIn+k*(rOut-rIn)/n)));
                }
                raw.Add(("radial","radial"+Math.Round(b,MidpointRounding.ToEven).ToString("0",CultureInfo.InvariantCulture),pts,false));
            }
            foreach(double r in rings){
                int n=(int)Math.Ceiling(2*Math.PI*r/Step);
                var pts=new List<CityPoint>(n);
                for(int k=0;k<n;k++){
                    pts.Add(new CityPoint(this.env.Spire.X+r*Math.Sin(2*Math.PI*k/n),this.env.Spire.Y+r*Math.Cos(2*Math.PI*k/n)));
                }
                raw.Add(("ring","ring"+Math.Round(r/1000,MidpointRounding.ToEven).ToString("0",CultureInfo.InvariantCulture),pts,true));
            }
            raw.Add(("axis","avenue",M.Resample(new[]{ax0,ax1},Step),false));
            foreach(var line in raw){
                var pieces=this.Clip(line.pts,line.closed);
                for(int k=0;k<pieces.Count;k++){
                    if(M.PolylineLength(pieces[k])<500){continue;}
                    this.Lines.Add(new CityLine{Id=this.Lines.Count,Kind=line.kind,Name=line.name+"#"+k.ToString(CultureInfo.InvariantCulture),Pts=pieces[k]});
                }
            }
        }

        private List<List<CityPoint>> Clip(List<CityPoint> pts,bool closed){
            int n=pts.Count;
            var ok=new bool[n];
            bool all=true;
            for(int i=0;i<n;i++){ok[i]=!this.env.TransitBlocked(pts[i].X,pts[i].Y);all&=ok[i];}
            if(all){
                var whole=new List<CityPoint>(pts);
                if(closed){whole.Add(pts[0]);}
                return new List<List<CityPoint>>{whole};
            }
            var pieces=new List<List<CityPoint>>();
            var cur=new List<CityPoint>();
            int start=0;
            if(closed){
                for(int i=0;i<n;i++){if(!ok[i]){start=i;break;}}
            }
            int total=n+(closed?1:0);
            for(int k=0;k<total;k++){
                int i=closed?(start+k)%n:k;
                if(ok[i]){
                    cur.Add(pts[i]);
                }else if(cur.Count>0){
                    pieces.Add(cur);
                    cur=new List<CityPoint>();
                }
            }
            if(cur.Count>0){pieces.Add(cur);}
            pieces.RemoveAll(q=>q.Count<2);
            return pieces;
        }

        // ------------------------------------------------------------ 網
        private void BuildGraph(){
            var cuts=new Dictionary<int,List<(double s,CityPoint p,int other)>>();
            foreach(CityLine line in this.Lines){cuts[line.Id]=new List<(double,CityPoint,int)>();}
            for(int i=0;i<this.Lines.Count;i++){
                CityLine li=this.Lines[i];
                for(int j=i+1;j<this.Lines.Count;j++){
                    CityLine lj=this.Lines[j];
                    if(li.Kind=="ring"&&lj.Kind=="ring"){continue;}
                    foreach(var (pt,si,sj) in Intersections(li.Pts,lj.Pts)){
                        cuts[li.Id].Add((si,pt,lj.Id));
                        cuts[lj.Id].Add((sj,pt,li.Id));
                    }
                }
            }
            const double Join=1000.0;
            this.joins=new List<(CityPoint,CityPoint,int)>();
            foreach(CityLine li in this.Lines){
                foreach(CityPoint end in new[]{li.Pts[0],li.Pts[li.Pts.Count-1]}){
                    bool near=false;
                    foreach(var q in cuts[li.Id]){if(M.Hyp(end.X-q.p.X,end.Y-q.p.Y)<60){near=true;break;}}
                    if(near){continue;}
                    bool found=false;
                    double bestD=0,bestS=0;int bestLine=-1;CityPoint bestQ=default;
                    foreach(CityLine lj in this.Lines){
                        if(lj.Id==li.Id){continue;}
                        var pts=lj.Pts;
                        double arc=0.0;
                        for(int k=0;k+1<pts.Count;k++){
                            CityPoint a=pts[k],b=pts[k+1];
                            double d=M.SegDistance(end.X,end.Y,a.X,a.Y,b.X,b.Y,out double t);
                            double seg=M.Hyp(b.X-a.X,b.Y-a.Y);
                            if(d<Join&&(!found||d<bestD)){
                                found=true;bestD=d;bestLine=lj.Id;bestS=arc+t*seg;bestQ=new CityPoint(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y));
                            }
                            arc+=seg;
                        }
                    }
                    if(found){
                        cuts[bestLine].Add((bestS,bestQ,li.Id));
                        if(bestD>1){this.joins.Add((end,bestQ,li.Id));}
                    }
                }
            }
            var pointNode=new Dictionary<(long,long),int>();
            int NodeAt(CityPoint pt,string kind){
                var key=(M.PyRound(pt.X/50),M.PyRound(pt.Y/50));
                if(!pointNode.TryGetValue(key,out int id)){
                    id=this.Nodes.Count;
                    pointNode[key]=id;
                    this.Nodes.Add(new CityNode{Id=id,X=pt.X,Y=pt.Y,Kind=kind});
                }
                return id;
            }
            foreach(CityLine line in this.Lines){
                var pts=line.Pts;
                var arcs=new double[pts.Count];
                for(int k=1;k<pts.Count;k++){arcs[k]=arcs[k-1]+M.Hyp(pts[k].X-pts[k-1].X,pts[k].Y-pts[k-1].Y);}
                var marks=new List<(double s,CityPoint p,string kind,int order)>{(0.0,pts[0],"end",0),(arcs[pts.Count-1],pts[pts.Count-1],"end",1)};
                int order=2;
                foreach(var c in cuts[line.Id]){marks.Add((c.s,c.p,"cross",order++));}
                // Python の list.sort（安定）と同じ順: 弧長、同じなら元の順
                marks.Sort((x,y)=>x.s!=y.s?x.s.CompareTo(y.s):x.order.CompareTo(y.order));
                var ids=new List<(double s,int nid)>();
                foreach(var mk in marks){
                    int nid=NodeAt(mk.p,mk.kind);
                    if(mk.kind=="cross"){this.Nodes[nid].Kind="cross";}
                    this.Nodes[nid].Lines.Add(line.Id);
                    if(ids.Count==0||ids[ids.Count-1].nid!=nid){ids.Add((mk.s,nid));}
                }
                for(int k=0;k+1<ids.Count;k++){
                    var (s0,a)=ids[k];
                    var (s1,b)=ids[k+1];
                    if(a==b){continue;}
                    var poly=new List<CityPoint>{new CityPoint(this.Nodes[a].X,this.Nodes[a].Y)};
                    for(int q=0;q<pts.Count;q++){if(s0<arcs[q]&&arcs[q]<s1){poly.Add(pts[q]);}}
                    poly.Add(new CityPoint(this.Nodes[b].X,this.Nodes[b].Y));
                    this.AddEdge(a,b,line.Id,poly,line.Kind);
                }
            }
            foreach(var (end,q,lid) in this.joins){
                int a=NodeAt(end,"end"),b=NodeAt(q,"cross");
                this.Nodes[b].Kind="cross";
                if(a!=b){this.AddEdge(a,b,lid,new List<CityPoint>{end,q},this.Lines[lid].Kind);}
            }
        }

        private static List<(CityPoint p,double sa,double sb)> Intersections(List<CityPoint> pa,List<CityPoint> pb){
            var output=new List<(CityPoint,double,double)>();
            var arcsA=new double[pa.Count];
            for(int k=1;k<pa.Count;k++){arcsA[k]=arcsA[k-1]+M.Hyp(pa[k].X-pa[k-1].X,pa[k].Y-pa[k-1].Y);}
            var arcsB=new double[pb.Count];
            for(int k=1;k<pb.Count;k++){arcsB[k]=arcsB[k-1]+M.Hyp(pb[k].X-pb[k-1].X,pb[k].Y-pb[k-1].Y);}
            List<(int k0,int k1,double x0,double x1,double y0,double y1)> Chunks(List<CityPoint> p){
                const int step=8;
                var res=new List<(int,int,double,double,double,double)>();
                for(int k=0;k<p.Count-1;k+=step){
                    int last=Math.Min(p.Count,k+step+1);
                    double x0=double.PositiveInfinity,x1=double.NegativeInfinity,y0=double.PositiveInfinity,y1=double.NegativeInfinity;
                    for(int q=k;q<last;q++){
                        x0=Math.Min(x0,p[q].X);x1=Math.Max(x1,p[q].X);y0=Math.Min(y0,p[q].Y);y1=Math.Max(y1,p[q].Y);
                    }
                    res.Add((k,Math.Min(p.Count-1,k+step),x0,x1,y0,y1));
                }
                return res;
            }
            var ca=Chunks(pa);
            var cb=Chunks(pb);
            foreach(var A in ca){
                foreach(var B in cb){
                    if(A.x1<B.x0||B.x1<A.x0||A.y1<B.y0||B.y1<A.y0){continue;}
                    for(int i=A.k0;i<A.k1;i++){
                        for(int j=B.k0;j<B.k1;j++){
                            if(!M.SegIntersection(pa[i],pa[i+1],pb[j],pb[j+1],out CityPoint p)){continue;}
                            double sa=arcsA[i]+M.Hyp(p.X-pa[i].X,p.Y-pa[i].Y);
                            double sb=arcsB[j]+M.Hyp(p.X-pb[j].X,p.Y-pb[j].Y);
                            bool dup=false;
                            foreach(var q in output){if(M.Hyp(p.X-q.Item1.X,p.Y-q.Item1.Y)<50){dup=true;break;}}
                            if(!dup){output.Add((p,sa,sb));}
                        }
                    }
                }
            }
            return output;
        }

        private void AddEdge(int a,int b,int line,List<CityPoint> poly,string kind){
            this.Edges.Add(new CityEdge{Id=this.Edges.Count,A=a,B=b,Line=line,Pts=poly,Length=M.PolylineLength(poly),Kind=kind});
        }

        private int[] Degree(){
            var deg=new int[this.Nodes.Count];
            foreach(CityEdge e in this.Edges){deg[e.A]++;deg[e.B]++;}
            return deg;
        }

        private bool LinkOk(CityPoint a,CityPoint b){
            for(int k=1;k<40;k++){
                double t=k/40.0;
                if(this.env.TransitBlocked(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y))){return false;}
            }
            return true;
        }

        private static bool Overlaps(CityNode a,CityNode b){
            foreach(int l in a.Lines){if(b.Lines.Contains(l)){return true;}}
            return false;
        }

        private void RepairDeadEnds(){
            int[] deg=this.Degree();
            CityPoint gate=this.env.Avenue[1];
            int count=this.Nodes.Count;
            for(int ni=0;ni<count;ni++){
                CityNode n=this.Nodes[ni];
                if(deg[n.Id]!=1){continue;}
                var pt=new CityPoint(n.X,n.Y);
                if(M.Hyp(pt.X-gate.X,pt.Y-gate.Y)<60){continue;}
                bool found=false;double bestD=0;int bestId=-1;
                foreach(CityNode m in this.Nodes){
                    if(m.Id==n.Id||Overlaps(m,n)){continue;}
                    double d=M.Hyp(m.X-pt.X,m.Y-pt.Y);
                    if(d<25000&&(!found||d<bestD)&&this.LinkOk(pt,new CityPoint(m.X,m.Y))){found=true;bestD=d;bestId=m.Id;}
                }
                if(found){
                    CityNode m=this.Nodes[bestId];
                    this.AddEdge(n.Id,m.Id,-1,new List<CityPoint>{pt,new CityPoint(m.X,m.Y)},"link");
                }
            }
            int gid=0;
            for(int k=1;k<this.Nodes.Count;k++){
                if(M.Hyp(this.Nodes[k].X-gate.X,this.Nodes[k].Y-gate.Y)<M.Hyp(this.Nodes[gid].X-gate.X,this.Nodes[gid].Y-gate.Y)){gid=k;}
            }
            this.GateNode=gid;
            var cand=new List<(double d,int id)>();
            foreach(CityNode m in this.Nodes){
                if(m.Id!=gid&&!Overlaps(m,this.Nodes[gid])){cand.Add((M.Hyp(m.X-gate.X,m.Y-gate.Y),m.Id));}
            }
            cand.Sort((x,y)=>x.d!=y.d?x.d.CompareTo(y.d):x.id.CompareTo(y.id));
            var linked=new HashSet<int>();
            foreach(CityEdge e in this.Edges){
                if(e.A==gid){linked.Add(e.B);}
                if(e.B==gid){linked.Add(e.A);}
            }
            int added=0;
            foreach(var (d,mid) in cand){
                if(added>=2||d>25000){break;}
                var target=new CityPoint(this.Nodes[mid].X,this.Nodes[mid].Y);
                if(linked.Contains(mid)||!this.LinkOk(gate,target)){continue;}
                this.AddEdge(gid,mid,-1,new List<CityPoint>{gate,target},"link");
                added++;
            }
        }

        // ------------------------------------------------------------ NET-1
        /// <summary>橋（切ると網が分かれる辺）の一覧（Tarjan、反復）。</summary>
        public List<int> Bridges(){
            int n=this.Nodes.Count;
            var adj=new List<(int w,int eid)>[n];
            for(int i=0;i<n;i++){adj[i]=new List<(int,int)>();}
            foreach(CityEdge e in this.Edges){adj[e.A].Add((e.B,e.Id));adj[e.B].Add((e.A,e.Id));}
            var disc=new int[n];
            var low=new int[n];
            for(int i=0;i<n;i++){disc[i]=-1;}
            var output=new List<int>();
            int t=0;
            var stack=new List<(int v,int pe,int next)>();
            for(int root=0;root<n;root++){
                if(disc[root]>=0||adj[root].Count==0){continue;}
                stack.Add((root,-1,0));
                disc[root]=low[root]=t++;
                while(stack.Count>0){
                    var (v,pe,next)=stack[stack.Count-1];
                    bool advanced=false;
                    while(next<adj[v].Count){
                        var (w,eid)=adj[v][next];
                        next++;
                        if(eid==pe){continue;}
                        if(disc[w]<0){
                            stack[stack.Count-1]=(v,pe,next);
                            disc[w]=low[w]=t++;
                            stack.Add((w,eid,0));
                            advanced=true;
                            break;
                        }
                        low[v]=Math.Min(low[v],disc[w]);
                    }
                    if(!advanced){
                        stack.RemoveAt(stack.Count-1);
                        if(stack.Count>0){
                            int u=stack[stack.Count-1].v;
                            low[u]=Math.Min(low[u],low[v]);
                            if(low[v]>disc[u]){output.Add(pe);}
                        }
                    }
                }
            }
            return output;
        }

        private void CheckAndRepairBridges(){
            for(int attempt=0;attempt<10;attempt++){
                var br=this.Bridges();
                if(br.Count==0){break;}
                int[] deg=this.Degree();
                bool fixedAny=false;
                foreach(int eid in br){
                    CityEdge e=this.Edges[eid];
                    foreach(int end in new[]{e.A,e.B}){
                        if(deg[end]!=1){continue;}
                        CityNode n=this.Nodes[end];
                        var pt=new CityPoint(n.X,n.Y);
                        bool found=false;double bestD=0;int bestId=-1;
                        foreach(CityNode m in this.Nodes){
                            if(m.Id==e.A||m.Id==e.B){continue;}
                            double d=M.Hyp(m.X-pt.X,m.Y-pt.Y);
                            if(d<40000&&(!found||d<bestD)&&this.LinkOk(pt,new CityPoint(m.X,m.Y))){found=true;bestD=d;bestId=m.Id;}
                        }
                        if(found){
                            this.AddEdge(end,bestId,-1,new List<CityPoint>{pt,new CityPoint(this.Nodes[bestId].X,this.Nodes[bestId].Y)},"link");
                            fixedAny=true;
                        }
                    }
                }
                if(!fixedAny){break;}
            }
            this.RemainingBridges=this.Bridges();
        }

        // ------------------------------------------------------------ 中心と駅
        private void PlaceCenters(){
            this.Centers.Add(new CityCenter{Name="spire",Kind="main",X=this.env.Spire.X,Y=this.env.Spire.Y});
            CityNode g=this.Nodes[this.GateNode];
            this.Centers.Add(new CityCenter{Name="canyonGate",Kind="sub",X=g.X,Y=g.Y,Node=this.GateNode});
            CityNode lay=this.Nodes[0];
            foreach(CityNode m in this.Nodes){
                if(M.Hyp(m.X-this.env.Layered.X,m.Y-this.env.Layered.Y)<M.Hyp(lay.X-this.env.Layered.X,lay.Y-this.env.Layered.Y)){lay=m;}
            }
            this.Centers.Add(new CityCenter{Name="layeredGate",Kind="sub",X=lay.X,Y=lay.Y,Node=lay.Id});
            int[] deg=this.Degree();
            foreach(CityNode n in this.Nodes){
                if(deg[n.Id]>=4&&M.Hyp(n.X,n.Y)>this.env.PlazaRadius+1000){
                    this.Centers.Add(new CityCenter{Name="interchange"+n.Id.ToString(CultureInfo.InvariantCulture),Kind="local",X=n.X,Y=n.Y,Node=n.Id});
                }
            }
        }

        private void PlaceStations(){
            AsteriaNode sp=this.p.Child("stationSpacing");
            double inner=sp.Number("inner"),outer=sp.Number("outer"),innerRadius=sp.Number("innerRadius");
            int expressEvery=this.p.Integer("expressStopEvery");
            int[] deg=this.Degree();
            foreach(CityNode n in this.Nodes){
                if(deg[n.Id]>=1){
                    this.Stations.Add(new CityStation{Id=this.Stations.Count,X=n.X,Y=n.Y,Node=n.Id,Interchange=deg[n.Id]>=3,Express=true,Arc=0.0});
                }
            }
            foreach(CityEdge e in this.Edges){
                var pts=e.Pts;
                CityPoint mid=pts[pts.Count/2];
                double spacing=M.Hyp(mid.X,mid.Y)<innerRadius?inner:outer;
                long count=M.PyRound(e.Length/spacing)-1;
                if(count<=0){continue;}
                var arcs=new double[pts.Count];
                for(int k=1;k<pts.Count;k++){arcs[k]=arcs[k-1]+M.Hyp(pts[k].X-pts[k-1].X,pts[k].Y-pts[k-1].Y);}
                for(int k=1;k<=count;k++){
                    double s=e.Length*k/(count+1);
                    int i=0;
                    while(i<arcs.Length-1&&!(arcs[i+1]>=s)){i++;}
                    i=Math.Max(0,Math.Min(pts.Count-2,i));
                    double t=(s-arcs[i])/Math.Max(arcs[i+1]-arcs[i],1e-9);
                    var pt=new CityPoint(pts[i].X+t*(pts[i+1].X-pts[i].X),pts[i].Y+t*(pts[i+1].Y-pts[i].Y));
                    this.Stations.Add(new CityStation{Id=this.Stations.Count,X=pt.X,Y=pt.Y,Node=-1,Interchange=false,Edge=e.Id,Express=k%expressEvery==0,Arc=s});
                }
            }
        }

        // ------------------------------------------------------------ 支線（地下。中央都市区の全体の格子）
        /// <summary>支線の間隔（m）。升の中心から駅まで歩いて閾値以内: √2 × walkStation / 1.1 を 100 m 単位で切り下げ。</summary>
        public double SecondarySpacing()=>Math.Floor(Math.Sqrt(2.0)*this.env.Plan.Child("access").Number("walkStation")/1.1/100.0)*100.0;

        /// <summary>
        /// 支線（地下）の格子の駅を、窓（x0, y0, x1, y1）に掛かる分だけ足す。原点は名所の塔、向きは大通りの軸とその直角。
        /// 線は中央都市区の全体で通せない所で切り、800 m 未満の切れ端は捨てる（窓に依らない）。駅は格子点で、幹線の駅から 400 m 以内には置かない。
        /// 呼ぶたびに前の窓の支線の駅は消える。
        /// </summary>
        public void SecondaryLattice(double x0,double y0,double x1,double y1){
            if(this.Stations.Count>this.TrunkStationCount){this.Stations.RemoveRange(this.TrunkStationCount,this.Stations.Count-this.TrunkStationCount);}
            double s=this.SecondarySpacing();
            double ox=this.env.Hero.X,oy=this.env.Hero.Y;
            M.BearingVector(this.AvenueBearing,out double ux,out double uy);
            double nx=-uy,ny=ux;
            var trunkPts=new List<CityPoint>();
            foreach(CityEdge e in this.Edges){trunkPts.AddRange(M.Resample(e.Pts,100.0));}
            var corners=new[]{new CityPoint(x0,y0),new CityPoint(x1,y0),new CityPoint(x1,y1),new CityPoint(x0,y1)};
            void Span(double ax,double ay,out int lo,out int hi){
                double mn=double.PositiveInfinity,mx=double.NegativeInfinity;
                foreach(CityPoint c in corners){
                    double v=((c.X-ox)*ax+(c.Y-oy)*ay)/s;
                    mn=Math.Min(mn,v);mx=Math.Max(mx,v);
                }
                lo=(int)Math.Floor(mn)-1;
                hi=(int)Math.Ceiling(mx)+1;
            }
            var lines=new Dictionary<(int fam,int k),(List<(double t0,double t1)> ps,double bx,double by,double dx,double dy)>();
            (List<(double,double)>,double,double,double,double) Pieces(int fam,int k){
                double bx,by,dx,dy;
                if(fam==0){bx=ox+nx*k*s;by=oy+ny*k*s;dx=ux;dy=uy;}else{bx=ox+ux*k*s;by=oy+uy*k*s;dx=nx;dy=ny;}
                double px=bx-this.env.Spire.X,py=by-this.env.Spire.Y;
                double b=px*dx+py*dy;
                double c=px*px+py*py-this.env.RegionRadius*this.env.RegionRadius;
                double disc=b*b-c;
                var output=new List<(double,double)>();
                if(disc<=0){return (output,bx,by,dx,dy);}
                double t0=-b-Math.Sqrt(disc),t1=-b+Math.Sqrt(disc);
                bool open=false;double c0=0,c1=0;
                int n=(int)((t1-t0)/100.0);
                for(int q=0;q<=n;q++){
                    double t=t0+q*100.0;
                    bool ok=!this.env.TransitBlocked(bx+dx*t,by+dy*t);
                    if(ok&&!open){open=true;c0=c1=t;}
                    else if(ok){c1=t;}
                    else if(open){output.Add((c0,c1));open=false;}
                }
                if(open){output.Add((c0,c1));}
                output.RemoveAll(piece=>piece.Item2-piece.Item1<800.0);
                return (output,bx,by,dx,dy);
            }
            Span(nx,ny,out int a0,out int a1);
            Span(ux,uy,out int b0,out int b1);
            var drawn=new List<List<CityPoint>>();
            foreach((int fam,int k0,int k1) in new[]{(0,a0,a1),(1,b0,b1)}){
                for(int k=k0;k<=k1;k++){
                    var piece=Pieces(fam,k);
                    lines[(fam,k)]=piece;
                    var (ps,bx,by,dx,dy)=piece;
                    foreach(var (t0,t1) in ps){
                        var pts=new List<CityPoint>();
                        int count=(int)((t1-t0)/100.0)+1;
                        for(int q=0;q<count;q++){
                            double t=t0+q*100.0;
                            var pt=new CityPoint(bx+dx*t,by+dy*t);
                            if(x0-s<=pt.X&&pt.X<=x1+s&&y0-s<=pt.Y&&pt.Y<=y1+s){pts.Add(pt);}
                        }
                        if(pts.Count>=2){drawn.Add(pts);}
                    }
                }
            }
            bool OnPiece(int fam,int k,double t){
                foreach(var (t0,t1) in lines[(fam,k)].ps){if(t0-1.0<=t&&t<=t1+1.0){return true;}}
                return false;
            }
            for(int i=b0;i<=b1;i++){
                for(int j=a0;j<=a1;j++){
                    double px=ox+ux*i*s+nx*j*s,py=oy+uy*i*s+ny*j*s;
                    if(!(x0-s<=px&&px<=x1+s&&y0-s<=py&&py<=y1+s)){continue;}
                    if(!(OnPiece(0,j,i*s)||OnPiece(1,i,j*s))){continue;}
                    bool merged=false;
                    for(int q=0;q<this.TrunkStationCount;q++){
                        if(M.Hyp(this.Stations[q].X-px,this.Stations[q].Y-py)<400.0){merged=true;break;}
                    }
                    if(merged){continue;}
                    bool interchange=false;
                    foreach(CityPoint tp in trunkPts){if(M.Hyp(tp.X-px,tp.Y-py)<150.0){interchange=true;break;}}
                    this.Stations.Add(new CityStation{
                        Id=10_000_000L+(i+5000L)*10_000L+(j+5000L),X=px,Y=py,Interchange=interchange,Secondary=true,
                        LatticeI=i,LatticeJ=j,Bearing=M.PyMod(this.AvenueBearing,180.0),
                    });
                }
            }
            this.Secondary=drawn;
        }

        /// <summary>駅の線の向き（方位、度。0〜180）。乗り換えの駅は、最も長い辺の向き。</summary>
        public double StationDirection(CityStation st){
            if(st.Secondary){return st.Bearing;}
            CityEdge e;
            if(st.Edge>=0){
                e=this.Edges[st.Edge];
            }else{
                e=null;
                foreach(CityEdge c in this.Edges){
                    if(c.A==st.Node||c.B==st.Node){
                        if(e==null||c.Length>e.Length){e=c;}
                    }
                }
            }
            var pts=e.Pts;
            int best=0;
            double bestD=double.PositiveInfinity;
            for(int i=0;i+1<pts.Count;i++){
                double d=M.SegDistance(st.X,st.Y,pts[i].X,pts[i].Y,pts[i+1].X,pts[i+1].Y);
                if(d<bestD){bestD=d;best=i;}
            }
            CityPoint a=pts[best],b=pts[best+1];
            return M.PyMod(M.BearingOf(b.X-a.X,b.Y-a.Y),180.0);
        }
    }
}
