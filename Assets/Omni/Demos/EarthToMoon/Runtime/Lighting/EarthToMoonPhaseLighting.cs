using System;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのDemo Directorに付く章ごとの太陽演出。
    /// 地球アンカー(面法線+Z)と月アンカー(面法線-Z)は向きが逆なので、一つの太陽で両方を良い角度に照らせません。
    /// 島では朝の高度35度、月面では高度12度(Apolloの着陸時と同程度)に置き、地球が画面外になる本編205〜235秒で切り替えます。
    /// これは意図的な非物理の演出です(DevelopmentDocs/Plans/EarthToMoonDesign.md)。
    /// 地球側では、太陽光の色をカメラ位置での大気の透過率(EarthToMoonAtmosphereModel)で決め、島の基準(海抜0、高度35度)の輝度で正規化します。
    /// 環境光はEarthToMoonAtmosphereが空(SkyView LUT)から作ったSHを使い、月面へ近づくにつれて月面の一定の環境光へ移します。
    /// Edit Modeでは実行せず、Scene保存値(Builderが0秒の状態を設定)を変更しません。
    /// </summary>
    public sealed class EarthToMoonPhaseLighting:MonoBehaviour{
        private static readonly int SurfaceLunarLightingWeight=Shader.PropertyToID("_SurfaceLunarLightingWeight");
        /// <summary>太陽方向を地球側から月側へ切り替える本編時刻(秒)です。</summary>
        public const double SwitchStart=205,SwitchEnd=235;
        /// <summary>島での太陽高度・方位(度)。方位は東から北回りです。</summary>
        public const float IslandSunElevation=35,IslandSunAzimuth=12;
        /// <summary>月面での太陽高度・方位(度)。旧EarthToMoonと同じ値です。</summary>
        public const float MoonSunElevation=12,MoonSunAzimuth=35;
        [SerializeField]private EarthToMoonDirector m_Director;
        [SerializeField]private Light m_Sun;
        [SerializeField]private Color m_EarthAmbient=new Color(0.18f,0.2f,0.23f);

        /// <summary>Builderから参照を設定します。</summary>
        public void Configure(EarthToMoonDirector director,Light sun){this.m_Director=director;this.m_Sun=sun;}

        /// <summary>地球アンカー接平面(上=+Z、東=-X、北=+Y。EarthToMoonRideModel.EarthGeographicと同じ向き)から太陽への方向を返します。</summary>
        public static Vector3 IslandToSun(){return ToSun(Vector3.forward,Vector3.left,Vector3.up,IslandSunElevation,IslandSunAzimuth);}
        /// <summary>月アンカー接平面(上=-Z)から太陽への方向を返します。旧EarthToMoonSurfaceDetail.MoonSurfaceSunRotationと同じ方向です。</summary>
        public static Vector3 MoonToSun(){return ToSun(Vector3.back,Vector3.right,Vector3.up,float.IsNaN(MoonSunElevationOverride)?MoonSunElevation:MoonSunElevationOverride,MoonSunAzimuth);}
        /// <summary>検証用: 月面の太陽高度(度)を一時的に差し替えます(EarthToMoonAutomationのmoon-sun)。NaNで既定のMoonSunElevationへ戻ります。製品の経路では設定しません。</summary>
        public static float MoonSunElevationOverride=float.NaN;
        private static Vector3 ToSun(Vector3 up,Vector3 east,Vector3 north,float elevation,float azimuth){
            float a=azimuth*Mathf.Deg2Rad,e=elevation*Mathf.Deg2Rad;
            Vector3 horizon=(east*Mathf.Cos(a)+north*Mathf.Sin(a)).normalized;
            return (up*Mathf.Sin(e)+horizon*Mathf.Cos(e)).normalized;
        }
        /// <summary>本編時刻(秒)の太陽回転。Directional Lightの前方は光の進む向き(太陽から離れる向き)です。</summary>
        public static Quaternion SunRotation(double mainTime){
            float u=(float)EarthToMoonRideModel.Ease((mainTime-SwitchStart)/(SwitchEnd-SwitchStart));
            Quaternion earth=Quaternion.LookRotation(-IslandToSun(),Vector3.forward);
            Quaternion moon=Quaternion.LookRotation(-MoonToSun(),Vector3.back);
            return Quaternion.Slerp(earth,moon,u);
        }
        /// <summary>地球側の太陽光の基本色(大気の外、透過率を掛ける前)です。</summary>
        public static readonly Color EarthSunColor=new Color(1,0.96f,0.9f);
        public const float SunIntensity=1.6f;
        /// <summary>
        /// カメラ位置(地球中心からのメートル)での太陽光の色と強さ。透過率を島の基準(海抜0、太陽高度35度)の輝度で割り、
        /// 島での明るさをP5までの調整値と同じに保ちます。大気の上では少し明るく白く、低い太陽や地平線の近くでは暗く赤くなります。
        /// </summary>
        public static void EarthSunLight(double x,double y,double z,Vector3 toSun,out Color color,out float intensity){
            double radius=EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)*0.001;
            double[] t=EarthToMoonAtmosphereModel.SunTransmittance(radius,x*0.001,y*0.001,z*0.001,toSun.x,toSun.y,toSun.z);
            double reference=EarthToMoonAtmosphereModel.Luminance(EarthToMoonAtmosphereModel.Transmittance(radius,radius,Math.Sin(IslandSunElevation*Math.PI/180)));
            var rgb=new Color((float)(EarthSunColor.r*t[0]/reference),(float)(EarthSunColor.g*t[1]/reference),(float)(EarthSunColor.b*t[2]/reference));
            float peak=Mathf.Max(rgb.r,Mathf.Max(rgb.g,rgb.b));
            if(peak<=1e-6f){color=Color.black;intensity=0;return;}
            color=rgb/peak;color.a=1;intensity=SunIntensity*peak;
        }
        /// <summary>月面上空2kmから200mまで、月面の環境光と影へ連続遷移する重みです。</summary>
        public static float MoonSurfaceWeight(double distanceMeters){
            if(!double.IsFinite(distanceMeters)){return 0;}
            float weight=Mathf.Clamp01((float)((2000-distanceMeters)/1800));
            return weight*weight*(3-2*weight);
        }

        // この Scene では Renderer の仮想シャドウマップ(OmniVirtualShadowsFeature)を使います(既定は無効。月面の硬い影の縁を細かく保つため)。
        private void OnEnable(){
            if(this.GetComponent<Omni.OmniVirtualShadowsSceneSwitch>()==null){this.gameObject.AddComponent<Omni.OmniVirtualShadowsSceneSwitch>();}
        }

        private void LateUpdate(){
            if(this.m_Director==null||this.m_Director.Definition==null||this.m_Sun==null){return;}
            double time=this.m_Director.Definition.MainTime(this.m_Director.TimeSeconds);
            this.m_Sun.transform.rotation=SunRotation(time);
            double radius=EarthToMoonMath.Length(EarthToMoonMath.Subtract(this.m_Director.CameraPose.LocalPosition,EarthToMoonMath.MoonCenter));
            float weight=MoonSurfaceWeight(Math.Abs(radius-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)));
            Color lunar=new Color(0.025f,0.025f,0.025f,1);
            Shader.SetGlobalFloat(SurfaceLunarLightingWeight,weight);
            L.Vector3 camera=this.m_Director.CameraPose.LocalPosition;
            EarthSunLight(EarthToMoonMath.Read(camera.X),EarthToMoonMath.Read(camera.Y),EarthToMoonMath.Read(camera.Z),-this.m_Sun.transform.forward,out Color earthColor,out float earthIntensity);
            this.m_Sun.color=Color.Lerp(earthColor,new Color(1,0.985f,0.96f),weight);
            this.m_Sun.intensity=Mathf.Lerp(earthIntensity,SunIntensity,weight);
            if(EarthToMoonAtmosphere.HasSkyAmbient){
                // 空から作った環境光。月面の一定の環境光へ重みで移します。
                var moonAmbient=new SphericalHarmonicsL2();moonAmbient.AddAmbientLight(lunar);
                RenderSettings.ambientMode=AmbientMode.Skybox;
                RenderSettings.ambientProbe=EarthToMoonAtmosphere.SkyAmbient*(1-weight)+moonAmbient*weight;
            }else{
                RenderSettings.ambientMode=AmbientMode.Flat;
                RenderSettings.ambientLight=Color.Lerp(this.m_EarthAmbient,lunar,weight);
            }
            // 月面の影は硬い影です(大気が無い)。縁の細かさは仮想シャドウマップ(OmniVirtualShadowsFeature)が受け持ちます。
            // 仮想シャドウマップが使えない環境では URP のカスケード影になり、縁が階段に見えます(2026-11-12)。
            if(weight>0.001f){this.m_Sun.shadows=LightShadows.Hard;}else{this.m_Sun.shadows=LightShadows.None;}
            this.m_Sun.shadowStrength=1;this.m_Sun.shadowBias=Mathf.Lerp(0.05f,0.02f,weight);
            this.m_Sun.shadowNormalBias=Mathf.Lerp(0.4f,0.2f,weight);this.m_Sun.shadowNearPlane=0.1f;
        }
    }
}
