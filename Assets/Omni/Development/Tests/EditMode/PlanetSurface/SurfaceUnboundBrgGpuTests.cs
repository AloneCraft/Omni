using System;
using System.Collections;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面BRG描画で欠落UV2が未生成atlasへ接続されないことを実GPUで検査します。</summary>
    public sealed class SurfaceUnboundBrgGpuTests{
        [UnityTest]
        public IEnumerator MissingDetailAttribute_BrgPreservesMeshNormal(){
            return VerifyAttributes(false);
        }
        /// <summary>同じBRG登録のままMeshの法線とUVを更新し、実際のGPU出力へ届くことを確認します。</summary>
        [UnityTest]
        public IEnumerator UpdatedAttributes_AppearWithoutBrgReregistration(){
            return VerifyAttributes(true);
        }
        private IEnumerator VerifyAttributes(bool update){
            var mesh=new Mesh{
                vertices=new[]{new Vector3(-1,-1,1),new Vector3(1,-1,1),new Vector3(0,1,1)},
                normals=new[]{Vector3.forward,Vector3.forward,Vector3.forward},triangles=new[]{0,1,2}
            };
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Development/Tests/EditMode/PlanetSurface/SurfaceUnboundBrg.shader");
            var material=new Material(shader){enableInstancing=true};
            var atlas=new Texture2DArray(1,1,1,TextureFormat.RGBAFloat,false,true);
            atlas.SetPixels(new[]{new Color(0.5f,0.5f,0,1)},0);atlas.Apply();
            material.SetTexture("_SurfaceNormalAtlas",atlas);
            var cameraObject=new GameObject("Surface BRG input fixture"){hideFlags=HideFlags.HideAndDontSave};
            var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<30;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.125f,0.25f,0.375f,1);
            camera.allowHDR=false;camera.allowMSAA=false;
            var additional=camera.GetUniversalAdditionalCameraData();additional.renderPostProcessing=false;
            var target=new RenderTexture(16,16,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            float previousMode=Shader.GetGlobalFloat("_SurfaceDiagnosticMode");
            bool previousAsync=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            var fixture=new BrgFixture(mesh,material);
            try{
                ShaderUtil.CompilePass(material,0,true);
                // 実際に画素を検査するForwardパスも先に同期コンパイルし、テスト順序へ依存させません。
                ShaderUtil.CompilePass(material,1,true);
                Assert.That(ShaderUtil.ShaderHasError(shader),Is.False);
                Assert.That(target.Create(),Is.True);
                int[] modes={2,6,3};
                int passes=3;if(update){passes=6;}
                for(int pass=0;pass<passes;pass++){
                    bool changed=pass>=3;
                    if(pass==3){
                        mesh.normals=new[]{Vector3.up,Vector3.up,Vector3.up};
                        Vector4 detail=new Vector4(0.5f,0.5f,1,0.001f);
                        mesh.SetUVs(2,new[]{detail,detail,detail});
                    }
                    int mode=modes[pass%3];
                    Shader.SetGlobalFloat("_SurfaceDiagnosticMode",mode);
                    var request=new UniversalRenderPipeline.SingleCameraRequest{destination=target};
                    Assert.That(RenderPipeline.SupportsRenderRequest(camera,request),Is.True);
                    RenderPipeline.SubmitRenderRequest(camera,request);
                    TestContext.WriteLine($"request camera={camera.GetEntityId()}, BRG view={fixture.LastView}, draws={fixture.DrawCount}, SRP batching={GraphicsSettings.useScriptableRenderPipelineBatching}, shader supported={shader.isSupported}");
                    var readback=AsyncGPUReadback.Request(target,0,TextureFormat.RGBAFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        readback.Update();EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True,$"readback done={readback.done}, error={readback.hasError}");
                    Assert.That(fixture.DrawCount,Is.GreaterThan(0));
                    Color pixel=readback.GetData<Color>()[8*16+8];
                    TestContext.WriteLine($"BRG input diagnostic {mode}: {pixel}");
                    if(mode!=6){
                        Assert.That(pixel.r,Is.EqualTo(0.5f).Within(0.002));
                        float green=0.5f,blue=1;
                        if(changed){
                            if(mode==2){green=1;blue=0.5f;}else{blue=0;}
                        }
                        Assert.That(pixel.g,Is.EqualTo(green).Within(0.002));
                        Assert.That(pixel.b,Is.EqualTo(blue).Within(0.002),"未接続時はメッシュ法線、公開後は新しい頂点属性を使います。");
                    }else if(changed){
                        Assert.That(pixel.r,Is.EqualTo(0.5f).Within(0.002));
                        Assert.That(pixel.g,Is.EqualTo(0.5f).Within(0.002));
                        Assert.That(pixel.b,Is.EqualTo(1).Within(0.002));
                    }
                }
            }finally{
                ShaderUtil.allowAsyncCompilation=previousAsync;
                Shader.SetGlobalFloat("_SurfaceDiagnosticMode",previousMode);fixture.Dispose();
                target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(mesh);Object.DestroyImmediate(material);Object.DestroyImmediate(atlas);
            }
        }

        /// <summary>実BRGの頂点入力を描く最小fixture。GPU行列は恒等、描画位置はclip座標です。</summary>
        private sealed unsafe class BrgFixture:IDisposable{
            private readonly BatchRendererGroup group;
            private readonly GraphicsBuffer buffer;
            private readonly BatchID batch;
            private readonly BatchMeshID mesh;
            private readonly BatchMaterialID material;
            public int DrawCount{get;private set;}
            public EntityId LastView{get;private set;}
            public BrgFixture(Mesh mesh,Material material){
                this.buffer=new GraphicsBuffer(GraphicsBuffer.Target.Raw,64,4);
                var values=new float[64];
                // DOTS float3x4の恒等行列を64byte以降へ共有値として格納します。
                values[16]=1;values[20]=1;values[24]=1;this.buffer.SetData(values);
                this.group=new BatchRendererGroup(new BatchRendererGroupCreateInfo{cullingCallback=this.Cull,userContext=IntPtr.Zero});
                this.group.SetEnabledViewTypes(new[]{BatchCullingViewType.Camera});
                this.group.SetGlobalBounds(new Bounds(Vector3.zero,Vector3.one*100));
                this.mesh=this.group.RegisterMesh(mesh);this.material=this.group.RegisterMaterial(material);
                using var metadata=new NativeArray<MetadataValue>(new[]{
                    new MetadataValue{NameID=Shader.PropertyToID("unity_ObjectToWorld"),Value=64},
                    new MetadataValue{NameID=Shader.PropertyToID("unity_WorldToObject"),Value=64}
                },Allocator.Temp);
                this.batch=this.group.AddBatch(metadata,this.buffer.bufferHandle);
            }
            private JobHandle Cull(BatchRendererGroup group,BatchCullingContext context,BatchCullingOutput output,IntPtr user){
                if((context.cullingLayerMask&(1u<<30))==0){return default;}
                var commands=Allocate<BatchDrawCommand>(1);var ranges=Allocate<BatchDrawRange>(1);var visible=Allocate<int>(2);
                visible[0]=0;visible[1]=1;
                commands[0]=new BatchDrawCommand{batchID=this.batch,meshID=this.mesh,materialID=this.material,
                    visibleCount=2,splitVisibilityMask=0xff,lightmapIndex=ushort.MaxValue};
                ranges[0]=new BatchDrawRange{drawCommandsType=BatchDrawCommandType.Direct,drawCommandsCount=1,
                    filterSettings=new BatchFilterSettings{layer=30,renderingLayerMask=1,sceneCullingMask=ulong.MaxValue}};
                var destination=(BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
                *destination=new BatchCullingOutputDrawCommands{drawCommands=commands,drawCommandCount=1,
                    drawRanges=ranges,drawRangeCount=1,visibleInstances=visible,visibleInstanceCount=2};
                this.LastView=context.viewID.GetEntityId();this.DrawCount++;return default;
            }
            private static T* Allocate<T>(int count)where T:unmanaged{
                return (T*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<T>()*count,UnsafeUtility.AlignOf<T>(),Allocator.TempJob);
            }
            public void Dispose(){this.group.Dispose();this.buffer.Dispose();}
        }
    }
}
