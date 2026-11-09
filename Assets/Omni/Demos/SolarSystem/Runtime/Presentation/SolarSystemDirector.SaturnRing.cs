using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.SolarSystem
{
    /// <summary>SolarSystem Director上の土星近景描画所有権。SceneやBuilderの変更を必要としない。</summary>
    public sealed partial class SolarSystemDirector
    {
        private SolarSaturnRingRenderer m_SaturnRingRenderer;
        private SolarGasGiantRenderer m_GasRenderer;
        internal SolarGasGiantRenderer GasRenderer=>m_GasRenderer;
        public string SaturnRingRenderStatus=>m_SaturnRingRenderer?.LastStatus??"Disabled";
        public string SaturnRingRenderFailure=>m_SaturnRingRenderer?.LastFailure??"Disabled";
        public int SaturnRingSubmittedCount=>m_SaturnRingRenderer?.LastSubmittedCount??0;
        public int SaturnRingSnapshotFrame=>m_SaturnRingRenderer?.LastSnapshotFrame??-1;

        internal SolarSaturnRingRenderer RingRenderer=>m_SaturnRingRenderer;
        private bool WantsSaturnRingPacket()=>this!=null&&isActiveAndEnabled&&Started&&!CompareActive&&
            RenderCamera!=null;
        private void OnEnable()
        {
            if(!Application.isPlaying)return;
            // Core callbackを登録してからbeginCameraRenderingを購読する。
            m_SaturnRingRenderer=new SolarSaturnRingRenderer(WantsSaturnRingPacket);
            m_GasRenderer=new SolarGasGiantRenderer();
            if(GetComponent<SaturnRingPresentation>()==null)gameObject.AddComponent<SaturnRingPresentation>();
            RenderPipelineManager.beginCameraRendering+=DrawSaturnRingNearLayer;
            RenderPipelineManager.endCameraRendering+=EndGasCamera;
        }
        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering-=DrawSaturnRingNearLayer;
            RenderPipelineManager.endCameraRendering-=EndGasCamera;
            m_GasRenderer?.Dispose();m_GasRenderer=null;
            try{m_SaturnRingRenderer?.Dispose();}finally{m_SaturnRingRenderer=null;}
        }
        private void EndGasCamera(ScriptableRenderContext context,Camera camera)=>m_GasRenderer?.EndCamera(camera);
        private void DrawSaturnRingNearLayer(ScriptableRenderContext context,Camera camera)
        {
            if(camera!=RenderCamera)return;
            m_SaturnRingRenderer?.TrySubmit(this,camera,gameObject.layer);
            m_GasRenderer?.Submit(this,camera,gameObject.layer);
        }
    }
}
