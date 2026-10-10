using NUnit.Framework;
using UnityEngine;

namespace Omni.Celestial.Tests{
    /// <summary>
    /// 天体カタログのAuthoring値から不変Snapshotへ変換する契約を検証します。
    /// </summary>
    public sealed class CelestialCatalogSnapshotTests{
        [Test,Category("Unit")]
        public void TryCreate_同一内容は配列順に関係なく同じFingerprintになる(){
            CelestialBodyAuthoring sun=CreateSun();
            CelestialBodyAuthoring saturn=CreateSaturn();

            Assert.IsTrue(CelestialCatalogSnapshot.TryCreate(3,new[]{sun,saturn},out CelestialCatalogSnapshot first,out CelestialCatalogValidationResult firstValidation),firstValidation.ToDisplayString());
            Assert.IsTrue(CelestialCatalogSnapshot.TryCreate(3,new[]{saturn,sun},out CelestialCatalogSnapshot second,out CelestialCatalogValidationResult secondValidation),secondValidation.ToDisplayString());

            Assert.AreEqual(first.Fingerprint,second.Fingerprint);
            Assert.AreEqual(2,first.Count);
            Assert.IsTrue(first.TryGet("Saturn",out CelestialBodySnapshot body));
            Assert.AreEqual("Sun",body.Orbit.CentralBodyKey);
            Assert.IsTrue(first.TryGet("Sun",out CelestialBodySnapshot sunBody));
            Assert.IsTrue(Omni.Units.Mass.TryFromKilograms(
                "1988500000000000000000000000000",out Omni.Units.Mass expectedSunMass));
            Assert.AreEqual(expectedSunMass,sunBody.Physical.Mass,
                "Authoringのkg値は質量専用型のSI正規値として保持されます。");
        }

        [Test,Category("Unit")]
        public void TryCreate_定数の変更はFingerprintを変える(){
            CelestialBodyAuthoring sun=CreateSun();
            CelestialBodyAuthoring original=CreateSaturn();
            CelestialBodyAuthoring changed=new CelestialBodyAuthoring(
                "Saturn",
                "Saturn",
                "116460001",
                "568340000000000000000000000",
                "26.73",
                true,
                "Sun",
                "1433530000000",
                "929596608",
                "0.0565",
                "2.485");

            Assert.IsTrue(CelestialCatalogSnapshot.TryCreate(1,new[]{sun,original},out CelestialCatalogSnapshot first,out CelestialCatalogValidationResult firstValidation),firstValidation.ToDisplayString());
            Assert.IsTrue(CelestialCatalogSnapshot.TryCreate(1,new[]{sun,changed},out CelestialCatalogSnapshot second,out CelestialCatalogValidationResult secondValidation),secondValidation.ToDisplayString());

            Assert.AreNotEqual(first.Fingerprint,second.Fingerprint);
        }

        [Test,Category("Unit")]
        public void TryCreate_重複キーはSnapshotを作らず検証エラーを返す(){
            CelestialBodyAuthoring sun=CreateSun();
            CelestialBodyAuthoring duplicate=CreateSun();

            Assert.IsFalse(CelestialCatalogSnapshot.TryCreate(1,new[]{sun,duplicate},out CelestialCatalogSnapshot snapshot,out CelestialCatalogValidationResult validation));

            Assert.IsNull(snapshot);
            Assert.IsTrue(validation.Contains(CelestialCatalogValidationCode.DuplicateKey),validation.ToDisplayString());
        }

        [Test,Category("Unit")]
        public void TryCreate_未登録の中心天体はSnapshotを作らず検証エラーを返す(){
            CelestialBodyAuthoring saturn=CreateSaturn();

            Assert.IsFalse(CelestialCatalogSnapshot.TryCreate(1,new[]{saturn},out CelestialCatalogSnapshot snapshot,out CelestialCatalogValidationResult validation));

            Assert.IsNull(snapshot);
            Assert.IsTrue(validation.Contains(CelestialCatalogValidationCode.UnknownOrbitCenter),validation.ToDisplayString());
        }

        [Test,Category("Unit")]
        public void CatalogAsset_Editor設定から検証済みSnapshotを再生成できる(){
            CelestialCatalogAsset asset=ScriptableObject.CreateInstance<CelestialCatalogAsset>();
            try{
                asset.ConfigureForEditor(7,new[]{CreateSun(),CreateSaturn()});

                Assert.IsTrue(asset.TryCreateSnapshot(out CelestialCatalogSnapshot first,out CelestialCatalogValidationResult firstValidation),firstValidation.ToDisplayString());
                Assert.IsTrue(asset.TryCreateSnapshot(out CelestialCatalogSnapshot second,out CelestialCatalogValidationResult secondValidation),secondValidation.ToDisplayString());

                Assert.AreEqual(first.Fingerprint,second.Fingerprint);
                Assert.AreEqual(7,first.Revision);
            }finally{
                Object.DestroyImmediate(asset);
            }
        }


        [Test,Category("Unit")]
        public void SaturnRingSnapshot_ValidDimensions_CreateDefinedImmutableValue(){
            Assert.IsTrue(SaturnRingSnapshot.TryCreate(74658000.0,136780000.0,5000.0,out SaturnRingSnapshot snapshot,out string error),error);

            Assert.IsTrue(snapshot.IsDefined);
            Assert.AreEqual(74658000.0,snapshot.InnerRadiusMeters,1e-6);
            Assert.AreEqual(136780000.0,snapshot.OuterRadiusMeters,1e-6);
            Assert.AreEqual(5000.0,snapshot.VerticalHalfHeightMeters,1e-6);
        }

        [Test,Category("Unit")]
        public void SaturnRingSnapshot_DegenerateOrNonFiniteDimensions_DoNotCreate(){
            Assert.IsFalse(SaturnRingSnapshot.TryCreate(0.0,136780000.0,5000.0,out SaturnRingSnapshot zeroInner,out _));
            Assert.IsFalse(zeroInner.IsDefined);
            Assert.IsFalse(SaturnRingSnapshot.TryCreate(74658000.0,74658000.0,5000.0,out _,out _));
            Assert.IsFalse(SaturnRingSnapshot.TryCreate(74658000.0,double.PositiveInfinity,5000.0,out _,out _));
            Assert.IsFalse(SaturnRingSnapshot.TryCreate(74658000.0,136780000.0,-1.0,out _,out _));
        }
        private static CelestialBodyAuthoring CreateSun(){
            return new CelestialBodyAuthoring(
                "Sun",
                "Sun",
                "1392700000",
                "1988500000000000000000000000000",
                "7.25");
        }

        private static CelestialBodyAuthoring CreateSaturn(){
            return new CelestialBodyAuthoring(
                "Saturn",
                "Saturn",
                "116460000",
                "568340000000000000000000000",
                "26.73",
                true,
                "Sun",
                "1433530000000",
                "929596608",
                "0.0565",
                "2.485");
        }
    }
}
