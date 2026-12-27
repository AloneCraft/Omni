using System;
using UnityEngine;

namespace Omni.Verification
{
    [CreateAssetMenu(menuName = "Omni Development/Verification/Shader Profile")]
    public sealed class RenderingRegressionShaderProfile : RenderingRegressionProfile
    {
        public Shader shader;
        public string[] expectedPasses = Array.Empty<string>();
        public string sourceKind;
    }
}
