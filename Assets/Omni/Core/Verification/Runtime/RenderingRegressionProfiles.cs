using UnityEngine;

namespace Omni.Verification
{
    public abstract class RenderingRegressionProfile : ScriptableObject
    {
        public string profileId;
        [TextArea] public string description;
        public RenderingRegressionFeature features;
    }

}
