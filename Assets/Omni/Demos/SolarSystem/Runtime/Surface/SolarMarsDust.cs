using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.VFX;
using L=Omni.Logical;

namespace Omni.SolarSystem.Surface{
    /// <summary>SolarSystem.unityのSolarSystem Surfaceに付く火星専用砂塵。SolarMarsDustAuthoringが増分配線し、実行時だけLogicalWorld直下へ1個のVFXを作る。</summary>
    [DefaultExecutionOrder(-90)]
    public sealed class SolarMarsDust:MonoBehaviour{
        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private SolarSurfaceController m_Surface;
        [SerializeField]private VisualEffectAsset m_Asset;
        [SerializeField]private string m_MetersPerUnit="500";
        [SerializeField,Range(0,0.2f)]private float m_Opacity=0.035f;
        [SerializeField]private Vector3 m_LocalWind=new Vector3(0.006f,0,0.001f);
        private GameObject m_Rig;
        private L.Transform m_Pose;
        private SolarDustParticles m_Particles;
        private Double3 m_Anchor;
        private double m_Ground;
        private bool m_Anchored;
        public bool Active=>this.m_Rig!=null&&this.m_Rig.activeSelf;
        public SolarDustParticles Particles=>this.m_Particles;
        /// <summary>既存SolarSystemだけへ資産と同Sceneの参照を配線する。Scene全体の再生成は不要。</summary>
        public void Configure(SolarSystemDirector director,SolarSurfaceController surface,VisualEffectAsset asset){this.m_Director=director;this.m_Surface=surface;this.m_Asset=asset;}
        private void OnDisable(){if(this.m_Rig!=null){Destroy(this.m_Rig);}this.m_Rig=null;this.m_Anchored=false;}
        private void Update(){
            if(!Application.isPlaying||this.m_Director==null||!this.m_Director.Started||this.m_Surface==null||this.m_Asset==null)return;
            if(!this.m_Surface.IsSurfaceBody(SolarBody.Mars)||this.m_Director.CompareActive){this.Hide();return;}
            Double3 offset=SolarSystemMath.Difference(this.m_Director.CameraController.Position,this.m_Director.Position(SolarBody.Mars));
            Double3 local=this.m_Director.BodyToWorld(SolarBody.Mars).Transposed*offset;
            if(!this.m_Surface.TryGroundRadius(SolarBody.Mars,local.Normalized,out double ground)){this.Hide();return;}
            double altitude=local.Length-ground;
            if(altitude>10000){this.Hide();return;}
            if(!this.m_Anchored){this.m_Anchor=local.Normalized;this.m_Ground=ground;this.m_Anchored=true;}
            if(this.m_Rig==null){this.CreateRig();}
            // 天体のmeshは直径で拡大しているので、その子には置かない。中心位置と回転を同じ暦から組み立てる。
            Matrix3 frame=this.m_Director.BodyToWorld(SolarBody.Mars);
            Double3 north=new Double3(0,1,0),east=Double3.Cross(north,this.m_Anchor);
            if(east.Length<1e-6){east=new Double3(1,0,0);}else{east=east.Normalized;}
            Double3 up=frame*this.m_Anchor,forward=frame*Double3.Cross(east,this.m_Anchor).Normalized;
            this.m_Pose.LocalPosition=SolarSystemMath.Add(this.m_Director.Position(SolarBody.Mars),SolarSystemMath.Vector(frame*(this.m_Anchor*this.m_Ground)));
            this.m_Pose.LocalRotation=SolarSystemMath.Rotation(Quaternion.LookRotation(SolarSystemMath.ToVector3(forward),SolarSystemMath.ToVector3(up)));
            this.m_Pose.SyncUnityTransform();
            this.m_Rig.SetActive(true);
            // 地表近傍だけ。10000mで作成してもopacity=0なので突然見えない。カメラへアンカーを貼り付けない。
            float proximity=(float)(1-SolarSystemMath.SmoothStep((altitude-100)/2900));
            this.m_Particles.Opacity=this.m_Opacity*proximity;
        }
        private void Hide(){if(this.m_Rig!=null){this.m_Rig.SetActive(false);}this.m_Anchored=false;}
        private void CreateRig(){
            if(!L.Scalar.TryParse(this.m_MetersPerUnit,out L.Scalar scale)||scale.IsZero||scale.IsNegative){throw new InvalidOperationException("Mars dust metres per unit must be positive Logical scalar");}
            this.m_Rig=new GameObject("Mars dust - local VFX");this.m_Rig.SetActive(false);
            this.m_Rig.transform.SetParent(this.m_Director.CameraPose.transform.parent,false);
            this.m_Pose=this.m_Rig.AddComponent<L.Transform>();this.m_Pose.LocalScale=new L.Vector3(scale,scale,scale);
            var effect=this.m_Rig.AddComponent<VisualEffect>();effect.visualEffectAsset=this.m_Asset;
            this.m_Particles=this.m_Rig.AddComponent<SolarDustParticles>();this.m_Particles.Configure(this.m_Director.RenderCamera,0,this.m_LocalWind);
        }
    }
}
