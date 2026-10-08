using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 保存済みのPoseBakeが、EarthToMoon.unityでそれを参照する側の保存値(Demo DirectorのScene・Timeline・内容ハッシュと、BakePlaybackControllerの照合値)でTryValidateを通ることを検証します
    /// (Logicalを192ビットへ広げたときにlimbだけ3本にしてヘッダーを128/32のまま残し、PrecisionMismatchでベイク再生が常に棄却されていた)。
    /// 再生時はEarthToMoonDirector.SelectSequenceがDirectorの保存値をBakePlaybackControllerへ渡し、それより前(Edit ModeのTimelineの評価)はControllerの保存値が使われます。
    /// どちらもSceneにしか無いため、Sceneを開かずにYAMLから読みます。
    /// </summary>
    public sealed class EarthToMoonPoseBakeTests{
        private readonly struct Expectation{
            public readonly string Owner,SceneGuid,SourceGuid,ContentHash;
            public Expectation(string owner,string sceneGuid,string sourceGuid,string contentHash){this.Owner=owner;this.SceneGuid=sceneGuid;this.SourceGuid=sourceGuid;this.ContentHash=contentHash;}
        }

        [Test]
        public void SavedBakesPassSceneExpectations(){
            string[] guids=AssetDatabase.FindAssets("t:PoseBake");
            Assert.That(guids,Is.Not.Empty,"PoseBake資産が1件もありません");
            List<Expectation> expectations=SceneExpectations(EarthToMoonSceneBuilder.ScenePath);
            foreach(string guid in guids){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                var bake=AssetDatabase.LoadAssetAtPath<L.PoseBake>(path);
                Assert.That(bake,Is.Not.Null,path);
                List<Expectation> referencing=ReferencingExpectations(expectations,path);
                Assert.That(referencing,Is.Not.Empty,path+"を参照するSceneの期待値がありません(新しいSceneのPoseBakeなら、その期待値の読み方をこのテストへ足す)");
                foreach(Expectation expected in referencing){
                    bool valid=bake.TryValidate(expected.SceneGuid,expected.SourceGuid,expected.ContentHash,out L.PoseBakeRejection rejection);
                    Assert.That(rejection,Is.Not.EqualTo(L.PoseBakeRejection.PrecisionMismatch),path+" / "+expected.Owner);
                    Assert.That(valid,Is.True,path+" / "+expected.Owner+": "+rejection);
                }
            }
        }

        /// <summary>Demo Directorの本編と月側確認区間の期待値と、BakePlaybackControllerの照合値を読みます。</summary>
        private static List<Expectation> SceneExpectations(string scenePath){
            string[] blocks=File.ReadAllText(scenePath).Split(new[]{"\n--- "},StringSplitOptions.None);
            List<Dictionary<string,string>> directors=ComponentFields(blocks,typeof(EarthToMoonDirector));
            Assert.That(directors.Count,Is.EqualTo(1),scenePath+"のEarthToMoonDirectorの数");
            Dictionary<string,string> director=directors[0];
            string sceneGuid=Field(director,"m_SceneGuid");
            //PoseBakeのm_SceneGuidと比べるのはこの保存値なので、実際のSceneのGUIDと一致していなければ照合が意味を持たない
            Assert.That(sceneGuid,Is.EqualTo(AssetDatabase.AssetPathToGUID(scenePath)),"m_SceneGuid");
            var expectations=new List<Expectation>{
                new Expectation("EarthToMoonDirector(本編)",sceneGuid,Field(director,"m_MainGuid"),Field(director,"m_MainHash")),
                new Expectation("EarthToMoonDirector(月側確認区間)",sceneGuid,Field(director,"m_PreviewGuid"),Field(director,"m_PreviewHash")),
            };
            List<Dictionary<string,string>> controllers=ComponentFields(blocks,typeof(L.BakePlaybackController));
            Assert.That(controllers,Is.Not.Empty,scenePath+"にBakePlaybackControllerがありません");
            foreach(Dictionary<string,string> controller in controllers){
                expectations.Add(new Expectation("BakePlaybackController",Field(controller,"m_ExpectedSceneGuid"),Field(controller,"m_ExpectedSourceGuid"),Field(controller,"m_ExpectedContentHash")));
            }
            return expectations;
        }

        /// <summary>このPoseBakeをクリップに持つTimelineを照合先にしている期待値を返します。</summary>
        private static List<Expectation> ReferencingExpectations(List<Expectation> expectations,string bakePath){
            var referencing=new List<Expectation>();
            foreach(Expectation expectation in expectations){
                string timeline=AssetDatabase.GUIDToAssetPath(expectation.SourceGuid);
                Assert.That(timeline,Is.Not.Empty,expectation.Owner+"のTimelineが見つかりません: "+expectation.SourceGuid);
                if(Array.IndexOf(AssetDatabase.GetDependencies(timeline,false),bakePath)>=0){referencing.Add(expectation);}
            }
            return referencing;
        }

        /// <summary>Sceneのブロックのうち、指定した型のMonoBehaviourごとに直下の値を読みます。</summary>
        private static List<Dictionary<string,string>> ComponentFields(string[] blocks,Type type){
            string reference="m_Script: {fileID: 11500000, guid: "+ScriptGuid(type)+", type: 3}";
            var found=new List<Dictionary<string,string>>();
            foreach(string block in blocks){
                if(block.Contains(reference)){found.Add(TopLevelFields(block));}
            }
            return found;
        }

        private static string ScriptGuid(Type type){
            foreach(string guid in AssetDatabase.FindAssets(type.Name+" t:MonoScript")){
                var script=AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));
                if(script!=null&&script.GetClass()==type){return guid;}
            }
            Assert.Fail(type.Name+"のMonoScriptが見つかりません");
            return null;
        }

        /// <summary>MonoBehaviour直下(字下げ2)の「キー: 値」を読みます。</summary>
        private static Dictionary<string,string> TopLevelFields(string block){
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string raw in block.Split('\n')){
                string line=raw.TrimEnd('\r');
                if(!line.StartsWith("  m_",StringComparison.Ordinal)){continue;}
                int colon=line.IndexOf(':');
                if(colon<0){continue;}
                fields[line.Substring(2,colon-2)]=line.Substring(colon+1).Trim();
            }
            return fields;
        }

        private static string Field(Dictionary<string,string> fields,string name){
            Assert.That(fields.TryGetValue(name,out string value)&&!string.IsNullOrEmpty(value),Is.True,"保存値"+name+"が空です");
            return value;
        }
    }
}
