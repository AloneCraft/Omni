using System;
using NUnit.Framework;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの実験 E3（精度。DevelopmentDocs/Plans/AsteriaNightStreet.md）の CPU 側の契約。
    /// 視点・光源・通りの向きは Logical（倍精度）が正本で、float への変換は Shader へ渡す境界だけ。
    /// 描画側（画素の位置と光源の端点の差）は実機の検査（street:debug:4〜8、AsteriaStreetProbe）で確かめる。
    /// </summary>
    public sealed class AsteriaStreetPrecisionTests{
        private const double PlanetRadius=6500000.0;
        private GameObject planet,eye;
        private LineLightSettingsScope settings;

        // 線光源の静的な設定（使う光源の数など）を試験の間だけ既定にする（AsteriaLineLightSectorsTests と同じ）
        [SetUp]
        public void SetUp(){settings=new LineLightSettingsScope();}

        [TearDown]
        public void TearDown(){
            if(eye!=null){UnityEngine.Object.DestroyImmediate(eye);}
            if(planet!=null){UnityEngine.Object.DestroyImmediate(planet);}
            eye=null;planet=null;
            AsteriaLineLights.Clear();
            settings?.Dispose();settings=null;
        }

        /// <summary>惑星（太陽系の中の遠い位置）とその子の視点。Logical Transform は SetParent より先に付ける。</summary>
        private L.Transform BuildEye(){
            planet=new GameObject("PrecisionPlanet");
            L.Transform planetPose=planet.AddComponent<L.Transform>();
            planetPose.LocalPosition=AsteriaMath.Vector(1.5e12,-3.0e11,7.0e10);
            planetPose.LocalRotation=L.Quaternion.Identity;
            planetPose.LocalScale=L.Vector3.One;
            eye=new GameObject("PrecisionEye");
            L.Transform eyePose=eye.AddComponent<L.Transform>();
            eyePose.LocalRotation=L.Quaternion.Identity;
            eyePose.LocalScale=L.Vector3.One;
            eye.transform.SetParent(planet.transform,false);
            return eyePose;
        }

        private void ReadEyeRelativeToPlanet(out double x,out double y,out double z){
            Assert.IsTrue(AsteriaMath.TryGetWorldPosition(eye.transform,out L.Position3 eyePosition),"視点の位置が取れる");
            Assert.IsTrue(AsteriaMath.TryGetWorldPosition(planet.transform,out L.Position3 center),"惑星の位置が取れる");
            Assert.IsTrue(AsteriaMath.TryDifference(eyePosition,center,out x,out y,out z),"差が取れる");
        }

        /// <summary>
        /// 視点を惑星の半径（6.5e6 m）の位置で 1 mm ずつ 100 歩動かしても、Logical の姿勢（視点の親は惑星で、惑星は 1.5e12 m 先）を通した
        /// 「視点 − 惑星の中心」は置いた値のまま（µm 以下）で、線光源の相対位置も 1 mm ずつ変わる。float を途中に挟むと 0.5 m の刻みになる。
        /// </summary>
        [Test]
        public void EyeRelativeToThePlanetKeepsMillimeterStepsThroughTheLogicalPoseChain(){
            L.Transform eyePose=this.BuildEye();
            var lights=new[]{new AsteriaLineLight(PlanetRadius+10.0,3.0,-4.0,PlanetRadius+10.0,3.0,6.0,0.05f,40f,Vector3.one)};
            // 通りの原点（光源の局所の端点の基準）は光源の 2 m 手前。描画へ渡す端点のカメラ相対 = 原点のカメラ相対（倍精度の差を float に）+ 局所の端点
            AsteriaLineLights.SetLights(lights,PlanetRadius+8.0,3.0,-4.0,Quaternion.identity);
            float previous=float.NaN;
            for(int i=0;i<=100;i++){
                double x=PlanetRadius+0.001*i;
                eyePose.LocalPosition=AsteriaMath.Vector(x,3.0,-4.0);
                this.ReadEyeRelativeToPlanet(out double ex,out double ey,out double ez);
                Assert.AreEqual(x,ex,1e-7,"歩 "+i+" の x（置いた値）");
                Assert.AreEqual(3.0,ey,1e-7,"歩 "+i+" の y");
                Assert.AreEqual(-4.0,ez,1e-7,"歩 "+i+" の z");
                AsteriaLineLights.BeginCamera(true,ex,ey,ez);
                float endpoint=Shader.GetGlobalVector("_AsteriaStreetOriginRel").x+AsteriaLineLights.Table.LocalA[0].x;
                Assert.AreEqual((float)(10.0-0.001*i),endpoint,2e-6f,"歩 "+i+" の光源の端点（視点からの相対）");
                if(i>0){Assert.AreEqual(-0.001f,endpoint-previous,3e-6f,"歩 "+i+" の変化は 1 mm（段・跳び・止まりが無い）");}
                previous=endpoint;
            }
        }

        /// <summary>
        /// 通りの向き（float の四元数）は Logical の回転へ変換されて描画の基底（RenderPose.Basis）になる。
        /// 光源の端点の天体座標は同じ float の四元数で回すので、往復の差が 1e-6 を超えると、面（基底）と光（四元数）の位置が食い違う。
        /// 実機の検査（street:debug:4）では、60 m の先で 2 µm（約 3e-8）だった。
        /// </summary>
        [Test]
        public void FloatQuaternionKeepsItsBasisThroughTheLogicalRotation(){
            var random=new System.Random(20261023);
            for(int k=0;k<40;k++){
                var q=new Quaternion((float)(random.NextDouble()-0.5),(float)(random.NextDouble()-0.5),(float)(random.NextDouble()-0.5),(float)(random.NextDouble()+0.1)).normalized;
                var owner=new GameObject("PrecisionRotation");
                try{
                    L.Transform pose=owner.AddComponent<L.Transform>();
                    pose.LocalPosition=AsteriaMath.Vector(PlanetRadius,0.0,0.0);
                    pose.LocalRotation=AsteriaMath.Rotation(q);
                    pose.LocalScale=L.Vector3.One;
                    Assert.IsTrue(L.RenderPose.TryResolve(owner.transform,out L.RenderPose renderPose));
                    Matrix4x4 expected=Matrix4x4.Rotate(q);
                    L.Matrix3x3 basis=renderPose.Basis;
                    double[,] actual={
                        {AsteriaMath.Read(basis.M00),AsteriaMath.Read(basis.M01),AsteriaMath.Read(basis.M02)},
                        {AsteriaMath.Read(basis.M10),AsteriaMath.Read(basis.M11),AsteriaMath.Read(basis.M12)},
                        {AsteriaMath.Read(basis.M20),AsteriaMath.Read(basis.M21),AsteriaMath.Read(basis.M22)}};
                    for(int row=0;row<3;row++){
                        for(int column=0;column<3;column++){
                            Assert.AreEqual(expected[row,column],actual[row,column],1e-6,"四元数 "+k+" の基底 ("+row+","+column+")");
                        }
                    }
                }finally{UnityEngine.Object.DestroyImmediate(owner);}
            }
        }
    }
}
