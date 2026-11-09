using UnityEngine;
namespace VirtualGeometry.World{
    /// <summary>描画やsourceがないframeでも所有する退役Jobを回収する、Play中だけの更新。</summary>
    internal sealed class PlanetCellJobRuntimePump:MonoBehaviour{
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]private static void Install(){if(FindAnyObjectByType<PlanetCellJobRuntimePump>()!=null)return;var go=new GameObject("Omni terrain job lifetime"){hideFlags=HideFlags.HideAndDontSave};DontDestroyOnLoad(go);go.AddComponent<PlanetCellJobRuntimePump>();Application.quitting-=PlanetCellNativeBuild.CompleteAll;Application.quitting+=PlanetCellNativeBuild.CompleteAll;}
        private void Update(){PlanetCellNativeBuild.PumpRetired();}
        private void OnDestroy(){PlanetCellNativeBuild.PumpRetired();}
    }
}
