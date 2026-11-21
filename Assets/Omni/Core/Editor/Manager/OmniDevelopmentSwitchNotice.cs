#if OMNI_DEVELOPMENT
using System;
using System.Collections.Generic;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 開発リポジトリで「対数への切替」を実行したときに、追跡中の元データ（.mat／.unity）が書き換わることを知らせます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 切替は永続Material自身のShaderを書き換えて保存し、台帳（<see cref="OmniMaterialShaderMappingStore"/>）に記録します。
    /// 台帳は <c>Assets/Radial/</c>（git管理外）にあるので、書き換わった元データだけがgitの差分として残ります。
    /// 保存を止めると、Domain Reload（コンパイルのたび）でMaterialがディスクから読み直されて対数が解け、
    /// 台帳だけが「適用済み」のまま食い違うため、保存は止められません。
    /// </para>
    /// <para>
    /// 書き換わった資産はコミットしてよい（GUID台帳も同じコミットに含める。Docs/RadialGenerator.md）ので、実行前に確認し、
    /// 適用中は通知を出し続けます。戻すときは <c>git restore</c> ではなく「標準レンダリング」（台帳による厳密な復元）を使います。
    /// 配布パッケージには含めません（<c>OMNI_DEVELOPMENT</c> のときだけコンパイルします）。
    /// </para>
    /// </remarks>
    internal static class OmniDevelopmentSwitchNotice
    {
        /// <summary>テストが確認ダイアログを置き換えるためのフックです。null なら実際のダイアログを出します。</summary>
        internal static Func<bool> ConfirmationForTests;

        /// <summary>台帳に記録された、適用中の切替の件数（Material・Built-in置換・診断置換の合計）を返します。台帳が無ければ0です。</summary>
        internal static int AppliedCount()
        {
            OmniMaterialShaderMappingStore store =
                AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(
                    OmniGeneratedAssetPaths.MaterialMappingPath);
            return store == null ? 0 : Count(store.Entries.Count, store.BuiltInReplacements.Count, store.DiagnosticReplacements.Count);
        }

        internal static int Count(int entries, int builtIn, int diagnostic)
        {
            return Math.Max(0, entries) + Math.Max(0, builtIn) + Math.Max(0, diagnostic);
        }

        /// <summary>切替の前に、追跡中の元データが書き換わることを確認します。続行するならtrueです。</summary>
        internal static bool ConfirmSwitchToRadial()
        {
            if (ConfirmationForTests != null)
            {
                return ConfirmationForTests();
            }

            return EditorUtility.DisplayDialog(
                OmniL10n.Tr("Confirm Radial switch in the development repository"),
                ConfirmationMessage(),
                OmniL10n.Tr("Continue"),
                OmniL10n.Tr("Cancel"));
        }

        /// <summary>確認画面にも表示する、作業ツリーへの変更と復元の案内です。</summary>
        internal static string ConfirmationMessage() =>
            OmniL10n.Tr(
                    "The switch rewrites tracked source assets (.mat / .unity), so they show up as git changes.\n\n"
                    + "You may commit them in the converted state; include ProjectSettings/Omni/Generated.manifest.json in the same commit, "
                    + "because it keeps the GUIDs of the generated assets. To undo, use \"Standard Rendering\" in the Manager, not git restore alone: "
                    + "the ledger would go out of sync.\n\n"
                    + "Continue?");

        /// <summary>適用中の切替があるときだけ、通知を1件足します。</summary>
        internal static void Collect(List<OmniManagerNotice> notices)
        {
            Collect(notices, AppliedCount());
        }

        internal static void Collect(List<OmniManagerNotice> notices, int appliedCount)
        {
            if (appliedCount <= 0)
            {
                return;
            }

            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Warning,
                OmniL10n.Tr(
                    "Radial switch is applied to {0} tracked asset(s) (git changes). Commit them together with ProjectSettings/Omni/Generated.manifest.json, or switch back with \"Standard Rendering\".",
                    appliedCount)));
        }
    }
}
#endif
