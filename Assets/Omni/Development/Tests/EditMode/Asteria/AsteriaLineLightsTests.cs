using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 線光源（夜の通りの導線の発光。Docs/Plans/AsteriaNightStreet.md「光」、Shaders/Common/AsteriaLineLights.hlsl）の契約。
    /// 拡散は 3 点の和が細かい参照に近いこと、範囲・向きの打ち切り、鏡面の筋の位置と粗さでの薄まり、
    /// カメラ相対への変換（惑星の大きさの座標でも mm の精度）、上限を超えたときの記録。
    /// </summary>
    public sealed class AsteriaLineLightsTests{
        private static readonly Vector3 Radiance=Vector3.one;

        /// <summary>Shader の 3 点の和は、512 点の参照に 8% 以内（高さ 0.5〜8 m、7.5 m の線分）。</summary>
        [Test]
        public void ThreeSamplesMatchTheFineReference(){
            foreach(float height in new[]{0.5f,1f,2f,3f,5f,8f}){
                var a=new Vector3(-3.75f,height,2f);
                var b=new Vector3(3.75f,height,2f);
                Vector3 coarse=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,Vector3.up,3);
                Vector3 fine=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,Vector3.up,512);
                Assert.Greater(fine.x,0f,"高さ "+height+" の参照が 0");
                Assert.AreEqual(1.0,coarse.x/fine.x,0.08,"高さ "+height+" の 3 点と参照の比");
            }
        }

        [Test]
        public void ZeroBeyondRangeAndWhenFacingAway(){
            var a=new Vector3(-3f,2f,2f);
            var b=new Vector3(3f,2f,2f);
            Assert.AreEqual(0f,AsteriaLineLightMath.Diffuse(a,b,0.05f,2.5f,Radiance,Vector3.up,3).x,"最近点より近い range では全部の点が窓の外");
            Assert.AreEqual(0f,AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,Vector3.down,3).x,"光源と反対を向く面は照らされない");
            Assert.AreEqual(0f,AsteriaLineLightMath.Window(40f,40f),1e-6f);
            Assert.AreEqual(1f,AsteriaLineLightMath.Window(0f,40f),1e-6f);
            Assert.Greater(AsteriaLineLightMath.Window(10f,40f),0.99f);
        }

        [Test]
        public void EnergyScalesWithTheRadianceAndTheCylinderSize(){
            var a=new Vector3(-3.75f,2f,2f);
            var b=new Vector3(3.75f,2f,2f);
            float one=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance,Vector3.up,3).x;
            float two=AsteriaLineLightMath.Diffuse(a,b,0.05f,40f,Radiance*2f,Vector3.up,3).x;
            float thick=AsteriaLineLightMath.Diffuse(a,b,0.10f,40f,Radiance,Vector3.up,3).x;
            Assert.AreEqual(2f,two/one,1e-4f,"放射輝度に比例");
            Assert.AreEqual(2f,thick/one,0.02f,"円筒の幅（2r）に比例（遠いので半径の加算は小さい）");
        }

        /// <summary>鏡面: 光線が線分に当たれば 1、外れるほど落ち、粗い面は薄まり、後ろの光源は 0。</summary>
        [Test]
        public void SpecularStreakFollowsTheReflectionRayAndRoughness(){
            Vector3 ray=Vector3.forward;
            // 光線の上にある線分（x 方向に 6 m、z = 5 m）
            var onRay=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,5f),new Vector3(3f,0f,5f),0.05f,40f,ray,0.05f);
            Assert.AreEqual(1f,onRay,0.02f,"滑らかな面で光線が円筒の中心を通る");
            float previous=onRay;
            foreach(float miss in new[]{0.03f,0.06f,0.12f,0.3f}){
                float c=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,miss,5f),new Vector3(3f,miss,5f),0.05f,40f,ray,0.05f);
                Assert.Less(c,previous,"外れ "+miss+" は前より弱い");
                previous=c;
            }
            float rough=AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,5f),new Vector3(3f,0f,5f),0.05f,40f,ray,0.6f);
            Assert.Less(rough,onRay*0.1f,"粗い面（0.6）は円錐が広がり、円筒の放射輝度が薄まる");
            Assert.AreEqual(0f,AsteriaLineLightMath.SpecularCoverage(new Vector3(-3f,0f,-5f),new Vector3(3f,0f,-5f),0.05f,40f,ray,0.05f),"光線の後ろにある光源は映らない");
        }

        /// <summary>
        /// カメラ相対の変換: 惑星の半径の大きさの座標（6.5e6 m）で、光源とカメラの差 0.123 m が float の相対位置にそのまま出る
        /// （float で先に引くと 0.5 m 刻みになる。差は倍精度で求める）。
        /// </summary>
        [Test]
        public void CameraRelativeUploadKeepsMillimetersAtPlanetScale(){
            var lights=new[]{new AsteriaLineLight(6500000.123,3.0,-4.0,6500000.123,3.0,6.0,0.05f,40f,Vector3.one)};
            AsteriaLineLights.Upload(lights,true,6500000.0,3.0,-4.0);
            Vector4[] a=Shader.GetGlobalVectorArray("_AsteriaLineLightsA");
            Vector4[] b=Shader.GetGlobalVectorArray("_AsteriaLineLightsB");
            try{
                Assert.AreEqual(1,AsteriaLineLights.Uploaded);
                Assert.AreEqual(0.123f,a[0].x,1e-5f,"始点の x");
                Assert.AreEqual(0f,a[0].z,1e-6f);
                Assert.AreEqual(10f,b[0].z,1e-5f,"終点の z（10 m 先）");
                Assert.AreEqual(40f,a[0].w);
                Assert.AreEqual(0.05f,b[0].w);
            }finally{AsteriaLineLights.Clear();}
        }

        [Test]
        public void UploadClampsToTheShaderArrayAndRecordsWhatItDropped(){
            var lights=new System.Collections.Generic.List<AsteriaLineLight>();
            for(int i=0;i<AsteriaLineLights.MaxLights+6;i++){lights.Add(new AsteriaLineLight(i,0,0,i+1,0,0,0.05f,40f,Vector3.one));}
            try{
                AsteriaLineLights.Upload(lights,true,0,0,0);
                Assert.AreEqual(AsteriaLineLights.MaxLights,AsteriaLineLights.Uploaded);
                Assert.AreEqual(6,AsteriaLineLights.Dropped,"黙って減らさず数える");
                AsteriaLineLights.Upload(lights,false,0,0,0);
                Assert.AreEqual(0,AsteriaLineLights.Uploaded,"カメラの位置が取れなければ光を足さない（Fail Closed）");
                Assert.AreEqual(0f,Shader.GetGlobalVector("_AsteriaLineLightsParams").x);
            }finally{AsteriaLineLights.Clear();}
        }

        [Test]
        public void RejectsNonPositiveRadiusAndRange(){
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>new AsteriaLineLight(0,0,0,1,0,0,0f,40f,Vector3.one));
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>new AsteriaLineLight(0,0,0,1,0,0,0.05f,0f,Vector3.one));
        }
    }
}
