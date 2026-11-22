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
    }

    /// <summary>
    /// Earth2 の天候(Docs/Plans/0.2.0/Earth2Design.md の「自然らしさ」)。雲の濃さの倍率・地面のすぐ上の霧・谷の霞・太陽の高さ(時刻)を、プリセットでまとめて切り替える。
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
            /// <summary>太陽の高度角(度。見ている場所の地平線から。負なら使わず、場面のまま)。</summary>
            public readonly float SunElevation;
            public Values(float cloudDensity,float groundHazePerKm,float valleyHazePerKm,float sunElevation,float coverageBoost=0f,bool shellClouds=false){
                this.CloudDensity=cloudDensity;this.GroundHazePerKm=groundHazePerKm;this.ValleyHazePerKm=valleyHazePerKm;this.SunElevation=sunElevation;this.CoverageBoost=coverageBoost;this.ShellClouds=shellClouds;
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

        private void OnEnable(){this.applied=(Earth2WeatherPreset)(-1);}

        private void OnDisable(){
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
            if(values.SunElevation>=0){this.AimSun(values.SunElevation);}
        }

        // 編集中の画面では Update が毎フレームは呼ばれないので、撮影の道具などが、カメラを動かした後に呼ぶ。
        public void Refit(){this.Refresh();this.KeepSunElevation();}

        private void Refresh(){
            if(this.sky==null){this.sky=this.GetComponent<EarthSkyRenderer>();}
            if(this.sky==null){return;}
            if(this.sun==null){this.sun=this.sky.Sun;}
            if(this.applied==this.preset){return;}
            this.applied=this.preset;
            Values values=Resolve(this.preset);
            Apply(this.sky,values);
            if(this.sun!=null){
                if(!this.defaultSunKnown){this.defaultSunRotation=this.sun.transform.rotation;this.defaultSunKnown=true;}
                if(values.SunElevation>=0){this.AimSun(values.SunElevation);}else{this.sun.transform.rotation=this.defaultSunRotation;}
            }
        }

        private static readonly int FogId=Shader.PropertyToID("_Earth2Fog");

        private static void Apply(EarthSkyRenderer sky,in Values values){
            // 曇りは殻の雲に固定し、それ以外は場面の描き方(既定 Auto)へ戻す。
            sky.CloudMode=values.ShellClouds?EarthCloudMode.Shell:EarthCloudMode.Auto;
            sky.CloudDensity=values.CloudDensity;sky.GroundHazePerKm=values.GroundHazePerKm;sky.ValleyHazePerKm=values.ValleyHazePerKm;sky.CloudCoverageBoost=values.CoverageBoost;
            // 地表の霧(Earth2Surface.hlsl の _Earth2Fog)。晴れ(既定)は霧なし(w = 0)で、地表の色は変わらない。
            bool fog=values.GroundHazePerKm>1.05f||values.ValleyHazePerKm>0.11f;
            Shader.SetGlobalVector(FogId,fog?new Vector4(values.GroundHazePerKm,0.15f,values.ValleyHazePerKm,1f):Vector4.zero);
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
