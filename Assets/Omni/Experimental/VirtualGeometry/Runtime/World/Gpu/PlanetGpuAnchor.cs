using System;
using System.Runtime.InteropServices;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>G2の精度検証用アンカー。sphere原点をLogicalでcamera相対にし、子以下の差だけをfloatで求める。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuAnchor{
        public const int Stride=64;
        public const int MaximumDescendantDepth=10;
        /// <summary>Logicalとの誤差比較が済んだ上限。以深は従来どおりCell自身をanchorにして相対差を作らない。</summary>
        internal static PlanetCellKey SharedKey(in PlanetCellKey cell){
            var key=cell;int level=cell.Level>74?cell.Level:Math.Max(0,cell.Level-MaximumDescendantDepth);
            while(key.Level>level){key=key.Parent();}return key;
        }
        public PlanetGpuKey Key;
        public Vector4 TangentRadiusAngle;
        public Vector4 FromCamera;
        public static bool TryCreate(in PlanetCellFrame frame,float radius,in LogicalVector3 camera,out PlanetGpuAnchor anchor){
            anchor=default;
            if(!(radius>0)||float.IsInfinity(radius)||frame.Key.Level>94||!frame.TangentU.TryToFloat(out float u)||!frame.TangentV.TryToFloat(out float v)||
                !LogicalVector3.TrySubtract(in frame.SphereOrigin,in camera,out var relative)||!relative.TryToFloat3(out var eye)){return false;}
            anchor=new PlanetGpuAnchor{Key=PlanetGpuKey.FromKey(frame.Key),TangentRadiusAngle=new Vector4(u,v,radius,(MathF.PI*.5f)*MathF.Pow(2,-frame.Key.Level)),FromCamera=new Vector4(eye.x,eye.y,eye.z,0)};
            return true;
        }
        public bool TryCenter(PlanetGpuKey child,out Vector3 sphereOffset,out Vector3 direction,out Vector3 fromCamera){
            sphereOffset=default;direction=default;fromCamera=default;
            if(!Key.Contains(child)||child.Level>94||child.Level-Key.Level>MaximumDescendantDepth){return false;}
            int depth=child.Level-Key.Level;uint mask=(1u<<depth)-1u;float scale=MathF.Pow(2,-depth);
            float du=((child.X0&mask)+.5f)*scale-.5f,dv=((child.Y0&mask)+.5f)*scale-.5f;
            float u=TangentRadiusAngle.x,v=TangentRadiusAngle.y,radius=TangentRadiusAngle.z,angle=TangentRadiusAngle.w;
            float tu=MathF.Tan(du*angle),tv=MathF.Tan(dv*angle);
            float dx=tu*(1+u*u)/(1-u*tu),dy=tv*(1+v*v)/(1-v*tv);
            Vector3 n=CubeSphere.Normal(Key.Face),axisU=CubeSphere.U(Key.Face),axisV=CubeSphere.V(Key.Face);
            Vector3 p0=n+u*axisU+v*axisV,delta=dx*axisU+dy*axisV,q=p0+delta;
            float length0=MathF.Sqrt(Vector3.Dot(p0,p0)),length=MathF.Sqrt(Vector3.Dot(q,q));
            float correction=(2*Vector3.Dot(p0,delta)+Vector3.Dot(delta,delta))/(length*length0*(length0+length));
            sphereOffset=(delta/length-p0*correction)*radius;direction=q/length;
            fromCamera=new Vector3(FromCamera.x,FromCamera.y,FromCamera.z)+sphereOffset;
            return Finite(sphereOffset)&&Finite(direction)&&Finite(fromCamera);
        }
        private static bool Finite(Vector3 value)=>!float.IsNaN(value.x)&&!float.IsInfinity(value.x)&&!float.IsNaN(value.y)&&!float.IsInfinity(value.y)&&!float.IsNaN(value.z)&&!float.IsInfinity(value.z);
    }
}
