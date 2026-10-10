using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の見本の Scene（<see cref="GraphSampleFixture"/>）を開いたとき、Radial 恒等・Radial 対数の列を、
    /// 製品の変換器（<see cref="RadialMaterialPreparationService"/>）が利用者の環境で生成した Radial 版の Material へ差し替えます。
    /// <para>
    /// Scene には変換前の Material だけを保存します（Radial の生成物は追跡しない）。保存の直前に変換前の Material へ戻し、保存の後に差し替え直します。
    /// 差し替えは Scene の未保存の変更にしません。Radial 版を用意できなかったときは、その列を描かずに理由を画面の説明へ出します
    /// （変換前の Graph をそのまま Radial の列に見せて、変換できたように見せない）。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class GraphSampleRadialMaterials
    {
        static GraphSampleRadialMaterials()
        {
            EditorSceneManager.sceneOpened += (scene, _) => Apply(scene);
            EditorSceneManager.sceneSaving += (scene, _) => Restore(scene);
            EditorSceneManager.sceneSaved += scene => Apply(scene);
            // 起動時の Scene の復元とドメインの再読み込みは sceneOpened を通らないので、最初の更新で読み込み済みの Scene に当てます。
            EditorApplication.delayCall += ApplyLoadedScenes;
        }

        /// <summary>読み込み済みの全ての Scene の見本に当てます。</summary>
        public static void ApplyLoadedScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++) Apply(SceneManager.GetSceneAt(i));
        }

        /// <summary>Scene の見本の Radial の列を Radial 版へ差し替えます。差し替えた Renderer の数を返します。</summary>
        public static int Apply(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode) return 0;
            GraphSampleFixture[] fixtures = Fixtures(scene);
            if (fixtures.Length == 0) return 0;
            bool wasDirty = scene.isDirty;
            int applied = 0;
            foreach (GraphSampleFixture fixture in fixtures) applied += Apply(fixture);
            if (!wasDirty && scene.isDirty) ClearDirtiness(scene);
            return applied;
        }

        /// <summary>保存の前に、Radial の列を変換前の Material へ戻します。</summary>
        public static void Restore(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            foreach (GraphSampleFixture fixture in Fixtures(scene))
            {
                Renderer[] renderers = fixture.Converted;
                Material[] sources = fixture.ConvertedSources;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null) continue;
                    renderers[i].forceRenderingOff = false;
                    Material source = i < sources.Length ? sources[i] : null;
                    if (source != null && renderers[i].sharedMaterial != source) renderers[i].sharedMaterial = source;
                }
                if (fixture.FullscreenPass != null) fixture.FullscreenPass.RadialMaterial = null;
            }
        }

        private static int Apply(GraphSampleFixture fixture)
        {
            var failures = new List<string>();
            var cache = new Dictionary<Material, Material>();
            Material RadialOf(Material source)
            {
                if (source == null) { failures.Add("変換前の Material がありません。"); return null; }
                if (cache.TryGetValue(source, out Material cached)) return cached;
                Material radial = null;
                try
                {
                    if (!RadialMaterialPreparationService.TryEnsure(source, false, out radial, out _, out string reason) || radial == null)
                    {
                        failures.Add(source.name + ": " + reason);
                        radial = null;
                    }
                }
                catch (Exception exception)
                {
                    failures.Add(source.name + ": " + exception.Message);
                    radial = null;
                }
                cache[source] = radial;
                return radial;
            }

            int applied = 0;
            Renderer[] renderers = fixture.Converted;
            Material[] sources = fixture.ConvertedSources;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;
                Material radial = RadialOf(i < sources.Length ? sources[i] : null);
                // 用意できなければ描きません（forceRenderingOff は保存されない実行時の値）。
                renderer.forceRenderingOff = radial == null;
                if (radial != null && renderer.sharedMaterial != radial)
                {
                    renderer.sharedMaterial = radial;
                    applied++;
                }
                RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
            }
            if (fixture.FullscreenPass != null) fixture.FullscreenPass.RadialMaterial = RadialOf(fixture.Source);
            fixture.ConversionFailure = failures.Count == 0 ? string.Empty : "Radial 版を用意できません: " + string.Join(" / ", failures.Distinct());
            if (failures.Count > 0)
            {
                Debug.LogWarning("[GraphSample] " + fixture.Sample + ": " + fixture.ConversionFailure + "（用意できなかった Radial の列は描きません）", fixture);
            }
            RadialGlobalRenderSystem.MarkDirty();
            return applied;
        }

        private static GraphSampleFixture[] Fixtures(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<GraphSampleFixture>(true)).ToArray();

        // 差し替えは Scene の未保存の変更にしません（開いただけで「保存しますか」と聞かれないように）。
        private static void ClearDirtiness(Scene scene)
        {
            MethodInfo method = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            method?.Invoke(null, new object[] { scene });
        }
    }
}
