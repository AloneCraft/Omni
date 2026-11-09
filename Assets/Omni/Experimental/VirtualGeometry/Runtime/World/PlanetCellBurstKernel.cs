using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>Logical原本は所有者に残し、数値Jobへ渡す有限成分だけを固定する。</summary>
    public struct PlanetCellBuildFrame{
        public double X0,Y0,Ux,Uy,Uz;public float HeightShift;public int Level;
        public Vector3Int FaceNormal,FaceU,FaceV;
        public static PlanetCellBuildFrame Capture(in PlanetCellFrame frame){
            if(!frame.TangentU.TryToDouble(out double x)||!frame.TangentV.TryToDouble(out double y)||!frame.Direction.X.TryToDouble(out double u)||!frame.Direction.Y.TryToDouble(out double v)||!frame.Direction.Z.TryToDouble(out double w))throw new ArgumentException("Finite cell frame unavailable");
            return new PlanetCellBuildFrame{X0=x,Y0=y,Ux=u,Uy=v,Uz=w,HeightShift=frame.HeightShift,Level=frame.Key.Level,FaceNormal=CubeSphere.Normal(frame.Key.Face),FaceU=CubeSphere.U(frame.Key.Face),FaceV=CubeSphere.V(frame.Key.Face)};
        }
    }
    public struct PlanetCellNativeResult{public Vector4 Bounds;public double MinimumHeight,MaximumHeight;public int Ok,IsBurst;}
    /// <summary>高さ配列からの計算専用。全Native領域は外側のleaseが所有する。</summary>
    public struct PlanetCellBurstKernel{
        public int cellQuads,side,ring;
        public NativeArray<double> px,py,pz,nx,ny,nz,sx,sy,sz,rx,ry,rz,heightScratch,shadingScratch,offsetU,offsetV;
        [ReadOnly]public NativeArray<PlanetHeightNoiseLayer> NoiseLayers;
        [ReadOnly]public NativeArray<PlanetHeightNoiseOctave> NoiseOctaves;
        public static readonly ProfilerMarker RingMarker=new ProfilerMarker("Omni.Terrain.Job.Ring");
        public static readonly ProfilerMarker AssembleMarker=new ProfilerMarker("Omni.Terrain.Job.Assemble");
        public static readonly ProfilerMarker DetailMarker=new ProfilerMarker("Omni.Terrain.Job.HeightDetail");
        public bool Build(in PlanetCellBuildFrame frame,double radius,bool hasShading,float skirtDepth,Vector4 faceRange,NativeArray<VirtualGeometryPackedVertex> vertices,out Vector4 bounds,out double min,out double max){
            bounds=default;min=double.PositiveInfinity;max=double.NegativeInfinity;
            for(int i=0;i<this.heightScratch.Length;i++){double h=this.heightScratch[i];if(double.IsNaN(h)||double.IsInfinity(h))return false;if(hasShading){double v=this.shadingScratch[i];if(double.IsNaN(v)||double.IsInfinity(v))return false;}}
            using(RingMarker.Auto())this.ComputeGrid(in frame,radius);
            if(this.NoiseLayers.Length>0){
                using(DetailMarker.Auto())for(int layerIndex=0;layerIndex<this.NoiseLayers.Length;layerIndex++){
                    var layer=this.NoiseLayers[layerIndex];
                    for(int i=0;i<this.heightScratch.Length;i++){
                        double x=this.nx[i]*layer.Radius,y=this.ny[i]*layer.Radius,z=this.nz[i]*layer.Radius,sum=0;
                        for(int k=layer.Start;k<layer.Start+layer.Count;k++){var octave=this.NoiseOctaves[k];sum+=octave.Amplitude*PlanetGradientNoise.Sample(x*octave.Inverse,y*octave.Inverse,z*octave.Inverse,octave.Seed);}
                        this.heightScratch[i]+=sum;if(hasShading&&layer.AffectsShading!=0)this.shadingScratch[i]+=sum;
                    }
                }
            }
            for(int i=0;i<this.heightScratch.Length;i++)if(!double.IsFinite(this.heightScratch[i])||hasShading&&!double.IsFinite(this.shadingScratch[i]))return false;
            using(AssembleMarker.Auto())return this.Assemble(in frame,hasShading,skirtDepth,faceRange,vertices,0,out bounds,out min,out max);
        }
        private void ComputeGrid(in PlanetCellBuildFrame frame,double radius){
            
            double x0=frame.X0,y0=frame.Y0;
            Vector3Int fn=frame.FaceNormal,fu=frame.FaceU,fv=frame.FaceV;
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
                    this.rx[index]=(ddx/l-p0x*scale)*radius;this.ry[index]=(ddy/l-p0y*scale)*radius;this.rz[index]=(ddz/l-p0z*scale)*radius;
                    this.nx[index]=qx/l;this.ny[index]=qy/l;this.nz[index]=qz/l;
                }
            }
        }

        private bool Assemble(in PlanetCellBuildFrame frame,bool hasShading,float skirtDepth,Vector4 faceRange,
            NativeArray<VirtualGeometryPackedVertex> vertices,int offset,out Vector4 bounds,out double minimumHeight,out double maximumHeight){
            bounds=default;minimumHeight=double.PositiveInfinity;maximumHeight=double.NegativeInfinity;
            double ux=frame.Ux,uy=frame.Uy,uz=frame.Uz;
            double shift=frame.HeightShift;
            for(int j=0;j<this.ring;j++){
                for(int i=0;i<this.ring;i++){
                    int index=j*this.ring+i;
                    double dx=this.nx[index],dy=this.ny[index],dz=this.nz[index];
                    double h=this.heightScratch[index];
                    if(i>=1&&i<=this.side&&j>=1&&j<=this.side){
                        if(h<minimumHeight){minimumHeight=h;}
                        if(h>maximumHeight){maximumHeight=h;}
                    }
                    this.px[index]=this.rx[index]+dx*h-ux*shift;this.py[index]=this.ry[index]+dy*h-uy*shift;this.pz[index]=this.rz[index]+dz*h-uz*shift;
                    if(hasShading){
                        double s=this.shadingScratch[index];
                        this.sx[index]=this.rx[index]+dx*s;this.sy[index]=this.ry[index]+dy*s;this.sz[index]=this.rz[index]+dz*s;
                    }
                }
            }
            NativeArray<double> gx=this.px,gy=this.py,gz=this.pz;
            if(hasShading){gx=this.sx;gy=this.sy;gz=this.sz;}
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
        private Vector3 Normal(NativeArray<double> x,NativeArray<double> y,NativeArray<double> z,int i,int j){
            int right=j*this.ring+(i+1),left=j*this.ring+(i-1),up=(j+1)*this.ring+i,down=(j-1)*this.ring+i;
            double ax=x[right]-x[left],ay=y[right]-y[left],az=z[right]-z[left];
            double bx=x[up]-x[down],by=y[up]-y[down],bz=z[up]-z[down];
            // cross(dv, du)
            double cx=by*az-bz*ay,cy=bz*ax-bx*az,cz=bx*ay-by*ax;
            double length=Math.Sqrt(cx*cx+cy*cy+cz*cz);
            if(!(length>0)){return Vector3.up;}
            return new Vector3((float)(cx/length),(float)(cy/length),(float)(cz/length));
        }

    }
    /// <summary>Burst経路。managed fallbackで実行された結果を計測から識別できる。</summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.High,CompileSynchronously=true)]
    public struct PlanetCellBurstJob:IJob{
        public PlanetCellBurstKernel Kernel;public PlanetCellBuildFrame Frame;public double Radius;public bool HasShading;public float Skirt;public Vector4 FaceRange;
        public NativeArray<VirtualGeometryPackedVertex> Vertices;public NativeArray<PlanetCellNativeResult> Result;
        [BurstDiscard]private static void MarkManaged(ref bool burst){burst=false;}
        public void Execute(){bool burst=true;MarkManaged(ref burst);bool ok=this.Kernel.Build(in this.Frame,this.Radius,this.HasShading,this.Skirt,this.FaceRange,this.Vertices,out var bounds,out double min,out double max);this.Result[0]=new PlanetCellNativeResult{Ok=ok?1:0,IsBurst=burst?1:0,Bounds=bounds,MinimumHeight=min,MaximumHeight=max};}
    }
    /// <summary>同じNative入出力でBurstだけを除いた対照。</summary>
    public struct PlanetCellManagedJob:IJob{
        public PlanetCellBurstJob Job;
        public void Execute(){this.Job.Execute();}
    }
}
