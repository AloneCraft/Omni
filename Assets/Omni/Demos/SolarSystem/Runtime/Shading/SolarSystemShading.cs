using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>
    /// 天体の照明・影の入力（<see cref="SolarShadingModel"/>）を毎フレーム1回、shader の global 配列へ書きます（SolarBodyLit が読む）。
    /// Play 中は SolarSystemDirector の暦の結果を使い、Edit モード（保存された姿勢を見るとき）は <see cref="EditEpochUtc"/> の暦を評価します。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(-90)]
    public sealed class SolarSystemShading:MonoBehaviour{
        private static readonly int SunId=Shader.PropertyToID("_SolarSun");
        private static readonly int SunWorldId=Shader.PropertyToID("_SolarSunWorld");
        private static readonly int OccluderId=Shader.PropertyToID("_SolarOcc");
        /// <summary>Edit モードで評価する時刻（SolarSystemSceneBuilder.BuildEpochUtc と同じ）。</summary>
        public static readonly DateTime EditEpochUtc=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private double m_IntensityAt1Au=SolarSystemLighting.DefaultIntensityAt1Au;
        [SerializeField]private double m_ExposureCompensation=SolarSystemLighting.DefaultExposureCompensation;
        private readonly SolarShadingData m_Data=new SolarShadingData();
        private SolarSystemSimulation m_EditSimulation;

        /// <summary>大きさ比較の光の向き（天体から光源へ、Unity 座標）: カメラ側（−Z）の左（−X）の上（+Y）。</summary>
        public static readonly Double3 CompareLightDirection=new Double3(-0.55,0.35,-0.75);
        private static readonly int ShadowsOffId=Shader.PropertyToID("_SolarShadowsOff");
        private static readonly int ValidId=Shader.PropertyToID("_SolarShadingValid");

        public SolarShadingData Data=>this.m_Data;
        /// <summary>照明の配列を書いたか(_SolarShadingValid)。無効の間、地表の shader は照明を作らず診断色を出し、地表は有効にしない(Fail Closed)。</summary>
        public bool Valid{get;private set;}

        /// <summary>編集 Scene の選択小天体描画が現在の設定を読む。既定値への代用は行わない。</summary>
        public bool TryGetEditLighting(out double intensity,out double compensation){
            intensity=this.m_IntensityAt1Au;compensation=this.m_ExposureCompensation;
            return !Application.isPlaying&&this.isActiveAndEnabled&&double.IsFinite(intensity)&&intensity>0&&double.IsFinite(compensation);
        }

        /// <summary>検証用: 影（掩蔽・環の影・屈折光）を切った画面を撮り、影ありと比べるための切り替え。通常は影あり。</summary>
        public static void SetShadowsOff(bool off){Shader.SetGlobalFloat(ShadowsOffId,off?1f:0f);}
        /// <summary>SolarSystemSceneBuilder が同じ Scene の Director を設定します。</summary>
        public void Configure(SolarSystemDirector director){this.m_Director=director;}

        private void OnEnable(){this.Apply();}
        private void OnDisable(){this.Valid=false;Shader.SetGlobalFloat(ValidId,0f);}
        private void Update(){this.Apply();}

        /// <summary>現在の暦の配置で global 配列を更新します。</summary>
        public void Apply(){
            SolarSystemFrame frame=null;
            double intensity=this.m_IntensityAt1Au,compensation=this.m_ExposureCompensation;
            if(Application.isPlaying&&this.m_Director!=null&&this.m_Director.Started&&this.m_Director.Simulation!=null){
                frame=this.m_Director.Simulation.Frame;
                intensity=this.m_Director.Lighting.IntensityAt1Au;compensation=this.m_Director.Lighting.ExposureCompensation;
            }else{
                if(this.m_EditSimulation==null){
                    this.m_EditSimulation=new SolarSystemSimulation(SolarSystemSimulation.MoonMassFractionFromCatalog(this.m_Director?.CelestialCatalog));
                    this.m_EditSimulation.Evaluate(SolarTime.UtcToTtSeconds(EditEpochUtc));
                }
                frame=this.m_EditSimulation.Frame;
            }
            bool compare=Application.isPlaying&&this.m_Director!=null&&this.m_Director.CompareActive;
#if UNITY_EDITOR
            if(!Application.isPlaying&&this.m_Director!=null)compare=this.m_Director.EditCompareActive;
#endif
            if(compare){
                // 大きさ比較: 並べた天体を同じ向き（手前の左上から）・同じ強さで照らす。
                SolarShadingModel.ComputeUniform(frame,CompareLightDirection,intensity,this.m_Data);
            }else{
                SolarShadingModel.Compute(frame,intensity,compensation,this.m_Data);
            }
            Shader.SetGlobalVectorArray(SunId,this.m_Data.Sun);
            Shader.SetGlobalVectorArray(SunWorldId,this.m_Data.SunWorld);
            Shader.SetGlobalVectorArray(OccluderId,this.m_Data.Occluders);
            this.Valid=true;Shader.SetGlobalFloat(ValidId,1f);
        }
    }
}
