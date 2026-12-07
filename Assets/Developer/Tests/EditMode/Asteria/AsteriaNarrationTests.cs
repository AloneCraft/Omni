using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace Omni.Asteria.Tests{
    /// <summary>語り（声の manifest、時計、字幕）が、実際の manifest・音声と、時刻・シーク・重なりの約束どおりであることを確かめます。</summary>
    public sealed class AsteriaNarrationTests{
        private const string Folder="Assets/Developer/Prototypes/Asteria/Audio/Voice";
        private AsteriaVoiceManifest manifest;

        [SetUp]
        public void Load(){
            this.manifest=AsteriaVoiceManifest.Parse(File.ReadAllText(Folder+"/AsteriaVoiceManifest.json"));
        }

        /// <summary>実際の manifest: 69 台詞、重ならず、時刻は昇順で 600 秒の物語の中。クレジットは 4 人。</summary>
        [Test]
        public void RealManifestIsConsistent(){
            Assert.That(this.manifest.Lines.Count,Is.EqualTo(69));
            Assert.That(this.manifest.Credits.Count,Is.EqualTo(4));
            Assert.That(this.manifest.Credits.All(c=>c.StartsWith("VOICEVOX:")),Is.True);
            Assert.That(this.manifest.Duration,Is.InRange(500,600));
            for(int i=1;i<this.manifest.Lines.Count;i++){Assert.That(this.manifest.Lines[i].Start,Is.GreaterThanOrEqualTo(this.manifest.Lines[i-1].End-1e-9));}
        }

        /// <summary>全台詞に、同じ名前の音声（ogg）があり、取り込まれている。</summary>
        [Test]
        public void EveryLineHasAnImportedClip(){
            foreach(AsteriaVoiceLine line in this.manifest.Lines){
                var clip=AssetDatabase.LoadAssetAtPath<UnityEngine.AudioClip>(Folder+"/"+line.File);
                Assert.That(clip,Is.Not.Null,line.Id);
                // 取り込み後の長さは manifest の秒数と近い（Vorbis の符号化が末尾に最大 0.1 秒ほどの余白を足すので、短くはならず、0.15 秒まで長い）。
                // 余白が次の台詞の頭へ食い込んでも、再生は台詞ごとに切り替わる（AsteriaNarration.StartCurrent）ので聞こえない
                Assert.That(clip.length,Is.InRange((float)line.Seconds-0.05f,(float)line.Seconds+0.15f),line.Id);
            }
        }

        /// <summary>台詞の開始ちょうどは含み、終わりちょうどは含まない。隙間では null。</summary>
        [Test]
        public void ActiveAtUsesHalfOpenIntervals(){
            AsteriaVoiceLine first=this.manifest.Lines[0];
            Assert.That(this.manifest.ActiveAt(first.Start-0.001),Is.Null);
            Assert.That(this.manifest.ActiveAt(first.Start),Is.SameAs(first));
            Assert.That(this.manifest.ActiveAt(first.End-0.001),Is.SameAs(first));
            Assert.That(this.manifest.ActiveAt(first.End),Is.Not.SameAs(first));
            Assert.That(this.manifest.ActiveAt(this.manifest.Duration),Is.Null);
            Assert.That(this.manifest.ActiveAt(-5),Is.Null);
        }

        /// <summary>時計: 進めると台詞が変わるときだけ LineChanged が立ち、シークで途中へ飛ぶと Offset が頭からの位置になる。</summary>
        [Test]
        public void TimelineReportsChangesAndOffsets(){
            var timeline=new AsteriaNarrationTimeline(this.manifest);
            AsteriaVoiceLine first=this.manifest.Lines[0];
            timeline.Seek(first.Start-0.1);
            Assert.That(timeline.Current,Is.Null);
            timeline.Advance(0.05);
            Assert.That(timeline.LineChanged,Is.False);
            timeline.Advance(0.1);
            Assert.That(timeline.Current,Is.SameAs(first));
            Assert.That(timeline.LineChanged,Is.True);
            Assert.That(timeline.Offset,Is.EqualTo(0.05).Within(1e-9));
            timeline.Advance(0.1);
            Assert.That(timeline.LineChanged,Is.False,"同じ台詞の間は変わらない");
            timeline.Seek(first.Start+1.5);
            Assert.That(timeline.Current,Is.SameAs(first));
            Assert.That(timeline.LineChanged,Is.False,"同じ台詞の中へのシークは二重に始めない");
            Assert.That(timeline.Offset,Is.EqualTo(1.5).Within(1e-9));
            // 逆向きのシーク（前の台詞へ）
            AsteriaVoiceLine later=this.manifest.Lines[10];
            timeline.Seek(later.Start+0.2);
            Assert.That(timeline.Current,Is.SameAs(later));
            timeline.Seek(first.Start+0.1);
            Assert.That(timeline.Current,Is.SameAs(first));
            Assert.That(timeline.LineChanged,Is.True);
            // 不正な入力
            double before=timeline.Time;
            timeline.Advance(0);timeline.Advance(-1);timeline.Advance(double.NaN);
            Assert.That(timeline.Time,Is.EqualTo(before));
            Assert.Throws<ArgumentOutOfRangeException>(()=>timeline.Seek(double.NaN));
            timeline.Seek(-10);
            Assert.That(timeline.Time,Is.EqualTo(0));
            timeline.Seek(this.manifest.Duration+1);
            Assert.That(timeline.Finished,Is.True);
        }

        /// <summary>字幕: 英語は manifest の文、日本語は語り以外に【話者】を付ける。台詞が無ければ空。</summary>
        [Test]
        public void SubtitleFollowsTheLanguageRules(){
            AsteriaVoiceLine narration=this.manifest.Lines.First(l=>l.IsNarration);
            AsteriaVoiceLine spoken=this.manifest.Lines.First(l=>!l.IsNarration);
            Assert.That(AsteriaNarration.Subtitle(narration,true),Is.EqualTo(narration.Ja));
            Assert.That(AsteriaNarration.Subtitle(spoken,true),Is.EqualTo("【"+spoken.Speaker+"】"+spoken.Ja));
            Assert.That(AsteriaNarration.Subtitle(spoken,false),Is.EqualTo(spoken.En));
            Assert.That(AsteriaNarration.Subtitle(null,true),Is.Empty);
        }

        /// <summary>壊れた manifest は黙って通さない（重なり・必須項目の欠け・根の型）。</summary>
        [Test]
        public void MalformedManifestsAreRejected(){
            Assert.Throws<FormatException>(()=>AsteriaVoiceManifest.Parse("[]"));
            Assert.Throws<FormatException>(()=>AsteriaVoiceManifest.Parse("{}"));
            string line(string id,double start,double seconds)=>$"{{\"id\":\"{id}\",\"speaker\":\"a\",\"sound\":\"x\",\"ja\":\"j\",\"en\":\"e\",\"file\":\"{id}.ogg\",\"start\":{start},\"seconds\":{seconds}}}";
            Assert.Throws<FormatException>(()=>AsteriaVoiceManifest.Parse("{\"lines\":["+line("a",0,5)+","+line("b",4,2)+"]}"),"重なり");
            Assert.DoesNotThrow(()=>AsteriaVoiceManifest.Parse("{\"lines\":["+line("a",0,5)+","+line("b",5,2)+"]}"));
            Assert.Throws<FormatException>(()=>AsteriaVoiceManifest.Parse("{\"lines\":[{\"id\":\"a\"}]}"));
        }
    }
}
