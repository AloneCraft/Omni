using Omni.Logical;
using UnityEngine;

namespace Omni.Development.TestHarness
{
    // Acceptance test only: a provider on the owned subtree must be rejected before invocation.
    public sealed class FiniteSkinnedPoseProviderProbe : MonoBehaviour, IRenderPoseProvider
    {
        public bool ReturnPose;
        public int CallCount;

        public bool TryGetRenderPose(Camera camera, in SceneViewRenderContext context, out RenderPose pose)
        {
            CallCount++;
            pose = default;
            return ReturnPose && RenderPose.TryResolve(transform, out pose);
        }
    }
}
