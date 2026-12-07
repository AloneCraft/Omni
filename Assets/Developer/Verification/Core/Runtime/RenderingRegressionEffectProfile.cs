using UnityEngine;

namespace Omni.Verification
{
    [CreateAssetMenu(menuName = "Omni/Verification/Effect Profile")]
    public sealed class RenderingRegressionEffectProfile : RenderingRegressionProfile
    {
        public string effectKind;
        public bool writesDepth;
        public bool readsDepth;
        public bool castsShadow;
    }
}
