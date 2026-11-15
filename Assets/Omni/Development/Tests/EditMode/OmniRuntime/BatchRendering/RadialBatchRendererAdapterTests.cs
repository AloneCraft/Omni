using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering.Tests
{
    /// <summary>RadialBatchRendererAdapter の描画命令の flags が、Scene BRG と同じ規則で決まることを確かめます。</summary>
    public sealed class RadialBatchRendererAdapterTests
    {
        /// <summary>
        /// Unity は HasMotion を持つ描画命令だけを Object の MotionVectors pass で描く。
        /// 設定の MotionMode が Object なら HasMotion を付け、それ以外では付けない(Scene BRG と同じ)。
        /// </summary>
        [TestCase(MotionVectorGenerationMode.Object, true)]
        [TestCase(MotionVectorGenerationMode.Camera, false)]
        [TestCase(MotionVectorGenerationMode.ForceNoMotion, false)]
        public void DrawCommandFlags_HasMotionOnlyForObjectMotionMode(MotionVectorGenerationMode motionMode, bool expected)
        {
            BatchDrawCommandFlags flags = RadialBatchRendererAdapter.DrawCommandFlags(motionMode);
            Assert.That((flags & BatchDrawCommandFlags.HasMotion) != 0, Is.EqualTo(expected));
        }
    }
}
