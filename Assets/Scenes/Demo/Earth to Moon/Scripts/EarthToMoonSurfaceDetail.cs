using System;
using UnityEngine;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonの512m試作面で、Logical表面距離に応じて合成法線を連続的に加えます。</summary>
    public sealed class EarthToMoonSurfaceDetail:MonoBehaviour{
        [SerializeField]private EarthToMoonDirector m_Director;
        [SerializeField]private MeshRenderer m_Surface;
        [SerializeField]private Material m_Sidecar;
        [SerializeField]private Light m_Sun;
        private Material m_Source;
        private Quaternion m_OriginalSun;
        private bool m_Started;
        private float m_SourceScale,m_SidecarScale,m_Weight=-1;
        public Material DrawingMaterial=>this.m_Sidecar;
        public void Configure(EarthToMoonDirector director,MeshRenderer surface,Material sidecar,Light sun){this.m_Director=director;this.m_Surface=surface;this.m_Sidecar=sidecar;this.m_Sun=sun;}
        private void Start(){
            if(this.m_Surface==null){return;}this.m_Started=true;this.m_Source=this.m_Surface.sharedMaterial;this.m_SourceScale=this.m_Source.GetFloat("_BumpScale");
            if(this.m_Sun!=null){this.m_OriginalSun=this.m_Sun.transform.rotation;}
            if(this.m_Sidecar!=null){this.m_SidecarScale=this.m_Sidecar.GetFloat("_BumpScale");}
            else{Debug.LogError("EarthToMoon SurfaceTrial: scene BRG material reference is missing.");}
        }
        private void LateUpdate(){
            if(this.m_Source==null||this.m_Director==null){return;}
            // 厳密な日時再現ではなく、月への接近に合わせた演出光。地球の乗り換え時刻は元の主光を保ちます。
            if(this.m_Sun!=null){float u=Mathf.Clamp01((float)((this.m_Director.Definition.MainTime(this.m_Director.TimeSeconds)-220)/45));u=u*u*(3-2*u);this.m_Sun.transform.rotation=Quaternion.Slerp(this.m_OriginalSun,Quaternion.Euler(30,35,0),u);}
            double radius=EarthToMoonMath.Length(EarthToMoonMath.Subtract(this.m_Director.CameraPose.LocalPosition,EarthToMoonMath.MoonCenter));
            double distance=Math.Abs(radius-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius));
            float weight=Mathf.Clamp01((float)((2000-distance)/1800));weight=weight*weight*(3-2*weight);
            if(Mathf.Abs(weight-this.m_Weight)<0.0001f){return;}this.m_Weight=weight;
            // Scene登録済みの同一Materialを保つ。生成sidecarにも同じ値を反映し、未登録cloneへ置換しません。
            this.m_Source.SetFloat("_BumpScale",weight);if(this.m_Sidecar!=null){this.m_Sidecar.SetFloat("_BumpScale",weight);}
        }
        private void OnDestroy(){if(!this.m_Started){return;}if(this.m_Source!=null){this.m_Source.SetFloat("_BumpScale",this.m_SourceScale);}if(this.m_Sidecar!=null){this.m_Sidecar.SetFloat("_BumpScale",this.m_SidecarScale);}if(this.m_Sun!=null){this.m_Sun.transform.rotation=this.m_OriginalSun;}}
    }
}
