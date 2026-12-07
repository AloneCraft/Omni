using UnityEngine;
using UnityEngine.VFX;
using Omni.Earth.Demo;
using L=Omni.Logical;

namespace Omni.Earth2{
    /// <summary>
    /// 降水(雨)の VFX を、カメラの足元に追従させ、降水の強さ・風・経過時間を渡す(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。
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
        private static readonly int OffsetId=Shader.PropertyToID("Offset");
        private static readonly int CameraVelocityId=Shader.PropertyToID("CameraVelocity");
        private Vector3 offset,cameraVelocity;
        private EarthOrbitCamera.Vector3d previous;
        private bool hasPrevious;
        /// <summary>カメラの速さ(局所の東・上・北、m/s)。雨粒の筋の向きに使う。</summary>
        public Vector3 CameraVelocity=>this.cameraVelocity;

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
            this.Track(deltaSeconds);
            this.effect.SetFloat(IntensityId,this.intensity);
            this.effect.SetVector3(WindId,this.wind);
            this.effect.SetVector3(OffsetId,this.offset);
            this.effect.SetVector3(CameraVelocityId,this.cameraVelocity);
            // 経過時間は大きくなると float の精度が落ちるので、1 時間で巻き戻す(落ち方の周期より十分長い)。
            this.effect.SetFloat(TimeId,(float)(this.elapsed%3600.0));
        }

        /// <summary>雨粒の箱の水平の半分の幅と高さ(m)。VFX の Radius・Height の既定値と同じ。カメラの動いた量は、この大きさで巻き戻す。</summary>
        public const double BoxRadiusMeters=30.0,BoxHeightMeters=30.0;
        /// <summary>1 フレームでこれより大きく動いたら、飛び移った(Seek や姿勢の切り替え)とみなし、速さを 0 にする。</summary>
        public const double TeleportMeters=2000.0;

        // カメラの、前のフレームからの動き(局所の東・上・北、m)を足して、雨粒をずらす量と、カメラの速さを求める。
        // 雨粒は地面に固定されて見える(箱はカメラと一緒に動き、粒はその逆へずれて箱の中へ巻き戻る)。
        private void Track(float deltaSeconds){
            EarthOrbitCamera.ViewVectors(this.orbit.LatitudeDegrees,this.orbit.LongitudeDegrees,0,0,out EarthOrbitCamera.Vector3d outward,out EarthOrbitCamera.Vector3d north,out _);
            double radius=Omni.Earth.EarthDefinition.RadiusMeters+this.orbit.HeightAboveSeaMeters;
            EarthOrbitCamera.Vector3d position=outward*radius;
            if(!this.hasPrevious){this.previous=position;this.hasPrevious=true;this.cameraVelocity=Vector3.zero;return;}
            EarthOrbitCamera.Vector3d d=position-this.previous;
            this.previous=position;
            // 東 = 外向き × 北(PlaceHost の枠の +X。LookRotation の右 = 上 × 前)
            var east=new EarthOrbitCamera.Vector3d(outward.Y*north.Z-outward.Z*north.Y,outward.Z*north.X-outward.X*north.Z,outward.X*north.Y-outward.Y*north.X);
            Vector3 step=StepInFrame(d,east,outward,north);
            if(step.magnitude>TeleportMeters||deltaSeconds<=1e-5f){this.cameraVelocity=Vector3.zero;return;}
            this.offset=WrapOffset(this.offset+step);
            this.cameraVelocity=step/deltaSeconds;
        }

        private static Vector3 StepInFrame(EarthOrbitCamera.Vector3d d,EarthOrbitCamera.Vector3d east,EarthOrbitCamera.Vector3d up,EarthOrbitCamera.Vector3d north){
            return new Vector3((float)(d.X*east.X+d.Y*east.Y+d.Z*east.Z),(float)(d.X*up.X+d.Y*up.Y+d.Z*up.Z),(float)(d.X*north.X+d.Y*north.Y+d.Z*north.Z));
        }

        /// <summary>雨粒をずらす量を、箱の大きさ(水平 2 × <see cref="BoxRadiusMeters"/>、高さ <see cref="BoxHeightMeters"/>)で巻き戻す(float の精度が落ちないように)。</summary>
        public static Vector3 WrapOffset(Vector3 o){
            float span=(float)(2.0*BoxRadiusMeters),height=(float)BoxHeightMeters;
            return new Vector3(o.x-span*Mathf.Floor(o.x/span),o.y-height*Mathf.Floor(o.y/height),o.z-span*Mathf.Floor(o.z/span));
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
