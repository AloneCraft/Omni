using UnityEngine;
using UnityEngine.VFX;
using Omni.Earth.Demo;
using L=Omni.Logical;

namespace Omni.Earth2{
    /// <summary>
    /// 降水(雨)の VFX を、カメラの足元に追従させ、降水の強さ・風・経過時間を渡す(Docs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。
    /// 位置は Logical が正本: ホストの Logical の位置・姿勢を、カメラと同じ「緯度・経度・高度」から倍精度で作る(Unity の Transform は表示用)。
    /// 向きは、足元の鉛直が VFX の +Y(上)になる姿勢。雨粒の箱は、カメラの目の高さの中心に置く。
    /// 毎フレームの確保は無い(プロパティ名は番号に直して持つ)。降水の強さが 0、または雲の上(地面から <see cref="MaximumAltitudeMeters"/> より高い)なら止める。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Precipitation:MonoBehaviour{
        private static readonly int IntensityId=Shader.PropertyToID("Intensity");
        private static readonly int WindId=Shader.PropertyToID("Wind");
        private static readonly int TimeId=Shader.PropertyToID("Time");

        /// <summary>雨を降らせる、地面からの高さの上限(m)。これより上(雲の上)では止める。</summary>
        public const double MaximumAltitudeMeters=2500;

        [SerializeField] private VisualEffect effect;
        [SerializeField] private EarthOrbitCamera orbit;
        private float intensity;
        private Vector3 wind;
        private double elapsed;
        private L.Transform logical;

        /// <summary>降水の強さ(0〜1)。0 なら止める。</summary>
        public float Intensity{get=>this.intensity;set=>this.intensity=Mathf.Clamp01(value);}
        /// <summary>風(局所の水平の m/s。x = 東、z = 北)。</summary>
        public Vector3 Wind{get=>this.wind;set=>this.wind=value;}
        public VisualEffect Effect=>this.effect;
        public void Configure(VisualEffect visualEffect,EarthOrbitCamera camera){this.effect=visualEffect;this.orbit=camera;}

        private void OnEnable(){this.logical=this.GetComponent<L.Transform>();}

        private void LateUpdate(){this.Refresh(Time.deltaTime);}

        /// <summary>撮影の道具などが、カメラを動かした後に呼ぶ(編集中の画面では LateUpdate が毎フレームは呼ばれない)。</summary>
        public void Refresh(float deltaSeconds){
            if(this.effect==null){return;}
            if(this.orbit==null){this.orbit=FindAnyObjectByType<EarthOrbitCamera>();}
            if(this.orbit==null){return;}
            bool active=this.intensity>0.001f&&this.orbit.AltitudeMeters<=MaximumAltitudeMeters;
            if(this.effect.enabled!=active){this.effect.enabled=active;}
            if(!active){return;}
            this.elapsed+=deltaSeconds;
            this.Place();
            this.effect.SetFloat(IntensityId,this.intensity);
            this.effect.SetVector3(WindId,this.wind);
            // 経過時間は大きくなると float の精度が落ちるので、1 時間で巻き戻す(落ち方の周期より十分長い)。
            this.effect.SetFloat(TimeId,(float)(this.elapsed%3600.0));
        }

        // ホストを、カメラの足元(緯度・経度・高度)へ置き、鉛直を上にする。位置は倍精度で作って Logical へ書く。
        private void Place(){
            if(this.logical==null){this.logical=this.GetComponent<L.Transform>();}
            PlaceHost(this.logical,this.orbit);
        }

        /// <summary>局所の枠(雨・稲妻のホスト)を、カメラの足元(緯度・経度・高度)へ置き、鉛直を上、北を +Z にする。位置は倍精度で作って Logical へ書く。</summary>
        public static void PlaceHost(L.Transform logical,EarthOrbitCamera orbit){
            if(logical==null||orbit==null){return;}
            EarthOrbitCamera.ViewVectors(orbit.LatitudeDegrees,orbit.LongitudeDegrees,0,0,out EarthOrbitCamera.Vector3d outward,out EarthOrbitCamera.Vector3d forward,out EarthOrbitCamera.Vector3d up);
            double radius=Omni.Earth.EarthDefinition.RadiusMeters+orbit.HeightAboveSeaMeters;
            if(!L.Scalar.TryFromDouble(outward.X*radius,out L.Scalar px)||!L.Scalar.TryFromDouble(outward.Y*radius,out L.Scalar py)||!L.Scalar.TryFromDouble(outward.Z*radius,out L.Scalar pz)){return;}
            logical.LocalPosition=new L.Vector3(in px,in py,in pz);
            // +Y = 鉛直、+Z = 北(ViewVectors の水平の前。向き 0 度が北)
            var rotation=Quaternion.LookRotation(new Vector3((float)forward.X,(float)forward.Y,(float)forward.Z),new Vector3((float)outward.X,(float)outward.Y,(float)outward.Z));
            if(L.Quaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out L.Quaternion q)){logical.LocalRotation=q;}
            logical.SyncUnityTransform();
        }
    }
}
