using UnityEngine;

namespace Omni.Lighting
{
    /// <summary>表示RootにAPV焼成空間との明示的な対応が必要なことをSceneへ保存します。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(OmniAdaptiveProbeVolumeSpace))]
    [RequireComponent(typeof(OmniLightProbeSpaceRequirement))]
    public sealed class OmniAdaptiveProbeVolumeSpaceRequirement : MonoBehaviour
    {
        [SerializeField, HideInInspector] private Transform expectedBakedSpaceRoot;

        /// <summary>nullはUnityワールド原点を表します。</summary>
        public Transform ExpectedBakedSpaceRoot => expectedBakedSpaceRoot;

        internal void Configure(Transform expectedRoot) =>
            expectedBakedSpaceRoot = expectedRoot;
    }
}
