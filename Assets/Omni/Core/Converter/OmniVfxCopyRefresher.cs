using System;
using System.Collections.Generic;
using System.IO;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// 今ある VFX の写しを新しく保ちます。元の VFX、使っている Shader Graph と .shader、足す HLSL、Unity の版が変わったら作り直し、検査します。
    /// <para>
    /// まだ無い写しは作りません（使わない VFX の取り込みを増やさないため）。直接書き換えられた写しは上書きせず、Console に 1 回だけ出します。
    /// 元の VFX が消えた写しも残します。元が戻れば、写しの印から元を引けて、参照が直るためです。片付けは Omni Manager から行います
    /// （<see cref="TrashOrphanedCopies"/>）。
    /// 取り込みの途中では何もせず、落ち着いてから delayCall で行います。
    /// </para>
    /// </summary>
    internal sealed class OmniVfxCopyRefresher : AssetPostprocessor
    {
        private static bool s_Scheduled;
        // 失敗を出した写しと、その理由です。同じ理由を、資産が変わるたびに繰り返し出しません。
        private static readonly Dictionary<string, string> s_Reported = new Dictionary<string, string>(StringComparer.Ordinal);

        [InitializeOnLoadMethod]
        private static void Initialize() => Schedule();

        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (Touches(importedAssets) | Touches(deletedAssets) | Touches(movedAssets) | Touches(movedFromAssetPaths)) Schedule();
        }

        private static bool Touches(string[] paths)
        {
            bool touches = false;
            foreach (string path in paths)
            {
                if (path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) && OmniProductPaths.IsUnder(path, "Runtime/Sharders"))
                {
                    OmniVfxCopyLedger.InvalidateEnvironment();
                    touches = true;
                }
                else if (RadialVfxUsage.IsVfxPath(path) || path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ||
                    // Output Single Mesh が使う、利用者の .shader です。Omni が作る対数版は入れません。
                    (path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                     !path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    touches = true;
                }
            }

            return touches;
        }

        private static void Schedule()
        {
            if (s_Scheduled) return;
            s_Scheduled = true;
            EditorApplication.delayCall += RefreshWhenIdle;
        }

        private static void RefreshWhenIdle()
        {
            s_Scheduled = false;
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Schedule();
                return;
            }

            Report(RefreshExistingCopies());
        }

        /// <summary>写しを作れなかった VFX と理由を Console に出します。同じ VFX の同じ理由は 1 回だけです。</summary>
        internal static void Report(Dictionary<string, string> failures)
        {
            foreach (KeyValuePair<string, string> failure in failures)
            {
                if (s_Reported.TryGetValue(failure.Key, out string reported) && reported == failure.Value) continue;
                s_Reported[failure.Key] = failure.Value;
                Debug.LogError("[Omni VFX] " + failure.Value, AssetDatabase.LoadMainAssetAtPath(failure.Key));
            }
        }

        /// <summary>
        /// 元の資産が消えた写しのパスです。Omni の印があり、書いた時のまま中身が変わっていないものだけを返します。
        /// 開いている Scene が使っている写しは入れません。開いていない Scene と Prefab の参照は調べません。
        /// </summary>
        internal static List<string> FindOrphanedCopies()
        {
            var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
            {
                if (effect.visualEffectAsset == null) continue;
                inUse.UnionWith(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(effect.visualEffectAsset), true));
            }

            var orphaned = new List<string>();
            List<string> copies = OmniVfxCopyLedger.EnumerateVfxCopies();
            orphaned.AddRange(copies.FindAll(copyPath => IsOrphaned(copyPath, inUse)));
            // Shader Graph の写しは、残る VFX の写しが使っていないものだけです。
            foreach (string copyPath in copies)
                if (!orphaned.Contains(copyPath)) inUse.UnionWith(AssetDatabase.GetDependencies(copyPath, true));
            orphaned.AddRange(OmniVfxCopyLedger.EnumerateGraphCopies().FindAll(copyPath => IsOrphaned(copyPath, inUse)));
            return orphaned;
        }

        /// <summary>
        /// <see cref="FindOrphanedCopies"/> の写しをごみ箱へ移し、移したパスを返します。自動では呼びません（Omni Manager のボタン）。
        /// </summary>
        internal static List<string> TrashOrphanedCopies()
        {
            List<string> moved = FindOrphanedCopies().FindAll(AssetDatabase.MoveAssetToTrash);
            if (moved.Count > 0)
                Debug.Log(OmniL10n.Tr("[Omni VFX] Moved logarithmic copies whose original no longer exists to the trash: {0}", string.Join(", ", moved)));
            return moved;
        }

        private static bool IsOrphaned(string copyPath, HashSet<string> inUse) =>
            !inUse.Contains(copyPath) && OmniVfxCopyLedger.TryReadStamp(copyPath, out OmniVfxCopyLedger.Stamp stamp) &&
            OmniVfxCopyLedger.FindSource(stamp) == null &&
            stamp.Output == OmniVfxCopyLedger.Hash(OmniVfxCopyLedger.ReadText(OmniVfxCopyLedger.IoPath(copyPath)));

        /// <summary>今ある写しを全部調べ、古いものを作り直します。失敗を、元の VFX のパスごとに理由を付けて返します。</summary>
        internal static Dictionary<string, string> RefreshExistingCopies()
        {
            var failures = new Dictionary<string, string>(StringComparer.Ordinal);
            var stale = new List<string>();
            foreach (string copyPath in OmniVfxCopyLedger.EnumerateVfxCopies())
            {
                if (!OmniVfxCopyLedger.TryReadStamp(copyPath, out OmniVfxCopyLedger.Stamp stamp)) continue;
                string sourcePath = OmniVfxCopyLedger.FindSource(stamp);
                if (sourcePath == null) continue;
                OmniVfxCopyState state = OmniVfxCopyBuilder.Evaluate(sourcePath, out string reason);
                if (state == OmniVfxCopyState.Current)
                {
                    s_Reported.Remove(sourcePath);
                    continue;
                }

                if (state == OmniVfxCopyState.Edited || state == OmniVfxCopyState.Foreign || state == OmniVfxCopyState.Unsupported)
                    failures[sourcePath] = reason;
                else
                    stale.Add(sourcePath);
            }

            if (stale.Count > 0 && !OmniVfxCopyBuilder.TryBuild(stale, out Dictionary<string, string> buildFailures))
                foreach (KeyValuePair<string, string> failure in buildFailures) failures[failure.Key] = failure.Value;
            return failures;
        }
    }
}
