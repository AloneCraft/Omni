using System;
using System.Collections.Generic;
using UnityEngine;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の効果音(雨・雷・風・飛行音・ビームと爆発・電磁パルス)。音源は CC0 の無償素材(出典は Audio/CREDITS.md)で、位置は持たない 2D の音を、状態と脚本の時刻から鳴らす。
    /// 常に鳴るもの: 雨(降水の強さ)、風(高さが低いほど。速さと嵐の風で強く)、飛行音(エンジンのループ。速さで音程)。
    /// 脚本(<see cref="Earth2Cinematic"/>)の時刻をまたいだ時に鳴らすもの: 稲妻の雷鳴(距離 ÷ 700 秒遅れて届く)、ビームの発射・爆発の連なり・電磁パルス(規模が大きいほど低く長い)。
    /// 編集中は鳴らさない(Play のときだけ)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Earth2Audio:MonoBehaviour{
        [SerializeField] private AudioClip rainThunder,windLoop,engineLoop;
        [SerializeField] private AudioClip[] explosions,lowExplosions,lasers,forceFields,noises;
        [SerializeField,Range(0f,1f)] private float master=0.8f;

        /// <summary>雷鳴が始まる、雨と雷の音源の中の位置(秒。音源の説明に「20 秒付近に長い雷」)。</summary>
        private const float ThunderStartSeconds=19f;
        /// <summary>雨の音源のうち、雷を含まない繰り返しの区間(秒)。</summary>
        private const float RainLoopStart=1.5f,RainLoopEnd=17f;
        private const double SoundSpeedForDelay=700.0;
        private const int PoolSize=14;

        private AudioSource rain,wind,engine;
        private readonly AudioSource[] pool=new AudioSource[PoolSize];
        private readonly float[] poolStopAt=new float[PoolSize];
        private struct Pending{public float Due;public AudioClip Clip;public float Volume,Pitch,Offset,Length;}
        private readonly List<Pending> pending=new List<Pending>(32);
        private Earth2Cinematic cinematic;
        private Earth2Precipitation precipitation;
        private EarthOrbitCamera orbit;
        private double lastCinematicTime=-1,lastLat,lastLon,lastHeight;
        private bool lastValid;
        private float speed;
        private System.Random random=new System.Random(20261123);
        // 各発の、撃った時のカメラから道筋までの距離(m)。脚本の点から決まるので、最初に 1 回だけ求める。
        private static double[] shotDistancesCache;
        private double[] shotDistances{get{
            if(shotDistancesCache==null){
                shotDistancesCache=new double[Earth2Cinematic.Shots.Length];
                for(int i=0;i<shotDistancesCache.Length;i++){shotDistancesCache[i]=Earth2Cinematic.ShotDistance(i);}
            }
            return shotDistancesCache;
        }}

        /// <summary>鳴らした一回きりの音の数(確かめの記録用)。</summary>
        public int EventsPlayed{get;private set;}

        public void Configure(AudioClip rainAndThunder,AudioClip windClip,AudioClip engineClip,AudioClip[] explosion,AudioClip[] lowExplosion,AudioClip[] laser,AudioClip[] forceField,AudioClip[] noise){
            this.rainThunder=rainAndThunder;this.windLoop=windClip;this.engineLoop=engineClip;
            this.explosions=explosion;this.lowExplosions=lowExplosion;this.lasers=laser;this.forceFields=forceField;this.noises=noise;
        }

        private AudioSource NewSource(string name,AudioClip clip,bool loop){
            var child=new GameObject(name);child.transform.SetParent(this.transform,false);
            var source=child.AddComponent<AudioSource>();
            source.playOnAwake=false;source.loop=loop;source.spatialBlend=0f;source.clip=clip;source.volume=0f;
            return source;
        }

        private void OnEnable(){Earth2Lightning.Struck+=this.OnStruck;}
        private void OnDisable(){Earth2Lightning.Struck-=this.OnStruck;}

        // 稲妻が落ちた: 雷鳴は距離 ÷ 音速(縮めた値)だけ遅れて届く。近い稲妻には鋭い破裂音も付ける。
        private void OnStruck(double distance){
            if(!Application.isPlaying||this.rain==null){return;}
            float volume=Mathf.Lerp(1f,0.45f,Mathf.Clamp01((float)((distance-1000.0)/9000.0)));
            this.Schedule((float)(distance/SoundSpeedForDelay),this.rainThunder,this.master*volume,0.92f+0.16f*(float)this.random.NextDouble(),ThunderStartSeconds,9f);
            if(distance<3000.0){this.Schedule(0f,Pick(this.explosions),this.master*0.5f,0.55f,0f,1.2f);}
        }

        private void Start(){
            if(!Application.isPlaying){return;}
            this.rain=this.NewSource("Rain",this.rainThunder,false);
            this.wind=this.NewSource("Wind",this.windLoop,true);
            this.engine=this.NewSource("Engine",this.engineLoop,true);
            for(int i=0;i<PoolSize;i++){this.pool[i]=this.NewSource("OneShot"+i,null,false);}
            this.cinematic=this.GetComponent<Earth2Cinematic>();
            this.orbit=this.GetComponent<EarthOrbitCamera>();
            if(this.rain.clip!=null){this.rain.time=RainLoopStart;this.rain.Play();}
            if(this.wind.clip!=null){this.wind.Play();}
            if(this.engine.clip!=null){this.engine.Play();}
        }

        private void Update(){
            if(!Application.isPlaying||this.rain==null){return;}
            if(this.precipitation==null){this.precipitation=FindAnyObjectByType<Earth2Precipitation>();}
            float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
            this.UpdateSpeed(dt);
            this.UpdateBeds();
            this.UpdateEvents();
            this.UpdatePending();
        }

        // カメラの速さ(m/s)。緯度・経度・高さの変化から。
        private void UpdateSpeed(float dt){
            if(this.orbit==null){return;}
            double lat=this.orbit.LatitudeDegrees,lon=this.orbit.LongitudeDegrees,height=this.orbit.HeightAboveSeaMeters;
            if(this.lastValid){
                double dLat=(lat-this.lastLat)*111320.0,dLon=(lon-this.lastLon)*111320.0*Math.Cos(lat*Math.PI/180.0);
                double dHeight=height-this.lastHeight;
                double radius=Omni.Earth.EarthDefinition.RadiusMeters+height;
                double scale=radius/Omni.Earth.EarthDefinition.RadiusMeters;
                double metersPerSecond=Math.Sqrt((dLat*dLat+dLon*dLon)*scale*scale+dHeight*dHeight)/dt;
                this.speed=Mathf.Lerp(this.speed,(float)Math.Min(metersPerSecond,1.0e5),Mathf.Clamp01(dt*3f));
            }
            this.lastLat=lat;this.lastLon=lon;this.lastHeight=height;this.lastValid=true;
        }

        /// <summary>カメラの所の空気の濃さ(0〜1)。宇宙(30 km より上)では 0 で、風・雨・爆発・雷のどれも聞こえない。</summary>
        private float Air(){
            double altitude=this.orbit!=null?this.orbit.AltitudeMeters:0;
            return 1f-Mathf.SmoothStep(0f,1f,Mathf.Clamp01((float)((Math.Log10(Math.Max(altitude,10.0))-Math.Log10(500.0))/(Math.Log10(30000.0)-Math.Log10(500.0)))));
        }

        private void UpdateBeds(){
            double altitude=this.orbit!=null?this.orbit.AltitudeMeters:0;
            // 大気の音(風・雨)は、高さが低いほど(空気が濃い所だけ)。30 km で消える。
            float air=this.Air();
            float rainLevel=this.precipitation!=null?this.precipitation.Intensity:0f;
            float stormWind=this.precipitation!=null?Mathf.Clamp01(this.precipitation.Wind.magnitude/10f)*rainLevel:0f;
            // 雨(雷を含まない区間を繰り返す)
            if(this.rain.clip!=null){
                if(!this.rain.isPlaying){this.rain.time=RainLoopStart;this.rain.Play();}
                if(this.rain.time>RainLoopEnd){this.rain.time=RainLoopStart;}
                this.rain.volume=this.master*0.85f*rainLevel;
            }
            // 風: 速さで強く(低空を速く飛ぶ時)、嵐の風が加わる。
            float flightWind=Mathf.Clamp01(this.speed/400f);
            if(this.wind.clip!=null){
                this.wind.volume=this.master*air*Mathf.Clamp01(0.12f+0.55f*flightWind+0.5f*stormWind);
                this.wind.pitch=0.8f+0.45f*Mathf.Clamp01(this.speed/500f)+0.15f*stormWind;
            }
            // 飛行音(エンジン): 宇宙でも鳴る(船内の音)。速さの対数で音程を上げ、静かに保つ。
            if(this.engine.clip!=null){
                float speedLog=Mathf.Clamp01((float)(Math.Log10(Math.Max(this.speed,1f))/4.0));
                this.engine.volume=this.master*0.22f*air;
                this.engine.pitch=0.7f+0.5f*speedLog;
            }
        }

        // 脚本の時刻をまたいだ出来事を鳴らす。
        private void UpdateEvents(){
            if(this.cinematic==null||!this.cinematic.Playing){return;}
            double now=this.cinematic.Time;
            if(now<this.lastCinematicTime-0.25){this.lastCinematicTime=now-1e-4;this.pending.Clear();}
            if(this.lastCinematicTime<0){this.lastCinematicTime=now-1e-4;}
            double from=this.lastCinematicTime;
            this.lastCinematicTime=now;
            // ビーム(規模ごと): 発射 → 爆発の連なり(道筋を走る間)→ 規模が大きければ電磁パルス。大きいほど低く、長く、ゆっくり。
            for(int i=0;i<Earth2Cinematic.Shots.Length;i++){
                double t0=Earth2Cinematic.Shots[i][0],scale=Earth2Cinematic.Shots[i][1];
                double sweep=Earth2GiantBeam.TimeScale(scale);
                float l=(float)Math.Log10(scale/1000.0);
                // 規模が大きいほど音は低く(音程 1.1 → 0.26)、長く、重くなる。音は道筋までの距離に応じて遅れて届く(距離 ÷ 1,500 m/s、最大 5 秒)。
                float pitch=1.1f*Mathf.Pow(0.62f,l);
                float travel=Mathf.Min(5f,(float)(this.shotDistances[i]/1500.0));
                if(t0>from&&t0<=now){this.Schedule(travel*0.3f,Pick(this.lasers),this.master*(0.55f+0.08f*l),Mathf.Clamp(1.15f-0.12f*l,0.6f,1.3f),0f,Mathf.Max(2f,(float)sweep));}
                // 道筋を薙ぎ払う間、一直線に爆発が起きる: 12 回の破裂を道筋に沿って等間隔に並べる。
                const int Bursts=12;
                for(int k=0;k<Bursts;k++){
                    double t=t0+sweep*(0.04+0.9*k/(Bursts-1.0));
                    if(t<=from||t>now){continue;}
                    AudioClip clip=scale>=1.0e4?Pick(this.lowExplosions):Pick(this.explosions);
                    this.Schedule(travel,clip,this.master*Mathf.Clamp01(0.45f+0.1f*l),pitch*(0.92f+0.16f*(float)this.random.NextDouble()),0f,Mathf.Max(1.5f,(float)sweep*0.5f));
                }
                // 衝撃波が届く重い一発(規模が大きいほど低く長い)。
                double tb=t0+sweep*0.6;
                if(tb>from&&tb<=now){this.Schedule(travel*1.6f,Pick(this.lowExplosions),this.master*0.9f,pitch*0.7f,0f,Mathf.Max(2.5f,(float)sweep*0.8f));}
                if(scale>=1.0e5){
                    double te=t0+sweep*1.0;
                    if(te>from&&te<=now){
                        this.Schedule(0f,Pick(this.forceFields),this.master*0.9f,0.5f,0f,Mathf.Max(3f,(float)sweep));
                        this.Schedule(0.25f,Pick(this.noises),this.master*0.5f,1.0f,0f,1.8f);
                        this.Schedule(0.7f,Pick(this.noises),this.master*0.4f,0.8f,0f,1.8f);
                    }
                }
            }
        }

        private AudioClip Pick(AudioClip[] clips)=>clips!=null&&clips.Length>0?clips[this.random.Next(clips.Length)]:null;

        private void Schedule(float delaySeconds,AudioClip clip,float volume,float pitch,float offset,float length){
            if(clip==null){return;}
            this.pending.Add(new Pending{Due=Time.time+delaySeconds,Clip=clip,Volume=Mathf.Clamp01(volume),Pitch=pitch,Offset=offset,Length=length});
        }

        private void UpdatePending(){
            float now=Time.time;
            for(int i=0;i<PoolSize;i++){
                if(this.pool[i].isPlaying&&now>=this.poolStopAt[i]){this.pool[i].Stop();}
            }
            for(int p=this.pending.Count-1;p>=0;p--){
                Pending e=this.pending[p];
                if(e.Due>now){continue;}
                this.pending.RemoveAt(p);
                int free=-1;
                for(int i=0;i<PoolSize;i++){if(!this.pool[i].isPlaying){free=i;break;}}
                if(free<0){continue;}
                AudioSource source=this.pool[free];
                float air=this.Air();
                if(air<=0.001f){continue;}
                source.clip=e.Clip;source.volume=e.Volume*air;source.pitch=e.Pitch;
                source.time=Mathf.Clamp(e.Offset,0f,Mathf.Max(e.Clip.length-0.05f,0f));
                source.Play();
                this.poolStopAt[free]=now+e.Length;
                this.EventsPlayed++;
            }
        }
    }
}
