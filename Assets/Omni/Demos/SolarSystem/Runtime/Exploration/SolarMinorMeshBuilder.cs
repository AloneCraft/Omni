using System;
using System.Collections.Generic;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Omni.SolarSystem.Exploration{
    /// <summary>SolarSystem の選択小天体1件に限定し、推定地形から閉じた単位直径 mesh を作る。</summary>
    internal static class SolarMinorMeshBuilder{
        internal const int Subdivision=4,VertexCount=2562,TriangleCount=5120;
        /// <summary>Procedural minor のみを受け、生成した mesh の解放責任を呼出し側へ渡す。</summary>
        internal static Mesh Build(ExplorationTarget target){
            if(target==null||target.Id.IsEmpty||target.LegacyBody>=0||target.MinorRow<0||target.SurfaceEvidence!=SurfaceEvidence.Procedural||
                !(target.RadiusMeters>0)||double.IsInfinity(target.RadiusMeters))throw new ArgumentException("Expected a procedural minor target",nameof(target));
            var surface=new ProceduralRadialSurface(target.RadiusMeters,target.Id.Seed);
            double t=(1+Math.Sqrt(5))*.5;
            var directions=new List<Double3>(VertexCount){
                Unit(-1,t,0),Unit(1,t,0),Unit(-1,-t,0),Unit(1,-t,0),
                Unit(0,-1,t),Unit(0,1,t),Unit(0,-1,-t),Unit(0,1,-t),
                Unit(t,0,-1),Unit(t,0,1),Unit(-t,0,-1),Unit(-t,0,1)};
            var faces=new List<int>{0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1};
            for(int level=0;level<Subdivision;level++){
                var next=new List<int>(faces.Count*4);var edges=new Dictionary<ulong,int>();
                int Mid(int a,int b){
                    uint lo=(uint)Math.Min(a,b),hi=(uint)Math.Max(a,b);ulong key=((ulong)lo<<32)|hi;
                    if(edges.TryGetValue(key,out int found))return found;
                    Double3 sum=directions[a]+directions[b];int index=directions.Count;
                    directions.Add(Unit(sum.X,sum.Y,sum.Z));edges.Add(key,index);return index;
                }
                for(int i=0;i<faces.Count;i+=3){
                    int a=faces[i],b=faces[i+1],c=faces[i+2],ab=Mid(a,b),bc=Mid(b,c),ca=Mid(c,a);
                    next.AddRange(new[]{a,ab,ca,b,bc,ab,c,ca,bc,ab,bc,ca});
                }
                faces=next;
            }
            if(directions.Count!=VertexCount||faces.Count!=TriangleCount*3)throw new InvalidOperationException("Unexpected mesh budget");
            var vertices=new Vector3[VertexCount];var normals=new Vector3[VertexCount];var sums=new Double3[VertexCount];
            double minX=double.PositiveInfinity,minY=minX,minZ=minX,maxX=double.NegativeInfinity,maxY=maxX,maxZ=maxX;
            for(int i=0;i<vertices.Length;i++){
                Double3 d=directions[i];double radial=surface.RadiusAt(d.X,d.Y,d.Z);
                double scale=(radial/target.RadiusMeters)*.5;
                if(!(scale>0)||!double.IsFinite(scale))throw new ArithmeticException("Non-finite procedural radius");
                var v=new Vector3((float)(d.X*scale),(float)(d.Y*scale),(float)(d.Z*scale));
                if(!Finite(v))throw new ArithmeticException("Non-finite vertex");vertices[i]=v;
                minX=Math.Min(minX,v.x);minY=Math.Min(minY,v.y);minZ=Math.Min(minZ,v.z);
                maxX=Math.Max(maxX,v.x);maxY=Math.Max(maxY,v.y);maxZ=Math.Max(maxZ,v.z);
            }
            for(int i=0;i<faces.Count;i+=3){
                int a=faces[i],b=faces[i+1],c=faces[i+2];Double3 va=AsDouble(vertices[a]),vb=AsDouble(vertices[b]),vc=AsDouble(vertices[c]);
                Double3 n=Double3.Cross(vb-va,vc-va);
                if(!n.IsFinite||!(n.Length>0)||!(Double3.Dot(n,va+vb+vc)>0))throw new ArithmeticException("Invalid face winding or area");
                sums[a]+=n;sums[b]+=n;sums[c]+=n;
            }
            for(int i=0;i<normals.Length;i++){
                Double3 n=sums[i].Normalized;
                if(!n.IsFinite||!(n.Length>0)||!(Double3.Dot(n,AsDouble(vertices[i]))>0))throw new ArithmeticException("Invalid outward normal");
                normals[i]=new Vector3((float)n.X,(float)n.Y,(float)n.Z);
                if(!Finite(normals[i]))throw new ArithmeticException("Non-finite normal");
            }
            var center=new Vector3((float)((minX+maxX)*.5),(float)((minY+maxY)*.5),(float)((minZ+maxZ)*.5));
            // float の bounds 丸めで境界頂点が外れないよう単位 mesh で小さな余裕を持たせる。
            const float padding=0.000002f;
            var size=new Vector3((float)(maxX-minX)+padding,(float)(maxY-minY)+padding,(float)(maxZ-minZ)+padding);
            if(!Finite(center)||!Finite(size)||!(size.x>0&&size.y>0&&size.z>0))throw new ArithmeticException("Invalid mesh bounds");
            Mesh mesh=null;
            try{
                mesh=new Mesh{name="Solar procedural minor "+target.Id.Value};
                mesh.vertices=vertices;mesh.normals=normals;mesh.triangles=faces.ToArray();mesh.bounds=new Bounds(center,size);
                return mesh;
            }catch{
                if(mesh!=null){if(Application.isPlaying)Object.Destroy(mesh);else Object.DestroyImmediate(mesh);}
                throw;
            }
        }
        private static Double3 Unit(double x,double y,double z){
            var value=new Double3(x,y,z);double length=value.Length;
            if(!value.IsFinite||!(length>0)||double.IsInfinity(length))throw new ArithmeticException("Invalid direction");
            return value*(1.0/length);
        }
        private static Double3 AsDouble(Vector3 v)=>new Double3(v.x,v.y,v.z);
        private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
    }
}
