using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Omni.VirtualObject;
using L=Omni.Logical;

namespace Omni.Earth{
    /// <summary>雲の描き方。</summary>
    public enum EarthCloudMode{
        /// <summary>描かない。</summary>
        None=0,
        /// <summary>殻(遠くから見た雲。球面の上の厚さ)に固定する。</summary>
        Shell=1,
        /// <summary>立体(雲の層を積分する)に固定する。予算に収まらなければ殻。</summary>
        Volume=2,
        /// <summary>VO の段(画素の大きさ)で、殻と立体を切り替える(既定)。</summary>
        Auto=3,
    }

    /// <summary>
    /// 地球の大気と雲を描く。地球の Root に付ける。不透明描画の後に EarthSky.shader を全画面で描き、空の色、地表の空気遠近、地球の縁の光、雲を作る。
    /// 共有の URP Renderer 資産は変えず、カメラ描画の開始時に、そのカメラの Renderer へだけパスを足す(Renderer Feature にしない)。
    /// カメラ描画の前に、透過率・多重散乱・天空照度の LUT(1 回だけ)と SkyView LUT(カメラごとに毎回)を作り、
    /// 大気の値と LUT を global へ置く(地表のシェーダーも同じ値を読む)。
    /// 目の位置はカメラごとに Logical から求める(Game View も Scene View も同じ手順)。計算は地球の天体座標(km)で行う。
    /// 大気と雲の VO の段(<see cref="EarthCameraStages"/>)、立体の雲の履歴、再投影の前のフレームの値は、Camera の部品の ID ごとに分けて持つ。
    /// 太陽の向きは Light の向きから取る。描けないとき(部品や太陽が無い、目の位置を求められない)は描かず、理由を <see cref="Status"/> に残す。
    /// 深度から物理距離を戻すための Radial の camera packet は、同じ Root の地表(OmniPlanetPlacement)が要求している。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthSkyRenderer:MonoBehaviour{
        private static readonly int SunId=Shader.PropertyToID("_EarthAtmSun");
        private static readonly int PlanetId=Shader.PropertyToID("_EarthAtmPlanet");
        private static readonly int CameraId=Shader.PropertyToID("_EarthAtmCamera");
        private static readonly int TransmittanceId=Shader.PropertyToID("_EarthTransmittanceLut");
        private static readonly int SkyViewId=Shader.PropertyToID("_EarthSkyViewLut");
        private static readonly int MultiScatteringId=Shader.PropertyToID("_EarthMultiScatteringLut");
        private static readonly int SkyIrradianceId=Shader.PropertyToID("_EarthSkyIrradianceLut");
        private static readonly int BodyRow0Id=Shader.PropertyToID("_EarthBodyRow0");
        private static readonly int BodyRow1Id=Shader.PropertyToID("_EarthBodyRow1");
        private static readonly int BodyRow2Id=Shader.PropertyToID("_EarthBodyRow2");
        private static readonly int CloudMapId=Shader.PropertyToID("_EarthCloudMap");
        private static readonly int CloudNoiseId=Shader.PropertyToID("_EarthCloudNoise");
        private static readonly int CloudParamsId=Shader.PropertyToID("_EarthCloudParams");
        private static readonly int SkyBlendId=Shader.PropertyToID("_EarthSkyBlend");
        private static readonly int ExposureParamsId=Shader.PropertyToID("_EarthExposureParams");
        private static readonly int EyeFractionId=Shader.PropertyToID("_EarthEyeFraction");
        private static readonly int DetailNoiseId=Shader.PropertyToID("_EarthDetailNoise");
        /// <summary>近景の細部の座標の格子(m)。地表のシェーダーのノイズの周期は全てこれを割り切る(EarthGround.hlsl)。</summary>
        public const double DetailGridMeters=1024;

        /// <summary>多重散乱 LUT の大きさ(横: 太陽の天頂角の余弦、縦: 高度)と、天空照度 LUT の横の大きさ(シェーダーと同じ)。</summary>
        public const int MultiScatteringSize=32,SkyIrradianceWidth=64;
        /// <summary>
        /// 太陽の放射照度の既定値(大気の外で、光に垂直な面が受ける値)。地表と空が同じ値を使う。
        /// 反射率 a の拡散面の明るさは a × 放射照度 ÷ π × 余弦なので、この値で反射率 1 の正面の面が約 1.3 になる。
        /// </summary>
        public const float DefaultSunIrradiance=4.08f;
        public const float DefaultMultiScatteringAlbedo=0.3f;
        /// <summary>立体の雲が使ってよい GPU メモリ(3D ノイズと、縮小した描画先・履歴の合計)。</summary>
        public const long CloudBudgetBytes=64L*1024*1024;
        /// <summary>立体の雲の解像度を、ここまで粗くしてよい(縦横 1/N)。</summary>
        public const int MaxCloudDivisor=8;
        /// <summary>履歴の重み(今のフレームを 1 − この値で混ぜる)。</summary>
        public const float HistoryWeight=0.9f;
        /// <summary>この秒数のあいだ描かれなかったカメラの状態(履歴)は返す。</summary>
        private const float StateTimeoutSeconds=10f;

        [SerializeField] private Shader skyShader;
        [SerializeField] private Shader lutShader;
        /// <summary>太陽の Light(Scene の物。Prefab を置いた側が渡す。空なら Scene の太陽の設定 RenderSettings.sun)。</summary>
        [SerializeField] private Light sun;
        [SerializeField,Min(0)] private float sunIrradiance=DefaultSunIrradiance;
        /// <summary>大気上端の地表からの高さ(km)。</summary>
        [SerializeField,Min(1)] private float atmosphereHeightKm=(float)EarthAtmosphereModel.AtmosphereHeightKm;
        /// <summary>多重散乱 LUT で地面から空へ返る光の反射率(雲を含む地球の平均)。</summary>
        [SerializeField,Range(0,1)] private float multiScatteringAlbedo=DefaultMultiScatteringAlbedo;
        /// <summary>この距離(km)を超えて地球へ当たる画素は、球との解析交点距離を使う。</summary>
        [SerializeField,Min(0)] private float analyticGroundDistanceKm=20;
        /// <summary>false で大気を描かない。</summary>
        [SerializeField] private bool atmosphereVisible=true;
        /// <summary>雲の被覆の画像(正距円筒、明るいほど雲)と、雲の形の 3D ノイズ。どちらかが無ければ雲を描かない。</summary>
        [SerializeField] private Texture2D cloudMap;
        [SerializeField] private Texture3D cloudNoise;
        /// <summary>雲の描き方(既定は VO の段で切り替える)。</summary>
        [SerializeField] private EarthCloudMode cloudMode=EarthCloudMode.Auto;
        /// <summary>雲の濃さの倍率。</summary>
        [SerializeField,Min(0)] private float cloudDensity=1;
        /// <summary>
        /// 谷の霞と光の筋(R4。EarthHaze.hlsl)。地域の実在の標高がある所だけ。谷底(valleyHazeBaseKm より下)の消散係数 valleyHazePerKm(1/km)、
        /// それより上は valleyHazeScaleKm ごとに 1/e。値は推測を含む初期値(谷底で見通し 約 40 km)。
        /// </summary>
        [SerializeField] private bool valleyHaze=true;
        [SerializeField,Min(0)] private float valleyHazePerKm=0.1f;
        [SerializeField,Min(0)] private float valleyHazeBaseKm=1.9f;
        [SerializeField,Min(0.01f)] private float valleyHazeScaleKm=0.6f;
        /// <summary>
        /// 地面のすぐ上の湿った空気の層(谷の霞と同じ地域・同じ切り替え)。地面での消散係数 groundHazePerKm(1/km)、地面からの高さ groundHazeScaleKm ごとに 1/e。
        /// 谷の霞(谷底で 0.1/km)だけでは、森の中の 100 m 先が 1% しかかすまず、近くの木と 80 m 先の木が同じ濃さで並んで奥行きが無かった(2026-11-22)。
        /// 値は推測を含む初期値(森の中で 100 m 先が約 1 割、300 m 先が約 2.5 割かすむ)。
        /// </summary>
        [SerializeField,Min(0)] private float groundHazePerKm=1.0f;
        [SerializeField,Min(0.001f)] private float groundHazeScaleKm=0.03f;
        private static readonly int HazeId=Shader.PropertyToID("_EarthHaze");
        private static readonly int GroundHazeId=Shader.PropertyToID("_EarthGroundHaze");
        /// <summary>谷の霞と光の筋を描くか。</summary>
        public bool ValleyHaze{get=>this.valleyHaze;set=>this.valleyHaze=value;}
        /// <summary>
        /// 天候(Earth2 の Earth2Weather など)が、雲の濃さの倍率・地面のすぐ上の霧の濃さ(1/km)・谷の霞の濃さ(1/km)を変えるための入口。
        /// 既定の値は Scene に保存した値のまま(入口を使わなければ動きは変わらない)。
        /// </summary>
        public float CloudDensity{get=>this.cloudDensity;set=>this.cloudDensity=Mathf.Max(0,value);}
        /// <summary>雲の量(被覆)の加算(0〜1。0 で画像のまま。曇りで増やす)。</summary>
        public float CloudCoverageBoost{get=>this.cloudCoverageBoost;set=>this.cloudCoverageBoost=Mathf.Clamp01(value);}
        private float cloudCoverageBoost;
        public float GroundHazePerKm{get=>this.groundHazePerKm;set=>this.groundHazePerKm=Mathf.Max(0,value);}
        public float ValleyHazePerKm{get=>this.valleyHazePerKm;set=>this.valleyHazePerKm=Mathf.Max(0,value);}

