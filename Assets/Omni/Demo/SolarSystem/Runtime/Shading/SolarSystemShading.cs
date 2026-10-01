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

        private static readonly int ShadowsOffId=Shader.PropertyToID("_SolarShadowsOff");

        public SolarShadingData Data=>this.m_Data;

        /// <summary>検証用: 影（掩蔽・環の影・屈折光）を切った画面を撮り、影ありと比べるための切り替え。通常は影あり。</summary>
        public static void SetShadowsOff(bool off){Shader.SetGlobalFloat(ShadowsOffId,off?1f:0f);}
        /// <summary>SolarSystemSceneBuilder が同じ Scene の Director を設定します。</summary>
        public void Configure(SolarSystemDirector director){this.m_Director=director;}

        private void OnEnable(){this.Apply();}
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
                    this.m_EditSimulation=new SolarSystemSimulation(SolarSystemSimulation.MoonMassFractionFromCatalog());
                    this.m_EditSimulation.Evaluate(SolarTime.UtcToTtSeconds(EditEpochUtc));
                }
                frame=this.m_EditSimulation.Frame;
            }
            SolarShadingModel.Compute(frame,intensity,compensation,this.m_Data);
            Shader.SetGlobalVectorArray(SunId,this.m_Data.Sun);
            Shader.SetGlobalVectorArray(SunWorldId,this.m_Data.SunWorld);
            Shader.SetGlobalVectorArray(OccluderId,this.m_Data.Occluders);
        }
    }
}
