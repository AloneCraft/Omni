using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Logical{
    /// <summary>
    /// ベイク再生とリアルタイム経路の切り替えを、シーケンス全体で1か所に集約するコンポーネントです。
    /// <para>
    /// <c>PlayableDirector</c>と同じGameObjectに付けます。ベイクトラックのミキサーは
    /// <c>CreateTrackMixer</c>に渡されるGameObjectからこのコンポーネントを見つけ、
    /// 「照合すべきGUID・ハッシュ」を受け取り、「今フレーム適用できたか」を報告します。
    /// </para>
    /// <para>
    /// 演出側（Director）はこの1点だけを見てフォールバックを判断できます。トラックごとに
    /// 判定が散らばると、カメラだけベイク・光源だけリアルタイムのような食い違った絵が
    /// 生まれるためです。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer", sourceAssembly: null, sourceClassName: "LogicalBakePlaybackController")]
    public sealed class BakePlaybackController:MonoBehaviour{
        /// <summary>1チャンネルぶんの直近の状態です。</summary>
        public readonly struct ChannelState{
            /// <summary>チャンネル識別子。</summary>
            public readonly string TargetPath;

            /// <summary>直近の評価でベイク済みサンプルを適用できたか。</summary>
            public readonly bool Applied;

            /// <summary>適用できなかった理由。</summary>
            public readonly Omni.Logical.PoseBakeRejection Rejection;

            /// <summary>状態を組み立てます。</summary>
            public ChannelState(string targetPath,bool applied,Omni.Logical.PoseBakeRejection rejection){
                this.TargetPath=targetPath;
                this.Applied=applied;
                this.Rejection=rejection;
            }
        }

        [SerializeField]private string m_ExpectedSceneGuid="";
        [SerializeField]private string m_ExpectedSourceGuid="";
        [SerializeField]private string m_ExpectedContentHash="";

        private readonly List<ChannelState> m_States=new List<ChannelState>(4);
        private Omni.Logical.PoseBakeRejection m_ExternalOverride=Omni.Logical.PoseBakeRejection.None;

        /// <summary>
        /// ベイク済み姿勢の適用を外部の都合で禁止します。
        /// <see cref="Omni.Logical.PoseBakeRejection.None"/>で解除します。
        /// </summary>
        public Omni.Logical.PoseBakeRejection ExternalOverride{
            get{
                return this.m_ExternalOverride;
            }
            set{
                this.m_ExternalOverride=value;
            }
        }

        /// <summary>照合するシーンGUID。空なら照合しません。</summary>
        public string ExpectedSceneGuid{
            get{
                return this.m_ExpectedSceneGuid;
            }
        }

        /// <summary>照合するシーケンスGUID。空なら照合しません。</summary>
        public string ExpectedSourceGuid{
            get{
                return this.m_ExpectedSourceGuid;
            }
        }

        /// <summary>照合する内容ハッシュ。空なら照合しません。</summary>
        public string ExpectedContentHash{
            get{
                return this.m_ExpectedContentHash;
            }
        }

        /// <summary>
        /// 照合に使う識別情報を設定します。シーン生成時とベイク生成時に書き込みます。
        /// </summary>
        /// <param name="sceneGuid">シーンのアセットGUID。</param>
        /// <param name="sourceGuid">シーケンス（Timelineアセット）のGUID。</param>
        /// <param name="contentHash">シーケンス内容と天体配置のハッシュ。</param>
        public void ConfigureExpectations(string sceneGuid,string sourceGuid,string contentHash){
            this.m_ExpectedSceneGuid=sceneGuid;
            this.m_ExpectedSourceGuid=sourceGuid;
            this.m_ExpectedContentHash=contentHash;
        }

        /// <summary>
        /// ミキサーが毎フレーム自分の状態を報告します。
        /// </summary>
        /// <param name="targetPath">チャンネル識別子。</param>
        /// <param name="applied">ベイク済みサンプルを適用できたか。</param>
        /// <param name="rejection">できなかった理由。</param>
        public void ReportChannel(string targetPath,bool applied,Omni.Logical.PoseBakeRejection rejection){
            for(int i=0;i<this.m_States.Count;i++){
                if(string.Equals(this.m_States[i].TargetPath,targetPath,StringComparison.Ordinal)){
                    this.m_States[i]=new ChannelState(targetPath,applied,rejection);
                    return;
                }
            }

            this.m_States.Add(new ChannelState(targetPath,applied,rejection));
        }

        /// <summary>報告済みのチャンネルが1つ以上あり、すべて適用できていればtrueです。</summary>
        public bool AllChannelsApplied{
            get{
                if(this.m_States.Count==0){
                    return false;
                }

                for(int i=0;i<this.m_States.Count;i++){
                    if(!this.m_States[i].Applied){
                        return false;
                    }
                }

                return true;
            }
        }

        /// <summary>
        /// 適用できなかったチャンネルのうち最初の理由を返します。すべて適用できていれば
        /// <see cref="Omni.Logical.PoseBakeRejection.None"/>です。
        /// </summary>
        public Omni.Logical.PoseBakeRejection FirstRejection{
            get{
                for(int i=0;i<this.m_States.Count;i++){
                    if(!this.m_States[i].Applied){
                        return this.m_States[i].Rejection;
                    }
                }

                return Omni.Logical.PoseBakeRejection.None;
            }
        }

        /// <summary>報告済みのチャンネル状態を返します。診断表示用です。</summary>
        public IReadOnlyList<ChannelState> ChannelStates{
            get{
                return this.m_States;
            }
        }

        /// <summary>
        /// 報告をすべて捨てます。ショーの切り替えやシークの直前に呼び、
        /// 前のシーケンスの状態が残らないようにします。
        /// </summary>
        public void ResetReports(){
            this.m_States.Clear();
        }
    }
}
