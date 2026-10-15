using System;
using System.Linq;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// URP APVのworldOffsetと、同じ表示RootにあるLight Probe空間契約を一括構成します。
    /// APVの公式offsetが表現できる有限な平行移動だけを受け入れます。
    /// </summary>
    public static class OmniAdaptiveProbeVolumeSpaceAuthoring
    {
        /// <summary>他のVolume overrideより後に適用する専用world-offset Volume priorityです。</summary>
        public const float WorldOffsetVolumePriority =
            OmniAdaptiveProbeVolumeSpace.DedicatedVolumePriority;

        /// <summary>
        /// Legacy Light ProbeとAPVが共有する表示Rootへ明示契約を構成します。
        /// Sceneをdirtyにしますが保存は行いません。
        /// </summary>
        public static bool TryEnsureContract(
            GameObject displayRoot,
            Transform expectedBakedSpaceRoot,
            bool recordUndo,
            out bool changed,
            out string reason)
        {
            changed = false;
            reason = string.Empty;
            if (displayRoot == null)
            {
                reason = "APV空間を構成する表示Rootがnullです。";
                return false;
            }

            Scene scene = displayRoot.scene;
            if (EditorUtility.IsPersistent(displayRoot) ||
                !scene.IsValid() ||
                !scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(scene))
            {
                reason = "APV空間はロード済みの通常Scene Rootだけに構成できます。";
                return false;
            }

            if (!displayRoot.activeInHierarchy)
            {
                reason = "非アクティブな表示RootにはAPV worldOffsetを適用できません。";
                return false;
            }

            if (expectedBakedSpaceRoot != null &&
                (!expectedBakedSpaceRoot.gameObject.scene.IsValid() ||
                 expectedBakedSpaceRoot.gameObject.scene != scene))
            {
                reason = "expectedBakedSpaceRootは表示Rootと同じSceneに属する必要があります。";
                return false;
            }

            if (!OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                    displayRoot.transform.localToWorldMatrix,
                    expectedBakedSpaceRoot != null,
                    expectedBakedSpaceRoot != null
                        ? expectedBakedSpaceRoot.localToWorldMatrix
                        : Matrix4x4.identity,
                    1,
                    out _,
                    out string contractReason))
            {
                reason =
                    "URP APV worldOffsetは平行移動だけを表現できます。" +
                    "表示RootとベイクRootの回転・scaleを一致させてください。" +
                    contractReason;
                return false;
            }

            OmniAdaptiveProbeVolumeSpace conflicting =
                UnityEngine.Object.FindObjectsByType<OmniAdaptiveProbeVolumeSpace>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None)
                .FirstOrDefault(space =>
                    space != null &&
                    space.gameObject != displayRoot &&
                    space.isActiveAndEnabled &&
                    space.gameObject.scene.IsValid() &&
                    space.gameObject.scene.isLoaded);
            if (conflicting != null)
            {
                reason =
                    "URP APV worldOffsetはCameraごとに1つです。ロード済みSceneに別の有効な" +
                    $"OmniAdaptiveProbeVolumeSpaceがあります: {GetHierarchyPath(conflicting.transform)}";
                return false;
            }

            if (displayRoot.GetComponent<Volume>() != null &&
                displayRoot.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>() == null)
            {
                reason =
                    "表示Rootには既存のVolumeがあります。APV worldOffset専用Volumeへ" +
                    "既存のoverrideを混在させることはできません。";
                return false;
            }

            var initialState = new ContractState(displayRoot);
            int undoGroup = -1;
            bool completed = false;
            try
            {
                if (recordUndo)
                {
                    Undo.IncrementCurrentGroup();
                    undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Configure Omni APV and Light Probe Space");
                }

                if (!OmniLightProbeSpaceAuthoring.TryEnsureContract(
                        displayRoot,
                        expectedBakedSpaceRoot,
                        recordUndo,
                        out bool lightProbeChanged,
                        out reason))
                {
                    return false;
                }
                changed |= lightProbeChanged;

                OmniAdaptiveProbeVolumeSpaceRequirement requirement =
                    displayRoot.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
                if (requirement == null)
                {
                    requirement = recordUndo
                        ? Undo.AddComponent<OmniAdaptiveProbeVolumeSpaceRequirement>(displayRoot)
                        : displayRoot.AddComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
                    changed = true;
                }

                OmniAdaptiveProbeVolumeSpace space =
                    displayRoot.GetComponent<OmniAdaptiveProbeVolumeSpace>();
                Volume volume = displayRoot.GetComponent<Volume>();
                if (space == null || volume == null)
                {
                    reason =
                        "OmniAdaptiveProbeVolumeSpaceの必須Componentを追加できませんでした。";
                    return false;
                }

                bool configurationChanged =
                    requirement.ExpectedBakedSpaceRoot != expectedBakedSpaceRoot ||
                    !space.enabled ||
                    !volume.enabled ||
                    !volume.isGlobal ||
                    volume.priority != WorldOffsetVolumePriority ||
                    !Mathf.Approximately(volume.weight, 1f) ||
                    !Mathf.Approximately(volume.blendDistance, 0f);
                if (configurationChanged && recordUndo)
                {
                    Undo.RecordObject(
                        requirement,
                        "Configure Omni Adaptive Probe Volume Space Requirement");
                    Undo.RecordObject(space, "Configure Omni APV World Offset Space");
                    Undo.RecordObject(volume, "Configure Omni APV World Offset Volume");
                }

                requirement.Configure(expectedBakedSpaceRoot);
                space.enabled = true;
                volume.enabled = true;
                volume.isGlobal = true;
                volume.priority = WorldOffsetVolumePriority;
                volume.weight = 1f;
                volume.blendDistance = 0f;
                if (!space.TryRefreshNow(out reason))
                {
                    return false;
                }

                changed |= configurationChanged;
                if (changed)
                {
                    EditorUtility.SetDirty(requirement);
                    EditorUtility.SetDirty(volume);
                    EditorUtility.SetDirty(space);
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                if (recordUndo)
                    Undo.CollapseUndoOperations(undoGroup);
                completed = true;
                return true;
            }
            catch (Exception exception)
            {
                reason = "APV空間の構成に失敗しました: " + exception.Message;
                return false;
            }
            finally
            {
                if (!completed)
                {
                    string rollbackError = string.Empty;
                    if (undoGroup >= 0)
                    {
                        // Undo can disable/re-enable existing components while applying
                        // recorded fields. Restore the Legacy baked root first so those
                        // lifecycle notifications observe the original contract.
                        rollbackError = initialState.RestoreLegacyForUndo();
                        try
                        {
                            Undo.RevertAllDownToGroup(undoGroup);
                        }
                        catch (Exception exception)
                        {
                            rollbackError += " Undo復元: " + exception.Message;
                        }
                    }

                    string stateError = initialState.Restore();
                    if (!string.IsNullOrEmpty(stateError))
                    {
                        rollbackError = string.IsNullOrEmpty(rollbackError)
                            ? stateError
                            : rollbackError + "; " + stateError;
                    }
                    if (!string.IsNullOrEmpty(rollbackError))
                        reason += " 復元にも失敗しました: " + rollbackError;
                    changed = false;
                }
            }
        }

        /// <summary>
        /// Legacy契約の通知やRequireComponentが後段で失敗しても、
        /// 呼出し前のRoot Componentだけを復元するためのsnapshotです。
        /// </summary>
        private sealed class ContractState
        {
            private readonly GameObject root;
            private readonly OmniLightProbeSpace lightSpace;
            private readonly Transform lightBakedRoot;
            private readonly OmniLightProbeSpaceRequirement lightRequirement;
            private readonly Transform lightExpectedRoot;
            private readonly OmniAdaptiveProbeVolumeSpace apvSpace;
            private readonly bool apvEnabled;
            private readonly OmniAdaptiveProbeVolumeSpaceRequirement apvRequirement;
            private readonly Transform apvExpectedRoot;
            private readonly Volume volume;
            private readonly bool volumeEnabled;
            private readonly bool volumeGlobal;
            private readonly float volumePriority;
            private readonly float volumeWeight;
            private readonly float volumeBlendDistance;
            private readonly VolumeProfile sharedProfile;
            private readonly VolumeProfile runtimeProfile;
            private readonly ProbeVolumesOptions originalOptions;
            private readonly bool worldOffsetOverride;
            private readonly Vector3 worldOffset;

            public ContractState(GameObject root)
            {
                this.root = root;
                lightSpace = root.GetComponent<OmniLightProbeSpace>();
                lightBakedRoot = lightSpace != null ? lightSpace.BakedSpaceRoot : null;
                lightRequirement = root.GetComponent<OmniLightProbeSpaceRequirement>();
                lightExpectedRoot = lightRequirement != null
                    ? lightRequirement.ExpectedBakedSpaceRoot
                    : null;
                apvSpace = root.GetComponent<OmniAdaptiveProbeVolumeSpace>();
                apvEnabled = apvSpace != null && apvSpace.enabled;
                apvRequirement =
                    root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
                apvExpectedRoot = apvRequirement != null
                    ? apvRequirement.ExpectedBakedSpaceRoot
                    : null;
                volume = root.GetComponent<Volume>();
                if (volume == null)
                    return;

                volumeEnabled = volume.enabled;
                volumeGlobal = volume.isGlobal;
                volumePriority = volume.priority;
                volumeWeight = volume.weight;
                volumeBlendDistance = volume.blendDistance;
                sharedProfile = volume.sharedProfile;
                runtimeProfile = volume.HasInstantiatedProfile()
                    ? volume.profile
                    : null;
                if (runtimeProfile != null &&
                    runtimeProfile.TryGet(out ProbeVolumesOptions options))
                {
                    originalOptions = options;
                    worldOffsetOverride = options.worldOffset.overrideState;
                    worldOffset = options.worldOffset.value;
                }
            }

            public string Restore()
            {
                if (root == null)
                    return "表示Rootが失われたためComponentを復元できません。";

                string errors = string.Empty;
                RestoreStep(() =>
                {
                    OmniAdaptiveProbeVolumeSpace current =
                        root.GetComponent<OmniAdaptiveProbeVolumeSpace>();
                    if (current != null)
                        current.enabled = false;
                }, ref errors);
                RestoreStep(() => RemoveNewComponent(
                    root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>(),
                    apvRequirement), ref errors);
                RestoreStep(() => RemoveNewComponent(
                    root.GetComponent<OmniAdaptiveProbeVolumeSpace>(),
                    apvSpace), ref errors);
                RestoreStep(() => RemoveNewComponent(
                    root.GetComponent<Volume>(), volume), ref errors);
                RestoreStep(() => RemoveNewComponent(
                    root.GetComponent<OmniLightProbeSpaceRequirement>(),
                    lightRequirement), ref errors);
                RestoreStep(() => RemoveNewComponent(
                    root.GetComponent<OmniLightProbeSpace>(),
                    lightSpace), ref errors);

                if (lightSpace != null)
                    RestoreStep(() => lightSpace.Configure(lightBakedRoot), ref errors);
                if (lightRequirement != null)
                    RestoreStep(() => lightRequirement.Configure(lightExpectedRoot), ref errors);
                if (apvRequirement != null)
                    RestoreStep(() => apvRequirement.Configure(apvExpectedRoot), ref errors);

                if (volume != null)
                {
                    RestoreStep(() =>
                    {
                        volume.enabled = volumeEnabled;
                        volume.isGlobal = volumeGlobal;
                        volume.priority = volumePriority;
                        volume.weight = volumeWeight;
                        volume.blendDistance = volumeBlendDistance;
                        volume.sharedProfile = sharedProfile;
                        VolumeProfile currentProfile = volume.HasInstantiatedProfile()
                            ? volume.profile
                            : null;
                        if (currentProfile != runtimeProfile)
                        {
                            volume.profile = runtimeProfile;
                            DestroyTransientProfile(currentProfile);
                        }
                    }, ref errors);
                }
                if (apvSpace != null)
                    RestoreStep(() => apvSpace.enabled = apvEnabled, ref errors);
                if (runtimeProfile != null)
                {
                    RestoreStep(() =>
                    {
                        if (originalOptions != null)
                        {
                            originalOptions.worldOffset.overrideState =
                                worldOffsetOverride;
                            originalOptions.worldOffset.value = worldOffset;
                        }
                        else if (runtimeProfile.TryGet(
                                     out ProbeVolumesOptions addedOptions))
                        {
                            runtimeProfile.Remove<ProbeVolumesOptions>();
                            if (!EditorUtility.IsPersistent(addedOptions))
                                UnityEngine.Object.DestroyImmediate(addedOptions);
                        }
                    }, ref errors);
                }
                return errors;
            }

            public string RestoreLegacyForUndo()
            {
                string errors = string.Empty;
                if (lightSpace != null)
                    RestoreStep(() => lightSpace.Configure(lightBakedRoot), ref errors);
                if (lightRequirement != null)
                    RestoreStep(() => lightRequirement.Configure(lightExpectedRoot), ref errors);
                return errors;
            }

            private static void RemoveNewComponent(
                Component current,
                Component original)
            {
                if (current != null && current != original)
                {
                    Volume addedVolume = current as Volume;
                    VolumeProfile addedProfile =
                        addedVolume != null && addedVolume.HasInstantiatedProfile()
                            ? addedVolume.profile
                            : null;
                    UnityEngine.Object.DestroyImmediate(current);
                    DestroyTransientProfile(addedProfile);
                }
            }

            private static void DestroyTransientProfile(VolumeProfile profile)
            {
                if (profile == null || EditorUtility.IsPersistent(profile))
                    return;
                foreach (VolumeComponent component in profile.components)
                {
                    if (component != null && !EditorUtility.IsPersistent(component))
                        UnityEngine.Object.DestroyImmediate(component);
                }
                UnityEngine.Object.DestroyImmediate(profile);
            }

            private static void RestoreStep(Action action, ref string errors)
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    errors = string.IsNullOrEmpty(errors)
                        ? exception.Message
                        : errors + "; " + exception.Message;
                }
            }
        }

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
