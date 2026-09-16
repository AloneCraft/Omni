using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>実描画と共用するHLSL補間を実GPUでCPU契約と比較します。</summary>
    public sealed class SurfaceMorphGpuTests{
        [TestCase("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader")]
        [TestCase("Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader")]
        public void RadialLitShader_ForwardLightingIsSelectableInDeferred(string shaderPath){
            // Web既定のDeferredでも、物理照明を計算する既存Forwardパスを選択させます。
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader,Is.Not.Null);
            var material=new Material(shader);
            try{
                int pass=material.FindPass("ForwardLit");
                Assert.That(pass,Is.GreaterThanOrEqualTo(0));
                Assert.That(shader.FindPassTagValue(pass,new ShaderTagId("LightMode")).name,
                    Is.EqualTo("UniversalForwardOnly"),
                    "GBufferを持たない月面は、Forward/Deferred双方で選ばれるForwardOnlyが必要です。");
                int normals=material.FindPass("DepthNormals");
                Assert.That(normals,Is.GreaterThanOrEqualTo(0));
                Assert.That(shader.FindPassTagValue(normals,new ShaderTagId("LightMode")).name,
                    Is.EqualTo("DepthNormalsOnly"),"Deferredの部分法線prepassでも月面を選択します。");
            }finally{Object.DestroyImmediate(material);}
        }

        [Test]
        public void ProceduralShader_AllPassesCompileWithMorphAttributes(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            Assert.That(shader,Is.Not.Null);
            var material=new Material(shader);
            try{
                Assert.That(material.passCount,Is.EqualTo(6));
                for(int pass=0;pass<material.passCount;pass++){ShaderUtil.CompilePass(material,pass,true);}
                Assert.That(ShaderUtil.ShaderHasError(shader),Is.False);
            }finally{Object.DestroyImmediate(material);}
        }

        [UnityTest]
        public IEnumerator SharedMorphKernel_MatchesCpuEndpointsAndFrames(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Development/Tests/EditMode/PlanetSurface/SurfaceMorphContract.compute");
            Assert.That(shader,Is.Not.Null);
            using(var buffer=new ComputeBuffer(21,16)){
                int kernel=shader.FindKernel("CheckMorph");
                shader.SetBuffer(kernel,"_Results",buffer);shader.Dispatch(kernel,1,1,1);
                var request=AsyncGPUReadback.Request(buffer);
                double deadline=EditorApplication.timeSinceStartup+30;
                while(!request.done&&EditorApplication.timeSinceStartup<deadline){
                    EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();request.Update();
                    yield return null;
                }
                Assert.That(request.done,Is.True,"形状補間GPU検証の読み戻しがタイムアウトしました。");
                Assert.That(request.hasError,Is.False);
                var actual=request.GetData<Vector4>();
                for(int i=0;i<7;i++){
                    float time=9.5f+i*0.5f,weight=SurfacePatchMorph.ParentWeight(time,10,1);
                    Vector3 position=new Vector3(1,2,3)+new Vector3(2,-3,4)*weight;
                    Vector3 normal=(Vector3.up+new Vector3(0.6f,-0.2f,0)*weight).normalized;
                    Assert.That(((Vector3)actual[i*3]-position).magnitude,Is.LessThan(1e-6));
                    Assert.That(actual[i*3].w,Is.EqualTo(1-weight).Within(1e-6));
                    Assert.That(((Vector3)actual[i*3+1]-normal).magnitude,Is.LessThan(1e-6));
                    Assert.That(actual[i*3+1].w,Is.Zero);
                    Assert.That(Mathf.Abs(Vector3.Dot(actual[i*3+2],normal)),Is.LessThan(1e-6));
                    Assert.That(((Vector3)actual[i*3+2]).magnitude,Is.EqualTo(1).Within(1e-6));
                }
                TestContext.WriteLine($"Morph HLSL CPU/GPU comparison passed: {SystemInfo.graphicsDeviceType}");
            }
        }
    }
}
