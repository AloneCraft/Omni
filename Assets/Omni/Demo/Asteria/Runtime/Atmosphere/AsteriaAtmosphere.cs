using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// アステリアの大気の値（寸法表 planet.atmosphere と planet.clouds から）。単位は km。
    /// 散乱係数は地球の海面の値に、地表の密度の地球比（気圧の比、同じ温度）を掛けます。Mie のスケールハイトは Rayleigh と同じ比で伸ばします。
    /// </summary>
    public readonly struct AsteriaAtmosphereParameters{
        /// <summary>地球の Rayleigh と Mie のスケールハイト（km、EarthToMoon の大気と同じ値）と海面の気圧（bar）。</summary>
        public const double EarthRayleighScaleHeightKm=8.0,EarthMieScaleHeightKm=1.2,EarthSurfacePressureBar=1.01325;

        public readonly double GroundRadiusKm,TopRadiusKm,RayleighScaleHeightKm,MieScaleHeightKm,DensityScale;
        public readonly double CumulusBaseKm,CirrusKm,CloudCoverage;

        public AsteriaAtmosphereParameters(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            AsteriaNode planet=world.Node("planet");
            AsteriaNode atmosphere=planet.Child("atmosphere");
            this.GroundRadiusKm=world.PlanetRadius*0.001;
            this.TopRadiusKm=this.GroundRadiusKm+atmosphere.Number("topAltitude")*0.001;
            this.RayleighScaleHeightKm=atmosphere.Number("rayleighScaleHeight")*0.001;
            this.MieScaleHeightKm=EarthMieScaleHeightKm*this.RayleighScaleHeightKm/EarthRayleighScaleHeightKm;
            this.DensityScale=planet.Number("surfacePressureBar")/EarthSurfacePressureBar;
            AsteriaNode clouds=planet.Child("clouds");
            this.CumulusBaseKm=clouds.Number("cumulusAltitude")*0.001;
            this.CirrusKm=clouds.Number("cirrusAltitude")*0.001;
            this.CloudCoverage=clouds.Number("coverage");
        }
    }

    /// <summary>
    /// Asteria.unity の Main Camera に付く大気合成。不透明描画の後に AsteriaAtmosphereComposite.shader を全画面で描き、
    /// 空の色、地表の空気遠近、惑星の縁の光、雲の殻を作ります。EarthToMoon の EarthToMoonAtmosphere の複製で（デモどうしはコードを共有しない）、
    /// 体積雲と空の環境光の読み戻しを除き、大気の濃さと雲を寸法表から設定します。
    /// 共有の URP Renderer 資産を変更しないよう、カメラ描画の開始時にこのカメラの Renderer へだけパスを追加します。
    /// カメラ描画の前に、透過率 LUT・多重散乱 LUT・天空照度 LUT（起動時 1 回）、SkyView LUT（毎フレーム）を AsteriaAtmosphereLut.shader で生成します。
    /// 透過率と天空照度の LUT は地表と構造物の照明（AsteriaLighting.hlsl）も使います（作り終えたら _AsteriaAtmLighting.x = 1）。
    /// 主星の放射照度倍率は π（地表のシェーダーは反射率 × 照度 × cosθ を放射輝度として使うので、物理の照度では π 倍に当たる）。
    /// ブラックホールの光（AsteriaShading が書く _AsteriaBlackHoleLight / _AsteriaBlackHoleLightColor）が点いていれば、その向きの SkyView LUT（96x54）も毎フレーム作ります
    /// （夜の赤い薄明の空。透過率・多重散乱・天空照度の LUT は光源の天頂角だけが軸なので共用）。消えていれば作らず、_AsteriaAtmBlackHoleSky.x = 0。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class AsteriaAtmosphere:MonoBehaviour{
        private static readonly int SunId=Shader.PropertyToID("_AsteriaAtmSun");
        private static readonly int PlanetId=Shader.PropertyToID("_AsteriaAtmPlanet");
        private static readonly int DensityId=Shader.PropertyToID("_AsteriaAtmDensity");
        private static readonly int CameraId=Shader.PropertyToID("_AsteriaAtmCamera");
        private static readonly int CloudsId=Shader.PropertyToID("_AsteriaAtmClouds");
        private static readonly int TransmittanceId=Shader.PropertyToID("_AsteriaAtmTransmittanceLut");
        private static readonly int SkyViewId=Shader.PropertyToID("_AsteriaAtmSkyViewLut");
        private static readonly int MultiScatteringId=Shader.PropertyToID("_AsteriaAtmMultiScatteringLut");
        private static readonly int IrradianceId=Shader.PropertyToID("_AsteriaAtmIrradianceLut");
        private static readonly int LightingId=Shader.PropertyToID("_AsteriaAtmLighting");
        private static readonly int SkyViewBlackHoleId=Shader.PropertyToID("_AsteriaAtmSkyViewBlackHoleLut");
        private static readonly int BlackHoleSkyId=Shader.PropertyToID("_AsteriaAtmBlackHoleSky");
        private static readonly int BlackHoleLightColorId=Shader.PropertyToID("_AsteriaBlackHoleLightColor");
        /// <summary>LUT の大きさ（AsteriaAtmosphere.hlsl と同じ）。</summary>
        public const int TransmittanceWidth=256,TransmittanceHeight=64,SkyViewWidth=192,SkyViewHeight=108,MultiScatteringSize=32,IrradianceWidth=64,IrradianceHeight=16;
        /// <summary>ブラックホールの向きの SkyView LUT の大きさ（AsteriaAtmosphere.hlsl の ASTERIA_ATM_SKYVIEW_BH_* と同じ）。</summary>
        public const int SkyViewBlackHoleWidth=96,SkyViewBlackHoleHeight=54;

        [SerializeField]private Shader m_Shader;
        [SerializeField]private Shader m_LutShader;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Transform m_Planet;
        /// <summary>多重散乱 LUT で地面から空へ返る光の反射率（都市と海の平均）。</summary>
        [SerializeField]private float m_GroundAlbedo=0.2f;
        /// <summary>この距離（km）を超えて惑星へ当たる画素は、球との解析交点距離を使います。</summary>
        [SerializeField]private float m_AnalyticGroundDistanceKm=20;
        [SerializeField]private bool m_Clouds=true;

        [NonSerialized]private Material m_Material,m_LutMaterial;
        [NonSerialized]private AtmospherePass m_Pass;
        [NonSerialized]private RenderTexture m_Transmittance,m_SkyView,m_MultiScattering,m_Irradiance,m_SkyViewBlackHole;
        [NonSerialized]private bool m_TransmittanceReady;
        [NonSerialized]private CommandBuffer m_Commands;

        /// <summary>診断用: パスを追加した回数と、最後に渡したカメラの位置（km、惑星の中心から）。</summary>
        public static int EnqueuedCount{get;private set;}
        public static Vector4 LastCameraKm{get;private set;}
        /// <summary>雲の殻を描くか（評価用に実行中も切り替えられます）。</summary>
        public bool Clouds{get{return this.m_Clouds;}set{this.m_Clouds=value;}}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(Shader shader,Shader lutShader,Camera camera,AsteriaShading shading,Transform planet){
            this.m_Shader=shader;this.m_LutShader=lutShader;this.m_Camera=camera;this.m_Shading=shading;this.m_Planet=planet;
            this.m_GroundAlbedo=0.2f;this.m_AnalyticGroundDistanceKm=20;this.m_Clouds=true;
        }

        private void OnEnable(){
            if(this.m_Shader==null||this.m_LutShader==null){return;}
            this.m_Material=CoreUtils.CreateEngineMaterial(this.m_Shader);
            this.m_LutMaterial=CoreUtils.CreateEngineMaterial(this.m_LutShader);
            this.m_Pass=new AtmospherePass(this.m_Material);
            this.m_Transmittance=CreateLut("AsteriaTransmittance",TransmittanceWidth,TransmittanceHeight,GraphicsFormat.R32G32B32A32_SFloat);
            this.m_SkyView=CreateLut("AsteriaSkyView",SkyViewWidth,SkyViewHeight,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_MultiScattering=CreateLut("AsteriaMultiScattering",MultiScatteringSize,MultiScatteringSize,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_Irradiance=CreateLut("AsteriaSkyIrradiance",IrradianceWidth,IrradianceHeight,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_SkyViewBlackHole=CreateLut("AsteriaSkyViewBlackHole",SkyViewBlackHoleWidth,SkyViewBlackHoleHeight,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_TransmittanceReady=false;
            Shader.SetGlobalVector(LightingId,Vector4.zero);
            this.m_Commands=new CommandBuffer{name="Asteria Atmosphere LUT"};
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }

        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            CoreUtils.Destroy(this.m_Material);this.m_Material=null;this.m_Pass=null;
            CoreUtils.Destroy(this.m_LutMaterial);this.m_LutMaterial=null;
            ReleaseLut(ref this.m_Transmittance);ReleaseLut(ref this.m_SkyView);ReleaseLut(ref this.m_MultiScattering);ReleaseLut(ref this.m_Irradiance);ReleaseLut(ref this.m_SkyViewBlackHole);
            Shader.SetGlobalVector(BlackHoleSkyId,Vector4.zero);
            this.m_Commands?.Release();this.m_Commands=null;
            Shader.SetGlobalVector(CameraId,Vector4.zero);
            // LUT を放したので、地表と構造物の照明は LUT を使わない近似へ戻ります。
            Shader.SetGlobalVector(LightingId,Vector4.zero);
        }

        private static RenderTexture CreateLut(string name,int width,int height,GraphicsFormat format){
            var texture=new RenderTexture(width,height,0,format){name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
            texture.Create();
            return texture;
        }

        private static void ReleaseLut(ref RenderTexture texture){
            if(texture==null){return;}
            texture.Release();CoreUtils.Destroy(texture);texture=null;
        }

        /// <summary>大気の global 値（主星・惑星・濃さ・カメラ・雲）。LUT 生成と合成が同じ値を読みます。</summary>
        private void SetGlobals(AsteriaAtmosphereParameters p,Vector4 cameraKm,Vector3 toSun){
            Shader.SetGlobalVector(SunId,new Vector4(toSun.x,toSun.y,toSun.z,Mathf.PI));
            Shader.SetGlobalVector(PlanetId,new Vector4((float)p.GroundRadiusKm,(float)p.TopRadiusKm,this.m_GroundAlbedo,this.m_AnalyticGroundDistanceKm));
            Shader.SetGlobalVector(DensityId,new Vector4((float)p.RayleighScaleHeightKm,(float)p.MieScaleHeightKm,(float)p.DensityScale,0));
            Shader.SetGlobalVector(CameraId,cameraKm);
            Shader.SetGlobalVector(CloudsId,new Vector4(this.m_Clouds?1:0,(float)p.CloudCoverage,(float)p.CumulusBaseKm,(float)p.CirrusKm));
            Shader.SetGlobalTexture(TransmittanceId,this.m_Transmittance);
            Shader.SetGlobalTexture(SkyViewId,this.m_SkyView);
            Shader.SetGlobalTexture(MultiScatteringId,this.m_MultiScattering);
            Shader.SetGlobalTexture(IrradianceId,this.m_Irradiance);
            Shader.SetGlobalTexture(SkyViewBlackHoleId,this.m_SkyViewBlackHole);
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(this.m_Material==null||this.m_Shading==null||this.m_Planet==null){return;}
            if(camera!=this.m_Camera){
                // 他のカメラ（Scene View など）には Main Camera の位置を使わせません（合成もしない）。
                Shader.SetGlobalVector(CameraId,Vector4.zero);
                Shader.SetGlobalVector(BlackHoleSkyId,Vector4.zero);
                return;
            }
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            if(!AsteriaMath.TryGetEye(camera,out L.Position3 eye)||!AsteriaMath.TryGetWorldPosition(this.m_Planet,out L.Position3 planet)||
               !AsteriaMath.TryDifference(eye,planet,out double x,out double y,out double z)){return;}
            var km=new Vector4((float)(x*0.001),(float)(y*0.001),(float)(z*0.001),1);
            var parameters=new AsteriaAtmosphereParameters(this.m_Shading.World);
            this.SetGlobals(parameters,km,this.m_Shading.SunDirection);
            this.m_Commands.Clear();
            if(!this.m_TransmittanceReady){
                this.m_Commands.SetRenderTarget(this.m_Transmittance);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,0,MeshTopology.Triangles,3);
                // 多重散乱 LUT は透過率 LUT だけに依存するので、同じく 1 回だけ作ります。
                this.m_Commands.SetRenderTarget(this.m_MultiScattering);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,2,MeshTopology.Triangles,3);
                // 天空照度 LUT は透過率と多重散乱の LUT に依存します（太陽の向きは LUT の軸なので 1 回だけ）。
                this.m_Commands.SetRenderTarget(this.m_Irradiance);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,3,MeshTopology.Triangles,3);
                this.m_TransmittanceReady=true;
            }
            Shader.SetGlobalVector(LightingId,new Vector4(1,0,0,0));
            this.m_Commands.SetRenderTarget(this.m_SkyView);
            this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,1,MeshTopology.Triangles,3);
            // ブラックホールの向きの SkyView（光は AsteriaShading が同じカメラの描画の前に書く。点いていなければ作らない）
            bool blackHoleOn=Shader.GetGlobalVector(BlackHoleLightColorId).w>0.5f;
            if(blackHoleOn){
                this.m_Commands.SetRenderTarget(this.m_SkyViewBlackHole);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,4,MeshTopology.Triangles,3);
            }
            Shader.SetGlobalVector(BlackHoleSkyId,new Vector4(blackHoleOn?1:0,0,0,0));
            context.ExecuteCommandBuffer(this.m_Commands);
            this.m_Commands.Clear();
            data.scriptableRenderer.EnqueuePass(this.m_Pass);
            EnqueuedCount++;LastCameraKm=km;
        }

        /// <summary>カメラ色をコピーし、深度を読みながら大気を合成して書き戻す Render Graph のパスです。</summary>
        private sealed class AtmospherePass:ScriptableRenderPass{
            private readonly Material m_Material;
            private static readonly int DepthTexture=Shader.PropertyToID("_AtmDepth");
            private static readonly int FroxelInscatter=Shader.PropertyToID("_AsteriaAtmFroxelInscatter");
            private static readonly int FroxelTransmittance=Shader.PropertyToID("_AsteriaAtmFroxelTransmittance");
            /// <summary>空気遠近の froxel（32^3 を 8x4 枚に並べたアトラス）の大きさです（合成シェーダーの ASTERIA_ATM_FROXEL_SIZE と同じ）。</summary>
            private const int FroxelSize=32;
            private sealed class PassData{public TextureHandle Source;public TextureHandle Depth;public TextureHandle Inscatter;public TextureHandle Transmittance;public Material Material;}
            private sealed class FroxelData{public Material Material;}

            public AtmospherePass(Material material){
                this.m_Material=material;
                this.renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){return;}
                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                desc.name="AsteriaAtmosphereSource";desc.clearBuffer=false;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Atmosphere Copy",out var data)){
                    data.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                // 空気遠近の froxel（Pass 1）。散乱光と透過率を 2 つの描画先へ同時に書きます。
                var froxelDesc=new TextureDesc(FroxelSize*8,FroxelSize*4){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,clearBuffer=false,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,name="Asteria Froxel Inscatter"};
                TextureHandle inscatter=renderGraph.CreateTexture(froxelDesc);
                froxelDesc.name="Asteria Froxel Transmittance";
                TextureHandle transmittance=renderGraph.CreateTexture(froxelDesc);
                using(var builder=renderGraph.AddRasterRenderPass<FroxelData>("Asteria Atmosphere Froxel",out var froxel)){
                    froxel.Material=this.m_Material;
                    builder.SetRenderAttachment(inscatter,0,AccessFlags.Write);
                    builder.SetRenderAttachment(transmittance,1,AccessFlags.Write);
                    builder.SetRenderFunc((FroxelData d,RasterGraphContext ctx)=>ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,1,MeshTopology.Triangles,3,1));
                }
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Atmosphere",out var data)){
                    // _CameraDepthTexture の複製はこの時点で束縛されない場合があるため（EarthToMoon で観測）、カメラの深度アタッチメントを直接読みます。
                    data.Source=copy;data.Depth=resources.activeDepthTexture;data.Material=this.m_Material;
                    data.Inscatter=inscatter;data.Transmittance=transmittance;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.UseTexture(inscatter,AccessFlags.Read);
                    builder.UseTexture(transmittance,AccessFlags.Read);
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthTexture,d.Depth);
                        d.Material.SetTexture(FroxelInscatter,d.Inscatter);
                        d.Material.SetTexture(FroxelTransmittance,d.Transmittance);
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,0);
                    });
                }
            }
        }
    }
}
