using System;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.SceneViewLogical;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>GPU深度グリッドのReversed-Z・fail-open契約を検証します。</summary>
    public sealed class OmniGridDepthRendererTests
    {
        [Test]
        public void ResolveDepthTests_SelectsOppositePasses()
        {
            OmniGridDepthRenderer.ResolveDepthTests(
                false, out CompareFunction normalVisible, out CompareFunction normalOccluded);
            Assert.That(normalVisible, Is.EqualTo(CompareFunction.LessEqual));
            Assert.That(normalOccluded, Is.EqualTo(CompareFunction.Greater));

            OmniGridDepthRenderer.ResolveDepthTests(
                true, out CompareFunction reversedVisible, out CompareFunction reversedOccluded);
            Assert.That(reversedVisible, Is.EqualTo(CompareFunction.GreaterEqual));
            Assert.That(reversedOccluded, Is.EqualTo(CompareFunction.Less));
        }

        [Test]
        public void IsGridInFrontOfSceneDepth_FailsOpenForNonFiniteValues()
        {
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                float.NaN, 0.5f, false), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.5f, float.PositiveInfinity, true), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.25f, 0.5f, false), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.25f, 0.5f, true), Is.False);
        }

        /// <summary>
        /// Scene ViewのRepaint中にConsole警告を同期発火するとUI Toolkitが再帰描画し、
        /// DX12 frame状態と後続入力を壊すため、深度警告は必ずdelayCallへ積みます。
        /// </summary>
        [Test]
        public void DepthUnavailableWarning_IsNotLoggedSynchronously()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo queue = typeof(OmniGridDepthRenderer).GetMethod(
                "QueueDepthUnavailableWarning", flags);
            MethodInfo cancel = typeof(OmniGridDepthRenderer).GetMethod(
                "CancelDeferredDepthUnavailableWarningForTesting", flags);
            Assert.That(queue, Is.Not.Null,
                "深度警告をOnGUI外へ遅延する入口がありません。");
            Assert.That(cancel, Is.Not.Null,
                "テスト後に遅延警告を解除する入口がありません。");

            bool loggedSynchronously = false;
            void Observe(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning &&
                    condition.Contains("Scene View depth is unavailable", StringComparison.Ordinal))
                {
                    loggedSynchronously = true;
                }
            }

            Application.logMessageReceived += Observe;
            try
            {
                queue.Invoke(null, null);
                Assert.That(loggedSynchronously, Is.False,
                    "Scene View Repaint中にConsole警告が同期発火します。");
            }
            finally
            {
                cancel?.Invoke(null, null);
                Application.logMessageReceived -= Observe;
            }
        }
    }
}
