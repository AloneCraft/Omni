using System;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonの月側照明演出。旧試作面が接続されている場合だけ法線の距離制御も行います。</summary>
    public sealed class EarthToMoonSurfaceDetail:MonoBehaviour{
        private static readonly int SurfaceLunarLightingWeight=Shader.PropertyToID("_SurfaceLunarLightingWeight");
        [SerializeField]private EarthToMoonDirector m_Director;
        [SerializeField]private MeshRenderer m_Surface;
        [SerializeField]private Material m_Sidecar;
        [SerializeField]private Light m_Sun;
        private Material m_Source;
        private Quaternion m_OriginalSun;
        private Color m_OriginalSunColor;
        private float m_OriginalSunIntensity;
        private AmbientMode m_OriginalAmbientMode;
        private Color m_OriginalAmbientSky,m_OriginalAmbientEquator,m_OriginalAmbientGround;
        private float m_OriginalAmbientIntensity;
        private float m_OriginalSurfaceLunarLightingWeight;
        private bool m_Started;
        private float m_SourceScale,m_SidecarScale,m_Weight=-1;
        public Material DrawingMaterial=>this.m_Sidecar;
        public void Configure(EarthToMoonDirector director,MeshRenderer surface,Material sidecar,Light sun){this.m_Director=director;this.m_Surface=surface;this.m_Sidecar=sidecar;this.m_Sun=sun;}
        private void Start(){
            this.m_Started=true;
            this.m_OriginalAmbientMode=RenderSettings.ambientMode;
            this.m_OriginalAmbientSky=RenderSettings.ambientSkyColor;
            this.m_OriginalAmbientEquator=RenderSettings.ambientEquatorColor;
            this.m_OriginalAmbientGround=RenderSettings.ambientGroundColor;
            this.m_OriginalAmbientIntensity=RenderSettings.ambientIntensity;
            this.m_OriginalSurfaceLunarLightingWeight=Shader.GetGlobalFloat(SurfaceLunarLightingWeight);
            if(this.m_Sun!=null){
                this.m_OriginalSun=this.m_Sun.transform.rotation;
                this.m_OriginalSunColor=this.m_Sun.color;
                this.m_OriginalSunIntensity=this.m_Sun.intensity;
            }
            if(this.m_Surface==null){return;}
            this.m_Source=this.m_Surface.sharedMaterial;this.m_SourceScale=this.m_Source.GetFloat("_BumpScale");
            if(this.m_Sidecar!=null){this.m_SidecarScale=this.m_Sidecar.GetFloat("_BumpScale");}
            else{SurfaceVerificationLog.Error("[EarthToMoonSurfaceDetail] legacy SurfaceTrial BRG material reference is missing.");}
        }
        private void LateUpdate(){
            if(this.m_Director==null){return;}
            // 厳密な日時再現ではなく、月への接近に合わせた演出光。地球の乗り換え時刻は元の主光を保ちます。
            float u=Mathf.Clamp01((float)((this.m_Director.Definition.MainTime(this.m_Director.TimeSeconds)-220)/45));
            u=u*u*(3-2*u);
            Quaternion journeySun=Quaternion.Slerp(this.m_OriginalSun,Quaternion.Euler(30,35,0),u);
            double radius=EarthToMoonMath.Length(EarthToMoonMath.Subtract(this.m_Director.CameraPose.LocalPosition,EarthToMoonMath.MoonCenter));
            double distance=Math.Abs(radius-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius));
            float weight=SurfaceLightingWeight(distance);
            this.ApplyMoonLighting(weight,journeySun);
            if(this.m_Source==null){return;}
            if(Mathf.Abs(weight-this.m_Weight)<0.0001f){return;}this.m_Weight=weight;
            // Scene登録済みの同一Materialを保つ。生成sidecarにも同じ値を反映し、未登録cloneへ置換しません。
            this.m_Source.SetFloat("_BumpScale",weight);if(this.m_Sidecar!=null){this.m_Sidecar.SetFloat("_BumpScale",weight);}
        }

        /// <summary>月面上空2kmから200mまで、環境光と低い太陽角へ連続遷移します。</summary>
        internal static float SurfaceLightingWeight(double distanceMeters){
            if(!double.IsFinite(distanceMeters)){return 0;}
            float weight=Mathf.Clamp01((float)((2000-distanceMeters)/1800));
            return weight*weight*(3-2*weight);
        }

        /// <summary>巨大座標のShadowCasterに依存せず、地形法線が読める月面照明へ遷移します。</summary>
        private void ApplyMoonLighting(float weight,Quaternion journeySun){
            weight=Mathf.Clamp01(weight);
            RenderSettings.ambientMode=weight>0?AmbientMode.Flat:this.m_OriginalAmbientMode;
            RenderSettings.ambientSkyColor=Color.Lerp(this.m_OriginalAmbientSky,new Color(0.025f,0.025f,0.025f,1),weight);
            RenderSettings.ambientEquatorColor=Color.Lerp(this.m_OriginalAmbientEquator,new Color(0.025f,0.025f,0.025f,1),weight);
            RenderSettings.ambientGroundColor=Color.Lerp(this.m_OriginalAmbientGround,new Color(0.025f,0.025f,0.025f,1),weight);
            RenderSettings.ambientIntensity=Mathf.Lerp(this.m_OriginalAmbientIntensity,1,weight);
            Shader.SetGlobalFloat(SurfaceLunarLightingWeight,weight);
            if(this.m_Sun==null){return;}
            this.m_Sun.transform.rotation=Quaternion.Slerp(journeySun,Quaternion.Euler(8,35,0),weight);
            this.m_Sun.color=Color.Lerp(this.m_OriginalSunColor,new Color(1,0.985f,0.96f,1),weight);
            this.m_Sun.intensity=Mathf.Lerp(this.m_OriginalSunIntensity,2.4f,weight);
        }

        private void OnDestroy(){
            if(!this.m_Started){return;}
            if(this.m_Source!=null){this.m_Source.SetFloat("_BumpScale",this.m_SourceScale);}
            if(this.m_Sidecar!=null){this.m_Sidecar.SetFloat("_BumpScale",this.m_SidecarScale);}
            RenderSettings.ambientMode=this.m_OriginalAmbientMode;
            RenderSettings.ambientSkyColor=this.m_OriginalAmbientSky;
            RenderSettings.ambientEquatorColor=this.m_OriginalAmbientEquator;
            RenderSettings.ambientGroundColor=this.m_OriginalAmbientGround;
            RenderSettings.ambientIntensity=this.m_OriginalAmbientIntensity;
            Shader.SetGlobalFloat(SurfaceLunarLightingWeight,this.m_OriginalSurfaceLunarLightingWeight);
            if(this.m_Sun!=null){
                this.m_Sun.transform.rotation=this.m_OriginalSun;
                this.m_Sun.color=this.m_OriginalSunColor;
                this.m_Sun.intensity=this.m_OriginalSunIntensity;
            }
        }
    }
}
