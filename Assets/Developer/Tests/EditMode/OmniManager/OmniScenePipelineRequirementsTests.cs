using System.Collections.Generic;
using NUnit.Framework;
using Omni.Development.ProjectMaintenance;
using UnityEditor;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests{
    /// <summary>外部デモのSceneが前提にするURP資産の登録表を検証します。</summary>
    public sealed class OmniScenePipelineRequirementsTests{
        private const string SamplesFolder="Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples";
        private const string SamplesAssetPath=SamplesFolder+"/SharedAssets/Settings/PackageSamplesURPAsset.asset";
        private const string PcHighAssetPath="Assets/Settings/PC/PC_High.asset";
        private RenderPipelineAsset m_Samples;
        private RenderPipelineAsset m_PcHigh;

        [SetUp]
        public void SetUp(){
            this.m_Samples=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(SamplesAssetPath);
            this.m_PcHigh=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(PcHighAssetPath);
            Assert.That(this.m_Samples,Is.Not.Null,SamplesAssetPath);
            Assert.That(this.m_PcHigh,Is.Not.Null,PcHighAssetPath);
        }

        [Test]
        public void Load(){
            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            Assert.That(requirements,Is.Not.Null,OmniScenePipelineRequirements.AssetPath);
            {
                //URP Package SamplesのSceneはすべてPackageSamplesURPAssetを前提にする
                string[] guids=AssetDatabase.FindAssets("t:Scene",new[]{SamplesFolder});
                Assert.That(guids,Has.Length.EqualTo(18));
                foreach(string guid in guids){
                    string path=AssetDatabase.GUIDToAssetPath(guid);
                    Assert.That(requirements.Resolve(path),Is.SameAs(this.m_Samples),path);
                }
            }
            {
                //OmniのSceneは登録しない
                Assert.That(requirements.Resolve("Assets/Developer/Verification/Core/Hub.unity"),Is.Null);
                Assert.That(requirements.Resolve("Assets/Scenes/Terminal/TerminalScene.unity"),Is.Null);
            }
        }

        [Test]
        public void Resolve(){
            var entries=new List<OmniScenePipelineRequirements.Entry>{
                new OmniScenePipelineRequirements.Entry("Assets/Demo",this.m_PcHigh),
                new OmniScenePipelineRequirements.Entry("Assets/Demo/Sample/",this.m_Samples),
                new OmniScenePipelineRequirements.Entry("Assets/Empty/",null)
            };
            {
                //フォルダーの下のSceneはその資産に当たる
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,"Assets/Demo/A.unity"),Is.SameAs(this.m_PcHigh));
            }
            {
                //複数当たるときは最も深いフォルダーを使い、区切り文字は\でもよい
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,"Assets/Demo/Sample/B.unity"),Is.SameAs(this.m_Samples));
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,"Assets\\Demo\\Sample\\B.unity"),Is.SameAs(this.m_Samples));
            }
            {
                //名前の前方一致だけのフォルダー（DemoX）には当たらない
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,"Assets/DemoX/C.unity"),Is.Null);
            }
            {
                //資産が空の登録、空のパス、未保存のSceneは当たらない
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,"Assets/Empty/D.unity"),Is.Null);
                Assert.That(OmniScenePipelineRequirements.Resolve(entries,string.Empty),Is.Null);
                Assert.That(OmniScenePipelineRequirements.Resolve(null,"Assets/Demo/A.unity"),Is.Null);
            }
        }

        [Test]
        public void Contains(){
            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            Assert.That(requirements,Is.Not.Null);
            {
                //登録表の資産ならtrue
                Assert.That(requirements.Contains(this.m_Samples),Is.True);
            }
            {
                //製品のPC_Highとnullはfalse
                Assert.That(requirements.Contains(this.m_PcHigh),Is.False);
                Assert.That(requirements.Contains(null),Is.False);
            }
        }
    }
}
