using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Surface{
    /// <summary>Read-only geometry snapshot. Identity and generation are supplied and invalidated by its owner.</summary>
    public sealed class SolarMeshGroundSession:IDisposable{
        private MeshRadialGround ground;
        public SolarBody Body{get;}
        public string GeometryIdentity{get;}
        public long Generation{get;}
        public double ConservativeUpperBoundMeters{get;}
        public SolarMeshGroundSession(SolarBody body,string geometryIdentity,long generation,Double3[] normalizedVertices,int[] triangles,Double3 diameterScaleMeters){
            if(body!=SolarBody.Phobos&&body!=SolarBody.Deimos&&body!=SolarBody.Mimas)throw new ArgumentException("Unsupported body.",nameof(body));
            if(string.IsNullOrWhiteSpace(geometryIdentity))throw new ArgumentException("Geometry identity required.",nameof(geometryIdentity));
            if(generation<=0)throw new ArgumentOutOfRangeException(nameof(generation));
            if(normalizedVertices==null)throw new ArgumentNullException(nameof(normalizedVertices));
            if(triangles==null)throw new ArgumentNullException(nameof(triangles));
            if(!diameterScaleMeters.IsFinite||!(diameterScaleMeters.X>0)||!(diameterScaleMeters.Y>0)||!(diameterScaleMeters.Z>0))throw new ArgumentException("Invalid diameter scale.",nameof(diameterScaleMeters));
            var vertices=new Double3[normalizedVertices.Length];double x=0,y=0,z=0;
            for(int i=0;i<vertices.Length;i++){
                var v=normalizedVertices[i];
                vertices[i]=new Double3(v.X*diameterScaleMeters.X,v.Y*diameterScaleMeters.Y,v.Z*diameterScaleMeters.Z);
                if(!v.IsFinite||!vertices[i].IsFinite)throw new ArgumentException("Invalid vertex.",nameof(normalizedVertices));
                x=Math.Max(x,Math.Abs(vertices[i].X));y=Math.Max(y,Math.Abs(vertices[i].Y));z=Math.Max(z,Math.Abs(vertices[i].Z));
            }
            // Axis maxima provide an L1 bound of every triangle point; round both additions outward.
            double bound=Up(Up(x+y)+z);
            if(!(bound>0)||!double.IsFinite(bound))throw new ArgumentException("No finite upper bound.",nameof(normalizedVertices));
            this.ground=new MeshRadialGround(vertices,triangles);
            this.Body=body;this.GeometryIdentity=geometryIdentity;this.Generation=generation;this.ConservativeUpperBoundMeters=bound;
        }
        private static double Up(double value){
            if(!double.IsFinite(value))return double.PositiveInfinity;
            return value==0?double.Epsilon:BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(value)+1);
        }
        public MeshGroundResult Sample(string currentIdentity,long currentGeneration,Double3 direction,out double radiusMeters){
            radiusMeters=0;
            if(this.ground==null||currentGeneration!=this.Generation||!string.Equals(currentIdentity,this.GeometryIdentity,StringComparison.Ordinal))return MeshGroundResult.Unavailable;
            return this.ground.Sample(direction,out radiusMeters);
        }
        public void Dispose(){this.ground=null;}
    }
}
