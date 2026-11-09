using Omni.BatchRendering;
using Omni.Converter;
using Omni.Lighting;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// 明示されたLight Probe空間契約だけをPlayer Build時にfail-closedで検証します。
    /// 推定警告からBuild SceneコピーへComponentを追加することはありません。
    /// </summary>
    internal sealed class OmniLightProbeSpaceBuildGuard : IProcessSceneWithReport
    {
        private const string RevalidationGuidance =
            "the Validate button in the Omni Light Probe Space Inspector of the display root";

        public int callbackOrder => -290;

        /// <summary>
        /// Play開始を妨げず、実際のPlayer Build Sceneだけを検証します。対数を使わないPlayer Build
        /// （<see cref="OmniBuildRadialScope"/>）では検証しません。
        /// </summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !scene.IsValid() || !scene.isLoaded ||
                OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                return;
            }
            ValidateOrThrow(scene);
            OmniLightProbeSpaceValidationReport diagnostic =
                OmniLightProbeSpaceValidator.AnalyzeSceneForBuild(scene);
            if (diagnostic.Status == OmniLightProbeSpaceStatus.ContractViolation)
            {
                throw new BuildFailedException(diagnostic.Reason);
            }
            if (diagnostic.Status == OmniLightProbeSpaceStatus.MissingFixable ||
                diagnostic.Status == OmniLightProbeSpaceStatus.MissingAmbiguous)
            {
                string root = diagnostic.CandidateRoot != null
                    ? GetHierarchyPath(diagnostic.CandidateRoot)
                    : "<ambiguous>";
                Debug.LogWarning(
                    $"[Omni][LightProbeSpace][Build] status={diagnostic.Status}, " +
                    $"Scene='{scene.path}', root='{root}', " +
                    $"rendererCount={diagnostic.AffectedRendererCount}. {diagnostic.Reason} " +
                    $"Revalidate with {RevalidationGuidance}.");
            }
        }

        /// <summary>Scene内の全RequirementとSpaceの確定契約を検証します。</summary>
        internal static bool TryValidateContracts(Scene scene, out string reason)
        {
            reason = string.Empty;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return true;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (OmniLightProbeSpaceRequirement requirement in
                         root.GetComponentsInChildren<OmniLightProbeSpaceRequirement>(true))
                {
                    if (requirement == null)
                    {
                        continue;
                    }

                    string path = GetHierarchyPath(requirement.transform);
                    OmniLightProbeSpace space =
                        requirement.GetComponent<OmniLightProbeSpace>();
                    if (space == null)
                    {
                        reason = FormatReason(
                            scene,
                            path,
                            "OmniLightProbeSpaceRequirement has no OmniLightProbeSpace.");
                        return false;
                    }

                    if (requirement.ExpectedBakedSpaceRoot != space.BakedSpaceRoot)
                    {
                        reason = FormatReason(
                            scene,
                            path,
                            "ExpectedBakedSpaceRoot does not match OmniLightProbeSpace.BakedSpaceRoot.");
                        return false;
                    }

                    Transform bakedRoot = requirement.ExpectedBakedSpaceRoot;
                    if (bakedRoot != null &&
                        (!bakedRoot.gameObject.scene.IsValid() ||
                         bakedRoot.gameObject.scene != scene))
                    {
                        reason = FormatReason(
                            scene,
                            path,
                            "The baked-space root must belong to the same scene as the requirement.");
                        return false;
                    }

                    if (!space.TryToBakedPosition(
                            requirement.transform.position,
                            out Vector3 rootSample) ||
                        !IsFinite(rootSample))
                    {
                        reason = FormatReason(
                            scene,
                            path,
                            "The display root cannot be mapped to a finite baked-space position.");
                        return false;
                    }

                    foreach (MeshRenderer renderer in
                             requirement.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (renderer == null || RadialSceneBrgEditorIntegration.IsDirectDrawRendererForEditor(renderer) ||
                            renderer.lightProbeUsage == LightProbeUsage.Off ||
                            renderer.probeAnchor != null ||
                            renderer.GetComponentInParent<OmniLightProbeSpace>() != space)
                        {
                            continue;
                        }

                        if (!RadialLightProbeSampling.TryResolve(
                                renderer,
                                renderer.localToWorldMatrix,
                                out Vector3 sample,
                                out string sampleReason) ||
                            !IsFinite(sample))
                        {
                            reason = FormatReason(
                                scene,
                                GetHierarchyPath(renderer.transform),
                                "The representative BRG Light Probe sample is invalid. " +
                                sampleReason);
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>テストからPlayer Buildと同じ例外昇格を検証します。</summary>
        internal static void ValidateOrThrowForTests(Scene scene) =>
            ValidateOrThrow(scene);

        private static void ValidateOrThrow(Scene scene)
        {
            if (!TryValidateContracts(scene, out string reason))
            {
                throw new BuildFailedException(reason);
            }
        }

        private static string FormatReason(
            Scene scene,
            string hierarchyPath,
            string detail)
        {
            string sceneIdentity = string.IsNullOrEmpty(scene.path)
                ? scene.name
                : scene.path;
            return
                $"Omni Light Probe space contract failed in scene '{sceneIdentity}', " +
                $"root '{hierarchyPath}': {detail} Revalidate with {RevalidationGuidance}.";
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);

        private static string GetHierarchyPath(Transform transform)
        {
            string path = transform != null ? transform.name : "<null>";
            for (Transform current = transform != null ? transform.parent : null;
                 current != null;
                 current = current.parent)
            {
                path = current.name + "/" + path;
            }
            return path;
        }
    }
}
