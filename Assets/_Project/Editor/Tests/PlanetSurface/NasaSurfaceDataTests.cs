using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月の採用済みNASA実データと、表示に渡す倍精度契約を検査します。</summary>
    public sealed class NasaSurfaceDataTests{
        [Test]
        public void CommonDefinitionDefaults_DoNotEmbedMoonIdentityRadiusOrDataShape(){
            var definition=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();
            try{
                Assert.That(definition.BodyId,Is.EqualTo("Body"));
                Assert.That(definition.RadiusMeters,Is.EqualTo(1));
                Assert.That(definition.HeightWidth,Is.EqualTo(0));
                Assert.That(definition.HeightHeight,Is.EqualTo(0));
                Assert.That(definition.Generation.Seed,Is.EqualTo(1));
            }finally{UnityEngine.Object.DestroyImmediate(definition);}
        }

        [Test]
        public void AdoptedLolaData_PreservesStratifiedSourceSamples(){
            const int width=5760,height=2880;
            string path=Path.Combine(Application.dataPath,
                "Scenes/Demo/Earth to Moon/SurfaceTrial/Data/lola-5760x2880-meters.bytes");
            Assert.That(File.Exists(path),Is.True,"基礎標高を取得してから実行してください。");
            var values=new float[width*height];
            using(var reader=new BinaryReader(File.OpenRead(path))){
                Assert.That(reader.BaseStream.Length,Is.EqualTo((long)values.Length*4));
                for(int i=0;i<values.Length;i++){values[i]=reader.ReadSingle();}
            }
            var basis=new SphericalHeightGrid(values,width,height);
            var source=new ConstrainedSurfaceEvaluator(basis,1737400,new SurfaceGenerationSettings());
            double maximum=0;
            int count=0;
            // 両極寄りの実サンプルと、全球に分散した4096点以上を検査します。
            for(int y=0;y<height;y+=43){
                for(int x=0;x<width;x+=83){
                    var d=basis.SampleDirection(x,y);
                    maximum=Math.Max(maximum,Math.Abs(source.SampleHeightMeters(d,0)-values[y*width+x]));
                    count++;
                }
            }
            TestContext.WriteLine($"NASA LOLA: tested={count}, max anchor error={maximum:R} m; entire file dimension verified");
            Assert.That(count,Is.GreaterThanOrEqualTo(4096));
            Assert.That(maximum,Is.LessThanOrEqualTo(0.001));
        }

        [Test]
        public void DoublePatchCoordinates_PreserveCentimetersAtPlanetRadius(){
            const double radius=1737400;
            var origin=SurfaceGeometry.CubeDirection(0,0.31,0.17)*radius;
            var next=SurfaceGeometry.CubeDirection(0,0.31+0.01/radius,0.17)*radius;
            var delta=next-origin;
            var gpu=new Vector3((float)delta.X,(float)delta.Y,(float)delta.Z);
            Assert.That(gpu.magnitude,Is.GreaterThan(0.008));
            Assert.That(Math.Abs(gpu.magnitude-delta.Length),Is.LessThan(1e-8));
        }

        [Test]
        public void CubeFaceBorders_UseIdenticalDoublePositions(){
            for(int i=0;i<=64;i++){
                double t=-1+2.0*i/64;
                var a=SurfaceGeometry.CubeDirection(0,1,t);
                var b=SurfaceGeometry.CubeDirection(2,1,t);
                Assert.That((a-b).Length,Is.EqualTo(0));
                a=SurfaceGeometry.CubeDirection(0,t,1);
                b=SurfaceGeometry.CubeDirection(4,t,1);
                Assert.That((a-b).Length,Is.EqualTo(0));
            }
        }

        [Test]
        public void Profiles_ChangeBudgetsAndNotGenerationIdentity(){
            var desktop=SurfaceQualityProfile.Windows();var web=SurfaceQualityProfile.WebGpu();
            desktop.Validate();web.Validate();
            Assert.That(desktop.MinimumMeshSpacingMeters,Is.EqualTo(0.25));
            Assert.That(web.MinimumMeshSpacingMeters,Is.EqualTo(0.5));
            Assert.That(desktop.MaximumVisiblePatches,Is.EqualTo(2048));
            Assert.That(web.MaximumVisiblePatches,Is.EqualTo(512));
            Assert.That(web.CpuBudgetBytes,Is.EqualTo(128L*1024*1024));
            var region=new SurfaceTileKey(0,12,1,2);
            var first=new SurfaceDerivedKey("data","parameters",10,1,region,128,0);
            Assert.That(first,Is.EqualTo(new SurfaceDerivedKey("data","parameters",10,1,region,128,0)));
            Assert.That(first,Is.Not.EqualTo(new SurfaceDerivedKey("data","changed",10,1,region,128,0)));
            Assert.That(first,Is.Not.EqualTo(new SurfaceDerivedKey("data","parameters",10,2,region,128,0)));
        }
    }
}
