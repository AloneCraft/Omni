using System;
using Omni.Streaming;
using UnityEngine;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    /// <summary>
    /// 方向 → cube-sphere の面・Cell・格子の座標。Cell の格子点は面の上で等角(角度が格子の番号に比例)に並ぶ
    /// (<see cref="PlanetCellMeshBuilder.SpherePoint"/> と同じ規則)ので、方向の面座標の角度 atan(s)、atan(t) を [0, 1] に正規化して 2^level 倍する。
    /// </summary>
    public static class CubeGridMap{
        /// <summary>
        /// 単位方向 (x, y, z) が階層 level で入る Cell(面・格子 X・Y)と、Cell 内の格子座標 (gu, gv)(0〜cellQuads、格子点の位置を 1 つ 1 とする)。
        /// 面の境界の点はどちらの面になってもよい(同じ高さの点)。
        /// </summary>
        public static void FromDirection(double x,double y,double z,int level,int cellQuads,out int face,out uint cellX,out uint cellY,out double gu,out double gv){
            if(level<0||level>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            face=0;double best=double.NegativeInfinity;
            for(int f=0;f<CubeSphere.FaceCount;f++){
                Vector3Int n=CubeSphere.Normal(f);
                double d=x*n.x+y*n.y+z*n.z;
                if(d>best){best=d;face=f;}
            }
            Vector3Int fn=CubeSphere.Normal(face),fu=CubeSphere.U(face),fv=CubeSphere.V(face);
            double dn=x*fn.x+y*fn.y+z*fn.z;
            double s=(x*fu.x+y*fu.y+z*fu.z)/dn,t=(x*fv.x+y*fv.y+z*fv.z)/dn;
            double p=(Math.Atan(s)+Math.PI*0.25)/(Math.PI*0.5),q=(Math.Atan(t)+Math.PI*0.25)/(Math.PI*0.5);
            double count=Math.Pow(2.0,level);
            double fx=Math.Min(count-1,Math.Max(0,Math.Floor(p*count))),fy=Math.Min(count-1,Math.Max(0,Math.Floor(q*count)));
            cellX=(uint)fx;cellY=(uint)fy;
            gu=Math.Min(cellQuads,Math.Max(0,(p*count-fx)*cellQuads));
            gv=Math.Min(cellQuads,Math.Max(0,(q*count-fy)*cellQuads));
        }

        /// <summary>
        /// 方向の前側にある面(dot が正)を、近い順に order へ書いて、その数を返す。面の境界・隅の近くの点は、外周 1 周が隣の面へ張り出すので、
        /// 元の面の座標(面の外側へ延ばした値)でも引けるよう、全部の候補を順に試す。
        /// </summary>
        public static int FacesNearestFirst(double x,double y,double z,int[] order){
            if(order==null||order.Length<CubeSphere.FaceCount){throw new ArgumentException("order must hold FaceCount values.",nameof(order));}
            Span<double> dots=stackalloc double[CubeSphere.FaceCount];
            int count=0;
            for(int f=0;f<CubeSphere.FaceCount;f++){
                Vector3Int n=CubeSphere.Normal(f);
                double d=x*n.x+y*n.y+z*n.z;
                if(!(d>1e-9)){continue;}
                int at=count++;
                while(at>0&&dots[at-1]<d){dots[at]=dots[at-1];order[at]=order[at-1];at--;}
                dots[at]=d;order[at]=f;
            }
            return count;
        }

        /// <summary>
        /// 面 face・階層 level の Cell (cellX, cellY) の中の位置 (u, v)(Cell を 0〜1 とする。範囲の外も可: 隣の Cell、面の外側へ延ばした位置)の単位方向。
        /// <see cref="TryExtendedGrid"/> の逆(格子点が面の上で等角に並ぶ規則)。色のタイルを焼くときの画素の位置に使う。
        /// </summary>
        public static void DirectionFromCell(int face,int level,uint cellX,uint cellY,double u,double v,out double x,out double y,out double z){
            double count=Math.Pow(2.0,level);
            double p=(cellX+u)/count,q=(cellY+v)/count;
            double s=Math.Tan(-Math.PI*0.25+p*Math.PI*0.5),t=Math.Tan(-Math.PI*0.25+q*Math.PI*0.5);
            Vector3Int fn=CubeSphere.Normal(face),fu=CubeSphere.U(face),fv=CubeSphere.V(face);
            double dx=fn.x+s*fu.x+t*fv.x,dy=fn.y+s*fu.y+t*fv.y,dz=fn.z+s*fu.z+t*fv.z;
            double length=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            x=dx/length;y=dy/length;z=dz/length;
        }

        /// <summary>
        /// 方向を指定した面の座標で表した、面の隅からの格子の距離(格子の間隔の単位。階層 level の面全体で 0〜2^level·cellQuads)。
        /// 面の外側(面の境界の少し向こう)の点は範囲の外(負、または全体より大きい値)になる。その面から見て後ろ側の方向は false。
        /// </summary>
        public static bool TryExtendedGrid(double x,double y,double z,int face,int level,int cellQuads,out double gridU,out double gridV){
            gridU=gridV=0;
            Vector3Int fn=CubeSphere.Normal(face),fu=CubeSphere.U(face),fv=CubeSphere.V(face);
            double dn=x*fn.x+y*fn.y+z*fn.z;
            if(!(dn>1e-9)){return false;}
            double s=(x*fu.x+y*fu.y+z*fu.z)/dn,t=(x*fv.x+y*fv.y+z*fv.z)/dn;
            double p=(Math.Atan(s)+Math.PI*0.25)/(Math.PI*0.5),q=(Math.Atan(t)+Math.PI*0.25)/(Math.PI*0.5);
            double scale=Math.Pow(2.0,level)*cellQuads;
            gridU=p*scale;gridV=q*scale;
            return true;
        }
    }

    /// <summary>
    /// ストリーミングで確保した(<see cref="StreamedCellHeightSource.TryGetPinned"/>)階層 MaximumLevel の Cell の格子から、方向の高さを双三次補間で返す。
    /// 焼いた階層より細かい Cell を作る供給元として、<see cref="PlanetAmplifiedHeightProvider"/> の基(basis)に使う: 焼いた分解能までは実データ、その先は増幅ノイズ。
    /// 確保した格子の外(まだ届いていない・手放した)の方向は NaN を返し、Cell は作られない(偽の高さで埋めない)。
    /// 確保した格子は作られた後に変わらず、別 thread から読んでよい。補間は格子点で格子の値そのものになる。
    /// </summary>
    public sealed partial class StreamedPlanetHeightProvider:IThreadSafePlanetHeightProvider,IPlanetGpuHeightInputSource{
        private readonly StreamedCellHeightSource source;
        private readonly double maximumHeight;

        public StreamedPlanetHeightProvider(StreamedCellHeightSource source,double maximumAbsoluteHeightMeters){
            this.source=source??throw new ArgumentNullException(nameof(source));
            if(!(maximumAbsoluteHeightMeters>=0)||double.IsInfinity(maximumAbsoluteHeightMeters)){throw new ArgumentOutOfRangeException(nameof(maximumAbsoluteHeightMeters));}
            this.maximumHeight=maximumAbsoluteHeightMeters;
        }

        public double MaximumAbsoluteHeightMeters=>this.maximumHeight;

        [ThreadStatic] private static int[] s_FaceOrder;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>
            SampleGrids(this.source,this.source.Layer,this.source.MaximumLevel,unitX,unitY,unitZ);

        /// <summary>
        /// 階層 level の格子(lookup が持つもの)から、方向の高さを双三次補間で返す。どの格子も持っていなければ NaN。
        /// <see cref="StreamedPlanetHeightProvider"/> と <see cref="ResidentCellHeights"/> が同じ補間を使う。
        /// </summary>
        internal static double SampleGrids(ICellGridLookup lookup,uint layer,int level,double unitX,double unitY,double unitZ){
            int[] order=s_FaceOrder??=new int[CubeSphere.FaceCount];
            int faces=CubeGridMap.FacesNearestFirst(unitX,unitY,unitZ,order);
            // 近い面から順に、確保してある格子を探す。外周 1 周が隣の面へ張り出した点は、元の面の座標(面の外側へ延ばした値)で引ける。
            for(int i=0;i<faces;i++){
                if(TrySampleOnFace(lookup,layer,unitX,unitY,unitZ,order[i],level,out double height)){return height;}
            }
            return double.NaN;
        }

        private static bool TrySampleOnFace(ICellGridLookup lookup,uint layer,double unitX,double unitY,double unitZ,int face,int level,out double height){
            height=double.NaN;
            if(!CubeGridMap.TryExtendedGrid(unitX,unitY,unitZ,face,level,PlanetLayerSource.CellQuads,out double gridU,out double gridV)){return false;}
            int quads=PlanetLayerSource.CellQuads;
            long last=(1L<<level)-1;
            long x0=(long)Math.Floor(gridU/quads),y0=(long)Math.Floor(gridV/quads);
            if(x0<0){x0=0;}else if(x0>last){x0=last;}
            if(y0<0){y0=0;}else if(y0>last){y0=last;}
            // 主の Cell、その外周 1 周が届く隣の Cell の順に、確保してある格子を探す。
            for(int dy=0;dy<3;dy++){
                long cy=y0+(dy==0?0:(dy==1?-1:1));
                if(cy<0||cy>last){continue;}
                double gv=gridV-cy*quads;
                if(gv<-1||gv>quads+1){continue;}
                for(int dx=0;dx<3;dx++){
                    long cx=x0+(dx==0?0:(dx==1?-1:1));
                    if(cx<0||cx>last){continue;}
                    double gu=gridU-cx*quads;
                    if(gu<-1||gu>quads+1){continue;}
                    var key=new StreamKey(layer,face,level,(uint)cx,(uint)cy);
                    if(!lookup.TryGetGrid(in key,out CellHeightGrid grid)){continue;}
                    height=Interpolate(grid,gu,gv);
                    return true;
                }
            }
            return false;
        }

        // 格子点 (i, j)(0〜cellQuads)は、外の 1 周を含む配列では (i+1, j+1)。i、j は −1〜cellQuads+1 の外周も使える。
        // 双三次(Catmull-Rom)で補間する: 双一次だと格子点(焼いた分解能 = 1 quad)ごとに傾きが跳び、遠くの丘の陰影が四角いモザイクになる。
        // Catmull-Rom は格子点でその値を通り、傾きが連続する(隣の Cell とは外周の 1 周で同じ格子点を共有するので、境界でも連続する)。
        // 4×4 の参照が外周の外へ出る端(i0 が cellQuads 以上、または −1 以下)では、外周の端の値で止める。
        internal static double Interpolate(CellHeightGrid grid,double gu,double gv,bool shading=false){
            int quads=PlanetLayerSource.CellQuads;
            int side=grid.Side;
            int i0=(int)Math.Floor(gu),j0=(int)Math.Floor(gv);
            if(i0>quads){i0=quads;}
            if(j0>quads){j0=quads;}
            if(i0<-1){i0=-1;}
            if(j0<-1){j0=-1;}
            double fu=gu-i0,fv=gv-j0;
            double step=grid.Step;
            short[] values=shading&&grid.HasShading?grid.Shading:grid.Heights;
            Span<double> row=stackalloc double[4];
            for(int dj=0;dj<4;dj++){
                int jj=Math.Min(Math.Max(j0-1+dj,-1),quads+1)+1;
                double p0=values[jj*side+Math.Min(Math.Max(i0-1,-1),quads+1)+1]*step;
                double p1=values[jj*side+Math.Min(Math.Max(i0,-1),quads+1)+1]*step;
                double p2=values[jj*side+Math.Min(Math.Max(i0+1,-1),quads+1)+1]*step;
                double p3=values[jj*side+Math.Min(Math.Max(i0+2,-1),quads+1)+1]*step;
                row[dj]=CatmullRom(p0,p1,p2,p3,fu);
            }
            return CatmullRom(row[0],row[1],row[2],row[3],fv);
        }

        private static double CatmullRom(double p0,double p1,double p2,double p3,double t){
            double t2=t*t,t3=t2*t;
            return 0.5*((2*p1)+(-p0+p2)*t+(2*p0-5*p1+4*p2-p3)*t2+(-p0+3*p1-3*p2+p3)*t3);
        }
    }
}
