using UnityEngine;
using UnityEngine.VFX;
using Omni.Earth.Demo;
using L=Omni.Logical;

namespace Omni.Earth2{
    /// <summary>
    /// 稲妻(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。カメラの足元に追従する局所の枠(Earth2Precipitation.PlaceHost と同じ)の中に、
    /// 雲の底から地面へ落ちる 1 本(と枝分かれ)を、始点・終点・乱数の種だけ VFX に渡して GPU に描かせる(折れ線は GPU が種から決める。毎フレームの確保なし)。
    /// 発生は決定的: 種から作る乱数で、間隔(平均 60/頻度 秒)・距離(1〜15 km、対数で一様)・方位を決める。
    /// 局所の枠は float だが、カメラから 15 km 以内なので精度は mm 単位(地球の中心からの座標は Logical の倍精度で持つ)。地球の丸みの落ち込み(距離²/2R)を終点へ足す。
    /// 閃光の強さ(0〜1)は 2 回のパルスで減衰し、シェーダーの全体値 _Earth2Flash にも書く(全画面の閃光 Earth2StormPass が読む)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Lightning:MonoBehaviour{
        private static readonly int StartId=Shader.PropertyToID("Start");
        private static readonly int EndId=Shader.PropertyToID("End");
        private static readonly int SeedId=Shader.PropertyToID("Seed");
        private static readonly int FlashId=Shader.PropertyToID("Flash");
        private static readonly int FlashGlobalId=Shader.PropertyToID("_Earth2Flash");

        /// <summary>稲妻が落ちる最短・最長の距離(m)。</summary>
        public const double MinimumDistanceMeters=1000,MaximumDistanceMeters=15000;
        /// <summary>雲の底の、地面からの高さ(m)。</summary>
        public const float CloudBaseMeters=2200f;
        /// <summary>閃光の長さ(秒)。</summary>
        public const float FlashSeconds=0.6f;

        [SerializeField] private VisualEffect effect;
        [SerializeField] private EarthOrbitCamera orbit;
        private float perMinute;
        private System.Random random=new System.Random(20261122);
        private double nextStrike=-1,elapsed,strikeTime=-100;
        private float flash;
        private bool hold;
        private double strikeDistance=MinimumDistanceMeters;
        private L.Transform logical;

        public void Configure(VisualEffect visualEffect,EarthOrbitCamera camera){this.effect=visualEffect;this.orbit=camera;}
        public VisualEffect Effect=>this.effect;
        /// <summary>1 分あたりの稲妻の数の平均。0 なら落とさない。</summary>
        public float PerMinute{get=>this.perMinute;set=>this.perMinute=Mathf.Max(0f,value);}
        /// <summary>今の閃光の強さ(0〜1)。</summary>
        public float Flash=>this.flash;
        /// <summary>撮影用: 閃光を最大のまま止める(稲妻を 1 つ落としてから使う)。</summary>
        public bool HoldFlash{get=>this.hold;set=>this.hold=value;}
        /// <summary>true の間は、乱数で稲妻を落とさない(脚本 <see cref="Earth2Cinematic"/> が <see cref="Strike"/> で落とす)。</summary>
        public bool Scripted{get;set;}

        private void LateUpdate(){this.Refresh(Time.deltaTime);}

