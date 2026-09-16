using System;
using System.Globalization;
using Omni.Units;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// 事前生成WAV、字幕、立ち絵表示を同一の開始時刻へ結び付ける通信台本キューです。
    /// <para>
    /// この型は音声合成を行わず、<see cref="GeneratedWavAssetId"/>で資産台帳を引くだけです。
    /// そのためPlayerはVOICEVOX Engine・音声モデル・ネットワーク接続を必要としません。
    /// </para>
    /// </summary>
    [Serializable]
    public struct SaturnVoiceCue{
        [SerializeField]private string m_CueId;
        [SerializeField]private string m_StartSequenceSeconds;
        [SerializeField]private string m_DurationSeconds;
        [SerializeField]private string m_GeneratedWavAssetId;
        [TextArea(2,6)][SerializeField]private string m_Subtitle;
        [SerializeField]private float m_SubtitleFadeInSeconds;
        [SerializeField]private float m_SubtitleFadeOutSeconds;
        [Range(0.0f,1.0f)][SerializeField]private float m_Volume;
        [SerializeField]private bool m_ShowPortrait;

        /// <summary>台本上で一意なキューIDです。</summary>
        public string CueId{
            get{
                return this.m_CueId;
            }
        }

        /// <summary>通信開始を判定するSequenceTimeです。</summary>
        public double StartSequenceSeconds{
            get{
                return this.StartSequenceTime.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>通信開始を判定する固定精度SequenceTimeです。</summary>
        public Duration StartSequenceTime{
            get{
                return Duration.TryFromSeconds(this.m_StartSequenceSeconds,out Duration value)
                    ?value
                    :Duration.Zero;
            }
        }

        /// <summary>字幕と立ち絵を表示する長さです。</summary>
        public double DurationSeconds{
            get{
                return this.DisplayDuration.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>字幕と立ち絵を表示する固定精度の長さです。</summary>
        public Duration DisplayDuration{
            get{
                return Duration.TryFromSeconds(this.m_DurationSeconds,out Duration value)
                    ?value
                    :Duration.Zero;
            }
        }

        /// <summary>事前生成済みVOICEVOX WAVを指す資産台帳IDです。</summary>
        public string GeneratedWavAssetId{
            get{
                return this.m_GeneratedWavAssetId;
            }
        }

        /// <summary>同期表示する日本語字幕です。</summary>
        public string Subtitle{
            get{
                return this.m_Subtitle;
            }
        }

        /// <summary>字幕のフェードイン秒数です。</summary>
        public float SubtitleFadeInSeconds{
            get{
                return this.m_SubtitleFadeInSeconds;
            }
        }

        /// <summary>字幕のフェードアウト秒数です。</summary>
        public float SubtitleFadeOutSeconds{
            get{
                return this.m_SubtitleFadeOutSeconds;
            }
        }

        /// <summary>通信音量(0〜1)です。</summary>
        public float Volume{
            get{
                return this.m_Volume;
            }
        }

        /// <summary>このキューの間に立ち絵を見せるならtrueです。</summary>
        public bool ShowPortrait{
            get{
                return this.m_ShowPortrait;
            }
        }

        /// <summary>台本キューを生成します。Saturn Presentation Builderから使います。</summary>
        /// <param name="cueId">台本内で一意なID。</param>
        /// <param name="startSequenceSeconds">通信開始SequenceTime。</param>
        /// <param name="durationSeconds">字幕表示時間。</param>
        /// <param name="generatedWavAssetId">生成済みWAVの資産台帳ID。</param>
        /// <param name="subtitle">字幕本文。</param>
        /// <param name="volume">通信音量。</param>
        /// <returns>構成済みの通信台本キューです。</returns>
        public static SaturnVoiceCue Create(string cueId,double startSequenceSeconds,double durationSeconds,string generatedWavAssetId,string subtitle,float volume=1.0f){
            return new SaturnVoiceCue{
                m_CueId=cueId,
                m_StartSequenceSeconds=startSequenceSeconds.ToString("R",CultureInfo.InvariantCulture),
                m_DurationSeconds=durationSeconds.ToString("R",CultureInfo.InvariantCulture),
                m_GeneratedWavAssetId=generatedWavAssetId,
                m_Subtitle=subtitle,
                m_SubtitleFadeInSeconds=0.15f,
                m_SubtitleFadeOutSeconds=0.2f,
                m_Volume=Mathf.Clamp01(volume),
                m_ShowPortrait=true,
            };
        }

        /// <summary>指定時刻に字幕／立ち絵が表示中ならtrueです。</summary>
        /// <param name="sequenceTime">判定するSequenceTime。</param>
        /// <returns>このキューが表示範囲内ならtrueです。</returns>
        public bool IsActiveAt(double sequenceTime){
            return Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)&&this.IsActiveAt(fixedTime);
        }

        /// <summary>固定精度時刻に字幕／立ち絵が表示中ならtrueです。</summary>
        public bool IsActiveAt(Duration sequenceTime){
            Duration start=this.StartSequenceTime;
            Duration duration=this.DisplayDuration;
            return duration>Duration.Zero&&
                Duration.TryAdd(start,duration,out Duration end)&&
                sequenceTime>=start&&sequenceTime<end;
        }

        /// <summary>指定時刻における字幕のフェード係数を返します。</summary>
        /// <param name="sequenceTime">評価するSequenceTime。</param>
        /// <returns>表示していなければ0、完全表示なら1です。</returns>
        public float EvaluateSubtitleAlpha(double sequenceTime){
            return Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)
                ?this.EvaluateSubtitleAlpha(fixedTime)
                :0.0f;
        }

        /// <summary>固定精度時刻における字幕フェード係数を返します。</summary>
        public float EvaluateSubtitleAlpha(Duration sequenceTime){
            if(!this.IsActiveAt(sequenceTime)){
                return 0.0f;
            }

            Duration start=this.StartSequenceTime;
            if(!Duration.TrySubtract(sequenceTime,start,out Duration elapsed)||
                !Duration.TryAdd(start,this.DisplayDuration,out Duration end)||
                !Duration.TrySubtract(end,sequenceTime,out Duration remaining)||
                !elapsed.TryToSecondsFloat(out float elapsedSeconds)||
                !remaining.TryToSecondsFloat(out float remainingSeconds)){
                return 0.0f;
            }

            float fadeIn=this.m_SubtitleFadeInSeconds<=0.0f?1.0f:Mathf.Clamp01(elapsedSeconds/this.m_SubtitleFadeInSeconds);
            float fadeOut=this.m_SubtitleFadeOutSeconds<=0.0f?1.0f:Mathf.Clamp01(remainingSeconds/this.m_SubtitleFadeOutSeconds);
            return Mathf.Min(fadeIn,fadeOut);
        }
    }
}
