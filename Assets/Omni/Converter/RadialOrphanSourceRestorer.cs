using System.Collections.Generic;
using System.IO;
using System.Text;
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
    /// アセットを新規作成するため、必ず確認ダイアログを挟みます（ベイクと違い、間違えると
    /// 意図しないファイルが増えます）。
    /// </para>
    /// </remarks>
    public static class RadialOrphanSourceRestorer
    {
        private const string GeneratedRoot = "Assets/Omni/Generated";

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

        [MenuItem("Tools/Omni/Manifest/Restore Orphaned Sources", priority = 201)]
        public static void Run()
        {
            List<Plan> plans = CollectPlans();
            if (plans.Count == 0)
            {
                Debug.Log("[OmniManifest] マニフェストに無い生成マテリアル（孤児）はありません。");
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
            sb.AppendLine($"マニフェストに無い生成マテリアルが {plans.Count} 件あります。");
            sb.AppendLine();
            if (restorable.Count > 0)
            {
                sb.AppendLine($"以下の {restorable.Count} 件について、元マテリアルを新規作成します:");
                for (int i = 0; i < restorable.Count && i < 20; i++)
                {
                    sb.AppendLine($"  ・{restorable[i].SourcePath}");
                }

                if (restorable.Count > 20)
                {
                    sb.AppendLine($"  … 他 {restorable.Count - 20} 件");
                }
            }
            else
            {
                sb.AppendLine("復元できるものはありません。");
            }

            if (blocked.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"復元対象外 {blocked.Count} 件（詳細はコンソール）");
            }

            LogBlocked(blocked);

            if (restorable.Count == 0)
            {
                Debug.LogWarning("[OmniManifest] " + sb);
                return;
            }

            if (!EditorUtility.DisplayDialog("元マテリアルの復元", sb.ToString(), "復元する", "キャンセル"))
            {
                Debug.Log("[OmniManifest] 元マテリアルの復元をキャンセルしました。");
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
            result.AppendLine($"[OmniManifest] 元マテリアルの復元: 成功 {restored}件 / 失敗 {failures.Count}件");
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
                        $"元アセットは存在します（{sourcePath}）。該当マテリアルを生成し直せば記録されます。"));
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
                failure = "生成マテリアルを読み込めません。";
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
                failure = "元マテリアルは作成しましたが、生成物への逆引き記録に失敗しました。";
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
                reason = "生成マテリアルのシェーダーが見つかりません。";
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrEmpty(shaderPath))
            {
                reason = "生成シェーダーのパスを取得できません。";
                return false;
            }

            if (OmniGuidManifest.ResolveSource(shaderPath) is Shader resolved)
            {
                sourceShader = resolved;
                return true;
            }

            reason = $"生成シェーダー（{shaderPath}）の元シェーダーを解決できません。" +
                     "先に Tools/Omni/Manifest/Backfill Source Ids を実行してください。";
            return false;
        }

        private static void LogBlocked(List<Plan> blocked)
        {
            if (blocked.Count == 0)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[OmniManifest] 復元対象外の孤児 {blocked.Count}件:");
            foreach (Plan plan in blocked)
            {
                sb.AppendLine($"  {plan.GeneratedPath}: {plan.Blocker}");
            }

            Debug.Log(sb.ToString());
        }
    }
}
