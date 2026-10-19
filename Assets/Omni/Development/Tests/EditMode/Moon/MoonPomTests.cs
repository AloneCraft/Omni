using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon.Tests{
    /// <summary>地面の POM の座標系(<see cref="MoonPomMapping"/>): Cell の原点の位相と双対基底が、面の座標から決まる w を再現し、隣の Cell・別の階層と境界で連続すること。</summary>
    public sealed class MoonPomMappingTests{
        private const double Period=MoonDefinition.PomPeriodMeters;
        private const double Radius=MoonDefinition.RadiusMeters+500.0;

        private static PlanetCellKey Key(int face,int level,uint x,uint y){
            return new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));
        }

        // 物体空間の位置(Cell の原点からの差)から、CPU の値で w を求める(shader の式)。
        private static double2 WFromMapping(in PlanetCellKey key,double3 positionFromOrigin,double originRadius){
            Assert.That(MoonPomMapping.TryCell(in key,Period,out Vector2 phase,out Vector3 dualU,out Vector3 dualV),Is.True);
            double3 du=new double3(dualU.x,dualU.y,dualU.z),dv=new double3(dualV.x,dualV.y,dualV.z);
            return new double2(phase.x+math.dot(positionFromOrigin,du)/originRadius,phase.y+math.dot(positionFromOrigin,dv)/originRadius);
        }

        private static double3 OriginOf(in PlanetCellKey key){
            CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,0.5,0.5,out double x,out double y,out double z);
            return new double3(x,y,z)*Radius;
        }

        private static double3 PointOf(in PlanetCellKey key,double u,double v){
            CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,u,v,out double x,out double y,out double z);
            return new double3(x,y,z)*Radius;
        }

        private static double WrappedDifference(double a,double b){
            double d=a-b;
            return d-Math.Round(d);
        }

        [Test]
        public void MappingReproducesTheFaceCoordinateInsideACell([Values(0,2,5)] int face,[Values(16,20,24)] int level){
            uint count=1u<<level;
            uint x=count/3+1,y=count/2+7;
            PlanetCellKey key=Key(face,level,x,y);
            double3 origin=OriginOf(in key);
            double scale=MoonPomMapping.FaceArcMeters/Period;
            double worst=0;
            for(int j=0;j<=4;j++){
                for(int i=0;i<=4;i++){
                    double u=i/4.0,v=j/4.0;
                    double3 p=PointOf(in key,u,v)-origin;
                    double2 w=WFromMapping(in key,p,Radius);
                    double exactU=(x+u)/count*scale,exactV=(y+v)/count*scale;
                    worst=Math.Max(worst,Math.Max(Math.Abs(WrappedDifference(w.x,exactU)),Math.Abs(WrappedDifference(w.y,exactV))));
                }
            }
            Assert.That(worst,Is.LessThan(1e-3),"face "+face+" level "+level+": the worst error is "+worst*Period*1000+" mm");
        }

        [Test]
        public void NeighbouringCellsAgreeOnTheirSharedEdge([Values(0,3)] int face,[Values(18,22)] int level){
            uint count=1u<<level;
            uint x=count/2,y=count/4+3;
            PlanetCellKey a=Key(face,level,x,y),b=Key(face,level,x+1,y);
            PlanetCellKey above=Key(face,level,x,y+1);
            for(int k=0;k<=4;k++){
                double t=k/4.0;
                double2 fromA=WFromMapping(in a,PointOf(in a,1.0,t)-OriginOf(in a),Radius);
                double2 fromB=WFromMapping(in b,PointOf(in b,0.0,t)-OriginOf(in b),Radius);
                Assert.That(Math.Abs(WrappedDifference(fromA.x,fromB.x)),Is.LessThan(1e-3),"u edge, level "+level);
                Assert.That(Math.Abs(WrappedDifference(fromA.y,fromB.y)),Is.LessThan(1e-3),"u edge v, level "+level);
                double2 up=WFromMapping(in above,PointOf(in above,t,0.0)-OriginOf(in above),Radius);
                double2 down=WFromMapping(in a,PointOf(in a,t,1.0)-OriginOf(in a),Radius);
                Assert.That(Math.Abs(WrappedDifference(up.x,down.x)),Is.LessThan(1e-3),"v edge, level "+level);
                Assert.That(Math.Abs(WrappedDifference(up.y,down.y)),Is.LessThan(1e-3),"v edge v, level "+level);
            }
        }

        [Test]
        public void ParentAndChildAgreeAtTheSamePoint(){
            const int level=20;
            uint count=1u<<level;
            PlanetCellKey child=Key(1,level,count/2+5,count/2+9);
            PlanetCellKey parent=child.Parent();
            // 子の (0.25, 0.75) は、親の中では ((X 下位ビット+0.25)/2, ...)。
            double u=0.25,v=0.75;
            uint childX=(uint)child.X.Low,childY=(uint)child.Y.Low;
            double parentU=((childX&1u)+u)/2.0,parentV=((childY&1u)+v)/2.0;
            double3 point=PointOf(in child,u,v);
            double2 fromChild=WFromMapping(in child,point-OriginOf(in child),Radius);
            double2 fromParent=WFromMapping(in parent,point-OriginOf(in parent),Radius);
            Assert.That(Math.Abs(WrappedDifference(fromChild.x,fromParent.x)),Is.LessThan(2e-3));
            Assert.That(Math.Abs(WrappedDifference(fromChild.y,fromParent.y)),Is.LessThan(2e-3));
            Assert.That(parentU,Is.InRange(0.0,1.0));Assert.That(parentV,Is.InRange(0.0,1.0));
        }

        [Test]
        public void TheDualBasisLiesInTheGroundPlane(){
            PlanetCellKey key=Key(4,20,300000,410000);
            Assert.That(MoonPomMapping.TryCell(in key,Period,out _,out Vector3 dualU,out Vector3 dualV),Is.True);
            double3 up=math.normalize(OriginOf(in key));
            Assert.That(Math.Abs(math.dot(up,new double3(dualU.x,dualU.y,dualU.z))/math.length(new double3(dualU.x,dualU.y,dualU.z))),Is.LessThan(1e-4));
            Assert.That(Math.Abs(math.dot(up,new double3(dualV.x,dualV.y,dualV.z))/math.length(new double3(dualV.x,dualV.y,dualV.z))),Is.LessThan(1e-4));
            // 地面に沿った 1 m の変位は、w が 1/周期 程度(0.5〜2 倍の範囲)変わる(面の座標の縮みは等角の写像で 1 割前後)。
            double3 along=math.normalize(math.cross(up,new double3(0,1,0)));
            double2 w0=WFromMapping(in key,new double3(0,0,0),Radius),w1=WFromMapping(in key,along,Radius);
            double change=math.length(w1-w0);
            Assert.That(change*Period,Is.InRange(0.5,2.0));
        }
    }
}
