using System;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 描画と同じfloat頂点・三角形から、指定方向の地表高を求める。全帯域の高さ場の直接評価を接地の代用にしない。
    /// Moon/OldMoon の視点と、手続きメッシュproducerの接地問い合わせで使用する。
    /// </summary>
    public static class PlanetMeshSurfaceSampler{
        public static bool TrySample(in PlanetCellFrame frame,double radius,int quads,IPlanetHeightProvider provider,
            ReadOnlySpan<double> ringHeights,in LogicalVector3 point,out double height,double spacingMeters=double.NaN){
            height=0;
            if(quads<1||!(radius>0)||!point.X.TryToDouble(out double px)||!point.Y.TryToDouble(out double py)||!point.Z.TryToDouble(out double pz)){return false;}
            double length=Math.Sqrt(px*px+py*py+pz*pz);
            if(!(length>0)){return false;}
            double nx=px/length,ny=py/length,nz=pz/length;
            Vector3Int face=CubeSphere.Normal(frame.Key.Face),u=CubeSphere.U(frame.Key.Face),v=CubeSphere.V(frame.Key.Face);
            double normal=nx*face.x+ny*face.y+nz*face.z;
            if(!(normal>0)){return false;}
            double tu=(nx*u.x+ny*u.y+nz*u.z)/normal,tv=(nx*v.x+ny*v.y+nz*v.z)/normal;
            frame.TangentU.TryToDouble(out double originU);frame.TangentV.TryToDouble(out double originV);
            double angle=Math.PI*0.5*Math.Pow(2,-frame.Key.Level)/quads;
            double gx=quads*0.5+Math.Atan((tu-originU)/(1+tu*originU))/angle;
            double gy=quads*0.5+Math.Atan((tv-originV)/(1+tv*originV))/angle;
            const double tolerance=1e-4;
            if(gx< -tolerance||gx>quads+tolerance||gy< -tolerance||gy>quads+tolerance){return false;}
            int ix=Math.Max(0,Math.Min(quads-1,(int)Math.Floor(gx))),iy=Math.Max(0,Math.Min(quads-1,(int)Math.Floor(gy)));
            if(!LogicalVector3.TrySubtract(frame.Origin,in point,out LogicalVector3 delta)||
                !delta.X.TryToDouble(out double ox)||!delta.Y.TryToDouble(out double oy)||!delta.Z.TryToDouble(out double oz)){return false;}
            var offset=new PlanetDouble3(ox,oy,oz);var direction=new PlanetDouble3(nx,ny,nz);
            double spacing=double.IsNaN(spacingMeters)?radius*angle:spacingMeters;
            if(!TryVertex(in frame,radius,quads,provider,ringHeights,ix,iy,spacing,out PlanetDouble3 a)||
                !TryVertex(in frame,radius,quads,provider,ringHeights,ix+1,iy,spacing,out PlanetDouble3 b)||
                !TryVertex(in frame,radius,quads,provider,ringHeights,ix,iy+1,spacing,out PlanetDouble3 c)||
                !TryVertex(in frame,radius,quads,provider,ringHeights,ix+1,iy+1,spacing,out PlanetDouble3 d)){return false;}
            // 描画のindex (a,c,b)/(b,c,d) と同じ対角線。交差点の内包を実三角形で確認する。
            if(TryIntersection(a+offset,c+offset,b+offset,direction,out double distance)||
                TryIntersection(b+offset,c+offset,d+offset,direction,out distance)){
                height=distance+(length-radius);return double.IsFinite(height);
            }
            return false;
        }

        private static bool TryVertex(in PlanetCellFrame frame,double radius,int quads,IPlanetHeightProvider provider,
            ReadOnlySpan<double> ring,int x,int y,double spacing,out PlanetDouble3 result){
            result=default;
            PlanetCellMeshBuilder.SpherePoint(in frame,quads,radius,x,y,out double rx,out double ry,out double rz,out double nx,out double ny,out double nz);
            double h=ring.Length>0?ring[(y+1)*(quads+3)+x+1]:provider.SampleHeightMeters(nx,ny,nz,spacing);
            if(!double.IsFinite(h)){return false;}
            PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);
            // GPUへ渡る値と同じ箇所でfloatへ丸め、Logical原点との差はdoubleのまま保持する。
            result=new PlanetDouble3((float)(rx+nx*h-ux*frame.HeightShift),(float)(ry+ny*h-uy*frame.HeightShift),(float)(rz+nz*h-uz*frame.HeightShift));
            return true;
        }

        private static bool TryIntersection(PlanetDouble3 a,PlanetDouble3 b,PlanetDouble3 c,PlanetDouble3 direction,out double distance){
            distance=0;
            PlanetDouble3 ab=b-a,ac=c-a,n=PlanetDouble3.Cross(ab,ac);
            double denominator=PlanetDouble3.Dot(n,direction);
            if(Math.Abs(denominator)<1e-30){return false;}
            distance=PlanetDouble3.Dot(n,a)/denominator;
            PlanetDouble3 p=direction*distance-a;
            double d00=PlanetDouble3.Dot(ab,ab),d01=PlanetDouble3.Dot(ab,ac),d11=PlanetDouble3.Dot(ac,ac);
            double d20=PlanetDouble3.Dot(p,ab),d21=PlanetDouble3.Dot(p,ac),det=d00*d11-d01*d01;
            if(!(det>0)){return false;}
            double u=(d11*d20-d01*d21)/det,v=(d00*d21-d01*d20)/det;
            return u>= -1e-5&&v>= -1e-5&&u+v<=1.00001;
        }
    }
}
