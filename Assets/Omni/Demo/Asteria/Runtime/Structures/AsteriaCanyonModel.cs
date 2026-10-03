using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>設計図の飾りと同じ決定論的な乱数（仕様/Asteria/blender/build_sheets.py の Rand と同じ式）。</summary>
    public struct AsteriaRandom{
        private uint state;
        public AsteriaRandom(uint seed){this.state=seed;}
        /// <summary>[0, 1) の値。</summary>
        public double Next(){
            this.state=AsteriaHash.Pcg(unchecked(this.state+0x9E3779B9u));
            return AsteriaHash.Unit(this.state);
        }
        public double Range(double a,double b)=>a+(b-a)*this.Next();
    }

    /// <summary>
    /// メガキャニオンの近景の形の規則（設計図 S07）: 段（踏み面と垂直の段の壁）、段の上の建物、壁を下る金の導管、縁の壁、縁から 1 km 下の橋、列車。
    /// 経路を SegmentLength の区間に分け、区間の番号と寸法表の種から決定論的に作ります（同じ区間は何度作っても同じ形）。
    /// 区間の局所座標は、原点が区間の中ほどの中心線の上（基準半径、高さ 0）、Z が経路の進む向き、Y が上、X が横です。
    /// 頂点は経路と地面の高さから倍精度で天体座標を求め、局所座標へ直します（地表の丸みと弧の折れ目も正確）。
    /// 段の高さは、峡谷を掘る前の地面の高さ（台地の起伏に沿う）から設計の段の深さ（AsteriaLayout.CanyonTreadDepth）を引いた値です。
    /// 掘る前の地面の高さは、区間ごとに経路に沿って StationSpacing ごと・段の縁ごとの格子で求めて補間します（区間あたり約 240 点。
    /// 起伏の波長は数十 km 以上なので、補間の誤差は 0.1 m 未満）。地形（地表 LOD）は段の下の角を結ぶ斜面より 1 m 低いので、段のメッシュは埋もれません。
    /// 経路の両端（半幅以内）は段が端の丸みに沿って曲がるので、段のメッシュと建物を置きません（地形の斜面と地表のシェーダーの段の帯が描く）。
    /// </summary>
    public sealed class AsteriaCanyonModel{
        /// <summary>区間の長さ（m）。</summary>
        public const double SegmentLength=2000;
        /// <summary>掘る前の地面の高さを求める、経路に沿った間隔（m）。</summary>
        public const double StationSpacing=500;
        /// <summary>設計図 S07 の区間の長さ（m）。寸法表の conduitsPerWall はこの長さあたりの数です。</summary>
        public const double SheetSectionLength=30000;
        /// <summary>橋の間隔と最初の橋の位置（m、経路に沿った長さ）。寸法表に無いので SF の設定として決めた値です。</summary>
        public const double BridgeSpacing=60000,FirstBridge=30000;
        /// <summary>建物と段の縁の間の余白（m、設計図と同じ）。</summary>
        public const double BuildingMargin=20;
        /// <summary>建物と橋の足元を地面へ埋める深さ（m）。</summary>
        public const double FootingDepth=10;
        /// <summary>段の壁を次の段の踏み面より下へ延ばす長さ（m）。地形（段の下の角より 1 m 低い）との間に隙間を作らない。</summary>
        public const double RiserOverlap=2;
        /// <summary>導管の太さ（半径 m）と縁からの張り出し（m、設計図と同じ）。</summary>
        public const float ConduitRadius=25,ConduitOffset=30;
        /// <summary>縁の壁の内側の縁からの距離（m）と厚さ（m、設計図と同じ）。</summary>
        public const double RimWallGap=20,RimWallThickness=200;
        /// <summary>橋の幅と厚さ（m）、橋と谷底の列車の大きさ（長さ・幅・高さ、m）。設計図と同じ。</summary>
        public const double BridgeWidth=30,BridgeThickness=20;
        public static readonly Vector3 BridgeTrain=new(600,12,8),FloorTrain=new(900,12,10);
        /// <summary>谷底の列車が区間にある確率。</summary>
        public const double FloorTrainChance=0.2;

        /// <summary>段の上の建物（経路に沿った中心 along、中心線からの符号付きの横の距離 across、長さ・奥行き・高さ、足元の高さ、段の番号）。</summary>
        public readonly struct Building{
            public readonly double Along,Across,Length,Depth,Height,Base;
            public readonly int Tread;
            public Building(double along,double across,double length,double depth,double height,double baseHeight,int tread){
                this.Along=along;this.Across=across;this.Length=length;this.Depth=depth;this.Height=height;this.Base=baseHeight;this.Tread=tread;
            }
        }

        /// <summary>区間の Logical の置き方（天体座標）と、天体座標の点を局所座標へ直す変換。</summary>
        public readonly struct Frame{
            /// <summary>原点（天体座標、m）。</summary>
            public readonly double X,Y,Z;
            /// <summary>回転（局所 → 天体座標）。Logical Transform にはこの値をそのまま渡します。</summary>
            public readonly Quaternion Rotation;
            private readonly double rx,ry,rz,ux,uy,uz,fx,fy,fz;
            public Frame(double x,double y,double z,Quaternion rotation){
                this.X=x;this.Y=y;this.Z=z;this.Rotation=rotation;
                Vector3 r=rotation*Vector3.right,u=rotation*Vector3.up,f=rotation*Vector3.forward;
                this.rx=r.x;this.ry=r.y;this.rz=r.z;this.ux=u.x;this.uy=u.y;this.uz=u.z;this.fx=f.x;this.fy=f.y;this.fz=f.z;
            }
            /// <summary>天体座標の点を局所座標へ。</summary>
            public Vector3 Local(double bx,double by,double bz){
                double dx=bx-this.X,dy=by-this.Y,dz=bz-this.Z;
                return new Vector3((float)(dx*this.rx+dy*this.ry+dz*this.rz),(float)(dx*this.ux+dy*this.uy+dz*this.uz),(float)(dx*this.fx+dy*this.fy+dz*this.fz));
            }
        }

        /// <summary>
        /// 区間の、掘る前の地面の高さの格子。経路に沿った位置（区間の端から StationSpacing ごと）× 両側 × 縁からの距離（縁の壁の外と内、
        /// 縁、各段の縁、中心線）。格子の間は線形に補間します。
        /// </summary>
        private sealed class Grid{
            public double From,Step;
            public int Stations;
            public double[] FromRim;
            public double[,,] Height; // [station, side(0: −, 1: +), fromRim index]
        }

        private readonly AsteriaLayout layout;
        private readonly AsteriaHeightSource height;
        private readonly uint seed;
        private readonly double radius,half,run,step,length,bridgeDepth,rimWallHeight,conduitSpacing;
        private readonly int steps;
        private readonly double[] gridFromRim;
        private int cachedIndex=-1;
        private Grid cachedGrid;

        public AsteriaCanyonModel(AsteriaWorld world,AsteriaLayout layout,AsteriaHeightSource height){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            this.layout=layout??throw new ArgumentNullException(nameof(layout));
            this.height=height??throw new ArgumentNullException(nameof(height));
            this.seed=world.Seed;
            this.radius=layout.Radius;
            this.half=layout.CanyonHalfWidth;
            this.run=layout.CanyonRun;
            this.step=layout.CanyonStep;
            this.steps=layout.CanyonSteps;
            this.length=layout.CanyonLength;
            AsteriaNode mc=world.Node("landmarks","megaCanyon");
            this.bridgeDepth=mc.Number("bridgeDepthBelowRim");
            this.rimWallHeight=mc.Number("rimWallHeight");
            this.conduitSpacing=SheetSectionLength/mc.Integer("conduitsPerWall");
            var positions=new List<double>{-(RimWallGap+RimWallThickness),-RimWallGap};
            for(int k=0;k<=this.steps;k++){positions.Add(k*this.run);}
            positions.Add(this.half);
            this.gridFromRim=positions.ToArray();
        }

        /// <summary>区間の数（経路の全長 ÷ 区間の長さの切り上げ）。</summary>
        public int SegmentCount=>(int)Math.Ceiling(this.length/SegmentLength);

        /// <summary>経路の全長（m）。</summary>
        public double Length=>this.length;

        /// <summary>区間 index の経路に沿った範囲（m）。</summary>
        public void SegmentRange(int index,out double from,out double to){
            if(index<0||index>=this.SegmentCount){throw new ArgumentOutOfRangeException(nameof(index));}
            from=index*SegmentLength;
            to=Math.Min(from+SegmentLength,this.length);
        }

        /// <summary>区間 index の置き方。原点は区間の中ほどの中心線の上（基準半径）、Z が経路の進む向き、Y が上。</summary>
        public Frame SegmentFrame(int index){
            this.SegmentRange(index,out double from,out double to);
            this.layout.CanyonPoint((from+to)/2,out double cx,out double cy,out double cz,out double tx,out double ty,out double tz);
            AsteriaFrames.LayoutToBody(cx,cy,cz,out double bx,out double by,out double bz);
            AsteriaFrames.LayoutToBody(tx,ty,tz,out double btx,out double bty,out double btz);
            Quaternion rotation=Quaternion.LookRotation(new Vector3((float)btx,(float)bty,(float)btz),new Vector3((float)bx,(float)by,(float)bz));
            return new Frame(bx*this.radius,by*this.radius,bz*this.radius,rotation);
        }

        /// <summary>経路に沿った長さ along、中心線からの横の距離 across（符号付き）の地表の単位方向（天体座標）。</summary>
        public void Direction(double along,double across,out double x,out double y,out double z){
            this.layout.CanyonPoint(along,out double cx,out double cy,out double cz,out double tx,out double ty,out double tz);
            // 横の向き n = c × t（配置の座標）
            double nx=cy*tz-cz*ty,ny=cz*tx-cx*tz,nz=cx*ty-cy*tx;
            double nl=Math.Sqrt(nx*nx+ny*ny+nz*nz);
            nx/=nl;ny/=nl;nz/=nl;
            double angle=across/this.radius,c=Math.Cos(angle),s=Math.Sin(angle);
            AsteriaFrames.LayoutToBody(cx*c+nx*s,cy*c+ny*s,cz*c+nz*s,out x,out y,out z);
        }

        /// <summary>地形（地表 LOD）の高さ（基準半径からの m、最も細かい値）。</summary>
        public double Ground(double along,double across){
            this.Direction(along,across,out double x,out double y,out double z);
            return this.height.SampleHeightMeters(x,y,z);
        }

        /// <summary>峡谷を掘る前の地面の高さ（m）。</summary>
        public double Uncarved(double along,double across){
            this.Direction(along,across,out double x,out double y,out double z);
            return this.height.SampleUncarvedHeightMeters(x,y,z);
        }

        /// <summary>設計の段の高さ（m）: 掘る前の地面の高さ − 設計の段の深さ。段のメッシュ・建物・橋の足元の正本（格子で補間する前の値）。</summary>
        public double TreadHeight(double along,double across){
            return this.Uncarved(along,across)-this.layout.CanyonTreadDepth(Math.Abs(across));
        }

        /// <summary>点（経路に沿った長さ、横の距離、基準半径からの高さ）の局所座標。</summary>
        public Vector3 Point(in Frame frame,double along,double across,double heightMeters){
            this.Direction(along,across,out double x,out double y,out double z);
            double r=this.radius+heightMeters;
            return frame.Local(x*r,y*r,z*r);
        }

        private Grid BuildGrid(int index){
            // 同じ区間の段と建物は同じ格子から作る（直前の区間を覚えておく）
            if(this.cachedGrid!=null&&this.cachedIndex==index){return this.cachedGrid;}
            this.SegmentRange(index,out double from,out double to);
            int intervals=Math.Max(1,(int)Math.Ceiling((to-from)/StationSpacing));
            var grid=new Grid{From=from,Step=(to-from)/intervals,Stations=intervals+1,FromRim=this.gridFromRim};
            grid.Height=new double[grid.Stations,2,this.gridFromRim.Length];
            for(int i=0;i<grid.Stations;i++){
                double a=from+i*grid.Step;
                for(int side=0;side<2;side++){
                    for(int j=0;j<this.gridFromRim.Length;j++){
                        grid.Height[i,side,j]=this.Uncarved(a,(side==0?-1:1)*(this.half-this.gridFromRim[j]));
                    }
                }
            }
            this.cachedIndex=index;
            this.cachedGrid=grid;
            return grid;
        }

        /// <summary>格子から補間した、掘る前の地面の高さ。</summary>
        private double Interpolate(Grid grid,double along,int side,double fromRim){
            double u=Math.Clamp((along-grid.From)/grid.Step,0,grid.Stations-1);
            int i=Math.Min((int)Math.Floor(u),grid.Stations-2);
            double fu=u-i;
            double[] f=grid.FromRim;
            int j=0;
            while(j<f.Length-2&&fromRim>f[j+1]){j++;}
            double fv=Math.Clamp((fromRim-f[j])/(f[j+1]-f[j]),0,1);
            int s=side<0?0:1;
            double h0=grid.Height[i,s,j]+(grid.Height[i,s,j+1]-grid.Height[i,s,j])*fv;
            double h1=grid.Height[i+1,s,j]+(grid.Height[i+1,s,j+1]-grid.Height[i+1,s,j])*fv;
            return h0+(h1-h0)*fu;
        }

        /// <summary>格子から求めた設計の段の高さ。</summary>
        private double GridTread(Grid grid,double along,int side,double fromRim){
            return this.Interpolate(grid,along,side,fromRim)-this.layout.CanyonTreadDepth(this.half-fromRim);
        }

        /// <summary>経路の両端の丸みに掛からず、段のメッシュと建物を置ける範囲か。</summary>
        private bool Straight(double along)=>along>=this.half&&along<=this.length-this.half;

        /// <summary>
        /// 区間 index の段の上の建物（設計図と同じ分布: 長さ 80〜260 m の 0.8 倍、間隔 30〜300 m、高さ 20 m〜段の 0.8 倍、奥行き 60 m〜段の奥行きの半分）。
        /// 奥行きは設計図（段の奥行きの 0.8 倍まで）より浅くしています。遠くの地形（段の下の角を結ぶ斜面）に建物の奥が出る高さを抑えるためです。
        /// </summary>
        public List<Building> Buildings(int index)=>this.Buildings(index,this.BuildGrid(index));

        private List<Building> Buildings(int index,Grid grid){
            this.SegmentRange(index,out double from,out double to);
            var result=new List<Building>();
            for(int side=-1;side<=1;side+=2){
                for(int k=0;k<this.steps;k++){
                    var random=new AsteriaRandom(AsteriaHash.Hash4((uint)index,(uint)(side+1),(uint)k,this.seed^0xCA7u));
                    double a=from+random.Range(0,120);
                    while(true){
                        double bw=random.Range(80,260);
                        double bh=random.Range(20,this.step*0.8);
                        double bd=random.Range(60,this.run*0.5);
                        double gap=random.Range(30,300);
                        double lengthAlong=bw*0.8;
                        if(a+lengthAlong>to){break;}
                        double front=(k+1)*this.run-BuildingMargin;
                        double center=a+lengthAlong/2;
                        if(this.Straight(a)&&this.Straight(a+lengthAlong)){
                            double fromRim=front-bd/2;
                            result.Add(new Building(center,side*(this.half-fromRim),lengthAlong,bd,bh,this.GridTread(grid,center,side,fromRim),k));
                        }
                        a+=bw+gap;
                    }
                }
            }
            return result;
        }

        /// <summary>区間 index の経路に沿った導管の位置（m）。経路の全体で conduitSpacing ごと（設計図の区間の中の位置と同じく、間隔の中ほど）。</summary>
        public List<double> Conduits(int index){
            this.SegmentRange(index,out double from,out double to);
            var result=new List<double>();
            for(double a=Math.Ceiling((from-this.conduitSpacing/2)/this.conduitSpacing)*this.conduitSpacing+this.conduitSpacing/2;a<to;a+=this.conduitSpacing){
                if(a>=from&&this.Straight(a)){result.Add(a);}
            }
            return result;
        }

        /// <summary>区間 index の橋の位置（m）。</summary>
        public List<double> Bridges(int index){
            this.SegmentRange(index,out double from,out double to);
            var result=new List<double>();
            for(double a=FirstBridge;a<this.length;a+=BridgeSpacing){
                if(a>=from&&a<to&&this.Straight(a)){result.Add(a);}
            }
            return result;
        }

        /// <summary>橋の両端の、中心線からの横の距離（m）。縁から bridgeDepthBelowRim 下の段の、中心の側の縁。</summary>
        public double BridgeHalfSpan=>this.half-Math.Round(this.bridgeDepth/this.step)*this.run;

        /// <summary>橋の床の中心の、縁からの深さ（m）。</summary>
        public double BridgeDepthBelowRim=>this.bridgeDepth;

        /// <summary>橋の両端の着く段の高さ（m）。段の、中心の側の縁から BuildingMargin 奥（設計の段の高さ）。</summary>
        public void BridgeLandings(double along,out double minus,out double plus){
            double end=this.BridgeHalfSpan+BuildingMargin;
            minus=this.TreadHeight(along,-end);
            plus=this.TreadHeight(along,end);
        }

        /// <summary>
        /// 区間 index の段（踏み面と垂直の段の壁）を局所座標で組み立てます。地表のシェーダー（AsteriaSurface、_AsteriaBody.y = 1）で描きます。
        /// 最初の段は地形の縁の急斜面の先（AsteriaLayout.CanyonRimRampEnd）から、最後の段（谷底と同じ高さ）と谷底は地形が描きます。
        /// </summary>
        public AsteriaMeshKit BuildTerraces(int index,out Frame frame){
            frame=this.SegmentFrame(index);
            this.SegmentRange(index,out double from,out double to);
            var kit=new AsteriaMeshKit();
            if(!this.Straight(from)||!this.Straight(to)){return kit;}
            Grid grid=this.BuildGrid(index);
            double rampEnd=this.layout.CanyonRimRampEnd;
            for(int side=-1;side<=1;side+=2){
                for(int i=0;i+1<grid.Stations;i++){
                    double a0=grid.From+i*grid.Step,a1=a0+grid.Step;
                    for(int k=0;k+1<this.steps;k++){
                        double f0=k==0?rampEnd:k*this.run,f1=(k+1)*this.run;
                        // 踏み面 k（深さ (k+1) × 段の高さ）
                        double t00=this.GridTread(grid,a0,side,f0),t10=this.GridTread(grid,a1,side,f0);
                        double t01=this.GridTread(grid,a0,side,f1-1e-6),t11=this.GridTread(grid,a1,side,f1-1e-6);
                        Vector3 p00=this.Point(frame,a0,side*(this.half-f0),t00),p10=this.Point(frame,a1,side*(this.half-f0),t10);
                        Vector3 p01=this.Point(frame,a0,side*(this.half-f1),t01),p11=this.Point(frame,a1,side*(this.half-f1),t11);
                        double mid=this.half-(f0+f1)/2;
                        Vector3 up=this.Point(frame,(a0+a1)/2,side*mid,t00+1)-this.Point(frame,(a0+a1)/2,side*mid,t00);
                        kit.Quad(p00,p10,p11,p01,up,AsteriaPart.Structure);
                        // 段の壁 k+1（踏み面 k の中心の側の縁から、踏み面 k+1 の RiserOverlap 下まで）
                        double b0=this.GridTread(grid,a0,side,f1+1e-6)-RiserOverlap,b1=this.GridTread(grid,a1,side,f1+1e-6)-RiserOverlap;
                        Vector3 q00=this.Point(frame,a0,side*(this.half-f1),b0),q10=this.Point(frame,a1,side*(this.half-f1),b1);
                        Vector3 inward=this.Point(frame,(a0+a1)/2,side*(this.half-f1-10),(t01+b0)/2)-this.Point(frame,(a0+a1)/2,side*(this.half-f1),(t01+b0)/2);
                        kit.Quad(q00,q10,p11,p01,inward,AsteriaPart.Structure);
                    }
                }
            }
            return kit;
        }

        /// <summary>区間 index の建物・導管・縁の壁・橋・列車を局所座標で組み立てます（名所の材質の部位）。</summary>
        public AsteriaMeshKit Build(int index,out Frame frame){
            frame=this.SegmentFrame(index);
            this.SegmentRange(index,out double from,out double to);
            var kit=new AsteriaMeshKit();
            Grid grid=this.BuildGrid(index);
            foreach(Building b in this.Buildings(index,grid)){
                this.AddBox(kit,frame,b.Along,b.Across,b.Length,b.Depth,b.Base-FootingDepth,b.Base+b.Height,AsteriaPart.Structure,AsteriaPart.Light);
            }
            foreach(double a in this.Conduits(index)){
                for(int side=-1;side<=1;side+=2){this.AddConduit(kit,frame,grid,a,side);}
            }
            for(int side=-1;side<=1;side+=2){this.AddRimWall(kit,frame,grid,from,to,side);}
            foreach(double a in this.Bridges(index)){this.AddBridge(kit,frame,grid,a);}
            var random=new AsteriaRandom(AsteriaHash.Hash4((uint)index,7u,0x7A1u,this.seed));
            if(random.Next()<FloorTrainChance&&to-from>FloorTrain.x+100){
                double a=random.Range(from+FloorTrain.x/2+50,to-FloorTrain.x/2-50);
                double floor=this.GridTread(grid,a,1,this.half);
                this.AddBox(kit,frame,a,0,FloorTrain.x,FloorTrain.y,floor+5,floor+5+FloorTrain.z,AsteriaPart.Gold,AsteriaPart.Gold);
            }
            return kit;
        }

        /// <summary>経路に沿った箱（中心 along・across、長さ・奥行き、高さ y0〜y1）。側面は sidePart、上面は topPart。底面は作りません。</summary>
        private void AddBox(AsteriaMeshKit kit,in Frame frame,double along,double across,double lengthAlong,double depth,double y0,double y1,AsteriaPart sidePart,AsteriaPart topPart){
            this.AddBox(kit,frame,along,across,lengthAlong,depth,y0,y1,0,sidePart,topPart);
        }

        /// <summary>横（across）の向きに傾いた箱。高さは across の − の端で y0〜y1、+ の端で y0 + rise 〜 y1 + rise。</summary>
        private void AddBox(AsteriaMeshKit kit,in Frame frame,double along,double across,double lengthAlong,double depth,double y0,double y1,double rise,AsteriaPart sidePart,AsteriaPart topPart){
            var bottom=new Vector3[4];
            var top=new Vector3[4];
            for(int i=0;i<4;i++){
                // 周回順（along−,across−）→（along+,across−）→（along+,across+）→（along−,across+）
                double a=along+(i==1||i==2?0.5:-0.5)*lengthAlong;
                double c=across+(i>=2?0.5:-0.5)*depth;
                double lift=i>=2?rise:0;
                bottom[i]=this.Point(frame,a,c,y0+lift);
                top[i]=this.Point(frame,a,c,y1+lift);
            }
            Vector3 center=(bottom[0]+bottom[2]+top[0]+top[2])*0.25f;
            for(int i=0;i<4;i++){
                int j=(i+1)%4;
                Vector3 mid=(bottom[i]+bottom[j]+top[i]+top[j])*0.25f;
                kit.Quad(bottom[i],bottom[j],top[j],top[i],mid-center,sidePart);
            }
            Vector3 up=(top[0]+top[2])*0.5f-(bottom[0]+bottom[2])*0.5f;
            kit.Quad(top[0],top[1],top[2],top[3],up,topPart);
        }

        /// <summary>
        /// 壁を下る導管（設計図と同じ: 縁の外 30 m から、各段の壁の上の角の 30 m 先を通る直線、谷底まで）。断面は 6 角形。
        /// </summary>
        private void AddConduit(AsteriaMeshKit kit,in Frame frame,Grid grid,double along,int side){
            var path=new List<Vector3>{this.Point(frame,along,side*(this.half+ConduitOffset),this.Interpolate(grid,along,side,-ConduitOffset)+ConduitRadius)};
            for(int k=0;k<=this.steps;k++){
                // 段の壁 k の上の角（踏み面 k−1 の高さ、縁では掘る前の地面）の 30 m 先
                double fromRim=k*this.run;
                double corner=this.Interpolate(grid,along,side,fromRim)-k*this.step;
                path.Add(this.Point(frame,along,side*(this.half-fromRim-ConduitOffset),corner+ConduitRadius));
            }
            const int Sides=6;
            Vector3[] previous=null;
            for(int i=0;i<path.Count;i++){
                Vector3 axis=(i+1<path.Count?path[i+1]:path[i])-(i>0?path[i-1]:path[i]);
                axis.Normalize();
                Vector3 u=Vector3.Cross(axis,Vector3.up);
                if(u.sqrMagnitude<1e-6f){u=Vector3.Cross(axis,Vector3.right);}
                u.Normalize();
                Vector3 v=Vector3.Cross(u,axis);
                var ring=new Vector3[Sides];
                for(int s=0;s<Sides;s++){
                    float angle=2*Mathf.PI*s/Sides;
                    ring[s]=path[i]+(u*Mathf.Cos(angle)+v*Mathf.Sin(angle))*ConduitRadius;
                }
                if(previous!=null){kit.Loft(previous,ring,AsteriaPart.Gold,false,false);}
                previous=ring;
            }
        }

        /// <summary>縁の壁（内側の縁から 20 m 外、厚さ 200 m、高さ rimWallHeight）。足元は外側の地面の低い方から 20 m 埋めます。</summary>
        private void AddRimWall(AsteriaMeshKit kit,in Frame frame,Grid grid,double from,double to,int side){
            double inner=this.half+RimWallGap,outer=inner+RimWallThickness;
            int pieces=Math.Max(1,(int)Math.Ceiling((to-from)/kit.MaxEdge));
            for(int p=0;p<pieces;p++){
                double a0=from+(to-from)*p/pieces,a1=from+(to-from)*(p+1)/pieces;
                double g0=Math.Min(this.Interpolate(grid,a0,side,-RimWallGap),this.Interpolate(grid,a0,side,-RimWallGap-RimWallThickness));
                double g1=Math.Min(this.Interpolate(grid,a1,side,-RimWallGap),this.Interpolate(grid,a1,side,-RimWallGap-RimWallThickness));
                double b0=g0-20,b1=g1-20,t0=g0+this.rimWallHeight,t1=g1+this.rimWallHeight;
                Vector3 ib0=this.Point(frame,a0,side*inner,b0),ib1=this.Point(frame,a1,side*inner,b1);
                Vector3 it0=this.Point(frame,a0,side*inner,t0),it1=this.Point(frame,a1,side*inner,t1);
                Vector3 ob0=this.Point(frame,a0,side*outer,b0),ob1=this.Point(frame,a1,side*outer,b1);
                Vector3 ot0=this.Point(frame,a0,side*outer,t0),ot1=this.Point(frame,a1,side*outer,t1);
                Vector3 inward=it0-ot0;
                kit.Quad(ib0,ib1,it1,it0,inward,AsteriaPart.Dark);
                kit.Quad(ob1,ob0,ot0,ot1,-inward,AsteriaPart.Dark);
                kit.Quad(it0,it1,ot1,ot0,it0-ib0,AsteriaPart.Dark);
            }
        }

        /// <summary>縁から bridgeDepthBelowRim 下の段の縁から縁へ渡る橋（幅 30 m、厚さ 20 m）と、橋の上の列車。床の中心は両端の段の高さ（設計図と同じ）。</summary>
        private void AddBridge(AsteriaMeshKit kit,in Frame frame,Grid grid,double along){
            double span=this.BridgeHalfSpan+BuildingMargin;
            double fromRim=this.half-span;
            double minus=this.GridTread(grid,along,-1,fromRim),plus=this.GridTread(grid,along,1,fromRim);
            double rise=plus-minus;
            this.AddBox(kit,frame,along,0,BridgeWidth,2*span,minus-BridgeThickness/2,minus+BridgeThickness/2,rise,AsteriaPart.Light,AsteriaPart.Light);
            // 列車（橋の上、中心から −0.3 × 半分の長さ）。床の傾きに合わせて置く
            double trainAcross=-this.BridgeHalfSpan*0.3;
            double t0=(trainAcross-BridgeTrain.x/2+span)/(2*span),t1=(trainAcross+BridgeTrain.x/2+span)/(2*span);
            double deck0=minus+rise*t0+BridgeThickness/2;
            this.AddBox(kit,frame,along,trainAcross,BridgeTrain.y,BridgeTrain.x,deck0,deck0+BridgeTrain.z,rise*(t1-t0),AsteriaPart.Gold,AsteriaPart.Gold);
        }
    }
}
