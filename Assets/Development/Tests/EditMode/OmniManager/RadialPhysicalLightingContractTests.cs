using System.IO;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial のラスタ座標が、PBR の物理的な視線と反射方向へ混入しないことを検証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialPhysicalLightingContractTests
    {
        private const string LitForwardPath =
            "Assets/Omni/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
        private const string InjectPath = "Assets/Omni/Runtime/Sharders/RadialInject.hlsl";

        [Test]
        public void LitForward_ReconstructsPerFragmentLogicalViewDirection()
        {
            string litForward = File.ReadAllText(Path.GetFullPath(LitForwardPath));
            string inject = File.ReadAllText(Path.GetFullPath(InjectPath));

            StringAssert.Contains(
                "half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(",
                litForward,
                "金属反射の視線は、warp後の三角形で頂点値を補間せず、元の物理面上の位置から画素ごとに復元する必要があります。");
            StringAssert.Contains("input.omniDepthPositionOS);", litForward);
            StringAssert.DoesNotContain(
                "half3 viewDirWS = input.omniLogicalViewDirectionWS;",
                litForward,
                "正規化済みhalf3を頂点から補間すると、曲面の反射方向と輝度が変化します。");
            StringAssert.Contains(
                "float3 OmniRadialReconstructLogicalViewDirection(",
                inject,
                "Lit sidecarが共有できるLogical視線復元helperが必要です。");
        }

    }
}
