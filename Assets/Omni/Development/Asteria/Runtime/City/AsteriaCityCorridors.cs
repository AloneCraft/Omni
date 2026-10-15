using System;
using System.Collections.Generic;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    public sealed class CityCorridor{
        public int Id;
        /// <summary>wedge（楔）・branch（枝）・twig（小径）・rim（峡谷の縁の公園）。</summary>
        public string Kind;
        public List<CityPoint> Pts;
        public double Width,WidthEnd,Canal,Bearing;
        public int Parent=-1;
    }

    /// <summary>
    /// 都市の L2 の緑と水の回廊（基準実装 corridors.py）。楔は幹線の方位の二等分線、枝と小径は尺度ごとの規則の L システム、
    /// 縁の公園は峡谷の縁の壁の外。乱数は枝の番号から決まる整数ハッシュ。
    /// </summary>
    public sealed class AsteriaCityCorridors{
        private readonly AsteriaCityEnvironment env;
        private readonly AsteriaCitySkeleton sk;
        private readonly AsteriaNode p;
        private readonly Dictionary<(int,int),List<CityPoint>> trunkGrid=new Dictionary<(int,int),List<CityPoint>>();
        private const double TrunkCell=500.0;
        public readonly List<CityCorridor> Items=new List<CityCorridor>();

        public AsteriaCityCorridors(AsteriaCityEnvironment env,AsteriaCitySkeleton skeleton){
            this.env=env??throw new ArgumentNullException(nameof(env));
            this.sk=skeleton??throw new ArgumentNullException(nameof(skeleton));
            this.p=env.Plan.Child("corridors");
            foreach(CityEdge e in skeleton.Edges){
                foreach(CityPoint q in M.Resample(e.Pts,100.0)){
                    var key=(M.FloorDivInt(q.X,TrunkCell),M.FloorDivInt(q.Y,TrunkCell));
                    if(!this.trunkGrid.TryGetValue(key,out var list)){list=new List<CityPoint>();this.trunkGrid[key]=list;}
                    list.Add(q);
                }
            }
            this.Wedges();
            this.RimPark();
        }

        private double TrunkDistance(double x,double y,double limit){
            int r=(int)Math.Ceiling(limit/TrunkCell);
            int ci=M.FloorDivInt(x,TrunkCell),cj=M.FloorDivInt(y,TrunkCell);
            double best=limit;
            for(int i=ci-r;i<=ci+r;i++){
                for(int j=cj-r;j<=cj+r;j++){
                    if(!this.trunkGrid.TryGetValue((i,j),out var list)){continue;}
                    foreach(CityPoint q in list){
                        double d=M.Hyp(q.X-x,q.Y-y);
                        if(d<best){best=d;}
                    }
                }
            }
            return best;
        }

        private bool Stop(double x,double y,bool allowTrunk){
            string why=this.env.Blocked(x,y);
            // 楔の背骨（allowTrunk）は、幹線と大通りを公園の帯で渡る
            bool passable=why=="ENV-1:heroTower"||(allowTrunk&&why=="ENV-1:avenue");
            if(why!=null&&!passable){return true;}
            if(!allowTrunk&&this.TrunkDistance(x,y,300.0)<150.0){return true;}
            return false;
        }

        private List<CityPoint> Grow(double x,double y,double bearing,double length,double step=100.0,bool allowTrunk=false){
            var pts=new List<CityPoint>{new CityPoint(x,y)};
            M.BearingVector(bearing,out double vx,out double vy);
            int n=(int)(length/step);
            for(int k=1;k<=n;k++){
                var q=new CityPoint(x+vx*k*step,y+vy*k*step);
                if(this.Stop(q.X,q.Y,allowTrunk)){break;}
                pts.Add(q);
            }
            return pts;
        }

        private void Wedges(){
            var bearings=new List<double>(this.sk.RadialBearings){this.sk.AvenueBearing};
            bearings.Sort();
            double start=this.p.Number("wedgeStart"),end=this.env.RegionRadius;
            double[] widths=this.p.Numbers("wedgeWidth");
            for(int k=0;k<bearings.Count;k++){
                double b=bearings[k],nb=bearings[(k+1)%bearings.Count];
                double span=M.PyMod(nb-b,360.0);
                double mid=M.PyMod(b+span/2,360.0);
                M.BearingVector(mid,out double vx,out double vy);
                var spine=new List<CityPoint>{new CityPoint(this.env.Spire.X+vx*start,this.env.Spire.Y+vy*start)};
                double r=start;
                while(r<end){
                    r+=100.0;
                    var q=new CityPoint(this.env.Spire.X+vx*r,this.env.Spire.Y+vy*r);
                    if(this.Stop(q.X,q.Y,true)){break;}
                    spine.Add(q);
                }
                if(spine.Count<10){continue;}
                int wid=this.Items.Count;
                double length=M.PolylineLength(spine);
                this.Items.Add(new CityCorridor{Id=wid,Kind="wedge",Pts=spine,Width=widths[0],WidthEnd=widths[1],Canal=this.p.Number("canalWidth"),Bearing=mid});
                this.Branches(wid,spine,mid);
            }
        }

        private void Branches(int wid,List<CityPoint> spine,double bearing){
            double spacing=this.p.Number("branchSpacing");
            double[] angles=this.p.Numbers("branchAngleDeg"),lengths=this.p.Numbers("branchLength"),twigs=this.p.Numbers("twigLength");
            double a0=angles[0],a1=angles[1],l0=lengths[0],l1=lengths[1],t0=twigs[0],t1=twigs[1];
            var resampled=M.Resample(spine,spacing);
            for(int k=1;k<resampled.Count-1;k++){
                double x=resampled[k].X,y=resampled[k].Y;
                int side=k%2==0?1:-1;
                double u=M.Unit(wid,k,0xB4A,1);
                double angle=bearing+side*(a0+(a1-a0)*u);
                double blen=l0+(l1-l0)*M.Unit(wid,k,0xB4A,2);
                M.BearingVector(angle,out double vx,out double vy);
                double sx=x+vx*900,sy=y+vy*900;
                if(this.Stop(sx,sy,false)){continue;}
                var pts=this.Grow(sx,sy,angle,blen);
                if(pts.Count<5){continue;}
                int bid=this.Items.Count;
                var branch=new List<CityPoint>{new CityPoint(x,y)};
                branch.AddRange(pts);
                this.Items.Add(new CityCorridor{Id=bid,Kind="branch",Pts=branch,Width=this.p.Number("branchWidth"),WidthEnd=this.p.Number("branchWidth"),Parent=wid});
                CityPoint[] bases={pts[pts.Count/2],pts[pts.Count-1]};
                for(int m=0;m<bases.Length;m++){
                    foreach(int s2 in new[]{-1,1}){
                        if(M.Unit(bid,m,s2+2,0x7E1)<0.35){continue;}
                        double tang=angle+s2*30.0;
                        double tlen=t0+(t1-t0)*M.Unit(bid,m,s2+2,0x7E2);
                        var tp=this.Grow(bases[m].X,bases[m].Y,tang,tlen);
                        if(tp.Count>=4){
                            this.Items.Add(new CityCorridor{Id=this.Items.Count,Kind="twig",Pts=tp,Width=this.p.Number("twigWidth"),WidthEnd=this.p.Number("twigWidth"),Parent=bid});
                        }
                    }
                }
            }
        }

        private void RimPark(){
            double width=this.p.Number("rimParkWidth");
            double d=this.env.CanyonNoBuild+width/2;
            CityPoint a=this.env.Canyon[0],b=this.env.Canyon[1];
            double dx=b.X-a.X,dy=b.Y-a.Y;
            double ll=M.Hyp(dx,dy);
            double ux=dx/ll,uy=dy/ll;
            double nx=-uy,ny=ux;
            var semi=new List<CityPoint>();
            for(int k=0;k<=180;k+=3){
                double phi=(90-k)*M.DegToRad;
                semi.Add(new CityPoint(a.X+d*(-ux*Math.Cos(phi)+nx*Math.Sin(phi)),a.Y+d*(-uy*Math.Cos(phi)+ny*Math.Sin(phi))));
            }
            var left=new List<CityPoint>();
            var right=new List<CityPoint>();
            for(int s=0;s<(int)ll;s+=500){
                left.Add(new CityPoint(a.X+nx*d+ux*s,a.Y+ny*d+uy*s));
                right.Add(new CityPoint(a.X-nx*d+ux*s,a.Y-ny*d+uy*s));
            }
            left.Reverse();
            var ring=new List<CityPoint>(left);
            ring.AddRange(semi);
            ring.AddRange(right);
            var clipped=new List<List<CityPoint>>();
            var cur=new List<CityPoint>();
            foreach(CityPoint q in ring){
                string why=this.env.Blocked(q.X,q.Y);
                if(this.env.SpireDistance(q.X,q.Y)<=this.env.RegionRadius&&(why==null||why=="ENV-1:heroTower")){
                    cur.Add(q);
                }else if(cur.Count>0){
                    clipped.Add(cur);
                    cur=new List<CityPoint>();
                }
            }
            if(cur.Count>0){clipped.Add(cur);}
            foreach(var piece in clipped){
                if(piece.Count>=3){
                    this.Items.Add(new CityCorridor{Id=this.Items.Count,Kind="rim",Pts=piece,Width=width,WidthEnd=width,Canal=this.p.Number("canalWidth")});
                }
            }
        }

        /// <summary>回廊の幅（楔は始めから終わりへ細る）。</summary>
        public static double WidthAt(CityCorridor item,double fraction)=>item.Kind=="wedge"?item.Width+(item.WidthEnd-item.Width)*fraction:item.Width;
    }
}
