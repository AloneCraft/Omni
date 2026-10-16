using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>軌道リングの 1 つの区間（トラスの 1° 分、または軌道都市）。位置と向きは天体座標（惑星の中心が原点）。</summary>
    public readonly struct AsteriaRingPiece{
        public readonly string Name;
        /// <summary>区間の中心の位置（m）。</summary>
        public readonly double X,Y,Z;
        /// <summary>局所座標の軸（天体座標の単位ベクトル）: X = 接線、Y = リングの面の法線、Z = 惑星から外向き。</summary>
        public readonly double TangentX,TangentY,TangentZ,NormalX,NormalY,NormalZ,RadialX,RadialY,RadialZ;
        /// <summary>区間の中心の角度（度、リングの角度の基準から）。</summary>
        public readonly double AngleDeg;
        public readonly bool City;

        public AsteriaRingPiece(string name,double angleDeg,bool city,double x,double y,double z,
            double tx,double ty,double tz,double nx,double ny,double nz,double rx,double ry,double rz){
            this.Name=name;this.AngleDeg=angleDeg;this.City=city;this.X=x;this.Y=y;this.Z=z;
            this.TangentX=tx;this.TangentY=ty;this.TangentZ=tz;this.NormalX=nx;this.NormalY=ny;this.NormalZ=nz;this.RadialX=rx;this.RadialY=ry;this.RadialZ=rz;
        }
    }

    /// <summary>
    /// 軌道リング 1 本の寸法と向き（寸法表 rings.items）。設計図（仕様/Asteria/blender/build_sheets.py）と同じ約束です:
    /// 面の法線は配置の座標で (sin i sin Ω, −sin i cos Ω, cos i)、角度 0 は経度 0° の方向を面へ投影した向き e1、角度は e2 = n × e1 の向きへ増える。
    /// 欠けた区間（gaps）と軌道都市（orbitalCities）の角度も同じ基準です。
    /// レール（リング A）の欠けた区間は索の摺動子が跳ぶ区間、はずみ車（B・C）の欠けた区間は解体の跡で、端を隔壁（Bulkheads）で閉じます。
    /// </summary>
    public sealed class AsteriaRing{
        /// <summary>トラスの区間の角度（度）。</summary>
        public const double SegmentDeg=1;

        public readonly string Id;
        public readonly double Radius,Width,Thickness,InclinationDeg,AscendingNodeDeg;
        private readonly (double Start,double Length)[] gaps;
        private readonly (double At,double Length)[] cities;
        // 配置の座標の基底
        private readonly double nx,ny,nz,e1x,e1y,e1z,e2x,e2y,e2z;

        public AsteriaRing(AsteriaNode item){
            if(item==null){throw new ArgumentNullException(nameof(item));}
            this.Id=item.Text("id");
            this.Radius=item.Number("radius");
            this.Width=item.Number("width");
            this.Thickness=item.Number("thickness");
            this.InclinationDeg=item.Number("inclinationDeg");
            this.AscendingNodeDeg=item.Number("ascendingNodeDeg");
            var g=new List<(double,double)>();
            foreach(AsteriaNode gap in item.Children("gaps")){g.Add((gap.Number("startDeg"),gap.Number("lengthDeg")));}
            this.gaps=g.ToArray();
            var c=new List<(double,double)>();
            foreach(AsteriaNode city in item.Children("orbitalCities")){c.Add((city.Number("atDeg"),city.Number("length")));}
            this.cities=c.ToArray();
            double i=this.InclinationDeg*(Math.PI/180),o=this.AscendingNodeDeg*(Math.PI/180);
            this.nx=Math.Sin(i)*Math.Sin(o);this.ny=-Math.Sin(i)*Math.Cos(o);this.nz=Math.Cos(i);
            // 基準: 経度 0°（配置の座標の +X）を面へ投影。法線がほぼ +X のときは +Y を使う（設計図と同じ）。
            double rx=1,ry=0,rz=0;
            if(Math.Abs(this.nx)>=0.9){rx=0;ry=1;}
            double dot=rx*this.nx+ry*this.ny+rz*this.nz;
            double ax=rx-this.nx*dot,ay=ry-this.ny*dot,az=rz-this.nz*dot;
            double len=Math.Sqrt(ax*ax+ay*ay+az*az);
            this.e1x=ax/len;this.e1y=ay/len;this.e1z=az/len;
            this.e2x=this.ny*this.e1z-this.nz*this.e1y;
            this.e2y=this.nz*this.e1x-this.nx*this.e1z;
            this.e2z=this.nx*this.e1y-this.ny*this.e1x;
        }

        /// <summary>面の法線（配置の座標）。</summary>
        public void LayoutNormal(out double x,out double y,out double z){x=this.nx;y=this.ny;z=this.nz;}

        /// <summary>角度（度）が欠けた区間に入るか。</summary>
        public bool InGap(double angleDeg){
            double a=Wrap(angleDeg);
            foreach((double start,double length) in this.gaps){
                double d=Wrap(a-start);
                if(d<length){return true;}
            }
            return false;
        }

        /// <summary>
        /// 欠けた区間の端（度）と、構造が続く側（+1 = 端より大きい角度の側、−1 = 小さい角度の側）。
        /// 欠けた区間の始まりの端は −1、終わりの端は +1。
        /// </summary>
        public IEnumerable<(double EdgeDeg,int Side)> GapEdges(){
            foreach((double start,double length) in this.gaps){
                yield return (Wrap(start),-1);
                yield return (Wrap(start+length),+1);
            }
        }

        /// <summary>角度（度）から最も近い欠けた区間の端までの角度（度、0 以上）。欠けた区間が無ければ +∞。</summary>
        public double DegreesToNearestGapEdge(double angleDeg){
            double best=double.PositiveInfinity;
            foreach((double edge,int _) in this.GapEdges()){
                double d=Math.Abs(Wrap(angleDeg-edge+180)-180);
                if(d<best){best=d;}
            }
            return best;
        }

        /// <summary>
        /// 欠けた区間の端を閉じる隔壁（解体の跡。寸法表 rings.note）。区間の局所座標は Pieces と同じ約束で、
        /// 中心は端から構造の側へ厚さの半分だけ入った位置（欠けた区間に面する面がちょうど端に来る）。
        /// </summary>
        public List<AsteriaRingPiece> Bulkheads(double thickness){
            if(!(thickness>0)){throw new ArgumentOutOfRangeException(nameof(thickness));}
            var pieces=new List<AsteriaRingPiece>();
            double half=thickness*0.5/this.Radius*(180/Math.PI);
            int k=0;
            foreach((double edge,int side) in this.GapEdges()){
                pieces.Add(this.Piece(this.Id+"-Bulkhead"+k,Wrap(edge+side*half),false));
                k++;
            }
            return pieces;
        }

        /// <summary>角度（度）と中心からの距離（m）の点の区間の局所座標（Pieces と同じ約束。軌道都市ではない）。</summary>
        public AsteriaRingPiece Frame(string name,double angleDeg,double radius){
            AsteriaRingPiece p=this.Piece(name,angleDeg,false);
            double s=radius/this.Radius;
            return new AsteriaRingPiece(name,angleDeg,false,p.X*s,p.Y*s,p.Z*s,
                p.TangentX,p.TangentY,p.TangentZ,p.NormalX,p.NormalY,p.NormalZ,p.RadialX,p.RadialY,p.RadialZ);
        }

        /// <summary>天体座標の向き（大きさは問わない）をリングの面へ投影した向きの角度（度、0〜360）。</summary>
        public double AngleOf(double bx,double by,double bz){
            AsteriaFrames.BodyToLayout(bx,by,bz,out double x,out double y,out double z);
            double a=Math.Atan2(x*this.e2x+y*this.e2y+z*this.e2z,x*this.e1x+y*this.e1y+z*this.e1z)*(180/Math.PI);
            return Wrap(a);
        }

        /// <summary>天体座標の向き（単位ベクトル）とリングの面のなす角の正弦（面の法線の側が正）。位置（m）を渡せば面からの高さ（m）です。</summary>
        public double PlaneSine(double bx,double by,double bz){
            AsteriaFrames.BodyToLayout(bx,by,bz,out double x,out double y,out double z);
            return x*this.nx+y*this.ny+z*this.nz;
        }

        /// <summary>軌道都市の数。</summary>
        public int CityCount=>this.cities.Length;
        /// <summary>軌道都市の中心の角度（度）と長さ（m）。</summary>
        public void City(int index,out double atDeg,out double length){atDeg=this.cities[index].At;length=this.cities[index].Length;}

        /// <summary>
        /// 区間の一覧: 1° ごとのトラス（欠けた区間を除く）と軌道都市。
        /// 位置と軸は天体座標（配置の座標から AsteriaFrames.LayoutToBody で変換）。
        /// </summary>
        public List<AsteriaRingPiece> Pieces(){
            var pieces=new List<AsteriaRingPiece>();
            int count=(int)Math.Round(360/SegmentDeg);
            for(int k=0;k<count;k++){
                double angle=(k+0.5)*SegmentDeg;
                if(this.InGap(angle)){continue;}
                pieces.Add(this.Piece(this.Id+k.ToString("000"),angle,false));
            }
            for(int c=0;c<this.cities.Length;c++){pieces.Add(this.Piece(this.Id+"-City"+c,this.cities[c].At,true));}
            return pieces;
        }

        private AsteriaRingPiece Piece(string name,double angleDeg,bool city){
            double t=angleDeg*(Math.PI/180),c=Math.Cos(t),s=Math.Sin(t);
            double rx=this.e1x*c+this.e2x*s,ry=this.e1y*c+this.e2y*s,rz=this.e1z*c+this.e2z*s;
            double tx=-this.e1x*s+this.e2x*c,ty=-this.e1y*s+this.e2y*c,tz=-this.e1z*s+this.e2z*c;
            AsteriaFrames.LayoutToBody(rx,ry,rz,out double brx,out double bry,out double brz);
            AsteriaFrames.LayoutToBody(tx,ty,tz,out double btx,out double bty,out double btz);
            AsteriaFrames.LayoutToBody(this.nx,this.ny,this.nz,out double bnx,out double bny,out double bnz);
            return new AsteriaRingPiece(name,angleDeg,city,brx*this.Radius,bry*this.Radius,brz*this.Radius,btx,bty,btz,bnx,bny,bnz,brx,bry,brz);
        }

        /// <summary>角度を 0〜360 度へ。</summary>
        public static double Wrap(double deg){
            double a=deg%360;
            return a<0?a+360:a;
        }
    }

    /// <summary>寸法表の軌道リング（rings）と軌道都市の断面。</summary>
    public sealed class AsteriaRingModel{
        /// <summary>
        /// 欠けた区間の端の隔壁: 接線の向きの厚さ（m）と、断面がトラスより大きい分（片側、幅の向き・厚さの向き、m）。
        /// 平らな板がトラスの端を縁取って見えるよう、断面より一回り大きくします（見た目の値）。
        /// </summary>
        public const double BulkheadThickness=400,BulkheadMarginWidth=600,BulkheadMarginHeight=400;

        public readonly AsteriaRing[] Rings;
        /// <summary>軌道都市の断面の幅と高さ（m）。</summary>
        public readonly double CityWidth,CityHeight;
        /// <summary>トラスの区切りの間隔の目安（m）と弦材の数。</summary>
        public readonly double BayLength;
        public readonly int Chords;
        /// <summary>
        /// 索の摺動子が走るレールのリングの番号（寸法表の衛星の tether.lowerEndRadius と半径が同じリング。無ければ −1）。
        /// レールの欠けた区間は摺動子が跳ぶ区間なので隔壁を置きません。ほかのリング（はずみ車）の欠けは解体の跡で、端を隔壁で閉じます。
        /// </summary>
        public readonly int RailIndex=-1;

        public AsteriaRingModel(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            AsteriaNode rings=world.Node("rings");
            var list=new List<AsteriaRing>();
            foreach(AsteriaNode item in rings.Children("items")){list.Add(new AsteriaRing(item));}
            this.Rings=list.ToArray();
            AsteriaNode section=rings.Child("orbitalCitySection");
            this.CityWidth=section.Number("width");
            this.CityHeight=section.Number("height");
            AsteriaNode truss=rings.Child("truss");
            this.BayLength=truss.Number("bayLength");
            this.Chords=truss.Integer("chords");
            foreach(AsteriaNode moon in world.Root.Children("moons")){
                if(!moon.Has("tether")){continue;}
                double radius=moon.Child("tether").Number("lowerEndRadius");
                for(int i=0;i<this.Rings.Length;i++){
                    if(Math.Abs(this.Rings[i].Radius-radius)<1){this.RailIndex=i;}
                }
            }
        }

        /// <summary>リング index の欠けた区間の端を隔壁で閉じるか（レール以外で、欠けた区間があるリング）。</summary>
        public bool HasBulkheads(int index){
            if(index==this.RailIndex){return false;}
            foreach(var _ in this.Rings[index].GapEdges()){return true;}
            return false;
        }

        /// <summary>1° の区間に整数個のトラスの区切りが入るように合わせた区切りの間隔（m）。区間の境で模様が途切れません。</summary>
        public double BayFor(AsteriaRing ring){
            double arc=ring.Radius*AsteriaRing.SegmentDeg*(Math.PI/180);
            return arc/Math.Max(1,Math.Round(arc/this.BayLength));
        }
    }
}
