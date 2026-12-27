using UnityEngine;

namespace Omni.Verification
{
    [CreateAssetMenu(menuName = "Omni Development/Verification/Effect Profile")]
    public sealed class RenderingRegressionEffectProfile : RenderingRegressionProfile
    {
        public string effectKind;
        public bool writesDepth;
        public bool readsDepth;
        public bool castsShadow;
    }
}
