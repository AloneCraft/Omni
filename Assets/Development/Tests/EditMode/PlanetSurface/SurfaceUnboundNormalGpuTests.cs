using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面のUV2未接続がGPU既定属性から有効タイルへ化ける回帰を実描画で検査します。</summary>
    public sealed class SurfaceUnboundNormalGpuTests{
        [UnityTest]
        public IEnumerator MissingDetailAttribute_PreservesTheRenderedMeshNormal()=>VerifyMissingDetail(false);

        [UnityTest]
        public IEnumerator SparseMorphAttributes_PreserveTheRenderedMeshNormal()=>VerifyMissingDetail(true);

        [UnityTest]
        public IEnumerator DefaultFourthComponent_DoesNotSelectAnUnassignedLayer()=>VerifyMissingDetail(false,true);

        [UnityTest]
        public IEnumerator AssignedFirstLayer_ReplacesTheRenderedMeshNormal()=>VerifyMissingDetail(false,false,true);

        private static IEnumerator VerifyMissingDetail(bool sparseMorph,bool paddedDetail=false,bool assigned=false){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            var material=new Material(shader);
            var mesh=new Mesh{
                vertices=new[]{new Vector3(-1,-1,1),new Vector3(1,-1,1),new Vector3(0,1,1)},
                normals=new[]{Vector3.forward,Vector3.forward,Vector3.forward},
                triangles=new[]{0,1,2,0,2,1}
            };
            // 実地形と同じくUV2だけ欠けた途中属性を検査します。全UV欠落とはGPU入力配置が異なります。
            if(sparseMorph){
                mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up};
                mesh.SetUVs(3,new Vector4[3]);mesh.SetUVs(4,new Vector4[3]);
            }
            // 領域未設定のまま4成分目だけが1になる入力も、未接続として扱う契約です。
            if(paddedDetail){
                var empty=new Vector4(0,0,0,1);mesh.SetUVs(2,new[]{empty,empty,empty});
            }
            if(assigned){
                var first=new Vector4(0.5f,0.5f,1,1);mesh.SetUVs(2,new[]{first,first,first});
                // 有効タイルの陽性対照では、独立したmorph入力も明示的に無効化します。
                mesh.SetUVs(3,new Vector4[3]);mesh.SetUVs(4,new Vector4[3]);
            }
            var atlas=new Texture2DArray(1,1,1,TextureFormat.RGBAFloat,false,true);
            atlas.SetPixels(new[]{new Color(0.5f,0.5f,0,1)},0);atlas.Apply();
            material.SetTexture("_SurfaceNormalAtlas",atlas);
            material.SetFloat("_RadialGlobal_UseRadialTransform",0);
            var target=new RenderTexture(16,16,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            float previousMode=Shader.GetGlobalFloat("_SurfaceDiagnosticMode");
            Vector4 previousTime=Shader.GetGlobalVector("_Time");
            Matrix4x4 previousView=Shader.GetGlobalMatrix("unity_MatrixV");
            Matrix4x4 previousProjection=Shader.GetGlobalMatrix("glstate_matrix_projection");
            Matrix4x4 previousViewProjection=Shader.GetGlobalMatrix("unity_MatrixVP");
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            try{
                Assert.That(target.Create(),Is.True);
                ShaderUtil.CompilePass(material,0,true);
                // mode=2は入力法線が描かれることを先に証明し、mode=3で製品の最終法線を比較します。
                for(int mode=2;mode<=3;mode++){
                    using(var command=new CommandBuffer()){
                        var projection=Matrix4x4.Ortho(-1,1,-1,1,0.1f,10);
                        command.SetRenderTarget(target);command.SetViewport(new Rect(0,0,16,16));
                        command.ClearRenderTarget(true,true,Color.black,1);
                        command.SetViewProjectionMatrices(Matrix4x4.Scale(new Vector3(1,1,-1)),projection);
                        command.SetGlobalFloat("_SurfaceDiagnosticMode",mode);
                        command.SetGlobalVector("_Time",new Vector4(0.05f,1,2,3));
                        command.DrawMesh(mesh,Matrix4x4.identity,material,0,0);
                        command.SetGlobalVector("_Time",previousTime);
                        command.SetViewProjectionMatrices(previousView,previousProjection);
                        command.SetGlobalMatrix("unity_MatrixVP",previousViewProjection);
                        command.SetGlobalFloat("_SurfaceDiagnosticMode",previousMode);
                        Graphics.ExecuteCommandBuffer(command);
                    }
                    var readback=AsyncGPUReadback.Request(target,0,TextureFormat.RGBAFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    Color pixel=readback.GetData<Color>()[8*16+8];
                    TestContext.WriteLine($"normal diagnostic {mode}: {pixel}");
                    Assert.That(pixel.r,Is.EqualTo(0.5f).Within(0.002),$"mode={mode}, missing UV2");
                    Assert.That(pixel.g,Is.EqualTo(0.5f).Within(0.002));
                    float expectedBlue=1;if(assigned&&mode==3){expectedBlue=0;}
                    Assert.That(pixel.b,Is.EqualTo(expectedBlue).Within(0.002),"生成済み領域だけが最終法線を置換します。");
                }
            }finally{
                ShaderUtil.allowAsyncCompilation=previousAsync;
                Shader.SetGlobalFloat("_SurfaceDiagnosticMode",previousMode);
                Shader.SetGlobalMatrix("unity_MatrixV",previousView);
                Shader.SetGlobalMatrix("glstate_matrix_projection",previousProjection);
                Shader.SetGlobalMatrix("unity_MatrixVP",previousViewProjection);
                target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(atlas);
                Object.DestroyImmediate(mesh);Object.DestroyImmediate(material);
            }
        }
    }
}
