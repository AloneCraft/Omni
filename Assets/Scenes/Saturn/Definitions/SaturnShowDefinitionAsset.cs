using System;
using Omni.Localization;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// Standard 180秒ショーのAuthoring値を保持し、不変な<see cref="SaturnShowDefinition"/>へ変換します。
    /// Scene: <c>Assets/Scenes/Saturn/Saturn.unity</c> のShow Controllerが同じ時刻契約を使います。
    /// </summary>
    [CreateAssetMenu(fileName="SaturnShowDefinition",menuName="Omni/Saturn/Show Definition")]
    public sealed class SaturnShowDefinitionAsset:ScriptableObject{
        [SerializeField]private double m_DurationSeconds=180.0;
        [SerializeField]private double m_MissionSecondsPerSequenceSecond=1000.0;
        [SerializeField]private double m_MissionStartSeconds;
        [SerializeField]private double m_RingPresentationAngularVelocityRadiansPerSecond=0.00015;

        /// <summary>ショー尺（秒）です。v1は180秒です。</summary>
        public double DurationSeconds{
            get{
                return this.m_DurationSeconds;
            }
        }

        /// <summary>Sequence秒からmission秒へ変換する倍率です。</summary>
        public double MissionSecondsPerSequenceSecond{
            get{
                return this.m_MissionSecondsPerSequenceSecond;
            }
        }

        /// <summary>SequenceTime=0に対応するmission秒です。</summary>
        public double MissionStartSeconds{
            get{
                return this.m_MissionStartSeconds;
            }
        }

        /// <summary>Macroリング演出の回転角速度（rad/mission秒）です。</summary>
        public double RingPresentationAngularVelocityRadiansPerSecond{
            get{
                return this.m_RingPresentationAngularVelocityRadiansPerSecond;
            }
        }

        /// <summary>
        /// Authoring値を検証して不変のショー定義へ変換します。
        /// </summary>
        /// <param name="definition">成功時のショー定義。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>変換に成功した場合はtrue。</returns>
        public bool TryCreateCoreDefinition(out SaturnShowDefinition definition,out string error){
            definition=null;
            error=string.Empty;
            try{
                definition=new SaturnShowDefinition(
                    this.m_DurationSeconds,
                    this.m_MissionSecondsPerSequenceSecond,
                    this.m_MissionStartSeconds,
                    this.m_RingPresentationAngularVelocityRadiansPerSecond);
                return true;
            }catch(ArgumentException exception){
                error=OmniL10n.Tr("The Saturn show definition is invalid: {0}",exception.Message);
                return false;
            }
        }

        /// <summary>
        /// Saturn Scene BuilderとEditModeテストがショーAuthoring値を原子的に設定します。
        /// </summary>
        /// <param name="durationSeconds">ショー尺（秒）。</param>
        /// <param name="missionSecondsPerSequenceSecond">Sequence秒からmission秒への倍率。</param>
        /// <param name="missionStartSeconds">開始mission秒。</param>
        /// <param name="ringPresentationAngularVelocityRadiansPerSecond">Macroリング角速度（rad/mission秒）。</param>
        public void ConfigureForEditor(double durationSeconds,double missionSecondsPerSequenceSecond,double missionStartSeconds,double ringPresentationAngularVelocityRadiansPerSecond){
            this.m_DurationSeconds=durationSeconds;
            this.m_MissionSecondsPerSequenceSecond=missionSecondsPerSequenceSecond;
            this.m_MissionStartSeconds=missionStartSeconds;
            this.m_RingPresentationAngularVelocityRadiansPerSecond=ringPresentationAngularVelocityRadiansPerSecond;
        }
    }
}
