using Unity.Profiling;

namespace Omni.Editor.Performance{
    /// <summary>
    /// Scene View hover/pickingの因果分離に使う、Editor専用Profiler契約です。
    /// 計測値だけを保持し、SceneやProjectSettingsへ状態を保存しません。
    /// </summary>
    internal static class OmniSceneViewPerformanceDiagnostics{
        internal static readonly ProfilerMarker HoverRefresh=
            new ProfilerMarker("Omni.SceneView.Hover.Refresh");
        internal static readonly ProfilerMarker PickCollectCandidates=
            new ProfilerMarker("Omni.SceneView.Pick.CollectCandidates");
        internal static readonly ProfilerMarker PickClassifyCandidates=
            new ProfilerMarker("Omni.SceneView.Pick.ClassifyCandidates");
        internal static readonly ProfilerMarker PickRender=
            new ProfilerMarker("Omni.SceneView.Pick.Render");
        internal static readonly ProfilerMarker PickReadback=
            new ProfilerMarker("Omni.SceneView.Pick.Readback");
        internal static readonly ProfilerMarker HoverMaskRender=
            new ProfilerMarker("Omni.SceneView.HoverMask.Render");
        internal static readonly ProfilerMarker HoverMaskSubmit=
            new ProfilerMarker("Omni.SceneView.HoverMask.Submit");

        private static readonly ProfilerCounterValue<int>Renderers=
            CreateCounter("Omni.SceneView.Pick.Renderers");
        private static readonly ProfilerCounterValue<int>Candidates=
            CreateCounter("Omni.SceneView.Pick.Candidates");
        private static readonly ProfilerCounterValue<int>Draws=
            CreateCounter("Omni.SceneView.Pick.Draws");
        private static readonly ProfilerCounterValue<int>PickingMaterials=
            CreateCounter("Omni.SceneView.Pick.PickingMaterials");
        private static readonly ProfilerCounterValue<int>PointPicks=
            CreateCounter("Omni.SceneView.Pick.PointPicks");
        private static readonly ProfilerCounterValue<int>SyncReadbacks=
            CreateCounter("Omni.SceneView.Pick.SyncReadbacks");
        private static readonly ProfilerCounterValue<int>HoverMaskWidth=
            CreateCounter("Omni.SceneView.HoverMask.Width");
        private static readonly ProfilerCounterValue<int>HoverMaskHeight=
            CreateCounter("Omni.SceneView.HoverMask.Height");
        private static readonly ProfilerCounterValue<int>HoverMaskPixels=
            CreateCounter("Omni.SceneView.HoverMask.Pixels");
        private static readonly ProfilerCounterValue<int>SharedMaterialsGets=
            CreateCounter("Omni.SceneView.Pick.SharedMaterialsGets");
        private static readonly ProfilerCounterValue<int>Hits=
            CreateCounter("Omni.SceneView.Hover.Hit");
        private static readonly ProfilerCounterValue<int>Misses=
            CreateCounter("Omni.SceneView.Hover.Miss");
        private static readonly ProfilerCounterValue<int>Unavailable=
            CreateCounter("Omni.SceneView.Hover.Unavailable");
        private static readonly ProfilerCounterValue<int>PointerChanged=
            CreateCounter("Omni.SceneView.Hover.PointerChanged");
        private static readonly ProfilerCounterValue<int>CameraChanged=
            CreateCounter("Omni.SceneView.Hover.CameraChanged");
        private static readonly ProfilerCounterValue<int>Invalidated=
            CreateCounter("Omni.SceneView.Hover.Invalidated");

        private static int s_SharedMaterialsGets;

        internal static void BeginPointPick(bool pointPick){
            PointPicks.Value=pointPick?1:0;
            SyncReadbacks.Value=0;
            Candidates.Value=0;
            Draws.Value=0;
            PickingMaterials.Value=0;
            s_SharedMaterialsGets=0;
            SharedMaterialsGets.Value=0;
        }

        internal static void RecordCollectedRenderers(int count)=>Renderers.Value=count;
        internal static void RecordCandidates(int count)=>Candidates.Value=count;

        internal static void RecordDraws(int drawCount,int pickingMaterialCount){
            Draws.Value=drawCount;
            PickingMaterials.Value=pickingMaterialCount;
            SharedMaterialsGets.Value=s_SharedMaterialsGets;
        }

        internal static void RecordSynchronousReadback()=>SyncReadbacks.Value=1;

        internal static void RecordHoverMaskSize(int width,int height){
            HoverMaskWidth.Value=width;
            HoverMaskHeight.Value=height;
            HoverMaskPixels.Value=width>0&&height>0?width*height:0;
        }

        internal static void RecordSharedMaterialsGet(){
            s_SharedMaterialsGets++;
            SharedMaterialsGets.Value=s_SharedMaterialsGets;
        }

        internal static void RecordRefreshReason(
            bool pointerChanged,bool cameraChanged,bool invalidated){
            PointerChanged.Value=pointerChanged?1:0;
            CameraChanged.Value=cameraChanged?1:0;
            Invalidated.Value=invalidated?1:0;
        }

        internal static void RecordHoverResult(bool hit,bool unavailable){
            Hits.Value=hit?1:0;
            Misses.Value=!hit&&!unavailable?1:0;
            Unavailable.Value=unavailable?1:0;
        }

        private static ProfilerCounterValue<int>CreateCounter(string name){
            return new ProfilerCounterValue<int>(
                ProfilerCategory.Scripts,
                name,
                ProfilerMarkerDataUnit.Count);
        }
    }
}
