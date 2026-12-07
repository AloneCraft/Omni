using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Development.ProjectMaintenance;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 外部デモのSceneを開いている間だけ品質レベルのURP資産を差し替える仕組みを、実際のSceneと資産で検証します。
    /// どのテストも最後に品質レベルのURP資産と記録を元へ戻します。
    /// </summary>
    public sealed class OmniScenePipelineSwitcherTests{
        private const string SkyboxScene=
            "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/CameraStacking/3D Skybox/3DSkybox.unity";
        private const string SamplesAssetPath=
            "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Settings/PackageSamplesURPAsset.asset";
        private const string SamplesForwardRendererPath=
            "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Settings/SamplesForwardRenderer.asset";
        private const string VerificationAssetPath="Assets/Developer/Verification/Core/Settings/OmniVerification_URP.asset";
        private RenderPipelineAsset m_Previous;
        private int m_PreviousAntiAliasing;
        private RenderPipelineAsset m_Samples;
        private RenderPipelineAsset m_Verification;
        private OmniScenePipelineRequirements m_Requirements;

        [SetUp]
        public void SetUp(){
            // テストランナーが差し替えたSceneで決め直してから、元の値を控えます。
            OmniScenePipelineSwitcher.Evaluate();
            this.m_Previous=QualitySettings.renderPipeline;
            this.m_PreviousAntiAliasing=QualitySettings.antiAliasing;
            this.m_Samples=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(SamplesAssetPath);
            this.m_Verification=AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(VerificationAssetPath);
            this.m_Requirements=OmniScenePipelineRequirements.Load();
            Assert.That(this.m_Samples,Is.Not.Null,SamplesAssetPath);
            Assert.That(this.m_Verification,Is.Not.Null,VerificationAssetPath);
            Assert.That(this.m_Requirements,Is.Not.Null,OmniScenePipelineRequirements.AssetPath);
            Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
            Assert.That(this.m_Previous,Is.Not.SameAs(this.m_Samples));
        }

        [TearDown]
        public void TearDown(){
            OmniScenePipelineSwitcher.ClearStateForTests();
            QualitySettings.renderPipeline=this.m_Previous;
            QualitySettings.antiAliasing=this.m_PreviousAntiAliasing;
        }

        [Test]
        public void Evaluate(){
            Scene scene=default;
            try{
                {
                    //デモのSceneを開くと、読み込む前にデモのURP資産へ切り替わる（サンプルの検査がErrorを出さない）
                    scene=EditorSceneManager.OpenScene(SkyboxScene,OpenSceneMode.Additive);
                    Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.True);
                    Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
                }
                {
                    //デモのSceneを閉じると元へ戻る
                    EditorSceneManager.CloseScene(scene,true);
                    scene=default;
                    OmniScenePipelineSwitcher.Evaluate();
                    Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                    Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
                }
            }finally{
                if(scene.IsValid()&&scene.isLoaded){
                    EditorSceneManager.CloseScene(scene,true);
                }
            }
        }

        [Test]
        public void Apply(){
            {
                //別々の資産を求めるSceneが並ぶと、Errorを出して切り替えない
                LogAssert.Expect(LogType.Error,new Regex("別々のURP資産"));
                OmniScenePipelineSwitcher.Apply(this.m_Requirements,new List<(RenderPipelineAsset,string)>{
                    (this.m_Samples,"Assets/A.unity"),(this.m_Verification,"Assets/B.unity")});
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
            }
            {
                //1つだけなら切り替わり、同じ要求をもう一度渡しても変わらない
                var required=new List<(RenderPipelineAsset,string)>{(this.m_Samples,"Assets/A.unity")};
                OmniScenePipelineSwitcher.Apply(this.m_Requirements,required);
                OmniScenePipelineSwitcher.Apply(this.m_Requirements,required);
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.True);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
            }
            {
                //他の処理（HubのPlay中の切替など）が変えている間は、要求が無くなっても触らない
                QualitySettings.renderPipeline=this.m_Verification;
                OmniScenePipelineSwitcher.Apply(this.m_Requirements,new List<(RenderPipelineAsset,string)>());
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.True);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Verification));
            }
            {
                //他の処理が戻した後は、要求が無ければ切替前の資産へ戻る
                QualitySettings.renderPipeline=this.m_Samples;
                OmniScenePipelineSwitcher.Apply(this.m_Requirements,new List<(RenderPipelineAsset,string)>());
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
            }
        }

        [Test]
        public void Restore(){
            {
                //切り替えていなければ何もしない
                OmniScenePipelineSwitcher.Restore();
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
            }
            {
                //切り替えていれば切替前の資産へ戻す
                this.SwitchToSamples();
                OmniScenePipelineSwitcher.Restore();
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
            }
            {
                //切替中にURPがMSAAをantiAliasingへ書き写しても、切替前の値へ戻す（終了時の保存に残さない）
                this.SwitchToSamples();
                if(this.m_PreviousAntiAliasing==2){
                    QualitySettings.antiAliasing=4;
                }else{
                    QualitySettings.antiAliasing=2;
                }

                OmniScenePipelineSwitcher.Restore();
                Assert.That(QualitySettings.antiAliasing,Is.EqualTo(this.m_PreviousAntiAliasing));
            }
        }

        [Test]
        public void FilterSavePaths(){
            string[] paths={"Assets/A.mat",OmniScenePipelineSwitcher.QualitySettingsPath,"ProjectSettings/GraphicsSettings.asset"};
            {
                //切り替えていなければそのまま保存する
                Assert.That(OmniScenePipelineSwitcher.FilterSavePaths(paths),Is.SameAs(paths));
            }
            {
                //切替中はQualitySettings.assetだけを保存から外す
                this.SwitchToSamples();
                Assert.That(OmniScenePipelineSwitcher.FilterSavePaths(paths),
                    Is.EqualTo(new[]{"Assets/A.mat","ProjectSettings/GraphicsSettings.asset"}));
            }
        }

        [Test]
        public void ForwardPlusWhileLoaded(){
            var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(SamplesForwardRendererPath);
            Assert.That(renderer,Is.Not.Null,SamplesForwardRendererPath);
            Assert.That(this.m_Requirements.RequiresForwardPlus(this.m_Samples),Is.True);
            Assert.That(renderer.renderingMode,Is.EqualTo(RenderingMode.Forward));
            {
                //デモの資産へ切り替えると、ForwardのRendererはメモリ上だけForward+になり、保存の対象にならない
                this.SwitchToSamples();
                Assert.That(renderer.renderingMode,Is.EqualTo(RenderingMode.ForwardPlus));
                Assert.That(EditorUtility.IsDirty(renderer),Is.False);
                string[] paths={"Assets/A.mat",SamplesForwardRendererPath};
                Assert.That(OmniScenePipelineSwitcher.FilterSavePaths(paths),Is.EqualTo(new[]{"Assets/A.mat"}));
            }
            {
                //元へ戻すとForwardへ戻る
                OmniScenePipelineSwitcher.Restore();
                Assert.That(renderer.renderingMode,Is.EqualTo(RenderingMode.Forward));
            }
        }

        [Test]
        public void SuspendForBuild(){
            //ビルドの最初に切替前の資産へ戻す
            this.SwitchToSamples();
            OmniScenePipelineSwitcher.SuspendForBuild();
            Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
            Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
        }

        [Test]
        public void ApplyLastSceneSetup(){
            {
                //前回の構成が読み込み済みのOmniのSceneだけなら切り替えない
                OmniScenePipelineSwitcher.ApplyLastSceneSetup(
                    "sceneSetups:\n- path: Assets/Developer/Verification/Core/Hub.unity\n  isLoaded: 1\n  isActive: 1\n  isSubScene: 0\n");
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
            }
            {
                //デモのSceneが読み込まれずに並ぶだけなら切り替えない
                OmniScenePipelineSwitcher.ApplyLastSceneSetup(
                    "sceneSetups:\n- path: "+SkyboxScene+"\n  isLoaded: 0\n  isActive: 0\n  isSubScene: 0\n");
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
            }
            {
                //前回の構成にデモのSceneが読み込み済みで残っていれば、復元の前に切り替える（CRLFでもよい）
                OmniScenePipelineSwitcher.ApplyLastSceneSetup(
                    "sceneSetups:\r\n- path: "+SkyboxScene+"\r\n  isLoaded: 1\r\n  isActive: 1\r\n  isSubScene: 0\r\n");
                Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.True);
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
            }
        }

        [Test]
        public void PrepareSceneRestoreAfterTests(){
            // 実行中のテストランナーの記録を壊さないよう、控えて最後に戻します。
            bool running=SessionState.GetBool(OmniScenePipelineSwitcher.TestRunKey,false);
            string remembered=SessionState.GetString(OmniScenePipelineSwitcher.UserRequirementKey,string.Empty);
            try{
                {
                    //テスト前のSceneに要求が無ければ切り替えない
                    SessionState.EraseString(OmniScenePipelineSwitcher.UserRequirementKey);
                    OmniScenePipelineSwitcher.PrepareSceneRestoreAfterTests();
                    Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.False);
                    Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Previous));
                }
                {
                    //テスト前のSceneがデモなら、Sceneを戻す前に切り替え、未保存のSceneだけの間は戻さない
                    SessionState.SetString(OmniScenePipelineSwitcher.UserRequirementKey,
                        AssetDatabase.AssetPathToGUID(SamplesAssetPath));
                    OmniScenePipelineSwitcher.PrepareSceneRestoreAfterTests();
                    Assert.That(OmniScenePipelineSwitcher.IsSwitched,Is.True);
                    Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
                    OmniScenePipelineSwitcher.Evaluate();
                    Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
                }
            }finally{
                SessionState.SetBool(OmniScenePipelineSwitcher.TestRunKey,running);
                if(string.IsNullOrEmpty(remembered)){
                    SessionState.EraseString(OmniScenePipelineSwitcher.UserRequirementKey);
                }else{
                    SessionState.SetString(OmniScenePipelineSwitcher.UserRequirementKey,remembered);
                }
            }
        }

        private void SwitchToSamples(){
            OmniScenePipelineSwitcher.Apply(this.m_Requirements,new List<(RenderPipelineAsset,string)>{
                (this.m_Samples,"Assets/A.unity")});
            Assert.That(QualitySettings.renderPipeline,Is.SameAs(this.m_Samples));
        }
    }
}
