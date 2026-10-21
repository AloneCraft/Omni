using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace VirtualizedGeometry{
    // 主光源(Directional)の影を、VG 自身の cluster で落とす段(AfterRenderingShadows)。
    public sealed partial class VirtualGeometryRenderFeature{
        private sealed partial class DrawPass{
            private sealed class ShadowCascadeRange{
                public Matrix4x4 View,Projection;public Rect Viewport;public Vector4 Bias;public int SelectStart,SelectEnd,DrawStart,DrawEnd;
            }
            private sealed class ShadowDrawData{
                public Material Material;public int Pass;public BufferHandle Vertices,Indices,Arguments;public Matrix4x4 ObjectToWorld;public bool InvertCulling;public int ArgumentsOffset;
                public object Owner;public VirtualGeometrySelectionBatch Selection;
                public Vector4 VertexMinimum,VertexExtent,VertexUv;
                public bool Packed;public BufferHandle Clusters,PageTable;
            }
            private sealed class ShadowBatch{
                public List<ShadowDrawData> Items;public int Start,End;public Matrix4x4 View,Projection,CameraView,CameraProjection;public Rect Viewport;public Vector4 Bias;public VisibleLight Light;
            }
            private static readonly int ShadowBiasId=Shader.PropertyToID("_ShadowBias");
            private static readonly int LightDirectionId=Shader.PropertyToID("_LightDirection");
            private static readonly int LightPositionId=Shader.PropertyToID("_LightPosition");
            private readonly List<ShadowCascadeRange> shadowCascades=new List<ShadowCascadeRange>();
            private readonly List<ShadowDrawData> shadowDrawItems=new List<ShadowDrawData>();private int shadowDrawCount;
            private readonly List<VirtualGeometryRenderer> shadowRenderers=new List<VirtualGeometryRenderer>();
            private ShadowDrawData AcquireShadowDraw(){
                if(this.shadowDrawCount==this.shadowDrawItems.Count){this.shadowDrawItems.Add(new ShadowDrawData());}
                return this.shadowDrawItems[this.shadowDrawCount++];
            }

            private static void ExecuteShadowBatch(ShadowBatch input,RasterGraphContext context){
                RasterCommandBuffer cmd=context.cmd;
                VisibleLight light=input.Light;
                VirtualGeometryDiagnostics.ShadowBatchesExecuted++;VirtualGeometryDiagnostics.ShadowDrawsExecuted+=input.End-input.Start;
                // URPの主光源の影と同じ設定(ShadowUtils.RenderShadowSlice、SetupShadowCasterConstantBuffer)。
                cmd.SetGlobalDepthBias(1.0f,2.5f);
                cmd.SetViewport(input.Viewport);
                cmd.SetViewProjectionMatrices(input.View,input.Projection);
                Vector3 lightDirection=-light.localToWorldMatrix.GetColumn(2);
                cmd.SetGlobalVector(ShadowBiasId,input.Bias);
                cmd.SetGlobalVector(LightDirectionId,new Vector4(lightDirection.x,lightDirection.y,lightDirection.z,0.0f));
                cmd.SetGlobalVector(LightPositionId,light.localToWorldMatrix.GetColumn(3));
                MaterialPropertyBlock properties=context.renderGraphPool.GetTempMaterialPropertyBlock();
                for(int i=input.Start;i<input.End;i++){
                    ShadowDrawData item=input.Items[i];
                    SetVertexProperties(properties,(GraphicsBuffer)item.Vertices,true,item.VertexMinimum,item.VertexExtent,item.VertexUv,item.Packed,item.Packed?(GraphicsBuffer)item.Clusters:null,item.Packed?(GraphicsBuffer)item.PageTable:null);
                    properties.SetBuffer(IndicesId,(GraphicsBuffer)item.Indices);
                    properties.SetBuffer("_VGDrawArguments",(GraphicsBuffer)item.Arguments);properties.SetInt("_VGDrawCommand",item.ArgumentsOffset/16);
                    cmd.SetInvertCulling(item.InvertCulling);
                    cmd.DrawProceduralIndirect(item.ObjectToWorld,item.Material,item.Pass,MeshTopology.Triangles,(GraphicsBuffer)item.Arguments,item.ArgumentsOffset,properties);
                    cmd.SetInvertCulling(false);
                }
                cmd.DisableScissorRect();
                cmd.SetGlobalDepthBias(0.0f,0.0f);
                // この pass は URP が camera の行列を設定した後に走る(AfterRenderingShadows)ので、光の行列を残さず、camera の行列へ戻す。
                cmd.SetViewProjectionMatrices(input.CameraView,input.CameraProjection);
            }

            // 主光源の影。cascade ごとに、光の視錐台でビルド済みmeshの階層選択を行い、VG の ShadowCaster pass を影の texture の cascade の領域へ描く。
            // camera の LOD(画面誤差)は主画面と同じ基準(camera の位置と投影)で決める。選択の状態は page×camera ごとの batch(影用)で、cascade は順にその状態を使い回す。
            // 影の選択は page を要求せず、常駐している page だけで cut を決める(要求は主画面の選択が出す)。
            private void RecordShadows(RenderGraph graph,ContextContainer frameData){
                VirtualGeometryDiagnostics.LastShadowCascades=0;VirtualGeometryDiagnostics.LastShadowSelectItems=0;VirtualGeometryDiagnostics.LastShadowDrawItems=0;
                VirtualGeometryDiagnostics.LastShadowSkipReason="start";
                if(this.camera==null||this.selectionShader==null){return;}
                UniversalResourceData resources=frameData.Get<UniversalResourceData>();
                UniversalLightData lightData=frameData.Get<UniversalLightData>();
                UniversalShadowData shadowData=frameData.Get<UniversalShadowData>();
                UniversalRenderingData renderingData=frameData.Get<UniversalRenderingData>();
                UniversalCameraData cameraData=frameData.Get<UniversalCameraData>();
                int lightIndex=lightData.mainLightIndex;
                if(lightIndex<0||!shadowData.supportsMainLightShadows||shadowData.mainLightShadowCascadesCount<1||!resources.mainShadowsTexture.IsValid()){
                    VirtualGeometryDiagnostics.LastShadowSkipReason="light "+lightIndex+" supports "+shadowData.supportsMainLightShadows+" cascades "+shadowData.mainLightShadowCascadesCount+" texture "+resources.mainShadowsTexture.IsValid();return;
                }
                VisibleLight shadowLight=lightData.visibleLights[lightIndex];
                if(shadowLight.light==null||shadowLight.light.shadows==LightShadows.None){VirtualGeometryDiagnostics.LastShadowSkipReason="light has no shadows";return;}
                CullingResults cullResults=renderingData.cullResults;
                if(!cullResults.GetShadowCasterBounds(lightIndex,out Bounds _)){VirtualGeometryDiagnostics.LastShadowSkipReason="no shadow caster bounds";return;}
                // 影を VG で落とす instance を、page ごとにまとめる。
                this.meshFrameCount=0;this.shadowRenderers.Clear();
                IReadOnlyList<VirtualGeometryRenderer> renderers=VirtualGeometryRenderRegistry.Renderers;
                for(int i=0;i<renderers.Count;i++){
                    VirtualGeometryRenderer instance=renderers[i];
                    if(instance==null||!instance.isActiveAndEnabled||!instance.UseVirtualShadows||!instance.VirtualShadowActive||instance.Placement!=null||!instance.CanDrawVirtual(this.camera)){continue;}
                    if(!instance.TryGetGpuPage(out VirtualGeometryGpuPage page)||!page.HasHierarchy){continue;}
                    this.shadowRenderers.Add(instance);
                    this.AcquireFrame(page).Instances.Add(instance);
                }
                if(this.shadowRenderers.Count==0){VirtualGeometryDiagnostics.LastShadowSkipReason="no eligible renderer";return;}
                // slot は cascade の前に全部割り当てる(割り当てで buffer が作り直されても、以降の cascade が同じ buffer を使うように)。
                for(int f=0;f<this.meshFrameCount;f++){
                    MeshFrame frame=this.meshFrames[f];
                    if(frame.Slots.Length<frame.Instances.Count){frame.Slots=new int[Mathf.NextPowerOfTwo(frame.Instances.Count)];}
                    frame.Batch=frame.Page.GetBatch(this.camera,true);
                    frame.Batch.AssignSlots(frame.Instances,frame.Slots);
                    frame.Imported=null;
                }
                int cascadeCount=shadowData.mainLightShadowCascadesCount;
                int atlasWidth=shadowData.mainLightShadowmapWidth;int atlasHeight=shadowData.mainLightShadowmapHeight;
                int resolution=ShadowUtils.GetMaxTileResolutionInAtlas(atlasWidth,atlasHeight,cascadeCount);
                int pixelHeight=Mathf.Max(1,this.camera.pixelHeight);
                float projectionScale=0.5f*pixelHeight/Mathf.Tan(this.camera.fieldOfView*Mathf.Deg2Rad*0.5f);
                if(this.camera.orthographic){projectionScale=pixelHeight/(2f*this.camera.orthographicSize);}
                int orthographic=this.camera.orthographic?1:0;
                int reversedZ=SystemInfo.usesReversedZBuffer?1:0;
                float textureYSign=SystemInfo.graphicsUVStartsAtTop?-1:1;
                float nearPlane=Mathf.Max(1e-5f,this.camera.nearClipPlane);
                Vector3 cameraPosition=this.camera.transform.position;
                this.batchCount=0;this.shadowDrawCount=0;this.shadowCascades.Clear();
                for(int cascade=0;cascade<cascadeCount;cascade++){
                    if(!ShadowUtils.ExtractDirectionalLightMatrix(ref cullResults,shadowData,lightIndex,cascade,atlasWidth,atlasHeight,resolution,shadowLight.light.shadowNearPlane,out Vector4 _,out ShadowSliceData slice)){continue;}
                    Plane[] planes=GeometryUtility.CalculateFrustumPlanes(slice.projectionMatrix*slice.viewMatrix);
                    Matrix4x4 lightViewProjection=GL.GetGPUProjectionMatrix(slice.projectionMatrix,true)*slice.viewMatrix;
                    var range=new ShadowCascadeRange{
                        View=slice.viewMatrix,Projection=slice.projectionMatrix,Viewport=new Rect(slice.offsetX,slice.offsetY,slice.resolution,slice.resolution),
                        Bias=ShadowUtils.GetShadowBias(ref shadowLight,lightIndex,shadowData,slice.projectionMatrix,slice.resolution),
                        SelectStart=this.batchCount,DrawStart=this.shadowDrawCount
                    };
                    for(int f=0;f<this.meshFrameCount;f++){
                        MeshFrame frame=this.meshFrames[f];
                        VirtualGeometryGpuPage page=frame.Page;VirtualGeometrySelectionBatch batch=frame.Batch;
                        BatchPassData data=this.AcquireBatch();
                        // buffer の import は frame ごとに 1 回(cascade ごとに同じ buffer を import し直すと、RenderGraph が別の resource として扱い、cascade をまたぐ依存を見失う)。
                        if(frame.Imported==null){
                            frame.Imported=frame.Template??=new BatchPassData();
                            this.ImportBatch(frame.Imported,graph,page,batch);frame.ShadowVertices=graph.ImportBuffer(page.VertexBuffer);
                        }
                        data.CopyHandlesFrom(frame.Imported);
                        // 影の選択は要求の枠を持たない(Streaming は page table の offset を index へ足すために必要で、要求の枠だけ 0 にする)。
                        data.RequestCapacity=0;
                        data.ScreenSize=new Vector4(1,1,0,0);data.HzbSize=new Vector4(1,1,1,0);data.ReversedZ=reversedZ;data.TextureYSign=textureYSign;
                        data.ProjectionScale=projectionScale;data.Orthographic=orthographic;data.AnyOcclusion=false;
                        if(data.Instances.Length<data.Capacity){data.Instances=new VirtualGeometryInstanceData[data.Capacity];}
                        for(int i=0;i<data.Capacity;i++){data.Instances[i].Flags=0;}
                        int active=0;
                        for(int i=0;i<frame.Instances.Count;i++){
                            VirtualGeometryRenderer instance=(VirtualGeometryRenderer)frame.Instances[i];
                            if(instance.EnableFrustumCulling&&!GeometryUtility.TestPlanesAABB(planes,instance.WorldBounds)){continue;}
                            int slot=frame.Slots[i];
                            Matrix4x4 objectToWorld=instance.transform.localToWorldMatrix;
                            ref VirtualGeometryInstanceData target=ref data.Instances[slot];
                            target.ObjectToWorld=objectToWorld;target.ViewProjection=lightViewProjection;
                            for(int p=0;p<6;p++){target.SetPlane(p,new Vector4(planes[p].normal.x,planes[p].normal.y,planes[p].normal.z,planes[p].distance));}
                            target.CameraPosition=cameraPosition;target.MaximumScale=instance.MaximumWorldScale;target.NearPlane=nearPlane;
                            target.TargetErrorPixels=instance.LodErrorThresholdPixels;target.Hysteresis=0;
                            target.Flags=VirtualGeometryInstanceData.Active|(instance.EnableFrustumCulling?VirtualGeometryInstanceData.Frustum:0u);
                            active++;
                            for(int materialSlot=0;materialSlot<page.MaterialCount;materialSlot++){
                                if(!instance.TryResolveShadowPass(materialSlot,out Material material,out int pass)){continue;}
                                ShadowDrawData draw=this.AcquireShadowDraw();
                                draw.Material=material;draw.Pass=pass;draw.Owner=page;draw.Selection=batch;
                                draw.Vertices=frame.ShadowVertices;draw.Indices=data.VisibleIndices;draw.Arguments=data.Arguments;
                                draw.VertexMinimum=page.VertexMinimum;draw.VertexExtent=page.VertexExtent;draw.VertexUv=page.VertexUv;
                                draw.Packed=page.PackedPool;draw.Clusters=data.Clusters;draw.PageTable=data.PageTable;
                                draw.ObjectToWorld=objectToWorld;draw.InvertCulling=objectToWorld.determinant<0;
                                draw.ArgumentsOffset=(slot*page.MaterialCount+materialSlot)*4*sizeof(uint);
                            }
                        }
                        // この cascade に入る instance が無ければ、選択の項目を戻す。
                        if(active==0){this.batchCount--;}
                    }
                    range.SelectEnd=this.batchCount;range.DrawEnd=this.shadowDrawCount;
                    if(range.DrawEnd>range.DrawStart){this.shadowCascades.Add(range);}
                }
                VirtualGeometryDiagnostics.LastShadowCascades=this.shadowCascades.Count;VirtualGeometryDiagnostics.LastShadowSelectItems=this.batchCount;VirtualGeometryDiagnostics.LastShadowDrawItems=this.shadowDrawCount;
                VirtualGeometryDiagnostics.LastShadowSkipReason=this.shadowDrawCount==0?"no draw item (no shadow pass in the material?)":"";
                foreach(ShadowCascadeRange range in this.shadowCascades){
                    this.EmitBatchPasses(graph,range.SelectStart,range.SelectEnd);
                    for(int start=range.DrawStart;start<range.DrawEnd;start+=PassBatchSize){
                        int end=Mathf.Min(range.DrawEnd,start+PassBatchSize);
                        this.declaredOwners.Clear();this.declaredSelections.Clear();
                        using(IRasterRenderGraphBuilder builder=graph.AddRasterRenderPass<ShadowBatch>("Virtual Geometry Shadow Draw",out ShadowBatch batch)){
                            batch.Items=this.shadowDrawItems;batch.Start=start;batch.End=end;
                            batch.View=range.View;batch.Projection=range.Projection;batch.CameraView=cameraData.GetViewMatrix();batch.CameraProjection=cameraData.GetProjectionMatrix();batch.Viewport=range.Viewport;batch.Bias=range.Bias;batch.Light=shadowLight;
                            for(int i=start;i<end;i++){
                                ShadowDrawData item=this.shadowDrawItems[i];
                                if(this.declaredOwners.Add(item.Owner)){builder.UseBuffer(item.Vertices,AccessFlags.Read);if(item.Packed){builder.UseBuffer(item.Clusters,AccessFlags.Read);builder.UseBuffer(item.PageTable,AccessFlags.Read);}}
                                if(this.declaredSelections.Add(item.Selection)){builder.UseBuffer(item.Indices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);}
                            }
                            builder.SetRenderAttachmentDepth(resources.mainShadowsTexture,AccessFlags.ReadWrite);
                            builder.AllowGlobalStateModification(true);
                            builder.SetRenderFunc(static(ShadowBatch input,RasterGraphContext context)=>ExecuteShadowBatch(input,context));
                        }
                    }
                }
            }
        }
    }
}
