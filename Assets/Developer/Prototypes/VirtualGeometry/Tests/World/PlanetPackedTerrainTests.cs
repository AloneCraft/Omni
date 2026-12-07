using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>位置量子化・八面体法線・補助flagの外部形式と誤差の検査。</summary>
    public sealed class PlanetPackedTerrainTests{
        [Test]
        public void ScalarWordAbiHasTheDocumentedTwelveByteFixedVector(){
            Assert.That(Marshal.SizeOf<PlanetPackedTerrainVertex>(),Is.EqualTo(12));Assert.That(Marshal.OffsetOf<PlanetPackedTerrainVertex>(nameof(PlanetPackedTerrainVertex.C)).ToInt32(),Is.EqualTo(8));Assert.That(Marshal.SizeOf<PlanetPackedTerrainBounds>(),Is.EqualTo(32));
            var bounds=new PlanetPackedTerrainBounds{Extent=new Vector4(1,1,1,0)};
            Assert.That(PlanetPackedTerrainCodec.TryPack(new Vector3(.5f,0,1),Vector3.forward,in bounds,0x5a3c,out var packed),Is.True);
            Assert.That(packed.A,Is.EqualTo(0x00008000u));Assert.That(packed.B,Is.EqualTo(0x8000ffffu));Assert.That(packed.C,Is.EqualTo(0x5a3c8000u));Assert.That(packed.Flags,Is.EqualTo(0x5a3c));
        }
        [TestCase(.001f)] [TestCase(1f)] [TestCase(1000f)]
        public void RandomPositionsAndNormalsRemainWithinTheQuantizationAndAngularLimits(float scale){
            var bounds=new PlanetPackedTerrainBounds{Minimum=new Vector4(-scale,-2*scale,-3*scale,0),Extent=new Vector4(2*scale,4*scale,6*scale,0)};
            var random=new System.Random(21937);double worstPosition=0,worstAngle=0;
            for(int i=0;i<10000;i++){
                Vector3 p=new Vector3((float)((random.NextDouble()*2-1)*scale),(float)((random.NextDouble()*4-2)*scale),(float)((random.NextDouble()*6-3)*scale));
                Vector3 n=new Vector3((float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1));
                Assert.That(PlanetPackedTerrainCodec.TryPack(p,n,in bounds,(ushort)i,out var packed),Is.True);Assert.That(PlanetPackedTerrainCodec.TryUnpack(in packed,in bounds,out var decoded,out var normal),Is.True);Assert.That(packed.Flags,Is.EqualTo(i));
                worstPosition=Math.Max(worstPosition,Distance(p,decoded));worstAngle=Math.Max(worstAngle,Angle(n,normal));
            }
            double quantization=Math.Sqrt(56)*scale/(2*65535),floatRoundMargin=8*1.1920928955078125e-7*scale;
            Console.WriteLine("packed scale="+scale.ToString("R")+" samples=10000 maximumPositionErrorMeters="+worstPosition.ToString("R")+" quantizationPlusFloatMargin="+(quantization+floatRoundMargin).ToString("R")+" maximumNormalAngleDegrees="+worstAngle.ToString("R"));
            Assert.That(worstPosition,Is.LessThanOrEqualTo(quantization+floatRoundMargin));Assert.That(worstAngle,Is.LessThan(.1));
        }
        [Test]
        public void PolesFoldEdgesAndAllOctantsDecodeToFiniteUnitNormals(){
            var bounds=new PlanetPackedTerrainBounds();double worst=0;int count=0;
            for(int x=-16;x<=16;x++){for(int y=-16;y<=16;y++){for(int z=-16;z<=16;z+=8){
                if(x==0&&y==0&&z==0){continue;}Vector3 n=new Vector3(x,y,z);
                Assert.That(PlanetPackedTerrainCodec.TryPack(Vector3.zero,n,in bounds,ushort.MaxValue,out var packed),Is.True);Assert.That(PlanetPackedTerrainCodec.TryUnpack(in packed,in bounds,out var p,out var normal),Is.True);
                Assert.That(p,Is.EqualTo(Vector3.zero));Assert.That((double)normal.x*normal.x+(double)normal.y*normal.y+(double)normal.z*normal.z,Is.EqualTo(1).Within(4e-7));
                worst=Math.Max(worst,Angle(n,normal));count++;
            }}}
            Console.WriteLine("octahedral edge samples="+count+" maxAngleDegrees="+worst.ToString("R"));Assert.That(worst,Is.LessThan(.1));
        }
        [Test]
        public void ZeroExtentAxesAndBoundaryEndpointsKeepTheirExactConstants(){
            var bounds=new PlanetPackedTerrainBounds{Minimum=new Vector4(17,-4,23,0),Extent=new Vector4(0,8,0,0)};
            foreach(float y in new[]{-4f,0f,4f}){
                Assert.That(PlanetPackedTerrainCodec.TryPack(new Vector3(17,y,23),Vector3.down,in bounds,0,out var packed),Is.True);Assert.That(PlanetPackedTerrainCodec.TryUnpack(in packed,in bounds,out var decoded,out _),Is.True);Assert.That(decoded.x,Is.EqualTo(17));Assert.That(decoded.z,Is.EqualTo(23));Assert.That(decoded.y,Is.EqualTo(y).Within(8.0/65535));
            }
        }
        [Test]
        public void InvalidInputsAreRejectedInsteadOfClampingAnInvalidSurface(){
            var bounds=new PlanetPackedTerrainBounds{Extent=new Vector4(1,1,1,0)};
            foreach(var p in new[]{new Vector3(-.001f,0,0),new Vector3(1.001f,0,0),new Vector3(float.NaN,0,0),new Vector3(0,float.PositiveInfinity,0)}){Assert.That(PlanetPackedTerrainCodec.TryPack(p,Vector3.up,in bounds,0,out _),Is.False);}
            foreach(var n in new[]{Vector3.zero,new Vector3(float.NaN,0,0),new Vector3(0,float.NegativeInfinity,0)}){Assert.That(PlanetPackedTerrainCodec.TryPack(Vector3.zero,n,in bounds,0,out _),Is.False);}
            foreach(var invalid in new[]{new PlanetPackedTerrainBounds{Extent=new Vector4(-1,1,1,0)},new PlanetPackedTerrainBounds{Minimum=new Vector4(float.MaxValue,0,0,0),Extent=new Vector4(float.MaxValue,1,1,0)},new PlanetPackedTerrainBounds{Extent=new Vector4(1,1,1,1)}}){
                Assert.That(PlanetPackedTerrainCodec.TryPack(Vector3.zero,Vector3.up,in invalid,0,out _),Is.False);var packed=default(PlanetPackedTerrainVertex);Assert.That(PlanetPackedTerrainCodec.TryUnpack(in packed,in invalid,out _,out _),Is.False);
            }
        }
        public static double Distance(Vector3 a,Vector3 b){double x=(double)a.x-b.x,y=(double)a.y-b.y,z=(double)a.z-b.z;return Math.Sqrt(x*x+y*y+z*z);}
        public static double Angle(Vector3 a,Vector3 b){double x=(double)a.y*b.z-(double)a.z*b.y,y=(double)a.z*b.x-(double)a.x*b.z,z=(double)a.x*b.y-(double)a.y*b.x;double cross=Math.Sqrt(x*x+y*y+z*z),dot=(double)a.x*b.x+(double)a.y*b.y+(double)a.z*b.z;return Math.Atan2(cross,dot)*180/Math.PI;}
    }
}
