using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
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
    /// VFX Graph の対数対応の状態を、対数用の写し（<see cref="OmniVfxCopyBuilder"/>）で判定し、写しを作る Editor の窓口です。
    /// <para>
    /// 元の VFX は変えません。写しを作るのは、対数の Scene を開いた時（<see cref="RadialVfxAssetPostprocessor"/>）、対数への切替、
    /// Player Build の前で、その Scene が使う VFX だけです。扱えない VFX があれば、名前と理由を返して止めます（Fail Closed）。
    /// </para>
    /// <para>表示中の Scene は写しを参照していることがあるので、読み取るときは必ず元の VFX のパスへ直します。</para>
    /// </summary>
    public static class RadialVfxBackend
    {
        /// <summary>写しの状態と、使えない理由です。</summary>
        private readonly struct CopyStatus
        {
            public readonly OmniVfxCopyState State;
            public readonly string Reason;

            public CopyStatus(OmniVfxCopyState state, string reason)
            {
                State = state;
                Reason = reason;
            }

            public bool IsReady => State == OmniVfxCopyState.Current;

            /// <summary>作り直しても直らない状態か。</summary>
            public bool IsBlocked => State == OmniVfxCopyState.Edited || State == OmniVfxCopyState.Foreign ||
                State == OmniVfxCopyState.Unsupported;
        }

        // 状態を調べるには、元の VFX を読んで写しの中身を作り直します。Manager の走査のたびに繰り返さないよう、資産が変わるまで覚えます。
        private static readonly Dictionary<string, CopyStatus> s_Statuses = new Dictionary<string, CopyStatus>(StringComparer.Ordinal);
        // 直近に写しを作れなかった VFX と、その理由です。作れたら消します。
        private static readonly Dictionary<string, string> s_BuildFailures = new Dictionary<string, string>(StringComparer.Ordinal);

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
            List<string> paths = CollectLoadedSceneSources(out int managedMaterials);
            return ScanSources(paths, managedMaterials);
        }

        /// <summary>
        /// Scene の VFX が何かを描き、そのすべてを対数で描けるか。まだ無い写しは、このあと Scene を開いた時の処理が作るので、
        /// 作れる VFX なら true です。
        /// </summary>
        internal static bool HasRadialRenderOutputs(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene) ||
                !RadialSwitchSceneScope.Includes(scene))
            {
                return false;
            }

            var paths = new HashSet<string>(StringComparer.Ordinal);
            bool hasRenderOutputs = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (VisualEffect effect in root.GetComponentsInChildren<VisualEffect>(true))
                {
                    string path = GetSourcePath(effect.visualEffectAsset);
                    if (string.IsNullOrEmpty(path) || !paths.Add(path)) continue;
                    if (GetStatus(path).IsBlocked) return false;
                    hasRenderOutputs |= HasRenderShader(path);
                }
            }

            return hasRenderOutputs;
        }

        private static bool HasRenderShader(string path)
        {
            foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath(path))
                if (sub is Shader) return true;
            return false;
        }

        /// <summary>読み込み中の Scene（切替の対象）が参照する、元の VFX 資産のパス（パスの順）。</summary>
        public static IReadOnlyList<string> CollectLoadedSceneAssetPaths() => CollectLoadedSceneSources(out _);

        internal static bool IsStaticMeshShaderGraphSource(string path)
        {
            return !string.IsNullOrEmpty(path) && path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>指定した VFX 資産の状態（Build の対象など）。覚えた結果は使わずに調べ直します。</summary>
        public static RadialVfxSceneState ScanAssetPaths(IEnumerable<string> assetPaths)
        {
            InvalidateStatuses();
            return ScanSources(NormalizeSources(assetPaths), managedMaterials: 0);
        }

        /// <summary>読み込み中の Scene が参照する VFX の写しを、無いか古いものだけ作り直します。</summary>
        public static bool GenerateForLoadedScenes(out string error) =>
            GenerateForAssetPaths(CollectLoadedSceneSources(out _), out error);

        /// <summary>指定した VFX の写しを、無いか古いものだけ作り直します。</summary>
        public static bool GenerateForAssetPaths(IEnumerable<string> assetPaths, out string error)
        {
            bool succeeded = GenerateForAssetPaths(assetPaths, out Dictionary<string, string> failures);
            error = succeeded ? null : Describe(failures);
            return succeeded;
        }

        /// <summary>
        /// <see cref="GenerateForAssetPaths(IEnumerable{string}, out string)"/> と同じです。写しを作れなかった VFX の
        /// パスと理由を <paramref name="failures"/> に返します。
        /// </summary>
        internal static bool GenerateForAssetPaths(IEnumerable<string> assetPaths, out Dictionary<string, string> failures)
        {
            List<string> paths = NormalizeSources(assetPaths);
            failures = new Dictionary<string, string>(StringComparer.Ordinal);
            if (paths.Count == 0) return true;
            bool succeeded = OmniVfxCopyBuilder.TryBuild(paths, out failures);
            foreach (string path in paths)
            {
                if (failures.TryGetValue(path, out string reason)) s_BuildFailures[path] = reason;
                else s_BuildFailures.Remove(path);
            }

            InvalidateStatuses();
            return succeeded;
        }

        /// <summary>
        /// Build の途中で、写しがそろっているかを確かめます。写しは書き換えません。Build Target を変えると取り込み直しが起きて検査の印が外れるので、
        /// 中身の合っている写しは、ここで検査し直します。
        /// </summary>
        internal static bool ValidateForBuild(IEnumerable<string> assetPaths, out string error)
        {
            InvalidateStatuses();
            var failures = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string path in NormalizeSources(assetPaths))
            {
                CopyStatus status = GetStatus(path);
                if (status.IsReady) continue;
                string reason = status.Reason;
                if (status.State == OmniVfxCopyState.Unverified &&
                    OmniVfxCopyBuilder.TryPlan(path, false, out List<OmniVfxCopyBuilder.Unit> units, out reason) &&
                    units.TrueForAll(unit => OmniVfxCopyInspector.TryInspect(unit, out reason))) continue;
                failures[path] = string.IsNullOrEmpty(reason) ? DescribeNotReady(status.State) : reason;
            }

            error = failures.Count == 0 ? null : Describe(failures);
            return failures.Count == 0;
        }

        /// <summary>
        /// 切替の途中で URP の設定の差し替えが資産へ伝わると、Unity が写しを取り込み直し、検査の印だけが外れます。
        /// 中身の合っている写しを検査し直します。中身の古い写しと、検査に落ちた写しは、そのまま残ります。
        /// </summary>
        internal static void ReinspectLoadedScenes()
        {
            ValidateForBuild(CollectLoadedSceneSources(out _), out _);
            InvalidateStatuses();
        }

        internal static void ClearFault() => s_BuildFailures.Clear();

        /// <summary>資産が変わったときに呼びます。次に調べるときに、写しの状態を読み直します。</summary>
        internal static void InvalidateStatuses() => s_Statuses.Clear();

        /// <summary>指定した VFX の写しが、今の元の VFX と合い、検査にも通っているか。</summary>
        internal static bool IsCopyReady(string assetPath, out string reason)
        {
            CopyStatus status = GetStatus(assetPath);
            reason = status.IsReady ? null
                : !string.IsNullOrEmpty(status.Reason) ? status.Reason
                : s_BuildFailures.TryGetValue(assetPath, out string failure) ? failure : DescribeNotReady(status.State);
            return status.IsReady;
        }

        private static CopyStatus GetStatus(string path)
        {
            if (s_Statuses.TryGetValue(path, out CopyStatus status)) return status;
            // 元の VFX が消えた写しは、写しのパスのまま渡されます。
            status = OmniVfxCopyLedger.IsCopyPath(path)
                ? new CopyStatus(OmniVfxCopyState.Unsupported, OmniL10n.Tr("The original VFX of the logarithmic copy was not found: {0}", path))
                : new CopyStatus(OmniVfxCopyBuilder.Evaluate(path, out string reason), reason);
            s_Statuses.Add(path, status);
            return status;
        }

        private static string DescribeNotReady(OmniVfxCopyState state) => state == OmniVfxCopyState.Missing
            ? OmniL10n.Tr("There is no logarithmic copy")
            : OmniL10n.Tr("The logarithmic copy is out of date");

        private static string Describe(Dictionary<string, string> failures)
        {
            var paths = new List<string>(failures.Keys);
            paths.Sort(StringComparer.Ordinal);
            var text = new StringBuilder(OmniL10n.Tr("The logarithmic copies of these VFX could not be prepared:"));
            foreach (string path in paths) text.Append("\n  ・").Append(path).Append(": ").Append(failures[path]);
            return text.ToString();
        }

        /// <summary>
        /// VFX 資産の描画シェーダーの数と、そのうち対数で描けるものの数です。写しが今の元と合っていれば全部、そうでなければ 0 です。
        /// 先に <see cref="GenerateForAssetPaths(IEnumerable{string}, out string)"/> で写しを作ります。
        /// </summary>
        public static void CountPreparedShaders(VisualEffectAsset asset, out int renderShaders, out int preparedShaders)
        {
            renderShaders = 0;
            preparedShaders = 0;
            string path = GetSourcePath(asset);
            if (string.IsNullOrEmpty(path)) return;
            foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath(path))
                if (sub is Shader) renderShaders++;
            if (IsCopyReady(path, out _)) preparedShaders = renderShaders;
        }

        private static RadialVfxSceneState ScanSources(List<string> paths, int managedMaterials)
        {
            var state = new RadialVfxSceneState { RequiredAssets = paths.Count, ManagedRuntimeMaterials = managedMaterials };
            if (paths.Count == 0)
            {
                state.Backend = RadialVfxBackendState.Native;
                return state;
            }

            bool onlyMissing = true;
            foreach (string path in paths)
            {
                CopyStatus status = GetStatus(path);
                if (status.IsReady)
                {
                    state.ReadyAssets++;
                    continue;
                }

                onlyMissing &= status.State == OmniVfxCopyState.Missing;
                string failure = null;
                if (!status.IsBlocked && !s_BuildFailures.TryGetValue(path, out failure))
                {
                    state.StaleAssets++;
                    continue;
                }

                state.FaultedAssets++;
                state.LastError ??= path + ": " + (status.IsBlocked ? status.Reason : failure);
            }

            state.Backend = state.FaultedAssets > 0 ? RadialVfxBackendState.Faulted
                : state.StaleAssets == 0 ? RadialVfxBackendState.Ready
                : onlyMissing ? RadialVfxBackendState.NeedsGeneration : RadialVfxBackendState.Stale;
            return state;
        }

        /// <summary>
        /// 指定した資産を取り込み直します（中身が同じでも取り込むため ForceUpdate）。
        /// <para>
        /// 1件ずつ <see cref="AssetDatabase.ImportAsset(string, ImportAssetOptions)"/> を呼ぶと、資産ごとに Asset Pipeline の
        /// Refresh（全ての AssetPostprocessor の呼び出しを含む）が1回ずつ走ります。そこで
        /// <see cref="AssetDatabase.StartAssetEditing"/>／<see cref="AssetDatabase.StopAssetEditing"/> で1回の Refresh にまとめます。
        /// 各資産の取り込みの結果は1件ずつのときと同じです。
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

        /// <summary>資産のパスです。写しなら、元の VFX のパスへ直します。</summary>
        private static string GetSourcePath(VisualEffectAsset asset) =>
            asset == null ? null : OmniVfxCopyLedger.ToSourcePath(AssetDatabase.GetAssetPath(asset));

        /// <summary>写しを元の VFX へ直し、VFX でないものと重複を除いて、パスの順に並べます。</summary>
        private static List<string> NormalizeSources(IEnumerable<string> assetPaths)
        {
            var result = new SortedSet<string>(StringComparer.Ordinal);
            if (assetPaths != null)
            {
                foreach (string assetPath in assetPaths)
                {
                    string path = OmniVfxCopyLedger.ToSourcePath(assetPath);
                    if (RadialVfxUsage.IsVfxPath(path) && AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(VisualEffectAsset))
                        result.Add(path);
                }
            }

            return new List<string>(result);
        }

        private static List<string> CollectLoadedSceneSources(out int managedMaterials)
        {
            managedMaterials = 0;
            var result = new SortedSet<string>(StringComparer.Ordinal);
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
            {
                if (effect == null || EditorSceneManager.IsPreviewScene(effect.gameObject.scene) ||
                    !RadialSwitchSceneScope.Includes(effect.gameObject.scene)) continue;
                string path = GetSourcePath(effect.visualEffectAsset);
                if (!string.IsNullOrEmpty(path)) result.Add(path);

                Renderer renderer = effect.GetComponent<Renderer>();
                if (renderer == null) continue;
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material))) managedMaterials++;
                }
            }

            return new List<string>(result);
        }
    }
}
