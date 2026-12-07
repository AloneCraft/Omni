using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>声の「音」の印から声の加工への対応が、台詞台本の「音の扱い」どおりで、manifest の全台詞の印が既知であることを確かめます。</summary>
    public sealed class AsteriaVoiceTreatmentTests{
        private const string ManifestPath="Assets/Developer/Prototypes/Asteria/Audio/Voice/AsteriaVoiceManifest.json";

        /// <summary>manifest のすべての台詞の印が既知（未知の印は黙って加工なしになるので、ここで検出する）。</summary>
        [Test]
        public void EveryLineInTheManifestHasAKnownSound(){
            AsteriaVoiceManifest manifest=AsteriaVoiceManifest.Parse(File.ReadAllText(ManifestPath));
            Assert.That(manifest.Lines.Count,Is.GreaterThan(0));
            foreach(AsteriaVoiceLine line in manifest.Lines){
                Assert.That(AsteriaVoiceTreatment.IsKnown(line.Sound),Is.True,line.Id+" の印: "+line.Sound);
            }
        }

        /// <summary>無線は 300〜3,400 Hz。記録は加工なし。他の印は帯域が可聴域の内側で、下限が上限より低い。</summary>
        [Test]
        public void TreatmentsFollowTheScript(){
            AsteriaVoiceTreatmentSettings radio=AsteriaVoiceTreatment.For(AsteriaVoiceTreatment.Radio);
            Assert.That(radio.HighPassHz,Is.EqualTo(300f));
            Assert.That(radio.LowPassHz,Is.EqualTo(3400f));
            AsteriaVoiceTreatmentSettings record=AsteriaVoiceTreatment.For(AsteriaVoiceTreatment.Record);
            Assert.That(record.Reverb,Is.EqualTo(AudioReverbPreset.Off));
            Assert.That(record.Distortion,Is.EqualTo(0f));
            Assert.That(record.Gain,Is.EqualTo(1f));
            foreach(string sound in AsteriaVoiceTreatment.KnownSounds){
                AsteriaVoiceTreatmentSettings t=AsteriaVoiceTreatment.For(sound);
                Assert.That(t.HighPassHz,Is.InRange(10f,500f),sound);
                Assert.That(t.LowPassHz,Is.InRange(1000f,22000f),sound);
                Assert.That(t.HighPassHz,Is.LessThan(t.LowPassHz),sound);
                Assert.That(t.Gain,Is.InRange(0.5f,1.5f),sound);
            }
            // 小さな部屋（船内・艇内・ヘルメット）は残響がある。無線と記録は無い
            foreach(string room in new[]{AsteriaVoiceTreatment.Ship,AsteriaVoiceTreatment.Lander,AsteriaVoiceTreatment.Helmet}){
                Assert.That(AsteriaVoiceTreatment.For(room).Reverb,Is.Not.EqualTo(AudioReverbPreset.Off),room);
            }
            // 未知の印は加工なし（記録と同じ）
            Assert.That(AsteriaVoiceTreatment.IsKnown("unknown"),Is.False);
            Assert.That(AsteriaVoiceTreatment.For("unknown").LowPassHz,Is.EqualTo(record.LowPassHz));
        }
    }
}
