using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// デモの天体の Shader Graph 版が、手書きのシェーダーと同じ絵になること（利用者に示す見本が、変換できるだけでなく同じ見た目で動く証拠）。
    /// CosmicScale の Scene（Logical の配置・Scene BRG・主カメラの状態）に依存しないよう、空の Scene に天体の球（CosmicScale と同じメッシュ）と
    /// カメラだけを置き、時間 0 に固定した global で、同じ材質の値のまま Shader だけを手書き↔Graph に替えて標準描画で撮って画素で比べる。
    /// Radial（Play・Scene BRG）の描画は Docs/RadialGenerator.md「Shader Graph の変換できる範囲」の撮影で確かめている。
    /// </summary>
    public sealed class CosmicGraphRenderTests{
        private const string Materials="Assets/Omni/Demos/CosmicScale/Materials/";
        private static readonly string Graphs=CosmicScaleSceneBuilder.ShaderFolder+"/Graphs/";
        // 失敗したときに見比べられるよう、両方の絵を残す（Temp は追跡しない）。
        private const string EvidenceFolder="Temp/CosmicGraphRenderTests";

        // 平均の差（線形、0〜1）。同じ式を別の書き方で書いた分の丸めだけを許す（1/255 = 0.0039 の約半分）。
        private const float MaximumMeanDifference=0.002f;
        private const int MinimumCoveredPixels=50000;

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
            Assert.That(material,Is.Not.Null,body);
            Assert.That(hand,Is.Not.Null,handShader);
            Assert.That(graph,Is.Not.Null,graphShader);
            Assert.That(sphere,Is.Not.Null,CosmicScaleSceneBuilder.SphereMeshPath);
            Assert.That(ShaderUtil.ShaderHasError(hand),Is.False,handShader);
            Assert.That(ShaderUtil.ShaderHasError(graph),Is.False,graphShader);
            // デモの材質（アセット）は Graph を使っている（手書き版へ戻っていないこと）。月の球の材質（Moon.mat）は CosmicScale の Scene では使わない
            // （Scene の月は VG の地形で描く。材質は MoonTerrain.mat の .vgshader）ので、手書きのまま。
            if(body!="Moon"){Assert.That(material.shader,Is.SameAs(graph),body+": デモの材質が Graph（"+graphShader+"）を使っていません");}

            // Shader のバリアントを非同期でコンパイルしている間は、そのバリアントの物体が描かれない。同期でコンパイルさせる。
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            var handMaterial=new Material(hand){hideFlags=HideFlags.HideAndDontSave};
            handMaterial.CopyPropertiesFromMaterial(material);
            var graphMaterial=new Material(graph){hideFlags=HideFlags.HideAndDontSave};
            graphMaterial.CopyPropertiesFromMaterial(material);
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
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
        }
    }
}
