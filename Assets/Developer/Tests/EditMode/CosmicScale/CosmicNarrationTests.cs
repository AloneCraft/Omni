using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale のナレーション（VOICEVOX）。台本の段が梯子にあること、台詞が時間順に収まること、声の Ogg が台本どおりに生成されていること
    /// （台本を直したのに声を作り直し忘れない）、Scene に台詞が全部結び付いていること、鳴らす台詞を選ぶ規則。
    /// </summary>
    public sealed class CosmicNarrationTests{
        [Serializable]private sealed class ScriptFile{public List<ScriptCue> cues=new List<ScriptCue>();}
        [Serializable]private sealed class ScriptCue{public string id,stage,ja;public float p;}
        [Serializable]private sealed class ManifestFile{public string credit,scriptSha256;public double totalSeconds;public List<ManifestLine> lines=new List<ManifestLine>();}
        [Serializable]private sealed class ManifestLine{public string id,file,sha256;public double start,seconds,room,speedScale;}

        private static string Path_(string relative)=>Path.GetFullPath(Path.Combine(Application.dataPath,"..",relative));
        private static ScriptFile Script()=>JsonUtility.FromJson<ScriptFile>(File.ReadAllText(Path_(CosmicScaleSceneBuilder.VoiceScriptPath)));
        private static ManifestFile Manifest()=>JsonUtility.FromJson<ManifestFile>(File.ReadAllText(Path_(CosmicScaleSceneBuilder.VoiceFolder+"/CosmicScaleVoiceManifest.json")));
        private static string Sha256(string path)=>Sha256(File.ReadAllBytes(path));
        private static string Sha256(byte[] bytes){
            using var sha=System.Security.Cryptography.SHA256.Create();
            return string.Concat(sha.ComputeHash(bytes).Select(b=>b.ToString("x2")));
        }
        // 台本の改行は git の設定で LF にも CRLF にもなる。記録は LF の台本で取ってあるので、改行だけをそろえて比べる。
        private static readonly System.Text.Encoding s_Bytes=System.Text.Encoding.GetEncoding(28591);
        private static string ScriptSha256()=>Sha256(s_Bytes.GetBytes(
            s_Bytes.GetString(File.ReadAllBytes(Path_(CosmicScaleSceneBuilder.VoiceScriptPath))).Replace("\r\n","\n")));

        [Test]
        public void EveryCueStageIsOnTheLadderAndIdsAreUnique(){
            ScriptFile script=Script();
            Assert.That(script.cues,Is.Not.Empty);
            Assert.That(script.cues.Select(c=>c.id).Distinct().Count(),Is.EqualTo(script.cues.Count),"台詞の id は一意");
            foreach(ScriptCue cue in script.cues){
                Assert.That(CosmicCatalog.IndexOf(cue.stage),Is.GreaterThanOrEqualTo(0),cue.id+" の段 "+cue.stage+" が梯子にない");
                Assert.That(cue.p,Is.InRange(0f,1f),cue.id);
                Assert.That(cue.ja,Is.Not.Null.And.Not.Empty,cue.id);
            }
            // 全段に少なくとも 1 つ台詞がある（無言の段を作らない）。
            var stages=new HashSet<string>(script.cues.Select(c=>c.stage));
            for(int i=0;i<CosmicCatalog.Count;i++){Assert.That(stages,Does.Contain(CosmicCatalog.All[i].Id),"台詞の無い段: "+CosmicCatalog.All[i].Id);}
        }

        [Test]
        public void VoicesAreGeneratedFromTheCurrentScriptAndFitBeforeTheNextCue(){
            ScriptFile script=Script();ManifestFile manifest=Manifest();
            Assert.That(manifest.scriptSha256,Is.EqualTo(ScriptSha256()),
                "台本が声の生成のあとに変わっている（Tools/Generate-CosmicScaleVoice.py で作り直す）");
            Assert.That(manifest.credit,Is.EqualTo(CosmicScaleNarration.Credit),"声のクレジット（画面・動画の説明）");
            var byId=manifest.lines.ToDictionary(l=>l.id);
            Assert.That(byId.Count,Is.EqualTo(script.cues.Count),"台本の台詞と生成した声の数");
            foreach(ScriptCue cue in script.cues){
                Assert.That(byId.TryGetValue(cue.id,out ManifestLine line),Is.True,cue.id+" の声が無い");
                string file=Path_(CosmicScaleSceneBuilder.VoiceFolder+"/"+line.file);
                Assert.That(File.Exists(file),Is.True,file);
                Assert.That(Sha256(file),Is.EqualTo(line.sha256),cue.id+" の声のファイルが生成した記録と違う");
                Assert.That(line.seconds,Is.LessThanOrEqualTo(line.room+1e-6),cue.id+" は次の台詞の前に終わらない");
            }
            var ordered=manifest.lines.OrderBy(l=>l.start).ToList();
            for(int i=0;i+1<ordered.Count;i++){Assert.That(ordered[i].start+ordered[i].seconds,Is.LessThanOrEqualTo(ordered[i+1].start+1e-6),ordered[i].id+" と次の台詞が重なる");}
            Assert.That(ordered[ordered.Count-1].start+ordered[ordered.Count-1].seconds,Is.LessThanOrEqualTo(manifest.totalSeconds+1e-6));
        }

        [Test]
        public void NarrationIsNotSpedUpToFitTheScreen(){
            // 画面の段が短く、台詞を速めて収めると、画面と合わなかった（2026-10-21 のユーザーの指摘）。段を台詞に合わせ、話す速さはほぼ 1.0 のままにする。
            foreach(ManifestLine line in Manifest().lines){
                Assert.That(line.speedScale,Is.LessThanOrEqualTo(1.1+1e-9),line.id+" の話す速さ");
            }
        }

        [Test]
        public void OpeningCueDoesNotMentionTheQuarks(){
            ScriptCue first=Script().cues.OrderBy(c=>CosmicScaleNarration.StartOf(new CosmicScaleNarration.Cue{stage=c.stage,p=c.p})).First();
            Assert.That(first.ja,Is.EqualTo("陽子から宇宙の果てまで。"));
        }

        [Test]
        public void ActiveCueIsTheLastOneThatHasStarted(){
            double[] starts={0.02,1.08,2.08,2.5};
            Assert.That(CosmicScaleNarration.ActiveIndex(starts,0),Is.EqualTo(-1),"最初の台詞の前");
            Assert.That(CosmicScaleNarration.ActiveIndex(starts,0.02),Is.EqualTo(0));
            Assert.That(CosmicScaleNarration.ActiveIndex(starts,1.5),Is.EqualTo(1));
            Assert.That(CosmicScaleNarration.ActiveIndex(starts,2.5),Is.EqualTo(3));
            Assert.That(CosmicScaleNarration.ActiveIndex(starts,99),Is.EqualTo(3));
            Assert.That(CosmicScaleNarration.ActiveIndex(new[]{-1.0,0.5},0.7),Is.EqualTo(1),"段が無い台詞は選ばない");
        }

        [Test]
        public void VoiceArgumentDisablesTheNarration(){
            Assert.That(CosmicScaleNarration.IsDisabledByArguments(new[]{"x","cosmic-voice=0"},""),Is.True);
            Assert.That(CosmicScaleNarration.IsDisabledByArguments(new[]{"cosmic-voice=off"},""),Is.True);
            Assert.That(CosmicScaleNarration.IsDisabledByArguments(new[]{"cosmic-voice=1"},""),Is.False);
            Assert.That(CosmicScaleNarration.IsDisabledByArguments(new string[0],""),Is.False);
        }

        [Test]
        public void SceneHoldsEveryCueWithItsVoice(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                CosmicScaleNarration narration=null;
                foreach(GameObject root in scene.GetRootGameObjects()){narration??=root.GetComponentInChildren<CosmicScaleNarration>(true);}
                Assert.That(narration,Is.Not.Null,"Scene にナレーションがない（CosmicScaleSceneBuilder で作り直す）");
                ScriptFile script=Script();
                Assert.That(narration.Cues.Count,Is.EqualTo(script.cues.Count));
                foreach(CosmicScaleNarration.Cue cue in narration.Cues){Assert.That(cue.clip,Is.Not.Null,cue.id);}
                Assert.That(narration.Cues.Select(c=>c.id).OrderBy(x=>x),Is.EqualTo(script.cues.Select(c=>c.id).OrderBy(x=>x)));
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
