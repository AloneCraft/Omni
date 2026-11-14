using System;
using Omni.Sequencer.Path;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering.Universal;
using UnityEngine.Timeline;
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
            if(!(span>0)){return new MoonWaypoint(a.Name,seconds,b.LatitudeDegrees,b.LongitudeDegrees,b.AltitudeMeters,b.HeadingDegrees,b.PitchDegrees);}
            double u=(seconds-a.Seconds)/span;
            // 経由点ごとに smoothstep をかけると、速度がすべての経由点で 0 になり、止まっては動き出す(経由点の位置の見かけの動きが、前後 2〜5 秒の 2〜10%)。
            // 速度が経由点で連続する単調な 3 次エルミート補間(Fritsch–Carlson。経由点の値は変えず、行き過ぎない)にする。経度・向きは短い回りで連続させた値、高度は対数。
            double lat=Channel(route,i,u,Kind.Latitude);
            // 経度・向きは、区間の始めの点の表し方のまま(累積した値の差を足す。360° の倍数がずれて、経由点の値と違う表記にならない)。
            double lon=a.LongitudeDegrees+(Channel(route,i,u,Kind.Longitude)-ChannelValue(route,i,Kind.Longitude));
            double altitude=Math.Exp(Channel(route,i,u,Kind.LogAltitude));
            double heading=a.HeadingDegrees+(Channel(route,i,u,Kind.Heading)-ChannelValue(route,i,Kind.Heading));
            double pitch=Channel(route,i,u,Kind.Pitch);
            return new MoonWaypoint(a.Name,seconds,lat,lon,altitude,heading,pitch);
        }

        private enum Kind{Latitude,Longitude,LogAltitude,Heading,Pitch}

        // 経由点 k の、チャンネルの値(経度・向きは経路の始めからの短い回りの累積で、360° の跳びが無い)。
        private static double ChannelValue(MoonWaypoint[] route,int k,Kind kind){
            switch(kind){
                case Kind.Latitude:return route[k].LatitudeDegrees;
                case Kind.LogAltitude:return Math.Log(Math.Max(1e-3,route[k].AltitudeMeters));
                case Kind.Pitch:return route[k].PitchDegrees;
            }
            bool longitude=kind==Kind.Longitude;
            double value=longitude?route[0].LongitudeDegrees:route[0].HeadingDegrees;
            for(int j=1;j<=k;j++){
                value+=longitude?ShortestDelta(route[j-1].LongitudeDegrees,route[j].LongitudeDegrees):ShortestDelta(route[j-1].HeadingDegrees,route[j].HeadingDegrees);
            }
            return value;
        }

        // 区間 i の u(0〜1)での値。経由点 i・i+1 の接線は、隣の区間の傾きから求める(符号が変わる・片方が 0 なら 0。経路の端も 0)。
        private static double Channel(MoonWaypoint[] route,int i,double u,Kind kind){
            int last=route.Length-1;
            double y0=ChannelValue(route,i,kind),y1=ChannelValue(route,i+1,kind);
            double h=route[i+1].Seconds-route[i].Seconds;
            double m0=0,m1=0;
            if(i>0){m0=Tangent(ChannelValue(route,i-1,kind),y0,y1,route[i].Seconds-route[i-1].Seconds,h);}
            if(i+1<last){m1=Tangent(y0,y1,ChannelValue(route,i+2,kind),h,route[i+2].Seconds-route[i+1].Seconds);}
            double u2=u*u,u3=u2*u;
            return (2*u3-3*u2+1)*y0+(u3-2*u2+u)*h*m0+(-2*u3+3*u2)*y1+(u3-u2)*h*m1;
        }

        // 経由点の接線(単調な 3 次エルミート補間。間隔が不均一な Fritsch–Carlson の重みつき調和平均)。hPrevious・hNext は前後の区間の長さ。
        private static double Tangent(double previous,double current,double next,double hPrevious,double hNext){
            if(!(hPrevious>0)||!(hNext>0)){return 0;}
            double dPrevious=(current-previous)/hPrevious,dNext=(next-current)/hNext;
            if(dPrevious*dNext<=0){return 0;}
            double w1=2*hNext+hPrevious,w2=hNext+2*hPrevious;
            return (w1+w2)/(w1/dPrevious+w2/dNext);
        }

        /// <summary>
        /// 地面からの高度 altitudeMeters の目の真下で、1 quad の画面上の大きさが targetPixels 以下になる階層(最大 maximumLevel)。
        /// quad の弧長は R·(π/2)·2^-L/64、1 画素の地上の大きさは 距離 ÷ projectionScale(画面の高さ ÷ 2tan(視野角 ÷ 2))。
        /// </summary>
        public static int TargetLevel(double altitudeMeters,double targetPixels,double projectionScale,int maximumLevel){
            if(!(altitudeMeters>0)||!(projectionScale>0)||!(targetPixels>0)){return maximumLevel;}
            double quadMeters=targetPixels*altitudeMeters/projectionScale;
            double level=Math.Ceiling(Math.Log(MoonDefinition.QuadArcMeters(0)/quadMeters,2.0));
            return (int)Math.Max(0,Math.Min(maximumLevel,level));
        }

        /// <summary>
        /// 周回を進める速さの倍率(0〜1)。細かい Cell が目標の階層に追いつくまで遅くする(止めない: 追いつかなくても先へ進む。待ちで固まらない)。
        /// lag = 目標の階層 − 今選んでいる最深の階層。1 以下は追いついたとみなして 1(選択には 1 段ぶんのヒステリシスがある)、2〜3 は 0.4、それ以上遅れたら 0.15。
        /// </summary>
        public static double PaceRate(int lag){
            if(lag<=1){return 1.0;}
            if(lag<=3){return 0.4;}
            return 0.15;
        }

        /// <summary>経路が seconds の少し先(lookAheadSeconds)で、いまより低くなる(下降している)か。同じ高さ・上昇は false。</summary>
        public static bool IsDescending(MoonWaypoint[] route,double seconds,double lookAheadSeconds){
            double now=Evaluate(route,seconds,out _).AltitudeMeters;
            double ahead=Evaluate(route,seconds+lookAheadSeconds,out _).AltitudeMeters;
            return ahead<now*0.999;
        }

        /// <summary>
        /// 進みの倍率を、目標へ時定数 tauSeconds でなだらかに近づける(指数)。目標が frame ごとに 1・0.4・0.15 と入れ替わっても、カメラの速さが跳ばない。
        /// deltaSeconds が 0 なら変わらない。目標を越えない。
        /// </summary>
        public static double SmoothPace(double current,double target,double deltaSeconds,double tauSeconds){
            double blend=1.0-Math.Exp(-Math.Max(deltaSeconds,0.0)/Math.Max(tauSeconds,1e-6));
            return current+(target-current)*blend;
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

        /// <summary>
        /// 視線 eye+forward·t が、半径 radius の球に最初に当たる t(球の外から)。当たらない(空・地平線の先)なら false。
        /// </summary>
        public static bool RaySphere(double3 eye,double3 forward,double radius,out double distance){
            distance=0;
            double b=math.dot(eye,forward),c=math.dot(eye,eye)-radius*radius;
            double discriminant=b*b-c;
            if(discriminant<0){return false;}
            double t=-b-Math.Sqrt(discriminant);
            if(t<0){return false;}
            distance=t;
            return true;
        }

        /// <summary>
        /// 視線 eye+forward·t が、地形(球の半径 radius + groundHeight(単位方向))に最初に当たる t(m)。球トレース: 視線の地面からの余裕(高さ − 地形)の 0.8 倍ずつ進める。
        /// groundHeight が false(高さが届いていない)なら false。maxDistance まで当たらなければ false(空・地平線の先)。
        /// </summary>
        public static bool TraceGround(double3 eye,double3 forward,double radius,GroundHeight groundHeight,double maxDistance,out double distance){
            distance=0;
            double t=0,previousT=0,previousClearance=double.NaN;
            for(int i=0;i<400;i++){
                double3 p=eye+forward*t;
                double r=math.length(p);
                if(!groundHeight(p/r,out double height)){return false;}
                double clearance=r-radius-height;
                if(clearance<=Math.Max(1e-6,t*1e-4)){
                    // 浅い視線では、余裕が小さくても距離の誤差は 余裕 ÷ sin(視線の角度) に拡大される。直前の点との間の傾きで、ゼロになる所まで延ばす。
                    if(!double.IsNaN(previousClearance)&&previousClearance>clearance&&clearance>0){t+=clearance*(t-previousT)/(previousClearance-clearance);}
                    distance=t;
                    return true;
                }
                previousT=t;previousClearance=clearance;
                t+=Math.Max(clearance*0.8,1e-6);
                if(t>maxDistance){return false;}
            }
            return false;
        }

        /// <summary>単位方向 direction の地形の高さ(m、球の半径からの差)。届いていなければ false。</summary>
        public delegate bool GroundHeight(double3 direction,out double height);

        /// <summary>周回の視点で、画面の上端から地平線までに必ず空けておく角度(度)。縦の画角 55 度の約 2 割。</summary>
        public const double SkyBandDegrees=10;

        /// <summary>
        /// 地平線(半径 groundRadius の球の、目から見た縁)が、画面の上端より skyDegrees 以上下に来る、ピッチ(度、正が下向き)の上限。
        /// 上限より下を向くと、画面が地面だけで埋まる。目が球の内側(地面の下)にあるときは、地平線を水平とみなす。
        /// </summary>
        public static double HorizonPitchLimitDegrees(double eyeDistance,double groundRadius,double verticalFovDegrees,double skyDegrees){
            double ratio=eyeDistance>groundRadius&&groundRadius>0?groundRadius/eyeDistance:1.0;
            double dip=Math.Acos(Math.Min(1.0,ratio))*180.0/Math.PI;
            return dip+verticalFovDegrees*0.5-skyDegrees;
        }

        /// <summary>
        /// ピッチを上限 limit で抑える。上限より 2 × softDegrees 以上浅いピッチは変えない。その先は、なめらかに曲げて上限へ寄せる
        /// (傾きが 1 から 0 へ連続に変わるので、上限に近づいてもカメラの動きが角張らない)。結果は常に limit 以下。
        /// </summary>
        public static double KeepHorizonInView(double pitchDegrees,double limitDegrees,double softDegrees=1){
            double start=limitDegrees-2*softDegrees;
            if(pitchDegrees<=start){return pitchDegrees;}
            double x=pitchDegrees-start;
            // f(x) = x − x²/(8k): f(0)=0・f'(0)=1、x=4k で f=2k(= 上限)・f'=0。
            return x>=4*softDegrees?limitDegrees:start+x-x*x/(8*softDegrees);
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
    /// <para>
    /// 再生位置は Logical の Timeline(<see cref="LogicalTimelineClock"/> と <see cref="MoonTourTimeline"/> のクリップ)が持つ。
    /// 経由点の間の区間が 1 本ずつのクリップで、PlayableDirector(手動更新)が評価した有効なクリップを、この部品が受け手として受け取って姿勢を書く。
    /// 時刻をどれだけ進めるか(地形待ち・細かい Cell が追いつくまでの減速)はこの部品が決め、決まった時刻へ時計を移す。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MoonOrbitTour:MonoBehaviour,ILogicalTimelineSink{
        /// <summary>地形の高さを足す、地面からの高度の上限(m)。これより高い所は球の上の高度。</summary>
        public const double GroundSamplingAltitudeMeters=300000;
        // 経路の下の格子の取得の優先度(画面の Cell より先に届くように大きく)。
        private const float GroundPriority=1e6f;
        /// <summary>経路の速さ(1 = 台本どおり)。</summary>
        [SerializeField,Min(0.05f)] private float speed=1f;
        [SerializeField] private bool loop=true;
        [SerializeField] private MoonStreamingSetup setup;
        [SerializeField] private RadialCamera radial;
        [SerializeField] private Camera unityCamera;
        [Tooltip("周回の Timeline(デザイン時に保存した見本。MoonSceneBuilder が作る)。台本(MoonTourTimeline.Clips)と並びが食い違うときは使わず、実行時に組む。")]
        [SerializeField] private TimelineAsset tourTimeline;

        private LogicalTransform logical;
        // 再生位置の正本。Timeline の評価はこの時刻で行う。
        private LogicalTimelineClock clock;
        private LogicalTimelineDriver timeline;
        // 今のフレームで地面の高さまで揃った姿勢(Timeline の受け手が書く)。
        private bool hasPrepared;
        private MoonWaypoint preparedPose;
        private double preparedSeconds,preparedGround;
        private double groundHeight;
        private double3 eyePosition,eyeForward;
        private bool eyeValid;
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
            // 足元まで(目の高さ 10 cm → 1 cm)。緯度・経度は動かさない(経路の速さは高度と連動しないので、水平に動くと 1 cm では地面が流れ去る)。
            new MoonWaypoint("Close",126,-43.28,-11.38,0.1,20,12),
            new MoonWaypoint("Crawl",136,-43.28,-11.38,0.01,20,10),
            // 1 cm で 10 秒: 向きとピッチを変えて視差を見せる。水平は約 10 cm だけゆっくり進む(1 度 ≈ 30 km なので 3e-6 度)。
            new MoonWaypoint("Crawl look",146,-43.280003,-11.379997,0.01,60,25),
            // まっすぐ上がる(水平を動かさないまま 20 m まで)。そのあとの Climb は 20 m から始まるので、水平の速さが出てもメッシュの外へ出ない。
            new MoonWaypoint("Rise",154,-43.280003,-11.379997,20,60,35),
            new MoonWaypoint("Climb",170,0.67,23.47,5.0e3,45,45),
            new MoonWaypoint("Far orbit",190,60,120,1.5e6,0,70),
            new MoonWaypoint("Global view",210,10,200,5.0e6,0,90),
        };

        public static double Duration=>Route[Route.Length-1].Seconds;

        /// <summary>論理 near(m)。高度の 1%、下限 0.1 mm。</summary>
        public static double NearMeters(double altitudeMeters)=>Math.Max(1e-4,altitudeMeters*0.01);

        private bool paused;
        public bool Paused{get=>this.paused;set{if(this.paused!=value){this.poseTransaction.Reset();}this.paused=value;}}
        /// <summary>検査用: 設定すると、経路の代わりにこの姿勢に固定する(時刻に依らない)。null で経路に戻る。</summary>
        public MoonWaypoint? ManualPose{get;set;}
        public float Speed{get=>this.speed;set=>this.speed=Mathf.Max(0.05f,value);}
        /// <summary>再生位置(経路の始まりからの秒)。Timeline の時計の時刻。</summary>
        public double Elapsed=>this.Clock.Seconds;
        /// <summary>周回の Timeline の見本(Scene に保存する)。</summary>
        public TimelineAsset TourTimeline{get=>this.tourTimeline;set=>this.tourTimeline=value;}
        // 時計は自分では進めない(Playing=false)。進める量は地形待ちと減速で決まるので、この部品が決めた時刻へ Seek する。
        // 最後から最初へ戻るのは経路の準備(MoonPoseTransaction)が折り返すので、時計は Hold にして Seek(Duration) を終わりの姿勢のままにする。
        private LogicalTimelineClock Clock=>this.clock??=new LogicalTimelineClock(Duration,LogicalTimelineWrap.Hold){Playing=false};
        /// <summary>受入観測用: 自動経路が周回して確定した回数。Seek や手動姿勢では増やさない。</summary>
        public long CompletedLoops{get;private set;}
        public string PhaseName{get;private set;}="";
        public int PhaseIndex{get;private set;}
        public double AltitudeMeters{get;private set;}
        /// <summary>実際に使ったピッチ(度、正が下向き)。台本のピッチを、地平線が見えるように抑えた後の値。</summary>
        public double ViewPitchDegrees{get;private set;}
        public double LatitudeDegrees{get;private set;}
        public double LongitudeDegrees{get;private set;}
        /// <summary>地形の高さが届くのを待っている間は true(時刻を進めていない)。</summary>
        public bool WaitingForTerrain{get;private set;}
        public string GroundWaitReason{get;private set;}="";
        public double WaitedSeconds{get;private set;}
        private readonly MoonPoseTransaction poseTransaction=new MoonPoseTransaction();
        private readonly System.Collections.Generic.List<PlanetContactRegion> viewContacts=new System.Collections.Generic.List<PlanetContactRegion>();
        private PlanetCellKey? committedContact,candidateContact;
        private bool contactConfigured;
        private readonly System.Collections.Generic.HashSet<PlanetCellKey> viewContactKeys=new System.Collections.Generic.HashSet<PlanetCellKey>();
        private readonly System.Collections.Generic.HashSet<PlanetCellKey> desiredContactKeys=new System.Collections.Generic.HashSet<PlanetCellKey>();
        /// <summary>接地meshの精度が視点に影響する近接区間。高速な低空飛行で最細meshを強制しない。</summary>
        public const double MeshGroundSamplingAltitudeMeters=2;

        public void Configure(MoonStreamingSetup streamingSetup,RadialCamera radialCamera,Camera camera){
            this.setup=streamingSetup;this.radial=radialCamera;this.unityCamera=camera;
        }

        public void Restart(){this.Clock.Seek(0);this.WaitedSeconds=0;this.poseTransaction.Reset();}

        /// <summary>経路の時刻 seconds へ移る(検査・撮影用)。以後の Update は <see cref="Paused"/> でなければそこから進む。</summary>
        public void Seek(double seconds){this.Clock.Seek(Math.Max(0,Math.Min(Duration,seconds)));this.poseTransaction.Reset();}

        private void Awake(){
            this.logical=this.GetComponent<LogicalTransform>();
            if(this.radial==null){this.radial=this.GetComponent<RadialCamera>();}
            if(this.unityCamera==null){this.unityCamera=this.GetComponent<Camera>();}
        }

        private void Start(){
            this.ApplyAntialiasing();
            // 保存時の初期姿勢を、経路の始めに合わせる。
            if(this.poseTransaction.TryAdvance(Route,this.Clock.Seconds,0,this.loop,this.ManualPose,this.TryGround,out MoonWaypoint pose,out double seconds,out double ground)){
                this.Clock.Seek(seconds);this.Present(in pose,seconds,ground);
            }
        }

        private void OnDestroy(){
            // 実行時に組んだ Timeline(保存した見本と食い違ったとき)を残さない。保存した見本は破棄しない。
            this.timeline?.Release();this.timeline=null;
        }

        /// <summary>
        /// Play 中の Timeline を用意する。PlayableDirector(手動更新)は同じ GameObject の物を使い、無ければ保存しない物を足す。
        /// 保存した見本(<see cref="TourTimeline"/>)が台本と同じ並びならそれを使い、食い違えば知らせて実行時に組む(時刻の正本は台本)。
        /// </summary>
        private void EnsureTimeline(){
            if(this.timeline!=null&&this.timeline.Director!=null){return;}
            if(!this.TryGetComponent(out PlayableDirector director)){director=this.gameObject.AddComponent<PlayableDirector>();director.hideFlags=HideFlags.DontSave;}
            var clips=MoonTourTimeline.Clips();
            if(this.tourTimeline!=null){
                if(LogicalTimelineDriver.Matches(this.tourTimeline,clips,out string difference)){this.timeline=LogicalTimelineDriver.Use(director,this.tourTimeline,this);return;}
                Debug.LogWarning("[Moon] The orbit tour timeline asset does not match the route (MoonOrbitTour.Route); using a runtime timeline. Rebuild it with MoonSceneBuilder. "+difference,this.tourTimeline);
            }
            this.timeline=LogicalTimelineDriver.Create(director,(MonoBehaviour)this,clips,"Moon Orbit Tour");
        }

        /// <summary>
        /// 地面の高さまで揃った姿勢を書く。経路の姿勢は、時計の時刻で Timeline を評価し、受け手(<see cref="ILogicalTimelineSink.Present"/>)から書く。
        /// 検査用の固定の姿勢(<see cref="ManualPose"/>)は経路の外なので、Timeline を通さずに書く。
        /// </summary>
        private void Present(in MoonWaypoint pose,double seconds,double ground){
            if(this.ManualPose.HasValue){this.groundHeight=ground;this.Apply(in pose,seconds);return;}
            this.EnsureTimeline();
            this.hasPrepared=true;this.preparedPose=pose;this.preparedSeconds=seconds;this.preparedGround=ground;
            try{this.timeline.Evaluate(this.Clock);}
            finally{this.hasPrepared=false;}
        }

        /// <summary>Timeline の有効なクリップ(経路の区間)と、その中の時刻を受け取って姿勢を書く。</summary>
        void ILogicalTimelineSink.Present(in LogicalTimelineSample sample){
            if(!MoonTourTimeline.TryRouteSeconds(in sample,out double seconds)){Debug.LogError("[Moon] Unknown orbit tour timeline clip: "+sample.ClipId,this);return;}
            if(this.hasPrepared){
                // Play 中: 地形待ちを通って揃えた姿勢を書く。Timeline の時刻と食い違うのは、クリップの並びが台本と違うとき。
                if(Math.Abs(seconds-this.preparedSeconds)>1e-6){
                    Debug.LogError(FormattableString.Invariant($"[Moon] The orbit tour timeline evaluated {seconds:R} s for the prepared pose at {this.preparedSeconds:R} s ({sample.ClipId})."),this);
                }
                this.groundHeight=this.preparedGround;this.Apply(in this.preparedPose,this.preparedSeconds);
                return;
            }
            // Edit Mode(Timeline ウィンドウでスクラブしたとき): 地形の高さが無いので、高度を月の平均半径から測った姿勢で見せる(低い区間は実際の地面と合わない)。
            if(!Application.isPlaying){
                MoonWaypoint pose=MoonTourMath.Evaluate(Route,seconds,out _);
                this.groundHeight=0;this.Apply(in pose,seconds);
            }
        }

        void ILogicalTimelineSink.PresentNone(double sequenceSeconds){}

        /// <summary>
        /// カメラのアンチエイリアス(後処理)。月は黒い背景に浮かぶので、縁のジャギーが目立つ。他のデモ(CosmicScale・SolarSystem・EarthToMoon)と同じ SMAA を既定にする。
        /// MSAA は使わない(VG と Radial が深度を直接書く経路と、DepthOnly・DepthNormals・オクルージョンの相性が分からない)。保存した Scene の設定は触らず、実行時に設定する。
        /// Web 版は URL の <c>moon-aa=none|fxaa|smaa</c> で替えられる(見比べ・負荷の確認用)。
        /// </summary>
        private void ApplyAntialiasing(){
            if(this.unityCamera==null){return;}
            string mode=MoonWebQuery.Get("moon-aa");
            if(string.IsNullOrEmpty(mode)){mode=MoonDefinition.DefaultAntialiasing;}
            UniversalAdditionalCameraData data=this.unityCamera.GetUniversalAdditionalCameraData();
            if(data==null){return;}
            switch(mode){
                case "none":
                    data.antialiasing=AntialiasingMode.None;
                    break;
                case "fxaa":
                    data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.FastApproximateAntialiasing;
                    break;
                default:
                    data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;data.antialiasingQuality=AntialiasingQuality.High;
                    break;
            }
        }

        private void Update(){
            if(!Application.isPlaying){return;}
            double dt=Time.unscaledDeltaTime;
            this.WaitingForTerrain=false;
            double current=this.Clock.Seconds;
            MoonWaypoint upcoming=this.ManualPose??MoonTourMath.Evaluate(Route,current,out _);
            double step=this.Paused?0:dt*this.speed*this.RefinementPace(upcoming.AltitudeMeters,dt);
            // 候補の姿勢・高さ・時刻を同じ要求で準備する。待機中に次の候補へ移らず、古い高さを新しい位置へ適用しない。
            if(!this.poseTransaction.TryAdvance(Route,current,step,this.loop,this.ManualPose,this.TryGround,
                out MoonWaypoint next,out double nextSeconds,out double nextGround)){
                this.WaitingForTerrain=true;
                if(!this.Paused){this.WaitedSeconds+=dt;}
            }else{
                if(this.loop&&!this.ManualPose.HasValue&&nextSeconds<current){this.CompletedLoops++;}
                this.Clock.Seek(nextSeconds);
                this.committedContact=this.candidateContact;
                this.Present(in next,nextSeconds,nextGround);
            }
        }

        /// <summary>地面に近い区間で、細かい Cell が目標の階層に追いつくまでの、進みの倍率(1 = 台本どおり)。追いつかなくても止めない。</summary>
        public double LastPaceRate{get;private set;}=1;
        public int LastTargetLevel{get;private set;}

        private double smoothedPace=1;

        private double RefinementPace(double altitudeMeters,double deltaSeconds){
            this.LastPaceRate=1;
            double target=1;
            // 下降のときだけ待つ。上昇(と同じ高さ)は、粗い Cell で足りるので待たない(待つと、離れるときの進みが 1 と 0.4 の間で毎 frame 跳んで、動きがガタついた)。
            bool descending=MoonTourMath.IsDescending(Route,this.Clock.Seconds,0.25);
            if(descending&&altitudeMeters<MoonDefinition.RefinementPaceAltitudeMeters&&this.setup!=null&&this.setup.Initialized&&this.setup.Geometry!=null){
                var terrain=this.setup.Geometry;
                double projection=terrain.LastProjectionScale;
                if(projection>0){
                    int targetLevel=MoonTourMath.TargetLevel(altitudeMeters,terrain.TargetPixels,projection,MoonDefinition.MaximumLevel);
                    this.LastTargetLevel=targetLevel;
                    int lag=targetLevel-terrain.DeepestSelectedLevel;
                    // 生成の待ちが残っている間は、遅れが 1 段以下でも少し遅くする(追いついたと見えても、子の生成が続いていると、次の frame で粗い Cell が見える)。
                    if(terrain.PendingGeneration>0&&lag<2){lag=2;}
                    target=MoonTourMath.PaceRate(lag);
                }
            }
            // 倍率は時定数 0.3 秒でなだらかにする(1・0.4・0.15 の段が frame ごとに入れ替わって、カメラの速さが 2〜6 倍に跳ぶのを避ける)。
            this.smoothedPace=MoonTourMath.SmoothPace(this.smoothedPace,target,deltaSeconds,0.3);
            this.LastPaceRate=this.smoothedPace;
            return this.smoothedPace;
        }

        // 経路の点の下の、地形の高さ(m)。届いていなければ false。
        private bool TryGround(MoonWaypoint point,out double height){
            height=0;
            this.GroundWaitReason="";
            if(this.setup==null){return true;}
            if(point.AltitudeMeters>=GroundSamplingAltitudeMeters){this.ClearViewContact();return true;}
            if(this.setup.Geometry==null||!this.setup.Initialized){return false;}
            double3 n=MoonTourMath.Direction(point.LatitudeDegrees,point.LongitudeDegrees);
            if(!LogicalScalar.TryFromDouble(n.x*MoonDefinition.RadiusMeters,out LogicalScalar x)||!LogicalScalar.TryFromDouble(n.y*MoonDefinition.RadiusMeters,out LogicalScalar y)||
                !LogicalScalar.TryFromDouble(n.z*MoonDefinition.RadiusMeters,out LogicalScalar z)){return false;}
            var surface=new LogicalVector3(in x,in y,in z);
            // 経路の下の格子を確保し続ける(確保は Cell を作るときにしか更新されず、作り終えた Cell の下は fps が高いほど早く手放されて、時刻が止まったままになった)。
            this.setup.HeightSource?.RequestGridAt(n.x,n.y,n.z,GroundPriority);
            // 標高未取得の0原点を最細meshへ固定すると、km単位のoffsetでfloat頂点が潰れる。
            // 接地frameを初めて求める前に、同じ位置の入力が準備済みであることを確認する。
            if(!this.setup.Geometry.TrySampleHeight(in surface,out double fieldHeight)){this.GroundWaitReason="height-input";return false;}
            this.PrepareViewContacts(point);
            if(point.AltitudeMeters<MeshGroundSamplingAltitudeMeters&&this.unityCamera!=null){
                var terrain=this.setup.Geometry;
                // 近接区間では同じ固定表面を追従する。表示LODの閾値を跨いでも、カメラの地面の定義を替えない。
                int level=terrain.MaximumLevel;
                PlanetCellKey key=PlanetCellLocator.KeyAt(n.x,n.y,n.z,level);
                this.candidateContact=key;
                if(!terrain.IsReady(in key)){this.GroundWaitReason="contact:"+key;return false;}
                PlanetCellKey ancestor=key;
                while(ancestor.Level>0){
                    PlanetCellKey parent=ancestor.Parent();
                    for(int child=0;child<4;child++){PlanetCellKey sibling=parent.Child(child);if(!terrain.IsReady(in sibling)){this.GroundWaitReason="path:"+sibling;return false;}}
                    ancestor=parent;
                }
                bool sampled=terrain.TrySampleMeshHeight(in surface,level,true,out height);
                if(!sampled){this.GroundWaitReason="mesh-query";}
                return sampled;
            }
            this.candidateContact=null;
            height=fieldHeight;return true;
        }

        private void PrepareViewContacts(MoonWaypoint point){
            var terrain=this.setup.Geometry;
            this.desiredContactKeys.Clear();
            if(point.AltitudeMeters<MeshGroundSamplingAltitudeMeters){
                double3 n=MoonTourMath.Direction(point.LatitudeDegrees,point.LongitudeDegrees);
                this.desiredContactKeys.Add(PlanetCellLocator.KeyAt(n.x,n.y,n.z,terrain.MaximumLevel));
                if(this.committedContact.HasValue){this.desiredContactKeys.Add(this.committedContact.Value);}
            }
            // 位置を変える前に進行方向の小さな領域を準備する。全て同じ精密levelなので重複領域でも高さの定義が変わらない。
            if(this.ManualPose==null&&point.AltitudeMeters<30){
                double[] ahead={0.25,0.5,1,2};
                foreach(double seconds in ahead){
                    MoonWaypoint future=MoonTourMath.Evaluate(Route,point.Seconds+seconds,out _);
                    if(future.AltitudeMeters>=MeshGroundSamplingAltitudeMeters){continue;}
                    double3 n=MoonTourMath.Direction(future.LatitudeDegrees,future.LongitudeDegrees);
                    this.desiredContactKeys.Add(PlanetCellLocator.KeyAt(n.x,n.y,n.z,terrain.MaximumLevel));
                }
            }
            if(this.viewContactKeys.SetEquals(this.desiredContactKeys)){return;}
            this.viewContactKeys.Clear();this.viewContacts.Clear();
            foreach(PlanetCellKey key in this.desiredContactKeys){
                this.viewContactKeys.Add(key);PlanetCellFrame frame=terrain.Frame(in key);
                this.viewContacts.Add(new PlanetContactRegion(frame.Origin,terrain.QuadArc(key.Level)*0.25f,key.Level));
            }
            terrain.SetContactRegions(this.viewContacts,true);this.contactConfigured=this.viewContacts.Count>0;
        }

        private void ClearViewContact(){
            if(this.contactConfigured&&this.setup!=null&&this.setup.Geometry!=null){this.setup.Geometry.SetContactRegions(null);}
            this.contactConfigured=false;this.committedContact=null;this.candidateContact=null;
            this.viewContactKeys.Clear();this.desiredContactKeys.Clear();
        }

        /// <summary>
        /// 画面の中央の視線が地面に当たるまでの距離(m)と、そこでの 1 画素の地上の大きさ(m)。HUD の計測表示用。
        /// 地面に近い区間は地形の高さ(CPU、帯域制限なしの形)で測る。高さが届いていない、視線が空・地平線の先なら false。
        /// </summary>
        public bool TryMeasureViewCenter(out double distanceMeters,out double pixelMeters){
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            try{return this.MeasureViewCenter(out distanceMeters,out pixelMeters);}
            finally{
                this.LastViewMeasurementFrame=Time.frameCount;
                this.LastViewMeasurementMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            }
        }

        /// <summary>HUD の視線計測に実際に使った main-thread 時間。観測中のframeにだけ対応する。</summary>
        public double LastViewMeasurementMilliseconds{get;private set;}
        public int LastViewMeasurementFrame{get;private set;}=-1;

        private bool MeasureViewCenter(out double distanceMeters,out double pixelMeters){
            distanceMeters=0;pixelMeters=0;
            if(!this.eyeValid||this.unityCamera==null){return false;}
            double radius=MoonDefinition.RadiusMeters;
            bool hit;
            if(this.AltitudeMeters>=GroundSamplingAltitudeMeters||this.setup==null||!this.setup.Initialized||this.setup.Geometry==null){
                hit=MoonTourMath.RaySphere(this.eyePosition,this.eyeForward,radius,out distanceMeters);
            }else{
                var terrain=this.setup.Geometry;
                hit=MoonTourMath.TraceGround(this.eyePosition,this.eyeForward,radius,(double3 direction,out double height)=>{
                    height=0;
                    if(!LogicalScalar.TryFromDouble(direction.x*radius,out LogicalScalar x)||!LogicalScalar.TryFromDouble(direction.y*radius,out LogicalScalar y)||
                        !LogicalScalar.TryFromDouble(direction.z*radius,out LogicalScalar z)){return false;}
                    var surface=new LogicalVector3(in x,in y,in z);
                    return terrain.TrySampleHeight(in surface,out height);
                },2.0e5,out distanceMeters);
            }
            if(!hit){return false;}
            double projectionScale=this.unityCamera.pixelHeight*0.5/Math.Tan(this.unityCamera.fieldOfView*0.5*Math.PI/180.0);
            pixelMeters=projectionScale>0?distanceMeters/projectionScale:0;
            return true;
        }

        private void Apply(in MoonWaypoint now,double seconds){
            if(this.logical==null){this.logical=this.GetComponent<LogicalTransform>();}
            if(this.logical==null){return;}
            MoonTourMath.Evaluate(Route,seconds,out int index);
            this.PhaseIndex=index;this.PhaseName=now.Name;
            double ground=0;
            if(now.AltitudeMeters<GroundSamplingAltitudeMeters){ground=this.groundHeight;}
            double3 n=MoonTourMath.Direction(now.LatitudeDegrees,now.LongitudeDegrees);
            double distance=MoonDefinition.RadiusMeters+ground+now.AltitudeMeters;
            double3 position=n*distance;
            this.LatitudeDegrees=now.LatitudeDegrees;this.LongitudeDegrees=now.LongitudeDegrees;this.AltitudeMeters=now.AltitudeMeters;
            double pitch=now.PitchDegrees;
            // 台本の経路では、地面だけで画面が埋まらないよう、地平線と空を画面の上の方に残す(高い所では月の全体が画面に収まるので変わらない)。
            // 検査用の固定の姿勢(ManualPose)は、指定どおりの向きにする。
            if(!this.ManualPose.HasValue){
                double fov=this.unityCamera!=null?this.unityCamera.fieldOfView:55.0;
                pitch=MoonTourMath.KeepHorizonInView(pitch,MoonTourMath.HorizonPitchLimitDegrees(distance,MoonDefinition.RadiusMeters+ground,fov,MoonTourMath.SkyBandDegrees));
            }
            this.ViewPitchDegrees=pitch;
            MoonTourMath.ViewVectors(n,now.HeadingDegrees,pitch,out double3 forward,out double3 up);
            this.eyePosition=position;this.eyeForward=forward;this.eyeValid=true;
            if(!LogicalScalar.TryFromDouble(position.x,out LogicalScalar px)||!LogicalScalar.TryFromDouble(position.y,out LogicalScalar py)||!LogicalScalar.TryFromDouble(position.z,out LogicalScalar pz)){return;}
            this.logical.LocalPosition=new LogicalVector3(in px,in py,in pz);
            Quaternion rotation=Quaternion.LookRotation(new Vector3((float)forward.x,(float)forward.y,(float)forward.z),new Vector3((float)up.x,(float)up.y,(float)up.z));
            if(LogicalQuaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out LogicalQuaternion q)){this.logical.LocalRotation=q;}
            this.logical.SyncUnityTransform();
            // 論理 near は高度に比例させる(地面すれすれでも、高い所でも、画面に対して同じくらいの近さ)。下限は 0.1 mm: 目の高さ 1 cm で、足元(下端の約 4 割)が near で切れない
            // (以前の下限 0.05 m では切れた)。Radial の near は 0 より大きければよく、深度は対数で圧縮されるので、小さくしても詰まらない。
            if(this.radial!=null&&LogicalScalar.TryFromDouble(NearMeters(now.AltitudeMeters),out LogicalScalar near)){this.radial.nearClip=near;}
        }
    }
}
