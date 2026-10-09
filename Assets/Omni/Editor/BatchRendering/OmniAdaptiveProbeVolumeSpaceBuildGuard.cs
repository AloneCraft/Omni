using System.Collections.Generic;
using System.Linq;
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
    /// 明示されたAPV world-offset契約だけをPlayer Build時にfail-closedで検証します。
    /// 推測でComponentやVolume overrideを追加しません。
    /// </summary>
    internal sealed class OmniAdaptiveProbeVolumeSpaceBuildGuard : IProcessSceneWithReport
    {
        public int callbackOrder => -289;

        /// <summary>対数を使わないPlayer Build（<see cref="OmniBuildRadialScope"/>）では検証しません。</summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !scene.IsValid() || !scene.isLoaded ||
                OmniBuildRadialScope.IsStandardPlayerBuild(report))
                return;
            ValidateOrThrow(scene);
        }

        internal static bool TryValidateContracts(Scene scene, out string reason)
        {
            reason = string.Empty;
            if (!scene.IsValid() || !scene.isLoaded)
                return true;

            var requirements = new List<OmniAdaptiveProbeVolumeSpaceRequirement>();
            var activeSpaces = new List<OmniAdaptiveProbeVolumeSpace>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                requirements.AddRange(
                    root.GetComponentsInChildren<OmniAdaptiveProbeVolumeSpaceRequirement>(true));
                activeSpaces.AddRange(
                    root.GetComponentsInChildren<OmniAdaptiveProbeVolumeSpace>(true)
                        .Where(space => space != null && space.isActiveAndEnabled));
            }

            if (requirements.Count > 0 && activeSpaces.Count != 1)
            {
                reason = FormatReason(
                    scene,
                    "<scene>",
                    "URP APV worldOffset is camera-global; exactly one active " +
                    $"OmniAdaptiveProbeVolumeSpace is required, but found {activeSpaces.Count}.");
                return false;
            }

            foreach (OmniAdaptiveProbeVolumeSpaceRequirement requirement in requirements)
            {
                if (requirement == null)
                    continue;

                string path = GetHierarchyPath(requirement.transform);
                OmniAdaptiveProbeVolumeSpace apvSpace =
                    requirement.GetComponent<OmniAdaptiveProbeVolumeSpace>();
                OmniLightProbeSpace probeSpace =
                    requirement.GetComponent<OmniLightProbeSpace>();
                OmniLightProbeSpaceRequirement probeRequirement =
                    requirement.GetComponent<OmniLightProbeSpaceRequirement>();
                Volume volume = requirement.GetComponent<Volume>();
                if (apvSpace == null || probeSpace == null ||
                    probeRequirement == null || volume == null)
                {
                    reason = FormatReason(
                        scene,
                        path,
                        "The APV requirement is missing OmniAdaptiveProbeVolumeSpace, " +
                        "OmniLightProbeSpaceRequirement, OmniLightProbeSpace, or Volume.");
                    return false;
                }

                if (!apvSpace.isActiveAndEnabled)
                {
                    reason = FormatReason(
                        scene,
                        path,
                        "OmniAdaptiveProbeVolumeSpace must be active and enabled.");
                    return false;
                }

                if (requirement.ExpectedBakedSpaceRoot != probeSpace.BakedSpaceRoot ||
                    requirement.ExpectedBakedSpaceRoot !=
                    probeRequirement.ExpectedBakedSpaceRoot)
                {
                    reason = FormatReason(
                        scene,
                        path,
                        "ExpectedBakedSpaceRoot does not match the Light Probe " +
                        "requirement and Space.");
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

                if (!volume.enabled ||
                    !volume.isGlobal ||
                    volume.priority !=
                        OmniAdaptiveProbeVolumeSpaceAuthoring.WorldOffsetVolumePriority ||
                    !Mathf.Approximately(volume.weight, 1f) ||
                    !Mathf.Approximately(volume.blendDistance, 0f))
                {
                    reason = FormatReason(
                        scene,
                        path,
                        "The dedicated APV world-offset Volume must be enabled, global, " +
                        "full-weight, zero-blend, and use the reserved highest priority.");
                    return false;
                }

                // A Player build processes Scene copies one at a time. Do not consult
                // the Editor's globally loaded mapping set for this scene-local gate.
                if (!OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                        apvSpace.transform.localToWorldMatrix,
                        bakedRoot != null,
                        bakedRoot != null ? bakedRoot.localToWorldMatrix :
                            Matrix4x4.identity,
                        1,
                        out Vector3 worldOffset,
                        out string detail) ||
                    !IsFinite(worldOffset))
                {
                    reason = FormatReason(
                        scene,
                        path,
                        "The display root cannot be represented by URP APV worldOffset. " +
                        detail);
                    return false;
                }
            }

            return true;
        }

        internal static void ValidateOrThrowForTests(Scene scene) =>
            ValidateOrThrow(scene);

        private static void ValidateOrThrow(Scene scene)
        {
            if (!TryValidateContracts(scene, out string reason))
                throw new BuildFailedException(reason);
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
                $"Omni APV space contract failed in scene '{sceneIdentity}', " +
                $"root '{hierarchyPath}': {detail} Check the OmniAdaptiveProbeVolumeSpace and OmniAdaptiveProbeVolumeSpaceRequirement components on the display root.";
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
