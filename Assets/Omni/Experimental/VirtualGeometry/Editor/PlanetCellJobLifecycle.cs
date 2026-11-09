using UnityEditor;
using VirtualGeometry.World;
namespace VirtualGeometry.Editor{
    /// <summary>所有sourceが無効でもNative退役の回収を進め、domain/Play終了前に完了する。</summary>
    [InitializeOnLoad]internal static class PlanetCellJobLifecycle{
        static PlanetCellJobLifecycle(){EditorApplication.update+=PlanetCellNativeBuild.PumpRetired;AssemblyReloadEvents.beforeAssemblyReload+=PlanetCellNativeBuild.CompleteAll;EditorApplication.quitting+=PlanetCellNativeBuild.CompleteAll;EditorApplication.playModeStateChanged+=state=>{if(state==PlayModeStateChange.ExitingPlayMode)PlanetCellNativeBuild.CompleteAll();};}
    }
}
