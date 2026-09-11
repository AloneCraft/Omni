using UnityEngine;

namespace Omni.EarthToMoon{
    /// <summary>地表から宇宙までの空色を連続的に変える、Primitive向けの背景表現です。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonAtmosphere:MonoBehaviour{
        [SerializeField]private EarthToMoonDirector m_Director;
        [SerializeField]private Material m_Sky;
        private Material m_RuntimeSky,m_Previous;
        public void Configure(EarthToMoonDirector director,Material sky){this.m_Director=director;this.m_Sky=sky;}
        private void OnEnable(){if(Application.isPlaying&&this.m_Sky!=null){this.m_Previous=RenderSettings.skybox;this.m_RuntimeSky=new Material(this.m_Sky);RenderSettings.skybox=this.m_RuntimeSky;}}
        private void LateUpdate(){
            if(this.m_Director==null){return;}Material sky=this.m_RuntimeSky;if(sky==null){sky=this.m_Sky;}if(sky==null){return;}
            double altitude=this.m_Director.DistanceFromEarth-EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);
            sky.SetFloat("_Atmosphere",(float)System.Math.Exp(-System.Math.Max(0,altitude)/18000));
        }
        private void OnDisable(){if(this.m_RuntimeSky!=null){RenderSettings.skybox=this.m_Previous;Destroy(this.m_RuntimeSky);}}
    }
}