        private Material skyMaterial,lutMaterial;
        private SkyPass pass;
        private RenderTexture transmittance,skyView,multiScattering,skyIrradiance;
        private bool staticLutsReady;
        private CommandBuffer commands;
        private L.Transform earthPose;
        private readonly Dictionary<EntityId,CameraState> states=new Dictionary<EntityId,CameraState>();

        /// <summary>描けない理由(描けているときは null)。立体の雲を粗くしたとき・描けないときの理由は <see cref="CloudStatus"/>。</summary>
        public string Status{get;private set;}
        /// <summary>最後に描いたカメラの立体の雲の状態(例: "Half"、"ReducedResolution1of3"、"BudgetExceeded")。立体を描かなければ null。</summary>
        public string CloudStatus{get;private set;}
        /// <summary>診断: パスを足した回数と、最後に渡した目の位置(km、天体座標)・太陽の向き(天体座標)。</summary>
        public int EnqueuedCount{get;private set;}
        public Vector3 LastEyeKm{get;private set;}
        public Vector3 LastToSun{get;private set;}
        /// <summary>診断: 最後に描いたカメラの段と重み、立体の雲の GPU メモリ(バイト)。</summary>
        public string LastStages{get;private set;}
        public long CloudAllocatedBytes{get;private set;}
        /// <summary>診断: 最後に CPU へ写せた、自動露出で使った露出(倍。数フレーム遅れる)。まだ写せていなければ 0。</summary>
        public float LastExposure{get;private set;}
        /// <summary>診断: 立体の雲の積分・履歴と混ぜる処理・合成の GPU 時間(ミリ秒。計測できない環境では 0)。</summary>
        public string GpuMilliseconds=>this.pass==null?"-":this.pass.March.gpuElapsedTime.ToString("0.00")+"/"+this.pass.Resolve.gpuElapsedTime.ToString("0.00")+"/"+this.pass.Composite.gpuElapsedTime.ToString("0.00");
        /// <summary>診断: 合成のパスが記録された回数。</summary>
        public static int RecordedCount{get;private set;}
        /// <summary>大気を描くか。</summary>
        public bool AtmosphereVisible{get=>this.atmosphereVisible;set=>this.atmosphereVisible=value;}
        /// <summary>部品(シェーダーと太陽)が揃っているか。</summary>
        public bool Ready=>this.skyMaterial!=null&&this.lutMaterial!=null&&this.Sun!=null;
        /// <summary>使う太陽。渡されていなければ Scene の太陽の設定(RenderSettings.sun)。</summary>
        public Light Sun{
            get=>this.sun!=null?this.sun:RenderSettings.sun;
            set=>this.sun=value;
        }
        public float SunIrradiance{get=>this.sunIrradiance;set=>this.sunIrradiance=Mathf.Max(0,value);}
        /// <summary>雲の描き方。</summary>
        public EarthCloudMode CloudMode{get=>this.cloudMode;set=>this.cloudMode=value;}
        /// <summary>雲の資産(被覆の画像と 3D ノイズ)が揃っているか。</summary>
        public bool CloudsReady=>this.cloudMap!=null&&this.cloudNoise!=null;
        /// <summary>使う雲の描き方(資産が無いか、大気を描かないなら None)。</summary>
        public EarthCloudMode ActiveCloudMode=>this.CloudsReady&&this.atmosphereVisible?this.cloudMode:EarthCloudMode.None;
        /// <summary>3D ノイズの GPU メモリの見積もり(バイト。mip を含めて 8/7 倍)。</summary>
        public long CloudNoiseBytes=>this.cloudNoise==null?0:(long)this.cloudNoise.width*this.cloudNoise.height*this.cloudNoise.depth*4*8/7;

        public void ConfigureClouds(Texture2D coverage,Texture3D noise){this.cloudMap=coverage;this.cloudNoise=noise;}

        public void Configure(Shader sky,Shader lut,Light sunLight){
            this.skyShader=sky;this.lutShader=lut;this.sun=sunLight;
            this.sunIrradiance=DefaultSunIrradiance;this.multiScatteringAlbedo=DefaultMultiScatteringAlbedo;
            if(this.isActiveAndEnabled){this.OnDisable();this.OnEnable();}
        }

        /// <summary>立体の雲の解像度の段と、そのとき確保する GPU メモリ。</summary>
        public readonly struct CloudPlan{
            public readonly bool Fits;public readonly int Divisor,Width,Height;public readonly long Bytes;
            public CloudPlan(bool fits,int divisor,int width,int height,long bytes){this.Fits=fits;this.Divisor=divisor;this.Width=width;this.Height=height;this.Bytes=bytes;}
        }

        /// <summary>
        /// 画面の大きさから、3D ノイズと合わせて <see cref="CloudBudgetBytes"/> に収まる、いちばん細かい段を選ぶ(ふつうは縦横 1/2)。
        /// 収まらなければ 1/3、1/4…と粗くし、1/<see cref="MaxCloudDivisor"/> でも収まらないときだけ Fits = false(立体を描かない)。
        /// 描画先は、今のフレームの色と動き、履歴の色と動き 2 組の 6 枚(どれも RGBA16F、1 画素 8 バイト)。
        /// </summary>
        public static CloudPlan PlanCloud(int colorWidth,int colorHeight,long noiseBytes){
            for(int divisor=2;divisor<=MaxCloudDivisor;divisor++){
                int width=Mathf.Max(1,(colorWidth+divisor-1)/divisor),height=Mathf.Max(1,(colorHeight+divisor-1)/divisor);
                long bytes=(long)width*height*8*6;
                if(noiseBytes+bytes<=CloudBudgetBytes){return new CloudPlan(true,divisor,width,height,bytes);}
            }
            return default;
        }

