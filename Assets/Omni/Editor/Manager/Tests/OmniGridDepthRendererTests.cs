using Omni.Editor.Viewport;
using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>GPU深度グリッドのReversed-Z・fail-open契約を検証します。</summary>
    public sealed class OmniGridDepthRendererTests
    {
        /// <summary>
        /// Scene View CameraはEditorが明示的に描画するため、Camera.enabledを
        /// depth bufferの有無として扱わないことを確認します。
        /// </summary>
        [Test]
        public void ResolveDepthAvailability_UsesViewportReadinessInsteadOfCameraEnabled()
        {
            Assert.That(
                OmniGridDepthRenderer.ResolveDepthAvailabilityForTesting(
                    requestDepthOcclusion: true,
                    hasCamera: true,
                    cameraEnabled: false,
                    pixelWidth: 640,
                    pixelHeight: 480,
                    resourcesAvailable: true),
                Is.EqualTo(OmniGridDepthAvailability.Ready));
        }

        /// <summary>
        /// Domain reload直後などのゼロサイズScene Viewは一時状態であり、永続的な
        /// depth障害として警告しないことを確認します。
        /// </summary>
        [Test]
        public void ResolveDepthAvailability_SeparatesDeferredAndUnavailableStates()
        {
            Assert.That(
                OmniGridDepthRenderer.ResolveDepthAvailabilityForTesting(
                    requestDepthOcclusion: true,
                    hasCamera: true,
                    cameraEnabled: false,
                    pixelWidth: 0,
                    pixelHeight: 480,
                    resourcesAvailable: true),
                Is.EqualTo(OmniGridDepthAvailability.Deferred));
            Assert.That(
                OmniGridDepthRenderer.ResolveDepthAvailabilityForTesting(
                    requestDepthOcclusion: false,
                    hasCamera: true,
                    cameraEnabled: false,
                    pixelWidth: 640,
                    pixelHeight: 480,
                    resourcesAvailable: true),
                Is.EqualTo(OmniGridDepthAvailability.NotRequested));
            Assert.That(
                OmniGridDepthRenderer.ResolveDepthAvailabilityForTesting(
                    requestDepthOcclusion: true,
                    hasCamera: true,
                    cameraEnabled: false,
                    pixelWidth: 640,
                    pixelHeight: 480,
                    resourcesAvailable: false),
                Is.EqualTo(OmniGridDepthAvailability.Unavailable));
        }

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
        public void DepthAvailability_OnlyUnavailableWarnsOnceAndCanRecover()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Type renderer = typeof(OmniGridDepthRenderer);
            Type stateType = renderer.GetNestedType("PerSceneViewState", BindingFlags.NonPublic);
            object state = Activator.CreateInstance(stateType,
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { null }, null);
            MethodInfo resolve = renderer.GetMethod("ResolveSubmission", flags);
            MethodInfo flush = renderer.GetMethod("FlushDepthUnavailableWarning", flags);
            FieldInfo pending = renderer.GetField("s_DepthUnavailableWarningPending", flags);
            OmniGridDepthRenderer.CancelDeferredDepthUnavailableWarningForTesting();
            try
            {
                foreach (var availability in new[] { OmniGridDepthAvailability.Deferred,
                    OmniGridDepthAvailability.NotRequested, OmniGridDepthAvailability.Ready })
                {
                    resolve.Invoke(null, new[] { state, (object)availability });
                    Assert.That(pending.GetValue(null), Is.False, availability.ToString());
                }

                var unavailable = (OmniGridDepthSubmissionResult)resolve.Invoke(null,
                    new[] { state, (object)OmniGridDepthAvailability.Unavailable });
                Assert.That(unavailable.Status, Is.Not.EqualTo(OmniGridDepthRenderStatus.Ready));
                Assert.That(pending.GetValue(null), Is.True);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,
                    "[Omni] Scene View depth is unavailable; grid occlusion is disabled and drawing remains fail-open.");
                flush.Invoke(null, null);
                resolve.Invoke(null, new[] { state, (object)OmniGridDepthAvailability.Unavailable });
                Assert.That(pending.GetValue(null), Is.False, "同一viewの障害を繰り返し警告しないこと。");
                var recovered = (OmniGridDepthSubmissionResult)resolve.Invoke(null,
                    new[] { state, (object)OmniGridDepthAvailability.Ready });
                Assert.That(recovered.Status, Is.EqualTo(OmniGridDepthRenderStatus.Ready));
            }
            finally
            {
                OmniGridDepthRenderer.CancelDeferredDepthUnavailableWarningForTesting();
                ((IDisposable)state).Dispose();
            }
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

        /// <summary>
        /// UB-015。キャッシュ再生が1 passも描けなかったフレームは、描くものがある限り
        /// 同じRepaintで完全提出へ戻します。部分的にでも描けた場合は二重描画になるため戻しません。
        /// </summary>
        [Test]
        public void ShouldResubmitAfterReplay()
        {
            {
                // 再生できず、描くPrimitiveがあるとき（Scene開閉でGPU Meshだけが失われた場合）
                Assert.That(OmniGridDepthRenderer.ShouldResubmitAfterReplay(
                    OmniGridDepthReplayStatus.NotDrawn, 128, 0), Is.True);
                Assert.That(OmniGridDepthRenderer.ShouldResubmitAfterReplay(
                    OmniGridDepthReplayStatus.NotDrawn, 0, 12), Is.True);
            }
            {
                // 再生できたとき（遮蔽passだけが落ちた場合も含む）は二重描画を避ける
                Assert.That(OmniGridDepthRenderer.ShouldResubmitAfterReplay(
                    OmniGridDepthReplayStatus.Drawn, 128, 12), Is.False);
            }
            {
                // 描くものが無いフレームは、空Meshの再構築を毎フレーム繰り返さない
                Assert.That(OmniGridDepthRenderer.ShouldResubmitAfterReplay(
                    OmniGridDepthReplayStatus.NotDrawn, 0, 0), Is.False);
            }
        }

        /// <summary>
        /// UB-015。GPU側のScene View状態を解決できないときは、前フレームの描画結果を
        /// 引き継がず必ず<see cref="OmniGridDepthReplayStatus.NotDrawn"/>を返します。
        /// </summary>
        [Test]
        public void RenderCached()
        {
            {
                //Scene Viewを解決できないときのテスト
                Assert.That(
                    OmniGridDepthRenderer.RenderCached(null, true),
                    Is.EqualTo(OmniGridDepthReplayStatus.NotDrawn));
            }
        }

        /// <summary>
        /// UB-015。<see cref="OmniGridDepthRenderer.RenderCached"/>の結果を捨てると、
        /// Scene開閉でGPU Meshだけが破棄されたときにグリッドが無言で消えます。
        /// <para>
        /// 挙動テストにしなかった理由: 再現には実Scene View Camera・GPU Mesh・Repaintが必要で、
        /// EditModeから再構成すると検証対象より足場の方が壊れやすくなるためです。呼び出し側が
        /// 戻り値を必ず判定へ渡すことだけをソース契約として固定します。
        /// </para>
        /// </summary>
        [Test]
        public void CachedGridReplayResultIsNotDiscarded()
        {
            string source = OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.SpatialBoundarySource, "OmniEditorSpatialBoundary");
            Assert.That(
                source.Contains("OmniGridDepthRenderer.ShouldResubmitAfterReplay(", StringComparison.Ordinal),
                Is.True,
                "キャッシュ再生の結果を再提出判定へ渡していません。");
            // 呼び出しの直前が代入・比較・引数のいずれかであることを見ます。行の折り返し位置に
            // 依存しないよう、行頭一致ではなく「戻り値が消費されているか」で判定します。
            const string call = "OmniGridDepthRenderer.RenderCached(";
            int index = source.IndexOf(call, StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "キャッシュ再生の呼び出しがありません。");
            while (index >= 0)
            {
                string before = source.Substring(0, index).TrimEnd();
                Assert.That(
                    before.EndsWith("=", StringComparison.Ordinal) ||
                        before.EndsWith("(", StringComparison.Ordinal) ||
                        before.EndsWith(",", StringComparison.Ordinal) ||
                        before.EndsWith("return", StringComparison.Ordinal),
                    Is.True,
                    "RenderCachedの戻り値を捨てています。描けなかったフレームで欠落します。");
                index = source.IndexOf(call, index + call.Length, StringComparison.Ordinal);
            }
        }
    }
}
