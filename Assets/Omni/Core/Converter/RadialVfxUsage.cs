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
    /// Radial のパッチを自動で当てる「使う VFX」の集合です（2026-10-09 のユーザー判断、IMPORT-SPEED-001 の案C）。
    /// <para>
    /// 使う VFX は、次の和集合です。
    /// ・読み込み済みの Scene が使う VFX: Scene の中の VisualEffect の visualEffectAsset（未保存の変更と Prefab のインスタンスを含む）と、
    ///   Scene のファイルの依存（<see cref="AssetDatabase.GetDependencies(string, bool)"/>、Prefab 経由の参照を含む）の <c>.vfx</c>。
    /// ・Build Settings で有効な Scene のうち RadialCamera を使う Scene の依存の <c>.vfx</c>（Player Build の検査
    ///   <c>RadialVfxBuildValidator</c> と同じ判定）。
    /// </para>
    /// <para>
    /// Resources・Addressables・コードからだけ読み込む VFX は Scene の依存に現れないので、この集合に入りません。フックより前に
    /// 取り込まれたまま（パッチの無いまま）なら、パッチ無しで描かれます（Fail Open）。Omni Manager の Shaders タブが、
    /// プロジェクト全体のパッチの無い VFX の件数（<see cref="RadialVfxPatchCensus"/>）と、取り込み直しのボタンを出します。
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

        /// <summary>Build Settings の Scene 1つの入力です。</summary>
        internal readonly struct BuildScene
        {
            public readonly bool Enabled;
            /// <summary>Scene のファイルの依存（再帰）。</summary>
            public readonly IReadOnlyList<string> Dependencies;

            public BuildScene(bool enabled, IReadOnlyList<string> dependencies)
            {
                Enabled = enabled;
                Dependencies = dependencies;
            }
        }

        /// <summary>
        /// 使う VFX のパスを、区切りを <c>/</c> にそろえ、重複を除き、Ordinal の順で返します（純関数）。
        /// Build の Scene は、有効で、依存に <paramref name="radialCameraScriptPath"/> があるものだけを数えます。
        /// </summary>
        internal static List<string> Collect(
            IEnumerable<LoadedScene> loadedScenes,
            IEnumerable<BuildScene> buildScenes,
            string radialCameraScriptPath)
        {
            var used = new SortedSet<string>(StringComparer.Ordinal);
            if (loadedScenes != null)
            {
                foreach (LoadedScene scene in loadedScenes)
                {
                    AddVfx(used, scene.ComponentAssets);
                    AddVfx(used, scene.Dependencies);
                }
            }

            string radialCamera = Normalize(radialCameraScriptPath);
            if (buildScenes != null && !string.IsNullOrEmpty(radialCamera))
            {
                foreach (BuildScene scene in buildScenes)
                {
                    if (!scene.Enabled || !Contains(scene.Dependencies, radialCamera)) continue;
                    AddVfx(used, scene.Dependencies);
                }
            }

            return new List<string>(used);
        }

        /// <summary>
        /// Build の Scene の依存をもう一度辿るかを決める鍵です（純関数）。依存の hash と、有効な Scene のパスの並びから作ります
        /// （無効な Scene は数えません）。
        /// </summary>
        internal static string BuildScenesKey(string dependencyHash, IEnumerable<KeyValuePair<string, bool>> buildScenes)
        {
            var key = new System.Text.StringBuilder("vfx-usage/1\n").Append(dependencyHash ?? string.Empty).Append('\n');
            if (buildScenes != null)
            {
                foreach (KeyValuePair<string, bool> scene in buildScenes)
                {
                    if (scene.Value && !string.IsNullOrEmpty(scene.Key)) key.Append(Normalize(scene.Key)).Append('\n');
                }
            }

            return key.ToString();
        }

        /// <summary>今の Editor の状態から使う VFX を集めます。<paramref name="includeBuildScenes"/> が false なら読み込み済みの Scene だけです。</summary>
        internal static List<string> CollectForEditor(bool includeBuildScenes)
        {
            var componentAssets = new Dictionary<Scene, List<string>>();
            VisualEffect[] effects = UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include);
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null || effect.visualEffectAsset == null) continue;
                Scene owner = effect.gameObject.scene;
                if (!owner.IsValid() || EditorSceneManager.IsPreviewScene(owner)) continue;
                string path = AssetDatabase.GetAssetPath(effect.visualEffectAsset);
                if (string.IsNullOrEmpty(path)) continue;
                if (!componentAssets.TryGetValue(owner, out List<string> list))
                {
                    list = new List<string>();
                    componentAssets.Add(owner, list);
                }

                list.Add(path);
            }

            var loaded = new List<LoadedScene>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                componentAssets.TryGetValue(scene, out List<string> components);
                string[] dependencies = string.IsNullOrEmpty(scene.path)
                    ? Array.Empty<string>()
                    : AssetDatabase.GetDependencies(scene.path, true);
                loaded.Add(new LoadedScene(components ?? (IReadOnlyList<string>)Array.Empty<string>(), dependencies));
            }

            var build = new List<BuildScene>();
            if (includeBuildScenes)
            {
                foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
                {
                    if (scene == null || !scene.enabled || string.IsNullOrEmpty(scene.path)) continue;
                    build.Add(new BuildScene(true, AssetDatabase.GetDependencies(scene.path, true)));
                }
            }

            return Collect(loaded, build, RadialCameraScriptPath);
        }

        /// <summary>今の Build Settings から <see cref="BuildScenesKey"/> を作ります。</summary>
        internal static string BuildScenesKeyForEditor(string dependencyHash)
        {
            var scenes = new List<KeyValuePair<string, bool>>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene != null) scenes.Add(new KeyValuePair<string, bool>(scene.path, scene.enabled));
            }

            return BuildScenesKey(dependencyHash, scenes);
        }

        /// <summary>RadialCamera のスクリプトのパスです（<c>RadialVfxBuildValidator</c> と同じ）。</summary>
        internal static string RadialCameraScriptPath => OmniProductPaths.Combine("Runtime/RadialCamera.cs");

        internal static bool IsVfxPath(string path) =>
            !string.IsNullOrEmpty(path) && path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase);

        private static void AddVfx(SortedSet<string> used, IReadOnlyList<string> paths)
        {
            if (paths == null) return;
            for (int index = 0; index < paths.Count; index++)
            {
                string path = paths[index];
                if (IsVfxPath(path)) used.Add(Normalize(path));
            }
        }

        private static bool Contains(IReadOnlyList<string> paths, string target)
        {
            if (paths == null) return false;
            for (int index = 0; index < paths.Count; index++)
            {
                if (string.Equals(Normalize(paths[index]), target, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static string Normalize(string path) => string.IsNullOrEmpty(path) ? path : path.Replace('\\', '/');
    }
}
