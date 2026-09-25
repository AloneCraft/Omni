using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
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
    /// P6: カメラ描画の前に、透過率LUTと多重散乱LUT(起動時1回)、SkyView LUT(毎フレーム)をAtmosphereLut.shaderで生成し、
    /// 大気の値とLUTをglobalへ設定します(地表・海のシェーダーも同じLUTを読みます)。
    /// SkyView LUTは8フレームごとに非同期で読み戻し、空の環境光(SH L2)を作ります(EarthToMoon2PhaseLightingがambientProbeへ入れます)。
    /// P7: 雲の二重殻(Shaders/Common/E2Clouds.hlsl)のために、雲画像・天体座標への回転・地上アンカーの方向もglobalへ設定します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2Atmosphere:MonoBehaviour{
        private static readonly int SunId=Shader.PropertyToID("_E2AtmSun");
        private static readonly int PlanetId=Shader.PropertyToID("_E2AtmPlanet");
        private static readonly int CameraId=Shader.PropertyToID("_E2AtmCamera");
        private static readonly int TransmittanceId=Shader.PropertyToID("_E2TransmittanceLut");
        private static readonly int SkyViewId=Shader.PropertyToID("_E2SkyViewLut");
        private static readonly int MultiScatteringId=Shader.PropertyToID("_E2MultiScatteringLut");
        private static readonly int CloudMapId=Shader.PropertyToID("_E2CloudMap");
        private static readonly int CloudAnchorId=Shader.PropertyToID("_E2CloudAnchor");
        private static readonly int CloudNoiseId=Shader.PropertyToID("_E2CloudNoise3D");
        private static readonly int CloudVolumeId=Shader.PropertyToID("_E2CloudVolume");
        private static readonly int BodyRow0Id=Shader.PropertyToID("_E2EarthBodyRow0");
        private static readonly int BodyRow1Id=Shader.PropertyToID("_E2EarthBodyRow1");
        private static readonly int BodyRow2Id=Shader.PropertyToID("_E2EarthBodyRow2");
        [SerializeField]private Texture2D m_CloudMap;
        /// <summary>体積雲(島の近くの立体的な積雲、DX12の拡張)の3Dノイズ。nullなら体積雲を描かず2.5Dの殻だけにします。</summary>
        [SerializeField]private Texture3D m_CloudNoise;
        /// <summary>
        /// trueで体積雲を描きます。既定はfalse(実験的): 3Dノイズの繰り返しの模様、層の中から見たときのぼやけた影、被覆率の境の見え方、
        /// GPU時間(Editorで0.8〜1.4ms)が未解決のためです。Play中はCloudVolumeで切り替えて評価できます。
        /// </summary>
        [SerializeField]private bool m_CloudVolume;
        /// <summary>体積雲を描くかどうかです(評価用に実行中も切り替えられます)。</summary>
        public bool CloudVolume{get{return this.m_CloudVolume;}set{this.m_CloudVolume=value;}}
        /// <summary>falseで雲の殻を描かず、地表に貼った雲画像へ戻します(比較用)。</summary>
        [SerializeField]private bool m_Clouds=true;
        [SerializeField]private Shader m_Shader;
        [SerializeField]private Shader m_LutShader;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Light m_Sun;
        /// <summary>太陽の放射照度倍率。空と地表の明るさの釣り合いを決めます。</summary>
        [SerializeField]private float m_SunIntensity=DefaultSunIntensity;
        /// <summary>大気上端の地表からの高さ(km)。</summary>
        [SerializeField]private float m_AtmosphereHeightKm=(float)EarthToMoon2AtmosphereModel.AtmosphereHeightKm;
        /// <summary>多重散乱LUTで地面から空へ返る光の反射率(雲を含む地球の平均。島の周りの海だけの値ではありません)。</summary>
        [SerializeField]private float m_MultiScatteringAlbedo=DefaultMultiScatteringAlbedo;
        /// <summary>この距離(km)を超えて地球へ当たる画素は、球との解析交点距離を使います。</summary>
        [SerializeField]private float m_AnalyticGroundDistanceKm=20;
        /// <summary>環境光で地面(下半球)として足す反射率。島の周りは海なので海の拡散反射率に近い値です。</summary>
        [SerializeField]private float m_GroundAlbedo=0.06f;
        private Material m_Material,m_LutMaterial;
        private AtmospherePass m_Pass;
        private RenderTexture m_Transmittance,m_SkyView,m_MultiScattering;
        private bool m_TransmittanceReady;
        private CommandBuffer m_Commands;
        private int m_FramesUntilReadback;
        private bool m_ReadbackPending;
        /// <summary>診断用: パスを追加した回数、最後に渡したカメラ位置(km)と太陽方向、パスが描いた回数です。</summary>
        public static int EnqueuedCount{get;private set;}
        public static Vector4 LastCameraKm{get;private set;}
        public static Vector3 LastToSun{get;private set;}
        public static int RecordedCount{get;private set;}
        /// <summary>SkyView LUTから作った空の環境光(Unityのambient probeの規約)。読み戻しが一度も完了していなければfalseです。</summary>
        public static bool HasSkyAmbient{get;private set;}
        public static SphericalHarmonicsL2 SkyAmbient{get;private set;}
        public static int SkyAmbientUpdates{get;private set;}
        /// <summary>このフレームで体積雲の半解像度のパス(AtmosphereCompositeのPass 2)を描くかです。</summary>
        public static bool VolumePassEnabled{get;private set;}
        /// <summary>有限でない値を含んだため捨てた読み戻しの数です(捨てた間は前回の環境光を使い続けます)。</summary>
        public static int SkyAmbientRejected{get;private set;}

        /// <summary>既定の調整値です。Builderが再生成のたびに設定し、Sceneに保存された古い値を残しません。</summary>
        public const float DefaultSunIntensity=24,DefaultMultiScatteringAlbedo=0.3f;
        /// <summary>多重散乱LUTの大きさ(横: 太陽の天頂角の余弦、縦: 高度)。</summary>
        public const int MultiScatteringSize=32;
        /// <summary>Builderから参照と既定の調整値を設定します。</summary>
        public void Configure(Shader shader,Shader lutShader,Texture2D cloudMap,Camera camera,L.Transform cameraPose,Light sun){
            this.m_Shader=shader;this.m_LutShader=lutShader;this.m_CloudMap=cloudMap;this.m_Clouds=true;this.m_Camera=camera;this.m_CameraPose=cameraPose;this.m_Sun=sun;
            this.m_SunIntensity=DefaultSunIntensity;this.m_MultiScatteringAlbedo=DefaultMultiScatteringAlbedo;
        }

        /// <summary>Builderが体積雲の3Dノイズを設定します。</summary>
        public void ConfigureCloudVolume(Texture3D noise,bool enabled){this.m_CloudNoise=noise;this.m_CloudVolume=enabled;}

        private void OnEnable(){
            if(this.m_Shader==null||this.m_LutShader==null){return;}
            this.m_Material=CoreUtils.CreateEngineMaterial(this.m_Shader);
            this.m_LutMaterial=CoreUtils.CreateEngineMaterial(this.m_LutShader);
            this.m_Pass=new AtmospherePass(this.m_Material);
            this.m_Transmittance=CreateLut("EarthToMoon2Transmittance",EarthToMoon2AtmosphereModel.TransmittanceWidth,EarthToMoon2AtmosphereModel.TransmittanceHeight,GraphicsFormat.R32G32B32A32_SFloat);
            this.m_SkyView=CreateLut("EarthToMoon2SkyView",EarthToMoon2AtmosphereModel.SkyViewWidth,EarthToMoon2AtmosphereModel.SkyViewHeight,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_MultiScattering=CreateLut("EarthToMoon2MultiScattering",MultiScatteringSize,MultiScatteringSize,GraphicsFormat.R16G16B16A16_SFloat);
            this.m_TransmittanceReady=false;
            this.m_Commands=new CommandBuffer{name="EarthToMoon2 Atmosphere LUT"};
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }
        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            CoreUtils.Destroy(this.m_Material);this.m_Material=null;this.m_Pass=null;
            CoreUtils.Destroy(this.m_LutMaterial);this.m_LutMaterial=null;
            if(this.m_Transmittance!=null){this.m_Transmittance.Release();CoreUtils.Destroy(this.m_Transmittance);this.m_Transmittance=null;}
            if(this.m_SkyView!=null){this.m_SkyView.Release();CoreUtils.Destroy(this.m_SkyView);this.m_SkyView=null;}
            if(this.m_MultiScattering!=null){this.m_MultiScattering.Release();CoreUtils.Destroy(this.m_MultiScattering);this.m_MultiScattering=null;}
            this.m_Commands?.Release();this.m_Commands=null;
            Shader.SetGlobalVector(CameraId,Vector4.zero);
        }
        private static RenderTexture CreateLut(string name,int width,int height,GraphicsFormat format){
            var texture=new RenderTexture(width,height,0,format){name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
            texture.Create();
            return texture;
        }

        /// <summary>大気のglobal値(太陽・天体・カメラ)。LUT生成、合成、地表が同じ値を読みます。</summary>
        private void SetGlobals(Vector4 cameraKm,Vector3 toSun){
            double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius)*0.001;
            Shader.SetGlobalVector(SunId,new Vector4(toSun.x,toSun.y,toSun.z,this.m_SunIntensity));
            Shader.SetGlobalVector(PlanetId,new Vector4((float)radius,(float)radius+this.m_AtmosphereHeightKm,this.m_MultiScatteringAlbedo,this.m_AnalyticGroundDistanceKm));
            Shader.SetGlobalVector(CameraId,cameraKm);
            Shader.SetGlobalTexture(TransmittanceId,this.m_Transmittance);
            Shader.SetGlobalTexture(SkyViewId,this.m_SkyView);
            Shader.SetGlobalTexture(MultiScatteringId,this.m_MultiScattering);
            // 雲: Logicalワールドから天体座標への回転(EarthRootの回転の逆)と、地上アンカーの方向(地上フレームの上)。
            Matrix4x4 toBody=Matrix4x4.Rotate(Quaternion.Inverse(EarthToMoon2EarthSurface.BodyRotation()));
            Shader.SetGlobalVector(BodyRow0Id,toBody.GetRow(0));
            Shader.SetGlobalVector(BodyRow1Id,toBody.GetRow(1));
            Shader.SetGlobalVector(BodyRow2Id,toBody.GetRow(2));
            Vector3 anchor=EarthToMoon2RideModel.EarthRotation*Vector3.up;
            float clouds=0;
            if(this.m_Clouds&&this.m_CloudMap!=null){clouds=1;Shader.SetGlobalTexture(CloudMapId,this.m_CloudMap);}
            Shader.SetGlobalVector(CloudAnchorId,new Vector4(anchor.x,anchor.y,anchor.z,clouds));
            float volume=0;
            // 体積雲はDX12の拡張です。WebGPUでは半解像度のパスごと省きます(シェーダーも常に0を返します)。
            if(clouds>0&&this.m_CloudVolume&&this.m_CloudNoise!=null&&SystemInfo.graphicsDeviceType!=GraphicsDeviceType.WebGPU){volume=1;Shader.SetGlobalTexture(CloudNoiseId,this.m_CloudNoise);}
            Shader.SetGlobalVector(CloudVolumeId,new Vector4(volume,0,0,0));
            VolumePassEnabled=volume>0;
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(this.m_Material==null||this.m_CameraPose==null){return;}
            if(camera!=this.m_Camera){
                // 他のカメラ(Scene Viewなど)にはMain Cameraの位置を使わせません。LUTとsky反射は無効になります。
                Shader.SetGlobalVector(CameraId,Vector4.zero);
                return;
            }
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            L.Vector3 p=this.m_CameraPose.LocalPosition;
            var km=new Vector4((float)(EarthToMoon2Math.Read(p.X)*0.001),(float)(EarthToMoon2Math.Read(p.Y)*0.001),(float)(EarthToMoon2Math.Read(p.Z)*0.001),1);
            Vector3 toSun=Vector3.up;if(this.m_Sun!=null){toSun=-this.m_Sun.transform.forward;}
            this.SetGlobals(km,toSun);
            this.m_Commands.Clear();
            if(!this.m_TransmittanceReady){
                this.m_Commands.SetRenderTarget(this.m_Transmittance);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,0,MeshTopology.Triangles,3);
                // 多重散乱LUTは透過率LUTだけに依存するので、同じく1回だけ作ります。
                this.m_Commands.SetRenderTarget(this.m_MultiScattering);
                this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,2,MeshTopology.Triangles,3);
                this.m_TransmittanceReady=true;
            }
            this.m_Commands.SetRenderTarget(this.m_SkyView);
            this.m_Commands.DrawProcedural(Matrix4x4.identity,this.m_LutMaterial,1,MeshTopology.Triangles,3);
            context.ExecuteCommandBuffer(this.m_Commands);
            this.m_Commands.Clear();
            data.scriptableRenderer.EnqueuePass(this.m_Pass);
            EnqueuedCount++;LastCameraKm=km;LastToSun=toSun;
            this.RequestAmbient(km,toSun);
        }

        /// <summary>SkyView LUTを8フレームごとに非同期で読み戻し、空の環境光を更新します(読み戻し中は重ねて要求しません)。</summary>
        private void RequestAmbient(Vector4 cameraKm,Vector3 toSun){
            if(!Application.isPlaying||this.m_ReadbackPending||!SystemInfo.supportsAsyncGPUReadback){return;}
            if(--this.m_FramesUntilReadback>0){return;}
            this.m_FramesUntilReadback=8;this.m_ReadbackPending=true;
            float radius=(float)(EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius)*0.001);
            float intensity=this.m_SunIntensity,albedo=this.m_GroundAlbedo;
            Color sunColor=Color.white;float sunIntensity=1;
            if(this.m_Sun!=null){sunColor=this.m_Sun.color;sunIntensity=this.m_Sun.intensity;}
            // LUTと同じ半精度のまま読み戻して自分で変換します。32bit浮動小数への変換を読み戻しに任せると、
            // WebGPUでは値が壊れて環境光がNaNになり、それを読むLitの構造物がNaNで描かれ、ブルームで白い大きな塊に広がりました。
            AsyncGPUReadback.Request(this.m_SkyView,0,TextureFormat.RGBAHalf,request=>{
                this.m_ReadbackPending=false;
                if(request.hasError){return;}
                NativeArray<ushort> raw=request.GetData<ushort>();
                var texels=new NativeArray<Vector4>(raw.Length/4,Allocator.Temp);
                bool finite=true;
                for(int i=0;i<texels.Length;i++){
                    var texel=new Vector4(Mathf.HalfToFloat(raw[i*4]),Mathf.HalfToFloat(raw[i*4+1]),Mathf.HalfToFloat(raw[i*4+2]),Mathf.HalfToFloat(raw[i*4+3]));
                    if(!IsFinite(texel.x)||!IsFinite(texel.y)||!IsFinite(texel.z)){finite=false;}
                    texels[i]=texel;
                }
                // 有限でない値があれば捨て、前回の環境光を使い続けます(もっともらしいが根拠のない照明を出さないため)。
                if(!finite){texels.Dispose();SkyAmbientRejected++;return;}
                Vector3 camera=new Vector3(cameraKm.x,cameraKm.y,cameraKm.z);
                Vector3 up=camera.normalized;
                // 地面の見かけの明るさ: 海面の拡散反射率 × 太陽光(地表シェーダーと同じLambertの規約) × 太陽の高度。
                float cosSun=Mathf.Max(0,Vector3.Dot(up,toSun));
                Color ground=sunColor*sunIntensity*albedo*cosSun;
                SkyAmbient=ProjectSkyView(texels,EarthToMoon2AtmosphereModel.SkyViewWidth,EarthToMoon2AtmosphereModel.SkyViewHeight,camera.magnitude,radius,up,toSun,intensity,ground);
                texels.Dispose();
                HasSkyAmbient=true;SkyAmbientUpdates++;
            });
        }
        private static bool IsFinite(float value){return !float.IsNaN(value)&&!float.IsInfinity(value);}

        /// <summary>
        /// SkyView LUT(放射輝度、太陽倍率前)を球面調和L2へ投影します。各画素の方向と立体角をLUTの写像から求め、
        /// 空は太陽を含む面で左右対称なので右側の画素を左右両方に加えます。地面に当たる方向には、大気の散乱光に地面の明るさを足します。
        /// Unityのambient probeの規約(一様な放射輝度Lの空でEvaluateがLを返す)に合わせます。各方向をL・立体角/πの平行光として加え、
        /// AddDirectionalLightの強さの定数倍(観測: 一様な空で約1.88倍)は、一様な白い空を同じ手順で投影した値で割って取り除きます。
        /// </summary>
        public static SphericalHarmonicsL2 ProjectSkyView(NativeArray<Vector4> texels,int width,int height,float cameraRadiusKm,float groundRadiusKm,Vector3 up,Vector3 toSun,float intensity,Color ground){
            SphericalHarmonicsL2 sh=ProjectSkyViewRaw(texels,width,height,cameraRadiusKm,groundRadiusKm,up,toSun,intensity,ground,false);
            return sh*(1f/Calibration(width,height));
        }
        private static float s_Calibration;
        private static int s_CalibrationWidth,s_CalibrationHeight;
        private static float Calibration(int width,int height){
            if(s_Calibration>0&&s_CalibrationWidth==width&&s_CalibrationHeight==height){return s_Calibration;}
            SphericalHarmonicsL2 white=ProjectSkyViewRaw(default,width,height,6371.01f,6371,Vector3.up,Vector3.forward,1,Color.clear,true);
            var result=new Color[1];
            white.Evaluate(new[]{Vector3.up},result);
            s_Calibration=result[0].r;s_CalibrationWidth=width;s_CalibrationHeight=height;
            return s_Calibration;
        }
        private static SphericalHarmonicsL2 ProjectSkyViewRaw(NativeArray<Vector4> texels,int width,int height,float cameraRadiusKm,float groundRadiusKm,Vector3 up,Vector3 toSun,float intensity,Color ground,bool uniformWhite){
            var sh=new SphericalHarmonicsL2();
            Vector3 horizontal=toSun-up*Vector3.Dot(toSun,up);
            if(horizontal.sqrMagnitude<1e-8f){
                Vector3 axis=Vector3.right;
                if(Mathf.Abs(up.y)<0.9f){axis=Vector3.up;}
                horizontal=Vector3.Cross(up,axis);
            }
            Vector3 forward=horizontal.normalized,right=Vector3.Cross(up,forward);
            float r=Mathf.Max(cameraRadiusKm,groundRadiusKm+0.001f);
            float horizonElevation=HorizonElevation(r,groundRadiusKm);
            for(int y=0;y<height;y++){
                float v0=Elevation((float)y/height,horizonElevation),v1=Elevation((float)(y+1)/height,horizonElevation);
                float band=Mathf.Abs(Mathf.Sin(v1)-Mathf.Sin(v0));
                float elevation=Elevation((y+0.5f)/height,horizonElevation);
                bool below=elevation<horizonElevation;
                for(int x=0;x<width;x++){
                    // 方位は0〜πを幅で割った帯。立体角=Δ(sin仰角)×Δ方位。
                    float azimuth=(x+0.5f)/width*Mathf.PI;
                    float solidAngle=band*Mathf.PI/width;
                    Color radiance=Color.white;
                    if(!uniformWhite){
                        Vector4 texel=texels[y*width+x];
                        radiance=new Color(texel.x,texel.y,texel.z)*intensity;
                        if(below){radiance+=ground;}
                    }
                    float c=Mathf.Cos(elevation);
                    Vector3 side=forward*Mathf.Cos(azimuth);
                    Vector3 vertical=up*Mathf.Sin(elevation),lateral=right*(Mathf.Sin(azimuth)*c);
                    sh.AddDirectionalLight((vertical+side*c+lateral).normalized,radiance,solidAngle/Mathf.PI);
                    sh.AddDirectionalLight((vertical+side*c-lateral).normalized,radiance,solidAngle/Mathf.PI);
                }
            }
            return sh;
        }
        /// <summary>地球中心からr(km)の視点で見た、幾何学的な地平線の仰角(ラジアン、地上ではわずかに負)。</summary>
        public static float HorizonElevation(float r,float groundRadiusKm)=>-Mathf.Acos(Mathf.Clamp(groundRadiusKm/r,-1,1));
        /// <summary>SkyView LUTの縦座標(0〜1)から仰角(ラジアン)。E2SkyViewDirectionと同じ写像です。</summary>
        public static float Elevation(float v,float horizonElevation){
            if(v>=0.5f){float coord=(v-0.5f)*2;return horizonElevation+coord*coord*(0.5f*Mathf.PI-horizonElevation);}
            float lower=(0.5f-v)*2;
            return horizonElevation-lower*lower*(horizonElevation+0.5f*Mathf.PI);
        }

        /// <summary>カメラ色をコピーし、深度を読みながら大気を合成して書き戻すRender Graphパスです。</summary>
        private sealed class AtmospherePass:ScriptableRenderPass{
            private readonly Material m_Material;
            private static readonly int DepthTexture=Shader.PropertyToID("_AtmDepth");
            private static readonly int FroxelInscatter=Shader.PropertyToID("_E2FroxelInscatter");
            private static readonly int FroxelTransmittance=Shader.PropertyToID("_E2FroxelTransmittance");
            private static readonly int VolumeColor=Shader.PropertyToID("_E2VolumeColor");
            private static readonly int VolumeDepth=Shader.PropertyToID("_E2VolumeDepth");
            /// <summary>空気遠近のfroxel(32^3を8x4枚に並べたアトラス)の大きさです(AtmosphereComposite.shaderのE2_FROXEL_SIZEと同じ)。</summary>
            private const int FroxelSize=32;
            private sealed class PassData{public TextureHandle Source;public TextureHandle Depth;public TextureHandle Inscatter;public TextureHandle Transmittance;public TextureHandle VolumeColor;public TextureHandle VolumeDepth;public bool Volume;public Material Material;}
            private sealed class VolumeData{public TextureHandle Depth;public Material Material;}
            private sealed class FroxelData{public Material Material;}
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
                // 空気遠近のfroxel(Pass 1)。散乱光と透過率を2つの描画先へ同時に書きます。
                var froxelDesc=new TextureDesc(FroxelSize*8,FroxelSize*4){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,clearBuffer=false,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,name="EarthToMoon2 Froxel Inscatter"};
                TextureHandle inscatter=renderGraph.CreateTexture(froxelDesc);
                froxelDesc.name="EarthToMoon2 Froxel Transmittance";
                TextureHandle transmittance=renderGraph.CreateTexture(froxelDesc);
                using(var builder=renderGraph.AddRasterRenderPass<FroxelData>("EarthToMoon2 Atmosphere Froxel",out var froxel)){
                    froxel.Material=this.m_Material;
                    builder.SetRenderAttachment(inscatter,0,AccessFlags.Write);
                    builder.SetRenderAttachment(transmittance,1,AccessFlags.Write);
                    builder.SetRenderFunc((FroxelData d,RasterGraphContext ctx)=>ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,1,MeshTopology.Triangles,3,1));
                }
                // 体積雲(Pass 2)。画面の半分の解像度で積分し、合成パスが補間して重ねます(画素ごとに積分すると1080p換算で約4msかかった)。
                bool volume=VolumePassEnabled;
                TextureHandle volumeColor=TextureHandle.nullHandle,volumeDepth=TextureHandle.nullHandle;
                if(volume){
                    var volumeDesc=new TextureDesc(Mathf.Max(1,(desc.width+1)/2),Mathf.Max(1,(desc.height+1)/2)){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,clearBuffer=false,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,name="EarthToMoon2 Cloud Volume"};
                    volumeColor=renderGraph.CreateTexture(volumeDesc);
                    volumeDesc.colorFormat=GraphicsFormat.R16_SFloat;volumeDesc.name="EarthToMoon2 Cloud Volume Depth";
                    volumeDepth=renderGraph.CreateTexture(volumeDesc);
                    using(var builder=renderGraph.AddRasterRenderPass<VolumeData>("EarthToMoon2 Atmosphere Volume",out var cloud)){
                        cloud.Depth=resources.activeDepthTexture;cloud.Material=this.m_Material;
                        builder.UseTexture(cloud.Depth,AccessFlags.Read);
                        builder.SetRenderAttachment(volumeColor,0,AccessFlags.Write);
                        builder.SetRenderAttachment(volumeDepth,1,AccessFlags.Write);
                        // Pass 2は画面のuv(Blitの頂点シェーダーのtexcoord)から視線を作るので、_BlitScaleBiasを設定するBlitterで描きます。
                        // (DrawProceduralで直接描くと_BlitScaleBiasが設定されず、全画素が同じuvになって、画面全体が1本の視線の値になりました。)
                        builder.SetRenderFunc((VolumeData d,RasterGraphContext ctx)=>{
                            d.Material.SetTexture(DepthTexture,d.Depth);
                            Blitter.BlitTexture(ctx.cmd,d.Depth,new Vector4(1,1,0,0),d.Material,2);
                        });
                    }
                }
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("EarthToMoon2 Atmosphere",out var data)){
                    // _CameraDepthTextureの複製はこの時点で束縛されない場合があるため(観測: 全画素が最近接)、カメラの深度アタッチメントを直接読みます。
                    data.Source=copy;data.Depth=resources.activeDepthTexture;data.Material=this.m_Material;
                    data.Inscatter=inscatter;data.Transmittance=transmittance;
                    data.Volume=volume;data.VolumeColor=volumeColor;data.VolumeDepth=volumeDepth;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.UseTexture(inscatter,AccessFlags.Read);
                    builder.UseTexture(transmittance,AccessFlags.Read);
                    if(volume){builder.UseTexture(volumeColor,AccessFlags.Read);builder.UseTexture(volumeDepth,AccessFlags.Read);}
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthTexture,d.Depth);
                        d.Material.SetTexture(FroxelInscatter,d.Inscatter);
                        d.Material.SetTexture(FroxelTransmittance,d.Transmittance);
                        if(d.Volume){d.Material.SetTexture(VolumeColor,d.VolumeColor);d.Material.SetTexture(VolumeDepth,d.VolumeDepth);}
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,0);
                    });
                }
            }
        }
    }
}
