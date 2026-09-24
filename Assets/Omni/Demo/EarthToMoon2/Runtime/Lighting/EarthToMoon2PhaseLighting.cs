using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのDemo Directorに付く章ごとの太陽演出。
    /// 地球アンカー(面法線+Z)と月アンカー(面法線-Z)は向きが逆なので、一つの太陽で両方を良い角度に照らせません。
    /// 島では朝の高度35度、月面では高度12度(Apolloの着陸時と同程度)に置き、地球が画面外になる本編205〜235秒で切り替えます。
    /// これは意図的な非物理の演出です(Docs/Plans/EarthToMoon2Design.md)。
    /// Edit Modeでは実行せず、Scene保存値(Builderが0秒の状態を設定)を変更しません。
    /// </summary>
    public sealed class EarthToMoon2PhaseLighting:MonoBehaviour{
        private static readonly int SurfaceLunarLightingWeight=Shader.PropertyToID("_SurfaceLunarLightingWeight");
        /// <summary>太陽方向を地球側から月側へ切り替える本編時刻(秒)です。</summary>
        public const double SwitchStart=205,SwitchEnd=235;
        /// <summary>島での太陽高度・方位(度)。方位は東から北回りです。</summary>
        public const float IslandSunElevation=35,IslandSunAzimuth=12;
        /// <summary>月面での太陽高度・方位(度)。EarthToMoonと同じ値です。</summary>
        public const float MoonSunElevation=12,MoonSunAzimuth=35;
        [SerializeField]private EarthToMoon2Director m_Director;
        [SerializeField]private Light m_Sun;
        [SerializeField]private Color m_EarthAmbient=new Color(0.18f,0.2f,0.23f);

        /// <summary>Builderから参照を設定します。</summary>
        public void Configure(EarthToMoon2Director director,Light sun){this.m_Director=director;this.m_Sun=sun;}

        /// <summary>地球アンカー接平面(上=+Z、東=-X、北=+Y。EarthToMoon2RideModel.EarthGeographicと同じ向き)から太陽への方向を返します。</summary>
        public static Vector3 IslandToSun(){return ToSun(Vector3.forward,Vector3.left,Vector3.up,IslandSunElevation,IslandSunAzimuth);}
        /// <summary>月アンカー接平面(上=-Z)から太陽への方向を返します。EarthToMoonSurfaceDetail.MoonSurfaceSunRotationと同じ方向です。</summary>
        public static Vector3 MoonToSun(){return ToSun(Vector3.back,Vector3.right,Vector3.up,MoonSunElevation,MoonSunAzimuth);}
        private static Vector3 ToSun(Vector3 up,Vector3 east,Vector3 north,float elevation,float azimuth){
            float a=azimuth*Mathf.Deg2Rad,e=elevation*Mathf.Deg2Rad;
            Vector3 horizon=(east*Mathf.Cos(a)+north*Mathf.Sin(a)).normalized;
            return (up*Mathf.Sin(e)+horizon*Mathf.Cos(e)).normalized;
        }
        /// <summary>本編時刻(秒)の太陽回転。Directional Lightの前方は光の進む向き(太陽から離れる向き)です。</summary>
        public static Quaternion SunRotation(double mainTime){
            float u=(float)EarthToMoon2RideModel.Ease((mainTime-SwitchStart)/(SwitchEnd-SwitchStart));
            Quaternion earth=Quaternion.LookRotation(-IslandToSun(),Vector3.forward);
            Quaternion moon=Quaternion.LookRotation(-MoonToSun(),Vector3.back);
            return Quaternion.Slerp(earth,moon,u);
        }
        /// <summary>月面上空2kmから200mまで、月面の環境光と硬い影へ連続遷移する重みです。</summary>
        public static float MoonSurfaceWeight(double distanceMeters){
            if(!double.IsFinite(distanceMeters)){return 0;}
            float weight=Mathf.Clamp01((float)((2000-distanceMeters)/1800));
            return weight*weight*(3-2*weight);
        }

        private void LateUpdate(){
            if(this.m_Director==null||this.m_Director.Definition==null||this.m_Sun==null){return;}
            double time=this.m_Director.Definition.MainTime(this.m_Director.TimeSeconds);
            this.m_Sun.transform.rotation=SunRotation(time);
            double radius=EarthToMoon2Math.Length(EarthToMoon2Math.Subtract(this.m_Director.CameraPose.LocalPosition,EarthToMoon2Math.MoonCenter));
            float weight=MoonSurfaceWeight(Math.Abs(radius-EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius)));
            Color lunar=new Color(0.025f,0.025f,0.025f,1);
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=Color.Lerp(this.m_EarthAmbient,lunar,weight);
            Shader.SetGlobalFloat(SurfaceLunarLightingWeight,weight);
            this.m_Sun.color=Color.Lerp(new Color(1,0.96f,0.9f),new Color(1,0.985f,0.96f),weight);
            this.m_Sun.intensity=1.6f;
            if(weight>0.001f){this.m_Sun.shadows=LightShadows.Hard;}else{this.m_Sun.shadows=LightShadows.None;}
            this.m_Sun.shadowStrength=1;this.m_Sun.shadowBias=Mathf.Lerp(0.05f,0.02f,weight);
            this.m_Sun.shadowNormalBias=Mathf.Lerp(0.4f,0.2f,weight);this.m_Sun.shadowNearPlane=0.1f;
        }
    }
}
