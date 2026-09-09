using System.Globalization;
using NUnit.Framework;
using Omni.Core;
using Omni.Celestial;
using UnityEditor;
using UnityEngine;

namespace Omni.Galaxy.Tests{
    /// <summary>
    /// 天体カタログの整合性を検証します。
    /// <para>
    /// 特に重要なのはキャプションの倍率表記との整合です。「木星は地球の11倍」と
    /// 書きたくなりますが実際は10.97倍で、"over 11x"と書くと事実誤認になります。
    /// 動画は事実として受け取られるため、数値は機械的に検証します。
    /// </para>
    /// </summary>
    public class GalaxyBodyCatalog{
        [Test,Category("Unit")]public void Bodies(){
            {
                //必須の5天体が含まれるテスト
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet("Moon",out _));
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet("Earth",out _));
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet("Jupiter",out _));
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet("Saturn",out _));
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet("Sun",out _));
            }
            {
                //直径の昇順に並んでいるテスト。Lineupの配置順がこの並びに依存している
                GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
                for(int i=1;i<bodies.Length;i++){
                    Assert.IsTrue(bodies[i].DiameterMeters>bodies[i-1].DiameterMeters,
                        $"{bodies[i].Key} は {bodies[i-1].Key} より大きい必要があります");
                }
            }
            {
                //直径が正の有限値であるテスト
                GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
                for(int i=0;i<bodies.Length;i++){
                    Assert.IsTrue(bodies[i].DiameterMeters>Omni.Logical.Scalar.Zero);
                    Assert.IsTrue(Omni.Logical.Scalar.TryScaleByPowerOfTwo(bodies[i].DiameterMeters,-1,out Omni.Logical.Scalar expectedRadius));
                    Assert.AreEqual(expectedRadius,bodies[i].RadiusMeters);
                }
            }
            {
                //キーが重複していないテスト
                GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
                for(int i=0;i<bodies.Length;i++){
                    for(int j=i+1;j<bodies.Length;j++){
                        Assert.AreNotEqual(bodies[i].Key,bodies[j].Key);
                    }
                }
            }
        }
        [Test,Category("Integration")]
        public void PhysicalValues_共有CelestialSnapshotと既存SaturnRingAuthoringから導出される(){
            Assert.IsTrue(CelestialCatalogRuntime.TryGetSnapshot(out CelestialCatalogSnapshot catalog,out string catalogError),catalogError);
            Assert.AreEqual(10,catalog.Count);

            GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
            Assert.AreEqual(GalaxyPresentationCatalog.Bodies.Length,bodies.Length);
            for(int i=0;i<bodies.Length;i++){
                GalaxyBodyInfo body=bodies[i];
                Assert.IsTrue(catalog.TryGet(body.Key,out CelestialBodySnapshot shared),body.Key);
                Assert.AreEqual(shared.Physical.DiameterMeters,body.DiameterMeters,body.Key);
                Assert.AreEqual(ToFloat(shared.Physical.AxialTiltDegrees),body.AxialTiltDegrees,1e-6f,body.Key);
                Assert.IsTrue(GalaxyPresentationCatalog.TryGet(body.Key,out GalaxyBodyPresentation presentation),body.Key);
                Assert.AreEqual(presentation.Key,body.Presentation.Key);
            }

            Assert.IsTrue(SaturnRingSnapshotProvider.TryGetSnapshot(out SaturnRingSnapshot ring,out string ringError),ringError);
            Assert.AreEqual(74658000.0,ring.InnerRadiusMeters,1e-6);
            Assert.AreEqual(136780000.0,ring.OuterRadiusMeters,1e-6);

            Assert.IsTrue(catalog.TryGet("Moon",out CelestialBodySnapshot moon));
            Assert.IsTrue(catalog.TryGet("Earth",out CelestialBodySnapshot earth));
            Assert.AreEqual(moon.Orbit.SemiMajorAxisMeters,Omni.Galaxy.GalaxyBodyCatalog.EarthMoonDistanceMeters);
            Assert.AreEqual(earth.Orbit.SemiMajorAxisMeters,Omni.Galaxy.GalaxyBodyCatalog.SunEarthDistanceMeters);
        }

        [Test,Category("Unit")]public void AlbedoTexturePath(){
            {
                //全天体のアルベドテクスチャが実在するテスト
                GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
                for(int i=0;i<bodies.Length;i++){
                    var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(bodies[i].AlbedoTexturePath);
                    Assert.IsNotNull(texture,$"{bodies[i].Key} のテクスチャが見つかりません: {bodies[i].AlbedoTexturePath}");
                }
            }
            {
                //発光テクスチャを指定している天体はそれも実在するテスト
                GalaxyBodyInfo[] bodies=Omni.Galaxy.GalaxyBodyCatalog.Bodies;
                for(int i=0;i<bodies.Length;i++){
                    if(string.IsNullOrEmpty(bodies[i].EmissionTexturePath)){
                        continue;
                    }

                    var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(bodies[i].EmissionTexturePath);
                    Assert.IsNotNull(texture,$"{bodies[i].Key} の発光テクスチャが見つかりません: {bodies[i].EmissionTexturePath}");
                }
            }
            {
                //星空と土星の環のテクスチャが実在するテスト
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Texture2D>(Omni.Galaxy.GalaxyPresentationCatalog.StarfieldTexturePath));
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Texture2D>(Omni.Galaxy.GalaxyPresentationCatalog.SaturnRingTexturePath));
            }
        }

        [Test,Category("Unit")]public void DiameterRatio(){
            {
                //木星と地球の比が約11倍であるテスト。キャプションは"11x"と表示するので
                //四捨五入した結果が11でなければ文言を直す必要がある
                float ratio=Omni.Galaxy.GalaxyBodyCatalog.DiameterRatio("Jupiter","Earth");
                Assert.AreEqual(11,Mathf.Round(ratio),
                    $"木星/地球の比は{ratio:0.00}です。キャプションの倍率表記を見直してください");
                Assert.Less(ratio,11.0f,"実際は11倍未満なので\"over 11x\"とは書けません");
            }
            {
                //太陽と地球の比が約109倍であるテスト
                float ratio=Omni.Galaxy.GalaxyBodyCatalog.DiameterRatio("Sun","Earth");
                Assert.AreEqual(109,Mathf.Round(ratio),
                    $"太陽/地球の比は{ratio:0.00}です。キャプションの倍率表記を見直してください");
            }
            {
                //地球と月の比が約3.7倍であるテスト
                float ratio=Omni.Galaxy.GalaxyBodyCatalog.DiameterRatio("Earth","Moon");
                Assert.AreEqual(3.7f,Mathf.Round(ratio*10.0f)*0.1f,0.05f);
            }
            {
                //土星と地球の比が約9.1倍であるテスト
                float ratio=Omni.Galaxy.GalaxyBodyCatalog.DiameterRatio("Saturn","Earth");
                Assert.AreEqual(9.1f,Mathf.Round(ratio*10.0f)*0.1f,0.05f);
            }
        }

        [Test,Category("Unit")]public void SaturnRingInnerRadiusRatio(){
            {
                //環の内縁が外縁より内側にあるテスト
                Assert.Less(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingInnerRadiusRatio,
                    Omni.Galaxy.GalaxyBodyCatalog.SaturnRingOuterRadiusRatio);
            }
            {
                //環が土星本体より外側にあるテスト（内縁が半径1倍より大きい）
                Assert.Greater(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingInnerRadiusRatio,1.0f);
            }
            {
                //環の直径が270,000km超であるテスト。キャプションの"over 270,000 km"と整合させる
                Assert.IsTrue(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingOuterRadiusMeters,1,out Omni.Logical.Scalar ringDiameter));
                float ringDiameterKm=ToFloat(DivideOrThrow(ringDiameter,MetersPerKilometer));
                Assert.Greater(ringDiameterKm,270000.0f,
                    $"環の直径は{ringDiameterKm:#,0}kmです。キャプションの数値を見直してください");
            }
            {
                //比が実寸から正しく導出されるテスト。メッシュ生成がこの比を使う
                GalaxyBodyInfo saturn=Omni.Galaxy.GalaxyBodyCatalog.Get("Saturn");
                float expectedOuter=ToFloat(DivideOrThrow(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingOuterRadiusMeters,saturn.RadiusMeters));
                Assert.AreEqual(expectedOuter,Omni.Galaxy.GalaxyBodyCatalog.SaturnRingOuterRadiusRatio,1e-6f);
            }
        }

        [Test,Category("Unit")]public void EarthMoonDistanceMeters(){
            {
                //地球と月の距離が384,400kmであるテスト。キャプションと直結している
                float km=ToFloat(DivideOrThrow(Omni.Galaxy.GalaxyBodyCatalog.EarthMoonDistanceMeters,MetersPerKilometer));
                Assert.AreEqual(384400.0f,km,1.0f);
                Assert.AreEqual("384,400",km.ToString("#,0",CultureInfo.InvariantCulture));
            }
            {
                //1天文単位が1.496億kmであるテスト
                float millionKm=ToFloat(DivideOrThrow(Omni.Galaxy.GalaxyBodyCatalog.SunEarthDistanceMeters,MetersPerBillion));
                Assert.AreEqual(149.6f,millionKm,0.1f);
            }
            {
                //距離が天体の直径よりずっと大きいテスト（島の配置が破綻しないこと）
                GalaxyBodyInfo earth=Omni.Galaxy.GalaxyBodyCatalog.Get("Earth");
                Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.EarthMoonDistanceMeters>MultiplyOrThrow(earth.DiameterMeters,10.0f));
            }
        }
        private static readonly Omni.Logical.Scalar MetersPerKilometer=Parse("1000");
        private static readonly Omni.Logical.Scalar MetersPerBillion=Parse("1000000000");

        private static Omni.Logical.Scalar Parse(string text){
            Assert.IsTrue(Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value));
            return value;
        }

        private static Omni.Logical.Scalar DivideOrThrow(in Omni.Logical.Scalar numerator,in Omni.Logical.Scalar denominator){
            Assert.IsTrue(Omni.Logical.Scalar.TryDivide(numerator,denominator,out Omni.Logical.Scalar result));
            return result;
        }

        private static Omni.Logical.Scalar MultiplyOrThrow(in Omni.Logical.Scalar value,float factor){
            Assert.IsTrue(Omni.Logical.Scalar.TryFromFloat(factor,out Omni.Logical.Scalar logicalFactor));
            Assert.IsTrue(Omni.Logical.Scalar.TryMultiply(value,logicalFactor,out Omni.Logical.Scalar result));
            return result;
        }

        private static float ToFloat(in Omni.Logical.Scalar value){
            Assert.IsTrue(value.TryToFloat(out float result));
            return result;
        }
    }
}
