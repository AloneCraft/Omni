using UnityEngine;
using Omni.Earth;

namespace Omni.Earth2{
    /// <summary>天候のプリセット。</summary>
    public enum Earth2WeatherPreset{
        /// <summary>晴れ(雲は地球の画像のまま)。</summary>
        Clear=0,
        /// <summary>薄曇り(雲が少し多く、霞が少し出る)。</summary>
        Hazy=1,
        /// <summary>曇り(雲が厚く、太陽の光が弱い)。</summary>
        Overcast=2,
        /// <summary>霧(地面のすぐ上が濃い)。</summary>
        Fog=3,
        /// <summary>夕焼け(太陽が低く、霞が少し)。</summary>
        Sunset=4,
        /// <summary>朝霧(太陽が低く、谷に霧)。</summary>
        MorningMist=5,
        /// <summary>雲なし(検証用。地表の色だけを見る)。</summary>
        NoClouds=6,
        /// <summary>雨(厚い雲、弱い霧、降水の強さ 0.55)。</summary>
        Rain=7,
        /// <summary>嵐(暗く厚い雲、強い雨、強い風)。</summary>
        Storm=8,
        /// <summary>雷雨(嵐に、1 分に約 12 回の稲妻)。</summary>
        Thunderstorm=9,
    }

    /// <summary>
    /// Earth2 の天候(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「自然らしさ」)。雲の濃さの倍率・地面のすぐ上の霧・谷の霞・太陽の高さ(時刻)を、プリセットでまとめて切り替える。
    /// 空・雲・霧の描き方は今の Earth の <see cref="EarthSkyRenderer"/> のまま(物理の値の大気)で、ここは値を渡すだけ。値は推測を含む初期値。
    /// 太陽の向きは、見ている場所(カメラの足元)から見た高度角で決め、方位は変えない(夕焼けでも地表の向きは変わる)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Weather:MonoBehaviour{
        /// <summary>プリセットの値。</summary>
        public readonly struct Values{
            public readonly float CloudDensity,GroundHazePerKm,ValleyHazePerKm,CoverageBoost;
            /// <summary>雲の描き方を殻に固定するか(曇り。立体の雲は被覆の加算を受け付けず、空が一面の雲にならないため)。false なら場面のまま。</summary>
            public readonly bool ShellClouds;
            /// <summary>降水の強さ(0〜1)と、風(局所の水平の m/s。x = 東、z = 北)。</summary>
            public readonly float Precipitation;
            public readonly Vector3 Wind;
            /// <summary>1 分あたりの稲妻の数の平均。</summary>
            public readonly float LightningPerMinute;
            /// <summary>嵐の暗さ(0〜1。表現上の係数。Earth2Storm の後処理)。</summary>
            public readonly float Darkness;
            /// <summary>太陽の高度角(度。見ている場所の地平線から。負なら使わず、場面のまま)。</summary>
            public readonly float SunElevation;
            public Values(float cloudDensity,float groundHazePerKm,float valleyHazePerKm,float sunElevation,float coverageBoost=0f,bool shellClouds=false,float precipitation=0f,Vector3 wind=default,float lightningPerMinute=0f,float darkness=0f){
                this.CloudDensity=cloudDensity;this.GroundHazePerKm=groundHazePerKm;this.ValleyHazePerKm=valleyHazePerKm;this.SunElevation=sunElevation;this.CoverageBoost=coverageBoost;this.ShellClouds=shellClouds;
                this.Precipitation=precipitation;this.Wind=wind;this.LightningPerMinute=lightningPerMinute;this.Darkness=darkness;
            }
        }

        /// <summary>プリセットの値(雲の濃さ・地面の霧・谷の霞・太陽の高度角)。</summary>
        public static Values Resolve(Earth2WeatherPreset preset){
            switch(preset){
                case Earth2WeatherPreset.Hazy:return new Values(1.6f,1.4f,0.20f,-1f,0.25f);
                case Earth2WeatherPreset.Overcast:return new Values(2.0f,1.2f,0.16f,-1f,0.95f,true);
                case Earth2WeatherPreset.Fog:return new Values(1.2f,9.0f,0.9f,-1f);
                case Earth2WeatherPreset.Sunset:return new Values(1.1f,1.2f,0.16f,6f);
                case Earth2WeatherPreset.MorningMist:return new Values(0.9f,5.0f,0.7f,10f);
                case Earth2WeatherPreset.NoClouds:return new Values(0f,0f,0f,-1f);
                case Earth2WeatherPreset.Rain:return new Values(2.0f,2.0f,0.20f,40f,0.65f,true,0.55f,new Vector3(3f,0f,1f),0f,0.25f);
                case Earth2WeatherPreset.Thunderstorm:return new Values(3.0f,3.0f,0.30f,25f,0.7f,true,1.0f,new Vector3(9f,0f,3f),12f,0.55f);
                case Earth2WeatherPreset.Storm:return new Values(3.0f,3.0f,0.30f,25f,0.7f,true,1.0f,new Vector3(9f,0f,3f),0f,0.55f);
                default:return new Values(1.0f,1.0f,0.1f,-1f);
            }
        }

