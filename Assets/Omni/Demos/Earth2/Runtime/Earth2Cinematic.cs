using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の脚本つきの飛行(Docs/Plans/0.2.0/Earth2Script.md)。宇宙から惑星の縁へ → 晴れた大気へ降りる → 晴れた草原を進む(雲が湧く) → 雨と雷の嵐 → 嵐を抜けて宇宙へ、の 6 幕を、
    /// 時刻つきの点でつなぐ。姿勢は <see cref="Earth2FlightPath.Evaluate(double[][],double)"/>(決まった飛行と同じつなぎ方)。
    /// 各点の最後の列は天候の強さ(0〜1。<see cref="Earth2Weather.Intensity"/>)で、嵐が来て去るのを、天候の値の連続な変化で見せる。
    /// 手で動かす(自由飛行のキー、マウス)と止まり、C キーで最初から再生する。決まった飛行(F キー)とは別。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class Earth2Cinematic:MonoBehaviour{
        /// <summary>幕の名前と開始の時刻(秒)。</summary>
        public static readonly (string Name,double Start)[] Acts={
            ("序: 宇宙から見る惑星",0.0),
            ("二: 低軌道、大気の縁と太陽",16.0),
            ("三: 晴れた大気へ降りる",36.0),
            ("四: 晴れた草原を進む(雲が湧き始める)",64.0),
            ("五: 雨と雷の嵐",100.0),
            ("終: 嵐を抜けて空へ",140.0),
        };

        /// <summary>点(時刻 s、緯度、経度、足元の地面からの高さ m、向き、俯角、天候の強さ)。向きは前の点との差が 180 度以内になるように書く。</summary>
        public static readonly double[][] Keys={
            // 序
            new[]{  0.0, 30.0, 95.0, 1.2e7,  10.0, -90.0, 0.0},   // 惑星の全体(アジア)
            new[]{ 16.0, 40.0, 100.0, 2.0e6,  10.0, -70.0, 0.0},  // 近づく。球の縁が画面から外れていく
            // 二: 低軌道で縁をなぞる。地平線に太陽
            new[]{ 28.0, 44.0, 102.0, 6.0e5,  10.0, -30.0, 0.0}, // 大気の薄い青い縁と、地平線の上の星空
            // 三: 降下(モンゴル中部の草原へ)。降りる間は晴れのまま(近づいて雲で埋まらない)
            new[]{ 36.0, 46.0, 102.5, 1.0e5,  12.0, -22.0, 0.0},
            new[]{ 46.0, 46.8, 102.7, 1.5e4,  15.0, -14.0, 0.0},
            new[]{ 56.0, 47.0, 102.8, 1.5e3,  20.0, -8.0, 0.0},
            // 四: 晴れた草原を低く進む。後半で雲が湧き始める
            new[]{ 64.0, 47.1, 102.85, 3.0e2,  0.0, -6.0, 0.0},
            new[]{ 76.0, 47.15, 102.9, 1.2e2, -30.0, -3.0, 0.0},
            new[]{ 88.0, 47.2, 102.95, 9.0e1, -60.0, -1.0, 0.3},  // 雲が湧き、空が暗くなってくる
            // 五: 雨と雷の嵐
            new[]{100.0, 47.25, 103.0, 6.0e1, -100.0, 0.0, 0.7},  // 雨が降り始める
            new[]{112.0, 47.3, 103.05, 4.0e1, -124.0, 3.0, 1.0},
            new[]{124.0, 47.32, 103.1, 3.0e1, -150.0, 5.0, 1.0},
            new[]{136.0, 47.3, 103.15, 1.5e2, -165.0, 8.0, 1.0},  // 嵐の中で上昇を始める
            // 終: 嵐を抜けて空へ(天候は高さで自然に薄れる)
            new[]{148.0, 46.5, 103.6, 2.0e4, -175.0, -10.0, 1.0},
            new[]{160.0, 40.0, 105.0, 1.0e6, -175.0, -45.0, 1.0},
        };

        public static double Duration=>Keys[Keys.Length-1][0];

        /// <summary>落とす稲妻(時刻 s、水平の距離 m、カメラの向きからの方位のずれ 度)。第五幕(嵐)に 8 本(遠くから始まり、だんだん近づき、1 本は真横に近く落ちる)。</summary>
        public static readonly double[][] Strikes={
            new[]{108.0, 9000.0, 60.0},
            new[]{112.0, 2500.0, 15.0},
            new[]{116.0, 1200.0, 5.0},
            new[]{120.0, 5500.0, -40.0},
            new[]{124.0, 1800.0, -35.0},
            new[]{128.0, 3500.0, 10.0},
            new[]{132.0, 9000.0, -70.0},
            new[]{136.0, 4000.0, 30.0},
        };
        /// <summary>巨大なビームと連なる爆発(時刻 s、規模 m)。降下の高さに合わせて、規模の大きい遠距離から小さい近距離へ 4 発(1,000 km・100 km・10 km・1 km)。
        /// 規模が大きいほど時間はゆっくり(<see cref="Earth2GiantBeam.TimeScale"/>)。時刻は、カメラの高さがおよそ規模の 1〜3 倍の時。</summary>
        public static readonly double[][] Shots={
            new[]{20.5, 1.0e6},
            new[]{32.0, 1.0e5},
            new[]{43.0, 1.0e4},
            new[]{53.0, 1.0e3},
        };
        private Earth2GiantBeam[] beams;
        private double[][] beamAnchors;

        // 撃った時のカメラの前の地面(視線が地面に当たる所)。向きは撃った時のカメラの向き。
        private static double[] BeamAnchor(double start){
            Earth2FlightPath.Pose p=Earth2FlightPath.Evaluate(Keys,start);
            double pitch=Math.Max(-p.Pitch,12.0)*Math.PI/180.0;
            double distance=Math.Min(p.AltitudeMeters/Math.Tan(pitch),3.0e6);
            double heading=p.Heading*Math.PI/180.0,latitude=p.Latitude*Math.PI/180.0;
            return new[]{p.Latitude+Math.Cos(heading)*distance/111320.0,p.Longitude+Math.Sin(heading)*distance/(111320.0*Math.Max(Math.Cos(latitude),0.05)),p.Heading};
        }

        /// <summary>i 発目の爆発の道筋の中心の緯度・経度・前の向き(撃った時のカメラの前の地面)。撮影の道具が、爆発の跡を見る姿勢を作るために使う。</summary>
        public static double[] ShotAnchor(int i)=>BeamAnchor(Shots[i][0]);

        private void UpdateBeams(){
            if(this.beams==null){this.beams=FindObjectsByType<Earth2GiantBeam>(FindObjectsSortMode.None);Array.Sort(this.beams,(a,b)=>string.CompareOrdinal(a.name,b.name));}
            if(this.beamAnchors==null){
                this.beamAnchors=new double[Shots.Length][];
                for(int i=0;i<Shots.Length;i++){this.beamAnchors[i]=BeamAnchor(Shots[i][0]);}
            }
            for(int i=0;i<this.beams.Length&&i<Shots.Length;i++){
                if(this.beams[i]==null){continue;}
                double[] a=this.beamAnchors[i];
                this.beams[i].Show(this.time-Shots[i][0],a[0],a[1],a[2]);
            }
        }

        private int nextStrike;
        private Earth2Lightning lightning;

        [SerializeField] private bool playOnStart=true;
        [SerializeField] private Earth2WeatherPreset weather=Earth2WeatherPreset.Thunderstorm;

        private EarthOrbitCamera orbit;
        private Earth2Weather weatherComponent;
        private double time;

        public bool Playing{get;private set;}
        public bool Finished=>this.time>=Duration;
        /// <summary>時刻 t が属する幕の番号(0 から)。</summary>
        public static int ActIndexAt(double t){
            int index=0;
            for(int i=0;i<Acts.Length;i++){if(t>=Acts[i].Start){index=i;}}
            return index;
        }
        public double Time=>this.time;
        public bool PlayOnStart{get=>this.playOnStart;set=>this.playOnStart=value;}

        /// <summary>時刻 t の天候の強さ(0〜1)。点の間は滑らかにつなぐ。</summary>
        public static double IntensityAt(double t){
            t=Math.Clamp(t,0.0,Duration);
            int i=0;
            while(i<Keys.Length-2&&t>Keys[i+1][0]){i++;}
            double u=(t-Keys[i][0])/(Keys[i+1][0]-Keys[i][0]);
            u=u*u*(3.0-2.0*u);
            return Keys[i][6]+(Keys[i+1][6]-Keys[i][6])*u;
        }

        /// <summary>時刻 t が属する幕の名前。</summary>
        public static string ActAt(double t){
            string name=Acts[0].Name;
            foreach(var act in Acts){if(t>=act.Start){name=act.Name;}}
            return name;
        }

        public void Play(){this.time=0;this.nextStrike=0;this.smoothedGroundValid=false;this.Playing=true;this.Apply();}
        public void Stop(){this.Playing=false;if(this.lightning!=null){this.lightning.Scripted=false;}}
        public void Seek(double t){this.time=Math.Clamp(t,0.0,Duration);this.nextStrike=0;while(this.nextStrike<Strikes.Length&&Strikes[this.nextStrike][0]<=this.time){this.nextStrike++;}this.Playing=false;this.Apply();}

        private void Start(){
#if UNITY_EDITOR
            if(UnityEditor.SessionState.GetBool("Earth2Capture.Active",false)){return;}
#endif
            if(Application.isPlaying&&Earth2FlightRecorder.RequestedOutput()!=null){return;}
            if(this.playOnStart&&Application.isPlaying){this.Play();}
        }

        private void Update(){
            if(!Application.isPlaying){return;}
            Keyboard keyboard=Keyboard.current;Mouse mouse=Mouse.current;
            if(keyboard!=null&&keyboard.cKey.wasPressedThisFrame){this.Play();return;}
            if(this.Playing&&(Earth2FreeFlight.AnyMoveKey(keyboard)||(mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f)))){this.Stop();return;}
            if(!this.Playing){return;}
            this.time+=UnityEngine.Time.deltaTime;
            if(this.time>=Duration){this.time=Duration;this.Playing=false;}
            this.Apply(UnityEngine.Time.deltaTime);
        }

        // ヘリやドローンのような高さ: 足元の地面に直接追従せず、少し先の地面までを見て、上がるときは早め、下がるときはゆっくりにならした高さ(海面から)を基準にする。
        // 地面から 25〜60 m の低空で、足元の凸凹のままカメラが上下にガタつくのを避ける(2026-11-23)。高い所(500〜3,000 m)ほど従来どおり。
        private const double LookAheadNearMeters=250,LookAheadFarMeters=600,RiseSeconds=1.5,FallSeconds=4.0,MinimumClearanceMeters=10.0;
        private double smoothedGround;
        private bool smoothedGroundValid;

        /// <summary>ならした地面の高さを使った、足元の地面から測る高さ(m)。距離の計算に使う姿勢の高さ(altitude)を渡す。</summary>
        private double SmoothedAltitude(Earth2FlightPath.Pose p,double deltaSeconds){
            double weight=1.0-Math.Clamp((p.AltitudeMeters-500.0)/2500.0,0.0,1.0);
            weight=weight*weight*(3.0-2.0*weight);
            if(weight<=0.0){this.smoothedGroundValid=false;return p.AltitudeMeters;}
            double here=this.orbit.GroundAtMeters(p.Latitude,p.Longitude);
            if(double.IsNaN(here)){return p.AltitudeMeters;}
            double heading=p.Heading*Math.PI/180.0,latitude=p.Latitude*Math.PI/180.0;
            double target=here;
            target=Math.Max(target,this.GroundAhead(p,heading,latitude,LookAheadNearMeters));
            target=Math.Max(target,this.GroundAhead(p,heading,latitude,LookAheadFarMeters));
            if(!this.smoothedGroundValid||deltaSeconds<=0.0){this.smoothedGround=target;this.smoothedGroundValid=true;}
            else{
                double seconds=target>this.smoothedGround?RiseSeconds:FallSeconds;
                this.smoothedGround+=(target-this.smoothedGround)*(1.0-Math.Exp(-deltaSeconds/seconds));
            }
            // 目の高さ(海面から)= ならした地面 + 高さ。足元の地面より MinimumClearanceMeters は上に保つ。
            double height=Math.Max(this.smoothedGround+p.AltitudeMeters,here+Math.Max(MinimumClearanceMeters,p.AltitudeMeters*0.5));
            double smoothed=height-here;
            return p.AltitudeMeters+(smoothed-p.AltitudeMeters)*weight;
        }

        private double GroundAhead(Earth2FlightPath.Pose p,double heading,double latitude,double distance){
            double ahead=this.orbit.GroundAtMeters(p.Latitude+Math.Cos(heading)*distance/111320.0,p.Longitude+Math.Sin(heading)*distance/(111320.0*Math.Max(Math.Cos(latitude),0.05)));
            return double.IsNaN(ahead)?double.MinValue:ahead;
        }

        private void Apply(){Apply(0.0);}

        private void Apply(double deltaSeconds){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            if(this.weatherComponent==null){this.weatherComponent=FindAnyObjectByType<Earth2Weather>();}
            Earth2FlightPath.Pose p=Earth2FlightPath.Evaluate(Keys,this.time);
            this.orbit.SetPose(p.Latitude,p.Longitude,this.SmoothedAltitude(p,deltaSeconds),p.Heading,p.Pitch);
            if(this.weatherComponent!=null){
                if(this.weatherComponent.Preset!=this.weather){this.weatherComponent.Preset=this.weather;}
                this.weatherComponent.Intensity=(float)IntensityAt(this.time);
            }
            this.UpdateBeams();
            if(this.lightning==null){this.lightning=FindAnyObjectByType<Earth2Lightning>();}
            if(this.lightning!=null){
                // 再生中は脚本の稲妻だけを落とす(乱数の稲妻は止める)。
                this.lightning.Scripted=this.Playing;
                while(this.Playing&&this.nextStrike<Strikes.Length&&Strikes[this.nextStrike][0]<=this.time){
                    double[] s=Strikes[this.nextStrike];
                    this.lightning.Strike(this.nextStrike+1,s[1],p.Heading+s[2]);
                    this.nextStrike++;
                }
            }
        }
    }
}
