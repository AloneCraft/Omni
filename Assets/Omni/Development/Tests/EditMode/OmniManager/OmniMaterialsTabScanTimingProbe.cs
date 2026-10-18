using System.Diagnostics;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Materials タブの 1 回の Refresh を段階ごとに計ります（Explicit。性能の観測用で、合否は付けません）。
    /// 結果は Console と Editor.log の <c>[OmniTabTiming]</c> の行に出ます。
    /// </summary>
    [TestFixture, Explicit("performance probe")]
    public sealed class OmniMaterialsTabScanTimingProbe
    {
        private static double Time(string label, System.Action action)
        {
            var watch = Stopwatch.StartNew();
            action();
            watch.Stop();
            UnityEngine.Debug.Log("[OmniTabTiming] " + label + ": " + watch.Elapsed.TotalMilliseconds.ToString("F0") + " ms");
            return watch.Elapsed.TotalMilliseconds;
        }

        [TestCase("Assets/Omni/Demos/CosmicScale/CosmicScale.unity")]
        [TestCase("Assets/Omni/Development/Asteria/Asteria.unity")]
        public void MaterialsTabRefresh_StageTimings(string scenePath)
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                var watch = Stopwatch.StartNew();
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                UnityEngine.Debug.Log("[OmniTabTiming] open " + scenePath + ": " + watch.ElapsedMilliseconds + " ms");
                Measure(scenePath);
            }
            finally
            {
                if (previous != null && previous.Length > 0 && System.Array.Exists(previous, s => !string.IsNullOrEmpty(s.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(previous);
            }

            Assert.Pass();
        }

        private static void Measure(string scenePath)
        {
            for (int pass = 1; pass <= 2; pass++)
            {
                string p = System.IO.Path.GetFileNameWithoutExtension(scenePath) + " pass" + pass + " ";
                Time(p + "CollectSummary", () => OmniSceneScanner.CollectSummary());
                Time(p + "ScanWritableProjectAssets", () => OmniMaterialScanner.ScanWritableProjectAssets());
                Time(p + "ScanUsedInActiveScene", () => OmniMaterialScanner.ScanUsedInActiveScene());
                Time(p + "RadialSceneMaterialState.Scan", () => Omni.Converter.RadialSceneMaterialState.Scan());
                Time(p + "MaterialsTab.Refresh(scene)", () =>
                {
                    var tab = new MaterialsTab();
                    tab.Refresh();
                });
            }
        }
    }
}
