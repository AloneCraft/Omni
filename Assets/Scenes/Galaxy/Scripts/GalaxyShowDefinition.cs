using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// デモ1本分（ショットの並び）の定義です。Short/Standard/Longの3つを
    /// アセットとして持ち、Directorの再生対象を差し替えるだけで尺が切り替わります。
    /// </summary>
    [CreateAssetMenu(fileName="GalaxyShow",menuName="Omni/Galaxy/Show Definition")]
    public sealed class GalaxyShowDefinition:ScriptableObject{
        [SerializeField]private string m_DisplayName="Galaxy Show";
        [SerializeField]private GalaxyShot[] m_Shots=new GalaxyShot[0];
        [SerializeField]private AudioClip m_BackgroundMusic;
        [SerializeField]private float m_MusicVolume=0.7f;
        [SerializeField]private double m_MusicFadeOutSeconds=3.0;

        /// <summary>表示名（"Standard 75s" など）。</summary>
        public string DisplayName{
            get{
                return this.m_DisplayName;
            }
        }

        /// <summary>ショットの並び。時系列順です。</summary>
        public GalaxyShot[] Shots{
            get{
                return this.m_Shots;
            }
        }

        /// <summary>BGM。未設定でもデモは動きます（無音になるだけです）。</summary>
        public AudioClip BackgroundMusic{
            get{
                return this.m_BackgroundMusic;
            }
        }

        /// <summary>BGMの音量(0〜1)。</summary>
        public float MusicVolume{
            get{
                return this.m_MusicVolume;
            }
        }

        /// <summary>BGMをフェードアウトさせる秒数。時刻契約なのでdoubleで保持します。</summary>
        public double MusicFadeOutSeconds{
            get{
                return this.m_MusicFadeOutSeconds;
            }
        }

        /// <summary>デモ全体の尺（秒）。全ショットの尺の合計です。</summary>
        public double TotalDurationSeconds{
            get{
                double total=0.0;
                if(this.m_Shots!=null){
                    for(int i=0;i<this.m_Shots.Length;i++){
                        total+=this.m_Shots[i].DurationSeconds;
                    }
                }

                return total;
            }
        }

        /// <summary>
        /// 指定時刻がどのショットのどこに当たるかを求めます。ショットは隙間なく連続している前提です。
        /// </summary>
        /// <param name="timeSeconds">デモ開始からの経過秒。</param>
        /// <param name="shotIndex">見つかったショットの索引。範囲外なら最終ショットへ丸めます。</param>
        /// <param name="elapsedInShot">そのショット内での経過秒。</param>
        /// <param name="normalizedInShot">そのショット内での経過比率(0〜1)。</param>
        public bool TryResolveShot(double timeSeconds,out int shotIndex,out double elapsedInShot,out float normalizedInShot){
            shotIndex=-1;
            elapsedInShot=0.0;
            normalizedInShot=0.0f;
            if(this.m_Shots==null||this.m_Shots.Length==0){
                return false;
            }

            double cursor=0.0;
            for(int i=0;i<this.m_Shots.Length;i++){
                double duration=this.m_Shots[i].DurationSeconds;
                if(timeSeconds<cursor+duration||i==this.m_Shots.Length-1){
                    shotIndex=i;
                    double local=timeSeconds-cursor;
                    if(local<0.0){
                        local=0.0;
                    }

                    if(local>duration){
                        local=duration;
                    }

                    elapsedInShot=local;
                    if(duration>0.0){
                        normalizedInShot=(float)(local/duration);
                    }else{
                        normalizedInShot=1.0f;
                    }

                    return true;
                }

                cursor+=duration;
            }

            return false;
        }

        /// <summary>
        /// ショット配列を差し替えます。生成ツール（GalaxyShowAssetBuilder）から呼びます。
        /// </summary>
        /// <param name="displayName">表示名。</param>
        /// <param name="shots">時系列順のショット配列。</param>
        public void Configure(string displayName,GalaxyShot[] shots){
            this.m_DisplayName=displayName;
            this.m_Shots=shots;
        }

        /// <summary>
        /// BGMを設定します。取得した音源を後から差し替えるときにも使います。
        /// </summary>
        /// <param name="clip">BGMクリップ。nullなら無音。</param>
        /// <param name="volume">音量(0〜1)。</param>
        public void SetMusic(AudioClip clip,float volume){
            this.m_BackgroundMusic=clip;
            this.m_MusicVolume=volume;
        }
    }
}