        [SerializeField] private Earth2WeatherPreset preset=Earth2WeatherPreset.Clear;
        [SerializeField] private EarthSkyRenderer sky;
        [SerializeField] private Light sun;

        private Earth2WeatherPreset applied=(Earth2WeatherPreset)(-1);
        private Quaternion defaultSunRotation;
        private bool defaultSunKnown;

        /// <summary>天候。値を入れた時点で適用する(編集中の画面では Update が毎フレームは呼ばれないので、撮影の道具が使えるように)。</summary>
        public Earth2WeatherPreset Preset{get=>this.preset;set{this.preset=value;this.Refresh();}}
        public void Configure(EarthSkyRenderer skyRenderer,Light sunLight){this.sky=skyRenderer;this.sun=sunLight;}

        private static readonly int ShellKmId=Shader.PropertyToID("_EarthCloudShellKm");
        /// <summary>雲の殻の高さ(海面から km)。3 km だと、高原(約 4〜5 km)やヒマラヤ(約 8 km)が殻を突き抜けて、雲が等高線に沿って切れて見えた(2026-11-23)。</summary>
        public const float CloudShellKm=7f;

        private void OnEnable(){this.applied=(Earth2WeatherPreset)(-1);Shader.SetGlobalFloat(ShellKmId,CloudShellKm);}

        private void OnDisable(){
            Shader.SetGlobalFloat(ShellKmId,0f);
            // 切るときは、場面の値へ戻す(既定は晴れ)。
            if(this.sky!=null){Apply(this.sky,Resolve(Earth2WeatherPreset.Clear));}
            if(this.sun!=null&&this.defaultSunKnown){this.sun.transform.rotation=this.defaultSunRotation;}
            this.defaultSunKnown=false;
        }

        // 太陽の高度角は、カメラの足元から見た角度なので、カメラが動くたびに当て直す(夕焼け・朝霧のとき)。
        private void Update(){this.Refresh();this.KeepSunElevation();}

        private void KeepSunElevation(){
            if(this.sun==null||!this.defaultSunKnown){return;}
            Values values=Resolve(this.preset);
            if(values.SunElevation<0){return;}
            // 強さに応じて、場面の太陽の高度角(見ている場所から)から、プリセットの高度角へつなぐ。
            float s=this.Strength();
            this.AimSun(s>=0.999f?values.SunElevation:Mathf.Lerp(this.DefaultSunElevation(),values.SunElevation,s));
        }

        private float DefaultSunElevation(){
            Omni.Earth.Demo.EarthOrbitCamera camera=this.orbit;
            if(camera==null){return 30f;}
            Omni.Earth.EarthDefinition.Direction(camera.LatitudeDegrees,camera.LongitudeDegrees,out double ux,out double uy,out double uz);
            Vector3 up=this.transform.rotation*new Vector3((float)ux,(float)uy,(float)uz);
            Vector3 toSun=-(this.defaultSunRotation*Vector3.forward);
            return Mathf.Asin(Mathf.Clamp(Vector3.Dot(toSun.normalized,up),-1f,1f))*Mathf.Rad2Deg;
        }

        // 編集中の画面では Update が毎フレームは呼ばれないので、撮影の道具などが、カメラを動かした後に呼ぶ。
        public void Refit(){this.Refresh();this.KeepSunElevation();}

