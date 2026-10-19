using System;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.World;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace Omni.Moon{
    /// <summary>周回の経路の1点。緯度・経度・高度(地面からの高さ)・向き(北から東回りの角度)・俯角(水平から下向きが正)。時刻は経路の始まりからの秒。</summary>
    public readonly struct MoonWaypoint{
        public readonly string Name;
        public readonly double Seconds,LatitudeDegrees,LongitudeDegrees,AltitudeMeters,HeadingDegrees,PitchDegrees;

        public MoonWaypoint(string name,double seconds,double latitude,double longitude,double altitude,double heading,double pitch){
            this.Name=name;this.Seconds=seconds;this.LatitudeDegrees=latitude;this.LongitudeDegrees=longitude;this.AltitudeMeters=altitude;this.HeadingDegrees=heading;this.PitchDegrees=pitch;
        }
    }

    /// <summary>経路の内挿(Unity に依らない純粋な計算)。位置は緯度・経度の線形(経度と向きは短い回り)、高度は対数、時間は smoothstep。</summary>
    public static class MoonTourMath{
        public static double Smooth(double t){t=Math.Max(0,Math.Min(1,t));return t*t*(3-2*t);}

        /// <summary>角度 a から b への短い回りの差(−180〜180)。</summary>
        public static double ShortestDelta(double a,double b){
            double d=(b-a)%360.0;
            if(d>180){d-=360;}else if(d<-180){d+=360;}
            return d;
        }

        /// <summary>
        /// 時刻 seconds での内挿。index は seconds を含む区間の始まりの点の番号(経路の外は端の点)。
        /// </summary>
        public static MoonWaypoint Evaluate(MoonWaypoint[] route,double seconds,out int index){
            if(route==null||route.Length==0){throw new ArgumentException("The route is empty.",nameof(route));}
            if(seconds<=route[0].Seconds){index=0;return route[0];}
            int last=route.Length-1;
            if(seconds>=route[last].Seconds){index=last;return route[last];}
            int i=0;
            while(i<last-1&&seconds>=route[i+1].Seconds){i++;}
            index=i;
            MoonWaypoint a=route[i],b=route[i+1];
            double span=b.Seconds-a.Seconds;
            double t=span>0?Smooth((seconds-a.Seconds)/span):1;
            double lat=a.LatitudeDegrees+(b.LatitudeDegrees-a.LatitudeDegrees)*t;
            double lon=a.LongitudeDegrees+ShortestDelta(a.LongitudeDegrees,b.LongitudeDegrees)*t;
            double altitude=Math.Exp(Math.Log(Math.Max(1e-3,a.AltitudeMeters))*(1-t)+Math.Log(Math.Max(1e-3,b.AltitudeMeters))*t);
            double heading=a.HeadingDegrees+ShortestDelta(a.HeadingDegrees,b.HeadingDegrees)*t;
            double pitch=a.PitchDegrees+(b.PitchDegrees-a.PitchDegrees)*t;
            return new MoonWaypoint(a.Name,seconds,lat,lon,altitude,heading,pitch);
        }

        /// <summary>月の局所の単位方向(Y が北極、経度 0 が +X、東が +Z 方向へ増える)。</summary>
        public static double3 Direction(double latitudeDegrees,double longitudeDegrees){
            double lat=latitudeDegrees*Math.PI/180.0,lon=longitudeDegrees*Math.PI/180.0;
            return new double3(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon));
        }

        /// <summary>地面の点 n(単位方向)での局所の座標系: 東・北。極では東を +Z、北を −X として退化を避ける。</summary>
        public static void LocalFrame(double3 n,out double3 east,out double3 north){
            double3 up=new double3(0,1,0);
            double3 e=math.cross(up,n);
            double length=math.length(e);
            east=length>1e-9?e/length:new double3(0,0,1);
            north=math.normalize(math.cross(n,east));
        }

        /// <summary>視線の前方と、上(視線が真下に近いときは進行方向の水平)。</summary>
        public static void ViewVectors(double3 n,double headingDegrees,double pitchDegrees,out double3 forward,out double3 up){
            LocalFrame(n,out double3 east,out double3 north);
            double h=headingDegrees*Math.PI/180.0,p=pitchDegrees*Math.PI/180.0;
            double3 horizontal=north*Math.Cos(h)+east*Math.Sin(h);
            forward=horizontal*Math.Cos(p)-n*Math.Sin(p);
            up=Math.Abs(pitchDegrees)>85.0?horizontal:n;
        }
    }

    /// <summary>
    /// 月を、距離と角度を変えながら周回する台本のカメラ。経路(<see cref="Route"/>)を時刻で内挿して、カメラの Logical の位置と向きを毎フレーム書く。
    /// 地面に近い区間(<see cref="GroundSamplingAltitudeMeters"/> 未満)は、地形の高さ(ストリーミングで届いたデータ+増幅)を足して、高度を地面から測る。
    /// 地形の高さが届いていない(NaN)間は、時刻を進めずに待つ(偽の高さで地面を作らない)。低い区間でどの Cell が描かれているかは、ストリーミングが決める。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MoonOrbitTour:MonoBehaviour{
        /// <summary>地形の高さを足す、地面からの高度の上限(m)。これより高い所は球の上の高度。</summary>
        public const double GroundSamplingAltitudeMeters=300000;
        /// <summary>経路の速さ(1 = 台本どおり)。</summary>
        [SerializeField,Min(0.05f)] private float speed=1f;
        [SerializeField] private bool loop=true;
        [SerializeField] private MoonStreamingSetup setup;
        [SerializeField] private RadialCamera radial;
        [SerializeField] private Camera unityCamera;

        private LogicalTransform logical;
        private double elapsed;
        private double groundHeight;
        private double lastWaitReportTime;

        /// <summary>周回の経路。高度は地面から(低い区間)または月の平均半径から(高い区間)。</summary>
        public static readonly MoonWaypoint[] Route={
            new MoonWaypoint("Global view",0,15,0,5.0e6,0,90),
            new MoonWaypoint("High orbit",16,20,90,3.0e6,0,78),
            new MoonWaypoint("Oblique pass",34,-30,160,8.0e5,45,60),
            new MoonWaypoint("South pole",52,-80,-170,2.0e5,90,48),
            new MoonWaypoint("Tycho approach",70,-43.0,-11.0,3.0e4,20,40),
            new MoonWaypoint("Descent",88,-43.3,-11.4,2.0e3,20,25),
            new MoonWaypoint("Low flight",104,-43.3,-11.4,30,20,10),
            new MoonWaypoint("Ground",118,-43.28,-11.38,2.0,20,6),
            new MoonWaypoint("Climb",138,0.67,23.47,5.0e3,45,45),
            new MoonWaypoint("Far orbit",158,60,120,1.5e6,0,70),
            new MoonWaypoint("Global view",178,10,200,5.0e6,0,90),
        };

        public static double Duration=>Route[Route.Length-1].Seconds;

        public bool Paused{get;set;}
        /// <summary>検査用: 設定すると、経路の代わりにこの姿勢に固定する(時刻に依らない)。null で経路に戻る。</summary>
        public MoonWaypoint? ManualPose{get;set;}
        public float Speed{get=>this.speed;set=>this.speed=Mathf.Max(0.05f,value);}
        public double Elapsed=>this.elapsed;
        public string PhaseName{get;private set;}="";
        public int PhaseIndex{get;private set;}
        public double AltitudeMeters{get;private set;}
        public double LatitudeDegrees{get;private set;}
        public double LongitudeDegrees{get;private set;}
        /// <summary>地形の高さが届くのを待っている間は true(時刻を進めていない)。</summary>
        public bool WaitingForTerrain{get;private set;}
        public double WaitedSeconds{get;private set;}

        public void Configure(MoonStreamingSetup streamingSetup,RadialCamera radialCamera,Camera camera){
            this.setup=streamingSetup;this.radial=radialCamera;this.unityCamera=camera;
        }

        public void Restart(){this.elapsed=0;this.WaitedSeconds=0;}

        /// <summary>経路の時刻 seconds へ移る(検査・撮影用)。以後の Update は <see cref="Paused"/> でなければそこから進む。</summary>
        public void Seek(double seconds){this.elapsed=Math.Max(0,Math.Min(Duration,seconds));}

        private void Awake(){
            this.logical=this.GetComponent<LogicalTransform>();
            if(this.radial==null){this.radial=this.GetComponent<RadialCamera>();}
            if(this.unityCamera==null){this.unityCamera=this.GetComponent<Camera>();}
        }

        private void Start(){
            // 保存時の初期姿勢を、経路の始めに合わせる。
            this.Apply(0);
        }

        private void Update(){
            if(!Application.isPlaying){return;}
            double dt=Time.unscaledDeltaTime;
            this.WaitingForTerrain=false;
            MoonWaypoint upcoming=this.ManualPose??MoonTourMath.Evaluate(Route,this.elapsed,out _);
            // 一時停止中も、いまの点の地形の高さを調べ続ける(届いたら地面に合わせる)。
            bool terrainReady=upcoming.AltitudeMeters>=GroundSamplingAltitudeMeters||this.TryGround(upcoming);
            if(!terrainReady){
                // 地形の高さが届くまで、時刻を進めずに待つ。
                this.WaitingForTerrain=true;
                if(!this.Paused){this.WaitedSeconds+=dt;}
            }else if(!this.Paused){
                this.elapsed+=dt*this.speed;
                if(this.elapsed>Duration){this.elapsed=this.loop?this.elapsed-Duration:Duration;}
            }
            this.Apply(this.elapsed);
        }

        // 経路の点の下の、地形の高さ(m)。届いていなければ false。
        private bool TryGround(MoonWaypoint point){
            if(this.setup==null||this.setup.Terrain==null||!this.setup.Initialized){this.groundHeight=0;return true;}
            double3 n=MoonTourMath.Direction(point.LatitudeDegrees,point.LongitudeDegrees);
            if(!LogicalScalar.TryFromDouble(n.x*MoonDefinition.RadiusMeters,out LogicalScalar x)||!LogicalScalar.TryFromDouble(n.y*MoonDefinition.RadiusMeters,out LogicalScalar y)||
                !LogicalScalar.TryFromDouble(n.z*MoonDefinition.RadiusMeters,out LogicalScalar z)){return false;}
            var surface=new LogicalVector3(in x,in y,in z);
            if(!this.setup.Terrain.TrySampleHeight(in surface,out double height)){return false;}
            this.groundHeight=height;
            return true;
        }

        private void Apply(double seconds){
            if(this.logical==null){this.logical=this.GetComponent<LogicalTransform>();}
            if(this.logical==null){return;}
            int index=0;
            MoonWaypoint now=this.ManualPose??MoonTourMath.Evaluate(Route,seconds,out index);
            this.PhaseIndex=index;this.PhaseName=now.Name;
            double ground=0;
            if(now.AltitudeMeters<GroundSamplingAltitudeMeters&&this.setup!=null&&this.setup.Initialized){
                // 届いていない間は、最後に得た高さのまま(時刻は Update が止めている)。
                this.TryGround(now);
                ground=this.groundHeight;
            }
            double3 n=MoonTourMath.Direction(now.LatitudeDegrees,now.LongitudeDegrees);
            double distance=MoonDefinition.RadiusMeters+ground+now.AltitudeMeters;
            double3 position=n*distance;
            this.LatitudeDegrees=now.LatitudeDegrees;this.LongitudeDegrees=now.LongitudeDegrees;this.AltitudeMeters=now.AltitudeMeters;
            MoonTourMath.ViewVectors(n,now.HeadingDegrees,now.PitchDegrees,out double3 forward,out double3 up);
            if(!LogicalScalar.TryFromDouble(position.x,out LogicalScalar px)||!LogicalScalar.TryFromDouble(position.y,out LogicalScalar py)||!LogicalScalar.TryFromDouble(position.z,out LogicalScalar pz)){return;}
            this.logical.LocalPosition=new LogicalVector3(in px,in py,in pz);
            Quaternion rotation=Quaternion.LookRotation(new Vector3((float)forward.x,(float)forward.y,(float)forward.z),new Vector3((float)up.x,(float)up.y,(float)up.z));
            if(LogicalQuaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out LogicalQuaternion q)){this.logical.LocalRotation=q;}
            this.logical.SyncUnityTransform();
            // 論理 near は高度に比例させる(地面すれすれでも、高い所でも、画面に対して同じくらいの近さ)。
            if(this.radial!=null&&LogicalScalar.TryFromDouble(Math.Max(0.05,now.AltitudeMeters*0.01),out LogicalScalar near)){this.radial.nearClip=near;}
        }
    }
}
