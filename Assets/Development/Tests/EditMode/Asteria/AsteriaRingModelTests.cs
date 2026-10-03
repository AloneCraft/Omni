using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 軌道リングの配置（AsteriaRingModel）が、寸法表と設計図（仕様/Asteria/blender/build_sheets.py の ring_normal と annulus）の約束どおりであることを確かめます。
    /// </summary>
    public sealed class AsteriaRingModelTests{
        private AsteriaWorld world;
        private AsteriaRingModel model;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.model=new AsteriaRingModel(this.world);
        }

        [Test]
        public void NormalsFollowTheDesignSheet(){
            Assert.That(this.model.Rings.Length,Is.EqualTo(3));
            foreach(AsteriaRing ring in this.model.Rings){
                double i=ring.InclinationDeg*Math.PI/180,o=ring.AscendingNodeDeg*Math.PI/180;
                ring.LayoutNormal(out double x,out double y,out double z);
                Assert.That(x,Is.EqualTo(Math.Sin(i)*Math.Sin(o)).Within(1e-12),ring.Id);
                Assert.That(y,Is.EqualTo(-Math.Sin(i)*Math.Cos(o)).Within(1e-12),ring.Id);
                Assert.That(z,Is.EqualTo(Math.Cos(i)).Within(1e-12),ring.Id);
            }
        }

        /// <summary>区間はリングの半径の上にあり、局所の軸は直交する単位ベクトルで、法線はリングの面の法線（天体座標）と同じ。</summary>
        [Test]
        public void PiecesLieOnTheRingWithOrthonormalAxes(){
            foreach(AsteriaRing ring in this.model.Rings){
                ring.LayoutNormal(out double lx,out double ly,out double lz);
                AsteriaFrames.LayoutToBody(lx,ly,lz,out double nx,out double ny,out double nz);
                foreach(AsteriaRingPiece p in ring.Pieces()){
                    double r=Math.Sqrt(p.X*p.X+p.Y*p.Y+p.Z*p.Z);
                    Assert.That(r,Is.EqualTo(ring.Radius).Within(1e-6),p.Name);
                    Assert.That(p.X*nx+p.Y*ny+p.Z*nz,Is.EqualTo(0).Within(1e-6),p.Name+" はリングの面の上");
                    Assert.That(Dot(p.TangentX,p.TangentY,p.TangentZ,p.RadialX,p.RadialY,p.RadialZ),Is.EqualTo(0).Within(1e-12));
                    Assert.That(Dot(p.NormalX,p.NormalY,p.NormalZ,p.RadialX,p.RadialY,p.RadialZ),Is.EqualTo(0).Within(1e-12));
                    Assert.That(Dot(p.TangentX,p.TangentY,p.TangentZ,p.TangentX,p.TangentY,p.TangentZ),Is.EqualTo(1).Within(1e-12));
                    Assert.That(p.NormalX,Is.EqualTo(nx).Within(1e-12));
                    Assert.That(p.NormalZ,Is.EqualTo(nz).Within(1e-12));
                }
            }
        }

        /// <summary>欠けた区間（寸法表の gaps）には区間を置かず、軌道都市は寸法表の数だけある。</summary>
        [Test]
        public void GapsAreEmptyAndCitiesArePlaced(){
            foreach(AsteriaRing ring in this.model.Rings){
                List<AsteriaRingPiece> pieces=ring.Pieces();
                int truss=0,cities=0;
                foreach(AsteriaRingPiece p in pieces){
                    if(p.City){cities++;continue;}
                    truss++;
                    Assert.That(ring.InGap(p.AngleDeg),Is.False,p.Name);
                }
                Assert.That(cities,Is.EqualTo(ring.CityCount),ring.Id);
                double gapDegrees=0;
                foreach(AsteriaNode item in this.world.Node("rings").Children("items")){
                    if(item.Text("id")!=ring.Id){continue;}
                    foreach(AsteriaNode gap in item.Children("gaps")){gapDegrees+=gap.Number("lengthDeg");}
                }
                Assert.That(truss,Is.EqualTo(360-(int)Math.Round(gapDegrees)),ring.Id+" のトラスの区間の数");
            }
            Assert.That(this.model.Rings[0].InGap(37.5),Is.True,"リング A の 37°〜46° は欠けている");
            Assert.That(this.model.Rings[0].InGap(36.5),Is.False);
        }

        /// <summary>角度 0 の区間の外向きは、経度 0°（配置の座標の +X）をリングの面へ投影した向き（設計図の annulus と同じ基準）。</summary>
        [Test]
        public void AngleZeroPointsTowardTheMeridianProjection(){
            foreach(AsteriaRing ring in this.model.Rings){
                ring.LayoutNormal(out double nx,out double ny,out double nz);
                double rx=1,ry=0,rz=0;
                if(Math.Abs(nx)>=0.9){rx=0;ry=1;}
                double d=rx*nx+ry*ny+rz*nz;
                double ex=rx-nx*d,ey=ry-ny*d,ez=rz-nz*d,len=Math.Sqrt(ex*ex+ey*ey+ez*ez);
                AsteriaFrames.LayoutToBody(ex/len,ey/len,ez/len,out double bx,out double by,out double bz);
                AsteriaRingPiece first=ring.Pieces()[0];
                double angle=first.AngleDeg*Math.PI/180;
                // 最初の区間は角度 0.5°: 外向きと基準の向きのなす角は 0.5°
                Assert.That(Math.Acos(Math.Clamp(Dot(first.RadialX,first.RadialY,first.RadialZ,bx,by,bz),-1,1)),Is.EqualTo(angle).Within(1e-9),ring.Id);
            }
        }

        [Test]
        public void BayLengthDividesTheSegmentArc(){
            foreach(AsteriaRing ring in this.model.Rings){
                double bay=this.model.BayFor(ring);
                double arc=ring.Radius*Math.PI/180;
                double count=arc/bay;
                Assert.That(count,Is.EqualTo(Math.Round(count)).Within(1e-9),ring.Id);
                Assert.That(bay,Is.EqualTo(this.model.BayLength).Within(this.model.BayLength*0.2),ring.Id);
            }
        }

        private static double Dot(double ax,double ay,double az,double bx,double by,double bz)=>ax*bx+ay*by+az*bz;
    }
}
