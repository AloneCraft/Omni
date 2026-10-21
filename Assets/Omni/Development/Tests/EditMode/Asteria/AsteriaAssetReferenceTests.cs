using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Asteria.Editor;
using UnityEditor;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 資産の参照（GUID）の契約。GUID が 2 つの .meta で重複すると、Editor の取り込みの順で参照先が変わり、別の Editor（Player ビルドの複製プロジェクト）では参照が空になる
    /// （2026-10-18: AsteriaWorld.json.meta が OmniConversionGuarantees.json.meta と同じ GUID で、web ティアの Player が寸法表を失い起動時に例外を出し続けた）。
    /// </summary>
    public sealed class AsteriaAssetReferenceTests{
        [Test]
        public void NoTwoMetaFilesShareAGuid(){
            var owners=new Dictionary<string,string>();
            var duplicates=new List<string>();
            var pattern=new Regex(@"^guid:\s*([0-9a-f]{32})",RegexOptions.Multiline);
            foreach(string meta in Directory.EnumerateFiles("Assets","*.meta",SearchOption.AllDirectories)){
                Match match=pattern.Match(File.ReadAllText(meta));
                if(!match.Success){continue;}
                string guid=match.Groups[1].Value;
                if(owners.TryGetValue(guid,out string first)){duplicates.Add(guid+": "+first+" と "+meta.Replace('\\','/'));}
                else{owners.Add(guid,meta.Replace('\\','/'));}
            }
            Assert.IsEmpty(duplicates,"GUID が重複している .meta があります:\n"+string.Join("\n",duplicates));
        }

        [Test]
        public void TheSceneReferencesTheWorldTableByItsOwnGuid(){
            string scene=File.ReadAllText(AsteriaSceneBuilder.ScenePath);
            Match match=Regex.Match(scene,@"m_World:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})");
            Assert.IsTrue(match.Success,"Scene に AsteriaShading.m_World の参照がありません。");
            string path=AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
            Assert.AreEqual(AsteriaWorld.AssetPath,path,"Scene の m_World の GUID が寸法表（AsteriaWorld.json）を指していません（空なら Player は寸法表を失う）。");
        }

        /// <summary>
        /// 都市・リング・名所（スパイアと副塔）の 3 つがキットのカタログを参照する。参照が無いと Player はキットの外装・リング・副塔を描かない
        /// （2026-10-22: Scene の一括整形で 3 つとも失われ、Player のスモークで外装が 0 三角形になった）。
        /// </summary>
        [Test]
        public void TheSceneReferencesTheKitCatalogFromTheCityRingAndLandmarks(){
            string scene=File.ReadAllText(AsteriaSceneBuilder.ScenePath);
            MatchCollection matches=Regex.Matches(scene,@"m_KitCatalog:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})");
            Assert.AreEqual(3,matches.Count,"m_KitCatalog の参照が 3 つ（AsteriaCity・AsteriaRingDetail・AsteriaLandmarks）ありません。");
            foreach(Match match in matches){
                Assert.AreEqual(AsteriaKitCatalogBuilder.CatalogPath,AssetDatabase.GUIDToAssetPath(match.Groups[1].Value),"m_KitCatalog の GUID がマスターのカタログを指していません。");
            }
        }
    }
}
