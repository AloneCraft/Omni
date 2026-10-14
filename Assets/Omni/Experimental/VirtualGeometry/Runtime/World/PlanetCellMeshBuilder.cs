using System;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 惑星の Cell 1 つ分の頂点(<see cref="VirtualGeometryGridLayout"/> の配置)を、高さの正本(<see cref="IPlanetHeightProvider"/>)から CPU で作る。
    /// GPU は作った頂点をそのまま写すので、描く頂点と CPU の配列(接地の問い合わせ <see cref="PlanetTerrainContact"/> が使う)は bit 単位で同じになる。
    /// 位置は Cell の原点(<see cref="PlanetCellFrame.Origin"/>、Logical)からの相対位置で、double で求めてから float にする:
    /// 球面上の点は、中心の正接(Logical から double)と格子の角度の差から R·(p/|p| − p0/|p0|) を差だけで求め(大きな値どうしを引かない)、
    /// 高さ h と原点の持ち上げ H を足して sphere + h·n − H·u0(n は頂点の方向、u0 は Cell の中心の方向)にする。
    /// 誤差は R·2^-52 程度(月で 4×10^-10 m、地球で 1.4×10^-9 m)で、R が 10^9 m を超える天体には向かない(GPU 生成の Layer を使う)。
    /// 法線は格子の外の 1 周を含めた中心差分(GPU の生成と同じ式)。陰影用の高さを持つ供給元(<see cref="IPlanetShadingHeightProvider"/>)は、その高さで法線を求める。
    /// </summary>
    public sealed class PlanetCellMeshBuilder{
        private readonly int cellQuads;
        private readonly int side;
        private readonly int ring;
        private readonly double[] px,py,pz;
        private readonly double[] nx,ny,nz;
        private readonly double[] sx,sy,sz;
        private readonly double[] offsetU,offsetV;

        public int CellQuads=>this.cellQuads;
        /// <summary>1 Cell の頂点数(grid と 4 辺の skirt)。</summary>
        public int SlotVertexCount{get;}
        /// <summary>直近の <see cref="Build"/> が求めた高さの数(診断用)。</summary>
        public int LastSamples{get;private set;}

        public PlanetCellMeshBuilder(int cellQuads){
            if(cellQuads<1){throw new ArgumentOutOfRangeException(nameof(cellQuads));}
            this.cellQuads=cellQuads;this.side=cellQuads+1;this.ring=cellQuads+3;
            int count=this.ring*this.ring;
            this.px=new double[count];this.py=new double[count];this.pz=new double[count];
            this.nx=new double[count];this.ny=new double[count];this.nz=new double[count];
            this.sx=new double[count];this.sy=new double[count];this.sz=new double[count];
            this.offsetU=new double[this.ring];this.offsetV=new double[this.ring];
            this.SlotVertexCount=this.side*this.side+4*this.side;
        }

        /// <summary>tan(a0+δ)−tan(a0) を、tan(a0)=x0 と δ から差だけで求める(double)。</summary>
        public static double TangentOffset(double x0,double delta){
            double t=Math.Tan(delta);
            return t*(1.0+x0*x0)/(1.0-x0*t);
        }

        /// <summary>
        /// Cell の格子の (a, b)(−1〜N+1)の、半径 R の球面上の点の、球面上の原点(<see cref="PlanetCellFrame.SphereOrigin"/>)からの相対位置と単位方向(double)。
        /// </summary>
        public static void SpherePoint(in PlanetCellFrame frame,int cellQuads,double radius,double a,double b,
            out double rx,out double ry,out double rz,out double dirX,out double dirY,out double dirZ){
            PlanetCellKey key=frame.Key;
            double quadAngle=Math.PI*0.5*Math.Pow(2.0,-key.Level)/cellQuads;
            double half=cellQuads*0.5;
            frame.TangentU.TryToDouble(out double x0);frame.TangentV.TryToDouble(out double y0);
            double dx=TangentOffset(x0,(a-half)*quadAngle);
            double dy=TangentOffset(y0,(b-half)*quadAngle);
            Vector3Int n=CubeSphere.Normal(key.Face);Vector3Int u=CubeSphere.U(key.Face);Vector3Int v=CubeSphere.V(key.Face);
            double p0x=n.x+x0*u.x+y0*v.x,p0y=n.y+x0*u.y+y0*v.y,p0z=n.z+x0*u.z+y0*v.z;
            double ddx=dx*u.x+dy*v.x,ddy=dx*u.y+dy*v.y,ddz=dx*u.z+dy*v.z;
            double qx=p0x+ddx,qy=p0y+ddy,qz=p0z+ddz;
            double l0=Math.Sqrt(p0x*p0x+p0y*p0y+p0z*p0z);
            double l=Math.Sqrt(qx*qx+qy*qy+qz*qz);
            double scale=(2.0*(p0x*ddx+p0y*ddy+p0z*ddz)+(ddx*ddx+ddy*ddy+ddz*ddz))/(l*l0*(l0+l));
            rx=(ddx/l-p0x*scale)*radius;ry=(ddy/l-p0y*scale)*radius;rz=(ddz/l-p0z*scale)*radius;
            dirX=qx/l;dirY=qy/l;dirZ=qz/l;
        }

        /// <summary>Cell の中心の外向きの単位方向(double)。</summary>
        public static void CenterDirection(in PlanetCellFrame frame,out double x,out double y,out double z){
            frame.Direction.X.TryToDouble(out x);frame.Direction.Y.TryToDouble(out y);frame.Direction.Z.TryToDouble(out z);
        }

        /// <summary>
        /// Cell の頂点を vertices[offset..offset+<see cref="SlotVertexCount"/>) に書く。spacing は帯域制限に使うメッシュの間隔(この階層の quad の弧長)。
        /// skirtDepth は 4 辺の skirt を下げる距離、faceRange は UV(GPU の生成と同じ float の式)。bounds は Cell の原点からの中心 xyz と半径 w。
        /// 高さが有限でなければ false(その Cell は描かない)。
        /// </summary>
        public bool Build(in PlanetCellFrame frame,double radius,IPlanetHeightProvider heights,double spacing,float skirtDepth,Vector4 faceRange,
            VirtualGeometryPackedVertex[] vertices,int offset,out Vector4 bounds,out double minimumHeight,out double maximumHeight){
            bounds=default;minimumHeight=double.PositiveInfinity;maximumHeight=double.NegativeInfinity;
            if(heights==null){throw new ArgumentNullException(nameof(heights));}
            if(vertices==null||offset<0||offset+this.SlotVertexCount>vertices.Length){throw new ArgumentOutOfRangeException(nameof(vertices));}
            CenterDirection(in frame,out double ux,out double uy,out double uz);
            double shift=frame.HeightShift;
            var shading=heights as IPlanetShadingHeightProvider;
            int samples=0;
            // SpherePoint と同じ式。格子の角度の差の正接は行と列ごとに 1 回だけ求める。
            PlanetCellKey key=frame.Key;
            double quadAngle=Math.PI*0.5*Math.Pow(2.0,-key.Level)/this.cellQuads;
            double half=this.cellQuads*0.5;
            frame.TangentU.TryToDouble(out double x0);frame.TangentV.TryToDouble(out double y0);
            for(int k=0;k<this.ring;k++){
                this.offsetU[k]=TangentOffset(x0,(k-1-half)*quadAngle);
                this.offsetV[k]=TangentOffset(y0,(k-1-half)*quadAngle);
            }
            Vector3Int fn=CubeSphere.Normal(key.Face);Vector3Int fu=CubeSphere.U(key.Face);Vector3Int fv=CubeSphere.V(key.Face);
            double p0x=fn.x+x0*fu.x+y0*fv.x,p0y=fn.y+x0*fu.y+y0*fv.y,p0z=fn.z+x0*fu.z+y0*fv.z;
            double l0=Math.Sqrt(p0x*p0x+p0y*p0y+p0z*p0z);
            for(int j=0;j<this.ring;j++){
                double oy=this.offsetV[j];
                for(int i=0;i<this.ring;i++){
                    int index=j*this.ring+i;
                    double ox=this.offsetU[i];
                    double ddx=ox*fu.x+oy*fv.x,ddy=ox*fu.y+oy*fv.y,ddz=ox*fu.z+oy*fv.z;
                    double qx=p0x+ddx,qy=p0y+ddy,qz=p0z+ddz;
                    double l=Math.Sqrt(qx*qx+qy*qy+qz*qz);
                    double scale=(2.0*(p0x*ddx+p0y*ddy+p0z*ddz)+(ddx*ddx+ddy*ddy+ddz*ddz))/(l*l0*(l0+l));
                    double rx=(ddx/l-p0x*scale)*radius,ry=(ddy/l-p0y*scale)*radius,rz=(ddz/l-p0z*scale)*radius;
                    double dx=qx/l,dy=qy/l,dz=qz/l;
                    double h=heights.SampleHeightMeters(dx,dy,dz,spacing);
                    samples++;
                    if(double.IsNaN(h)||double.IsInfinity(h)){return false;}
                    if(i>=1&&i<=this.side&&j>=1&&j<=this.side){
                        if(h<minimumHeight){minimumHeight=h;}
                        if(h>maximumHeight){maximumHeight=h;}
                    }
                    this.px[index]=rx+dx*h-ux*shift;this.py[index]=ry+dy*h-uy*shift;this.pz[index]=rz+dz*h-uz*shift;
                    this.nx[index]=dx;this.ny[index]=dy;this.nz[index]=dz;
                    if(shading!=null){
                        double s=shading.SampleShadingHeightMeters(dx,dy,dz,spacing);
                        samples++;
                        if(double.IsNaN(s)||double.IsInfinity(s)){return false;}
                        this.sx[index]=rx+dx*s;this.sy[index]=ry+dy*s;this.sz[index]=rz+dz*s;
                    }
                }
            }
            this.LastSamples=samples;
            double[] gx=this.px,gy=this.py,gz=this.pz;
            if(shading!=null){gx=this.sx;gy=this.sy;gz=this.sz;}
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue);
            Vector3 high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
            float uvScale=faceRange.z/this.cellQuads;
            for(int j=0;j<this.side;j++){
                for(int i=0;i<this.side;i++){
                    int index=(j+1)*this.ring+(i+1);
                    Vector3 position=new Vector3((float)this.px[index],(float)this.py[index],(float)this.pz[index]);
                    Vector3 normal=this.Normal(gx,gy,gz,i+1,j+1);
                    Vector2 uv=new Vector2(faceRange.x+i*uvScale,faceRange.y+j*uvScale);
                    vertices[offset+j*this.side+i]=new VirtualGeometryPackedVertex(position,normal,uv);
                    low=Vector3.Min(low,position);high=Vector3.Max(high,position);
                }
            }
            int grid=this.side*this.side;
            for(int edge=0;edge<4;edge++){
                for(int t=0;t<this.side;t++){
                    int i=t,j=t;
                    if(edge==0){j=0;}else if(edge==1){i=this.cellQuads;}else if(edge==2){j=this.cellQuads;}else{i=0;}
                    int index=(j+1)*this.ring+(i+1);
                    double depth=skirtDepth;
                    Vector3 position=new Vector3((float)(this.px[index]-this.nx[index]*depth),(float)(this.py[index]-this.ny[index]*depth),(float)(this.pz[index]-this.nz[index]*depth));
                    VirtualGeometryPackedVertex top=vertices[offset+j*this.side+i];
                    vertices[offset+grid+edge*this.side+t]=new VirtualGeometryPackedVertex(position,top.Normal,top.UV);
                    low=Vector3.Min(low,position);high=Vector3.Max(high,position);
                }
            }
            Vector3 middle=(low+high)*0.5f;
            float extent=((high-low)*0.5f).magnitude;
            if(float.IsNaN(extent)||float.IsInfinity(extent)){return false;}
            bounds=new Vector4(middle.x,middle.y,middle.z,extent);
            return true;
        }

        // 格子の (i, j)(外の 1 周を含む番号)の法線 = normalize(cross(dv, du))(GPU の生成と同じ向き)。
        private Vector3 Normal(double[] x,double[] y,double[] z,int i,int j){
            int right=j*this.ring+(i+1),left=j*this.ring+(i-1),up=(j+1)*this.ring+i,down=(j-1)*this.ring+i;
            double ax=x[right]-x[left],ay=y[right]-y[left],az=z[right]-z[left];
            double bx=x[up]-x[down],by=y[up]-y[down],bz=z[up]-z[down];
            // cross(dv, du)
            double cx=by*az-bz*ay,cy=bz*ax-bx*az,cz=bx*ay-by*ax;
            double length=Math.Sqrt(cx*cx+cy*cy+cz*cz);
            if(!(length>0)){return Vector3.up;}
            return new Vector3((float)(cx/length),(float)(cy/length),(float)(cz/length));
        }

        /// <summary>Cell の中心の方向の地表の高さ(帯域制限あり)。原点を持ち上げる高さの判定に使う。</summary>
        public static double CenterHeight(in PlanetCellFrame frame,IPlanetHeightProvider heights,double spacing){
            CenterDirection(in frame,out double x,out double y,out double z);
            return heights.SampleHeightMeters(x,y,z,spacing);
        }
    }
}
