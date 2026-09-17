using System;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// 1つの台本キューに対する話者固有のWAV・字幕・立ち絵設定です。
    /// <para>
    /// <see cref="VoicePresentationProfileAsset"/>がこの配列を持つことで、同じ
    /// <see cref="SaturnPresentationDefinition"/>を保ったまま、話者差し替え時に生成WAVと
    /// 字幕表現を一括で入れ替えられます。WAVは資産台帳IDだけで参照します。
    /// </para>
    /// </summary>
    [Serializable]
    public sealed class VoicePresentationLine{
        [SerializeField]private string m_CueId="";
        [SerializeField]private string m_GeneratedWavAssetId="";
        [TextArea(2,6)][SerializeField]private string m_Subtitle="";
        [Range(0.0f,1.0f)][SerializeField]private float m_Volume=1.0f;
        [SerializeField]private bool m_ShowPortrait=true;

        /// <summary>対応する台本キューIDです。</summary>
        public string CueId{
            get{
                return this.m_CueId;
            }
        }

        /// <summary>事前生成VOICEVOX WAVの資産台帳IDです。</summary>
        public string GeneratedWavAssetId{
            get{
                return this.m_GeneratedWavAssetId;
            }
        }

        /// <summary>この話者プロフィールで表示する字幕です。</summary>
        public string Subtitle{
            get{
                return this.m_Subtitle;
            }
        }

        /// <summary>この話者プロフィールで再生する音量です。</summary>
        public float Volume{
            get{
                return this.m_Volume;
            }
        }

        /// <summary>この通信中に立ち絵を出すならtrueです。</summary>
        public bool ShowPortrait{
            get{
                return this.m_ShowPortrait;
            }
        }
    }
}