        // 天候の効きの強さ(0〜1)。地面から 30 km より低ければ 1、600 km より高ければ 0(宇宙からは地球の画像のままの晴れ)。間は高さの対数で滑らかにつなぐ。
        // 1 つの天候が惑星全体を覆うと惑星に見えず、降りる途中で突然始まる(2026-11-23)ので、高さで連続に効かせる。
        public const double FullStrengthAltitudeMeters=30000,NoStrengthAltitudeMeters=600000;
        /// <summary>雨は、この高さより低いと降水の強さのまま、<see cref="Earth2Precipitation.MaximumAltitudeMeters"/> で 0 になる(雲の底から上へ向かって薄れる)。</summary>
        public const double RainFullAltitudeMeters=700;
        private Omni.Earth.Demo.EarthOrbitCamera orbit;
        private float appliedStrength=-1f,appliedRain=-1f,appliedHaze=-1f;

        /// <summary>天候全体の強さの倍率(0〜1)。脚本(Earth2Cinematic)が、嵐が来て去るのを見せるために動かす。既定は 1。</summary>
        public float Intensity{get;set;}=1f;

        /// <summary>今のカメラの高さでの天候の強さ(高さの効き × <see cref="Intensity"/>)。</summary>
        public float Strength()=>this.AltitudeStrength()*Mathf.Clamp01(this.Intensity);

        private float AltitudeStrength(){
            if(this.orbit==null){this.orbit=FindAnyObjectByType<Omni.Earth.Demo.EarthOrbitCamera>();}
            if(this.orbit==null){return 1f;}
            double altitude=System.Math.Max(this.orbit.AltitudeMeters,1.0);
            double t=(System.Math.Log10(altitude)-System.Math.Log10(FullStrengthAltitudeMeters))/(System.Math.Log10(NoStrengthAltitudeMeters)-System.Math.Log10(FullStrengthAltitudeMeters));
            t=System.Math.Min(System.Math.Max(t,0.0),1.0);
            return (float)(1.0-t*t*(3.0-2.0*t));
        }

        /// <summary>霧・霞の効き(0〜1)。霧は地面近くの現象なので、地面から 5 km 以下で 1、40 km 以上で 0(高い所から見下ろすと、長い視線の全部が霧に埋まり、地面が空の色に塗りつぶされる。2026-11-23)。</summary>
        public float HazeStrength(){
            if(this.orbit==null){this.orbit=FindAnyObjectByType<Omni.Earth.Demo.EarthOrbitCamera>();}
            if(this.orbit==null){return Mathf.Clamp01(this.Intensity);}
            double altitude=System.Math.Max(this.orbit.AltitudeMeters,1.0);
            double t=(System.Math.Log10(altitude)-System.Math.Log10(5000.0))/(System.Math.Log10(40000.0)-System.Math.Log10(5000.0));
            t=System.Math.Min(System.Math.Max(t,0.0),1.0);
            return (float)(1.0-t*t*(3.0-2.0*t))*Mathf.Clamp01(this.Intensity);
        }

        private float RainFade(){
            if(this.orbit==null){return 1f;}
            double t=(this.orbit.AltitudeMeters-RainFullAltitudeMeters)/(Earth2Precipitation.MaximumAltitudeMeters-RainFullAltitudeMeters);
            t=System.Math.Min(System.Math.Max(t,0.0),1.0);
            return (float)(1.0-t*t*(3.0-2.0*t));
        }

        /// <summary>晴れと、プリセットの値を、強さ s でつないだ値。</summary>
        public static Values Blend(Earth2WeatherPreset preset,float s,float hazeStrength=-1f){
            float hs=hazeStrength<0f?s:hazeStrength;
            Values clear=Resolve(Earth2WeatherPreset.Clear),target=Resolve(preset);
            if(s>=0.999f){return target;}
            // 雲の被覆は 2 乗で足す(高い所では地球の画像の雲が見え、雲が一面の灰色の板に見えない)。
            float cover=s*s;
            return new Values(
                Mathf.Lerp(clear.CloudDensity,target.CloudDensity,cover),Mathf.Lerp(clear.GroundHazePerKm,target.GroundHazePerKm,hs),Mathf.Lerp(clear.ValleyHazePerKm,target.ValleyHazePerKm,hs),
                target.SunElevation,Mathf.Lerp(clear.CoverageBoost,target.CoverageBoost,cover),target.ShellClouds&&s>0.02f,
                target.Precipitation*cover,target.Wind,target.LightningPerMinute*cover,target.Darkness*s);
        }

