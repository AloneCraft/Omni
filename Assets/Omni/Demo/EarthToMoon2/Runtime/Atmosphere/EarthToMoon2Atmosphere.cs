using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのMain Cameraに付く大気合成。不透明描画の後にAtmosphereComposite.shaderを全画面で描き、
    /// 空の色、地表の空気遠近、高度で暗くなる空、地球の縁の光を作ります。
    /// 共有のURP Renderer資産を変更しないよう、カメラ描画の開始時にこのカメラのRendererへだけパスを追加します。
    /// Unityのフォグは使いません(写像後のclip zで計算されるため)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2Atmosphere:MonoBehaviour{
        private static readonly int CameraPositionKm=Shader.PropertyToID("_AtmCameraPositionKm");
        private static readonly int Sun=Shader.PropertyToID("_AtmSun");
        private static readonly int Planet=Shader.PropertyToID("_AtmPlanet");
        [SerializeField]private Shader m_Shader;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Light m_Sun;
        /// <summary>太陽の放射照度倍率。空と地表の明るさの釣り合いを決めます。</summary>
        [SerializeField]private float m_SunIntensity=DefaultSunIntensity;
        /// <summary>大気上端の地表からの高さ(km)。</summary>
        [SerializeField]private float m_AtmosphereHeightKm=100;
        /// <summary>多重散乱の近似係数。0で単一散乱だけになります。</summary>
        [SerializeField]private float m_MultipleScattering=DefaultMultipleScattering;
        /// <summary>この距離(km)を超えて地球へ当たる画素は、球との解析交点距離を使います。</summary>
        [SerializeField]private float m_AnalyticGroundDistanceKm=20;
        private Material m_Material;
        private AtmospherePass m_Pass;
        /// <summary>診断用: パスを追加した回数、最後に渡したカメラ位置(km)と太陽方向、パスが描いた回数です。</summary>
        public static int EnqueuedCount{get;private set;}
        public static Vector4 LastCameraKm{get;private set;}
        public static Vector3 LastToSun{get;private set;}
        public static int RecordedCount{get;private set;}

        /// <summary>既定の調整値です。Builderが再生成のたびに設定し、Sceneに保存された古い値を残しません。</summary>
        public const float DefaultSunIntensity=24,DefaultMultipleScattering=0.3f;
        /// <summary>Builderから参照と既定の調整値を設定します。</summary>
        public void Configure(Shader shader,Camera camera,L.Transform cameraPose,Light sun){
            this.m_Shader=shader;this.m_Camera=camera;this.m_CameraPose=cameraPose;this.m_Sun=sun;
            this.m_SunIntensity=DefaultSunIntensity;this.m_MultipleScattering=DefaultMultipleScattering;
        }

        private void OnEnable(){
            if(this.m_Shader==null){return;}
            this.m_Material=CoreUtils.CreateEngineMaterial(this.m_Shader);
            this.m_Pass=new AtmospherePass(this.m_Material);
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }
        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            CoreUtils.Destroy(this.m_Material);this.m_Material=null;this.m_Pass=null;
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(camera!=this.m_Camera||this.m_Material==null||this.m_CameraPose==null){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
            L.Vector3 p=this.m_CameraPose.LocalPosition;
            var km=new Vector4((float)(EarthToMoon2Math.Read(p.X)*0.001),(float)(EarthToMoon2Math.Read(p.Y)*0.001),(float)(EarthToMoon2Math.Read(p.Z)*0.001),0);
            Vector3 toSun=Vector3.up;if(this.m_Sun!=null){toSun=-this.m_Sun.transform.forward;}
            this.m_Material.SetVector(CameraPositionKm,km);
            this.m_Material.SetVector(Sun,new Vector4(toSun.x,toSun.y,toSun.z,this.m_SunIntensity));
            this.m_Material.SetVector(Planet,new Vector4((float)(radius*0.001),(float)(radius*0.001)+this.m_AtmosphereHeightKm,this.m_MultipleScattering,this.m_AnalyticGroundDistanceKm));
            data.scriptableRenderer.EnqueuePass(this.m_Pass);
            EnqueuedCount++;LastCameraKm=km;LastToSun=toSun;
        }

        /// <summary>カメラ色をコピーし、深度を読みながら大気を合成して書き戻すRender Graphパスです。</summary>
        private sealed class AtmospherePass:ScriptableRenderPass{
            private readonly Material m_Material;
            private static readonly int DepthTexture=Shader.PropertyToID("_AtmDepth");
            private sealed class PassData{public TextureHandle Source;public TextureHandle Depth;public Material Material;}
            public AtmospherePass(Material material){
                this.m_Material=material;
                this.renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            }
            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){return;}
                RecordedCount++;
                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                desc.name="EarthToMoon2AtmosphereSource";desc.clearBuffer=false;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("EarthToMoon2 Atmosphere Copy",out var data)){
                    data.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("EarthToMoon2 Atmosphere",out var data)){
                    // _CameraDepthTextureの複製はこの時点で束縛されない場合があるため(観測: 全画素が最近接)、カメラの深度アタッチメントを直接読みます。
                    data.Source=copy;data.Depth=resources.activeDepthTexture;data.Material=this.m_Material;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthTexture,d.Depth);
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,0);
                    });
                }
            }
        }
    }
}
