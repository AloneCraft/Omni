using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuAnchorTests{
        [Test] public void SharedAnchorsStayWithinTheVerifiedRangeAndDoNotRebaseDeeperCells(){
            foreach(int level in new[]{0,1,9,10,11,29,64,74,75,84,94}){
                var cell=PlanetCellKey.Root(4);for(int i=0;i<level;i++){cell=cell.Child(i%4);}
                var key=PlanetGpuAnchor.SharedKey(in cell);Assert.That(key.Contains(in cell),Is.True);Assert.That(cell.Level-key.Level,Is.LessThanOrEqualTo(10));
                Assert.That(key.Level,Is.EqualTo(level>74?level:Math.Max(0,level-10)));
                if(level>74){Assert.That(key,Is.EqualTo(cell),"unverified deep position must preserve the CPU origin");}
            }
            var parent=PlanetCellKey.Root(5).Child(3);Assert.That(PlanetGpuAnchor.SharedKey(parent.Child(0)),Is.EqualTo(PlanetGpuAnchor.SharedKey(parent.Child(3))),"siblings share a frame");
        }
        [TestCase(128f)] [TestCase(1737400f)] [TestCase(6371000f)] [TestCase(1e19f)]
        public void TenLevelRelativeFloatPositionStaysBelowOneHundredthQuadThroughLevel74(float radius){
            double worst=0;int samples=0;
            foreach(int level in new[]{0,8,26,64}){foreach(int depth in new[]{0,1,3,10}){for(int face=0;face<6;face++){for(int sample=0;sample<3;sample++){
                double ratio=Measure(radius,level,depth,face,sample,out _,out _,out _);worst=Math.Max(worst,ratio);samples++;
            }}}}
            Console.WriteLine("anchor radius="+radius.ToString("R")+" samples="+samples+" maxErrorInQuads="+worst.ToString("R"));
            Assert.That(worst,Is.LessThan(.01),"1 px quadなら0.01 px。実画面の誤差ではなく相対位置の比。");
        }
        [Test]
        public void AnchorAbiAndDescendantGuardDoNotAllowAnUnboundedFloatSubtree(){
            Assert.That(Marshal.SizeOf<PlanetGpuAnchor>(),Is.EqualTo(64));Assert.That(Marshal.OffsetOf<PlanetGpuAnchor>(nameof(PlanetGpuAnchor.TangentRadiusAngle)).ToInt32(),Is.EqualTo(32));
            var root=PlanetCellKey.Root(4);LogicalScalar.TryFromFloat(128,out var radius);Assert.That(PlanetCellFrame.TryCreate(in root,in radius,out var frame),Is.True);
            var camera=LogicalVector3.Zero;Assert.That(PlanetGpuAnchor.TryCreate(in frame,128,in camera,out var anchor),Is.True);
            var child=anchor.Key;for(int i=0;i<11;i++){child=child.Child(0);}
            Assert.That(anchor.TryCenter(child,out _,out _,out _),Is.False);
            Assert.That(anchor.TryCenter(PlanetGpuKey.FromKey(PlanetCellKey.Root(3)),out _,out _,out _),Is.False);
            Assert.That(PlanetGpuAnchor.TryCreate(in frame,float.NaN,in camera,out _),Is.False);
        }
        public static double Measure(float radius,int level,int depth,int face,int sample,out double meters,out double quad,out double cameraMeters){
            return Measure(radius,level,depth,face,sample,out meters,out quad,out cameraMeters,out _,out _);
        }
        public static double Measure(float radius,int level,int depth,int face,int sample,out double meters,out double quad,out double cameraMeters,out double floatVsLocalDoubleQuads,out double logicalVsLocalDoubleQuads){
            var last=PlanetCellCoordinate.Last(level);var coordinate=sample==0?PlanetCellCoordinate.Zero:sample==1?last:new PlanetCellCoordinate(last.Low&0x5555555555555555UL,last.High&0x55555555u);
            var parent=new PlanetCellKey(face,level,coordinate,coordinate);var child=parent;
            for(int i=0;i<depth;i++){child=child.Child(sample==0?0:sample==1?3:i%4);}
            LogicalScalar.TryFromFloat(radius,out var logicalRadius);
            if(!PlanetCellFrame.TryCreate(in parent,in logicalRadius,out var frame)||!PlanetCellFrame.TryCreate(in child,in logicalRadius,out var childFrame)){throw new Exception("Logical frame unavailable.");}
            quad=(double)radius*Math.PI*.5*Math.Pow(2,-child.Level)/8;
            // 各LODが約1 pxになる近接条件(射影倍率1000)で比べる。一定1 cmのままLOD74を評価すると、
            // 画面より極端に小さいquadでcamera差のULPを割ることになり、画素精度の検査にならない。
            LogicalScalar.TryFromFloat((float)(quad*1000),out var height);LogicalVector3.TryScale(in frame.Direction,in height,out var offset);LogicalVector3.TryAdd(in frame.SphereOrigin,in offset,out var camera);
            if(!PlanetGpuAnchor.TryCreate(in frame,radius,in camera,out var anchor)||!anchor.TryCenter(PlanetGpuKey.FromKey(child),out var actual,out _,out var actualCamera)){throw new Exception("Anchor center unavailable.");}
            LogicalVector3.TrySubtract(in childFrame.SphereOrigin,in frame.SphereOrigin,out var reference);reference.X.TryToDouble(out double x);reference.Y.TryToDouble(out double y);reference.Z.TryToDouble(out double z);
            meters=Distance(actual,x,y,z);
            uint mask=(1u<<depth)-1u;var gpuChild=PlanetGpuKey.FromKey(child);
            double a=8*((gpuChild.X0&mask)+.5)*Math.Pow(2,-depth),b=8*((gpuChild.Y0&mask)+.5)*Math.Pow(2,-depth);
            PlanetCellMeshBuilder.SpherePoint(in frame,8,radius,a,b,out double dx,out double dy,out double dz,out _,out _,out _);
            floatVsLocalDoubleQuads=Distance(actual,dx,dy,dz)/quad;
            logicalVsLocalDoubleQuads=Math.Sqrt((x-dx)*(x-dx)+(y-dy)*(y-dy)+(z-dz)*(z-dz))/quad;
            LogicalVector3.TrySubtract(in childFrame.SphereOrigin,in camera,out var referenceCamera);referenceCamera.X.TryToDouble(out x);referenceCamera.Y.TryToDouble(out y);referenceCamera.Z.TryToDouble(out z);
            cameraMeters=Distance(actualCamera,x,y,z);
            return Math.Max(meters,cameraMeters)/quad;
        }
        private static double Distance(Vector3 p,double x,double y,double z){double dx=p.x-x,dy=p.y-y,dz=p.z-z;return Math.Sqrt(dx*dx+dy*dy+dz*dz);}
    }
}
