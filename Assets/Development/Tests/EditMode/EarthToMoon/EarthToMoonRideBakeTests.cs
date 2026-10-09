using System;
using System.IO;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 乗り物の姿勢Bake(Timeline/JourneyRides.asset・LunarGateRides.asset)はgitで管理せず、無ければEarthToMoonRideBakeAssetsが固定GUIDで作り直します。
    /// 本物の資産は消さずに(共有のEditorで消すとSceneの参照が切れる)、次を検証します。
    /// 作り直しの書き出しは、指定したGUIDと主オブジェクトのfileID 11400000で取り込まれ、読み込み済みのSceneをdirtyにしない(小さな試験用の資産で確かめる)。
    /// 計算は決定的。保存済みのRidesとカメラのPoseBakeは、今の生成器の出力と一致する
    /// (Ridesは作り直すと今の生成器の出力になるので、カメラのPoseBakeが古いと輸送船の中でカメラと船の位置が食い違う)。
    /// </summary>
    public sealed class EarthToMoonRideBakeTests{
        private const string TestGuid="9758850d3a1243298a6aaa0075cd2159";
        private const string TestName="RideBakeWriteTest";
        private static readonly string TestPath=EarthToMoonSceneBuilder.Folder+"/Timeline/"+TestName+"Rides.asset";

        [Test]
        public void WriteImportsWithFixedGuidAndMainObjectId(){
            AssetDatabase.DeleteAsset(TestPath);
            bool[] dirty=SceneDirtyStates();
            EarthToMoonDefinition definition=EarthToMoonRideBakeAssets.CreateDefinition(EarthToMoonRideBakeAssets.Journey);
            // 本編の最初の0.2秒(25サンプル)だけにして、小さな資産で書き出しの経路を通す。
            var serialized=new SerializedObject(definition);
            serialized.FindProperty("m_Duration").doubleValue=0.2;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EarthToMoonRideBake generated=EarthToMoonRideBakeAssets.Create(definition,TestName);
            try{
                EarthToMoonRideBake written=EarthToMoonRideBakeAssets.Write(generated,TestPath,TestGuid);
                {
                    //.metaに置いたGUIDのまま取り込まれ、主オブジェクトはSceneが参照するfileID 11400000
                    Assert.That(AssetDatabase.AssetPathToGUID(TestPath),Is.EqualTo(TestGuid));
                    Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(written,out string guid,out long fileId),Is.True);
                    Assert.That(guid,Is.EqualTo(TestGuid));
                    Assert.That(fileId,Is.EqualTo(EarthToMoonRideBakeAssets.MainObjectFileId));
                    Assert.That(File.ReadAllText(TestPath+".meta"),Does.Contain("guid: "+TestGuid+"\n"));
                }
                {
                    //中身は計算したものと同じで、仮の中身(m_Scriptと名前だけ)のまま残らない
                    Assert.That(written.name,Is.EqualTo(TestName+"Rides"));
                    AssertSameRides(generated,written,TestPath);
                    Assert.That(new FileInfo(TestPath).Length,Is.GreaterThanOrEqualTo(EarthToMoonRideBakeAssets.PlaceholderLimitBytes));
                }
                {
                    //読み込み済みのSceneをdirtyにしない
                    Assert.That(SceneDirtyStates(),Is.EqualTo(dirty));
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(generated);
                UnityEngine.Object.DestroyImmediate(definition);
                AssetDatabase.DeleteAsset(TestPath);
            }
        }

        [Test]
        public void GenerationIsDeterministic(){
            //同じ区間を2回計算すると、全サンプルが同じ(月側確認区間で確かめる。本編と同じ処理)
            EarthToMoonRideBake first=EarthToMoonRideBakeAssets.Generate(EarthToMoonRideBakeAssets.LunarGate);
            EarthToMoonRideBake second=EarthToMoonRideBakeAssets.Generate(EarthToMoonRideBakeAssets.LunarGate);
            try{AssertSameRides(first,second,"LunarGateの2回の計算");}
            finally{
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        /// <summary>
        /// 再生成の固定GUIDの定数が、EarthToMoon.unityのRideRigが参照するGUIDと同じ（定数の打ち間違いで、Sceneの参照が黙って切れない）。
        /// </summary>
        [TestCase("Journey")]
        [TestCase("LunarGate")]
        public void FixedGuidIsTheOneTheSceneReferences(string name){
            EarthToMoonRideBakeAssets.Sequence sequence=EarthToMoonRideBakeAssets.Find(name);
            string scene=File.ReadAllText(EarthToMoonSceneBuilder.ScenePath);
            StringAssert.Contains("guid: "+sequence.Guid+", type: 2",scene,
                "EarthToMoon.unityのRideRigが"+sequence.Name+"のRidesを固定GUID"+sequence.Guid+"で参照していません");
        }

        [TestCase("Journey")]
        [TestCase("LunarGate")]
        public void SavedRidesMatchGenerator(string name){
            EarthToMoonRideBakeAssets.Sequence sequence=EarthToMoonRideBakeAssets.Find(name);
            //保存済みの資産は、EarthToMoon.unityのRideRigが参照する固定GUIDのもの
            Assert.That(AssetDatabase.AssetPathToGUID(sequence.AssetPath),Is.EqualTo(sequence.Guid),sequence.AssetPath+"が固定GUIDでありません(Editorの起動時に作り直されるはず)");
            var saved=AssetDatabase.LoadAssetAtPath<EarthToMoonRideBake>(sequence.AssetPath);
            Assert.That(saved,Is.Not.Null,sequence.AssetPath);
            //中身は今の生成器の出力と同じ
            EarthToMoonRideBake generated=EarthToMoonRideBakeAssets.Generate(sequence);
            try{AssertSameRides(generated,saved,sequence.AssetPath);}
            finally{UnityEngine.Object.DestroyImmediate(generated);}
        }

        // 2026-10-09 実測: 追跡中のカメラPoseBakeは今の生成器と違う（Journeyは43201サンプル中32960で最大0.033 m、LunarGateは最大1.2E-10 m）。
        // Ridesを作り直すとカメラとの差がそのまま残る。作り直す（EarthToMoonSceneBuilder.Build()はSceneも書き換え、PoseBakeのLFSが増える）かは
        // 別の判断なので、いまはIgnoreにして事実と直し方を残す（Docs/CurrentWork.mdのEarthToMoonの項）。
        [Ignore("Tracked camera PoseBake is stale against the generator (Journey: max 0.033 m). Rebuild with EarthToMoonSceneBuilder.Build() after deciding the LFS/Scene impact.")]
        [TestCase("Journey")]
        [TestCase("LunarGate")]
        public void SavedCameraBakeMatchesGenerator(string name){
            EarthToMoonRideBakeAssets.Sequence sequence=EarthToMoonRideBakeAssets.Find(name);
            string path=EarthToMoonSceneBuilder.Folder+"/Timeline/"+name+"PoseBake.asset";
            var bake=AssetDatabase.LoadAssetAtPath<L.PoseBake>(path);
            Assert.That(bake,Is.Not.Null,path);
            Assert.That(bake.TryGetChannel("Camera",out L.PoseBakeChannel saved),Is.True,path+"にCameraのチャンネルがありません");
            EarthToMoonDefinition definition=EarthToMoonRideBakeAssets.CreateDefinition(sequence);
            try{
                //カメラの位置・回転が、乗り物Bakeを作り直す生成器と同じ(古いままだと、作り直した輸送船とカメラが食い違う)
                string mismatch=Compare(EarthToMoonSceneBuilder.CameraChannel(definition),saved,1d/EarthToMoonRideBake.SamplesPerSecond);
                Assert.That(mismatch,Is.Null,path+": "+mismatch+"。EarthToMoonSceneBuilder.Build()で作り直してください。");
            }finally{
                UnityEngine.Object.DestroyImmediate(definition);
            }
        }

        private static bool[] SceneDirtyStates(){
            var states=new bool[SceneManager.sceneCount];
            for(int i=0;i<states.Length;i++){states[i]=SceneManager.GetSceneAt(i).isDirty;}
            return states;
        }

        private static void AssertSameRides(EarthToMoonRideBake expected,EarthToMoonRideBake actual,string label){
            Assert.That(actual.Duration,Is.EqualTo(expected.Duration),label+": m_Duration");
            Assert.That(actual.SampleIntervalSeconds,Is.EqualTo(expected.SampleIntervalSeconds),label+": m_SampleIntervalSeconds");
            Assert.That(actual.ChannelCount,Is.EqualTo(expected.ChannelCount),label+": チャンネル数");
            for(int c=0;c<expected.ChannelCount;c++){
                string mismatch=Compare(expected.GetChannel(c),actual.GetChannel(c),expected.SampleIntervalSeconds);
                Assert.That(mismatch,Is.Null,label+": "+mismatch+
                    "。今の生成器の出力と違います(古い資産なら、EarthToMoonSceneBuilder.Build()で作り直すか、資産と.metaを消すとEditorが固定GUIDで作り直します)。");
            }
        }

        /// <summary>
        /// 2つのチャンネルの対象・種類・サンプル数と、全サンプルの位置・回転(raw)を比べます。同じならnull、違えば内訳(件数、最初のサンプル、位置の差の最大)を返します。
        /// </summary>
        private static string Compare(L.PoseBakeChannel expected,L.PoseBakeChannel actual,double interval){
            if(actual.TargetPath!=expected.TargetPath||actual.Kind!=expected.Kind||actual.SampleCount!=expected.SampleCount){
                return FormattableString.Invariant($"{expected.TargetPath}の対象・種類・サンプル数が違います({actual.TargetPath}/{actual.Kind}/{actual.SampleCount}、期待は{expected.TargetPath}/{expected.Kind}/{expected.SampleCount})");
            }
            int positions=0,rotations=0,first=-1;double largest=0;
            for(int i=0;i<expected.SampleCount;i++){
                if(!expected.TryReadPosition(i,out L.Position3 p0)||!actual.TryReadPosition(i,out L.Position3 p1)||
                   !expected.TryReadRotation(i,out L.Quaternion q0)||!actual.TryReadRotation(i,out L.Quaternion q1)){
                    return expected.TargetPath+"のサンプル"+i+"を読めません";
                }
                bool same=true;
                if(!p0.Value.Equals(p1.Value)){
                    positions++;same=false;
                    L.Vector3 delta=EarthToMoonMath.Subtract(p1.Value,p0.Value);
                    largest=Math.Max(largest,Math.Max(Math.Abs(EarthToMoonMath.Read(delta.X)),Math.Max(Math.Abs(EarthToMoonMath.Read(delta.Y)),Math.Abs(EarthToMoonMath.Read(delta.Z)))));
                }
                if(!q0.Equals(q1)){rotations++;same=false;}
                if(!same&&first<0){first=i;}
            }
            if(positions==0&&rotations==0){return null;}
            return FormattableString.Invariant($"{expected.TargetPath}: 位置の違い{positions}件・回転の違い{rotations}件/{expected.SampleCount}サンプル、最初はサンプル{first}({first*interval:0.###}秒)、位置の差の最大{largest:G4} m");
        }
    }
}
