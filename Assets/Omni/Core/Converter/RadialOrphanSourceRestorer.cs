using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 元アセットが削除された生成マテリアル（孤児）から、元マテリアルを作り直します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>解決する問題。</b>生成後に元マテリアルを削除すると、生成物だけがシーンに残り
    /// 「標準レンダリングへ戻せない」状態になります。<see cref="RadialSourceResolver"/> の
    /// 3経路（マニフェストの guid+localId / guid+名前 / パス規則からの逆算）は
    /// どれも「既にある元アセットを探す」ものなので、元が消えていると全滅します。
    /// </para>
    /// <para>
    /// <b>なぜバックフィルでは直らないか。</b>
    /// <see cref="RadialSourceResolver.BackfillSourceIds"/> は
    /// <see cref="OmniGuidManifest.EnumeratePaths"/>（＝既存エントリ）だけを回ります。
    /// マニフェストにエントリ自体が無い孤児は<b>一度も訪問されません</b>。
    /// 実測（CameraCombinationVerification）では、生成 .mat 394件のうち孤児は1件でしたが、
    /// それがシーンの101スロットから参照されていたため未解決100件として現れていました。
    /// </para>
    /// <para>
    /// <b>復元内容が一意に決まる理由。</b>生成マテリアルは元マテリアルからプロパティを
    /// コピーして作られており、そのシェーダーは「元シェーダーの生成版」です。生成シェーダーの
    /// マニフェストエントリから元シェーダーを引けるので、<c>元シェーダー + 生成物のプロパティ</c>
    /// で元マテリアルを再構成できます。推測は入りません。
    /// </para>
    /// <para>
    /// どこからも参照されていない孤児は、アセット変更後のEditorのアイドル時に
    /// <c>RadialOrphanGeneratedAssetSweeper</c>（Omni.Manager）がごみ箱へ移します。
    /// この復元が意味を持つのは、Scene等から参照されていて残された孤児です。
    /// </para>
    /// <para>
    /// アセットを新規作成するため、必ず確認ダイアログを挟みます（ベイクと違い、間違えると
    /// 意図しないファイルが増えます）。
    /// </para>
    /// </remarks>
    public static class RadialOrphanSourceRestorer
    {
        private const string GeneratedRoot = OmniGeneratedAssetPaths.GeneratedRoot;

        /// <summary>1件分の復元計画です。</summary>
        public readonly struct Plan
        {
            /// <summary>孤児になっている生成マテリアルのパス。</summary>
            public readonly string GeneratedPath;

            /// <summary>復元先の元マテリアルのパス。復元できない場合は null。</summary>
            public readonly string SourcePath;

            /// <summary>復元できない場合の理由。復元可能なら null。</summary>
            public readonly string Blocker;

            public Plan(string generatedPath, string sourcePath, string blocker)
            {
                GeneratedPath = generatedPath;
                SourcePath = sourcePath;
                Blocker = blocker;
            }

            /// <summary>復元可能かどうか。</summary>
            public bool CanRestore => Blocker == null && !string.IsNullOrEmpty(SourcePath);
        }

        public static void Run()
        {
            List<Plan> plans = CollectPlans();
            if (plans.Count == 0)
            {
                Debug.Log(OmniL10n.Tr("[OmniManifest] There are no generated materials missing from the manifest (orphans)."));
                return;
            }

            var restorable = new List<Plan>();
            var blocked = new List<Plan>();
            foreach (Plan plan in plans)
            {
                if (plan.CanRestore)
                {
                    restorable.Add(plan);
                }
                else
                {
                    blocked.Add(plan);
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr("There are {0} generated materials missing from the manifest.", plans.Count));
            sb.AppendLine();
            if (restorable.Count > 0)
            {
                sb.AppendLine(OmniL10n.Tr(
                    "The original materials will be newly created for the following {0}:", restorable.Count));
                for (int i = 0; i < restorable.Count && i < 20; i++)
                {
                    sb.AppendLine(OmniL10n.Tr("  - {0}", restorable[i].SourcePath));
                }

                if (restorable.Count > 20)
                {
                    sb.AppendLine(OmniL10n.Tr("  ... and {0} more", restorable.Count - 20));
                }
            }
            else
            {
                sb.AppendLine(OmniL10n.Tr("There is nothing that can be restored."));
            }

            if (blocked.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(OmniL10n.Tr("{0} not restorable (see Console for details)", blocked.Count));
            }

            LogBlocked(blocked);

            if (restorable.Count == 0)
            {
                Debug.LogWarning("[OmniManifest] " + sb);
                return;
            }

            if (!EditorUtility.DisplayDialog(OmniL10n.Tr("Restore Original Materials"), sb.ToString(),
                    OmniL10n.Tr("Restore"), OmniL10n.Tr("Cancel")))
            {
                Debug.Log(OmniL10n.Tr("[OmniManifest] Cancelled restoring original materials."));
                return;
            }

            int restored = 0;
            var failures = new List<string>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (Plan plan in restorable)
                {
                    if (TryRestore(plan, out string failure))
                    {
                        restored++;
                    }
                    else
                    {
                        failures.Add($"{plan.GeneratedPath}: {failure}");
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            var result = new StringBuilder();
            result.AppendLine(OmniL10n.Tr(
                "[OmniManifest] Restore original materials: succeeded {0} / failed {1}", restored, failures.Count));
            foreach (string failure in failures)
            {
                result.AppendLine("  " + failure);
            }

            if (failures.Count > 0)
            {
                Debug.LogWarning(result.ToString());
            }
            else
            {
                Debug.Log(result.ToString());
            }
        }

        /// <summary>
        /// マニフェストにエントリの無い生成マテリアルを集め、復元可否を判定します。
        /// </summary>
        public static List<Plan> CollectPlans()
        {
            var known = new HashSet<string>(OmniGuidManifest.EnumeratePaths());
            var plans = new List<Plan>();

            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { GeneratedRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || known.Contains(path))
                {
                    continue;
                }

                if (!RadialSourceResolver.TryGetRestorableSourcePath(
                        path, out string sourcePath, out string reason))
                {
                    plans.Add(new Plan(path, null, reason));
                    continue;
                }

                if (AssetDatabase.LoadAssetAtPath<Material>(sourcePath) != null)
                {
                    // 元は残っている。エントリが無いだけなので、通常の生成経路で記録し直せます。
                    plans.Add(new Plan(path, null,
                        OmniL10n.Tr(
                            "The original asset exists ({0}). Regenerating the corresponding material will record it.",
                            sourcePath)));
                    continue;
                }

                plans.Add(new Plan(path, sourcePath, null));
            }

            plans.Sort(static (a, b) => string.CompareOrdinal(a.GeneratedPath, b.GeneratedPath));
            return plans;
        }

        private static bool TryRestore(in Plan plan, out string failure)
        {
            failure = null;

            var generated = AssetDatabase.LoadAssetAtPath<Material>(plan.GeneratedPath);
            if (generated == null)
            {
                failure = OmniL10n.Tr("The generated material could not be loaded.");
                return false;
            }

            if (!TryResolveSourceShader(generated, out Shader sourceShader, out string shaderReason))
            {
                failure = shaderReason;
                return false;
            }

            string directory = Path.GetDirectoryName(plan.SourcePath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(Path.GetFullPath(directory)))
            {
                Directory.CreateDirectory(Path.GetFullPath(directory));
            }

            // 先に元シェーダーで作ってからプロパティを写します。CopyPropertiesFromMaterial は
            // シェーダーごと持ち込むことがあるため、最後に必ず貼り直して確定させます。
            var restoredMaterial = new Material(sourceShader);
            restoredMaterial.CopyPropertiesFromMaterial(generated);
            if (restoredMaterial.shader != sourceShader)
            {
                restoredMaterial.shader = sourceShader;
            }

            restoredMaterial.name = Path.GetFileNameWithoutExtension(plan.SourcePath);
            AssetDatabase.CreateAsset(restoredMaterial, plan.SourcePath);

            // 通常の変換経路へ通して、既存の生成物へ逆引きを記録し直します。
            // ConvertMaterial は出力先が既にある場合の自己修復分岐を持ち、GUID を変えずに
            // sourceGuid だけを埋め直します（生成物の GUID が変わるとシーン参照が全滅するため、
            // ここを自前の RecordGuid で済ませてはいけません）。
            if (RadialMaterialConverter.ConvertMaterial(restoredMaterial) == null)
            {
                failure = OmniL10n.Tr(
                    "The original material was created, but recording the reverse lookup to the generated item failed.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 生成マテリアルが使っている生成シェーダーから、元シェーダーを引きます。
        /// </summary>
        private static bool TryResolveSourceShader(Material generated, out Shader sourceShader,
                                                   out string reason)
        {
            sourceShader = null;
            reason = null;

            Shader shader = generated.shader;
            if (shader == null)
            {
                reason = OmniL10n.Tr("The generated material's shader was not found.");
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrEmpty(shaderPath))
            {
                reason = OmniL10n.Tr("Could not get the generated shader's path.");
                return false;
            }

            if (OmniGuidManifest.ResolveSource(shaderPath) is Shader resolved)
            {
                sourceShader = resolved;
                return true;
            }

            reason = OmniL10n.Tr(
                "Cannot resolve the original shader for the generated shader ({0}). " +
                "Run Backfill Source Ids first.", shaderPath);
            return false;
        }

        private static void LogBlocked(List<Plan> blocked)
        {
            if (blocked.Count == 0)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr("[OmniManifest] Orphans not eligible for restore: {0}", blocked.Count));
            foreach (Plan plan in blocked)
            {
                sb.AppendLine($"  {plan.GeneratedPath}: {plan.Blocker}");
            }

            Debug.Log(sb.ToString());
        }
    }
}
