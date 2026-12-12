using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 対数が記録されている間、Playの開始時（<paramref name="report"/> がnull）とPlayer Build時に、
    /// 処理するSceneのCameraへ <see cref="RadialCamera"/> を付けて有効にします。
    /// Materialが対数のSceneだけが対象です（<see cref="OmniCameraScanner.IsSceneMaterialsRadial"/>）。
    /// Build時はBuild用のSceneの写しを変えるだけで、元のSceneファイルは変わりません。
    /// RadialCameraの有無を見る既存の検証（<c>OmniForwardRenderingPathValidator</c>、Scene BRG）より前に走らせます。
    /// </summary>
    [BuildCallbackVersion(2)]
    internal sealed class OmniRenderingModeSceneProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => -2000;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!OmniRenderingModeSettings.AutoApplyActive || !scene.IsValid() || !scene.isLoaded ||
                !OmniCameraScanner.IsSceneMaterialsRadial(scene))
            {
                return;
            }

            OmniCameraScanner.EnsureRadialCameras(scene);
        }
    }
}
