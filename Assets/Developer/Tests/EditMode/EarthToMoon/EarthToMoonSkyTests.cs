using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    public sealed class EarthToMoonSkyTests{
        private const string MaterialPath="Assets/Omni/Demos/EarthToMoon/Materials/Starfield.mat";
        private const string SolarSkyMaterialPath="Assets/Omni/Demos/Shared/Sky/Materials/SolarSky.mat";

        // 赤経・赤緯(度) → 星の表の方向(黄道座標: X = 春分点、Y = 黄道北、Z = 黄経 90 度)。SolarSkyAuthoring.WorldDirection と同じ式。
        private static double[] Catalog(double ra,double dec){
            double r=ra*Math.PI/180,d=dec*Math.PI/180,e=EarthToMoonSky.ObliquityDegrees*Math.PI/180;
            double x=Math.Cos(d)*Math.Cos(r),y=Math.Cos(d)*Math.Sin(r),z=Math.Sin(d);
            return new[]{x,-y*Math.Sin(e)+z*Math.Cos(e),y*Math.Cos(e)+z*Math.Sin(e)};
        }

        private static double[] Apply(double[] rows,double x,double y,double z)=>new[]{
            rows[0]*x+rows[1]*y+rows[2]*z,rows[3]*x+rows[4]*y+rows[5]*z,rows[6]*x+rows[7]*y+rows[8]*z};

        private static double Dot(double[] a,double[] b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];

        [Test]
        public void WorldAxesPointAtTheCelestialPoleAndTheMoonDirection(){
            //ワールドの +Y は天の北極(赤緯 90 度)、+Z(月の向き)は天の赤道上の決めた赤経。回転は鏡映しにしない
            double[] rows=EarthToMoonSky.WorldToEclipticRows();
            Assert.That(Dot(Apply(rows,0,1,0),Catalog(0,90)),Is.EqualTo(1).Within(1e-12));
            Assert.That(Dot(Apply(rows,0,0,1),Catalog(EarthToMoonSky.MoonRightAscensionDegrees,0)),Is.EqualTo(1).Within(1e-12));
            for(int i=0;i<3;i++){
                for(int j=0;j<3;j++){
                    double dot=rows[i*3]*rows[j*3]+rows[i*3+1]*rows[j*3+1]+rows[i*3+2]*rows[j*3+2];
                    Assert.That(dot,Is.EqualTo(i==j?1:0).Within(1e-12));
                }
            }
            double determinant=rows[0]*(rows[4]*rows[8]-rows[5]*rows[7])-rows[1]*(rows[3]*rows[8]-rows[5]*rows[6])+rows[2]*(rows[3]*rows[7]-rows[4]*rows[6]);
            Assert.That(determinant,Is.EqualTo(1).Within(1e-12),"鏡映しにしない");
            //北極星(赤経 37.95 度、赤緯 89.26 度)はワールドの +Y の 1 度以内、ベテルギウス(88.79, 7.41)は +Z の 10 度以内
            double[] polaris=Catalog(37.95,89.26),betelgeuse=Catalog(88.79,7.41);
            Assert.That(Dot(Apply(rows,0,1,0),polaris),Is.GreaterThan(Math.Cos(1*Math.PI/180)));
            Assert.That(Dot(Apply(rows,0,0,1),betelgeuse),Is.GreaterThan(Math.Cos(10*Math.PI/180)));
        }

        [Test]
        public void StarfieldMaterialUsesTheSharedStarPartsWithTheEarthToMoonOrientation(){
            //空の材質は SolarSystem と同じ Shader・同じ星の表を使い(画像ではない)、向きだけ EarthToMoon のワールドに合わせる
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var solar=AssetDatabase.LoadAssetAtPath<Material>(SolarSkyMaterialPath);
            Assert.That(material,Is.Not.Null);Assert.That(solar,Is.Not.Null);
            Assert.That(material.shader,Is.SameAs(solar.shader));
            Assert.That(material.GetTexture("_SolarSkyCells"),Is.Not.Null);
            Assert.That(material.GetTexture("_SolarSkyCells"),Is.SameAs(solar.GetTexture("_SolarSkyCells")));
            Assert.That(material.GetTexture("_SolarSkyStars"),Is.SameAs(solar.GetTexture("_SolarSkyStars")));
            Assert.That(material.GetVector("_SolarSkyGrid"),Is.EqualTo(solar.GetVector("_SolarSkyGrid")));
            double[] rows=EarthToMoonSky.WorldToEclipticRows();
            for(int i=0;i<3;i++){
                Vector4 row=material.GetVector("_SolarSkyRow"+i);
                Assert.That(row.x,Is.EqualTo(rows[i*3]).Within(1e-6));
                Assert.That(row.y,Is.EqualTo(rows[i*3+1]).Within(1e-6));
                Assert.That(row.z,Is.EqualTo(rows[i*3+2]).Within(1e-6));
            }
            //デモ共通の SolarSky の材質は回転なし(ワールドが黄道座標)
            Assert.That(solar.GetVector("_SolarSkyRow0"),Is.EqualTo(new Vector4(1,0,0,0)));
            Assert.That(solar.GetVector("_SolarSkyRow1"),Is.EqualTo(new Vector4(0,1,0,0)));
            Assert.That(solar.GetVector("_SolarSkyRow2"),Is.EqualTo(new Vector4(0,0,1,0)));
        }
    }
}
