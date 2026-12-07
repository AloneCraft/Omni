using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Converter;
using Omni.Core;
using Omni.Editor.BatchRendering;
using Omni.Localization;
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
            ValidateLightProbeSpace(issues);
            ValidateTransformConfiguration(issues);
            ValidateFarPositionalLights(issues);
            OmniShaderErrorChecker.AppendIssues(issues);
            return issues;
        }

        /// <summary>
        /// <see cref="ValidateAll"/> を直接実行し、結果をログへ出力するEditor自動化用の入口です。
        /// Omni Managerの表示状態に関わらず検証できます。
        /// </summary>
        public static void RunAndLog()
        {
            List<OmniIssue> issues = ValidateAll();
            if (issues.Count == 0)
            {
                Debug.Log(OmniL10n.Tr("[OmniValidator] No issues found."));
                return;
            }

            int fixable = issues.FindAll(i => i.IsFixable).Count;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[OmniValidator] {0} issue(s) ({1} auto-fixable)", issues.Count, fixable));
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
                    Description = OmniL10n.Tr(
                        "No active Omni Camera (RadialCamera component) in the scene."),
                    RecommendedFix = OmniL10n.Tr("Add a RadialCamera component to MainCamera."),
                    IsFixable = true,
                });
            }

            if (mainCameraCount > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = OmniL10n.Tr("{0} cameras have the MainCamera tag.", mainCameraCount),
                    RecommendedFix = OmniL10n.Tr("Only one camera should have the MainCamera tag."),
                    IsFixable = false,
                });
            }

            if (mainCameraCount == 0 && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = OmniL10n.Tr("No camera has the MainCamera tag."),
                    RecommendedFix = OmniL10n.Tr("Set the MainCamera tag on one camera."),
                    IsFixable = false,
                });
            }
        }

        /// <summary>
        /// 原点から遠い Point／Spot を調べます(設計: DevelopmentDocs/refactoring-designs/20261113-1642-logical-far-lights.md の段階 3)。
        /// 1. 安全域の外にあるのに Logical の祖先を持たない光は、描く Camera の近くへ置き直されず、照明が帯や欠けになります。
        /// 2. 有効な RadialCamera から far より遠い光は、Unity の光の取捨で外れて照らしません(LIGHT-FAR-001。直すまでの診断)。
        /// </summary>
        private static void ValidateFarPositionalLights(List<OmniIssue> issues) =>
            AppendFarPositionalLightIssues(issues, Object.FindObjectsByType<Light>(), Object.FindObjectsByType<RadialCamera>());

        /// <summary>渡した光と RadialCamera だけで <see cref="ValidateFarPositionalLights"/> と同じ判定をします(試験用の入口)。</summary>
        internal static void AppendFarPositionalLightIssues(List<OmniIssue> issues, IEnumerable<Light> lights, IEnumerable<RadialCamera> radialCameras)
        {
            var cameras = new List<(Camera camera, Omni.Logical.RenderPose pose)>();
            foreach (RadialCamera radial in radialCameras)
            {
                if (radial == null || !radial.isActiveAndEnabled || !radial.TryGetComponent(out Camera camera)) continue;
                if (Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose pose) && pose.PrecisionGuaranteed)
                    cameras.Add((camera, pose));
            }
            foreach (Light light in lights)
            {
                if (light == null || !light.isActiveAndEnabled ||
                    (light.type != LightType.Point && light.type != LightType.Spot)) continue;
                bool logical = Omni.Logical.RenderPose.TryResolve(light.transform, out Omni.Logical.RenderPose lightPose) &&
                    lightPose.PrecisionGuaranteed;
                if (!logical)
                {
                    if (light.transform.position.magnitude > Omni.Logical.PhysicalSafety.Limit)
                    {
                        issues.Add(new OmniIssue
                        {
                            Severity = IssueSeverity.Warning,
                            Category = IssueCategory.Scene,
                            Description = OmniL10n.Tr(
                                "Light '{0}' is outside the safe range without a Logical Transform ancestor; it is not moved near the rendering camera and its lighting may band or be missing.",
                                GetHierarchyPath(light.transform)),
                            RecommendedFix = OmniL10n.Tr(
                                "Place the light under an object that has a Logical Transform (a Logical frame)."),
                            IsFixable = false,
                        });
                    }
                    continue;
                }
                foreach ((Camera camera, Omni.Logical.RenderPose cameraPose) in cameras)
                {
                    if (!Omni.Logical.Position3.TryDifference(lightPose.Position, cameraPose.Position, out Omni.Logical.Vector3 offset) ||
                        !Omni.Logical.Vector3.TryLength(offset, out Omni.Logical.Scalar length) ||
                        !length.TryToDouble(out double distance)) continue;
                    // 写像して描く間、far は光の届く範囲まで広がる(RadialGlobalRenderSystem)。広げられる上限より遠くだけを照らす光を警告する。
                    float reachable = Mathf.Max(camera.farClipPlane,
                        RadialGlobalRenderSystem.MaxPositionalLightFar(camera, camera.GetComponent<RadialCamera>()));
                    if (distance - light.range > reachable)
                    {
                        issues.Add(new OmniIssue
                        {
                            Severity = IssueSeverity.Warning,
                            Category = IssueCategory.Scene,
                            Description = OmniL10n.Tr(
                                "Light '{0}' is farther than camera '{1}' can light ({2} m, limited by the ratio to the near clip plane); it does not light objects.",
                                GetHierarchyPath(light.transform), camera.name, reachable),
                            RecommendedFix = OmniL10n.Tr(
                                "Keep point and spot lights within that distance, raise the camera's near clip plane, or use a Directional Light for very distant light sources."),
                            IsFixable = false,
                        });
                        break;
                    }
                }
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
                            ? OmniL10n.Tr(
                                "Broken material reference (GUID with no asset): {0}[{1}]",
                                GetHierarchyPath(renderer.transform), j)
                            : OmniL10n.Tr(
                                "Missing Material: {0}[{1}]", GetHierarchyPath(renderer.transform), j),
                        RecommendedFix = isDanglingPrefabOverride
                            ? OmniL10n.Tr(
                                "Repair Dangling Materials can restore the prefab's default value.")
                            : OmniL10n.Tr("Please reassign the material."),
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
                    Description = OmniL10n.Tr(
                        "Generated material not in the manifest: {0}", plan.GeneratedPath),
                    RecommendedFix = plan.CanRestore
                        ? OmniL10n.Tr(
                            "Restore Orphaned Sources can restore {0}.",
                            plan.SourcePath)
                        : plan.Blocker,
                    TargetAssetPath = plan.GeneratedPath,
                    IsFixable = false,
                });
            }
        }

        // Cinemachineは任意のpackageなので、型名で検出してコンパイル時の依存を持たない。
        private const string CinemachineBrainTypeName = "Unity.Cinemachine.CinemachineBrain";
        private const string CinemachineVirtualCameraBaseTypeName = "Unity.Cinemachine.CinemachineVirtualCameraBase";

        /// <summary>
        /// GameObjectがCinemachineBrainかvcam（CinemachineVirtualCameraBaseの派生）を持てばtrueです。
        /// どちらもTransformの書き手になるため、LogicalTransformと同居できません。
        /// </summary>
        internal static bool HasCinemachineTransformWriter(GameObject go)
        {
            foreach (Component component in go.GetComponents<Component>())
            {
                if (component == null)
                {
                    continue;
                }
                for (System.Type type = component.GetType(); type != null; type = type.BaseType)
                {
                    if (type.FullName == CinemachineBrainTypeName ||
                        type.FullName == CinemachineVirtualCameraBaseTypeName)
                    {
                        return true;
                    }
                }
            }
            return false;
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
        /// Radial ベイクデータ（<see cref="Omni.Rendering.Radial.BakeData"/>）の陳腐化・欠落を検出します。
        /// シーンが RadialCamera を使っていない場合は対象外（ベイクが要らないため）です。
        /// </summary>
        private static void ValidateRadialBake(List<OmniIssue> issues)
        {
            // 自動付与のRadialCameraはDontSaveInEditorでFindObjectsByType<RadialCamera>に出ないため、Cameraを経由して探します。
            var cameras = new List<RadialCamera>();
            RadialCamera.FindAll(cameras);
            RadialCamera activeDriver = null;
            for (int i = 0; i < cameras.Count; i++)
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
            string bakeTabHint = OmniL10n.Tr(
                "(Re-)bake it in the \"Precompute (Bake)\" tab of Omni Manager, opened from the Scene View Omni Overlay.");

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
                    Description = OmniL10n.Tr(
                        "Scene \"{0}\" uses RadialCamera but has no bake data.", scene.name),
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
                return;
            }

            // 個々の陳腐化条件（欠落／設定不一致／内容変更）は RadialBaker.IsBakeStale に
            // 集約されています。RadialRenderingSwitch の「都度確認ダイアログ」も同じ判定を
            // 使うため、ここで独自にロジックを持つと 2 箇所が食い違う事故のもとになります。
            // ここでは Warning/Error の重大度の粒度だけ分けるため、severity 別に再判定します。
            if (RadialBaker.IsBakeStale(scene, activeDriver, out RadialBakeStaleReason staleCode, out string staleReason))
            {
                bool isBindingCountError = staleCode == RadialBakeStaleReason.BindingCountMismatch ||
                                           staleCode == RadialBakeStaleReason.MissingRendererReference;
                issues.Add(new OmniIssue
                {
                    Severity = isBindingCountError ? IssueSeverity.Error : IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "Bake for scene \"{0}\" is invalid: {1}", scene.name, staleReason),
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }
        }

        private static void ValidateProjectSettings(List<OmniIssue> issues)
{}

        /// <summary>
        /// BRGが実際に照会するLight Probe sampleと、Sceneに保存された明示契約を検証します。
        /// 推定結果は警告に留め、確認付き修復は専用ウィンドウへ委ねます。
        /// </summary>
        private static void ValidateLightProbeSpace(List<OmniIssue> issues)
        {
            Scene scene = SceneManager.GetActiveScene();
            OmniLightProbeSpaceValidationReport report =
                OmniLightProbeSpaceValidator.AnalyzeScene(scene);
            AppendLightProbeSpaceIssueForTests(issues, report);
        }

        /// <summary>
        /// Light Probe空間診断をOmni Managerのissue契約へ変換します。
        /// 専用画面での再検証と確認が必要なため、修復可能な推定でもauto-fixにはしません。
        /// </summary>
        internal static void AppendLightProbeSpaceIssueForTests(
            List<OmniIssue> issues,
            OmniLightProbeSpaceValidationReport report)
        {
            if (issues == null || report == null)
            {
                return;
            }

            if (report.Status != OmniLightProbeSpaceStatus.MissingFixable &&
                report.Status != OmniLightProbeSpaceStatus.MissingAmbiguous &&
                report.Status != OmniLightProbeSpaceStatus.ContractViolation)
            {
                return;
            }

            string sceneIdentity = string.IsNullOrEmpty(report.Scene.path)
                ? report.Scene.name
                : report.Scene.path;
            issues.Add(new OmniIssue
            {
                Severity = report.Status == OmniLightProbeSpaceStatus.ContractViolation
                    ? IssueSeverity.Error
                    : IssueSeverity.Warning,
                Category = IssueCategory.Scene,
                Description = OmniL10n.Tr(
                    "Light Probe space issue in scene \"{0}\": {1}",
                    sceneIdentity,
                    report.Reason),
                RecommendedFix = OmniL10n.Tr(
                    "Run Validate in the Omni Light Probe Space Inspector of the display root " +
                    "to review the diagnosis and apply the confirmed repair when it is unambiguous."),
                TargetAssetPath = report.Scene.path,
                TargetObjectId = report.CandidateRoot != null
                    ? GlobalObjectId.GetGlobalObjectIdSlow(report.CandidateRoot)
                    : default,
                IsFixable = false,
            });
        }

        /// <summary>
        /// LogicalTransformのTransform writer競合と階層構成規則を検査します。
        /// </summary>
        private static void ValidateTransformConfiguration(List<OmniIssue> issues)
        {
            Omni.Logical.Transform[] logicalTransforms = Object.FindObjectsByType<Omni.Logical.Transform>();
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                Omni.Logical.Transform lt = logicalTransforms[i];
                if (lt == null) continue;

                GameObject go = lt.gameObject;
                string path = GetHierarchyPath(lt.transform);
                GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(lt);


                if (HasCinemachineTransformWriter(go))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and CinemachineBrain/vcam. Both try to become " +
                            "the Transform's writer, so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Do not put LogicalTransform on a camera controlled by Cinemachine."),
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
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and CharacterController. Both try to become " +
                            "the Transform's writer, so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Remove LogicalTransform, or move CharacterController to a separate GameObject."),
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
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and a non-kinematic Rigidbody. Both the " +
                            "physics engine and LogicalTransform try to become the Transform's writer, " +
                            "so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Make the Rigidbody kinematic, or remove LogicalTransform."),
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
                        Description = OmniL10n.Tr(
                            "'{0}' is in a forbidden hierarchy placement (LogicalTransform → ordinary " +
                            "Transform → LogicalTransform resumes). The local transform of the Transform " +
                            "in between drops out of the logical composition, so the logical value and " +
                            "the render position diverge.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Make the target a direct child of the nearest LogicalTransform, or add " +
                            "LogicalTransform to the Transform(s) in between as well."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }
            }

        }
    }
}
