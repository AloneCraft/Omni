using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Converter;
using Omni.Core;
using ScaleSpace;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// プロジェクトとシーンの Omni 関連問題を検出します。
    /// </summary>
    public static class OmniValidator
    {
        /// <summary>
        /// 現在のシーンとプロジェクト設定の全検査を実行します。
        /// </summary>
        public static List<OmniIssue> ValidateAll()
        {
            var issues = new List<OmniIssue>();
            ValidateCameras(issues);
            ValidateMaterials(issues);
            ValidateProjectSettings(issues);
            ValidateRadialBake(issues);
            ValidateFloatOrigin(issues);
            OmniShaderErrorChecker.AppendIssues(issues);
            return issues;
        }

        /// <summary>
        /// <see cref="ValidateAll"/> をメニューから実行し、結果をログへ出力します。
        /// これまで <see cref="ValidateAll"/> を呼び出す経路が無かった（デッドコード化していた）
        /// ため、UI窓の有無に関わらず動作確認できるようこのメニュー項目を用意する。
        /// </summary>
        [MenuItem("Tools/Omni/Validate Scene")]
        public static void RunAndLog()
        {
            List<OmniIssue> issues = ValidateAll();
            if (issues.Count == 0)
            {
                Debug.Log("[OmniValidator] 問題は見つかりませんでした。");
                return;
            }

            int fixable = issues.FindAll(i => i.IsFixable).Count;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[OmniValidator] {issues.Count}件の問題（うち自動修復可能: {fixable}件）");
            foreach (OmniIssue issue in issues)
            {
                sb.AppendLine($"  [{issue.SeverityLabel}/{issue.Category}] {issue.Description} → {issue.RecommendedFix}");
            }
            Debug.LogWarning(sb.ToString());
        }

        private static void ValidateCameras(List<OmniIssue> issues)
        {
            Camera[] cameras = Object.FindObjectsByType<Camera>();
            bool hasOmniCamera = false;
            int mainCameraCount = 0;

            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null) continue;

                if (cam.CompareTag("MainCamera")) mainCameraCount++;

                RadialCamera rc = cam.GetComponent<RadialCamera>();
                if (rc != null && rc.isActiveAndEnabled) hasOmniCamera = true;
            }

            if (!hasOmniCamera && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = "シーン内にアクティブな Omni Camera (RadialCamera コンポーネント) がありません。",
                    RecommendedFix = "MainCamera に RadialCamera コンポーネントを追加してください。",
                    IsFixable = true,
                });
            }

            if (mainCameraCount > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = $"MainCamera タグが {mainCameraCount} 個のカメラに付いています。",
                    RecommendedFix = "MainCamera タグは1つのカメラだけに付けてください。",
                    IsFixable = false,
                });
            }

            if (mainCameraCount == 0 && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = "MainCamera タグが付いたカメラがありません。",
                    RecommendedFix = "1つのカメラに MainCamera タグを設定してください。",
                    IsFixable = false,
                });
            }
        }

        private static void ValidateMaterials(List<OmniIssue> issues)
        {
            // シーン内で使われている非対応マテリアル
            Renderer[] renderers = Object.FindObjectsByType<Renderer>();

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;

                Material[] mats = renderer.sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] != null) continue;

                    // PrefabInstance のオーバーライドが実体の無いGUIDを指している
                    // （2026-08-01 のTerminalScene破損の原因）場合は、プレハブの
                    // デフォルトへ差し戻せば直る＝自動修復可能として区別する。
                    // それ以外（プレハブ化されていない、そもそも未設定）は手動対応。
                    bool isDanglingPrefabOverride = PrefabUtility.IsPartOfPrefabInstance(renderer.gameObject) &&
                        PrefabUtility.GetPrefabInstanceStatus(renderer.gameObject) != PrefabInstanceStatus.MissingAsset;

                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Warning,
                        Category = IssueCategory.Material,
                        Description = isDanglingPrefabOverride
                            ? $"壊れたマテリアル参照（実体の無いGUID）: {GetHierarchyPath(renderer.transform)}[{j}]"
                            : $"Missing Material: {GetHierarchyPath(renderer.transform)}[{j}]",
                        RecommendedFix = isDanglingPrefabOverride
                            ? "Tools > Omni > Repair Dangling Materials でプレハブのデフォルト値に戻せます。"
                            : "マテリアルを再設定してください。",
                        TargetAssetPath = AssetDatabase.GetAssetPath(renderer.gameObject),
                        TargetObjectId = GlobalObjectId.GetGlobalObjectIdSlow(renderer),
                        IsFixable = isDanglingPrefabOverride,
                    });
                }
            }

            ValidateOrphanedGeneratedMaterials(issues);
        }

        /// <summary>
        /// マニフェストにエントリの無い生成マテリアル（孤児）を検出します。
        /// </summary>
        /// <remarks>
        /// 孤児は元マテリアルへ戻せないため「標準レンダリングが選べない」詰みになりますが、
        /// Omni Manager の未解決警告に出るのは<b>シーンで実際に使われた後</b>です。実測では
        /// 孤児1件がシーンの101スロットから参照され、100件の未解決として現れました。
        /// 使う前にここで気付けるようにしておきます。
        /// <para>
        /// <c>Backfill Source Ids</c> は既存エントリだけを回るので孤児には効きません。
        /// 推奨手順は <c>Restore Orphaned Sources</c> です。
        /// </para>
        /// </remarks>
        private static void ValidateOrphanedGeneratedMaterials(List<OmniIssue> issues)
        {
            foreach (RadialOrphanSourceRestorer.Plan plan in RadialOrphanSourceRestorer.CollectPlans())
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Material,
                    Description = $"マニフェストに無い生成マテリアル: {plan.GeneratedPath}",
                    RecommendedFix = plan.CanRestore
                        ? $"Tools > Omni > Manifest > Restore Orphaned Sources で {plan.SourcePath} を復元できます。"
                        : plan.Blocker,
                    TargetAssetPath = plan.GeneratedPath,
                    IsFixable = false,
                });
            }
        }

        private static string GetHierarchyPath(Transform t)
        {
            string path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }

        /// <summary>
        /// Radial ベイクデータ（<see cref="RadialBakeData"/>）の陳腐化・欠落を検出します。
        /// シーンが RadialCamera を使っていない場合は対象外（ベイクが要らないため）です。
        /// </summary>
        private static void ValidateRadialBake(List<OmniIssue> issues)
        {
            RadialCamera[] cameras = Object.FindObjectsByType<RadialCamera>();
            RadialCamera activeDriver = null;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null && cameras[i].isActiveAndEnabled)
                {
                    activeDriver = cameras[i];
                    break;
                }
            }

            if (activeDriver == null)
                return;

            Scene scene = SceneManager.GetActiveScene();
            const string bakeTabHint = "Window > Omni > Omni Manager の「ベイク」タブで（再）ベイクしてください。";

            RadialBakeBinding binding = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                binding = roots[i].GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null) break;
            }

            if (binding == null || binding.Data == null)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = $"シーン「{scene.name}」は RadialCamera を使用していますが、ベイクデータがありません。",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
                return;
            }

            // 個々の陳腐化条件（欠落／設定不一致／内容変更）は RadialBaker.IsBakeStale に
            // 集約されています。RadialRenderingSwitch の「都度確認ダイアログ」も同じ判定を
            // 使うため、ここで独自にロジックを持つと 2 箇所が食い違う事故のもとになります。
            // ここでは Warning/Error の重大度の粒度だけ分けるため、severity 別に再判定します。
            if (RadialBaker.IsBakeStale(scene, activeDriver, out string staleReason))
            {
                bool isBindingCountError = staleReason.Contains("件数が一致しません") ||
                                           staleReason.Contains("Renderer 参照の欠落");
                issues.Add(new OmniIssue
                {
                    Severity = isBindingCountError ? IssueSeverity.Error : IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = $"シーン「{scene.name}」のベイクが無効です: {staleReason}",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }
        }

        private static void ValidateProjectSettings(List<OmniIssue> issues)
        {
            // Logical Precision の検証
            var severity = LogicalPrecisionValidation.Validate(
                LogicalPrecision.TotalBits,
                LogicalPrecision.FractionalBits,
                out string message);

            if (severity == LogicalPrecisionSeverity.Error)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Settings,
                    Description = $"Logical Precision 設定が無効です: {message}",
                    RecommendedFix = "Project Settings > Omni で設定を修正してください。",
                    IsFixable = false,
                });
            }
            else if (severity == LogicalPrecisionSeverity.Warning)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Settings,
                    Description = $"Logical Precision: {message}",
                    RecommendedFix = "Project Settings > Omni で設定を確認してください。",
                    IsFixable = false,
                });
            }
        }

        /// <summary>
        /// 「1つのTransformには書き手が1人だけ」「Focusは全ロード済みシーンで1つだけ」という、
        /// Logical / Float Origin の構成規則を検査します。
        /// </summary>
        private static void ValidateFloatOrigin(List<OmniIssue> issues)
        {
            LogicalTransform[] logicalTransforms = Object.FindObjectsByType<LogicalTransform>();
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                LogicalTransform lt = logicalTransforms[i];
                if (lt == null) continue;

                GameObject go = lt.gameObject;
                string path = GetHierarchyPath(lt.transform);
                GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(lt);

                if (go.TryGetComponent<FloatOriginFocus>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' に LogicalTransform と FloatOriginFocus が同居しています。",
                        RecommendedFix = "実カメラにはFloatOriginFocusだけを付け、LogicalTransformは付けないでください。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.GetComponent<CinemachineBrain>() != null ||
                    go.GetComponent<CinemachineVirtualCameraBase>() != null)
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' に LogicalTransform と CinemachineBrain/vcam が同居しています。" +
                            "どちらもTransformの書き手になろうとするため競合します。",
                        RecommendedFix = "実カメラにはFloatOriginFocusだけを付け、LogicalTransformは付けないでください。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent<CharacterController>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' に LogicalTransform と CharacterController が同居しています。" +
                            "どちらもTransformの書き手になろうとするため競合します。",
                        RecommendedFix = "LogicalTransformを外すか、CharacterControllerを別GameObjectへ移してください。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent(out Rigidbody rigidbody) && !rigidbody.isKinematic)
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' に LogicalTransform と 非kinematicな Rigidbody が同居しています。" +
                            "物理エンジンとLogicalTransformの両方がTransformの書き手になろうとするため競合します。",
                        RecommendedFix = "Rigidbodyをkinematicにするか、LogicalTransformを外してください。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent<LogicalFloatOriginIgnore>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Warning,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' に LogicalTransform と LogicalFloatOriginIgnore が同居しています（冗長）。",
                        RecommendedFix = "LogicalTransformを持つルートは自動的にシフト対象から除外されるため、" +
                            "LogicalFloatOriginIgnoreは不要です。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (lt.IsInForbiddenHierarchyPlacement())
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = $"'{path}' は禁止された階層配置です（LogicalTransform → 通常Transform → " +
                            "LogicalTransformの再開）。間のTransformのローカル変換が論理合成から抜け落ち、" +
                            "論理値と描画位置がズレます。",
                        RecommendedFix = "対象を直近のLogicalTransformの直接の子にするか、" +
                            "間のTransformにもLogicalTransformを付けてください。",
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }
            }

            // 共通基底OriginFocusで探すことで、Transform版(FloatOriginFocus)と
            // LogicalTransform版(LogicalOriginFocus)のどちらも1つとして数える。
            OriginFocus[] focuses = Object.FindObjectsByType<OriginFocus>();
            if (focuses.Length == 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = "Float Origin Focus（FloatOriginFocus/LogicalOriginFocus）を持つ有効な" +
                        "オブジェクトがありません。Float Originのリベースが発生しません。",
                    RecommendedFix = "実際に描画するカメラ（またはそれを載せたプレイヤーリグ）に" +
                        "FloatOriginFocusまたはLogicalOriginFocusを付けてください。",
                    IsFixable = false,
                });
            }
            else if (focuses.Length > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Scene,
                    Description = $"Float Origin Focus が {focuses.Length} 個有効です（1つだけである必要があります）。",
                    RecommendedFix = "1つを除いて無効化または削除してください。",
                    IsFixable = false,
                });
            }

            for (int i = 0; i < focuses.Length; i++)
            {
                OriginFocus focus = focuses[i];
                if (focus == null || !focus.TryGetComponent<LogicalFloatOriginIgnore>(out _)) continue;

                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Critical,
                    Category = IssueCategory.Scene,
                    Description = $"'{GetHierarchyPath(focus.transform)}' のFocusに LogicalFloatOriginIgnore が" +
                        "同居しています。Focusは必ずシフト対象である必要があります。",
                    RecommendedFix = "LogicalFloatOriginIgnoreを外してください（付けたままだとリベースが停止します）。",
                    TargetObjectId = GlobalObjectId.GetGlobalObjectIdSlow(focus),
                    IsFixable = false,
                });
            }

            LogicalCamera[] legacyLogicalCameras = Object.FindObjectsByType<LogicalCamera>();
            if (legacyLogicalCameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = $"廃止済みの LogicalCamera が {legacyLogicalCameras.Length} 個残っています。",
                    RecommendedFix = "Tools > Omni > Validate Logical Float Origin Migration で移行してください。",
                    IsFixable = false,
                });
            }
        }
    }
}
