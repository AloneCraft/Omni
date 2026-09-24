using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// SSAO の UV/RawDepth から同じ物理点を復元する数値契約です。
    /// 順方向の見本点は独立した double 式で作り、逆方向は製品 HLSL を GPU 実行します。
    /// </summary>
    [TestFixture]
    public sealed class RadialSsaoPositionReconstructionTests
    {
        private const float Near = 0.2f;
        private const float Radius = 10f;
        private static readonly Vector3 Eye = new(13f, -7f, 4f);
        private static readonly Quaternion Rotation = Quaternion.Euler(8f, 24f, -2f);
        private Shader shader;
        private Material material;

        [OneTimeSetUp]
        public void SetUp()
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null),
                "GPU がない環境では製品 HLSL の検証を成功として扱いません。");
            shader = ShaderUtil.CreateShaderAsset(ShaderSource);
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False,
                "RadialScreenSpace.hlsl の関数契約が変われば停止します。");
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            if (material != null) Object.DestroyImmediate(material);
            if (shader != null) Object.DestroyImmediate(shader);
        }

        [TestCase(false, false, 1f, 0.205f, 50f, 0.002f, TestName = "Standard_Perspective_Near")]
        [TestCase(false, false, 1f, 10f, 50f, 0.001f, TestName = "Standard_Perspective_Mid")]
        [TestCase(false, false, 1f, 40f, 50f, 0.003f, TestName = "Standard_Perspective_MatchedRadial40")]
        [TestCase(false, false, 1f, 49f, 50f, 0.003f, TestName = "Standard_Perspective_Far")]
        [TestCase(false, true, 1f, 0.205f, 50f, 0.002f, TestName = "Standard_Orthographic_Near")]
        [TestCase(false, true, 1f, 10f, 50f, 0.001f, TestName = "Standard_Orthographic_Mid")]
        [TestCase(false, true, 1f, 40f, 50f, 0.002f, TestName = "Standard_Orthographic_MatchedRadial40")]
        [TestCase(false, true, 1f, 49f, 50f, 0.002f, TestName = "Standard_Orthographic_Far")]
        [TestCase(true, false, 1f, 0.205f, 20f, 0.002f, TestName = "Radial_Octave1_Near")]
        [TestCase(true, false, 1f, 40f, 20f, 0.004f, TestName = "Radial_Octave1_Mid")]
        [TestCase(true, false, 1f, 550f, 16.2f, 0.005f, TestName = "Radial_Octave1_Far")]
        [TestCase(true, false, 0.01f, 0.205f, 10.04f, 0.002f, TestName = "Radial_Octave001_Near")]
        [TestCase(true, false, 0.01f, 30f, 10.04f, 0.015f, TestName = "Radial_Octave001_Mid")]
        [TestCase(true, false, 0.01f, 40f, 10.04f, 0.02f, TestName = "Radial_Octave001_MatchedPhysical40")]
        [TestCase(true, false, 0.01f, 80f, 10.04f, 0.04f, TestName = "Radial_Octave001_Far")]
        [TestCase(true, true, 1f, 40f, 15f, 0.004f, TestName = "Radial_Orthographic_Octave1")]
        [TestCase(true, true, 0.01f, 80f, 10.04f, 0.04f, TestName = "Radial_Orthographic_Octave001_Far")]
        public void RawDepthAndUv_ReconstructFinitePhysicalViewAndWorldPosition(
            bool radial, bool orthographic, float octaveStep, float eyeDepth,
            float far, float toleranceFraction)
        {
            Vector3 local = orthographic
                ? new Vector3(0.35f, -0.2f, eyeDepth)
                : new Vector3(eyeDepth * 0.08f, -eyeDepth * 0.04f, eyeDepth);
            Vector3 physicalRelative = Rotation * local;
            double distance = Math.Sqrt(
                (double)physicalRelative.x * physicalRelative.x +
                (double)physicalRelative.y * physicalRelative.y +
                (double)physicalRelative.z * physicalRelative.z);
            double mappedDistance = !radial || distance <= Radius
                ? distance
                : Radius + octaveStep * Math.Log(distance / Radius, 2.0);
            Vector3 mappedRelative = radial
                ? physicalRelative * (float)(mappedDistance / distance)
                : physicalRelative;

            if (radial)
            {
                var settings = new RadialSettings(
                    RadialMode.ThresholdLinearLog, octaveStep, Radius);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(
                    (float)distance, out Omni.Logical.Scalar logicalDistance), Is.True);
                Assert.That(settings.TryMapDistance(logicalDistance, out float mappedBySettings), Is.True);
                Assert.That(mappedBySettings, Is.EqualTo((float)mappedDistance).Within(2e-5f),
                    "順方向の独立式と公開 RadialSettings の曲線契約が異なります。");
            }

            Matrix4x4 toView = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.Rotate(Quaternion.Inverse(Rotation));
            Matrix4x4 toWorld = Matrix4x4.Rotate(Rotation) *
                Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            Matrix4x4 projection = orthographic
                ? Matrix4x4.Ortho(-4f, 4f, -3f, 3f, Near, far)
                : Matrix4x4.Perspective(70f, 1.6f, Near, far);
            Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(projection, true);
            Vector3 mappedView = toView.MultiplyVector(mappedRelative);
            Vector4 clip = gpuProjection * new Vector4(
                mappedView.x, mappedView.y, mappedView.z, 1f);
            Vector3 ndc = new(clip.x / clip.w, clip.y / clip.w, clip.z / clip.w);
            Vector2 uv = new(ndc.x * 0.5f + 0.5f, ndc.y * 0.5f + 0.5f);
            Assert.That(Finite(uv.x) && Finite(uv.y) && Finite(ndc.z), Is.True);
            Assert.That(uv.x, Is.InRange(0f, 1f));
            Assert.That(uv.y, Is.InRange(0f, 1f));
            Assert.That(ndc.z, Is.InRange(0f, 1f),
                "RawDepth が 0..1 でない clip-space は未対応として停止します。");
            Assert.That(-mappedView.z, Is.InRange(Near, far));

            Matrix4x4 inverseProjection = gpuProjection.inverse;
            Vector4 homogeneous = inverseProjection *
                new Vector4(ndc.x, ndc.y, ndc.z, 1f);
            Vector3 cpuMappedView = new(
                homogeneous.x / homogeneous.w,
                homogeneous.y / homogeneous.w,
                homogeneous.z / homogeneous.w);
            float tolerance = Mathf.Max(0.0005f, eyeDepth * toleranceFraction);
            Assert.That(Vector3.Distance(cpuMappedView, mappedView), Is.LessThan(tolerance),
                "RawDepth/UV の CPU 投影往復が成立していません。");

            material.SetMatrix("_TestInverseProjection", inverseProjection);
            material.SetMatrix("_TestViewToWorld", toWorld);
            material.SetVector("_TestUV", new Vector4(uv.x, uv.y, 0f, 0f));
            material.SetFloat("_TestRawDepth", ndc.z);
            material.SetVector("_OmniRadialCamera_State",
                new Vector4(radial ? 1f : 0f, 0f, 1f, 0f));
            material.SetVector("_OmniRadialCamera_Curve",
                new Vector4(octaveStep, (float)RadialMode.ThresholdLinearLog, Radius, 0f));
            material.SetVector("_OmniRadialCamera_EyeRelative", Vector4.zero);
            material.SetVector("_OmniRadialCamera_ViewRow0", toView.GetRow(0));
            material.SetVector("_OmniRadialCamera_ViewRow1", toView.GetRow(1));
            material.SetVector("_OmniRadialCamera_ViewRow2", toView.GetRow(2));

            Color physical = ReadPixel(false);
            Vector3 actualRelative = new(physical.r, physical.g, physical.b);
            Assert.That(Finite(actualRelative) && Finite(physical.a), Is.True);
            Assert.That(Vector3.Distance(actualRelative, physicalRelative),
                Is.LessThan(tolerance), "camera-relative 物理位置が異なります。");
            Assert.That(Vector3.Distance(Eye + actualRelative, Eye + physicalRelative),
                Is.LessThan(tolerance), "world 物理位置が異なります。");
            Assert.That(physical.a, Is.EqualTo(eyeDepth).Within(tolerance),
                "線形 eye depth を描画距離のまま使ってはいけません。");

            Color view = ReadPixel(true);
            Vector3 actualView = new(view.r, view.g, view.b);
            Assert.That(Finite(actualView), Is.True);
            Assert.That(Vector3.Distance(actualView,
                new Vector3(local.x, local.y, -local.z)), Is.LessThan(tolerance),
                "物理 view 位置が異なります。");
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False,
                "遅延 Shader コンパイルエラーを検出しました。");
        }

        private Color ReadPixel(bool view)
        {
            var target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBFloat,
                RenderTextureReadWrite.Linear);
            var texture = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            var commands = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                target.Create();
                material.SetFloat("_TestOutputView", view ? 1f : 0f);
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.magenta);
                commands.DrawProcedural(Matrix4x4.identity, material, 0,
                    MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
                texture.Apply();
                return texture.GetPixel(0, 0);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsync;
                RenderTexture.active = previous;
                commands.Dispose();
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(target);
            }
        }

        private static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool Finite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);

        private const string ShaderSource = @"
Shader ""Hidden/OmniTests/RadialSsaoPositionReconstruction""
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include ""Assets/Omni/Runtime/Sharders/RadialScreenSpace.hlsl""
            float4x4 _TestInverseProjection;
            float4x4 _TestViewToWorld;
            float2 _TestUV;
            float _TestRawDepth;
            float _TestOutputView;
            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                return float4(uv * 2.0f - 1.0f, 0.0f, 1.0f);
            }
            float4 Frag() : SV_Target
            {
                float4 clip = float4(_TestUV * 2.0f - 1.0f, _TestRawDepth, 1.0f);
                float4 mappedView = mul(_TestInverseProjection, clip);
                mappedView.xyz /= mappedView.w;
                float3 mappedRelative = mul((float3x3)_TestViewToWorld, mappedView.xyz);
                float3 physical = OmniRadialScreenToPhysicalCameraRelative(mappedRelative);
                if (_TestOutputView > 0.5f)
                    return float4(OmniRadialScreenPositionVS(mappedView.xyz, physical), 1.0f);
                float eyeDepth = OmniRadialScreenPhysicalLinearEyeDepth(physical, -mappedView.z);
                return float4(physical, eyeDepth);
            }
            ENDHLSL
        }
    }
}";
    }
}
