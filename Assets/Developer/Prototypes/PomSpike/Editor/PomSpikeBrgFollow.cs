using System;
using System.Collections;
using System.IO;
using Omni;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PomSpike.Editor
{
    /// <summary>
    /// Scene BRG が Material の変更に追従するかを、経路ごとに測ります(開発用)。
    /// A=Legacy、B=BRG+メモリ上のSetFloat、C=BRG+アセットへ保存+sidecar再生成、D=ランタイム複製Material+Register、E=MaterialPropertyBlock。
    /// </summary>
    public static class PomSpikeBrgFollow
    {
        const int W = 960, H = 540;

        public static IEnumerator Run(Action<string> log, Func<Camera, Color32[]> render)
        {
            if (!File.Exists(PomSpikeSceneBuilder.ScenePath)) PomSpikeSceneBuilder.BuildScene();
            EditorSceneManager.OpenScene(PomSpikeSceneBuilder.ScenePath, OpenSceneMode.Single);
            yield return null;
            var cam = GameObject.Find("Cam").GetComponent<Camera>();
            var quad = GameObject.Find("PomQuad").GetComponent<MeshRenderer>();
            var patch = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>();
            patch.enabled = false; quad.enabled = true;
            cam.aspect = W / (float)H;
            cam.transform.position = new Vector3(0, 0.3f, 0);
            cam.transform.rotation = Quaternion.LookRotation(new Vector3(0, -0.3f, 6f), Vector3.up);
            var rc = RadialCamera.GetOrAdd(cam); rc.enabled = true; rc.SetViewScale(1000f);
            Material src = quad.sharedMaterial;
            Set(src, 0);
            AssetDatabase.SaveAssets();

            // A: Legacy
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            for (int i = 0; i < 3; i++) yield return null;
            Set(src, 0); var a0 = render(cam);
            Set(src, 2); var a2 = render(cam);
            log("A Legacy: active=" + RadialSceneBatchRendererService.IsActive + " diff(mode0 vs mode2, SetFloat in memory)=" + Diff(a0, a2).ToString("F2"));

            // B: BRG有効 + メモリ上のSetFloat(保存しない)
            Set(src, 0);
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            string prep = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            log("prepare: " + prep);
            for (int i = 0; i < 5; i++) yield return null;
            log("B BRG: active=" + RadialSceneBatchRendererService.IsActive + " residents=" + RadialSceneBatchRendererService.ResidentInstanceCount);
            Set(src, 0); for (int i = 0; i < 10; i++) yield return null; render(cam); var b0 = render(cam);
            Set(src, 2); for (int i = 0; i < 10; i++) yield return null; render(cam); var b2 = render(cam);
            log("B BRG, SetFloat in memory only: diff(b0 vs b2)=" + Diff(b0, b2).ToString("F2") + " diff(b2 vs Legacy mode2)=" + Diff(a2, b2).ToString("F2") + " diff(b2 vs Legacy mode0)=" + Diff(a0, b2).ToString("F2") + " diff(b0 vs Legacy mode0)=" + Diff(a0, b0).ToString("F2"));

            // C: アセットへ保存してsidecarを作り直す
            Set(src, 2);
            EditorUtility.SetDirty(src);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            string prep2 = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            log("prepare after save: " + prep2);
            for (int i = 0; i < 5; i++) yield return null;
            var c2 = render(cam);
            log("C BRG, saved asset + sidecar prepare: active=" + RadialSceneBatchRendererService.IsActive + " diff(vs Legacy mode2)=" + Diff(a2, c2).ToString("F2") + " diff(vs B mode0)=" + Diff(b0, c2).ToString("F2"));
            Set(src, 0); EditorUtility.SetDirty(src); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            string prep3 = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            for (int i = 0; i < 8; i++) yield return null;
            render(cam); var c0 = render(cam);
            log("C2 saved back to mode 0 + sidecar prepare (" + prep3 + "): diff(vs Legacy mode0)=" + Diff(a0, c0).ToString("F2"));

            // E: MaterialPropertyBlock(D より先に、きれいな状態で)
            var mpb = new MaterialPropertyBlock(); mpb.SetFloat("_PomMode", 2);
            quad.SetPropertyBlock(mpb);
            RadialSceneBatchRendererService.RequestRebuild();
            for (int i = 0; i < 8; i++) yield return null;
            render(cam); var e = render(cam);
            log("E MaterialPropertyBlock(_PomMode=2) on a saved renderer (asset mode 0): residents=" + RadialSceneBatchRendererService.ResidentInstanceCount + " quadForceOff=" + quad.forceRenderingOff + " active=" + RadialSceneBatchRendererService.IsActive + " diff(vs Legacy mode2)=" + Diff(a2, e).ToString("F2") + " diff(vs Legacy mode0)=" + Diff(a0, e).ToString("F2"));
            quad.SetPropertyBlock(null);
            RadialSceneBatchRendererService.RequestRebuild();
            for (int i = 0; i < 8; i++) yield return null;
            log("E after removing the block: residents=" + RadialSceneBatchRendererService.ResidentInstanceCount + " quadForceOff=" + quad.forceRenderingOff + " active=" + RadialSceneBatchRendererService.IsActive);
            log("B/C reference: quadForceOff(before E)=" + quad.forceRenderingOff);

            // D: ランタイム複製Material(enableInstancing=true) + Register
            var inst = new Material(src) { name = "PomRuntimeCopy", enableInstancing = true };
            quad.sharedMaterial = inst;
            var handle = RadialBatchRendererRegistry.Register(quad);
            for (int i = 0; i < 5; i++) yield return null;
            log("D runtime Material + Register: handleValid=" + handle.IsValid + " active=" + RadialSceneBatchRendererService.IsActive);
            Set(inst, 0); for (int i = 0; i < 4; i++) yield return null; var d0 = render(cam);
            Set(inst, 2); for (int i = 0; i < 4; i++) yield return null; var d2 = render(cam);
            log("D runtime Material (enableInstancing) + Register: residents=" + RadialSceneBatchRendererService.ResidentInstanceCount + " quadForceOff=" + quad.forceRenderingOff + " active=" + RadialSceneBatchRendererService.IsActive + " diff(mode0 vs mode2)=" + Diff(d0, d2).ToString("F2") + " (vs Legacy mode2: " + Diff(a2, d2).ToString("F2") + ")");
            RadialBatchRendererRegistry.Unregister(handle);
            quad.sharedMaterial = src;
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        /// <summary>
        /// F=アセットを保存しただけ(Prepareを呼ばない)でsidecarが自動で作り直されるか、
        /// G=BRG有効化の前にMaterialPropertyBlockが付いているRendererの扱い。
        /// </summary>
        public static IEnumerator Run2(Action<string> log, Func<Camera, Color32[]> render)
        {
            if (!File.Exists(PomSpikeSceneBuilder.ScenePath)) PomSpikeSceneBuilder.BuildScene();
            EditorSceneManager.OpenScene(PomSpikeSceneBuilder.ScenePath, OpenSceneMode.Single);
            yield return null;
            var cam = GameObject.Find("Cam").GetComponent<Camera>();
            var quad = GameObject.Find("PomQuad").GetComponent<MeshRenderer>();
            var patch = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>();
            patch.enabled = false; quad.enabled = true;
            cam.aspect = W / (float)H;
            cam.transform.position = new Vector3(0, 0.3f, 0);
            cam.transform.rotation = Quaternion.LookRotation(new Vector3(0, -0.3f, 6f), Vector3.up);
            var rc = RadialCamera.GetOrAdd(cam); rc.enabled = true; rc.SetViewScale(1000f);
            Material src = quad.sharedMaterial;
            Set(src, 0); EditorUtility.SetDirty(src); AssetDatabase.SaveAssets();

            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            for (int i = 0; i < 3; i++) yield return null;
            Set(src, 0); var l0 = render(cam);
            Set(src, 2); var l2 = render(cam);
            log("Legacy reference: diff(mode0 vs mode2)=" + Diff(l0, l2).ToString("F2"));

            // BRG(mode 0 のsidecar)
            Set(src, 0); EditorUtility.SetDirty(src); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            log("prepare: " + Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation());
            for (int i = 0; i < 10; i++) yield return null;
            render(cam); var f0 = render(cam);
            log("BRG sidecar mode 0: active=" + RadialSceneBatchRendererService.IsActive + " diff(vs Legacy mode0)=" + Diff(l0, f0).ToString("F2"));

            // F: 保存だけ。Prepareは呼ばない。
            Set(src, 2); EditorUtility.SetDirty(src); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            double t0 = EditorApplication.timeSinceStartup;
            bool followed = false;
            for (int sec = 1; sec <= 10 && !followed; sec++)
            {
                while (EditorApplication.timeSinceStartup - t0 < sec) yield return null;
                render(cam); var fx = render(cam);
                double dMode2 = Diff(l2, fx), dMode0 = Diff(l0, fx);
                log("F saved asset only (no Prepare), t=" + sec + "s: active=" + RadialSceneBatchRendererService.IsActive + " diff(vs Legacy mode2)=" + dMode2.ToString("F2") + " diff(vs Legacy mode0)=" + dMode0.ToString("F2"));
                followed = dMode2 < 0.01;
            }
            log("F result: followed automatically=" + followed);

            // G: 有効化の前にMPBが付いているRenderer
            Set(src, 0); EditorUtility.SetDirty(src); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            log("prepare(back to mode 0): " + Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation());
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            for (int i = 0; i < 5; i++) yield return null;
            var mpb = new MaterialPropertyBlock(); mpb.SetFloat("_PomMode", 2);
            quad.SetPropertyBlock(mpb);
            for (int i = 0; i < 3; i++) yield return null;
            render(cam); var g1 = render(cam);
            log("G Legacy with MPB(_PomMode=2): diff(vs Legacy mode2)=" + Diff(l2, g1).ToString("F2"));
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
            RadialSceneBatchRendererService.RequestRebuild();
            for (int i = 0; i < 15; i++) yield return null;
            render(cam); var g2 = render(cam);
            log("G BRG requested with MPB already on the renderer: active=" + RadialSceneBatchRendererService.IsActive + " quadForceOff=" + quad.forceRenderingOff + " diff(vs Legacy mode2)=" + Diff(l2, g2).ToString("F2") + " diff(vs Legacy mode0)=" + Diff(l0, g2).ToString("F2"));
            quad.SetPropertyBlock(null);
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        static void Set(Material m, float mode)
        {
            m.SetFloat("_PomMode", mode); m.SetFloat("_PomClipSide", 0); m.SetFloat("_PomXMax", 2.1f);
            m.SetFloat("_PomSource", 2); m.SetFloat("_PomSteps", 128); m.SetFloat("_PomDebug", 0);
        }

        static double Diff(Color32[] a, Color32[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++)
                sum += (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b)) / 3.0;
            return sum / a.Length;
        }
    }
}
