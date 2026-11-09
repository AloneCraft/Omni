using UnityEngine;
using UnityEngine.VFX;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>SolarSystemの火星砂塵とSolarDustScale検証Sceneで使う局所粒子。位置差・逆回転・倍率除算をLogicalで完了してからVFXへ渡す。</summary>
    [RequireComponent(typeof(VisualEffect),typeof(L.Transform))]
    public sealed class SolarDustParticles:MonoBehaviour{
        public const int Capacity=2048;
        public const uint Seed=20261025;
        [SerializeField]private Camera m_Observer;
        [SerializeField,Range(0,1)]private float m_Opacity=0.035f;
        [SerializeField]private Vector3 m_LocalWind=new Vector3(0.006f,0,0.001f);
        private VisualEffect m_Effect;
        private L.Transform m_Pose;
        private bool m_Validated;
        public bool Ready{get;private set;}
        public string Failure{get;private set;}
        public Vector3 LocalObserver{get;private set;}
        public VisualEffect Effect=>this.m_Effect;
        public float Opacity{get=>this.m_Opacity;set=>this.m_Opacity=Mathf.Clamp01(value);}
        /// <summary>局所風速はVFX単位/秒。通常1単位=500mなので0.006は3m/s。濃さは粒子1枚あたりのalpha。</summary>
        public void Configure(Camera observer,float opacity,Vector3 localWind){this.m_Observer=observer;this.m_Opacity=Mathf.Clamp01(opacity);this.m_LocalWind=localWind;}
        private void OnEnable(){
            this.m_Effect=this.GetComponent<VisualEffect>();this.m_Pose=this.GetComponent<L.Transform>();
            this.m_Validated=false;this.Failure=null;
            this.m_Effect.resetSeedOnPlay=false;this.m_Effect.startSeed=Seed;
        }
        private void OnDisable(){this.Ready=false;}
        private void LateUpdate(){this.Apply();}
        /// <summary>撮影と実行時で共通のパラメーター送信。無効な資産・Logical姿勢は描かず理由を残す。</summary>
        public bool Apply(){
            this.Ready=false;
            if(this.m_Effect==null||this.m_Pose==null||this.m_Observer==null){return false;}
            if(!this.m_Validated){
                if(!SystemInfo.supportsComputeShaders||this.m_Effect.visualEffectAsset==null||
                   !this.m_Effect.HasVector3("Observer")||!this.m_Effect.HasVector3("Wind")||!this.m_Effect.HasFloat("Opacity")){
                    this.Failure="Dust VFX requires compute and Observer/Wind/Opacity properties";this.m_Effect.enabled=false;return false;
                }
                this.m_Validated=true;
            }
            if(!this.m_Pose.TryGetWorldTrs(out L.Position3 frame,out L.Quaternion rotation,out L.Vector3 scale)||
               !this.m_Observer.TryGetComponent(out L.Transform camera)||!camera.TryGetWorld(out L.Position3 observer,out _,out _)||
               !TryLocalObserver(frame,rotation,scale,observer,out Vector3 local)){
                this.Failure="Dust VFX Logical relative position unavailable";this.m_Effect.enabled=false;return false;
            }
            this.LocalObserver=local;this.m_Effect.enabled=true;
            this.m_Effect.SetVector3("Observer",local);this.m_Effect.SetVector3("Wind",this.m_LocalWind);
            this.m_Effect.SetFloat("Opacity",this.m_Opacity);this.Ready=true;this.Failure=null;return true;
        }
        /// <summary>原点移動と巨大化に共通の相対座標契約。ゼロ/負のscale、範囲外はfalse。float化はすべてのLogical演算の後。</summary>
        public static bool TryLocalObserver(L.Position3 frame,L.Quaternion rotation,L.Vector3 scale,L.Position3 observer,out Vector3 local){
            local=default;
            if(scale.X.IsZero||scale.Y.IsZero||scale.Z.IsZero||scale.X.IsNegative||scale.Y.IsNegative||scale.Z.IsNegative||
               !L.Position3.TryDifference(observer,frame,out L.Vector3 delta)||!L.Quaternion.TryConjugate(rotation,out L.Quaternion inverse)||
               !L.Quaternion.TryRotate(inverse,delta,out L.Vector3 rotated)||
               !L.Scalar.TryDivide(rotated.X,scale.X,out L.Scalar x)||!L.Scalar.TryDivide(rotated.Y,scale.Y,out L.Scalar y)||
               !L.Scalar.TryDivide(rotated.Z,scale.Z,out L.Scalar z)||!x.TryToFloat(out float fx)||!y.TryToFloat(out float fy)||!z.TryToFloat(out float fz))return false;
            local=new Vector3(fx,fy,fz);return true;
        }
    }
}
