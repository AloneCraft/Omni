using System;
using NUnit.Framework;
using UnityEngine;
using Unity.Mathematics;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetPointMorphTests{
        private const float Radius=128;
        private static PlanetCellKey Key(int face,int level,ulong x,ulong y)=>new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));
        private static PlanetSelectionView View(Vector3 camera,float projection,bool orthographic=false){
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            Assert.That(LogicalVector3.TryFromFloat3(new float3(camera.x,camera.y,camera.z),out LogicalVector3 position),Is.True);
            return new PlanetSelectionView(in position,in radius,Matrix4x4.identity,Vector3.zero,1,Array.Empty<Plane>(),projection,.01f,orthographic,false);
        }
        private static Vector3 Normal(PlanetCellKey key,int n,int corner){
            LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius);
            Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out PlanetCellFrame frame),Is.True);
            PlanetCellMeshBuilder.SpherePoint(in frame,n,Radius,(corner&1)==0?0:n,(corner&2)==0?0:n,out _,out _,out _,out double x,out double y,out double z);
            return new Vector3((float)x,(float)y,(float)z);
        }
        private static float Error(PlanetCellSelector selector,in PlanetSelectionView view,PlanetCellKey key,int n,int corner,bool legacy){
            LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius);
            Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out PlanetCellFrame frame),Is.True);
            PlanetCellMeshBuilder.SpherePoint(in frame,n,Radius,(corner&1)==0?0:n,(corner&2)==0?0:n,
                out double rx,out double ry,out double rz,out double dx,out double dy,out double dz);
            Vector3 center=selector.OriginFromCamera(in view,in key)+new Vector3((float)rx,(float)ry,(float)rz);
            var parent=key.Parent();
            return legacy?selector.ScreenError(in view,in parent,center,0):selector.PointScreenError(in view,parent.Level,center,new Vector3((float)dx,(float)dy,(float)dz));
        }

        [Test]
        public void SharedCornerUsesItsOwnNormalInsteadOfTwoDifferentParentCenterNormals(){
            var left=Key(4,3,3,4);var right=Key(4,3,4,4);Vector3 normal=Normal(left,64,3);
            var view=View(normal*Radius+new Vector3(300,10,100),4000);
            var selector=new PlanetCellSelector(Radius,0,64,10,2){ErrorMetric=PlanetErrorMetric.ProjectedArea};
            float oldLeft=Error(selector,in view,left,64,3,true),oldRight=Error(selector,in view,right,64,2,true);
            float newLeft=Error(selector,in view,left,64,3,false),newRight=Error(selector,in view,right,64,2,false);
            float oldAmountLeft=PlanetCellMorph.Amount(oldLeft,4,.1f),oldAmountRight=PlanetCellMorph.Amount(oldRight,4,.1f);
            float newAmountLeft=PlanetCellMorph.Amount(newLeft,4,.1f),newAmountRight=PlanetCellMorph.Amount(newRight,4,.1f);
            Assert.That(Math.Abs(oldAmountLeft-oldAmountRight),Is.GreaterThan(.1f),"negative control must reproduce the mismatch");
            Assert.That(newLeft,Is.EqualTo(newRight).Within(1e-4));
            Assert.That(newAmountLeft,Is.EqualTo(newAmountRight).Within(1e-4));
            Console.WriteLine("E2 shared point: old errors="+oldLeft+","+oldRight+" old morph="+oldAmountLeft+","+oldAmountRight+
                " new errors="+newLeft+","+newRight+" new morph="+newAmountLeft+","+newAmountRight);
        }

        [TestCase(8)]
        [TestCase(64)]
        public void SharedCornersAgreeAcrossEveryCubeFaceBoundary(int n){
            var selector=new PlanetCellSelector(Radius,0,n,10,2){ErrorMetric=PlanetErrorMetric.ProjectedArea};
            int verified=0;
            for(int face=0;face<6;face++){
                for(int direction=0;direction<4;direction++){
                    var own=Key(face,3,direction==0?0UL:direction==1?7UL:3UL,direction==2?0UL:direction==3?7UL:3UL);
                    var other=own.Neighbor(direction);
                    for(int a=0;a<4;a++){
                        Vector3 normal=Normal(own,n,a);
                        for(int b=0;b<4;b++){
                            if((normal-Normal(other,n,b)).sqrMagnitude>1e-12f){continue;}
                            Vector3 axis=CubeSphere.U(face),tangent=(axis-normal*Vector3.Dot(axis,normal)).normalized;
                            var view=View(normal*Radius+normal*100+tangent*300,4000f*n/64);
                            float first=Error(selector,in view,own,n,a,false),second=Error(selector,in view,other,n,b,false);
                            Assert.That(first,Is.EqualTo(second).Within(1e-4),"face/direction/corners "+face+"/"+direction+"/"+a+"/"+b);
                            Assert.That(PlanetCellMorph.Amount(first,4,.1f),Is.EqualTo(PlanetCellMorph.Amount(second,4,.1f)).Within(1e-4));
                            verified++;
                        }
                    }
                }
            }
            Assert.That(verified,Is.EqualTo(48),"2 endpoints × 4 edges × 6 faces");
        }

        [Test]
        public void E1AndOrthographicKeepTheirExistingErrorDefinition(){
            var selector=new PlanetCellSelector(Radius,0,64,10,2){ErrorMetric=PlanetErrorMetric.QuadSize};
            var view=View(new Vector3(300,10,200),4000);var center=new Vector3(-300,-10,-100);
            float expected=selector.ScreenError(in view,2,center,0);
            Assert.That(selector.PointScreenError(in view,2,center,Vector3.right),Is.EqualTo(expected));
            selector.ErrorMetric=PlanetErrorMetric.ProjectedArea;var ortho=View(new Vector3(300,10,200),4000,true);
            Assert.That(selector.PointScreenError(in ortho,2,center,Vector3.right),Is.EqualTo(selector.ScreenError(in ortho,2,center,0)));
        }
    }
}