        private void Refresh(){
            if(this.sky==null){this.sky=this.GetComponent<EarthSkyRenderer>();}
            if(this.sky==null){return;}
            if(this.sun==null){this.sun=this.sky.Sun;}
            float strength=this.Strength(),rain=this.RainFade(),haze=this.HazeStrength();
            if(this.applied==this.preset&&Mathf.Abs(strength-this.appliedStrength)<0.004f&&Mathf.Abs(rain-this.appliedRain)<0.004f&&Mathf.Abs(haze-this.appliedHaze)<0.004f){return;}
            this.applied=this.preset;this.appliedStrength=strength;this.appliedRain=rain;this.appliedHaze=haze;
            Values values=Blend(this.preset,strength,haze);
            Apply(this.sky,values,rain);
            if(this.sun!=null){
                if(!this.defaultSunKnown){this.defaultSunRotation=this.sun.transform.rotation;this.defaultSunKnown=true;}
                if(Resolve(this.preset).SunElevation<0){this.sun.transform.rotation=this.defaultSunRotation;}else{this.KeepSunElevation();}
            }
        }

        private static readonly int FogId=Shader.PropertyToID("_Earth2Fog");
        private static readonly int WetnessId=Shader.PropertyToID("_Earth2Wetness");

        private static void Apply(EarthSkyRenderer sky,in Values values,float rainFade=1f){
            // 曇りは殻の雲に固定し、それ以外は場面の描き方(既定 Auto)へ戻す。
            sky.CloudMode=values.ShellClouds?EarthCloudMode.Shell:EarthCloudMode.Auto;
            sky.CloudDensity=values.CloudDensity;sky.GroundHazePerKm=values.GroundHazePerKm;sky.ValleyHazePerKm=values.ValleyHazePerKm;sky.CloudCoverageBoost=values.CoverageBoost;
            // 地表の霧(Earth2Surface.hlsl の _Earth2Fog)。晴れ(既定)は霧なし(w = 0)で、地表の色は変わらない。
            bool fog=values.GroundHazePerKm>1.05f||values.ValleyHazePerKm>0.11f;
            Shader.SetGlobalVector(FogId,fog?new Vector4(values.GroundHazePerKm,0.15f,values.ValleyHazePerKm,1f):Vector4.zero);
            // 降水(雨の VFX)。無ければ何もしない(雨の資産が無い場面でも天候は動く)。
            // 地面の濡れは天候の強さに従う(雨粒と違い、雲の上から見ても地面は濡れたまま)。雨粒だけ、雲の底から上へ向かって薄れる。
            Shader.SetGlobalFloat(WetnessId,values.Precipitation);
            var precipitation=FindAnyObjectByType<Earth2Precipitation>();
            if(precipitation!=null){precipitation.Intensity=values.Precipitation*rainFade;precipitation.Wind=values.Wind;}
            var lightning=FindAnyObjectByType<Earth2Lightning>();
            if(lightning!=null){lightning.PerMinute=values.LightningPerMinute;}
            var storm=FindAnyObjectByType<Earth2Storm>();
            if(storm!=null){storm.Darkness=values.Darkness;}
        }

        // 太陽を、今のカメラの足元から見て高度角 elevation(度)にする。方位は元の太陽の向きの、地面に沿う成分のまま。
        private void AimSun(float elevation){
            // 鉛直は、カメラの緯度・経度から作る(カメラの Unity の位置は表示用の小さな値で、Radial の Logical の位置が正本のため、位置から求めると鉛直が合わない。2026-11-22)。
            Omni.Earth.Demo.EarthOrbitCamera orbit=Camera.main!=null?Camera.main.GetComponent<Omni.Earth.Demo.EarthOrbitCamera>():FindAnyObjectByType<Omni.Earth.Demo.EarthOrbitCamera>();
            if(orbit==null){return;}
            Omni.Earth.EarthDefinition.Direction(orbit.LatitudeDegrees,orbit.LongitudeDegrees,out double ux,out double uy,out double uz);
            Vector3 up=this.transform.rotation*new Vector3((float)ux,(float)uy,(float)uz);
            Vector3 toSun=-(this.defaultSunRotation*Vector3.forward);
            Vector3 horizontal=toSun-up*Vector3.Dot(toSun,up);
            if(horizontal.sqrMagnitude<1e-6f){horizontal=Vector3.Cross(up,Vector3.right);}
            horizontal.Normalize();
            float rad=elevation*Mathf.Deg2Rad;
            Vector3 aimed=horizontal*Mathf.Cos(rad)+up*Mathf.Sin(rad);
            this.sun.transform.rotation=Quaternion.LookRotation(-aimed,up);
        }
    }
}
