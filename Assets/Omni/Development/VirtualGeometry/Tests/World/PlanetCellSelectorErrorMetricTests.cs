using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>誤差の定義 E1(QuadSize)と E2(ProjectedArea)の約束(DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md §3.2)。</summary>
    public sealed class PlanetCellSelectorErrorMetricTests{
        private const float Radius=1737400f;
        private const float Height=11000f;
        private const float ProjectionScale=691.6f;
        private const int Width=1280,ScreenHeight=720;

        private sealed class Residency:IPlanetCellResidency{
            public PlanetCellSelector Selector;
            public bool IsReady(in PlanetCellKey key){return true;}
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
                offset=default;
                radius=this.Selector.QuadArc(key.Level)*PlanetLayerSource.CellQuads*0.75f+this.Selector.SkirtDepth(key.Level);
                return true;
            }
        }

        private static PlanetSelectionView View(float altitude,float pitch,out Quaternion rotation){
            rotation=Quaternion.Euler(pitch,0f,0f);
            float fov=2f*Mathf.Atan(ScreenHeight*0.5f/ProjectionScale)*Mathf.Rad2Deg;
            Matrix4x4 projection=Matrix4x4.Perspective(fov,(float)Width/ScreenHeight,0.03f,1e8f);
            Matrix4x4 worldToCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
            Plane[] planes=GeometryUtility.CalculateFrustumPlanes(projection*worldToCamera);
            Assert.That(LogicalVector3.TryFromFloat3(Vector3.zero,out LogicalVector3 zero),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(altitude,out LogicalScalar height),Is.True);
            Assert.That(LogicalScalar.TryAdd(in radius,in height,out LogicalScalar y),Is.True);
            return new PlanetSelectionView(new LogicalVector3(zero.X,y,zero.Z),in radius,Matrix4x4.identity,Vector3.zero,1f,planes,ProjectionScale,0.03f,false,true);
        }

        private static List<PlanetCellKey> Select(PlanetErrorMetric metric,float minimumSine,float target,float altitude,float pitch,out Quaternion rotation){
            var selector=new PlanetCellSelector(Radius,Height,PlanetLayerSource.CellQuads,30,2f){TargetPixels=target,ErrorMetric=metric,MinimumGrazingSine=minimumSine};
            var residency=new Residency{Selector=selector};
            PlanetSelectionView view=View(altitude,pitch,out rotation);
            var output=new List<PlanetCellKey>();
            HashSet<PlanetCellKey> history=new HashSet<PlanetCellKey>(),scratch=new HashSet<PlanetCellKey>();
            for(int frame=0;frame<3;frame++){
                selector.Select(in view,residency,history,output,scratch);
                (history,scratch)=(scratch,history);
            }
            return output;
        }

        [Test]
        public void ProjectedArea_WithTheSineFixedAtOne_IsTheSameSelectionAsQuadSize(){
            List<PlanetCellKey> quad=Select(PlanetErrorMetric.QuadSize,0.1f,2f,1.7f,8f,out _);
            List<PlanetCellKey> area=Select(PlanetErrorMetric.ProjectedArea,1f,2f,1.7f,8f,out _);
            Assert.That(area,Is.EquivalentTo(quad),"正弦の下限 1 は縮めない");
        }

        [Test]
        public void ProjectedArea_SelectsFewerCellsWhenLookingAlongTheGround_AndTheSameWhenLookingDown(){
            int quadGrazing=Select(PlanetErrorMetric.QuadSize,0.1f,2f,1.7f,8f,out _).Count;
            int areaGrazing=Select(PlanetErrorMetric.ProjectedArea,0.1f,2f,1.7f,8f,out _).Count;
            Assert.That(areaGrazing,Is.LessThan(quadGrazing/2),"斜めに見る地面では大きく減る(試算: 1,376 → 314)");
            int quadDown=Select(PlanetErrorMetric.QuadSize,0.1f,2f,1.7f,85f,out _).Count;
            int areaDown=Select(PlanetErrorMetric.ProjectedArea,0.1f,2f,1.7f,85f,out _).Count;
            // 誤差が小さくなる向きでも、2:1 の均しで数が少し増えることがある(85° で 132 → 134 を観測)ので、近さで比べる。
            Assert.That(areaDown,Is.InRange(quadDown/2,(int)(quadDown*1.1f)),"真下に近い見下ろしでは、ほとんど変わらない");
        }

        [TestCase(4f,1.7f,8f)]
        [TestCase(2f,1.7f,8f)]
        [TestCase(1f,1.7f,8f)]
        [TestCase(1f,0.05f,8f)]
        [TestCase(2f,1.7f,60f)]
        [TestCase(1f,1.0f,15f)]
        public void ProjectedArea_CoversTheVisibleGroundWithoutHoles(float target,float altitude,float pitch){
            List<PlanetCellKey> selected=Select(PlanetErrorMetric.ProjectedArea,0.1f,target,altitude,pitch,out Quaternion rotation);
            var set=new HashSet<PlanetCellKey>(selected);
            Vector3 forward=rotation*Vector3.forward,right=rotation*Vector3.right,up=rotation*Vector3.up;
            double tanH=Width*0.5/ProjectionScale,tanV=ScreenHeight*0.5/ProjectionScale;
            int samples=0,misses=0;
            for(int j=0;j<90;j++){
                for(int i=0;i<160;i++){
                    double nx=((i+0.5)/160.0*2.0-1.0)*tanH,ny=((j+0.5)/90.0*2.0-1.0)*tanV;
                    Vector3 direction=(forward+right*(float)nx+up*(float)ny).normalized;
                    double oy=Radius+altitude,b=oy*direction.y,c=oy*oy-(double)Radius*Radius,discriminant=b*b-c;
                    if(discriminant<0){continue;}
                    double t=-b-System.Math.Sqrt(discriminant);
                    if(t<0){continue;}
                    double px=t*direction.x,py=oy+t*direction.y,pz=t*direction.z,length=System.Math.Sqrt(px*px+py*py+pz*pz);
                    samples++;
                    PlanetCellKey cover=PlanetCellLocator.KeyAt(px/length,py/length,pz/length,30);
                    bool found=set.Contains(cover);
                    while(!found&&cover.Level>0){cover=cover.Parent();found=set.Contains(cover);}
                    if(!found){misses++;}
                }
            }
            Assert.That(samples,Is.GreaterThan(0));
            Assert.That(misses,Is.EqualTo(0),"選んだ集合が視錐台内の球面を隙間なく覆う");
        }
    }
}
