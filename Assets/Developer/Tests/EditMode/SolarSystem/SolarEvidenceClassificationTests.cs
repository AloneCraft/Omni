using System.IO;
using NUnit.Framework;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>既存SMB1入力を使うcatalog全件fixtureから呼ぶ、表示evidence訂正の外部観測テスト。</summary>
    public sealed class SolarEvidenceClassificationTests{
        [Test]
        public void HeightlessBodiesUseProceduralEvidenceWithoutChangingMeasuredBodies(){
            AssertEvidenceFromExistingCatalogBytes(File.ReadAllBytes(Path.Combine(Application.dataPath,"Omni/Demos/SolarSystem/Data/MinorBodies.bytes")));
        }
        // 既存catalog testの実SMB1 bytesを渡す。空binaryを自作して別catalogを試さない。
        public static void AssertEvidenceFromExistingCatalogBytes(byte[] minorBytes){
            SolarExplorationCatalog catalog=SolarExplorationCatalog.Create(minorBytes);
            foreach(SolarBody body in new[]{SolarBody.Io,SolarBody.Titan,SolarBody.Miranda,SolarBody.Umbriel,SolarBody.Oberon}){
                Assert.That(catalog.Get(SolarExplorationCatalog.IdOf(body)).SurfaceEvidence,Is.EqualTo(SurfaceEvidence.Procedural),body.ToString());
            }
            Assert.That(catalog.Get(SolarExplorationCatalog.IdOf(SolarBody.Europa)).SurfaceEvidence,Is.EqualTo(SurfaceEvidence.ImageEstimated));
            foreach(SolarBody body in new[]{SolarBody.Phobos,SolarBody.Deimos,SolarBody.Mimas}){
                Assert.That(catalog.Get(SolarExplorationCatalog.IdOf(body)).SurfaceEvidence,Is.EqualTo(SurfaceEvidence.MeasuredShape));
            }
            foreach(SolarBody body in new[]{SolarBody.Earth,SolarBody.Moon,SolarBody.Mercury,SolarBody.Mars}){
                Assert.That(catalog.Get(SolarExplorationCatalog.IdOf(body)).SurfaceEvidence,Is.EqualTo(SurfaceEvidence.MeasuredHeight));
            }
        }
    }
}
