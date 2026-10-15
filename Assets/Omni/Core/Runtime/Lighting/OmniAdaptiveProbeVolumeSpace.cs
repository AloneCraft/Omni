using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Lighting
{
    /// <summary>
    /// 表示Rootの平行移動をURP APVの公式worldOffsetへ反映します。
    /// Volume.profileの実行時cloneだけを変更し、共有Profile assetを変更しません。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(OmniLightProbeSpace))]
    [RequireComponent(typeof(Volume))]
    public sealed class OmniAdaptiveProbeVolumeSpace : MonoBehaviour
    {
        public const float DedicatedVolumePriority = float.MaxValue;

        private static readonly HashSet<OmniAdaptiveProbeVolumeSpace> ActiveMappings = new();

        private Vector3 currentWorldOffset;
        private bool isApplied;
        private string lastLoggedFailure;

        public Vector3 CurrentWorldOffset => currentWorldOffset;
        public bool IsApplied => isApplied;

        /// <summary>現在のScene構成を変更せずに、適用できるworldOffsetを評価します。</summary>
        public bool TryEvaluate(out Vector3 worldOffset, out string reason)
        {
            worldOffset = default;
            reason = string.Empty;
            if (!isActiveAndEnabled)
            {
                reason = "The APV space mapping must be active and enabled.";
                return false;
            }

            OmniLightProbeSpace probeSpace = GetComponent<OmniLightProbeSpace>();
            if (probeSpace == null)
            {
                reason = "OmniLightProbeSpace is required on the APV display root.";
                return false;
            }

            Transform bakedRoot = probeSpace.BakedSpaceRoot;
            if (bakedRoot != null && bakedRoot.gameObject.scene != gameObject.scene)
            {
                reason = "The APV baked-space root must belong to the display root scene.";
                return false;
            }

            ActiveMappings.RemoveWhere(mapping => mapping == null || !mapping.isActiveAndEnabled);
            return OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                transform.localToWorldMatrix,
                bakedRoot != null,
                bakedRoot != null ? bakedRoot.localToWorldMatrix : Matrix4x4.identity,
                ActiveMappings.Count,
                out worldOffset,
                out reason);
        }

        /// <summary>
        /// 評価したoffsetを専用Volumeへ反映します。成立しない状態ではoverrideを外します。
        /// </summary>
        public bool TryRefreshNow(out string reason)
        {
            Volume volume = GetComponent<Volume>();
            if (volume == null)
            {
                isApplied = false;
                currentWorldOffset = default;
                reason = "A Volume is required on the APV display root.";
                LogFailureOnce(reason);
                return false;
            }

            if (!volume.isActiveAndEnabled ||
                !volume.isGlobal ||
                volume.priority != DedicatedVolumePriority ||
                !Mathf.Approximately(volume.weight, 1f) ||
                !Mathf.Approximately(volume.blendDistance, 0f))
            {
                reason = "The APV worldOffset Volume must be active, global, " +
                    "full-weight, zero-blend, and at the reserved priority.";
                ClearWorldOffsetOverride(volume);
                LogFailureOnce(reason);
                return false;
            }

            if (!TryEvaluate(out Vector3 worldOffset, out reason))
            {
                ClearWorldOffsetOverride(volume);
                LogFailureOnce(reason);
                return false;
            }

            VolumeProfile runtimeProfile = volume.profile;
            if (!runtimeProfile.TryGet(out ProbeVolumesOptions options))
                options = runtimeProfile.Add<ProbeVolumesOptions>(true);
            if (options == null)
            {
                ClearWorldOffsetOverride(volume);
                reason = "The APV Volume profile cannot contain ProbeVolumesOptions.";
                LogFailureOnce(reason);
                return false;
            }

            if (!options.worldOffset.overrideState ||
                options.worldOffset.value != worldOffset)
            {
                options.worldOffset.overrideState = true;
                options.worldOffset.value = worldOffset;
            }

            currentWorldOffset = worldOffset;
            isApplied = true;
            lastLoggedFailure = null;
            return true;
        }

        private void OnEnable()
        {
            ActiveMappings.Add(this);
            RefreshAllActive();
        }

        private void OnDisable()
        {
            ActiveMappings.Remove(this);
            ClearWorldOffsetOverride(GetComponent<Volume>());
            RefreshAllActive();
        }

        private void Update()
        {
            if (isActiveAndEnabled)
                TryRefreshNow(out _);
        }

        private static void RefreshAllActive()
        {
            ActiveMappings.RemoveWhere(mapping => mapping == null || !mapping.isActiveAndEnabled);
            var snapshot = new List<OmniAdaptiveProbeVolumeSpace>(ActiveMappings);
            foreach (OmniAdaptiveProbeVolumeSpace mapping in snapshot)
                mapping.TryRefreshNow(out _);
        }

        private void ClearWorldOffsetOverride(Volume volume)
        {
            if (volume != null && volume.HasInstantiatedProfile() &&
                volume.profile.TryGet(out ProbeVolumesOptions options) &&
                options.worldOffset.overrideState)
            {
                options.worldOffset.overrideState = false;
            }

            currentWorldOffset = default;
            isApplied = false;
        }

        private void LogFailureOnce(string reason)
        {
            if (!Application.isPlaying || reason == lastLoggedFailure)
                return;
            lastLoggedFailure = reason;
            Debug.LogError("Omni APV space mapping is unavailable: " + reason, this);
        }
    }
}
