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
        [TestCase("Assets/Developer/Prototypes/Asteria/Asteria.unity")]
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

        /// <summary>
        /// シェーダー生成の CPU 時間: 対象全部の読み込み、パッチ（<c>PatchText</c>）、全体の作り直し（GenerateAll）を別々に計ります。
        /// パッチが全体の何割かで、並列化で縮められる上限が決まります。
        /// </summary>
        [Test]
        public void ShaderGeneration_StageTimings()
        {
            System.Collections.Generic.List<string> targets = Omni.Editor.Manager.OmniSrpShaderBatchGenerator.CollectTargets(out _);
            UnityEngine.Debug.Log("[OmniTabTiming] generation targets: " + targets.Count);
            var texts = new System.Collections.Generic.List<string>();
            double read = Time("read all sources", () =>
            {
                foreach (string path in targets)
                    texts.Add(System.IO.File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(path)));
            });
            double patch = Time("PatchText x" + targets.Count + " (serial)", () =>
            {
                for (int i = 0; i < targets.Count; i++)
                    Omni.Editor.Manager.OmniShaderGenerator.PatchText(texts[i], targets[i]);
            });
            double all = Time("GenerateAll (all up to date)", () => Omni.Editor.Manager.OmniSrpShaderBatchGenerator.GenerateAll());
            UnityEngine.Debug.Log("[OmniTabTiming] patch share of GenerateAll: " + (patch / System.Math.Max(1.0, all)).ToString("P0") + " (read " + read.ToString("F0") + " ms)");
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
