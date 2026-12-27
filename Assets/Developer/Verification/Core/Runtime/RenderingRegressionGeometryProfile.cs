using UnityEngine;

namespace Omni.Verification
{
    [CreateAssetMenu(menuName = "Omni Development/Verification/Geometry Profile")]
    public sealed class RenderingRegressionGeometryProfile : RenderingRegressionProfile
    {
        public Mesh mesh;
        public Material material;
        public Bounds localBounds;
        public bool alphaClip;
        public bool skinned;
        public bool terrain;
    }
}
