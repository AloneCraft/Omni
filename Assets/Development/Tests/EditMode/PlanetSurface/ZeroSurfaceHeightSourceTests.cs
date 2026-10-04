using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>標高 0 の正本（ZeroSurfaceHeightSource）で作ったパッチは、半径の球の上にあり、頂点の法線が天体の局所の方向と一致します。</summary>
    public sealed class ZeroSurfaceHeightSourceTests{
        [Test]
        public void SampleHeight_全ての方向で0(){
            var source=ZeroSurfaceHeightSource.Instance;
            Assert.That(source.MaximumAbsoluteHeightMeters,Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(1,0,0),Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(0,-1,0),Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(0.6,0.0,0.8),Is.EqualTo(0.0));
        }

        [TestCase(0,0,0,0)]
        [TestCase(2,10,300,700)]
        [TestCase(4,20,500000,500000)]
        public void Patch_頂点は半径の球の上で法線は方向そのもの(int face,int level,int x,int y){
            const double radius=1737400;
            var builder=new SurfacePatchBuilder(new SurfaceTileKey(face,level,x,y),radius,16,ZeroSurfaceHeightSource.Instance);
            while(builder.Step()){}
            Mesh mesh=builder.CreateMesh();
            try{
                Vector3[] vertices=mesh.vertices,normals=mesh.normals;
                // 縁の下に垂らすスカートを除いた、表面の (16 + 1)² 頂点。
                for(int i=0;i<17*17;i++){
                    SurfaceVector position=builder.Origin+new SurfaceVector(vertices[i].x,vertices[i].y,vertices[i].z);
                    // パッチの中心からの差（float）で持つので、細かい階層ほど半径との差が小さくなります。
                    double tolerance=level>=20?1e-3:radius*1e-6;
                    Assert.That(position.Length,Is.EqualTo(radius).Within(tolerance),$"vertex {i}");
                    SurfaceVector direction=position.Normalized;
                    Vector3 expected=new Vector3((float)direction.X,(float)direction.Y,(float)direction.Z);
                    Assert.That(Vector3.Angle(normals[i],expected),Is.LessThan(0.01f),$"normal {i}");
                }
            }finally{Object.DestroyImmediate(mesh);}
        }
    }
}
