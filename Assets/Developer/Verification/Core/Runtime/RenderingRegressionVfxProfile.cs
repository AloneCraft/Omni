using UnityEngine;

namespace Omni.Verification
{
    [CreateAssetMenu(menuName = "Omni Development/Verification/VFX Profile")]
    public sealed class RenderingRegressionVfxProfile : RenderingRegressionProfile
    {
        public Object visualEffectAsset;
        public string outputKind;
        public bool shaderGraphOutput;
        public bool localSimulation;
        public bool requiresPreviousHistory;
        public string sourceFingerprint;
    }
}
