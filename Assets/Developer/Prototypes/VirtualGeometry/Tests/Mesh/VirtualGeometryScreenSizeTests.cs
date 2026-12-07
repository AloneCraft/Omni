using System;
using NUnit.Framework;
using UnityEngine;

namespace VirtualizedGeometry.Tests{
    /// <summary>
    /// 画面上の大きさの式を 1 か所（<see cref="VirtualGeometryScreenSize"/>）へまとめたとき、まとめる前の各所の式と結果が bit 単位で同じであること。
    /// 下の Old* は、まとめる前に RenderFeature・Shadow・Renderer・Placement・PlanetCellDrawSet・Culling・LodSelector・PlanetCellSelector・VirtualObjectSelector に
    /// 書かれていた式の写し（演算の順序もそのまま）。選択の境目が 1 ulp でも動かないことを確かめる。
    /// </summary>
    public sealed class VirtualGeometryScreenSizeTests{
        private const int Samples=20000;

        private static float OldMaximumScale(Matrix4x4 matrix){
            float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
            float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
            float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
            return Mathf.Max(x,Mathf.Max(y,z));
        }

        private static float OldPerspective(float fieldOfViewDegrees,float pixelHeight){
            return 0.5f*pixelHeight/Mathf.Tan(fieldOfViewDegrees*Mathf.Deg2Rad*0.5f);
        }

        private static float OldPerspectiveRadians(float fovRadians,float screenHeight){
            return 0.5f*screenHeight/Mathf.Tan(0.5f*fovRadians);
        }

        private static float OldOrthographic(float orthographicSize,float pixelHeight){
            return pixelHeight/(2f*orthographicSize);
        }

        private static float OldLinear(float length,float distance,float projectionScale){
            return length*projectionScale/distance;
        }

        private static double OldAngular(double radius,double distance,double fovRadians,double screenHeight){
            if(!(distance>0)||!(radius>0)||!(fovRadians>0)||!(screenHeight>0)){return 0;}
            double angular=distance<=radius?Math.PI:2*Math.Asin(radius/distance);
            return Math.Min(angular,Math.PI)/fovRadians*screenHeight;
        }

        private static float Range(System.Random random,float minimum,float maximum){
            return minimum+(float)random.NextDouble()*(maximum-minimum);
        }

        private static float LogRange(System.Random random,float minimum,float maximum){
            return Mathf.Exp(Range(random,Mathf.Log(minimum),Mathf.Log(maximum)));
        }

        private static void AssertSameBits(float expected,float actual,string label){
            Assert.That(BitConverter.SingleToInt32Bits(actual),Is.EqualTo(BitConverter.SingleToInt32Bits(expected)),label+": expected "+expected.ToString("R")+" but was "+actual.ToString("R"));
        }

        [Test]
        public void MaximumScale_MatchesTheFormerCopiesBitForBit(){
            var random=new System.Random(20261021);
            for(int i=0;i<Samples;i++){
                Quaternion rotation=Quaternion.Euler(Range(random,-180,180),Range(random,-180,180),Range(random,-180,180));
                Vector3 scale=new Vector3(LogRange(random,1e-4f,1e6f),LogRange(random,1e-4f,1e6f),LogRange(random,1e-4f,1e6f));
                Matrix4x4 matrix=Matrix4x4.TRS(new Vector3(Range(random,-1e5f,1e5f),0,0),rotation,scale);
                AssertSameBits(OldMaximumScale(matrix),VirtualGeometryScreenSize.MaximumScale(matrix),"sample "+i);
            }
        }

        [Test]
        public void ProjectionScales_MatchTheFormerCopiesBitForBit(){
            var random=new System.Random(7);
            for(int i=0;i<Samples;i++){
                float fov=Range(random,1f,179f);
                float height=Mathf.Round(Range(random,16,8192));
                float size=LogRange(random,1e-3f,1e7f);
                float radians=fov*Mathf.Deg2Rad;
                AssertSameBits(OldPerspective(fov,height),VirtualGeometryScreenSize.PerspectiveProjectionScale(fov,height),"perspective "+i);
                AssertSameBits(OldPerspectiveRadians(radians,height),VirtualGeometryScreenSize.PerspectiveProjectionScaleRadians(radians,height),"radians "+i);
                AssertSameBits(OldOrthographic(size,height),VirtualGeometryScreenSize.OrthographicProjectionScale(size,height),"orthographic "+i);
            }
        }

        [Test]
        public void ProjectionScale_OfACameraMatchesTheFormerBranch(){
            var go=new GameObject("VirtualGeometryScreenSizeTests");
            try{
                Camera camera=go.AddComponent<Camera>();
                var random=new System.Random(11);
                for(int i=0;i<200;i++){
                    camera.orthographic=(i&1)==0;
                    camera.fieldOfView=Range(random,5f,170f);
                    camera.orthographicSize=LogRange(random,1e-2f,1e5f);
                    float height=Mathf.Round(Range(random,16,4096));
                    // まとめる前の RenderFeature と Shadow の書き方: 透視投影で求めてから、正射影なら上書きする。
                    float expected=0.5f*height/Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*0.5f);
                    if(camera.orthographic){expected=height/(2f*camera.orthographicSize);}
                    AssertSameBits(expected,VirtualGeometryScreenSize.ProjectionScale(camera,height),"camera "+i);
                }
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }

        [Test]
        public void LinearPixels_MatchesTheFormerCopiesBitForBit(){
            var random=new System.Random(3);
            for(int i=0;i<Samples;i++){
                float length=LogRange(random,1e-6f,1e9f);
                float distance=LogRange(random,1e-3f,1e12f);
                float projection=LogRange(random,10f,1e5f);
                AssertSameBits(OldLinear(length,distance,projection),VirtualGeometryScreenSize.LinearPixels(length,distance,projection),"sample "+i);
            }
        }

        [Test]
        public void AngularDiameterPixels_MatchesTheFormerVirtualObjectFormula(){
            var random=new System.Random(5);
            for(int i=0;i<Samples;i++){
                double radius=Math.Exp(random.NextDouble()*30-10);
                double distance=Math.Exp(random.NextDouble()*40-10);
                double fov=0.01+random.NextDouble()*3;
                double height=16+random.Next(8192);
                double expected=OldAngular(radius,distance,fov,height);
                double actual=VirtualGeometryScreenSize.AngularDiameterPixels(radius,distance,fov,height);
                Assert.That(BitConverter.DoubleToInt64Bits(actual),Is.EqualTo(BitConverter.DoubleToInt64Bits(expected)),"sample "+i);
            }
            Assert.That(VirtualGeometryScreenSize.AngularDiameterPixels(0,1,1,1),Is.EqualTo(0));
            Assert.That(VirtualGeometryScreenSize.AngularDiameterPixels(1,double.NaN,1,1),Is.EqualTo(0));
        }
    }
}
