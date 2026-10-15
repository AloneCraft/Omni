using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    public enum RadialVfxBackendState
    {
        Native,
        NeedsGeneration,
        Generating,
        Ready,
        Stale,
        Faulted,
    }

    public struct RadialVfxSceneState
    {
        public RadialVfxBackendState Backend;
        public int RequiredAssets;
        public int ReadyAssets;
        public int StaleAssets;
        public int FaultedAssets;
        public int ManagedRuntimeMaterials;
        public string LastError;

        public bool IsReady => RequiredAssets == 0 ||
            (Backend == RadialVfxBackendState.Ready && ReadyAssets == RequiredAssets);
    }

    /// <summary>
    /// VFX Graph の Radial 対応の状態を、実際に描画に使われるシェーダーで判定する Editor の窓口です。
    /// <para>
    /// パッチは <see cref="RadialVfxImportHook"/> が取り込みのたびに、全ての VFX の表示用シェーダーへ当てます
    /// （VFX Graph 17.6 では、以前の外部化した .vfxshader と manifest の方式は使われていませんでした）。
    /// この窓口は、フックが入っていることと、各 VFX 資産の描画シェーダーがパッチの目印（<see cref="RadialVfxShaderPatcher.SentinelProperty"/>）を
    /// 公開していることを確かめます。パッチ無しのシェーダーは Unity が Properties を公開しないので、目印の有無で判別できます。
    /// 古い（パッチ前に取り込まれた）資産は <see cref="GenerateForLoadedScenes"/> / <see cref="GenerateForAssetPaths(IEnumerable{string}, out string)"/>
    /// で取り込み直します。待機中に自動で取り込み直すのは、使う VFX（<see cref="RadialVfxUsage"/>）だけです
    /// （<see cref="RadialVfxAssetPostprocessor"/>）。
    /// </para>
    /// </summary>
    public static class RadialVfxBackend
    {
        private static string s_LastError;

        public static bool IsManagedRuntimeMaterial(Renderer renderer, Material material)
        {
            return renderer != null && material != null &&
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)) && IsVfxRenderer(renderer);
        }

        public static bool IsVfxRenderer(Renderer renderer)
        {
            return renderer != null &&
                string.Equals(renderer.GetType().FullName, "UnityEngine.VFX.VFXRenderer",
                    StringComparison.Ordinal);
        }

        /// <summary>読み込み中の Scene（切替の対象）が参照する VFX の状態。</summary>
        public static RadialVfxSceneState ScanLoadedScenes()
        {
            List<VisualEffectAsset> assets = CollectLoadedSceneAssets(out int managedMaterials);
            return ScanAssets(assets, managedMaterials);
        }

        /// <summary>読み込み中の Scene（切替の対象）が参照する VFX 資産のパス（パスの順）。</summary>
        public static IReadOnlyList<string> CollectLoadedSceneAssetPaths()
        {
            List<VisualEffectAsset> assets = CollectLoadedSceneAssets(out _);
            var paths = new List<string>(assets.Count);
            foreach (VisualEffectAsset asset in assets)
            {
                string path = AssetDatabase.GetAssetPath(asset);
                if (!string.IsNullOrEmpty(path)) paths.Add(path);
            }
            return paths;
        }

        /// <summary>指定した VFX 資産の状態（Build の対象など）。</summary>
        public static RadialVfxSceneState ScanAssetPaths(IEnumerable<string> assetPaths)
        {
            return ScanAssets(CollectAssetPathAssets(assetPaths), managedMaterials: 0);
        }

        /// <summary>読み込み中の Scene が参照する VFX のうち、パッチの無い資産を取り込み直します。</summary>
        public static bool GenerateForLoadedScenes(out string error)
        {
            return Reimport(CollectLoadedSceneAssets(out _), out error, out _);
        }

        /// <summary>指定した VFX 資産のうち、パッチの無い資産を取り込み直します。</summary>
        public static bool GenerateForAssetPaths(IEnumerable<string> assetPaths, out string error)
        {
            return Reimport(CollectAssetPathAssets(assetPaths), out error, out _);
        }

        /// <summary>
        /// <see cref="GenerateForAssetPaths(IEnumerable{string}, out string)"/> と同じです。取り込み直してもパッチが付かなかった資産のパスを
        /// <paramref name="failedPaths"/> に返します（待機中の取り込み直しが、同じ資産を何度も試さないため）。
        /// </summary>
        internal static bool GenerateForAssetPaths(
            IEnumerable<string> assetPaths, out string error, out List<string> failedPaths)
        {
            return Reimport(CollectAssetPathAssets(assetPaths), out error, out failedPaths);
        }

        internal static void ClearFault()
        {
            s_LastError = null;
        }

        /// <summary>
        /// VFX 資産の描画シェーダーの数と、そのうちパッチの目印を公開している数。描画シェーダーを持たない資産（描画の出力が無い）は 0/0 です。
        /// </summary>
        public static void CountPatchedShaders(VisualEffectAsset asset, out int renderShaders, out int patchedShaders)
        {
            renderShaders = 0;
            patchedShaders = 0;
            if (asset == null) return;
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return;
            foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (!(sub is Shader shader)) continue;
                renderShaders++;
                if (shader.FindPropertyIndex(RadialVfxShaderPatcher.SentinelProperty) >= 0) patchedShaders++;
            }
        }

        private static RadialVfxSceneState ScanAssets(List<VisualEffectAsset> assets, int managedMaterials)
        {
            var state = new RadialVfxSceneState
            {
                RequiredAssets = assets.Count,
                ManagedRuntimeMaterials = managedMaterials,
                LastError = s_LastError,
            };
            if (assets.Count == 0)
            {
                state.Backend = RadialVfxBackendState.Native;
                return state;
            }
            if (!RadialVfxImportHook.IsInstalled)
            {
                state.Backend = RadialVfxBackendState.Faulted;
                state.FaultedAssets = assets.Count;
                state.LastError = RadialVfxImportHook.Fault ?? "VFX の取り込みのフックが入っていません。";
                return state;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                CountPatchedShaders(assets[i], out int renderShaders, out int patchedShaders);
                if (patchedShaders == renderShaders) state.ReadyAssets++;
                else state.StaleAssets++;
            }

            if (!string.IsNullOrEmpty(s_LastError))
            {
                state.Backend = RadialVfxBackendState.Faulted;
                state.FaultedAssets = state.StaleAssets;
            }
            else
            {
                state.Backend = state.StaleAssets > 0 ? RadialVfxBackendState.Stale : RadialVfxBackendState.Ready;
            }
            return state;
        }

        private static bool Reimport(List<VisualEffectAsset> assets, out string error, out List<string> failedPaths)
        {
            error = null;
            failedPaths = new List<string>();
            if (!RadialVfxImportHook.IsInstalled)
            {
                error = RadialVfxImportHook.Fault ?? "VFX の取り込みのフックが入っていません。";
                s_LastError = error;
                return false;
            }

            RadialVfxImportHook.RefreshDependency();
            var stale = new List<VisualEffectAsset>();
            var stalePaths = new List<string>();
            foreach (VisualEffectAsset asset in assets)
            {
                CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                if (patchedShaders == renderShaders) continue;
                stale.Add(asset);
                stalePaths.Add(AssetDatabase.GetAssetPath(asset));
            }
            ForceReimport(stalePaths);

            // 取り込み直してもパッチが付かない資産は、patcher が対応できない出力を含みます（Fail Closed）。
            // 判定は ForceReimport が全ての取り込みを終えた後（StopAssetEditing の後）に読みます。
            var failures = new StringBuilder();
            foreach (VisualEffectAsset asset in stale)
            {
                VisualEffectAsset reloaded = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(AssetDatabase.GetAssetPath(asset));
                CountPatchedShaders(reloaded, out int renderShaders, out int patchedShaders);
                if (patchedShaders == renderShaders) continue;
                failedPaths.Add(AssetDatabase.GetAssetPath(asset));
                if (failures.Length > 0) failures.Append("; ");
                failures.Append(AssetDatabase.GetAssetPath(asset)).Append(' ')
                    .Append(patchedShaders).Append('/').Append(renderShaders);
            }

            if (failures.Length > 0)
            {
                error = "Radial のパッチを当てられない VFX があります: " + failures;
                s_LastError = error;
                Debug.LogError("[Omni VFX] " + error);
                return false;
            }

            s_LastError = null;
            return true;
        }

        /// <summary>
        /// 指定した資産を取り込み直します（取り込みのフックにパッチを当て直させるため ForceUpdate）。
        /// <para>
        /// 1件ずつ <see cref="AssetDatabase.ImportAsset(string, ImportAssetOptions)"/> を呼ぶと、資産ごとに Asset Pipeline の
        /// Refresh（全ての AssetPostprocessor の呼び出しを含む）が1回ずつ走ります。そこで
        /// <see cref="AssetDatabase.StartAssetEditing"/>／<see cref="AssetDatabase.StopAssetEditing"/> で1回の Refresh にまとめます。
        /// 各資産の取り込みとフックのパッチは1件ずつのときと同じです。
        /// </para>
        /// <para>
        /// 取り込みは <see cref="AssetDatabase.StopAssetEditing"/> の中で終わります。まとめている間は取り込んだ結果を読めないので、
        /// 呼び出し側は、この関数から戻った後で資産を読み直してください。
        /// </para>
        /// </summary>
        internal static void ForceReimport(IReadOnlyList<string> assetPaths)
        {
            if (assetPaths == null || assetPaths.Count == 0) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    string path = assetPaths[i];
                    if (string.IsNullOrEmpty(path)) continue;
                    AssetDatabase.ImportAsset(path,
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        private static List<VisualEffectAsset> CollectAssetPathAssets(IEnumerable<string> assetPaths)
        {
            var result = new List<VisualEffectAsset>();
            var seen = new HashSet<VisualEffectAsset>();
            if (assetPaths != null)
            {
                foreach (string assetPath in assetPaths)
                {
                    VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(assetPath);
                    if (asset != null && seen.Add(asset)) result.Add(asset);
                }
            }

            result.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return result;
        }

        private static List<VisualEffectAsset> CollectLoadedSceneAssets(out int managedMaterials)
        {
            managedMaterials = 0;
            var result = new List<VisualEffectAsset>();
            var seen = new HashSet<VisualEffectAsset>();
            VisualEffect[] effects = UnityEngine.Object.FindObjectsByType<VisualEffect>(
                FindObjectsInactive.Include);
            for (int i = 0; i < effects.Length; i++)
            {
                VisualEffect effect = effects[i];
                if (effect == null || EditorSceneManager.IsPreviewScene(effect.gameObject.scene) ||
                    !RadialSwitchSceneScope.Includes(effect.gameObject.scene)) continue;
                VisualEffectAsset asset = effect.visualEffectAsset;
                if (asset != null && seen.Add(asset)) result.Add(asset);

                Renderer renderer = effect.GetComponent<Renderer>();
                if (renderer == null) continue;
                Material[] materials = renderer.sharedMaterials;
                for (int materialIndex = 0; materials != null && materialIndex < materials.Length; materialIndex++)
                {
                    Material material = materials[materialIndex];
                    if (material != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)))
                        managedMaterials++;
                }
            }

            result.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return result;
        }
    }
}