        private void OnEnable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            if(this.skyShader==null||this.lutShader==null){this.Status="大気のシェーダーが設定されていません。";return;}
            // コンパイルできないシェーダーでは描かない(LUT が作られず、地表も照らせない)。
            if(!this.skyShader.isSupported||!this.lutShader.isSupported){this.Status="大気のシェーダーが使えません(コンパイルエラー、または非対応の環境)。";return;}
            this.skyMaterial=CoreUtils.CreateEngineMaterial(this.skyShader);
            this.lutMaterial=CoreUtils.CreateEngineMaterial(this.lutShader);
            this.pass=new SkyPass(this,this.skyMaterial);
            // ブラウザ版(WebGPU)でも補間して読めるよう、全て 16 bit 浮動小数にする。
            this.transmittance=CreateLut("EarthTransmittance",EarthAtmosphereModel.TransmittanceWidth,EarthAtmosphereModel.TransmittanceHeight);
            this.skyView=CreateLut("EarthSkyView",EarthAtmosphereModel.SkyViewWidth,EarthAtmosphereModel.SkyViewHeight);
            this.multiScattering=CreateLut("EarthMultiScattering",MultiScatteringSize,MultiScatteringSize);
            this.skyIrradiance=CreateLut("EarthSkyIrradiance",SkyIrradianceWidth,2);
            this.staticLutsReady=false;
            this.commands=new CommandBuffer{name="Earth Atmosphere LUT"};
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }

        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            CoreUtils.Destroy(this.skyMaterial);this.skyMaterial=null;this.pass=null;
            CoreUtils.Destroy(this.lutMaterial);this.lutMaterial=null;
            ReleaseLut(ref this.transmittance);ReleaseLut(ref this.skyView);ReleaseLut(ref this.multiScattering);ReleaseLut(ref this.skyIrradiance);
            ReleaseLut(ref this.regionShadow);this.regionShadowValid=false;
            Shader.SetGlobalVector(RegionShadowSunId,Vector4.zero);
            this.commands?.Release();this.commands=null;
            foreach(CameraState state in this.states.Values){state.Release();}
            this.states.Clear();
            this.LastExposure=0;
            this.CloudAllocatedBytes=0;
            // 大気の値を消す(地表のシェーダーは、値が無ければ大気なしで照らす)。
            Shader.SetGlobalVector(CameraId,Vector4.zero);
            Shader.SetGlobalVector(PlanetId,Vector4.zero);
            Shader.SetGlobalVector(CloudParamsId,Vector4.zero);
            Shader.SetGlobalVector(TreeSunId,Vector4.zero);
            Shader.SetGlobalVector(HazeId,Vector4.zero);
            Shader.SetGlobalVector(GroundHazeId,Vector4.zero);
            Shader.SetGlobalVector(TreeAmbientId,Vector4.zero);
            this.skyIrradianceRow=null;
        }

        // 山の影の地図(Common/EarthRegion.hlsl の EarthRegionSunShadowFast が読む)。Game のカメラの地面の真下を中心に、約 60 km 四方を 1024x1024 点で持つ。
        // 太陽の向きが RegionShadowSunDegrees より変わったとき、カメラが地図の幅の 1/8 より動いたとき、地域の標高が替わったときだけ作り直す(LUT の Pass 4)。
        // 目の高さが RegionShadowMaximumAltitudeKm より上では作り直さない(地図の範囲は画面のわずかで、速く動くと毎フレーム作り直しになるため。範囲の外はたどる計算のまま)。
        private const int RegionShadowSize=1024;
        private const double RegionShadowHalfKm=30.0,RegionShadowSunDegrees=0.02,RegionShadowMaximumAltitudeKm=30.0;
        private static readonly int RegionShadowMapId=Shader.PropertyToID("_EarthRegionShadowMap");
        private static readonly int RegionShadowWindowId=Shader.PropertyToID("_EarthRegionShadowWindow");
        private static readonly int RegionShadowSunId=Shader.PropertyToID("_EarthRegionShadowSun");
        private static readonly int RegionGridId=Shader.PropertyToID("_EarthRegionGrid");
        private static readonly int RegionHeightId=Shader.PropertyToID("_EarthRegionHeight");
        private RenderTexture regionShadow;
        private bool regionShadowValid;
        private Vector3 regionShadowSun;
        private double regionShadowLatitude,regionShadowLongitude;
        private Texture regionShadowHeight;
        private Vector4 regionShadowGrid;
        /// <summary>山の影の地図を作り直した回数(診断用)。</summary>
        public int RegionShadowBuilds{get;private set;}

        private void UpdateRegionShadow(Camera camera,double ex,double ey,double ez,Vector3 toSun){
            if(camera.cameraType!=CameraType.Game){return;}
            Vector4 grid=Shader.GetGlobalVector(RegionGridId);
            Texture height=Shader.GetGlobalTexture(RegionHeightId);
            if(grid.w<0.5f||height==null){
                if(this.regionShadowValid){this.regionShadowValid=false;Shader.SetGlobalVector(RegionShadowSunId,Vector4.zero);}
                return;
            }
            double r=Math.Sqrt(ex*ex+ey*ey+ez*ez),radiusKm=EarthDefinition.RadiusMeters*0.001;
            if(!(r>0)||r-radiusKm>RegionShadowMaximumAltitudeKm){return;}
            // 緯度・経度はシェーダー(EarthLatitudeLongitude)と同じ式: 緯度 = asin(y)、経度 = atan2(z, x)
            double latitude=Math.Asin(Math.Clamp(ey/r,-1.0,1.0))*180.0/Math.PI,longitude=Math.Atan2(ez,ex)*180.0/Math.PI;
            double halfLatitude=RegionShadowHalfKm/radiusKm*180.0/Math.PI;
            double halfLongitude=halfLatitude/Math.Max(Math.Cos(latitude*Math.PI/180.0),0.05);
            bool sunChanged=!this.regionShadowValid||Vector3.Dot(toSun,this.regionShadowSun)<Math.Cos(RegionShadowSunDegrees*Math.PI/180.0);
            bool moved=!this.regionShadowValid||Math.Abs(latitude-this.regionShadowLatitude)>halfLatitude*0.25||Math.Abs(longitude-this.regionShadowLongitude)>halfLongitude*0.25;
            bool regionChanged=!ReferenceEquals(height,this.regionShadowHeight)||grid!=this.regionShadowGrid;
            if(!sunChanged&&!moved&&!regionChanged){return;}
            if(this.regionShadow==null||!this.regionShadow.IsCreated()){
                GraphicsFormat format=SystemInfo.IsFormatSupported(GraphicsFormat.R16G16_UNorm,GraphicsFormatUsage.Render)?GraphicsFormat.R16G16_UNorm:GraphicsFormat.R8G8_UNorm;
                this.regionShadow=new RenderTexture(RegionShadowSize,RegionShadowSize,0,format){name="EarthRegionShadow",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
                this.regionShadow.Create();
            }
            var window=new Vector4((float)(latitude+halfLatitude),(float)(longitude-halfLongitude),(float)(2*halfLatitude/RegionShadowSize),(float)(2*halfLongitude/RegionShadowSize));
            this.commands.SetGlobalVector(RegionShadowWindowId,window);
            this.commands.SetGlobalVector(RegionShadowSunId,new Vector4(toSun.x,toSun.y,toSun.z,0));
            this.commands.SetRenderTarget(this.regionShadow);
            this.commands.DrawProcedural(Matrix4x4.identity,this.lutMaterial,4,MeshTopology.Triangles,3);
            this.commands.SetGlobalTexture(RegionShadowMapId,this.regionShadow);
            this.commands.SetGlobalVector(RegionShadowSunId,new Vector4(toSun.x,toSun.y,toSun.z,1));
            this.regionShadowValid=true;this.regionShadowSun=toSun;this.regionShadowLatitude=latitude;this.regionShadowLongitude=longitude;
            this.regionShadowHeight=height;this.regionShadowGrid=grid;this.RegionShadowBuilds++;
        }

        private static readonly int TreeSunId=Shader.PropertyToID("_ProceduralTreeSunColor");
        private static readonly int TreeAmbientId=Shader.PropertyToID("_ProceduralTreeAmbientColor");
        /// <summary>天空照度の LUT の 1 行目(CPU の写し。太陽の天頂角の余弦で引く)。写し終わるまで null。</summary>
        private Color[] skyIrradianceRow;

        /// <summary>
        /// 手続きの木(Omni/ProceduralTree/Tree)へ、地表・岩と同じ式の光を渡す(目の位置で評価する。木は目の近く 80 m までなので差は小さい)。
        /// 太陽の光 = 太陽の放射照度 ÷ π × 目から太陽への大気の透過率(EarthAtmosphereModel、C# の参照実装)。
        /// 空の光 = 太陽の放射照度 ÷ π × 天空照度の LUT(GPU から写したもの。写し終わるまでは渡さない = 根拠のない値を出さない)。
        /// </summary>
        private void PublishTreeLighting(double ex,double ey,double ez,Vector3 toSun){
            double radiusKm=EarthDefinition.RadiusMeters*0.001;
            double[] t=EarthAtmosphereModel.SunTransmittance(radiusKm,ex,ey,ez,toSun.x,toSun.y,toSun.z);
            float scale=this.sunIrradiance/Mathf.PI;
            Shader.SetGlobalVector(TreeSunId,new Vector4((float)t[0]*scale,(float)t[1]*scale,(float)t[2]*scale,1));
            Color[] row=this.skyIrradianceRow;
            if(row==null){Shader.SetGlobalVector(TreeAmbientId,Vector4.zero);return;}
            double length=Math.Sqrt(ex*ex+ey*ey+ez*ez);
            double muS=length>0?(ex*toSun.x+ey*toSun.y+ez*toSun.z)/length:1;
            // EarthAtmosphere.hlsl の EarthSkyIrradianceUv と同じ写像(画素の中心を線形補間)
            double f=Math.Clamp((muS*0.5+0.5)*(row.Length-1),0,row.Length-1);
            int i0=(int)Math.Floor(f),i1=Math.Min(i0+1,row.Length-1);
            Color sky=Color.Lerp(row[i0],row[i1],(float)(f-i0));
            Shader.SetGlobalVector(TreeAmbientId,new Vector4(sky.r*scale,sky.g*scale,sky.b*scale,1));
            this.LastSunLuminance=(float)(0.2126*t[0]+0.7152*t[1]+0.0722*t[2])*this.sunIrradiance;
            this.LastSkyLuminance=(0.2126f*sky.r+0.7152f*sky.g+0.0722f*sky.b)*this.sunIrradiance;
            this.LastSunCosine=(float)muS;
        }

        /// <summary>診断: 目の位置の、太陽に垂直な面が受ける太陽の放射照度の輝度(W/m² 相当)、水平な面が空から受ける放射照度の輝度、太陽の天頂角の余弦。空の光が写し終わる前は 0。</summary>
        public float LastSunLuminance{get;private set;}
        public float LastSkyLuminance{get;private set;}
        public float LastSunCosine{get;private set;}

        private static RenderTexture CreateLut(string name,int width,int height){
            var texture=new RenderTexture(width,height,0,GraphicsFormat.R16G16B16A16_SFloat){name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
            texture.Create();
            return texture;
        }

        private static void ReleaseLut(ref RenderTexture texture){
            if(texture==null){return;}
            texture.Release();CoreUtils.Destroy(texture);texture=null;
        }

        /// <summary>RadialGlobalRenderSystem と同じ順序(Scene View の仮想の論理視点、次に Transform の Logical 姿勢)で、カメラの目の位置を求める。</summary>
        public static bool TryGetEye(Camera camera,out L.Position3 eye){
            eye=default;
            var provider=RadialGlobalRenderSystem.SceneViewContextProvider;
            if(provider!=null){
                L.SceneViewRenderContext logical=provider(camera);
                if(logical.IsActive&&logical.TryGetCameraPosition(camera.transform,out eye)){return true;}
            }
            return L.RenderPose.TryResolve(camera.transform,out L.RenderPose pose)&&pose.TryGetPosition(out eye);
        }

        /// <summary>地球の中心から見た目の位置(km、天体座標)。Logical の差を固定小数点で引いてから double にする。</summary>
        public bool TryGetEyeKm(Camera camera,out double x,out double y,out double z){
            x=y=z=0;
            if(this.earthPose==null){this.earthPose=this.GetComponent<L.Transform>();}
            if(this.earthPose==null||!this.earthPose.TryGetWorld(out L.Position3 center,out L.Quaternion _,out L.Scalar _)){return false;}
            if(!TryGetEye(camera,out L.Position3 eye)||!L.Position3.TryDifference(in eye,in center,out L.Vector3 delta)){return false;}
            if(!delta.X.TryToDouble(out double wx)||!delta.Y.TryToDouble(out double wy)||!delta.Z.TryToDouble(out double wz)){return false;}
            // ワールドの差を天体座標へ回す(地球の回転の逆)。
            Quaternion toBody=Quaternion.Inverse(this.transform.rotation);
            Matrix4x4 m=Matrix4x4.Rotate(toBody);
            x=(m.m00*wx+m.m01*wy+m.m02*wz)*0.001;y=(m.m10*wx+m.m11*wy+m.m12*wz)*0.001;z=(m.m20*wx+m.m21*wy+m.m22*wz)*0.001;
            return true;
        }

        /// <summary>
        /// VO の段を選ぶための画素の大きさ。earthPixels: 地球(大気の上端まで)の角直径。
        /// kmPixels: 雲の層(いちばん厚い所の頂まで)のいちばん近い点で、長さ 1 km が何画素か(層の中は無限大)。
        /// </summary>
        public static void MeasurePixels(double eyeDistanceKm,double fovRadians,double screenHeight,double atmosphereHeightKm,out double earthPixels,out double kmPixels){
            double radiusKm=EarthDefinition.RadiusMeters*0.001;
            earthPixels=VirtualObjectSelector.ProjectedPixels((radiusKm+atmosphereHeightKm)*1000.0,eyeDistanceKm*1000.0,fovRadians,screenHeight);
            double cloudDistanceKm=eyeDistanceKm-(radiusKm+EarthCloudTopKm);
            if(cloudDistanceKm<=0){kmPixels=double.PositiveInfinity;return;}
            float scale=VirtualObjectSelector.ProjectionScale((float)fovRadians,(float)screenHeight);
            kmPixels=VirtualObjectSelector.LinearScreenSize(1000f,(float)(cloudDistanceKm*1000.0),scale);
        }

        /// <summary>露出を上げ始める高度・上げ終わる高度(km、海面から)と、地表の近くの露出(倍)。</summary>
        public const double ExposureSpaceKm=100,ExposureGroundKm=2,ExposureGround=2;

        /// <summary>
        /// カメラの高度(km、海面から)の露出(倍)。宇宙(100 km 以上)は 1 で、宇宙から見た絵(写真との比較)は変えない。
        /// 地表の近く(2 km 以下)は 2(+1 段)。間は高度の対数でなめらかにつなぐ。人の目やカメラが場面の明るさに慣れるのと同じ考え。
        /// 針葉樹の森(反射率 0.03〜0.05)などの地上の景色が、宇宙用の固定の露出では黒くつぶれた。
        /// </summary>
        public static double ExposureFor(double altitudeKm){
            return ExposureGround+(1-ExposureGround)*(1-ExposureGroundWeight(altitudeKm));
        }

        /// <summary>地表の近さの重み(地表の近く 2 km 以下で 1、宇宙 100 km 以上で 0、間は高度の対数でなめらかにつなぐ)。</summary>
        public static double ExposureGroundWeight(double altitudeKm){
            double t=Math.Clamp((Math.Log10(Math.Max(altitudeKm,1e-3))-Math.Log10(ExposureGroundKm))/(Math.Log10(ExposureSpaceKm)-Math.Log10(ExposureGroundKm)),0,1);
            return 1-t*t*(3-2*t);
        }

        /// <summary>
        /// 自動露出(EarthSky.shader の Pass 4)。地表の近くで、高度で決まる露出(<see cref="ExposureFor"/>)から下げてよい段数・上げてよい段数(1 段 = 2 倍)、
        /// 目標の明るさ(画面の明るさの対数平均 × 露出 = この値。18% の灰色)、慣れる速さ(秒。この時間で差の 1 − 1/e を詰める)。
        /// 森の中は、陰の地面(反射率 約 0.08、空の光だけ)が多く、高度だけの露出では画面の中ほどが 255 のうち 12 まで沈んだ(2026-11-22、地上 1.7 m の撮影)。
        /// 人の目やカメラが暗い場面で露出を上げるのと同じ考えで、物理の光の量は変えず、写し方だけを変える。値は推測を含む初期値。
        /// 下げる側は 0(暗い場面を明るくするだけ)。1 段下げてよくしたら、雲が画面を占める上空 3 km で露出が 1 倍まで下がり、白い雲が灰色に写った(2026-11-22)。
        /// </summary>
        public const double ExposureAdaptDownStops=0,ExposureAdaptUpStops=3,ExposureKey=0.18,ExposureAdaptSeconds=1;

        /// <summary>
        /// 高度(km、海面から)の自動露出の範囲(log2)。宇宙(100 km 以上)は下限・上限とも 0(1 倍の固定。宇宙から見た絵と写真の比較を変えない)。
        /// 地表の近くは、高度で決まる露出から下へ <see cref="ExposureAdaptDownStops"/> 段、上へ <see cref="ExposureAdaptUpStops"/> 段。間は地表の近さの重みで狭める。
        /// </summary>
        public static void ExposureRangeFor(double altitudeKm,out double minLog2,out double maxLog2){
            double baseLog2=Math.Log(ExposureFor(altitudeKm),2);
            double weight=ExposureGroundWeight(altitudeKm);
            minLog2=baseLog2-ExposureAdaptDownStops*weight;
            maxLog2=baseLog2+ExposureAdaptUpStops*weight;
        }

        /// <summary>前のフレームから deltaSeconds 秒たったとき、測った値へ寄せる割合(0〜1)。</summary>
        public static double ExposureAdaptBlend(double deltaSeconds){
            return 1-Math.Exp(-Math.Max(0,deltaSeconds)/ExposureAdaptSeconds);
        }

        /// <summary>value(m)の、<see cref="DetailGridMeters"/> の格子の端数(0 以上、格子未満)。</summary>
        public static double GridFraction(double value)=>value-Math.Floor(value/DetailGridMeters)*DetailGridMeters;

        /// <summary>雲の層のいちばん高い頂(km。EarthClouds.hlsl の EarthCloudTopKm(1))。</summary>
        public const double EarthCloudTopKm=0.8+1.5+7.5;

        private CameraState GetState(Camera camera,float now){
            EntityId key=camera.GetEntityId();
            if(!this.states.TryGetValue(key,out CameraState state)){
                state=new CameraState();
                this.states.Add(key,state);
            }
            // しばらく描かれていないカメラ(閉じた Scene View など)の履歴を返す。
            List<EntityId> stale=null;
            foreach(KeyValuePair<EntityId,CameraState> pair in this.states){
                if(pair.Value!=state&&now-pair.Value.LastSeen>StateTimeoutSeconds){(stale??=new List<EntityId>()).Add(pair.Key);}
            }
            if(stale!=null){
                foreach(EntityId id in stale){this.states[id].Release();this.states.Remove(id);}
            }
            return state;
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(this.skyMaterial==null||this.lutMaterial==null){return;}
            // 先に、このカメラの値を無効にする(他のカメラの目の位置を使わせない)。
            Shader.SetGlobalVector(CameraId,Vector4.zero);
            Shader.SetGlobalVector(EyeFractionId,Vector4.zero);
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            Light sunLight=this.Sun;
            if(sunLight==null){this.Status="太陽の Light がありません。EarthSkyRenderer の Sun に渡すか、Scene の Lighting の Sun Source を設定してください。";return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){this.Status="カメラに URP の Renderer がありません。";return;}
            if(!this.TryGetEyeKm(camera,out double ex,out double ey,out double ez)){this.Status="目の位置を Logical から求められません。";return;}
            Matrix4x4 toBody=Matrix4x4.Rotate(Quaternion.Inverse(this.transform.rotation));
            Vector3 toSun=toBody.MultiplyVector(-sunLight.transform.forward).normalized;
            float radius=(float)(EarthDefinition.RadiusMeters*0.001);
            Shader.SetGlobalVector(SunId,new Vector4(toSun.x,toSun.y,toSun.z,this.sunIrradiance));
            Shader.SetGlobalVector(HazeId,new Vector4(this.valleyHazePerKm,this.valleyHazeBaseKm,Mathf.Max(0.01f,this.valleyHazeScaleKm),this.valleyHaze?1:0));
            Shader.SetGlobalVector(GroundHazeId,new Vector4(this.groundHazePerKm,Mathf.Max(0.001f,this.groundHazeScaleKm),0,0));
            Shader.SetGlobalVector(PlanetId,new Vector4(radius,radius+this.atmosphereHeightKm,this.multiScatteringAlbedo,this.analyticGroundDistanceKm));
            Shader.SetGlobalVector(BodyRow0Id,toBody.GetRow(0));
            Shader.SetGlobalVector(BodyRow1Id,toBody.GetRow(1));
            Shader.SetGlobalVector(BodyRow2Id,toBody.GetRow(2));
            Shader.SetGlobalTexture(TransmittanceId,this.transmittance);
            Shader.SetGlobalTexture(SkyViewId,this.skyView);
            Shader.SetGlobalTexture(MultiScatteringId,this.multiScattering);
            Shader.SetGlobalTexture(SkyIrradianceId,this.skyIrradiance);

            // VO の段(カメラごと)。画素の大きさから大気と雲の段を選び、重みを進める。
            float now=Time.realtimeSinceStartup;
            CameraState state=this.GetState(camera,now);
            float delta=state.LastSeen<0?0:Mathf.Clamp(now-state.LastSeen,0,0.25f);
            state.LastSeen=now;
            double eyeKm=Math.Sqrt(ex*ex+ey*ey+ez*ez);
            MeasurePixels(eyeKm,camera.fieldOfView*Mathf.Deg2Rad,camera.pixelHeight,this.atmosphereHeightKm,out double earthPixels,out double kmPixels);
            EarthCloudMode clouds=this.ActiveCloudMode;
            CloudPlan plan=PlanCloud(camera.pixelWidth,camera.pixelHeight,this.CloudNoiseBytes);
            bool volumeReady=plan.Fits&&clouds!=EarthCloudMode.None&&clouds!=EarthCloudMode.Shell;
            state.Stages.Update(earthPixels,kmPixels,volumeReady&&clouds==EarthCloudMode.Auto,delta);
            float volumeWeight=clouds switch{
                EarthCloudMode.Volume=>volumeReady?1f:0f,
                EarthCloudMode.Auto=>state.Stages.VolumeWeight,
                _=>0f,
            };
            float atmosphereWeight=state.Stages.AtmosphereWeight;
            bool visible=this.atmosphereVisible&&atmosphereWeight>0;
            if(clouds!=EarthCloudMode.None){
                Shader.SetGlobalTexture(CloudMapId,this.cloudMap);
                Shader.SetGlobalTexture(CloudNoiseId,this.cloudNoise);
            }
            // x: 雲を描くか(0 / 1)、y: 濃さ、z: 立体の重み(0 = 殻だけ、1 = 立体だけ)。
            Shader.SetGlobalVector(CloudParamsId,new Vector4(clouds==EarthCloudMode.None?0:1,this.cloudDensity,volumeWeight,this.cloudCoverageBoost));
            double altitudeKm=eyeKm-radius;
            Shader.SetGlobalVector(SkyBlendId,new Vector4(atmosphereWeight,(float)ExposureFor(altitudeKm),(float)Math.Log(ExposureKey,2),0));
            // 自動露出: 範囲(log2)、測った値へ寄せる割合、前のフレームの露出があるか。描き始めのカメラは、最初の測定でそのまま目標へ合わせる。
            ExposureRangeFor(altitudeKm,out double exposureMin,out double exposureMax);
            Shader.SetGlobalVector(ExposureParamsId,new Vector4((float)exposureMin,(float)exposureMax,state.HasExposure?(float)ExposureAdaptBlend(delta):1f,state.HasExposure?1:0));
            if(clouds==EarthCloudMode.Volume&&!plan.Fits){this.CloudStatus="BudgetExceeded";}
            this.LastStages="atmosphere="+state.Stages.AtmosphereLevel+"("+atmosphereWeight.ToString("0.00")+") cloud="+state.Stages.CloudLevel
                +"(volume "+volumeWeight.ToString("0.00")+") earthPx="+earthPixels.ToString("0.#")+" kmPx="+(double.IsInfinity(kmPixels)?"inf":kmPixels.ToString("0.###"));

            // 近景の細部: 目の位置(m、天体座標)の、格子の端数。地表のシェーダーが「端数 + 目からの差」で細部の座標を作る(格子の分はノイズの周期で消える)。
            if(this.cloudNoise!=null){
                Shader.SetGlobalTexture(DetailNoiseId,this.cloudNoise);
                Shader.SetGlobalVector(EyeFractionId,new Vector4((float)GridFraction(ex*1000.0),(float)GridFraction(ey*1000.0),(float)GridFraction(ez*1000.0),1));
            }
            var eyeVector=new Vector4((float)ex,(float)ey,(float)ez,visible?1:0);
            Shader.SetGlobalVector(CameraId,eyeVector);
            this.commands.Clear();
            if(state.HasExposure){
                // 診断: 前のフレームで使った露出(倍、log2 で保存)を CPU へ写す(1x1。描画は待たない)。
                this.commands.RequestAsyncReadback(state.Exposure[state.ExposureRead].rt,request=>{
                    if(request.hasError){return;}
                    Unity.Collections.NativeArray<float> value=request.GetData<float>();
                    if(value.Length>0){this.LastExposure=Mathf.Pow(2,value[0]);}
                });
            }
            this.UpdateRegionShadow(camera,ex,ey,ez,toSun);
            if(!this.staticLutsReady||!this.transmittance.IsCreated()){
                // 透過率 → 多重散乱 → 天空照度の順(後の LUT が前の LUT を読む)。値は太陽とカメラに依らないので 1 回だけ作る。
                this.commands.SetRenderTarget(this.transmittance);
                this.commands.DrawProcedural(Matrix4x4.identity,this.lutMaterial,0,MeshTopology.Triangles,3);
                this.commands.SetRenderTarget(this.multiScattering);
                this.commands.DrawProcedural(Matrix4x4.identity,this.lutMaterial,2,MeshTopology.Triangles,3);
                this.commands.SetRenderTarget(this.skyIrradiance);
                this.commands.DrawProcedural(Matrix4x4.identity,this.lutMaterial,3,MeshTopology.Triangles,3);
                // 天空照度の LUT を CPU へ 1 回だけ写す(手続きの木に、地表と同じ空の光を渡すため)
                this.skyIrradianceRow=null;
                this.commands.RequestAsyncReadback(this.skyIrradiance,0,TextureFormat.RGBAFloat,request=>{
                    if(request.hasError){return;}
                    Unity.Collections.NativeArray<Color> row=request.GetData<Color>();
                    var copy=new Color[SkyIrradianceWidth];
                    for(int i=0;i<copy.Length&&i<row.Length;i++){copy[i]=row[i];}
                    this.skyIrradianceRow=copy;
                });
                this.staticLutsReady=true;
            }
            this.PublishTreeLighting(ex,ey,ez,toSun);
            this.LastEyeKm=eyeVector;this.LastToSun=toSun;this.Status=null;
            state.Eye=new Vector3((float)ex,(float)ey,(float)ez);
            this.pass.State=state;
            this.pass.VolumeWeight=volumeWeight;
            // 立体の雲を描かない段では履歴を返す(殻だけの間に GPU メモリを持ち続けない。次に立体へ入るときは履歴なしから始める)。
            if(volumeWeight<=0){state.ReleaseHistory();this.CloudStatus=null;}
            if(!visible){
                context.ExecuteCommandBuffer(this.commands);this.commands.Clear();
                // 立体の雲を描かないカメラの履歴は返す(次に描くときは履歴なしから始める)。
                state.ReleaseHistory();
                return;
            }
            this.commands.SetRenderTarget(this.skyView);
            this.commands.DrawProcedural(Matrix4x4.identity,this.lutMaterial,1,MeshTopology.Triangles,3);
            context.ExecuteCommandBuffer(this.commands);
            this.commands.Clear();
            data.scriptableRenderer.EnqueuePass(this.pass);
            this.EnqueuedCount++;
        }

        /// <summary>カメラ 1 台ぶんの状態: VO の段、立体の雲の履歴(2 組を交互に使う)、再投影に使う前のフレームの行列と目の位置。</summary>
        private sealed class CameraState{
            public readonly EarthCameraStages Stages=new EarthCameraStages();
            public readonly RTHandle[] Color=new RTHandle[2],Motion=new RTHandle[2];
            public int Width,Height,Write,Frame;
            public bool HasHistory,HasPrevious;
            public Matrix4x4 PreviousViewProjection;
            public Vector3 PreviousEye,Eye;
            public float LastSeen=-1;
            /// <summary>自動露出(log2、1x1)を 2 枚交互に使う。合成は ExposureRead の側を読み、測定はもう一方へ書く。雲の履歴とは別に持つ(殻だけの段でも残す)。</summary>
            public readonly RTHandle[] Exposure=new RTHandle[2];
            public int ExposureRead;
            public bool HasExposure;

            public void EnsureExposure(){
                if(this.Exposure[0]!=null){return;}
                for(int i=0;i<2;i++){
                    this.Exposure[i]=RTHandles.Alloc(1,1,colorFormat:GraphicsFormat.R32_SFloat,filterMode:FilterMode.Point,wrapMode:TextureWrapMode.Clamp,name:"Earth exposure "+i);
                }
                this.HasExposure=false;
            }

            public void Release(){
                this.ReleaseHistory();
                for(int i=0;i<2;i++){this.Exposure[i]?.Release();this.Exposure[i]=null;}
                this.HasExposure=false;
            }

            public void EnsureHistory(int width,int height){
                if(this.Color[0]!=null&&this.Width==width&&this.Height==height){return;}
                this.ReleaseHistory();
                this.Width=width;this.Height=height;
                for(int i=0;i<2;i++){
                    this.Color[i]=RTHandles.Alloc(width,height,colorFormat:GraphicsFormat.R16G16B16A16_SFloat,filterMode:FilterMode.Bilinear,wrapMode:TextureWrapMode.Clamp,name:"Earth cloud history "+i);
                    this.Motion[i]=RTHandles.Alloc(width,height,colorFormat:GraphicsFormat.R16G16B16A16_SFloat,filterMode:FilterMode.Bilinear,wrapMode:TextureWrapMode.Clamp,name:"Earth cloud motion history "+i);
                }
            }

            public void ReleaseHistory(){
                for(int i=0;i<2;i++){this.Color[i]?.Release();this.Motion[i]?.Release();this.Color[i]=null;this.Motion[i]=null;}
                this.Width=this.Height=0;this.HasHistory=false;this.HasPrevious=false;
            }
        }

        /// <summary>カメラの色を写し、深度を読みながら大気と雲を合成して書き戻す Render Graph のパス。</summary>
        private sealed class SkyPass:ScriptableRenderPass{
            private readonly EarthSkyRenderer owner;
            private readonly Material material;
            private static readonly int DepthTexture=Shader.PropertyToID("_EarthSkyDepth");
            private static readonly int FroxelInscatter=Shader.PropertyToID("_EarthFroxelInscatter");
            private static readonly int FroxelTransmittance=Shader.PropertyToID("_EarthFroxelTransmittance");
            private static readonly int CloudVolumeTexture=Shader.PropertyToID("_EarthCloudVolume");
            private static readonly int CloudVolumeMotion=Shader.PropertyToID("_EarthCloudVolumeMotion");
            private static readonly int CloudVolumeSize=Shader.PropertyToID("_EarthCloudVolumeSize");
            private static readonly int CloudCurrent=Shader.PropertyToID("_EarthCloudCurrent");
            private static readonly int CloudCurrentMotion=Shader.PropertyToID("_EarthCloudCurrentMotion");
            private static readonly int CloudHistory=Shader.PropertyToID("_EarthCloudHistory");
            private static readonly int CloudHistoryMotion=Shader.PropertyToID("_EarthCloudHistoryMotion");
            private static readonly int CloudResolveParams=Shader.PropertyToID("_EarthCloudResolveParams");
            private static readonly int ViewProjection=Shader.PropertyToID("_EarthCloudViewProjection");
            private static readonly int PreviousViewProjection=Shader.PropertyToID("_EarthCloudPreviousViewProjection");
            private static readonly int PreviousEye=Shader.PropertyToID("_EarthCloudPreviousEye");
            /// <summary>空気遠近の froxel(32^3 を 8x4 枚に並べたアトラス)の大きさ(EarthSky.shader の EARTH_FROXEL_SIZE と同じ)。</summary>
            private const int FroxelSize=32;
            /// <summary>シェーダーのパスの番号(EarthSky.shader の順)。</summary>
            public const int CompositePass=0,FroxelPass=1,CloudVolumePass=2,CloudResolvePass=3,ExposurePass=4;
            private static readonly int ExposurePrevious=Shader.PropertyToID("_EarthExposurePrevious");
            private sealed class PassData{public TextureHandle Source;public TextureHandle Depth;public TextureHandle Inscatter;public TextureHandle Transmittance;public TextureHandle Cloud;public TextureHandle CloudMotion;public TextureHandle Exposure;public bool HasCloud;public Material Material;public Matrix4x4 ViewProjection;}
            private sealed class ExposureData{public TextureHandle Source,Previous;public Material Material;}
            private sealed class FroxelData{public Material Material;}
            private sealed class CloudData{
                public TextureHandle Depth,Current,CurrentMotion,History,HistoryMotion;public Material Material;public Vector4 Size,PreviousEye,ResolveParams;
                public Matrix4x4 ViewProjection,PreviousViewProjection;
            }

            /// <summary>GPU 時間の計測(立体の雲の積分と、履歴と混ぜる処理)。</summary>
            public readonly ProfilingSampler March=new ProfilingSampler("Earth Cloud Volume"),Resolve=new ProfilingSampler("Earth Cloud Resolve"),Composite=new ProfilingSampler("Earth Sky");

            /// <summary>いま描いているカメラの状態と、立体の雲の重み(BeginCamera が、パスを足す前に決める)。</summary>
            public CameraState State;
            public float VolumeWeight;

            public SkyPass(EarthSkyRenderer owner,Material material){
                this.owner=owner;
                this.material=material;
                this.renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
                this.March.enableRecording=this.Resolve.enableRecording=this.Composite.enableRecording=true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){return;}
                RecordedCount++;
                var cameraData=frameData.Get<UniversalCameraData>();
                // 再投影の行列: カメラの位置を除いた、向きと投影だけの行列(シェーダーの UNITY_MATRIX_VP と同じ取り決め。診断 12 で確かめる)。
                Matrix4x4 view=cameraData.GetViewMatrix();
                view.SetColumn(3,new Vector4(0,0,0,1));
                // 描画先はいつも中間のテクスチャ(画面へ直接描くときは上で戻っている)なので、テクスチャへ描くときの投影にする。
                Matrix4x4 viewProjection=GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(),true)*view;

                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                desc.name="EarthSkySource";desc.clearBuffer=false;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Earth Sky Copy",out var data)){
                    data.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                // 空気遠近の froxel(Pass 1)。散乱光と透過率を 2 つの描画先へ同時に書く。
                var froxelDesc=new TextureDesc(FroxelSize*8,FroxelSize*4){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,clearBuffer=false,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,name="Earth Froxel Inscatter"};
                TextureHandle inscatter=renderGraph.CreateTexture(froxelDesc);
                froxelDesc.name="Earth Froxel Transmittance";
                TextureHandle transmittance=renderGraph.CreateTexture(froxelDesc);
                using(var builder=renderGraph.AddRasterRenderPass<FroxelData>("Earth Sky Froxel",out var froxel)){
                    froxel.Material=this.material;
                    builder.SetRenderAttachment(inscatter,0,AccessFlags.Write);
                    builder.SetRenderAttachment(transmittance,1,AccessFlags.Write);
                    builder.SetRenderFunc((FroxelData d,RasterGraphContext ctx)=>ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,FroxelPass,MeshTopology.Triangles,3,1));
                }
                TextureHandle cloud=TextureHandle.nullHandle,cloudMotion=TextureHandle.nullHandle;
                bool hasCloud=this.State!=null&&this.VolumeWeight>0&&this.RecordCloud(renderGraph,resources,desc,viewProjection,out cloud,out cloudMotion);
                if(!hasCloud){this.owner.CloudAllocatedBytes=0;}
                // 自動露出の 2 枚(カメラごと)。合成は前のフレームの側を読み、測定はもう一方へ書く。
                CameraState exposureState=this.State;
                TextureHandle exposurePrevious=TextureHandle.nullHandle,exposureNext=TextureHandle.nullHandle;
                if(exposureState!=null){
                    exposureState.EnsureExposure();
                    exposurePrevious=renderGraph.ImportTexture(exposureState.Exposure[exposureState.ExposureRead]);
                    exposureNext=renderGraph.ImportTexture(exposureState.Exposure[1-exposureState.ExposureRead]);
                }
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Earth Sky",out var data,this.Composite)){
                    // _CameraDepthTexture の複製はこの時点で束縛されない場合があるため、カメラの深度アタッチメントを直接読む。
                    data.Source=copy;data.Depth=resources.activeDepthTexture;data.Material=this.material;
                    data.Inscatter=inscatter;data.Transmittance=transmittance;data.ViewProjection=viewProjection;
                    data.HasCloud=hasCloud;data.Cloud=cloud;data.CloudMotion=cloudMotion;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.UseTexture(inscatter,AccessFlags.Read);
                    builder.UseTexture(transmittance,AccessFlags.Read);
                    if(hasCloud){builder.UseTexture(cloud,AccessFlags.Read);builder.UseTexture(cloudMotion,AccessFlags.Read);}
                    data.Exposure=exposurePrevious;
                    if(exposurePrevious.IsValid()){builder.UseTexture(exposurePrevious,AccessFlags.Read);}
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthTexture,d.Depth);
                        // 前のフレームの露出が無いとき(_EarthExposureParams.w = 0)、シェーダーは読まない。
                        if(d.Exposure.IsValid()){d.Material.SetTexture(ExposurePrevious,d.Exposure);}
                        else{d.Material.SetTexture(ExposurePrevious,Texture2D.blackTexture);}
                        d.Material.SetTexture(FroxelInscatter,d.Inscatter);
                        d.Material.SetTexture(FroxelTransmittance,d.Transmittance);
                        d.Material.SetMatrix(ViewProjection,d.ViewProjection);
                        // 立体の雲を描かないときは黒(不透明度 0)を渡す(合成は立体の重みが 0 なら読まない)。
                        if(d.HasCloud){d.Material.SetTexture(CloudVolumeTexture,d.Cloud);d.Material.SetTexture(CloudVolumeMotion,d.CloudMotion);}
                        else{d.Material.SetTexture(CloudVolumeTexture,Texture2D.blackTexture);d.Material.SetTexture(CloudVolumeMotion,Texture2D.blackTexture);}
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,CompositePass);
                    });
                }
                // 自動露出の測定(Pass 4): 合成の後の画面を読み、次のフレームの露出を 1x1 へ書く。
                if(exposureState!=null){
                    using(var builder=renderGraph.AddRasterRenderPass<ExposureData>("Earth Exposure",out var e)){
                        e.Source=color;e.Previous=exposurePrevious;e.Material=this.material;
                        builder.UseTexture(color,AccessFlags.Read);
                        builder.UseTexture(exposurePrevious,AccessFlags.Read);
                        builder.SetRenderAttachment(exposureNext,0,AccessFlags.Write);
                        // 書いた値はこのフレームでは誰も読まない(次のフレームが読む)ので、省かれないようにする。
                        builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ExposureData d,RasterGraphContext ctx)=>{
                            d.Material.SetTexture(ExposurePrevious,d.Previous);
                            Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,ExposurePass);
                        });
                    }
                    exposureState.ExposureRead=1-exposureState.ExposureRead;
                    exposureState.HasExposure=true;
                }
            }

            // 立体の雲: 積分(Pass 2)→ 履歴と混ぜる(Pass 3)。結果は、このカメラの履歴の今回の側に書き、合成が読む。
            private bool RecordCloud(RenderGraph renderGraph,UniversalResourceData resources,TextureDesc colorDesc,Matrix4x4 viewProjection,out TextureHandle resolved,out TextureHandle resolvedMotion){
                resolved=resolvedMotion=TextureHandle.nullHandle;
                CloudPlan plan=PlanCloud(colorDesc.width,colorDesc.height,this.owner.CloudNoiseBytes);
                CameraState state=this.State;
                if(!plan.Fits){
                    // 履歴を確保する前にやめ、持っていた履歴も返す(Fail Closed: 根拠のない雲を出さない。重みは BeginCamera が殻へ戻す)。
                    state.ReleaseHistory();
                    this.owner.CloudStatus="BudgetExceeded";
                    return false;
                }
                state.EnsureHistory(plan.Width,plan.Height);
                state.Write=1-state.Write;
                bool canRead=state.HasHistory;
                Matrix4x4 previous=state.HasPrevious?state.PreviousViewProjection:viewProjection;
                Vector3 previousEye=state.HasPrevious?state.PreviousEye:state.Eye;
                var size=new Vector4(plan.Width,plan.Height,1f/plan.Width,1f/plan.Height);
                var currentDesc=new TextureDesc(plan.Width,plan.Height){colorFormat=GraphicsFormat.R16G16B16A16_SFloat,clearBuffer=false,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,name="Earth Cloud Current"};
                TextureHandle current=renderGraph.CreateTexture(currentDesc);
                currentDesc.name="Earth Cloud Current Motion";
                TextureHandle currentMotion=renderGraph.CreateTexture(currentDesc);
                TextureHandle history=renderGraph.ImportTexture(state.Color[1-state.Write]);
                TextureHandle historyMotion=renderGraph.ImportTexture(state.Motion[1-state.Write]);
                resolved=renderGraph.ImportTexture(state.Color[state.Write]);
                resolvedMotion=renderGraph.ImportTexture(state.Motion[state.Write]);
                using(var builder=renderGraph.AddRasterRenderPass<CloudData>("Earth Cloud Volume",out var c,this.March)){
                    c.Material=this.material;c.Depth=resources.activeDepthTexture;c.Size=size;
                    c.ViewProjection=viewProjection;c.PreviousViewProjection=previous;
                    c.PreviousEye=new Vector4(previousEye.x,previousEye.y,previousEye.z,state.Frame);
                    builder.UseTexture(c.Depth,AccessFlags.Read);
                    builder.SetRenderAttachment(current,0,AccessFlags.Write);
                    builder.SetRenderAttachment(currentMotion,1,AccessFlags.Write);
                    builder.SetRenderFunc((CloudData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthTexture,d.Depth);
                        d.Material.SetVector(CloudVolumeSize,d.Size);
                        d.Material.SetMatrix(ViewProjection,d.ViewProjection);
                        d.Material.SetMatrix(PreviousViewProjection,d.PreviousViewProjection);
                        d.Material.SetVector(PreviousEye,d.PreviousEye);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,CloudVolumePass,MeshTopology.Triangles,3,1);
                    });
                }
                using(var builder=renderGraph.AddRasterRenderPass<CloudData>("Earth Cloud Resolve",out var c,this.Resolve)){
                    c.Material=this.material;c.Current=current;c.CurrentMotion=currentMotion;c.History=history;c.HistoryMotion=historyMotion;c.Size=size;
                    c.ResolveParams=new Vector4(canRead?1:0,HistoryWeight,0,0);
                    builder.UseTexture(current,AccessFlags.Read);
                    builder.UseTexture(currentMotion,AccessFlags.Read);
                    builder.UseTexture(history,AccessFlags.Read);
                    builder.UseTexture(historyMotion,AccessFlags.Read);
                    builder.SetRenderAttachment(resolved,0,AccessFlags.Write);
                    builder.SetRenderAttachment(resolvedMotion,1,AccessFlags.Write);
                    builder.SetRenderFunc((CloudData d,RasterGraphContext ctx)=>{
                        d.Material.SetVector(CloudVolumeSize,d.Size);
                        d.Material.SetTexture(CloudCurrent,d.Current);
                        d.Material.SetTexture(CloudCurrentMotion,d.CurrentMotion);
                        d.Material.SetTexture(CloudHistory,d.History);
                        d.Material.SetTexture(CloudHistoryMotion,d.HistoryMotion);
                        d.Material.SetVector(CloudResolveParams,d.ResolveParams);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity,d.Material,CloudResolvePass,MeshTopology.Triangles,3,1);
                    });
                }
                state.PreviousViewProjection=viewProjection;state.PreviousEye=state.Eye;state.HasPrevious=true;
                state.HasHistory=true;state.Frame++;
                this.owner.CloudAllocatedBytes=plan.Bytes;
                this.owner.CloudStatus=plan.Divisor==2?"Half":"ReducedResolution1of"+plan.Divisor;
                return true;
            }
        }
    }
}
