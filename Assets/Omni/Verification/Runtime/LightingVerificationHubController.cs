using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification
{
    /// <summary>Hubから選択した照明検証シーンを1つだけ加算ロードします。</summary>
    public sealed class LightingVerificationHubController : MonoBehaviour
    {
        [SerializeField] private LightingVerificationFeature selectedFeature;
        private Scene loadedScene;
        private bool switching;

        public LightingVerificationFeature SelectedFeature => selectedFeature;
        public bool IsSwitching => switching;
        public string LoadedScenePath => loadedScene.IsValid() ? loadedScene.path : string.Empty;

        private void Awake()
        {
            // Hub Scene assetを再保存せず、Play Mode中だけ4条件の検証Rigを追加します。
            HubScaleDistanceInspectionController.GetOrAdd(gameObject);
        }

        public void Load(LightingVerificationFeature feature)
        {
            if (!switching) StartCoroutine(SwitchScene(feature));
        }

        private IEnumerator SwitchScene(LightingVerificationFeature feature)
        {
            switching = true;
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                AsyncOperation unload = SceneManager.UnloadSceneAsync(loadedScene);
                if (unload != null) yield return unload;
            }

            selectedFeature = feature;
            string path = LightingVerificationPaths.SceneFor(feature);
            AsyncOperation load = SceneManager.LoadSceneAsync(path, LoadSceneMode.Additive);
            if (load != null) yield return load;
            loadedScene = SceneManager.GetSceneByPath(path);
            switching = false;
        }

        private void OnGUI()
        {
            if (!Application.isPlaying) return;
            // 左上は各Scene共通の操作パネル、右上は回帰UIが使うため、その下へ置く。
            GUILayout.BeginArea(new Rect(12f, 210f, 390f, 205f), GUI.skin.box);
            GUILayout.Label("Omni Lighting Verification");
            GUILayout.Label("Loaded: " + (string.IsNullOrEmpty(LoadedScenePath)
                ? "none" : LoadedScenePath));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reflection")) Load(LightingVerificationFeature.ReflectionProbes);
            if (LightingVerificationPaths.TryGetScene(
                    LightingVerificationFeature.AdaptiveProbeVolumes, out _) &&
                GUILayout.Button("APV"))
            {
                Load(LightingVerificationFeature.AdaptiveProbeVolumes);
            }
            if (GUILayout.Button("Lightmap")) Load(LightingVerificationFeature.Lightmaps);
            GUILayout.EndHorizontal();

            LightingVerificationController controller =
                FindAnyObjectByType<LightingVerificationController>();
            if (controller != null)
            {
                GUILayout.Label(controller.DescribeState());
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("M 1")) controller.ApplyViewScale(LightingVerificationController.ProductViewScale);
                if (GUILayout.Button("stress M 100")) controller.ApplyViewScale(LightingVerificationController.StressViewScale);
                GUILayout.EndHorizontal();
                if (controller.RealtimeProbe != null && GUILayout.Button("Update realtime probe"))
                    controller.RenderRealtimeProbe();
            }
            GUILayout.EndArea();
        }
    }
}
