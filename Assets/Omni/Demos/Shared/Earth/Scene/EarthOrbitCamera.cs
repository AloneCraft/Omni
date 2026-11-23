using System;
using UnityEngine;
using UnityEngine.InputSystem;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace Omni.Earth.Demo{
    /// <summary>
    /// 地球を見るカメラ。姿勢は「緯度・経度・高度・向き・俯角」で持ち、位置は倍精度で組み立てて Logical へ書く(Unity の Transform は表示用)。
    /// 高度は足元の地面(地表の高さの正本 <see cref="EarthSurfaceSetup.Heights"/>、または <see cref="EarthGroundSources.Active"/>。海は海面)からの高さ。向きは 0 度が北、90 度が東。俯角は 0 度が水平、−90 度が真下。
    /// 地表がまだ用意されていないときは、海面からの高さとして置く。
    /// Play 中: 左ドラッグで周回、右ドラッグで向きと俯角、ホイールで高度(対数)、数字キーで定点。
    /// Edit Mode でも値を変えると動く(自動化の撮影が使う)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthOrbitCamera:MonoBehaviour{
        /// <summary>高度の下限(目の高さ 1.7 m)と上限。</summary>
        public const double MinimumAltitudeMeters=1.7,MaximumAltitudeMeters=6.0e7;

        [SerializeField] private double latitudeDegrees=20,longitudeDegrees=0,altitudeMeters=2.0e7;
        [SerializeField] private double headingDegrees=0,pitchDegrees=-90;
        [SerializeField] private RadialCamera radial;

        private LogicalTransform logical;
        private EarthSurfaceSetup surface;

        /// <summary>最後に置いたときの、足元の地面の海面からの高さ(m)。</summary>
        public double GroundMeters{get;private set;}

        /// <summary>最後に置いたときの、カメラの海面からの高さ(m)。</summary>
        public double HeightAboveSeaMeters{get;private set;}

        // 飛行のときだけ使う、ならした地面の高さ(海面から m。NaN なら使わない)。足元の細かい凸凹に視点が追従して上下しないための基準。
        private double smoothGroundMeters=double.NaN;

        public double LatitudeDegrees=>this.latitudeDegrees;
        public double LongitudeDegrees=>this.longitudeDegrees;
        public double AltitudeMeters=>this.altitudeMeters;
        public double HeadingDegrees=>this.headingDegrees;
        public double PitchDegrees=>this.pitchDegrees;

        /// <summary>
        /// 定点(緯度、経度、高度 m、向き、俯角)。数字キー 1〜9。1〜5 は宇宙と雲、6〜9 はアルプス(地表へ降りる場所)の 10 km・1 km・森の 100 m・目の高さ。
        /// ホイールは 1 目盛りで高度 15% なので、宇宙から目の高さまで約 170 目盛りかかる。
        /// </summary>
        public static readonly double[][] Presets={
            new[]{20.0,0.0,2.0e7,0.0,-90.0},
            new[]{30.0,-90.0,4.0e5,0.0,-90.0},
            new[]{30.0,-90.0,4.0e5,0.0,-20.0},
            new[]{10.0,-60.0,2.0e4,0.0,-10.0},
            new[]{10.0,-60.0,1.0e4,0.0,-5.0},
            new[]{46.4,9.9,1.0e4,200.0,-15.0},
            new[]{46.4,9.9,1.0e3,200.0,-12.0},
            new[]{46.2,9.6,100.0,300.0,-20.0},
            new[]{46.42,9.86,1.7,200.0,-10.0},
        };

        public void Configure(RadialCamera radialCamera){this.radial=radialCamera;}

        /// <summary>姿勢を決めて、すぐに書く。</summary>
        public void SetPose(double latitude,double longitude,double altitude,double heading,double pitch){
            this.SetPose(latitude,longitude,altitude,heading,pitch,double.NaN);
        }

        /// <summary>
        /// 姿勢を決めて、すぐに書く。smoothGround(海面から m)を渡すと、地面から altitude の高さを、足元の凸凹ではなく、ならした地面から測る。
        /// 地面より下へは潜らない(ならした高さが地面より低い所は、足元の地面から測る)。地面に近づく(altitude が 2〜60 m)ほど、足元の地面へ寄せる(目の高さで地面に着くため)。
        /// </summary>
        public void SetPose(double latitude,double longitude,double altitude,double heading,double pitch,double smoothGround){
            this.smoothGroundMeters=smoothGround;
            this.latitudeDegrees=Math.Clamp(latitude,-89.9,89.9);
            this.longitudeDegrees=WrapDegrees(longitude);
            this.altitudeMeters=Math.Clamp(altitude,MinimumAltitudeMeters,MaximumAltitudeMeters);
            this.headingDegrees=WrapDegrees(heading);
            this.pitchDegrees=Math.Clamp(pitch,-90.0,89.0);
            this.Apply();
        }

        private static double WrapDegrees(double degrees){
            degrees%=360.0;
            if(degrees>180.0){degrees-=360.0;}
            if(degrees<-180.0){degrees+=360.0;}
            return degrees;
        }

        private void OnEnable(){this.Apply();}

        private void Update(){
            if(Application.isPlaying){this.ReadInput();}
            this.Apply();
        }

        private void ReadInput(){
            Keyboard keyboard=Keyboard.current;Mouse mouse=Mouse.current;
            if(keyboard!=null){
                for(int i=0;i<Presets.Length;i++){
                    if(keyboard[Key.Digit1+i].wasPressedThisFrame){double[] p=Presets[i];this.SetPose(p[0],p[1],p[2],p[3],p[4]);return;}
                }
            }
            if(mouse==null||EarthFlight.PointerOverBar){return;}
            Vector2 delta=mouse.delta.ReadValue();
            // 画面の 1 画素の動きが、地表の同じくらいの距離になるように、高度に比例させる。
            double degreesPerPixel=Math.Clamp(this.altitudeMeters/EarthDefinition.RadiusMeters,1.0e-4,1.0)*0.15;
            if(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f){this.smoothGroundMeters=double.NaN;}
            if(mouse.leftButton.isPressed){
                // 地面をつかんで引く: 画面の右へ引くとカメラは左へ、上へ引くと後ろへ。向き(heading)に合わせて回すので、どの向きでも画面の上下左右と動きが一致する。
                double heading=this.headingDegrees*Math.PI/180.0;
                double north=delta.x*Math.Sin(heading)-delta.y*Math.Cos(heading);
                double east=-delta.x*Math.Cos(heading)-delta.y*Math.Sin(heading);
                double cosLatitude=Math.Max(Math.Cos(this.latitudeDegrees*Math.PI/180.0),0.05);
                this.longitudeDegrees=WrapDegrees(this.longitudeDegrees+east*degreesPerPixel/cosLatitude);
                this.latitudeDegrees=Math.Clamp(this.latitudeDegrees+north*degreesPerPixel,-89.9,89.9);
            }
            if(mouse.rightButton.isPressed){
                this.headingDegrees=WrapDegrees(this.headingDegrees+delta.x*0.2);
                this.pitchDegrees=Math.Clamp(this.pitchDegrees+delta.y*0.2,-90.0,89.0);
            }
            float scroll=mouse.scroll.ReadValue().y;
            if(scroll!=0f){
                this.altitudeMeters=Math.Clamp(this.altitudeMeters*Math.Pow(1.15,-Math.Sign(scroll)),MinimumAltitudeMeters,MaximumAltitudeMeters);
            }
        }

        /// <summary>緯度・経度・向き・俯角から、外向きの方向と視線の前・上を求める(倍精度、地球の局所の軸)。</summary>
        public static void ViewVectors(double latitudeDegrees,double longitudeDegrees,double headingDegrees,double pitchDegrees,
            out Vector3d outward,out Vector3d forward,out Vector3d up){
            double latitude=latitudeDegrees*Math.PI/180.0,longitude=longitudeDegrees*Math.PI/180.0;
            double heading=headingDegrees*Math.PI/180.0,pitch=pitchDegrees*Math.PI/180.0;
            double cl=Math.Cos(latitude),sl=Math.Sin(latitude),co=Math.Cos(longitude),so=Math.Sin(longitude);
            outward=new Vector3d(cl*co,sl,cl*so);
            var east=new Vector3d(-so,0,co);
            var north=new Vector3d(-sl*co,cl,-sl*so);
            Vector3d level=north*Math.Cos(heading)+east*Math.Sin(heading);
            forward=level*Math.Cos(pitch)+outward*Math.Sin(pitch);
            up=outward*Math.Cos(pitch)-level*Math.Sin(pitch);
        }

        /// <summary>倍精度の 3 成分(このカメラの計算だけで使う)。</summary>
        public readonly struct Vector3d{
            public readonly double X,Y,Z;
            public Vector3d(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
            public static Vector3d operator+(Vector3d a,Vector3d b)=>new Vector3d(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
            public static Vector3d operator-(Vector3d a,Vector3d b)=>new Vector3d(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
            public static Vector3d operator*(Vector3d a,double s)=>new Vector3d(a.X*s,a.Y*s,a.Z*s);
        }

        // 足元の地面の、海面からの高さ(m)。地表のメッシュと同じ高さの正本を、全部の細かさ(間隔 0)で読む。海は 0。
        /// <summary>緯度・経度の下の地面の、海面からの高さ(m)。地表の高さがまだ無ければ NaN。</summary>
        public double GroundAtMeters(double latitudeDegrees,double longitudeDegrees){
            // 今の Earth の地表が見つかっておらず、別の地面(Earth2 の地表)が答えるときは、そちらに聞く(EarthGroundSources)。
            IEarthGroundSource active=EarthGroundSources.Active;
            if(this.surface==null&&active!=null){
                ViewVectors(latitudeDegrees,longitudeDegrees,0,0,out Vector3d direction,out _,out _);
                return active.GroundHeightMeters(direction.X,direction.Y,direction.Z);
            }
            if(this.surface==null){this.surface=FindAnyObjectByType<EarthSurfaceSetup>();}
            if(this.surface==null||this.surface.Heights==null){return double.NaN;}
            ViewVectors(latitudeDegrees,longitudeDegrees,0,0,out Vector3d outward,out _,out _);
            return this.Ground(outward);
        }

        private double Ground(Vector3d outward){
            IEarthGroundSource active=EarthGroundSources.Active;
            if(this.surface==null&&active!=null){
                double height=active.GroundHeightMeters(outward.X,outward.Y,outward.Z);
                return double.IsNaN(height)?0:Math.Max(0,height);
            }
            if(this.surface==null){this.surface=FindAnyObjectByType<EarthSurfaceSetup>();}
            var heights=this.surface!=null?this.surface.Heights:null;
            if(heights==null){return 0;}
            return Math.Max(0,heights.SampleHeightMeters(outward.X,outward.Y,outward.Z,0));
        }

        /// <summary>論理 near(m)。高度に比例させる(高い所でも低い所でも、画面に対して同じくらいの近さ)。</summary>
        public static double NearMeters(double altitudeMeters)=>Math.Max(0.05,altitudeMeters*0.01);

        private void Apply(){
            if(this.logical==null){this.logical=this.GetComponent<LogicalTransform>();}
            if(this.logical==null){return;}
            ViewVectors(this.latitudeDegrees,this.longitudeDegrees,this.headingDegrees,this.pitchDegrees,out Vector3d outward,out Vector3d forward,out Vector3d up);
            this.GroundMeters=this.Ground(outward);
            double lift=0;
            if(!double.IsNaN(this.smoothGroundMeters)){
                double t=Math.Clamp((this.altitudeMeters-2.0)/58.0,0.0,1.0);
                lift=Math.Max(0.0,this.smoothGroundMeters-this.GroundMeters)*(t*t*(3.0-2.0*t));
            }
            this.HeightAboveSeaMeters=this.GroundMeters+this.altitudeMeters+lift;
            Vector3d position=outward*(EarthDefinition.RadiusMeters+this.HeightAboveSeaMeters);
            if(!LogicalScalar.TryFromDouble(position.X,out LogicalScalar px)||!LogicalScalar.TryFromDouble(position.Y,out LogicalScalar py)||!LogicalScalar.TryFromDouble(position.Z,out LogicalScalar pz)){return;}
            this.logical.LocalPosition=new LogicalVector3(in px,in py,in pz);
            Quaternion rotation=Quaternion.LookRotation(new Vector3((float)forward.X,(float)forward.Y,(float)forward.Z),new Vector3((float)up.X,(float)up.Y,(float)up.Z));
            if(LogicalQuaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out LogicalQuaternion q)){this.logical.LocalRotation=q;}
            this.logical.SyncUnityTransform();
            if(this.radial!=null&&LogicalScalar.TryFromDouble(NearMeters(this.altitudeMeters),out LogicalScalar near)){this.radial.nearClip=near;}
        }
    }
}
