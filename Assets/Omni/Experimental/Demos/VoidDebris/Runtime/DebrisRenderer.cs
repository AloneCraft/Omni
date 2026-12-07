using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.PcgWfc.Dots{
    /// <summary>
    /// 動くブロックの描画。Entities Graphics は使わない(Omni 0.1 の Guard が、Entities Graphics の描画 Entity を止めるため)。
    /// 位置(float4)と向き(float4)の配列を GraphicsBuffer へ送り、全部を 1 回で描く(シェーダーが SV_InstanceID で引く)。描き方は 2 つ:
    ///  - Radial でないカメラ: <see cref="Graphics.RenderMeshIndirect"/>(影も落とす)。位置は Unity のワールド座標。
    ///  - Radial のカメラ(<see cref="SetAnchor"/> でアンカーを渡してあるとき): Omni の外部描画経路(<see cref="ExternalDrawPaths"/>)に参加し、
    ///    前段(深度・法線)と本描画の 2 つの <see cref="ScriptableRenderPass"/> を積み、DrawMeshInstancedProcedural で描く。位置はアンカーからの局所座標で、
    ///    Radial の値はアンカーの <see cref="Omni.Logical.RenderPose"/> から作る。カメラの Radial の値が無ければ描かない(根拠のない位置に描かない)。
    ///    影の地図には描かない(Radial の描画の影は未対応)。
    /// </summary>
    public sealed class IndirectDebrisRenderer:IDebrisRenderer{
        private static readonly int PositionsId=Shader.PropertyToID("_DebrisPositions");
        private static readonly int RotationsId=Shader.PropertyToID("_DebrisRotations");
        private static readonly int LocalOriginId=Shader.PropertyToID("_DebrisLocalOrigin");
        /// <summary>カメラの Radial の値が、これ以上古い(Unity のフレーム数)なら、Radial でないカメラとして扱う。</summary>
        private const int MaxRadialSnapshotAge=2;

        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        private readonly GraphicsBuffer arguments;
        private readonly GraphicsBuffer.IndirectDrawIndexedArgs[] argumentData=new GraphicsBuffer.IndirectDrawIndexedArgs[1];
        private GraphicsBuffer positions;
        private GraphicsBuffer rotations;
        private int capacity;
        private Transform anchor;
        private float3 anchorWorldOrigin;
        private IDisposable externalDrawRegistration;
        private RadialDebrisPass prepass;
        private RadialDebrisPass opaquePass;

        /// <summary>最後の描画で、送った量(バイト)。</summary>
        public long UploadedBytes{get;private set;}
        /// <summary>最後の描画で、送るのにかかった時間(ms。主スレッドの時間)。</summary>
        public double UploadMilliseconds{get;private set;}

        public IndirectDebrisRenderer(Material material){
            this.material=material??throw new ArgumentNullException(nameof(material));
            mesh=CreateCube(0.5f);
            arguments=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
        }

        /// <summary>
        /// Radial の描画の基準(アリーナのアンカー。Logical の Transform を持つ)と、そのワールド座標(Unity)を渡す。
        /// 渡すと、Omni の外部描画経路に参加し、Radial のカメラでは自前の描画の段で描く。null で解除する。
        /// </summary>
        /// <summary>
        /// Radial のカメラで、Omni の外部描画経路(自前の描画の段)を使うか。false なら、Radial のカメラでも <see cref="Graphics.RenderMeshIndirect"/> で描く(標準の変換)。
        /// 静的チャンクが Radial の描画(写像後の深度)で描かれているときだけ true にする。チャンクが標準の URP Lit のままだと、
        /// 深度の体系が違い、手前の地形に隠れるはずのブロックが見える(2026-11-22 の実測。<c>DevelopmentDocs/refactoring-designs/20261122-1330-pcgwfc-radial.md</c>)。
        /// </summary>
        public bool UseRadialPass{get;set;}

        public void SetAnchor(Transform anchor,float3 worldOrigin){
            this.anchor=anchor;
            anchorWorldOrigin=worldOrigin;
            if(anchor!=null&&externalDrawRegistration==null){
                externalDrawRegistration=ExternalDrawPaths.Register(()=>this.anchor!=null?ExternalDrawRequirements.CameraPacket|ExternalDrawRequirements.SceneViewContent:ExternalDrawRequirements.None);
                prepass=new RadialDebrisPass(this,true);
                opaquePass=new RadialDebrisPass(this,false);
            }else if(anchor==null&&externalDrawRegistration!=null){
                externalDrawRegistration.Dispose();externalDrawRegistration=null;
            }
        }

        /// <summary>1 辺 size(m)の立方体(原点が中心、面ごとに頂点 4 つ。回り方は BoxSurface と同じで外向き)。</summary>
        public static Mesh CreateCube(float size){
            float h=size*0.5f;
            int3[] normals={new int3(1,0,0),new int3(-1,0,0),new int3(0,1,0),new int3(0,-1,0),new int3(0,0,1),new int3(0,0,-1)};
            int3[] axisU={new int3(0,1,0),new int3(0,0,1),new int3(0,0,1),new int3(1,0,0),new int3(1,0,0),new int3(0,1,0)};
            int3[] axisV={new int3(0,0,1),new int3(0,1,0),new int3(1,0,0),new int3(0,0,1),new int3(0,1,0),new int3(1,0,0)};
            var vertices=new Vector3[24];var cubeNormals=new Vector3[24];var indices=new int[36];
            for(int d=0;d<6;d++){
                float3 n=normals[d],u=(float3)axisU[d]*h,v=(float3)axisV[d]*h,c=n*h;
                int s=d*4;
                vertices[s]=c-u-v;vertices[s+1]=c+u-v;vertices[s+2]=c+u+v;vertices[s+3]=c-u+v;
                for(int k=0;k<4;k++){cubeNormals[s+k]=n;}
                int i=d*6;
                indices[i]=s;indices[i+1]=s+1;indices[i+2]=s+2;indices[i+3]=s;indices[i+4]=s+2;indices[i+5]=s+3;
            }
            var mesh=new Mesh{name="DebrisCube",vertices=vertices,normals=cubeNormals,triangles=indices};
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*size);
            return mesh;
        }

        private void EnsureCapacity(int count){
            if(count<=capacity&&positions!=null){return;}
            positions?.Dispose();rotations?.Dispose();
            capacity=Mathf.Max(count,Mathf.Max(1024,capacity*2));
            positions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,16);
            rotations=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,16);
        }

        private int uploadedCount;
        /// <summary>動くブロックが影を落とすか(落とすと、影の描画で、ブロックの数だけ重くなる)。</summary>
        public bool CastShadows{get;set;}=true;
        /// <summary>描画を積んだ回数(診断用)。</summary>
        public int SubmitCount{get;private set;}
        public string LastSubmitInfo{get;private set;}="-";
        public Material Material=>material;

        /// <summary>count 個のブロックの位置と向きを、GraphicsBuffer へ送る(フレームに 1 回)。描くのは <see cref="Submit"/>。</summary>
        public unsafe void Upload(in UnsafeList<float4> positionList,in UnsafeList<float4> rotationList,int count){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            // UnsafeList の中身を、そのまま NativeArray として見る(コピーしない)。
            NativeArray<float4> positionData=CollectionHelper.ConvertExistingDataToNativeArray<float4>(positionList.Ptr,positionList.Length,Allocator.None,true);
            NativeArray<float4> rotationData=CollectionHelper.ConvertExistingDataToNativeArray<float4>(rotationList.Ptr,rotationList.Length,Allocator.None,true);
            uploadedCount=Mathf.Max(0,count);
            if(uploadedCount==0){UploadedBytes=0;UploadMilliseconds=0;return;}
            EnsureCapacity(uploadedCount);
            positions.SetData(positionData,0,0,uploadedCount);
            rotations.SetData(rotationData,0,0,uploadedCount);
            argumentData[0]=new GraphicsBuffer.IndirectDrawIndexedArgs{
                indexCountPerInstance=mesh.GetIndexCount(0),instanceCount=(uint)uploadedCount,startIndex=mesh.GetIndexStart(0),
                baseVertexIndex=mesh.GetBaseVertex(0),startInstance=0,
            };
            arguments.SetData(argumentData);
            UploadedBytes=(long)uploadedCount*32;
            UploadMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>
        /// 送ったブロックを、描画に積む。カメラが描き始める合図(RenderPipelineManager.beginCameraRendering)の中で、カメラごとに呼ぶ。
        /// bounds は全ブロックを含む範囲。
        /// </summary>
        public void Submit(Bounds bounds,Camera camera=null){
            if(uploadedCount<=0||positions==null){return;}
            if(UseRadialPass&&camera!=null&&anchor!=null&&IsRadialCamera(camera)){
                UniversalAdditionalCameraData data=camera.GetUniversalAdditionalCameraData();
                if(data==null||data.scriptableRenderer==null){return;}
                data.scriptableRenderer.EnqueuePass(prepass);
                data.scriptableRenderer.EnqueuePass(opaquePass);
                SubmitCount++;
                LastSubmitInfo="radial instances="+uploadedCount+" anchor="+anchor.name;
                return;
            }
            block.SetBuffer(PositionsId,positions);
            block.SetBuffer(RotationsId,rotations);
            var renderParams=new RenderParams(material){
                worldBounds=bounds,matProps=block,shadowCastingMode=CastShadows?ShadowCastingMode.On:ShadowCastingMode.Off,receiveShadows=true,layer=0,
            };
            Graphics.RenderMeshIndirect(renderParams,mesh,arguments,1);
            SubmitCount++;
            LastSubmitInfo="instances="+uploadedCount+" indexCount="+mesh.GetIndexCount(0)+" bounds="+bounds.center.ToString("F0")+"/"+bounds.size.ToString("F0");
        }

        // カメラが Radial で描かれているか(最近の Radial の値があり、写像が有効か)。Scene View も含む。外部描画経路に参加すると、Radial でないカメラにも値が出るので、IsRadialActive も見る。
        private static bool IsRadialCamera(Camera camera){
            return RadialViewRegistry.TryGetLatest(camera.GetEntityId(),out Omni.Rendering.Radial.ViewSnapshot snapshot)&&
                   snapshot.IsRadialActive&&snapshot.GpuFrame.IsUsable&&Time.frameCount-snapshot.UnityFrameIndex<=MaxRadialSnapshotAge;
        }

        // このカメラの Radial の値と、アンカーの描画用の姿勢を揃える。揃わなければ false(描かない)。
        private bool TryPrepareRadial(Camera camera,out Omni.Rendering.Radial.GpuFrame frame,out Omni.Rendering.Radial.DrawTransform transform){
            frame=default;transform=default;
            if(camera==null||anchor==null||uploadedCount<=0||positions==null){return false;}
            if(!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(),out Omni.Rendering.Radial.ViewSnapshot snapshot)||!snapshot.GpuFrame.IsUsable){return false;}
            if(!Omni.Logical.RenderPose.TryResolve(anchor,out Omni.Logical.RenderPose pose)){return false;}
            if(!Omni.Rendering.Radial.DrawTransform.TryCreate(snapshot.WarpCenter,in pose,out transform)){return false;}
            frame=snapshot.GpuFrame;
            return true;
        }

        private void DrawRadial(RasterCommandBuffer cmd,string shaderPass,in Omni.Rendering.Radial.DrawTransform transform,in Omni.Rendering.Radial.GpuFrame frame){
            int passIndex=material.FindPass(shaderPass);
            if(passIndex<0||positions==null||uploadedCount<=0){return;}
            block.Clear();
            RadialGlobalRenderSystem.WriteRadialTransformParameters(block,in transform);
            RadialGlobalRenderSystem.WriteGpuFrameParameters(block,in frame);
            block.SetBuffer(PositionsId,positions);
            block.SetBuffer(RotationsId,rotations);
            block.SetVector(LocalOriginId,new Vector4(anchorWorldOrigin.x,anchorWorldOrigin.y,anchorWorldOrigin.z,0f));
            cmd.DrawMeshInstancedProcedural(mesh,0,material,passIndex,uploadedCount,block);
        }

        /// <summary>動くブロックの Radial の描画の段(奥行きを先に書く段、または色の段)。</summary>
        private sealed class RadialDebrisPass:ScriptableRenderPass{
            private readonly IndirectDebrisRenderer owner;
            private readonly bool prepass;
            private Omni.Rendering.Radial.GpuFrame frame;
            private Omni.Rendering.Radial.DrawTransform transform;
            private sealed class PassData{public RadialDebrisPass Pass;public string ShaderPass;}

            public RadialDebrisPass(IndirectDebrisRenderer owner,bool prepass){
                this.owner=owner;this.prepass=prepass;
                renderPassEvent=prepass?RenderPassEvent.AfterRenderingPrePasses:RenderPassEvent.AfterRenderingOpaques;
                profilingSampler=new ProfilingSampler(prepass?"PcgWfc Debris Prepass":"PcgWfc Debris");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                var cameraData=frameData.Get<UniversalCameraData>();
                // このカメラの Radial の値が無ければ描かない(根拠のない位置に描かない)。
                if(!owner.TryPrepareRadial(cameraData.camera,out frame,out transform)){return;}
                bool normals=prepass&&resources.cameraNormalsTexture.IsValid();
                string shaderPass=prepass?(normals?"DepthNormals":"DepthOnly"):"ForwardLit";
                using var builder=renderGraph.AddRasterRenderPass<PassData>(prepass?"PcgWfc Debris Prepass":"PcgWfc Debris",out PassData data,profilingSampler);
                data.Pass=this;data.ShaderPass=shaderPass;
                if(prepass){
                    if(normals){builder.SetRenderAttachment(resources.cameraNormalsTexture,0,AccessFlags.Write);}
                }else{
                    builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.Write);
                }
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(false);
                builder.SetRenderFunc(static (PassData d,RasterGraphContext context)=>d.Pass.Execute(context,d.ShaderPass));
            }

            private void Execute(RasterGraphContext context,string shaderPass){
                owner.DrawRadial(context.cmd,shaderPass,in transform,in frame);
            }
        }

        public void Dispose(){
            externalDrawRegistration?.Dispose();externalDrawRegistration=null;
            positions?.Dispose();rotations?.Dispose();arguments?.Dispose();
            positions=null;rotations=null;
            if(mesh!=null){if(Application.isPlaying){UnityEngine.Object.Destroy(mesh);}else{UnityEngine.Object.DestroyImmediate(mesh);}}
        }
    }
}
