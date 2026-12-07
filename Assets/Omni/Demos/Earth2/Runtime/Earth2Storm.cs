using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// 嵐の全画面の後処理(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。透明の描画の後に 1 回、画面を写して、
    /// 暗さ(嵐の雲の下)、雨の帯(世界に固定した縦長の 3D ノイズを視線に沿って積分した、雨のカーテンと雲の底の霞み)、稲妻の閃光(_Earth2Flash)を足す。
    /// 深度は物理の距離へ戻して使う(Radial の写像後の深度)。雨の帯の座標は、カメラの足元の局所の軸(東・上・北)と、目の位置(倍精度で作り、周期で巻いた値)から作る。
    /// 暗さは表現上の係数(Earth2Weather のプリセットの Darkness)。何も足さないカメラ(暗さ・閃光・雨が全部 0)には、パスを足さない。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Storm:MonoBehaviour{
        private static readonly int ParamsId=Shader.PropertyToID("_Earth2StormParams");
        private static readonly int DepthId=Shader.PropertyToID("_Earth2StormDepth");
        private static readonly int FlashId=Shader.PropertyToID("_Earth2Flash");
        private static readonly int VeilId=Shader.PropertyToID("_Earth2RainVeil");
        private static readonly int EastId=Shader.PropertyToID("_Earth2RainEast");
        private static readonly int UpId=Shader.PropertyToID("_Earth2RainUp");
        private static readonly int NorthId=Shader.PropertyToID("_Earth2RainNorth");
        private static readonly int EyeId=Shader.PropertyToID("_Earth2RainEye");
        private static readonly int WindId=Shader.PropertyToID("_Earth2RainWind");
        /// <summary>目の位置の巻く周期(m)。シェーダーのノイズの値は float なので、大きな座標をそのまま渡さない。</summary>
        private const double EyePeriod=16384.0;

        [SerializeField] private Shader shader;
        private Material material;
        private StormPass pass;
        private float darkness;
        private EarthOrbitCamera orbit;
        private Earth2Precipitation precipitation;
        private double elapsed;
        private Vector4 veil,east,up,north,eye,wind;

        /// <summary>嵐の暗さ(0〜1)。</summary>
        public float Darkness{get=>this.darkness;set=>this.darkness=Mathf.Clamp01(value);}
        /// <summary>閃光が地表へ届く距離(m)。</summary>
        public float ReachMeters=8000f;
        /// <summary>空(雲)の閃光の倍率。</summary>
        public float SkyFlashScale=1.0f;
        /// <summary>雨の帯の最大の距離(m)。</summary>
        public float VeilDistanceMeters=6000f;
        public void Configure(Shader stormShader){this.shader=stormShader;}

        private void OnEnable(){
            if(this.shader==null||!this.shader.isSupported){return;}
            this.material=CoreUtils.CreateEngineMaterial(this.shader);
            this.pass=new StormPass(this);
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }

        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            CoreUtils.Destroy(this.material);this.material=null;this.pass=null;
        }

        private void LateUpdate(){this.UpdateVeil(Time.deltaTime);}

        /// <summary>雨の帯の入力(降水の強さ・時間・局所の軸・目の位置・風)を作る。撮影の道具からも呼ぶ。</summary>
        public void UpdateVeil(float deltaSeconds){
            this.elapsed+=deltaSeconds;
            if(this.orbit==null){this.orbit=FindAnyObjectByType<EarthOrbitCamera>();}
            if(this.precipitation==null){this.precipitation=FindAnyObjectByType<Earth2Precipitation>();}
            float intensity=this.precipitation!=null?this.precipitation.Intensity:0f;
            if(this.orbit==null||intensity<=0.001f||this.orbit.AltitudeMeters>Earth2Precipitation.MaximumAltitudeMeters){this.veil=Vector4.zero;return;}
            EarthOrbitCamera.ViewVectors(this.orbit.LatitudeDegrees,this.orbit.LongitudeDegrees,0,0,out EarthOrbitCamera.Vector3d outward,out EarthOrbitCamera.Vector3d forward,out EarthOrbitCamera.Vector3d unused);
            var o=new Vector3((float)outward.X,(float)outward.Y,(float)outward.Z);
            var n=new Vector3((float)forward.X,(float)forward.Y,(float)forward.Z);
            Vector3 e=Vector3.Cross(o,n);
            this.east=e;this.up=o;this.north=n;
            double latitude=this.orbit.LatitudeDegrees*System.Math.PI/180.0,longitude=this.orbit.LongitudeDegrees*System.Math.PI/180.0;
            double radius=Omni.Earth.EarthDefinition.RadiusMeters;
            double x=longitude*radius*System.Math.Cos(latitude),z=latitude*radius,y=this.orbit.HeightAboveSeaMeters;
            this.eye=new Vector4((float)Wrap(x),(float)Wrap(y),(float)Wrap(z),0f);
            Vector3 w=this.precipitation.Wind;
            this.wind=new Vector4(w.x,0f,w.z,0f);
            // 雲の底: 地面から Earth2Lightning.CloudBaseMeters。目からの高さにする。
            float cloudBase=Earth2Lightning.CloudBaseMeters-(float)this.orbit.AltitudeMeters;
            this.veil=new Vector4(intensity,(float)(this.elapsed%3600.0),cloudBase,this.VeilDistanceMeters);
        }

        private static double Wrap(double value)=>value-System.Math.Floor(value/EyePeriod)*EyePeriod;

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(this.pass==null||camera==null){return;}
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            if(this.darkness<=0.001f&&this.veil.x<=0.001f&&Shader.GetGlobalFloat(FlashId)<=0.001f){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            data.scriptableRenderer.EnqueuePass(this.pass);
        }

        private sealed class StormPass:ScriptableRenderPass{
            private readonly Earth2Storm owner;
            private sealed class CopyData{public TextureHandle Source;}
            private sealed class DrawData{public TextureHandle Source,Depth;public Material Material;public Vector4 Params,Veil,East,Up,North,Eye,Wind;}

            public StormPass(Earth2Storm owner){
                this.owner=owner;
                this.renderPassEvent=RenderPassEvent.AfterRenderingTransparents;
                this.profilingSampler=new ProfilingSampler("Earth2 Storm");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){return;}
                Material material=this.owner.material;
                if(material==null){return;}
                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                desc.name="Earth2StormSource";desc.clearBuffer=false;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<CopyData>("Earth2 Storm Copy",out var copyData)){
                    copyData.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetRenderFunc((CopyData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                using(var builder=renderGraph.AddRasterRenderPass<DrawData>("Earth2 Storm",out var data,this.profilingSampler)){
                    data.Source=copy;data.Depth=resources.activeDepthTexture;data.Material=material;
                    float flash=Shader.GetGlobalFloat(FlashId);
                    data.Params=new Vector4(this.owner.darkness,flash,this.owner.ReachMeters,this.owner.SkyFlashScale);
                    data.Veil=this.owner.veil;data.East=this.owner.east;data.Up=this.owner.up;data.North=this.owner.north;data.Eye=this.owner.eye;data.Wind=this.owner.wind;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (DrawData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthId,d.Depth);
                        d.Material.SetVector(ParamsId,d.Params);
                        d.Material.SetVector(VeilId,d.Veil);d.Material.SetVector(EastId,d.East);d.Material.SetVector(UpId,d.Up);d.Material.SetVector(NorthId,d.North);
                        d.Material.SetVector(EyeId,d.Eye);d.Material.SetVector(WindId,d.Wind);
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,0);
                    });
                }
            }
        }
    }
}
