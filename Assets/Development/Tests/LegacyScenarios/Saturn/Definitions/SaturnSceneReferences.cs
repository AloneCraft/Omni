using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// Saturnシーンが使用するDefinition Asset参照を1か所に集約するコンポーネントです。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Demo</c> に付与し、
    /// RuntimeのBRG・Show・Presentation初期化が同じAuthoring SoTを取得する入口にします。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnSceneReferences:MonoBehaviour{
        [SerializeField]private SaturnDemoDefinitionAsset m_DemoDefinition;
        [SerializeField]private SaturnPresentationDefinition m_PresentationDefinition;

        /// <summary>Seed、リング、ショー、共有カタログを持つデモ定義です。</summary>
        public SaturnDemoDefinitionAsset DemoDefinition{
            get{
                return this.m_DemoDefinition;
            }
        }

        /// <summary>通信・字幕・音声資産台帳を持つ演出定義です。</summary>
        public SaturnPresentationDefinition PresentationDefinition{
            get{
                return this.m_PresentationDefinition;
            }
        }

        /// <summary>
        /// Saturn Scene BuilderがScene内のDefinition Asset参照を配線します。
        /// </summary>
        /// <param name="demoDefinition">Coreへ変換するデモ定義。</param>
        /// <param name="presentationDefinition">通信表示に使う演出定義。</param>
        public void Configure(SaturnDemoDefinitionAsset demoDefinition,SaturnPresentationDefinition presentationDefinition){
            this.m_DemoDefinition=demoDefinition;
            this.m_PresentationDefinition=presentationDefinition;
        }
    }
}