        /// <summary>時間を進める(撮影の道具からも呼ぶ)。</summary>
        public void Refresh(float deltaSeconds){
            if(this.effect==null){return;}
            if(this.orbit==null){this.orbit=FindAnyObjectByType<EarthOrbitCamera>();}
            if(this.orbit==null){return;}
            this.elapsed+=deltaSeconds;
            bool allowed=this.orbit.AltitudeMeters<=Earth2Precipitation.MaximumAltitudeMeters;
            if(allowed&&!this.Scripted&&this.perMinute>0.0001f){
                if(this.nextStrike<0){this.nextStrike=this.elapsed+this.NextInterval();}
                if(this.elapsed>=this.nextStrike){
                    this.Strike(this.random.Next(),this.RandomDistance(),this.random.NextDouble()*360.0);
                    this.nextStrike=this.elapsed+this.NextInterval();
                }
            }
            this.flash=this.hold?1f:Profile((float)(this.elapsed-this.strikeTime));
            bool visible=allowed&&this.flash>0.001f;
            if(this.effect.enabled!=visible){this.effect.enabled=visible;}
            // 全画面の閃光の強さ: 遠い稲妻ほど弱い(1 km で 1 倍、15 km で 0.15 倍まで直線で下げる)。
            float reach=Mathf.Lerp(1f,0.15f,Mathf.Clamp01((float)((this.strikeDistance-MinimumDistanceMeters)/(MaximumDistanceMeters-MinimumDistanceMeters))));
            Shader.SetGlobalFloat(FlashGlobalId,allowed?this.flash*reach:0f);
            if(!visible){return;}
            Earth2Precipitation.PlaceHost(this.GetLogical(),this.orbit);
            this.effect.SetFloat(FlashId,this.flash);
        }

        /// <summary>稲妻が落ちた時に知らせる(水平の距離 m)。雷鳴(Earth2Audio)が、音の速さの遅れで鳴らす。</summary>
        public static event System.Action<double> Struck;

        /// <summary>稲妻を 1 つ落とす。distance はカメラからの水平の距離(m)、bearing は北からの方位(度)。</summary>
        public void Strike(int seed,double distanceMeters,double bearingDegrees){
            if(this.effect==null||this.orbit==null){return;}
            double rad=bearingDegrees*System.Math.PI/180.0;
            double x=distanceMeters*System.Math.Sin(rad),z=distanceMeters*System.Math.Cos(rad);
            // 局所の枠は、カメラの高さの水平面。地面は、カメラの下 AltitudeMeters、さらに丸みで距離²/2R だけ下がる。
            double drop=distanceMeters*distanceMeters/(2.0*Omni.Earth.EarthDefinition.RadiusMeters);
            float groundY=(float)(-this.orbit.AltitudeMeters-drop);
            var end=new Vector3((float)x,groundY,(float)z);
            var start=new Vector3(end.x+((float)this.random.NextDouble()-0.5f)*800f,groundY+CloudBaseMeters+(float)this.random.NextDouble()*400f,end.z+((float)this.random.NextDouble()-0.5f)*800f);
            this.effect.SetVector3(StartId,start);
            this.effect.SetVector3(EndId,end);
            this.effect.SetFloat(SeedId,(seed&0xffff)*0.0137f+1f);
            this.strikeTime=this.elapsed;
            this.strikeDistance=distanceMeters;
            Struck?.Invoke(distanceMeters);
        }

        // 閃光の強さ: 0.0 秒で立ち上がり、0.12 秒で 2 回目の強いパルス、その後に指数で減衰。
        public static float Profile(float t){
            if(t<0f||t>FlashSeconds){return 0f;}
            float first=t<0.05f?1f:Mathf.Exp(-(t-0.05f)*30f);
            float second=t>=0.12f?0.8f*Mathf.Exp(-(t-0.12f)*6f):0f;
            return Mathf.Clamp01(Mathf.Max(first,second));
        }

        private double NextInterval(){
            // 指数分布(平均 60/頻度 秒)。0 に近すぎる値は避ける。
            double mean=60.0/this.perMinute;
            return System.Math.Max(0.3,-System.Math.Log(1.0-this.random.NextDouble())*mean);
        }

        private double RandomDistance(){
            double u=this.random.NextDouble();
            return MinimumDistanceMeters*System.Math.Pow(MaximumDistanceMeters/MinimumDistanceMeters,u);
        }

        private L.Transform GetLogical(){
            if(this.logical==null){this.logical=this.GetComponent<L.Transform>();}
            return this.logical;
        }
    }
}
