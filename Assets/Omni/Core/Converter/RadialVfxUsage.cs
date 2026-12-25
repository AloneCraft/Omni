using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// 対数用の写しを自動で作る「使う VFX」の集合です。プロジェクトの全部の VFX は作りません。
    /// <para>
    /// 読み込み済みの Scene の中の VisualEffect が使う VFX（未保存の変更と Prefab のインスタンスを含む）と、Scene のファイルの依存
    /// （<see cref="AssetDatabase.GetDependencies(string, bool)"/>、Prefab 経由の参照を含む）の <c>.vfx</c> です。Player Build が使う VFX は、
    /// Build の前の準備（<c>OmniRadialBuildPreparation</c>）が別に集めます。
    /// </para>
    /// <para>
    /// Resources・Addressables・コードからだけ読み込む VFX は Scene の依存に現れないので、この集合に入りません（Resources の VFX は、Build の
    /// 前の準備が足します）。Omni Manager の Shaders タブが、写しの無い VFX の件数（<see cref="RadialVfxPatchCensus"/>）と、写しを作るボタンを出します。
    /// </para>
    /// </summary>
    internal static class RadialVfxUsage
    {
        /// <summary>読み込み済みの Scene 1つの入力です。</summary>
        internal readonly struct LoadedScene
        {
            /// <summary>Scene の中の VisualEffect が参照する VFX 資産のパス。</summary>
            public readonly IReadOnlyList<string> ComponentAssets;
            /// <summary>Scene のファイルの依存（再帰）。保存していない Scene は空です。</summary>
            public readonly IReadOnlyList<string> Dependencies;

            public LoadedScene(IReadOnlyList<string> componentAssets, IReadOnlyList<string> dependencies)
            {
                ComponentAssets = componentAssets;
                Dependencies = dependencies;
            }
        }

        /// <summary>
        /// 使う VFX のパスを、区切りを <c>/</c> にそろえ、重複を除き、Ordinal の順で返します（純関数）。
        /// </summary>
        internal static List<string> Collect(IEnumerable<LoadedScene> loadedScenes)
        {
            var used = new SortedSet<string>(StringComparer.Ordinal);
            foreach (LoadedScene scene in loadedScenes)
            {
                AddVfx(used, scene.ComponentAssets);
                AddVfx(used, scene.Dependencies);
            }

            return new List<string>(used);
        }

        /// <summary>
        /// 読み込み済みの Scene が使う VFX を集めます。表示のために写しへ替わっているものは、元の VFX へ直します。
        /// 元が消えた写しは作り直せないので、入れません。
        /// </summary>
        internal static List<string> CollectForLoadedScenes()
        {
            var componentAssets = new Dictionary<Scene, List<string>>();
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
            {
                if (effect == null || effect.visualEffectAsset == null) continue;
                Scene owner = effect.gameObject.scene;
                if (!owner.IsValid() || EditorSceneManager.IsPreviewScene(owner)) continue;
                if (!componentAssets.TryGetValue(owner, out List<string> list))
                    componentAssets.Add(owner, list = new List<string>());
                list.Add(OmniVfxCopyLedger.ToSourcePath(AssetDatabase.GetAssetPath(effect.visualEffectAsset)));
            }

            var loaded = new List<LoadedScene>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                componentAssets.TryGetValue(scene, out List<string> components);
                string[] dependencies = string.IsNullOrEmpty(scene.path)
                    ? Array.Empty<string>()
                    : Array.ConvertAll(AssetDatabase.GetDependencies(scene.path, true), OmniVfxCopyLedger.ToSourcePath);
                loaded.Add(new LoadedScene(components, dependencies));
            }

            List<string> used = Collect(loaded);
            used.RemoveAll(OmniVfxCopyLedger.IsCopyPath);
            return used;
        }

        /// <summary>読み込み済みの Scene に、有効な <see cref="RadialCamera"/> があるか。</summary>
        internal static bool HasEnabledRadialCamera()
        {
            foreach (RadialCamera camera in UnityEngine.Object.FindObjectsByType<RadialCamera>(FindObjectsInactive.Include))
                if (camera.enabled && !EditorSceneManager.IsPreviewScene(camera.gameObject.scene)) return true;
            return false;
        }

        internal static bool IsVfxPath(string path) =>
            !string.IsNullOrEmpty(path) && path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase);

        private static void AddVfx(SortedSet<string> used, IReadOnlyList<string> paths)
        {
            if (paths == null) return;
            foreach (string path in paths)
                if (IsVfxPath(path)) used.Add(path.Replace('\\', '/'));
        }
    }
}
