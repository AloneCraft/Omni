using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial Camera を含む Player build の能力の下限（Shader Model 4.5、Web は WebGPU 単独、0.1 はモバイル非対応）を検査します。
    /// プロジェクトの Player Settings には依存させず、ビルド対象と Graphics API の組を直接渡します。
    /// </summary>
    public sealed class OmniBuildTargetCapabilityValidatorTests
    {
        [Test]
        public void TryValidate()
        {
            {
                // Web: WebGPU だけなら通る
                Assert.IsTrue(
                    OmniBuildTargetCapabilityValidator.TryValidate(
                        BuildTarget.WebGL,
                        new[] { GraphicsDeviceType.WebGPU },
                        false,
                        out string reason),
                    reason);
            }
            {
                // Web: WebGL 2 へのフォールバックを残すと止まり、直し方として WebGPU を示す
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.WebGL,
                    new[] { GraphicsDeviceType.WebGPU, GraphicsDeviceType.OpenGLES3 },
                    false,
                    out string reason));
                StringAssert.Contains("WebGPU", reason);
                StringAssert.Contains("OpenGLES3", reason);
            }
            {
                // Web: Auto Graphics API は WebGL 2 が既定なので止まる
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.WebGL,
                    new[] { GraphicsDeviceType.WebGPU },
                    true,
                    out string reason));
                StringAssert.Contains("Auto Graphics API", reason);
            }
            {
                // Web: WebGL 2 だけでも、API が空でも止まる
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.WebGL,
                    new[] { GraphicsDeviceType.OpenGLES3 },
                    false,
                    out _));
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.WebGL,
                    new GraphicsDeviceType[0],
                    false,
                    out _));
            }
            {
                // モバイル: API に関係なく止まり、理由にビルド対象を示す
                (BuildTarget target, GraphicsDeviceType api)[] mobiles =
                {
                    (BuildTarget.Android, GraphicsDeviceType.Vulkan),
                    (BuildTarget.iOS, GraphicsDeviceType.Metal),
                    (BuildTarget.tvOS, GraphicsDeviceType.Metal),
                    (BuildTarget.VisionOS, GraphicsDeviceType.Metal),
                };
                foreach ((BuildTarget target, GraphicsDeviceType api) in mobiles)
                {
                    Assert.IsFalse(
                        OmniBuildTargetCapabilityValidator.TryValidate(
                            target,
                            new[] { api },
                            false,
                            out string reason),
                        target.ToString());
                    StringAssert.Contains(target.ToString(), reason);
                }
            }
            {
                // Windows: D3D12 は受入済み、D3D11 を含む構成と Auto は未検証だが通す
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12 },
                    false,
                    out _));
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.Direct3D11 },
                    false,
                    out _));
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.Direct3D11 },
                    true,
                    out _));
            }
            {
                // Linux: Vulkan と OpenGL Core は通す（未検証）
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneLinux64,
                    new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore },
                    false,
                    out _));
            }
            {
                // macOS: Metal は通し、OpenGL Core（4.1 まで）は止めて Metal を示す
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneOSX,
                    new[] { GraphicsDeviceType.Metal },
                    false,
                    out _));
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneOSX,
                    new[] { GraphicsDeviceType.Metal, GraphicsDeviceType.OpenGLCore },
                    false,
                    out string reason));
                StringAssert.Contains("Metal", reason);
            }
            {
                // デスクトップでも OpenGL ES 3 を含めば止める
                Assert.IsFalse(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneWindows64,
                    new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.OpenGLES3 },
                    false,
                    out string reason));
                StringAssert.Contains("OpenGLES3", reason);
            }
            {
                // API の一覧が null でも例外にしない
                Assert.IsTrue(OmniBuildTargetCapabilityValidator.TryValidate(
                    BuildTarget.StandaloneWindows64,
                    null,
                    true,
                    out _));
            }
        }
    }
}
