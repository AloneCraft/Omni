using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoon のビルドで外すキーワード(<see cref="EarthToMoonPlayerBuilder.UnusedKeywords"/>)を、EarthToMoon が本当に使わないことを確かめます。
    /// Scene と、Scene が使う Prefab のファイルの中身、EarthToMoon のコードを読みます(Scene は開きません)。
    /// どれかが落ちたら、その描き方を使い始めたので、UnusedKeywords から対応するキーワードを外してください。
    /// </summary>
    public sealed class EarthToMoonBuildKeywordTests{
        private const string CodeFolder="Assets/Omni/Demos/EarthToMoon/Runtime";

        private static string[] SceneAndPrefabTexts(){
            return AssetDatabase.GetDependencies(EarthToMoonSceneBuilder.ScenePath,true)
                .Where(path=>path.EndsWith(".unity",StringComparison.Ordinal)||path.EndsWith(".prefab",StringComparison.Ordinal))
                .Select(File.ReadAllText).ToArray();
        }

        private static string[] CodeTexts(){
            return Directory.GetFiles(CodeFolder,"*.cs",SearchOption.AllDirectories).Select(File.ReadAllText).ToArray();
        }

        [Test]
        public void TheListNamesEveryFamilyThatIsStripped(){
            CollectionAssert.IsSubsetOf(
                new[]{"LIGHTMAP_ON","DIRLIGHTMAP_COMBINED","SHADOWS_SHADOWMASK","LIGHTMAP_SHADOW_MIXING","FOG_LINEAR","LOD_FADE_CROSSFADE","_LIGHT_COOKIES","_DBUFFER_MRT3"},
                EarthToMoonPlayerBuilder.UnusedKeywords);
        }

        /// <summary>霧(FOG_*): Scene の霧は切ってあり、コードも霧を入れない。</summary>
        [Test]
        public void FogIsOff(){
            string scene=File.ReadAllText(EarthToMoonSceneBuilder.ScenePath);
            StringAssert.Contains("  m_Fog: 0",scene,"Scene の霧が入っている");
            foreach(string code in CodeTexts()){
                Assert.That(Regex.IsMatch(code,@"RenderSettings\.fog\s*=\s*true"),Is.False,"コードが霧を入れている");
            }
        }

        /// <summary>ライトマップ(LIGHTMAP_ON など): どの Renderer にもライトマップが割り当てられていない。</summary>
        [Test]
        public void NoRendererHasALightmap(){
            foreach(string text in SceneAndPrefabTexts()){
                foreach(Match match in Regex.Matches(text,@"m_LightmapIndex: (\d+)")){
                    int index=int.Parse(match.Groups[1].Value);
                    Assert.That(index==65535||index==65534,Is.True,"ライトマップが割り当てられた Renderer がある(m_LightmapIndex: "+index+")");
                }
            }
        }

        /// <summary>LOD の切り替えのぼかし(LOD_FADE_CROSSFADE): LODGroup が無く、コードも作らない。</summary>
        [Test]
        public void NoLodGroup(){
            foreach(string text in SceneAndPrefabTexts()){
                StringAssert.DoesNotContain("\nLODGroup:",text,"LODGroup がある");
            }
            foreach(string code in CodeTexts()){
                StringAssert.DoesNotContain("LODGroup",code,"コードが LODGroup を使っている");
            }
        }

        /// <summary>ライトのクッキー(_LIGHT_COOKIES): どの Light にもクッキーが無く、コードも付けない。</summary>
        [Test]
        public void NoLightCookie(){
            foreach(string text in SceneAndPrefabTexts()){
                Assert.That(Regex.IsMatch(text,@"m_Cookie: \{fileID: [1-9]"),Is.False,"クッキーの付いた Light がある");
            }
            foreach(string code in CodeTexts()){
                Assert.That(Regex.IsMatch(code,@"\.cookie\s*="),Is.False,"コードが Light にクッキーを付けている");
            }
        }

        /// <summary>デカール(_DBUFFER_*): DecalProjector が無く、コードも作らない。</summary>
        [Test]
        public void NoDecalProjector(){
            string script=AssetDatabase.FindAssets("t:MonoScript DecalProjector")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(path=>path.EndsWith("/DecalProjector.cs",StringComparison.Ordinal));
            Assert.That(script,Is.Not.Null,"URP の DecalProjector.cs が見つからない");
            string guid=AssetDatabase.AssetPathToGUID(script);
            foreach(string text in SceneAndPrefabTexts()){
                StringAssert.DoesNotContain(guid,text,"DecalProjector がある");
            }
            foreach(string code in CodeTexts()){
                StringAssert.DoesNotContain("DecalProjector",code,"コードが DecalProjector を使っている");
            }
        }
    }
}
