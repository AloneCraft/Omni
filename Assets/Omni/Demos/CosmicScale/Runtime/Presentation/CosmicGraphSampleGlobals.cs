using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.CosmicScale{
    /// <summary>
    /// Shader Graph の見本の Scene（Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples）で、比べる手書きの CosmicScale のシェーダーへ
    /// shader の global（表示の重み・発光・時間・主光源・空）を書きます。CosmicScale Director の代わりで、全ての天体を表示の重み 1・発光 1 にし、
    /// 時間は Graph の Time ノードと同じ値（URP が描画ごとに設定する時間: Play 中は Time.time、Edit モードは Time.realtimeSinceStartup）にします。
    /// 描画の直前に毎回書くので、Edit モードでも Graph 版と同じ時刻の絵になります。
    /// 星雲は、写真から焼いた密度や板（CosmicGuidedCards）ではなく、解析的な手続き生成の体積（CosmicRingNebula など）で描かせます
    /// （Graph の見本と同じ方式で比べるため。焼いた密度を使わない描き方は、compute shader が使えない環境の CosmicScale と同じ）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class CosmicGraphSampleGlobals:MonoBehaviour{
        private static readonly int GuideCardsId=Shader.PropertyToID("_CosmicGuideCards");
        private static readonly int BakedId=Shader.PropertyToID("_CosmicVolumeBaked");
        private CosmicShotState m_State;
        private float m_PreviousGuideCards,m_PreviousBaked;
        private readonly Vector4[] m_Buffer=new Vector4[CosmicScaleDirector.MaxBodies];

        private void OnEnable(){
            // 外したら元へ戻します（同じ Editor で後から開く CosmicScale の Edit Mode の見た目を変えないため）。
            this.m_PreviousGuideCards=Shader.GetGlobalFloat(GuideCardsId);this.m_PreviousBaked=Shader.GetGlobalFloat(BakedId);
            RenderPipelineManager.beginContextRendering+=this.OnBeginContextRendering;
            this.Write();
        }

        private void OnDisable(){
            RenderPipelineManager.beginContextRendering-=this.OnBeginContextRendering;
            Shader.SetGlobalFloat(GuideCardsId,this.m_PreviousGuideCards);Shader.SetGlobalFloat(BakedId,this.m_PreviousBaked);
        }

        private void OnBeginContextRendering(ScriptableRenderContext context,System.Collections.Generic.List<Camera> cameras){this.Write();}

        /// <summary>global を書きます。</summary>
        public void Write(){
            if(this.m_State==null){
                this.m_State=new CosmicShotState(CosmicCatalog.Count);
                for(int i=0;i<CosmicCatalog.Count;i++){this.m_State.Fade[i]=1;this.m_State.Emission[i]=1;}
            }
            Shader.SetGlobalFloat(GuideCardsId,0);
            Shader.SetGlobalFloat(BakedId,0);
            // 再生位置 0（最初の段）なので、空は天の川の中の星空です。
            CosmicScaleDirector.WriteGlobals(this.m_State,Application.isPlaying?Time.time:Time.realtimeSinceStartup,this.m_Buffer);
        }
    }
}
