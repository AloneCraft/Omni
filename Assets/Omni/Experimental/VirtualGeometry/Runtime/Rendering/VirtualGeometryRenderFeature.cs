using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace VirtualizedGeometry{
    /// <summary>互換featureはVGより前にgeometryを必要とする場合だけ、VGの描画を止める(通常の描画へ戻す)。</summary>
    public interface IVirtualGeometryCompatibleRenderFeature{bool RequiresEarlyGeometry{get;}}

    /// <summary>
    /// 実行時生成cluster(<see cref="VirtualGeometryClusterSource"/>)のGPU cullとvertex pulling間接描画を、URP RenderGraphへ接続する。
    /// 2 つの段で描く。
    /// 1. prepass の直後(AfterRenderingPrePasses): 供給元ごとに cluster を cull し(HZB は使わない)、VG の深度の pass(DepthNormals か DepthOnly)を、
    ///    URP の prepass と同じ出力先(Depth Priming なら描画の深度、そうでなければカメラの深度 texture と法線 texture)へ描く。
    ///    VG の面が SSAO・Decal(DBuffer)・Depth Priming の深度に入る。
    /// 2. 不透明の後(AfterRenderingOpaques): 1 で cull した供給元はその結果を使い、それ以外(prepass が無い camera)は現 frame の深度から HZB を作って cull し、
    ///    VG の forward pass を描く。
    /// 1 meshのLOD(ビルド済みの階層・page・streaming)は持たない。仮想オブジェクトの1機能として入れ直す前提で、この Feature からは外してある。
    /// </summary>
    public sealed class VirtualGeometryRenderFeature:ScriptableRendererFeature{
        [SerializeField] private Shader depthCopyShader;
        private CopyDepthPass depthCopy;
        // ビルド済みmeshの階層選択(VirtualGeometryRenderer)用。Resourcesから読む。
        private ComputeShader selectionShader;
        private DrawPass pass;
        private DrawPass prepass;
        private DrawPass shadowPass;
        /// <summary>
        /// VG の面を prepass に描くので、一緒に使える URP の Renderer Feature(型の名前)。SSAO(深度と法線)、Decal(DBuffer は prepass の後)、
        /// Render Objects・Full Screen Pass(VG の面の前後関係に依らない)。Decal の Rendering Layers は VG の面に書かないので、VG の面には layer を指定した Decal が付かない。
        /// </summary>
        private static readonly HashSet<string> CompatibleFeatureTypes=new HashSet<string>{
            "ScreenSpaceAmbientOcclusion","DecalRendererFeature","RenderObjects","FullScreenPassRendererFeature",
        };
        private UniversalRendererData ownerData;
        // Profiler / 計測用。VGのC#側の区間(camera ごとの判定、RenderGraphの記録)を分けて測る。
        private static readonly ProfilerMarker PreCullMarker=new ProfilerMarker("VG.OnCameraPreCull");
        private static readonly ProfilerMarker RecordMarker=new ProfilerMarker("VG.RecordRenderGraph");

        public override void Create(){
            this.ownerData=null;
            foreach(var data in Resources.FindObjectsOfTypeAll<UniversalRendererData>()){if(data.rendererFeatures.Contains(this)){this.ownerData=data;break;}}
            this.depthCopy?.Dispose();
            this.depthCopy=null;this.pass=null;this.prepass=null;
            this.selectionShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySelect");
            if(this.depthCopyShader==null){this.depthCopyShader=Shader.Find("Hidden/Universal Render Pipeline/CopyDepth");}
            if(this.depthCopyShader!=null){this.depthCopy=new CopyDepthPass(RenderPassEvent.AfterRenderingOpaques,this.depthCopyShader);}
            this.pass=new DrawPass(this.selectionShader,this.depthCopy,false);
            this.prepass=new DrawPass(null,null,true);
            this.shadowPass=new DrawPass(this.selectionShader,null,false,true);
        }

        public override void OnCameraPreCull(ScriptableRenderer renderer,in CameraData cameraData){
            using(PreCullMarker.Auto()){this.PreCull(cameraData);}
        }

        private void PreCull(in CameraData cameraData){
            string reason=GetUnsupportedReason(cameraData);
            if(reason==null&&(this.pass==null||this.depthCopy==null||VirtualGeometryClusterShaders.Hzb==null||VirtualGeometryClusterShaders.Cull==null)){reason="専用描画のcompute/depth-copy資源が見つかりません。";}
            if(reason==null&&this.ownerData==null){reason="Renderer設定を確認できません。";}
            if(reason==null&&this.ownerData.renderingMode!=RenderingMode.Forward&&this.ownerData.renderingMode!=RenderingMode.ForwardPlus){reason="専用描画はURPのForward / Forward+に対応します(Deferredは非対応)。";}
            if(reason==null&&cameraData.renderType==CameraRenderType.Base&&cameraData.camera.TryGetComponent<UniversalAdditionalCameraData>(out var additional)&&additional.cameraStack!=null&&additional.cameraStack.Count>0){reason="Camera StackのBase cameraは非対応です。";}
            if(reason==null){foreach(var feature in this.ownerData.rendererFeatures){
                if(feature==null||!feature.isActive||feature==this){continue;}
                if(CompatibleFeatureTypes.Contains(feature.GetType().Name)){continue;}
                if(!(feature is IVirtualGeometryCompatibleRenderFeature compatible)||compatible.RequiresEarlyGeometry){reason="互換未確認のRendererFeature: "+feature.GetType().Name;break;}
            }}
            foreach(var source in VirtualGeometryClusterSourceRegistry.Sources){if(source!=null&&source.isActiveAndEnabled){source.SetCameraSupport(cameraData.camera,reason);}}
            // ビルド済みmesh(VirtualGeometryRenderer)は、forwardの段だけで描く。先行depth/normalを使う構成では通常Proxyへ戻す。
            string rendererReason=reason;
            if(rendererReason==null&&this.selectionShader==null){rendererReason="VirtualGeometrySelect.compute が見つかりません。";}
            if(rendererReason==null&&this.ownerData.depthPrimingMode!=DepthPrimingMode.Disabled){rendererReason="Depth Primingでは通常Proxyへ切り替えます。";}
            if(rendererReason==null&&this.ownerData.copyDepthMode==CopyDepthMode.ForcePrepass){rendererReason="Depth Prepassでは通常Proxyへ切り替えます。";}
            // 主光源の影は、対応する camera では VG 自身の cluster で落とす(Proxy の影は止める)。
            bool mainLightShadows=UniversalRenderPipeline.asset!=null&&UniversalRenderPipeline.asset.supportsMainLightShadows&&(RenderSettings.sun==null||RenderSettings.sun.shadows!=LightShadows.None);
            foreach(var instance in VirtualGeometryRenderRegistry.Renderers){
                if(instance==null||!instance.isActiveAndEnabled){continue;}
                instance.VirtualShadowActive=rendererReason==null&&mainLightShadows&&instance.UseVirtualShadows&&instance.Placement==null;
                instance.SetCameraSupport(cameraData.camera,rendererReason);
            }
        }

        public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData){
            if(this.pass==null){return;}
            bool anySource=VirtualGeometryClusterSourceRegistry.Sources.Count>0;
            if(!anySource&&VirtualGeometryRenderRegistry.Renderers.Count==0){return;}
            Camera camera=renderingData.cameraData.camera;
            if(anySource&&this.prepass!=null){this.prepass.Setup(camera,renderer);renderer.EnqueuePass(this.prepass);}
            if(this.shadowPass!=null&&VirtualGeometryRenderRegistry.Renderers.Count>0){this.shadowPass.Setup(camera,renderer);renderer.EnqueuePass(this.shadowPass);}
            this.pass.Setup(camera,renderer);renderer.EnqueuePass(this.pass);
        }

        /// <summary>VirtualGeometryClusterCull.compute の CullClusters kernel が束ねる buffer の数。</summary>
        private const int CullKernelBufferCount=9;

        private static string GetUnsupportedReason(CameraData camera){
            GraphicsDeviceType device=SystemInfo.graphicsDeviceType;
            if(device!=GraphicsDeviceType.Direct3D12&&device!=GraphicsDeviceType.WebGPU){return "専用描画はWindows DX12とWebGPUを対象とします。";}
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsIndirectArgumentsBuffer){
                return "Compute shaders or indirect arguments are unavailable.";
            }
            // WebGPUはShader Modelの値を持たない。cullのcomputeは1つのkernelで storage buffer を9本(読み取り6・読み書き3)束ねるので、その数に足りない環境では描かない。
            if(device==GraphicsDeviceType.Direct3D12&&SystemInfo.graphicsShaderLevel<50){return "Shader Model 5 is unavailable.";}
            if(SystemInfo.maxComputeBufferInputsCompute<CullKernelBufferCount){
                return "The cull compute needs "+CullKernelBufferCount+" buffers per kernel but the device allows "+SystemInfo.maxComputeBufferInputsCompute+".";
            }
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return "Game/Scene View以外のcameraは描きません。";}
            if(camera.renderType!=CameraRenderType.Base||camera.xr.enabled){return "Camera Stack and XR are outside the current scope.";}
            if(camera.cameraTargetDescriptor.msaaSamples>1){return "MSAA is outside the current scope.";}
            return null;
        }

        protected override void Dispose(bool disposing){
            this.depthCopy?.Dispose();this.depthCopy=null;this.pass=null;this.prepass=null;this.shadowPass=null;
        }

        private sealed class DrawPass:ScriptableRenderPass{
            private static readonly int VerticesId=Shader.PropertyToID("_VGVertices");
            private static readonly int IndicesId=Shader.PropertyToID("_VGIndices");
            private static readonly int CameraPositionId=Shader.PropertyToID("_VGCameraPosition");
            private static readonly int NearPlaneId=Shader.PropertyToID("_VGNearPlane");
            private static readonly int HzbId=Shader.PropertyToID("_VGHzb");
            private static readonly int HzbSourceId=Shader.PropertyToID("_VGHzbSource");
            private static readonly int HzbDestinationId=Shader.PropertyToID("_VGHzbDestination");
            private static readonly int DepthSourceId=Shader.PropertyToID("_VGDepthSource");
            private static readonly int ScreenSizeId=Shader.PropertyToID("_VGScreenSize");
            private static readonly int HzbSizeId=Shader.PropertyToID("_VGHzbSize");
            private static readonly int SourceMipId=Shader.PropertyToID("_VGSourceMip");
            private static readonly int DestinationMipId=Shader.PropertyToID("_VGDestinationMip");
            private static readonly int ReversedZId=Shader.PropertyToID("_VGReversedZ");
            private static readonly int DepthBiasId=Shader.PropertyToID("_VGDepthBias");
            private static readonly int TextureYSignId=Shader.PropertyToID("_VGTextureYSign");
            private static readonly int ViewProjectionId=Shader.PropertyToID("_VGViewProjection");
            private static readonly int FrustumPlanesId=Shader.PropertyToID("_VGFrustumPlanes");
            private static readonly int GroupLinksId=Shader.PropertyToID("_VGGroupLinks");
            private static readonly int LevelNodesId=Shader.PropertyToID("_VGLevelNodes");
            private static readonly int LevelStartId=Shader.PropertyToID("_VGLevelStart");
            private static readonly int LevelCountId=Shader.PropertyToID("_VGLevelCount");
            private static readonly int ClusterOutputId=Shader.PropertyToID("_VGClusterOutput");
            private static readonly int ClusterOutputBId=Shader.PropertyToID("_VGClusterOutputB");
            private static readonly int ClusterVisibleId=Shader.PropertyToID("_VGClusterVisible");
            private static readonly int ClusterCountId=Shader.PropertyToID("_VGClusterCount");
            private static readonly int SourceIndicesId=Shader.PropertyToID("_VGSourceIndices");
            private static readonly int ClustersId=Shader.PropertyToID("_VGClusters");
            private static readonly int NodesId=Shader.PropertyToID("_VGNodes");
            private static readonly int MaterialRangesId=Shader.PropertyToID("_VGMaterialRanges");
            private static readonly int PageResidencyId=Shader.PropertyToID("_VGPageResidency");
            private static readonly int VisibleIndicesId=Shader.PropertyToID("_VGVisibleIndices");
            private static readonly int RefinementStateId=Shader.PropertyToID("_VGRefinementState");
            private static readonly int SelectionFlagsId=Shader.PropertyToID("_VGSelectionFlags");
            private static readonly int ArgumentsId=Shader.PropertyToID("_VGArguments");
            private static readonly int ObjectToWorldId=Shader.PropertyToID("_VGObjectToWorld");
            private static readonly int MaximumScaleId=Shader.PropertyToID("_VGMaximumScale");
            private static readonly int ProjectionScaleId=Shader.PropertyToID("_VGProjectionScale");
            private static readonly int TargetErrorPixelsId=Shader.PropertyToID("_VGTargetErrorPixels");
            private static readonly int HysteresisId=Shader.PropertyToID("_VGHysteresis");
            private static readonly int OrthographicId=Shader.PropertyToID("_VGOrthographic");
            private static readonly int MaterialCountId=Shader.PropertyToID("_VGMaterialCount");
            private static readonly int NodeCountId=Shader.PropertyToID("_VGNodeCount");
            private static readonly int PageCountId=Shader.PropertyToID("_VGPageCount");
            private static readonly int StreamingId=Shader.PropertyToID("_VGStreaming");
            private static readonly int PageTableId=Shader.PropertyToID("_VGPageTable");
            private static readonly int RequestsId=Shader.PropertyToID("_VGRequests");
            private static readonly int RequestCapacityId=Shader.PropertyToID("_VGRequestCapacity");
            private static readonly int CullingStatisticsId=Shader.PropertyToID("_VGCullingStatistics");
            private static readonly int FrustumEnabledId=Shader.PropertyToID("_VGFrustumEnabled");
            private static readonly int OcclusionEnabledId=Shader.PropertyToID("_VGOcclusionEnabled");
            private readonly CopyDepthPass depthCopy;
            // ビルド済みmesh(VirtualGeometryRenderer)の階層選択。prepassの段では使わない。
            private readonly ComputeShader selectionShader;
            private readonly int resetKernel=-1;
            private readonly int refineKernel=-1;
            private readonly int selectKernel=-1;
            private readonly int copyKernel=-1;
            private readonly int beginDeferredKernel=-1;
            private readonly int deferredKernel=-1;
            // prepass の段(深度の pass を prepass の出力先へ描き、cull の結果を forward の段に渡す)か。
            private readonly bool prepassStage;
            // 主光源の影の段(影の texture へ、cascade ごとに VG の ShadowCaster pass を描く)か。
            private readonly bool shadowStage;
            private Camera camera;
            private ScriptableRenderer renderer;
            // ScriptableRenderer.useDepthPriming(internal)。prepass が描画の深度へ書いたか、カメラの深度 texture へ書いたかを決める。
            private static readonly System.Reflection.PropertyInfo UseDepthPrimingProperty=typeof(ScriptableRenderer).GetProperty("useDepthPriming",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);

            private sealed class HzbPassData{
                public ComputeShader Shader;
                public int CopyKernel;
                public int DownsampleKernel;
                public TextureHandle Depth;
                public TextureHandle Hzb;
                public Vector4 ScreenSize;
                public Vector4 HzbSize;
                public int ReversedZ;
            }

            private sealed class SelectionPassData{
                public VirtualGeometryGpuPage Page;
                public BufferHandle PageTable;
                public BufferHandle Requests;
                public int Streaming;
                public int RequestCapacity;
                public BufferHandle CullingStatistics;public BufferHandle Debug;public int DebugMode;
                public TextureHandle Hzb;
                public Vector4 ScreenSize;
                public Vector4 HzbSize;
                public Matrix4x4 ViewProjection;
                public Vector4[] FrustumPlanes;
                // 配置の差し込み口が決めた cull 空間の平面(項目ごと)。差し込み口が無ければ使わず、cameraの平面を共有する。
                public readonly Vector4[] PlacementPlanes=new Vector4[6];
                public int FrustumEnabled;
                public int OcclusionEnabled;
                public int ReversedZ;
                public float TextureYSign;
                public ComputeShader Shader;
                public int ResetKernel;
                public int RefineKernel;
                public int SelectKernel;
                public BufferHandle GroupLinks;
                public BufferHandle LevelNodes;
                public int[] LevelStarts;
                public int MaximumLevel;
                public int CopyKernel;
                public BufferHandle ClusterOutput;
                // 2 パスの遮蔽(OcclusionEnabled のときだけ使う)。ClusterOutputB は 2 パス目の出力位置、ClusterVisible は直前の描画で見えていた cluster。
                public BufferHandle ClusterOutputB;public BufferHandle ClusterVisible;
                public int BeginDeferredKernel;public int DeferredKernel;
                public int ClusterCount;
                public BufferHandle SourceIndices;
                public BufferHandle Clusters;
                public BufferHandle Nodes;
                public BufferHandle MaterialRanges;
                public BufferHandle PageResidency;
                public BufferHandle VisibleIndices;
                public BufferHandle RefinementState;
                public BufferHandle SelectionFlags;
                public BufferHandle Arguments;
                public Matrix4x4 ObjectToWorld;
                public Vector3 CameraPosition;
                public float MaximumScale;
                public float ProjectionScale;
                public float NearPlane;
                public float TargetErrorPixels;
                public float Hysteresis;
                public int Orthographic;
                public int MaterialCount;
                public int NodeCount;
                public int PageCount;
            }

            private sealed class FeedbackPassData{
                public VirtualGeometryGpuPage Page;
                public VirtualGeometrySelectionState Selection;
            }

            private sealed class ClusterCullPassData{
                public ComputeShader Shader;public int ResetKernel;public int CullKernel;
                public VirtualGeometryClusterCameraState State;public int CandidateCount;public int DrawCount;
                public BufferHandle Candidates;public BufferHandle DrawRecords;public BufferHandle Bounds;public BufferHandle TemplateRanges;public BufferHandle TemplateIndices;
                public BufferHandle VisibleIndices;public BufferHandle Arguments;public BufferHandle Statistics;
                public int SlotVertexCount;public int SlotClusterCount;
                public TextureHandle Hzb;public Vector4 ScreenSize;public Vector4 HzbSize;public Matrix4x4 ViewProjection;public Vector4[] FrustumPlanes;
                public int FrustumEnabled;public int OcclusionEnabled;public int ReversedZ;public float TextureYSign;
                public Vector3 CameraPosition;public float NearPlane;
            }

            private sealed class DrawData{
                // 同じbufferを複数のdrawで使うとき、passに1回だけ宣言するための所有者(供給元×cameraの状態)。
                public object Owner;
                // ビルド済みmeshの項目だけ持つ(実行時生成clusterでは null)。
                public VirtualGeometryGpuPage Page;public VirtualGeometrySelectionState Selection;public BufferHandle Debug;
                public Material Material;public int Pass;
                public BufferHandle Vertices;
                public BufferHandle Indices;
                public BufferHandle Arguments;
                public Matrix4x4 ObjectToWorld;public bool InvertCulling;
                // draw 専用の値(Omni の物体ごとの値など)。null なら共有の MaterialPropertyBlock を使う。
                public MaterialPropertyBlock Properties;
                public PerObjectLighting Lighting;
                public int ArgumentsOffset;
            }

            /// <summary>
            /// procedural描画にはUnityのper-object light list・light probeが付かないため、URPのshaderが読むper-draw値を明示して渡す。
            /// 環境光はRenderSettingsのSH、Forwardの追加lightはvisible light順から主光源を除いたURPの追加light番号(最大8個)。Forward+はclusterから読むので不要。
            /// </summary>
            private sealed class PerObjectLighting{public Vector4[] Ambient;public Vector4 LightData;public Vector4 PackedLightIndices;}
            private static readonly int[] AmbientIds={Shader.PropertyToID("unity_SHAr"),Shader.PropertyToID("unity_SHAg"),Shader.PropertyToID("unity_SHAb"),
                Shader.PropertyToID("unity_SHBr"),Shader.PropertyToID("unity_SHBg"),Shader.PropertyToID("unity_SHBb"),Shader.PropertyToID("unity_SHC")};
            private static readonly int LightDataId=Shader.PropertyToID("unity_LightData");
            private static readonly int PackedLightIndicesId=Shader.PropertyToID("unity_PackedLightIndices");
            private static readonly int WorldTransformParamsId=Shader.PropertyToID("unity_WorldTransformParams");
            // 環境反射。通常Rendererは描画ごとにUnityが設定するが、procedural描画には設定されず黒になって暗く見える。既定(skybox等)のcubemapを渡す。
            private static readonly int SpecCubeId=Shader.PropertyToID("unity_SpecCube0");
            private static readonly int SpecCubeHdrId=Shader.PropertyToID("unity_SpecCube0_HDR");
            // draw(cell)ごとにpassを作ると、RenderGraphの記録・compile・実行がdraw数に比例して重くなるため、
            // 描画はcameraにつき数個のpassへまとめ、中のdrawを1つずつ処理する。全部を1 passにすると逆に遅い(passが巨大になり、GPUでも遅くなる)ので、一定数で区切る。
            private const int PassBatchSize=12;
            private sealed class SelectionBatch{public List<SelectionPassData> Items;public int Start,End;}
            private sealed class DrawBatch{public List<DrawData> Items;public int Start,End;}
            private sealed class FeedbackBatch{public List<FeedbackPassData> Items;public int Start,End;}
            // 項目は使い回す。graphの実行は同じcameraのRecordの直後で、次のcameraのRecordより前に終わる。
            private readonly List<SelectionPassData> selectItems=new List<SelectionPassData>();private int selectCount;
            private readonly List<DrawData> drawItems=new List<DrawData>();private int drawCount;
            // 2 パス目の描画(遮蔽の判定をするビルド済みmeshだけ)。
            private readonly List<DrawData> deferredDrawItems=new List<DrawData>();private int deferredDrawCount;
            private readonly List<FeedbackPassData> feedbackItems=new List<FeedbackPassData>();private int feedbackCount;
            // 同じpageのbufferは複数instanceが共有するため、passごとに1回だけ宣言する(BufferHandleはIEquatableを持たず、HashSetのキーにするとbox化で遅いので参照で数える)。
            private readonly HashSet<VirtualGeometryGpuPage> declaredPages=new HashSet<VirtualGeometryGpuPage>();
            private readonly HashSet<VirtualGeometrySelectionState> declaredSelections=new HashSet<VirtualGeometrySelectionState>();
            private readonly Vector4[] planeVectors=new Vector4[6];
            private readonly HashSet<object> declaredOwners=new HashSet<object>();
            private readonly Dictionary<int,PerObjectLighting> lightingByLayer=new Dictionary<int,PerObjectLighting>();

            /// <summary>部品をこのcameraで描く空間。配置の差し込み口が無ければ、Transformの行列とcameraのworld空間。</summary>
            private struct InstancePlacement{
                public Matrix4x4 ObjectToWorld;
                public Matrix4x4 ObjectToCull;
                public Vector3 CameraPosition;
                public Matrix4x4 ViewProjection;
                // 差し込み口が決めたcull空間の平面(無ければ nullで、cameraの平面を使う)。
                public Plane[] Planes;
                public float NearPlane;
                public float MaximumScale;
                public bool OcclusionAllowed;
                public MaterialPropertyBlock Properties;
            }

            // 描く対象か。無効・layer外・page未準備・専用描画を使わないcamera・配置できない・視錐台の外のinstanceは、選択・描画・feedbackのpassを作らない。
            private bool PassesGate(VirtualGeometryRenderer instance,Plane[] planes,in VirtualGeometryClusterView view,out VirtualGeometryGpuPage page,out InstancePlacement placed){
                page=null;placed=default;
                if(instance==null||!instance.isActiveAndEnabled||(this.camera.cullingMask&(1<<instance.gameObject.layer))==0||!instance.TryGetGpuPage(out page)){return false;}
                if(!instance.CanDrawVirtual(this.camera)){return false;}
                IVirtualGeometryInstancePlacement placement=instance.Placement;
                if(placement==null){
                    Matrix4x4 matrix=instance.transform.localToWorldMatrix;
                    placed.ObjectToWorld=matrix;placed.ObjectToCull=matrix;placed.CameraPosition=view.CameraPosition;placed.ViewProjection=view.ViewProjection;
                    placed.Planes=null;placed.NearPlane=view.NearPlane;placed.MaximumScale=instance.MaximumWorldScale;placed.OcclusionAllowed=true;placed.Properties=null;
                    if(instance.EnableFrustumCulling&&!GeometryUtility.TestPlanesAABB(planes,instance.WorldBounds)){return false;}
                    return true;
                }
                MaterialPropertyBlock properties=instance.GetPlacementProperties(this.camera);
                if(!placement.TryDescribe(instance,in view,properties,out VirtualGeometryInstancePose pose)){return false;}
                VirtualGeometryClusterCullSpace space=pose.CullSpace;
                if(space.Planes==null){return false;}
                placed.ObjectToWorld=pose.ObjectToWorld;placed.ObjectToCull=pose.ObjectToCull;placed.CameraPosition=space.CameraPosition;placed.ViewProjection=space.ViewProjection;
                placed.Planes=space.Planes;placed.NearPlane=space.NearPlane;placed.MaximumScale=MaximumScaleOf(pose.ObjectToCull);placed.OcclusionAllowed=space.OcclusionAllowed;placed.Properties=properties;
                if(instance.EnableFrustumCulling&&!GeometryUtility.TestPlanesAABB(space.Planes,instance.BoundsIn(pose.ObjectToCull))){return false;}
                return true;
            }

            private static float MaximumScaleOf(Matrix4x4 matrix){
                float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
                float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
                float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
                return Mathf.Max(x,Mathf.Max(y,z));
            }

            private SelectionPassData AcquireSelect(){
                if(this.selectCount==this.selectItems.Count){this.selectItems.Add(new SelectionPassData());}
                return this.selectItems[this.selectCount++];
            }
            private FeedbackPassData AcquireFeedback(){
                if(this.feedbackCount==this.feedbackItems.Count){this.feedbackItems.Add(new FeedbackPassData());}
                return this.feedbackItems[this.feedbackCount++];
            }

            // 選択の前に、material・node・page ごとの状態を 0 に戻す(別 pass にして、GPU 時間を選択と分けて測れるようにする)。
            private static void ExecuteSelectReset(SelectionPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;
                context.cmd.SetComputeIntParam(shader,StreamingId,input.Streaming);
                context.cmd.SetComputeIntParam(shader,RequestCapacityId,input.RequestCapacity);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,RequestsId,input.Requests);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,CullingStatisticsId,input.CullingStatistics);
                context.cmd.SetComputeIntParam(shader,MaterialCountId,input.MaterialCount);
                context.cmd.SetComputeIntParam(shader,NodeCountId,input.NodeCount);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,MaterialRangesId,input.MaterialRanges);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,SelectionFlagsId,input.SelectionFlags);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,ArgumentsId,input.Arguments);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,RefinementStateId,input.RefinementState);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,ClusterOutputId,input.ClusterOutput);
                context.cmd.SetComputeBufferParam(shader,input.ResetKernel,ClusterOutputBId,input.ClusterOutputB);
                context.cmd.SetComputeIntParam(shader,ClusterCountId,input.ClusterCount);
                context.cmd.SetComputeIntParam(shader,PageCountId,input.PageCount);
                int resetGroups=(Mathf.Max(Mathf.Max(input.MaterialCount,input.ClusterCount),Mathf.Max(input.NodeCount,input.PageCount))+63)/64;
                context.cmd.DispatchCompute(shader,input.ResetKernel,Mathf.Max(1,resetGroups),1,1);
            }

            private static void ExecuteSelect(SelectionPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;
                context.cmd.SetComputeIntParam(shader,"_VGDebugMode",input.DebugMode);context.cmd.SetComputeBufferParam(shader,input.SelectKernel,"_VGVisibleDebug",input.Debug);
                context.cmd.SetComputeIntParam(shader,StreamingId,input.Streaming);
                context.cmd.SetComputeIntParam(shader,RequestCapacityId,input.RequestCapacity);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,RequestsId,input.Requests);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,PageTableId,input.PageTable);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,CullingStatisticsId,input.CullingStatistics);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,ClusterVisibleId,input.ClusterVisible);
                context.cmd.SetComputeVectorParam(shader,ScreenSizeId,input.ScreenSize);
                context.cmd.SetComputeVectorParam(shader,HzbSizeId,input.HzbSize);
                context.cmd.SetComputeMatrixParam(shader,ViewProjectionId,input.ViewProjection);
                context.cmd.SetComputeVectorArrayParam(shader,FrustumPlanesId,input.FrustumPlanes);
                context.cmd.SetComputeIntParam(shader,FrustumEnabledId,input.FrustumEnabled);
                context.cmd.SetComputeIntParam(shader,OcclusionEnabledId,input.OcclusionEnabled);
                context.cmd.SetComputeIntParam(shader,ReversedZId,input.ReversedZ);
                context.cmd.SetComputeFloatParam(shader,DepthBiasId,0.00001f);
                context.cmd.SetComputeFloatParam(shader,TextureYSignId,input.TextureYSign);
                context.cmd.SetComputeIntParam(shader,MaterialCountId,input.MaterialCount);
                context.cmd.SetComputeIntParam(shader,NodeCountId,input.NodeCount);
                context.cmd.SetComputeIntParam(shader,PageCountId,input.PageCount);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,SourceIndicesId,input.SourceIndices);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,ClustersId,input.Clusters);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,NodesId,input.Nodes);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,MaterialRangesId,input.MaterialRanges);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,PageResidencyId,input.PageResidency);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,VisibleIndicesId,input.VisibleIndices);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,RefinementStateId,input.RefinementState);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,SelectionFlagsId,input.SelectionFlags);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,ArgumentsId,input.Arguments);
                context.cmd.SetComputeBufferParam(shader,input.SelectKernel,ClusterOutputId,input.ClusterOutput);
                context.cmd.SetComputeMatrixParam(shader,ObjectToWorldId,input.ObjectToWorld);
                context.cmd.SetComputeVectorParam(shader,CameraPositionId,input.CameraPosition);
                context.cmd.SetComputeFloatParam(shader,MaximumScaleId,input.MaximumScale);
                context.cmd.SetComputeFloatParam(shader,ProjectionScaleId,input.ProjectionScale);
                context.cmd.SetComputeFloatParam(shader,NearPlaneId,input.NearPlane);
                context.cmd.SetComputeFloatParam(shader,TargetErrorPixelsId,input.TargetErrorPixels);
                context.cmd.SetComputeFloatParam(shader,HysteresisId,input.Hysteresis);
                context.cmd.SetComputeIntParam(shader,OrthographicId,input.Orthographic);
                // 細分化の可否を、最粗の段から段ごとに決める(消費者は必ず上の段にあるので、段の順序だけで結果が決まる)。
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,NodesId,input.Nodes);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,ClustersId,input.Clusters);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,MaterialRangesId,input.MaterialRanges);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,PageResidencyId,input.PageResidency);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,RefinementStateId,input.RefinementState);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,GroupLinksId,input.GroupLinks);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,RequestsId,input.Requests);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,PageTableId,input.PageTable);
                context.cmd.SetComputeIntParam(shader,ClusterCountId,input.ClusterCount);
                context.cmd.SetComputeBufferParam(shader,input.RefineKernel,LevelNodesId,input.LevelNodes);
                // 段 0(leaf)は細分化の入力を持たないので処理しない。
                for(int level=input.MaximumLevel;level>=1;level--){
                    int levelStart=input.LevelStarts[level];int levelCount=input.LevelStarts[level+1]-levelStart;
                    if(levelCount<=0){continue;}
                    context.cmd.SetComputeIntParam(shader,LevelStartId,levelStart);
                    context.cmd.SetComputeIntParam(shader,LevelCountId,levelCount);
                    context.cmd.DispatchCompute(shader,input.RefineKernel,(levelCount+63)/64,1,1);
                }
                // 描く cluster を決め、cull して出力位置を確保する(2D。x は最大 65535 group)。
                int clusterGroups=Mathf.Max(1,(input.ClusterCount+63)/64);
                context.cmd.DispatchCompute(shader,input.SelectKernel,Mathf.Min(clusterGroups,65535),(clusterGroups+65534)/65535,1);
                // 出力位置を確保した cluster ごとに 1 group で、可視 index をコピーする(2D。x は最大 65535)。
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,ClusterOutputId,input.ClusterOutput);
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,ClustersId,input.Clusters);
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,SourceIndicesId,input.SourceIndices);
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,VisibleIndicesId,input.VisibleIndices);
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,PageTableId,input.PageTable);
                context.cmd.SetComputeBufferParam(shader,input.CopyKernel,"_VGVisibleDebug",input.Debug);
                int copyGroupsX=Mathf.Min(Mathf.Max(1,input.ClusterCount),65535);
                int copyGroupsY=(Mathf.Max(1,input.ClusterCount)+65534)/65535;
                context.cmd.DispatchCompute(shader,input.CopyKernel,copyGroupsX,copyGroupsY,1);
            }

            public DrawPass(ComputeShader selectionShader,CopyDepthPass depthCopy,bool prepassStage,bool shadowStage=false){
                this.depthCopy=depthCopy;this.prepassStage=prepassStage;this.shadowStage=shadowStage;
                this.selectionShader=selectionShader;
                if(selectionShader!=null){this.resetKernel=selectionShader.FindKernel("Reset");this.refineKernel=selectionShader.FindKernel("RefineGroups");this.selectKernel=selectionShader.FindKernel("SelectClusters");this.copyKernel=selectionShader.FindKernel("CopyIndices");this.beginDeferredKernel=selectionShader.FindKernel("BeginDeferred");this.deferredKernel=selectionShader.FindKernel("SelectDeferred");}
                this.renderPassEvent=shadowStage?RenderPassEvent.AfterRenderingShadows:prepassStage?RenderPassEvent.AfterRenderingPrePasses:RenderPassEvent.AfterRenderingOpaques;
                // HZB samplingとVG後のdepth copyにはdescriptor付きの中間depthが必要。
                if(!prepassStage&&!shadowStage){this.ConfigureInput(ScriptableRenderPassInput.Depth);}
                if(!shadowStage){this.requiresIntermediateTexture=true;}
                // URPはイベント区間で注入するため、AfterRenderingOpaques-1は通常opaqueの前になる。
            }

            public void Setup(Camera camera,ScriptableRenderer renderer){this.camera=camera;this.renderer=renderer;}

            private bool UsesDepthPriming(){
                if(this.renderer==null||UseDepthPrimingProperty==null){return false;}
                return UseDepthPrimingProperty.GetValue(this.renderer) is bool value&&value;
            }

            private DrawData AcquireDraw(){
                if(this.drawCount==this.drawItems.Count){this.drawItems.Add(new DrawData());}
                return this.drawItems[this.drawCount++];
            }
            private DrawData AcquireDeferredDraw(){
                if(this.deferredDrawCount==this.deferredDrawItems.Count){this.deferredDrawItems.Add(new DrawData());}
                return this.deferredDrawItems[this.deferredDrawCount++];
            }

            private static PerObjectLighting CollectLights(UniversalLightData data,int layer){
                var result=new PerObjectLighting();var ambient=new SHCoefficients(RenderSettings.ambientProbe);
                result.Ambient=new[]{ambient.SHAr,ambient.SHAg,ambient.SHAb,ambient.SHBr,ambient.SHBg,ambient.SHBb,ambient.SHC};
                var indices=new uint[8];int count=0;float mainIncluded=0;
                for(int lightIndex=0;lightIndex<data.visibleLights.Length;lightIndex++){
                    VisibleLight light=data.visibleLights[lightIndex];if(light.light!=null&&(light.light.cullingMask&(1<<layer))==0){continue;}
                    if(lightIndex==data.mainLightIndex){mainIncluded=1;continue;}
                    if(count>=indices.Length||data.additionalLightsCount==0){continue;}
                    int additional=lightIndex;
                    if(data.mainLightIndex>=0&&lightIndex>data.mainLightIndex){additional--;}
                    indices[count++]=(uint)additional;
                }
                result.LightData=new Vector4(0,count,mainIncluded,0);
                result.PackedLightIndices=new Vector4(Pack(indices[0],indices[1]),Pack(indices[2],indices[3]),Pack(indices[4],indices[5]),Pack(indices[6],indices[7]));
                return result;
            }
            // URPのUBO経路は16bitの追加light番号を2個ずつfloatのbit列へ詰める(RealtimeLights.hlsl GetPerObjectLightIndex)。
            private static float Pack(uint low,uint high){return System.BitConverter.Int32BitsToSingle((int)((low&0xFFFF)|((high&0xFFFF)<<16)));}

            // properties: draw ごとに値が変わるbuffer類を毎回上書きする。applyShared: 光源・環境光・反射・巻き順など、同じ値の間は再設定が要らない値を今回設定するか。
            private static void ExecuteDraw(DrawData input,RasterGraphContext context,MaterialPropertyBlock properties,bool applyShared){
                properties.SetBuffer(VerticesId,(GraphicsBuffer)input.Vertices);
                properties.SetBuffer(IndicesId,(GraphicsBuffer)input.Indices);
                properties.SetBuffer("_VGDrawArguments",(GraphicsBuffer)input.Arguments);properties.SetInt("_VGDrawCommand",input.ArgumentsOffset/16);
                if(applyShared){
                    for(int i=0;i<AmbientIds.Length;i++){properties.SetVector(AmbientIds[i],input.Lighting.Ambient[i]);}
                    properties.SetVector(LightDataId,input.Lighting.LightData);properties.SetVector(PackedLightIndicesId,input.Lighting.PackedLightIndices);
                    float handedness=1;if(input.InvertCulling){handedness=-1;}
                    properties.SetVector(WorldTransformParamsId,new Vector4(0,0,0,handedness));
                    if(ReflectionProbe.defaultTexture!=null){
                        properties.SetTexture(SpecCubeId,ReflectionProbe.defaultTexture);properties.SetVector(SpecCubeHdrId,ReflectionProbe.defaultTextureHDRDecodeValues);
                    }
                }
                // procedural描画は負のscaleで裏表が反転しても自動で反転されないため、通常Rendererと同じ面を残すよう明示する。
                context.cmd.SetInvertCulling(input.InvertCulling);
                context.cmd.DrawProceduralIndirect(input.ObjectToWorld,input.Material,input.Pass,MeshTopology.Triangles,(GraphicsBuffer)input.Arguments,input.ArgumentsOffset,properties);
                context.cmd.SetInvertCulling(false);
            }

            // ビルド済みmesh(VirtualGeometryRenderer)ごとに、階層選択・描画・feedbackの項目を足す。passは呼び出し側がまとめて出す。
            private void CollectRenderers(RenderGraph graph,Vector4 screenSize,Vector4 hzbSize,Matrix4x4 viewProjection,Plane[] planes,
                float projectionScale,float nearPlane,int reversedZ,float textureYSign,Vector3 cameraPosition,UniversalLightData lightData){
                IReadOnlyList<VirtualGeometryRenderer> renderers=VirtualGeometryRenderRegistry.Renderers;
                if(renderers.Count==0||this.selectionShader==null){return;}
                int orthographic=0;if(this.camera.orthographic){orthographic=1;}
                var view=new VirtualGeometryClusterView(this.camera,cameraPosition,planes,projectionScale,nearPlane,this.camera.orthographic,viewProjection);
                for(int rendererIndex=0;rendererIndex<renderers.Count;rendererIndex++){
                    VirtualGeometryRenderer instance=renderers[rendererIndex];
                    if(!this.PassesGate(instance,planes,in view,out VirtualGeometryGpuPage page,out InstancePlacement placed)){continue;}
                    BufferHandle vertices=graph.ImportBuffer(page.VertexBuffer);
                    BufferHandle sourceIndices=graph.ImportBuffer(page.IndexBuffer);
                    VirtualGeometrySelectionState selection=null;
                    if(page.HasHierarchy){selection=instance.GetSelection(this.camera);}
                    GraphicsBuffer argumentsBuffer=page.ArgumentsBuffer;
                    if(selection!=null){argumentsBuffer=selection.ArgumentsBuffer;}
                    BufferHandle arguments=graph.ImportBuffer(argumentsBuffer);
                    BufferHandle drawIndices=sourceIndices;bool twoPhase=false;
                    if(page.HasHierarchy){
                        SelectionPassData data=this.AcquireSelect();
                        data.Page=page;
                        data.PageTable=graph.ImportBuffer(page.PageTableBuffer);data.Requests=graph.ImportBuffer(selection.FeedbackBuffer);
                        data.Streaming=0;if(page.IsStreaming){data.Streaming=1;}
                        data.RequestCapacity=page.RequestCapacity;
                        data.Shader=this.selectionShader;data.ResetKernel=this.resetKernel;data.RefineKernel=this.refineKernel;data.SelectKernel=this.selectKernel;data.CopyKernel=this.copyKernel;
                        data.GroupLinks=graph.ImportBuffer(page.GroupLinkBuffer);data.LevelNodes=graph.ImportBuffer(page.LevelNodeBuffer);data.LevelStarts=page.LevelStarts;data.MaximumLevel=page.MaximumLevel;
                        data.ClusterOutput=graph.ImportBuffer(selection.ClusterOutputBuffer);data.ClusterCount=selection.ClusterCount;data.ClusterOutputB=graph.ImportBuffer(selection.ClusterOutputBBuffer);data.ClusterVisible=graph.ImportBuffer(selection.ClusterVisibleBuffer);data.BeginDeferredKernel=this.beginDeferredKernel;data.DeferredKernel=this.deferredKernel;
                        data.Debug=graph.ImportBuffer(selection.DebugBuffer);data.DebugMode=(int)instance.DebugView;
                        data.CullingStatistics=graph.ImportBuffer(selection.CullingStatisticsBuffer);data.ScreenSize=screenSize;data.HzbSize=hzbSize;
                        data.ViewProjection=placed.ViewProjection;
                        data.FrustumPlanes=this.planeVectors;
                        if(placed.Planes!=null){
                            for(int i=0;i<6;i++){data.PlacementPlanes[i]=new Vector4(placed.Planes[i].normal.x,placed.Planes[i].normal.y,placed.Planes[i].normal.z,placed.Planes[i].distance);}
                            data.FrustumPlanes=data.PlacementPlanes;
                        }
                        data.FrustumEnabled=0;if(instance.EnableFrustumCulling){data.FrustumEnabled=1;}
                        data.OcclusionEnabled=0;if(instance.EnableOcclusionCulling&&placed.OcclusionAllowed&&VirtualGeometryClusterShaders.Hzb!=null){data.OcclusionEnabled=1;}twoPhase=data.OcclusionEnabled!=0;
                        data.ReversedZ=reversedZ;data.TextureYSign=textureYSign;
                        data.SourceIndices=sourceIndices;data.Clusters=graph.ImportBuffer(page.ClusterBuffer);data.Nodes=graph.ImportBuffer(page.NodeBuffer);
                        data.MaterialRanges=graph.ImportBuffer(page.MaterialRangeBuffer);data.PageResidency=graph.ImportBuffer(page.PageResidencyBuffer);
                        data.VisibleIndices=graph.ImportBuffer(selection.VisibleIndexBuffer);data.RefinementState=graph.ImportBuffer(selection.RefinementStateBuffer);
                        data.SelectionFlags=graph.ImportBuffer(selection.SelectionFlagsBuffer);data.Arguments=arguments;
                        data.ObjectToWorld=placed.ObjectToCull;data.CameraPosition=placed.CameraPosition;
                        data.MaximumScale=placed.MaximumScale;
                        data.ProjectionScale=projectionScale;data.NearPlane=placed.NearPlane;
                        data.TargetErrorPixels=instance.LodErrorThresholdPixels;data.Hysteresis=instance.LodHysteresis;
                        data.Orthographic=orthographic;data.MaterialCount=page.MaterialCount;data.NodeCount=page.NodeCount;data.PageCount=page.PageCount;
                        drawIndices=data.VisibleIndices;
                    }
                    int layer=instance.gameObject.layer;
                    if(!this.lightingByLayer.TryGetValue(layer,out PerObjectLighting lighting)){
                        lighting=CollectLights(lightData,layer);this.lightingByLayer.Add(layer,lighting);
                    }
                    GraphicsBuffer debugBuffer=page.LegacyDebugBuffer;if(selection!=null){debugBuffer=selection.DebugBuffer;}
                    BufferHandle debugHandle=graph.ImportBuffer(debugBuffer);
                    Matrix4x4 objectToWorld=placed.ObjectToWorld;
                    for(int materialSlot=0;materialSlot<page.MaterialCount;materialSlot++){
                        if(!instance.TryResolveDrawMaterial(materialSlot,out Material drawMaterial,out int drawPass)){continue;}
                        DrawData item=this.AcquireDraw();
                        item.Owner=page;item.Page=page;item.Selection=selection;item.Properties=placed.Properties;
                        instance.MarkVirtualDrawn();
                        item.Material=drawMaterial;item.Pass=drawPass;item.Lighting=lighting;
                        item.Debug=debugHandle;
                        item.Vertices=vertices;item.Indices=drawIndices;item.Arguments=arguments;
                        item.ObjectToWorld=objectToWorld;item.InvertCulling=objectToWorld.determinant<0;
                        item.ArgumentsOffset=materialSlot*4*sizeof(uint);
                        if(twoPhase){
                            // 2 パス目の描画(1 パス目の描画のあと、今フレームの深度から作った HZB で見えると判った cluster)。同じ material・Properties・光源で、引数の行だけ違う。
                            DrawData later=this.AcquireDeferredDraw();
                            later.Owner=item.Owner;later.Page=item.Page;later.Selection=item.Selection;later.Properties=item.Properties;later.Material=item.Material;later.Pass=item.Pass;later.Lighting=item.Lighting;
                            later.Debug=item.Debug;later.Vertices=item.Vertices;later.Indices=item.Indices;later.Arguments=item.Arguments;later.ObjectToWorld=item.ObjectToWorld;later.InvertCulling=item.InvertCulling;
                            later.ArgumentsOffset=(page.MaterialCount+materialSlot)*4*sizeof(uint);
                        }
                    }
                    // 全pageが常駐済み、またはcameraが静止して要求がない間はfeedbackのreadbackを出さない(間引きの規則はShouldRequestFeedback)。
                    if(page.IsStreaming&&selection!=null&&!page.StreamingController.IsFullyResident){
                        VirtualGeometryStreamingStatistics streaming=page.StreamingController.Statistics;
                        if(selection.ShouldRequestFeedback(rendererIndex,streaming.Queued+streaming.Loading+streaming.Uploading>0)){
                            FeedbackPassData feedback=this.AcquireFeedback();
                            feedback.Page=page;feedback.Selection=selection;
                        }
                    }
                }
            }

            // 実行時生成clusterの供給元ごとに、候補slotのcull passを出し、drawごとの描画項目を足す。供給元はcameraあたり数個なのでpassはまとめない。
            // cull は供給元が決めた空間(既定は world、Omni ではカメラ相対の物理空間)で行う。
            // この camera で描く供給元か。
            private bool IsDrawable(VirtualGeometryClusterSource source){
                return source!=null&&source.isActiveAndEnabled&&(this.camera.cullingMask&(1<<source.gameObject.layer))!=0&&source.CanDraw(this.camera);
            }

            // forward の段で cull が要る供給元があるか(prepass の段で cull した供給元は除く)。無ければ HZB を作らない。
            private bool AnySourceNeedsCull(){
                IReadOnlyList<VirtualGeometryClusterSource> sources=VirtualGeometryClusterSourceRegistry.Sources;
                for(int i=0;i<sources.Count;i++){
                    VirtualGeometryClusterSource source=sources[i];
                    if(!this.IsDrawable(source)){continue;}
                    if(!source.TryGetExistingCameraState(this.camera,out VirtualGeometryClusterCameraState state)||!state.CulledInPrepass){return true;}
                }
                return false;
            }

            /// <summary>
            /// 供給元ごとに cull(prepass の段で済んでいれば省く)と、描画の項目を足す。prepass の段では depthPassNormals に応じて VG の深度の pass を描き、
            /// cull した camera の状態に印を付けて forward の段に渡す。hzb が無効なら遮蔽の判定をしない(空の texture を渡す)。
            /// </summary>
            private void RecordClusterSources(RenderGraph graph,TextureHandle hzb,Vector4 screenSize,Vector4 hzbSize,Matrix4x4 viewProjection,Plane[] planes,
                float projectionScale,float nearPlane,int reversedZ,float textureYSign,Vector3 cameraPosition,UniversalLightData lightData,bool depthPassNormals){
                IReadOnlyList<VirtualGeometryClusterSource> sources=VirtualGeometryClusterSourceRegistry.Sources;
                if(sources.Count==0){return;}
                ComputeShader shader=VirtualGeometryClusterShaders.Cull;
                if(shader==null){return;}
                bool hasHzb=hzb.IsValid();
                var view=new VirtualGeometryClusterView(this.camera,cameraPosition,planes,projectionScale,nearPlane,this.camera.orthographic,viewProjection);
                for(int sourceIndex=0;sourceIndex<sources.Count;sourceIndex++){
                    VirtualGeometryClusterSource source=sources[sourceIndex];
                    if(!this.IsDrawable(source)){continue;}
                    if(!VirtualGeometryMaterials.TryResolveSource(source.Material,out Material drawMaterial,out int drawPass,out string _)){continue;}
                    if(this.prepassStage){
                        drawPass=VirtualGeometryMaterials.FindDepthPass(drawMaterial,depthPassNormals);
                    }
                    VirtualGeometryClusterPool pool=source.Pool;
                    VirtualGeometryClusterCameraState state=source.GetCameraState(this.camera);
                    bool culled=!this.prepassStage&&state.CulledInPrepass;
                    state.CulledInPrepass=false;
                    BufferHandle vertices=graph.ImportBuffer(pool.Vertices);
                    BufferHandle visible=graph.ImportBuffer(state.VisibleIndices);
                    BufferHandle arguments=graph.ImportBuffer(state.Arguments);
                    if(culled){
                        // prepass の段で cull した結果(可視 index と indirect args)をそのまま描く。
                        if(state.CandidateCount==0){continue;}
                        this.AddDrawItems(source,state,drawMaterial,drawPass,vertices,visible,arguments,lightData);
                        continue;
                    }
                    if(!hasHzb&&!this.prepassStage){continue;}
                    int candidates=source.CollectCandidates(in view,state);
                    if(candidates==0){continue;}
                    if(this.prepassStage){state.CulledInPrepass=true;}
                    if(!hasHzb){
                        // 遮蔽の判定をしない(prepass の段では現 frame の深度がまだ無い)。compute には空の 1×1 の texture を渡す。
                        hzb=graph.CreateTexture(new TextureDesc(1,1){name="Virtual Geometry Empty HZB",colorFormat=GraphicsFormat.R32_SFloat,enableRandomWrite=true,clearBuffer=true,clearColor=Color.black});
                    }
                    VirtualGeometryClusterCullSpace space=state.CullSpace;
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<ClusterCullPassData>("Virtual Geometry Cluster Cull",out ClusterCullPassData data,VirtualGeometryDiagnostics.Select)){
                        data.Shader=shader;data.ResetKernel=VirtualGeometryClusterShaders.ResetKernel;data.CullKernel=VirtualGeometryClusterShaders.CullKernel;
                        data.State=state;data.CandidateCount=candidates;data.DrawCount=state.DrawCount;
                        data.Candidates=graph.ImportBuffer(state.Candidates);data.DrawRecords=graph.ImportBuffer(state.DrawRecords);data.Bounds=graph.ImportBuffer(pool.ClusterBounds);
                        data.TemplateRanges=graph.ImportBuffer(pool.TemplateRanges);data.TemplateIndices=graph.ImportBuffer(pool.TemplateIndices);
                        data.VisibleIndices=visible;data.Arguments=arguments;data.Statistics=graph.ImportBuffer(state.Statistics);
                        data.SlotVertexCount=pool.Layout.SlotVertexCount;data.SlotClusterCount=pool.Layout.SlotClusterCount;
                        data.Hzb=hzb;data.ScreenSize=screenSize;data.HzbSize=hzbSize;data.ViewProjection=space.ViewProjection;data.FrustumPlanes=state.PlaneData;
                        data.FrustumEnabled=0;if(source.EnableFrustumCulling){data.FrustumEnabled=1;}
                        data.OcclusionEnabled=0;if(hasHzb&&source.EnableOcclusionCulling&&space.OcclusionAllowed){data.OcclusionEnabled=1;}
                        data.ReversedZ=reversedZ;data.TextureYSign=textureYSign;
                        data.CameraPosition=space.CameraPosition;data.NearPlane=space.NearPlane;
                        builder.UseTexture(hzb,AccessFlags.Read);
                        builder.UseBuffer(data.Candidates,AccessFlags.ReadWrite);builder.UseBuffer(data.DrawRecords,AccessFlags.ReadWrite);builder.UseBuffer(data.Bounds,AccessFlags.Read);
                        builder.UseBuffer(data.TemplateRanges,AccessFlags.Read);builder.UseBuffer(data.TemplateIndices,AccessFlags.Read);
                        builder.UseBuffer(data.VisibleIndices,AccessFlags.Write);builder.UseBuffer(data.Arguments,AccessFlags.ReadWrite);builder.UseBuffer(data.Statistics,AccessFlags.ReadWrite);
                        builder.SetRenderFunc(static(ClusterCullPassData input,ComputeGraphContext context)=>ExecuteClusterCull(input,context));
                    }
                    this.AddDrawItems(source,state,drawMaterial,drawPass,vertices,visible,arguments,lightData);
                }
            }

            // cull した camera の状態の draw ごとに、描画の項目を足す(pass が無い material は描かない)。
            private void AddDrawItems(VirtualGeometryClusterSource source,VirtualGeometryClusterCameraState state,Material drawMaterial,int drawPass,
                BufferHandle vertices,BufferHandle visible,BufferHandle arguments,UniversalLightData lightData){
                if(drawPass<0){return;}
                PerObjectLighting lighting;
                int layer=source.gameObject.layer;
                if(!this.lightingByLayer.TryGetValue(layer,out lighting)){
                    lighting=CollectLights(lightData,layer);this.lightingByLayer.Add(layer,lighting);
                }
                for(int d=0;d<state.DrawCount;d++){
                    DrawData draw=this.AcquireDraw();
                    draw.Owner=state;draw.Properties=state.DrawProperties[d];
                    draw.Material=drawMaterial;draw.Pass=drawPass;draw.Lighting=lighting;
                    draw.Vertices=vertices;draw.Indices=visible;draw.Arguments=arguments;
                    Matrix4x4 objectToWorld=state.DrawObjectToWorld[d];
                    draw.ObjectToWorld=objectToWorld;draw.InvertCulling=objectToWorld.determinant<0;draw.ArgumentsOffset=d*4*sizeof(uint);
                }
            }

            private static void ExecuteClusterCull(ClusterCullPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;
                ComputeCommandBuffer cmd=context.cmd;
                cmd.SetBufferData((GraphicsBuffer)input.Candidates,input.State.CandidateData,0,0,input.CandidateCount*2);
                cmd.SetBufferData((GraphicsBuffer)input.DrawRecords,input.State.RecordData,0,0,input.DrawCount);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.DrawCountId,input.DrawCount);
                cmd.SetComputeBufferParam(shader,input.ResetKernel,VirtualGeometryClusterShaders.DrawRecordsId,input.DrawRecords);
                cmd.SetComputeBufferParam(shader,input.ResetKernel,VirtualGeometryClusterShaders.ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,input.ResetKernel,VirtualGeometryClusterShaders.StatisticsId,input.Statistics);
                cmd.DispatchCompute(shader,input.ResetKernel,(input.DrawCount+63)/64,1,1);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.SlotVertexCountId,input.SlotVertexCount);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.SlotClusterCountId,input.SlotClusterCount);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.CandidateCountId,input.CandidateCount);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.FrustumEnabledId,input.FrustumEnabled);
                cmd.SetComputeIntParam(shader,VirtualGeometryClusterShaders.OcclusionEnabledId,input.OcclusionEnabled);
                cmd.SetComputeVectorParam(shader,ScreenSizeId,input.ScreenSize);
                cmd.SetComputeVectorParam(shader,HzbSizeId,input.HzbSize);
                cmd.SetComputeMatrixParam(shader,ViewProjectionId,input.ViewProjection);
                cmd.SetComputeVectorArrayParam(shader,FrustumPlanesId,input.FrustumPlanes);
                cmd.SetComputeIntParam(shader,ReversedZId,input.ReversedZ);
                cmd.SetComputeFloatParam(shader,DepthBiasId,0.00001f);
                cmd.SetComputeFloatParam(shader,TextureYSignId,input.TextureYSign);
                cmd.SetComputeVectorParam(shader,CameraPositionId,input.CameraPosition);
                cmd.SetComputeFloatParam(shader,NearPlaneId,input.NearPlane);
                int kernel=input.CullKernel;
                cmd.SetComputeTextureParam(shader,kernel,HzbId,input.Hzb);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.CandidateSlotsId,input.Candidates);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.DrawRecordsId,input.DrawRecords);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.ClusterBoundsId,input.Bounds);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.TemplateRangesId,input.TemplateRanges);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.TemplateIndicesId,input.TemplateIndices);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.VisibleIndicesId,input.VisibleIndices);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.StatisticsId,input.Statistics);
                int groups=input.CandidateCount*input.SlotClusterCount;
                int groupsX=Mathf.Min(groups,65535);int groupsY=(groups+65534)/65535;
                cmd.DispatchCompute(shader,kernel,groupsX,groupsY,1);
            }

            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                using(RecordMarker.Auto()){this.Record(graph,frameData);}
            }

            // カメラごとの現フレーム深度だけを使用し、履歴や別カメラの遮蔽物を流用しない。
            private TextureHandle RecordHzb(RenderGraph graph,UniversalResourceData resources,Vector4 screenSize,Vector4 hzbSize,int hzbWidth,int hzbHeight,ProfilingSampler sampler){
                ComputeShader shader=VirtualGeometryClusterShaders.Hzb;
                if(shader==null){return default;}
                TextureDesc descriptor=new TextureDesc(hzbWidth,hzbHeight){
                    name="Virtual Geometry Current HZB",colorFormat=GraphicsFormat.R32_SFloat,
                    enableRandomWrite=true,useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Point
                };
                TextureHandle hzb=graph.CreateTexture(descriptor);
                using(IComputeRenderGraphBuilder builder=graph.AddComputePass<HzbPassData>("Virtual Geometry Current HZB",out HzbPassData data,sampler)){
                    data.Shader=shader;data.CopyKernel=VirtualGeometryClusterShaders.CopyDepthKernel;data.DownsampleKernel=VirtualGeometryClusterShaders.DownsampleKernel;
                    data.Depth=resources.activeDepthTexture;data.Hzb=hzb;data.ScreenSize=screenSize;data.HzbSize=hzbSize;
                    data.ReversedZ=SystemInfo.usesReversedZBuffer?1:0;
                    builder.UseTexture(data.Depth,AccessFlags.Read);builder.UseTexture(hzb,AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static(HzbPassData input,ComputeGraphContext context)=>{
                        context.cmd.SetComputeVectorParam(input.Shader,ScreenSizeId,input.ScreenSize);
                        context.cmd.SetComputeVectorParam(input.Shader,HzbSizeId,input.HzbSize);
                        context.cmd.SetComputeIntParam(input.Shader,ReversedZId,input.ReversedZ);
                        context.cmd.SetComputeTextureParam(input.Shader,input.CopyKernel,DepthSourceId,input.Depth,0,RenderTextureSubElement.Depth);
                        context.cmd.SetComputeTextureParam(input.Shader,input.CopyKernel,HzbDestinationId,input.Hzb,0);
                        context.cmd.DispatchCompute(input.Shader,input.CopyKernel,((int)input.HzbSize.x+7)/8,((int)input.HzbSize.y+7)/8,1);
                        for(int mip=1;mip<(int)input.HzbSize.z;mip++){
                            context.cmd.SetComputeIntParam(input.Shader,SourceMipId,mip-1);
                            context.cmd.SetComputeIntParam(input.Shader,DestinationMipId,mip);
                            context.cmd.SetComputeTextureParam(input.Shader,input.DownsampleKernel,HzbSourceId,input.Hzb);
                            context.cmd.SetComputeTextureParam(input.Shader,input.DownsampleKernel,HzbDestinationId,input.Hzb,mip);
                            int mipWidth=Mathf.Max(1,(int)input.HzbSize.x>>mip);int mipHeight=Mathf.Max(1,(int)input.HzbSize.y>>mip);
                            context.cmd.DispatchCompute(input.Shader,input.DownsampleKernel,(mipWidth+7)/8,(mipHeight+7)/8,1);
                        }
                    });
                }
                return hzb;
            }

            private sealed class ShadowCascadeRange{
                public Matrix4x4 View,Projection;public Rect Viewport;public Vector4 Bias;public int SelectStart,SelectEnd,DrawStart,DrawEnd;
            }
            private sealed class ShadowDrawData{
                public Material Material;public int Pass;public BufferHandle Vertices,Indices,Arguments;public Matrix4x4 ObjectToWorld;public bool InvertCulling;public int ArgumentsOffset;
                public object Owner;public VirtualGeometrySelectionState Selection;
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
                    properties.SetBuffer(VerticesId,(GraphicsBuffer)item.Vertices);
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
            // camera の LOD(画面誤差)は主画面と同じ基準(camera の位置と投影)で決める。選択の状態は camera ごとに 1 つで、cascade は順にその状態を使い回す。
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
                this.shadowRenderers.Clear();
                IReadOnlyList<VirtualGeometryRenderer> renderers=VirtualGeometryRenderRegistry.Renderers;
                for(int i=0;i<renderers.Count;i++){
                    VirtualGeometryRenderer instance=renderers[i];
                    if(instance==null||!instance.isActiveAndEnabled||!instance.UseVirtualShadows||!instance.VirtualShadowActive||instance.Placement!=null||!instance.CanDrawVirtual(this.camera)){continue;}
                    if(!instance.TryGetGpuPage(out VirtualGeometryGpuPage page)||!page.HasHierarchy){continue;}
                    this.shadowRenderers.Add(instance);
                }
                if(this.shadowRenderers.Count==0){VirtualGeometryDiagnostics.LastShadowSkipReason="no eligible renderer";return;}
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
                TextureHandle hzb=graph.defaultResources.whiteTexture;
                this.selectCount=0;this.shadowDrawCount=0;this.shadowCascades.Clear();
                for(int cascade=0;cascade<cascadeCount;cascade++){
                    if(!ShadowUtils.ExtractDirectionalLightMatrix(ref cullResults,shadowData,lightIndex,cascade,atlasWidth,atlasHeight,resolution,shadowLight.light.shadowNearPlane,out Vector4 _,out ShadowSliceData slice)){continue;}
                    Plane[] planes=GeometryUtility.CalculateFrustumPlanes(slice.projectionMatrix*slice.viewMatrix);
                    Matrix4x4 lightViewProjection=GL.GetGPUProjectionMatrix(slice.projectionMatrix,true)*slice.viewMatrix;
                    var range=new ShadowCascadeRange{
                        View=slice.viewMatrix,Projection=slice.projectionMatrix,Viewport=new Rect(slice.offsetX,slice.offsetY,slice.resolution,slice.resolution),
                        Bias=ShadowUtils.GetShadowBias(ref shadowLight,lightIndex,shadowData,slice.projectionMatrix,slice.resolution),
                        SelectStart=this.selectCount,DrawStart=this.shadowDrawCount
                    };
                    foreach(VirtualGeometryRenderer instance in this.shadowRenderers){
                        if(instance.EnableFrustumCulling&&!GeometryUtility.TestPlanesAABB(planes,instance.WorldBounds)){continue;}
                        instance.TryGetGpuPage(out VirtualGeometryGpuPage page);
                        VirtualGeometrySelectionState selection=instance.GetShadowSelection(this.camera);
                        BufferHandle arguments=graph.ImportBuffer(selection.ArgumentsBuffer);
                        Matrix4x4 objectToWorld=instance.transform.localToWorldMatrix;
                        SelectionPassData data=this.AcquireSelect();
                        data.Page=page;
                        data.PageTable=graph.ImportBuffer(page.PageTableBuffer);data.Requests=graph.ImportBuffer(selection.FeedbackBuffer);
                        // 影の選択は page を要求せず、常駐している page だけで cut を決める(要求は主画面の選択が出す)。
                        // Streaming は page table の offset を index へ足すために必要で(0 だと page 内の相対 index のまま)、要求の枠は 0 にして書かせない。
                        data.Streaming=page.IsStreaming?1:0;data.RequestCapacity=0;
                        data.Shader=this.selectionShader;data.ResetKernel=this.resetKernel;data.RefineKernel=this.refineKernel;data.SelectKernel=this.selectKernel;data.CopyKernel=this.copyKernel;
                        data.ClusterOutput=graph.ImportBuffer(selection.ClusterOutputBuffer);data.ClusterCount=selection.ClusterCount;data.ClusterOutputB=graph.ImportBuffer(selection.ClusterOutputBBuffer);data.ClusterVisible=graph.ImportBuffer(selection.ClusterVisibleBuffer);data.BeginDeferredKernel=this.beginDeferredKernel;data.DeferredKernel=this.deferredKernel;
                        data.GroupLinks=graph.ImportBuffer(page.GroupLinkBuffer);data.LevelNodes=graph.ImportBuffer(page.LevelNodeBuffer);data.LevelStarts=page.LevelStarts;data.MaximumLevel=page.MaximumLevel;
                        data.Debug=graph.ImportBuffer(selection.DebugBuffer);data.DebugMode=0;
                        data.CullingStatistics=graph.ImportBuffer(selection.CullingStatisticsBuffer);data.Hzb=hzb;data.ScreenSize=new Vector4(1,1,0,0);data.HzbSize=new Vector4(1,1,1,0);
                        data.ViewProjection=lightViewProjection;
                        for(int p=0;p<6;p++){data.PlacementPlanes[p]=new Vector4(planes[p].normal.x,planes[p].normal.y,planes[p].normal.z,planes[p].distance);}
                        data.FrustumPlanes=data.PlacementPlanes;
                        data.FrustumEnabled=1;data.OcclusionEnabled=0;data.ReversedZ=reversedZ;data.TextureYSign=textureYSign;
                        data.SourceIndices=graph.ImportBuffer(page.IndexBuffer);data.Clusters=graph.ImportBuffer(page.ClusterBuffer);data.Nodes=graph.ImportBuffer(page.NodeBuffer);
                        data.MaterialRanges=graph.ImportBuffer(page.MaterialRangeBuffer);data.PageResidency=graph.ImportBuffer(page.PageResidencyBuffer);
                        data.VisibleIndices=graph.ImportBuffer(selection.VisibleIndexBuffer);data.RefinementState=graph.ImportBuffer(selection.RefinementStateBuffer);
                        data.SelectionFlags=graph.ImportBuffer(selection.SelectionFlagsBuffer);data.Arguments=arguments;
                        data.ObjectToWorld=objectToWorld;data.CameraPosition=cameraPosition;data.MaximumScale=instance.MaximumWorldScale;
                        data.ProjectionScale=projectionScale;data.NearPlane=nearPlane;
                        data.TargetErrorPixels=instance.LodErrorThresholdPixels;data.Hysteresis=0;
                        data.Orthographic=orthographic;data.MaterialCount=page.MaterialCount;data.NodeCount=page.NodeCount;data.PageCount=page.PageCount;
                        BufferHandle vertices=graph.ImportBuffer(page.VertexBuffer);
                        for(int materialSlot=0;materialSlot<page.MaterialCount;materialSlot++){
                            Material material;int pass;
                            if(!instance.TryResolveShadowPass(materialSlot,out material,out pass)){continue;}
                            ShadowDrawData draw=this.AcquireShadowDraw();
                            draw.Material=material;draw.Pass=pass;draw.Owner=page;draw.Selection=selection;
                            draw.Vertices=vertices;draw.Indices=data.VisibleIndices;draw.Arguments=arguments;
                            draw.ObjectToWorld=objectToWorld;draw.InvertCulling=objectToWorld.determinant<0;draw.ArgumentsOffset=materialSlot*4*sizeof(uint);
                        }
                    }
                    range.SelectEnd=this.selectCount;range.DrawEnd=this.shadowDrawCount;
                    if(range.DrawEnd>range.DrawStart){this.shadowCascades.Add(range);}
                }
                VirtualGeometryDiagnostics.LastShadowCascades=this.shadowCascades.Count;VirtualGeometryDiagnostics.LastShadowSelectItems=this.selectCount;VirtualGeometryDiagnostics.LastShadowDrawItems=this.shadowDrawCount;
                VirtualGeometryDiagnostics.LastShadowSkipReason=this.shadowDrawCount==0?"no draw item (no shadow pass in the material?)":"";
                foreach(ShadowCascadeRange range in this.shadowCascades){
                    this.EmitSelectionPasses(graph,range.SelectStart,range.SelectEnd);
                    for(int start=range.DrawStart;start<range.DrawEnd;start+=PassBatchSize){
                        int end=Mathf.Min(range.DrawEnd,start+PassBatchSize);
                        this.declaredOwners.Clear();this.declaredSelections.Clear();
                        using(IRasterRenderGraphBuilder builder=graph.AddRasterRenderPass<ShadowBatch>("Virtual Geometry Shadow Draw",out ShadowBatch batch)){
                            batch.Items=this.shadowDrawItems;batch.Start=start;batch.End=end;
                            batch.View=range.View;batch.Projection=range.Projection;batch.CameraView=cameraData.GetViewMatrix();batch.CameraProjection=cameraData.GetProjectionMatrix();batch.Viewport=range.Viewport;batch.Bias=range.Bias;batch.Light=shadowLight;
                            for(int i=start;i<end;i++){
                                ShadowDrawData item=this.shadowDrawItems[i];
                                if(this.declaredOwners.Add(item.Owner)){builder.UseBuffer(item.Vertices,AccessFlags.Read);}
                                if(this.declaredSelections.Add(item.Selection)){builder.UseBuffer(item.Indices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);}
                            }
                            builder.SetRenderAttachmentDepth(resources.mainShadowsTexture,AccessFlags.ReadWrite);
                            builder.AllowGlobalStateModification(true);
                            builder.SetRenderFunc(static(ShadowBatch input,RasterGraphContext context)=>ExecuteShadowBatch(input,context));
                        }
                    }
                }
            }

            // 項目 [first,last) の階層選択(状態の初期化 → 細分化と cull と出力位置)を、一定数ずつ1 passにまとめて出す。
            private void EmitSelectionPasses(RenderGraph graph,int first,int last){
                for(int start=first;start<last;start+=PassBatchSize){
                    int end=Mathf.Min(last,start+PassBatchSize);
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<SelectionBatch>("Virtual Geometry Select Reset",out SelectionBatch batch,VirtualGeometryDiagnostics.SelectReset)){
                        batch.Items=this.selectItems;batch.Start=start;batch.End=end;
                        for(int i=start;i<end;i++){
                            SelectionPassData item=this.selectItems[i];
                            builder.UseBuffer(item.Requests,AccessFlags.ReadWrite);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.MaterialRanges,AccessFlags.ReadWrite);builder.UseBuffer(item.SelectionFlags,AccessFlags.Write);builder.UseBuffer(item.Arguments,AccessFlags.Write);
                            builder.UseBuffer(item.RefinementState,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterOutput,AccessFlags.Write);builder.UseBuffer(item.ClusterOutputB,AccessFlags.Write);
                        }
                        builder.SetRenderFunc(static(SelectionBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){ExecuteSelectReset(input.Items[i],context);}
                        });
                    }
                }
                for(int start=first;start<last;start+=PassBatchSize){
                    int end=Mathf.Min(last,start+PassBatchSize);
                    this.declaredPages.Clear();
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<SelectionBatch>("Virtual Geometry Select and Cull",out SelectionBatch batch,VirtualGeometryDiagnostics.Select)){
                        batch.Items=this.selectItems;batch.Start=start;batch.End=end;
                        for(int i=start;i<end;i++){
                            SelectionPassData item=this.selectItems[i];
                            if(this.declaredPages.Add(item.Page)){
                                builder.UseBuffer(item.PageTable,AccessFlags.Read);builder.UseBuffer(item.SourceIndices,AccessFlags.Read);builder.UseBuffer(item.Clusters,AccessFlags.Read);
                                builder.UseBuffer(item.Nodes,AccessFlags.Read);builder.UseBuffer(item.GroupLinks,AccessFlags.Read);builder.UseBuffer(item.LevelNodes,AccessFlags.Read);builder.UseBuffer(item.MaterialRanges,AccessFlags.Read);builder.UseBuffer(item.PageResidency,AccessFlags.Read);
                            }
                            // 以下はinstance×cameraごとの選択状態で、項目ごとに別のbuffer。
                            builder.UseBuffer(item.Requests,AccessFlags.ReadWrite);builder.UseBuffer(item.Debug,AccessFlags.Write);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.VisibleIndices,AccessFlags.Write);builder.UseBuffer(item.RefinementState,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.SelectionFlags,AccessFlags.Write);builder.UseBuffer(item.Arguments,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterOutput,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterVisible,AccessFlags.Read);
                        }
                        builder.SetRenderFunc(static(SelectionBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){ExecuteSelect(input.Items[i],context);}
                        });
                    }
                }
            }

            // 2 パス目の判定。1 パス目の描画を含む深度から作った HZB で、1 パス目に回した cluster が見えるかを調べ、見えるものだけ出力位置を確保して index をコピーする。
            // 1 パス目で描いた cluster の「見えているか」も更新する(次のフレームの 1 パス目の入力)。
            private static void ExecuteSelectDeferred(SelectionPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;
                ComputeCommandBuffer cmd=context.cmd;
                cmd.SetComputeIntParam(shader,MaterialCountId,input.MaterialCount);
                cmd.SetComputeIntParam(shader,ClusterCountId,input.ClusterCount);
                cmd.SetComputeIntParam(shader,StreamingId,input.Streaming);
                cmd.SetComputeIntParam(shader,"_VGDebugMode",input.DebugMode);
                cmd.SetComputeBufferParam(shader,input.BeginDeferredKernel,ArgumentsId,input.Arguments);
                cmd.DispatchCompute(shader,input.BeginDeferredKernel,Mathf.Max(1,(input.MaterialCount+63)/64),1,1);
                int kernel=input.DeferredKernel;
                cmd.SetComputeBufferParam(shader,kernel,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputId,input.ClusterOutput);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputBId,input.ClusterOutputB);
                cmd.SetComputeBufferParam(shader,kernel,ClusterVisibleId,input.ClusterVisible);
                cmd.SetComputeBufferParam(shader,kernel,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,kernel,CullingStatisticsId,input.CullingStatistics);
                cmd.SetComputeTextureParam(shader,kernel,HzbId,input.Hzb);
                cmd.SetComputeVectorParam(shader,ScreenSizeId,input.ScreenSize);
                cmd.SetComputeVectorParam(shader,HzbSizeId,input.HzbSize);
                cmd.SetComputeMatrixParam(shader,ViewProjectionId,input.ViewProjection);
                cmd.SetComputeVectorArrayParam(shader,FrustumPlanesId,input.FrustumPlanes);
                cmd.SetComputeIntParam(shader,ReversedZId,input.ReversedZ);
                cmd.SetComputeFloatParam(shader,DepthBiasId,0.00001f);
                cmd.SetComputeFloatParam(shader,TextureYSignId,input.TextureYSign);
                cmd.SetComputeMatrixParam(shader,ObjectToWorldId,input.ObjectToWorld);
                cmd.SetComputeVectorParam(shader,CameraPositionId,input.CameraPosition);
                cmd.SetComputeFloatParam(shader,MaximumScaleId,input.MaximumScale);
                cmd.SetComputeFloatParam(shader,NearPlaneId,input.NearPlane);
                int clusterGroups=Mathf.Max(1,(input.ClusterCount+63)/64);
                cmd.DispatchCompute(shader,kernel,Mathf.Min(clusterGroups,65535),(clusterGroups+65534)/65535,1);
                // 2 パス目に確保した cluster の可視 index をコピーする(1 パス目と同じ kernel で、出力位置の buffer だけ差し替える)。
                cmd.SetComputeBufferParam(shader,input.CopyKernel,ClusterOutputId,input.ClusterOutputB);
                cmd.SetComputeBufferParam(shader,input.CopyKernel,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,input.CopyKernel,SourceIndicesId,input.SourceIndices);
                cmd.SetComputeBufferParam(shader,input.CopyKernel,VisibleIndicesId,input.VisibleIndices);
                cmd.SetComputeBufferParam(shader,input.CopyKernel,PageTableId,input.PageTable);
                cmd.SetComputeBufferParam(shader,input.CopyKernel,"_VGVisibleDebug",input.Debug);
                int copyGroupsX=Mathf.Min(Mathf.Max(1,input.ClusterCount),65535);
                int copyGroupsY=(Mathf.Max(1,input.ClusterCount)+65534)/65535;
                cmd.DispatchCompute(shader,input.CopyKernel,copyGroupsX,copyGroupsY,1);
            }

            private void EmitDeferredPasses(RenderGraph graph,TextureHandle hzb){
                for(int start=0;start<this.selectCount;start+=PassBatchSize){
                    int end=Mathf.Min(this.selectCount,start+PassBatchSize);
                    this.declaredPages.Clear();
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<SelectionBatch>("Virtual Geometry Select (visible after HZB)",out SelectionBatch batch,VirtualGeometryDiagnostics.SelectDeferred)){
                        batch.Items=this.selectItems;batch.Start=start;batch.End=end;
                        builder.UseTexture(hzb,AccessFlags.Read);
                        for(int i=start;i<end;i++){
                            SelectionPassData item=this.selectItems[i];
                            if(item.OcclusionEnabled==0){continue;}
                            item.Hzb=hzb;
                            if(this.declaredPages.Add(item.Page)){
                                builder.UseBuffer(item.Clusters,AccessFlags.Read);builder.UseBuffer(item.SourceIndices,AccessFlags.Read);builder.UseBuffer(item.PageTable,AccessFlags.Read);
                            }
                            builder.UseBuffer(item.ClusterOutput,AccessFlags.Read);builder.UseBuffer(item.ClusterOutputB,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterVisible,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.Arguments,AccessFlags.ReadWrite);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.VisibleIndices,AccessFlags.ReadWrite);builder.UseBuffer(item.Debug,AccessFlags.Write);
                        }
                        builder.SetRenderFunc(static(SelectionBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){
                                if(input.Items[i].OcclusionEnabled!=0){ExecuteSelectDeferred(input.Items[i],context);}
                            }
                        });
                    }
                }
            }

            // items の先頭 count 個を、一定数ずつ 1 passにまとめて描く。
            private void EmitDrawPasses(RenderGraph graph,UniversalResourceData resources,List<DrawData> items,int count,TextureHandle depthTarget,TextureHandle normalsTarget,bool normals,string passName,ProfilingSampler sampler){
                for(int start=0;start<count;start+=PassBatchSize){
                    int end=Mathf.Min(count,start+PassBatchSize);
                    this.declaredOwners.Clear();this.declaredSelections.Clear();
                    using(IRasterRenderGraphBuilder builder=graph.AddRasterRenderPass<DrawBatch>(passName,out DrawBatch batch,sampler)){
                        batch.Items=items;batch.Start=start;batch.End=end;
                        // 利用者shaderは影map・SSAO・light cookie等のglobal textureを読むため、すべてのglobal textureの利用を宣言する。
                        // prepass の段は影・SSAO などの global texture を読まない（深度と法線を書く側。法線 texture を attachment と global の両方で使うと RenderGraph が止まる）。
                        if(!this.prepassStage){builder.UseAllGlobalTextures(true);}
                        for(int i=start;i<end;i++){
                            DrawData item=items[i];
                            if(this.declaredOwners.Add(item.Owner)){
                                builder.UseBuffer(item.Vertices,AccessFlags.Read);
                                // 階層選択を使うmeshのindex・argumentsは項目(instance×camera)ごとに別のbufferなので、下で個別に宣言する。
                                if(item.Selection==null){builder.UseBuffer(item.Indices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);}
                            }
                            if(item.Selection!=null&&this.declaredSelections.Add(item.Selection)){
                                builder.UseBuffer(item.Indices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);builder.UseBuffer(item.Debug,AccessFlags.Read);
                            }
                        }
                        if(this.prepassStage){
                            if(normals){builder.SetRenderAttachment(normalsTarget,0,AccessFlags.ReadWrite);}
                            builder.SetRenderAttachmentDepth(depthTarget,AccessFlags.ReadWrite);
                        }else{
                            builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.ReadWrite);
                            builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.ReadWrite);
                        }
                        builder.SetRenderFunc(static(DrawBatch input,RasterGraphContext context)=>{
                            // 描画命令はMaterialPropertyBlockの値を記録時にコピーするため、1つを使い回し、光源などが変わったときだけ設定し直す。
                            MaterialPropertyBlock shared=context.renderGraphPool.GetTempMaterialPropertyBlock();
                            PerObjectLighting lighting=null;bool inverted=false;
                            for(int i=input.Start;i<input.End;i++){
                                DrawData item=input.Items[i];
                                if(item.Properties!=null){ExecuteDraw(item,context,item.Properties,true);continue;}
                                bool applyShared=lighting==null||!ReferenceEquals(lighting,item.Lighting)||inverted!=item.InvertCulling;
                                ExecuteDraw(item,context,shared,applyShared);
                                if(applyShared){lighting=item.Lighting;inverted=item.InvertCulling;}
                            }
                        });
                    }
                }
            }

            private void Record(RenderGraph graph,ContextContainer frameData){
                if(this.shadowStage){this.RecordShadows(graph,frameData);return;}
                if(this.camera==null){return;}
                UniversalResourceData resources=frameData.Get<UniversalResourceData>();
                RenderTextureDescriptor cameraDescriptor=frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
                int width=cameraDescriptor.width;int height=cameraDescriptor.height;
                int hzbWidth=Mathf.NextPowerOfTwo(width);int hzbHeight=Mathf.NextPowerOfTwo(height);
                int mipCount=1+(int)Mathf.Log(Mathf.Max(hzbWidth,hzbHeight),2);
                Vector4 screenSize=new Vector4(width,height,0,0);
                Vector4 hzbSize=new Vector4(hzbWidth,hzbHeight,mipCount,0);
                // prepass の段の出力先: Depth Priming なら描画の深度、そうでなければ prepass が書いたカメラの深度 texture(無ければ prepass が無いので、forward の段で cull する)。
                TextureHandle depthTarget=resources.activeDepthTexture;TextureHandle normalsTarget=default;bool normals=false;
                if(this.prepassStage){
                    depthTarget=this.UsesDepthPriming()?resources.activeDepthTexture:resources.cameraDepthTexture;
                    if(!depthTarget.IsValid()){return;}
                    normalsTarget=resources.cameraNormalsTexture;normals=normalsTarget.IsValid();
                }
                // 実行時生成clusterの cull は、描く前の深度から作る HZB で行う(ビルド済みmeshは 1 パス目の後に作る HZB を使う)。
                TextureHandle hzb=default;
                if(!this.prepassStage&&this.AnySourceNeedsCull()){hzb=this.RecordHzb(graph,resources,screenSize,hzbSize,hzbWidth,hzbHeight,VirtualGeometryDiagnostics.Hzb);}
                UniversalLightData lightData=frameData.Get<UniversalLightData>();
                Plane[] planes=GeometryUtility.CalculateFrustumPlanes(this.camera);
                this.selectCount=0;this.drawCount=0;this.deferredDrawCount=0;this.feedbackCount=0;this.lightingByLayer.Clear();
                for(int i=0;i<planes.Length;i++){this.planeVectors[i]=new Vector4(planes[i].normal.x,planes[i].normal.y,planes[i].normal.z,planes[i].distance);}
                Matrix4x4 viewProjection=GL.GetGPUProjectionMatrix(this.camera.projectionMatrix,true)*this.camera.worldToCameraMatrix;
                int pixelHeight=Mathf.Max(1,this.camera.pixelHeight);
                float projectionScale=0.5f*pixelHeight/Mathf.Tan(this.camera.fieldOfView*Mathf.Deg2Rad*0.5f);
                if(this.camera.orthographic){projectionScale=pixelHeight/(2f*this.camera.orthographicSize);}
                int reversedZ=0;if(SystemInfo.usesReversedZBuffer){reversedZ=1;}
                float textureYSign=1;if(SystemInfo.graphicsUVStartsAtTop){textureYSign=-1;}
                Vector3 cameraPosition=this.camera.transform.position;
                float nearPlane=Mathf.Max(1e-5f,this.camera.nearClipPlane);
                // 手順1: ビルド済みmesh(VirtualGeometryRenderer)ごとに、選択・描画・feedbackの項目を集める(forwardの段だけ。passはまだ作らない)。
                if(!this.prepassStage){this.CollectRenderers(graph,screenSize,hzbSize,viewProjection,planes,projectionScale,nearPlane,reversedZ,textureYSign,cameraPosition,lightData);}
                // 手順1b: 供給元ごとに、cull passを出し、描画の項目を集める(描画のpassはまだ作らない)。
                this.RecordClusterSources(graph,hzb,screenSize,hzbSize,viewProjection,planes,projectionScale,nearPlane,reversedZ,textureYSign,cameraPosition,lightData,normals);
                VirtualGeometryDiagnostics.LastDrawItems=this.drawCount;
                // 手順2: 集めた項目を、一定数ずつ1 passにまとめて出す。順序は 選択 → 描画 → feedback(描画は選択の結果を、feedbackは選択のrequest bufferを読む)。
                this.EmitSelectionPasses(graph,0,this.selectCount);
                bool drewVirtual=this.drawCount>0;
                this.EmitDrawPasses(graph,resources,this.drawItems,this.drawCount,depthTarget,normalsTarget,normals,this.prepassStage?"Virtual Geometry Prepass":"Virtual Geometry Draw",VirtualGeometryDiagnostics.Draw);
                // 2 パス目: 1 パス目の描画を含む深度から HZB を作り、1 パス目で描かなかった cluster のうち見えるものを描く(VG 同士・自己遮蔽も効く)。
                if(!this.prepassStage&&this.deferredDrawCount>0){
                    TextureHandle laterHzb=this.RecordHzb(graph,resources,screenSize,hzbSize,hzbWidth,hzbHeight,VirtualGeometryDiagnostics.HzbDeferred);
                    this.EmitDeferredPasses(graph,laterHzb);
                    this.EmitDrawPasses(graph,resources,this.deferredDrawItems,this.deferredDrawCount,depthTarget,normalsTarget,normals,"Virtual Geometry Draw (visible after HZB)",VirtualGeometryDiagnostics.DrawDeferred);
                    drewVirtual=true;
                }
                for(int start=0;start<this.feedbackCount;start+=PassBatchSize){
                    int end=Mathf.Min(this.feedbackCount,start+PassBatchSize);
                    using(IUnsafeRenderGraphBuilder builder=graph.AddUnsafePass<FeedbackBatch>("Virtual Geometry Async Page Requests",out FeedbackBatch batch)){
                        batch.Items=this.feedbackItems;batch.Start=start;batch.End=end;
                        for(int i=start;i<end;i++){
                            builder.UseBuffer(graph.ImportBuffer(this.feedbackItems[i].Selection.FeedbackBuffer),AccessFlags.Read);
                        }
                        builder.UseTexture(resources.activeColorTexture,AccessFlags.Read);
                        builder.AllowPassCulling(false);
                        builder.SetRenderFunc(static(FeedbackBatch input,UnsafeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){input.Items[i].Page.RecordFeedback(context.cmd,input.Items[i].Selection);}
                        });
                    }
                }
                // URP may have copied depth before this injection point. Refresh the public texture after VG writes.
                if(!this.prepassStage&&drewVirtual&&this.depthCopy!=null&&resources.cameraDepthTexture.IsValid()&&resources.cameraDepthTexture!=resources.activeDepthTexture){
                    this.depthCopy.Render(graph,frameData,resources.cameraDepthTexture,resources.activeDepthTexture,true,"Virtual Geometry Camera Depth Sync");
                }
            }
        }
    }
}
