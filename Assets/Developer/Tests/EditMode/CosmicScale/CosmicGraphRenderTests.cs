using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// デモの天体の Shader Graph 版が、手書きのシェーダーと同じ絵になること（利用者に示す見本が、変換できるだけでなく同じ見た目で動く証拠）。
    /// CosmicScale の Scene（Logical の配置・Scene BRG・主カメラの状態）に依存しないよう、空の Scene に天体の球（CosmicScale と同じメッシュ）と
    /// カメラだけを置き（終わったら、開いていた Scene の構成と Shader の全体の値を元へ戻す）、時間 0 に固定した global で、同じ材質の値のまま Shader だけを手書き↔Graph に替えて標準描画で撮って画素で比べる。
    /// Radial（Play・Scene BRG）の描画は DevelopmentDocs/RadialGenerator.md「Shader Graph の変換できる範囲」の撮影で確かめている。
    /// </summary>
    public sealed class CosmicGraphRenderTests{
        private const string Materials="Assets/Omni/Demos/CosmicScale/Materials/";
        private static readonly string Graphs=CosmicScaleSceneBuilder.ShaderFolder+"/Graphs/";
        // 失敗したときに見比べられるよう、両方の絵を残す（Temp は追跡しない）。
        private const string EvidenceFolder="Temp/CosmicGraphRenderTests";

        // 平均の差（線形、0〜1）。同じ式を別の書き方で書いた分の丸めだけを許す（1/255 = 0.0039 の約半分）。
        private const float MaximumMeanDifference=0.002f;
        private const int MinimumCoveredPixels=50000;

        // このテストは Scene と Shader の全体の値を一時的に変える。同じ実行の後続のテストへ残さないことを、各テストの前後で確かめる。
        // 全体の値は、テストが書く値（表示 0、時間 0）と違う目印を先に入れておき、終わった後に目印へ戻っていることを見る。
        // CosmicScaleDirector.WriteGlobals が値を変える Shader の全体の値（テクスチャは Director の状態から同じ値を書くだけなので含めない）。
        private static readonly string[] GlobalVectors={"_CosmicTime","_CosmicKeyLight","_CosmicRingEye","_CosmicRingAnchor","_CosmicSky"};
        private static readonly string[] GlobalVectorArrays={"_CosmicState","_CosmicLensNeighbors","_CosmicLensFade"};
        private const float DebugViewMarker=3f;
        private static readonly Vector4 TimeMarker=new Vector4(123f,2.05f,123f,0f);
        private string m_ScenesBefore;
        private float m_DebugViewBefore;
        private Vector4 m_TimeBefore;

        [SetUp]
        public void RememberEditorState(){
            this.m_ScenesBefore=DescribeLoadedScenes();
            this.m_DebugViewBefore=Shader.GetGlobalFloat("_CosmicDebugView");
            this.m_TimeBefore=Shader.GetGlobalVector("_CosmicTime");
            Shader.SetGlobalFloat("_CosmicDebugView",DebugViewMarker);
            Shader.SetGlobalVector("_CosmicTime",TimeMarker);
        }

        [TearDown]
        public void EditorStateIsRestored(){
            string scenesAfter=DescribeLoadedScenes();
            float debugViewAfter=Shader.GetGlobalFloat("_CosmicDebugView");
            Vector4 timeAfter=Shader.GetGlobalVector("_CosmicTime");
            // 目印は、確かめた結果に関わらず、テストの前の値へ戻す。
            Shader.SetGlobalFloat("_CosmicDebugView",this.m_DebugViewBefore);
            Shader.SetGlobalVector("_CosmicTime",this.m_TimeBefore);
            Assert.That(scenesAfter,Is.EqualTo(this.m_ScenesBefore),"テストの前に読み込まれていた Scene へ戻っていません");
            Assert.That(debugViewAfter,Is.EqualTo(DebugViewMarker),"_CosmicDebugView がテストの前の値へ戻っていません");
            Assert.That(timeAfter,Is.EqualTo(TimeMarker),"_CosmicTime がテストの前の値へ戻っていません");
        }

        private static string DescribeLoadedScenes(){
            var text=new System.Text.StringBuilder();
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                text.Append('[').Append(scene.path).Append("|loaded=").Append(scene.isLoaded).Append("|dirty=").Append(scene.isDirty).Append(']');
            }
            return text.Append(" active=").Append(SceneManager.GetActiveScene().path).ToString();
        }

        // 保存済みの小さな Scene（検証用の Lit の Scene）。開いていた Scene へ戻ることを確かめるために開く。
        private const string SavedScene="Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/03_Lit.unity";

        /// <summary>
        /// 保存済みの Scene を開いた状態で流しても、終わった後にその Scene が開いていること。
        /// 空の名前の無い Scene へ置き換えたままにすると、同じ実行の後続のテストが、前のテストの開いた Scene を失う。
        /// </summary>
        [Test]
        public void LeavesTheLoadedSceneAsItWas(){
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try{
                EditorSceneManager.OpenScene(SavedScene,OpenSceneMode.Single);
                string before=DescribeLoadedScenes();
                this.ShaderGraphLooksTheSameAsTheHandWrittenShader("Earth",11.0,"CosmicPlanetLit.shader","CosmicEarth.shadergraph");
                Assert.That(DescribeLoadedScenes(),Is.EqualTo(before),"開いていた Scene へ戻っていません");
            }finally{
                if(setup!=null&&setup.Length>0){EditorSceneManager.RestoreSceneManagerSetup(setup);}
                else{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
            }
        }

        [TestCase("Moon",10.0,"CosmicPlanetLit.shader","CosmicMoon.shadergraph")]
        [TestCase("Earth",11.0,"CosmicPlanetLit.shader","CosmicEarth.shadergraph")]
        [TestCase("Neptune",12.0,"CosmicGasGiant.shader","CosmicGasGiant.shadergraph")]
        [TestCase("Jupiter",13.0,"CosmicGasGiant.shader","CosmicGasGiant.shadergraph")]
        [TestCase("Saturn",14.0,"CosmicGasGiant.shader","CosmicGasGiant.shadergraph")]
        public void ShaderGraphLooksTheSameAsTheHandWrittenShader(string body,double u,string handShader,string graphShader){
            Material material=AssetDatabase.LoadAssetAtPath<Material>(Materials+body+".mat");
            Shader hand=AssetDatabase.LoadAssetAtPath<Shader>(CosmicScaleSceneBuilder.ShaderFolder+"/"+handShader);
            Shader graph=AssetDatabase.LoadAssetAtPath<Shader>(Graphs+graphShader);
            Mesh sphere=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.SphereMeshPath);
            // Unity の物の有無は Unity の null 判定で確かめる（DevelopmentDocs/Verification.md「証拠の原則」。NUnit の Is.Not.Null は生きた物を null と誤ることがある）。
            Assert.That(material!=null,Is.True,body);
            Assert.That(hand!=null,Is.True,handShader);
            Assert.That(graph!=null,Is.True,graphShader);
            Assert.That(sphere!=null,Is.True,CosmicScaleSceneBuilder.SphereMeshPath);
            Assert.That(ShaderUtil.ShaderHasError(hand),Is.False,handShader);
            Assert.That(ShaderUtil.ShaderHasError(graph),Is.False,graphShader);
            // デモの材質（アセット）は Graph を使っている（手書き版へ戻っていないこと）。月の球の材質（Moon.mat）は CosmicScale の Scene では使わない
            // （Scene の月はデモ共通の月の Prefab の VG の地形で描く）ので、手書きのまま。
            if(body!="Moon"){Assert.That(material.shader,Is.SameAs(graph),body+": デモの材質が Graph（"+graphShader+"）を使っていません");}

            // Shader のバリアントを非同期でコンパイルしている間は、そのバリアントの物体が描かれない。同期でコンパイルさせる。
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            var handMaterial=new Material(hand){hideFlags=HideFlags.HideAndDontSave};
            handMaterial.CopyPropertiesFromMaterial(material);
            var graphMaterial=new Material(graph){hideFlags=HideFlags.HideAndDontSave};
            graphMaterial.CopyPropertiesFromMaterial(material);
            // 開いている Scene の構成と、下で書く Shader の全体の値を覚えておき、終わったら戻す（同じ実行の後続のテストへ残さない）。
            SceneSetup[] sceneSetup=EditorSceneManager.GetSceneManagerSetup();
            float previousDebugView=Shader.GetGlobalFloat("_CosmicDebugView");
            var previousVectors=new Vector4[GlobalVectors.Length];
            for(int i=0;i<GlobalVectors.Length;i++){previousVectors[i]=Shader.GetGlobalVector(GlobalVectors[i]);}
            var previousArrays=new Vector4[GlobalVectorArrays.Length][];
            for(int i=0;i<GlobalVectorArrays.Length;i++){previousArrays[i]=Shader.GetGlobalVectorArray(GlobalVectorArrays[i]);}
            try{
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var cameraObject=new GameObject("GraphRenderCamera");
                var camera=cameraObject.AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                camera.fieldOfView=30;camera.nearClipPlane=0.1f;camera.farClipPlane=100;
                cameraObject.transform.position=new Vector3(0,0,-2.2f);
                var bodyObject=new GameObject("GraphRenderBody");
                bodyObject.AddComponent<MeshFilter>().sharedMesh=sphere;
                var renderer=bodyObject.AddComponent<MeshRenderer>();

                // 時間 0 の global（時間・主光源・各段の表示）。CosmicScale の Edit Mode の撮影（editgrab）と同じ値。
                var state=new CosmicShotState(CosmicCatalog.Count);
                CosmicShot.Evaluate(CosmicLayout.Default,u,state);
                CosmicScaleDirector.WriteGlobals(state,0,new Vector4[CosmicScaleDirector.MaxBodies]);
                Shader.SetGlobalFloat("_CosmicDebugView",0);

                // 最初の描画は、Shader のバリアントの準備やテクスチャの読み込みの途中の絵になることがあるので、両方を 1 回ずつ描いてから測る。
                foreach(Material warmUp in new[]{handMaterial,graphMaterial}){renderer.sharedMaterial=warmUp;CosmicScaleAutomation.RenderLinear(camera);}
                renderer.sharedMaterial=handMaterial;
                float[] handPixels=CosmicScaleAutomation.RenderLinear(camera);
                CosmicScaleAutomation.RenderPng(camera,EvidenceFolder,body+"_hand");
                renderer.sharedMaterial=graphMaterial;
                float[] graphPixels=CosmicScaleAutomation.RenderLinear(camera);
                CosmicScaleAutomation.RenderPng(camera,EvidenceFolder,body+"_graph");
                Assert.That(graphPixels.Length,Is.EqualTo(handPixels.Length));

                int covered=0;double sum=0;float worst=0;
                for(int i=0;i<handPixels.Length;i+=3){
                    float brightness=Mathf.Max(handPixels[i],Mathf.Max(handPixels[i+1],handPixels[i+2]));
                    if(brightness<0.01f){continue;}
                    covered++;
                    for(int c=0;c<3;c++){
                        float difference=Mathf.Abs(handPixels[i+c]-graphPixels[i+c]);
                        sum+=difference;worst=Mathf.Max(worst,difference);
                    }
                }
                Assert.That(covered,Is.GreaterThan(MinimumCoveredPixels),body+": 手書き版で天体が写っていません（段 u="+u+"）");
                double mean=sum/(covered*3.0);
                Assert.That(mean,Is.LessThan(MaximumMeanDifference),
                    body+": Graph 版と手書き版の平均の差 "+mean.ToString("0.00000")+"（最大 "+worst.ToString("0.000")+"、写った画素 "+covered+"）");
            }finally{
                Object.DestroyImmediate(handMaterial);
                Object.DestroyImmediate(graphMaterial);
                ShaderUtil.allowAsyncCompilation=previousAsync;
                Shader.SetGlobalFloat("_CosmicDebugView",previousDebugView);
                for(int i=0;i<GlobalVectors.Length;i++){Shader.SetGlobalVector(GlobalVectors[i],previousVectors[i]);}
                // 一度も書かれていない配列（null）は、戻す値が無いのでそのままにする。
                for(int i=0;i<GlobalVectorArrays.Length;i++){
                    if(previousArrays[i]!=null&&previousArrays[i].Length>0){Shader.SetGlobalVectorArray(GlobalVectorArrays[i],previousArrays[i]);}
                }
                // 元の構成へ戻す。元が名前の無い Scene だけ（構成が空）のときは戻す先が無いので、置いた物を残さないよう空の Scene にする。
                if(sceneSetup!=null&&sceneSetup.Length>0){EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);}
                else{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
            }
        }
    }
}
