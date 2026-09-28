using System;
using NUnit.Framework;
using Omni.Editor.Manager.Tests;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Logical
{
    /// <summary>
    /// SceneViewViewportControllerの編集ナビゲーション（Overlay「設定」の15°回転・1段接近・
    /// 投影切替・視点復元・設定元Cameraへの一回同期）が、姿勢を即時に置き換えた成功時に
    /// 不変条件モニタへ通知する契約を固定します。
    /// </summary>
    /// <remarks>
    /// UB-014: Overlayのボタン操作はScene ViewのIMGUI入力として届かないため、通知が無いと
    /// 正常な15°回転が「Stable without input」の破れとしてConsoleとステータスバーに警告されていた。
    /// </remarks>
    [TestFixture]
    public class SceneViewViewportControllerTests
    {
        private sealed class HierarchySelectionProxyStub : global::UnityEngine.ScriptableObject
        {
            internal int StableIdentity;
            internal bool Available = true;
        }

        public enum ReplacedHierarchyProxyCancellation
        {
            DifferentIdentity,
            CurrentProxyDestroyed,
            TargetUnavailable,
            IdentityAdapterRemoved,
            DifferentSceneView,
        }

        private static (IDisposable navigation, IDisposable identity)
            RegisterHierarchyProxyStubAdapters()
        {
            IDisposable navigation = OmniNavigationSelectionTargetRegistry.Register(
                (global::UnityEditor.SceneView _, global::UnityEngine.Object selected,
                    out OmniNavigationTarget navigationTarget) =>
                {
                    navigationTarget = default;
                    if (selected is not HierarchySelectionProxyStub proxy || !proxy.Available)
                    {
                        return OmniNavigationSelectionTargetResolution.NotHandled;
                    }

                    navigationTarget = new OmniNavigationTarget(Position3.Zero, Scalar.One);
                    return OmniNavigationSelectionTargetResolution.Resolved;
                });
            IDisposable identity = OmniNavigationSelectionTargetRegistry.RegisterStableIdentityResolver(
                (global::UnityEngine.Object selected, out object stableIdentity) =>
                {
                    stableIdentity = null;
                    if (selected is not HierarchySelectionProxyStub proxy || !proxy.Available)
                    {
                        return false;
                    }

                    stableIdentity = proxy.StableIdentity;
                    return true;
                });
            return (navigation, identity);
        }

        private const string NotifyCall = "NotifyEditingViewReplaced(";

        [Test]
        public void TryPlaceEditingView()
        {
            // 共通の配置処理はFも使い得るため、ここでは比較基準を捨てない（Fの収束追跡を消さない）
            string body = Slice(
                ReadSource(),
                "internal static bool TryPlaceEditingView(",
                "internal static bool StepEditingDistance(");
            StringAssert.DoesNotContain(NotifyCall, body);
            StringAssert.DoesNotContain("NotifyCameraDiscontinuity", body);
        }

        [Test]
        public void StepEditingDistance()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool StepEditingDistance(",
                "internal static bool RotateEditingView(");
            {
                // 平行投影（表示範囲の変更）と透視（論理Eyeの移動）の両方の成功経路で通知する
                Assert.That(CountOccurrences(body, NotifyCall), Is.EqualTo(2));
            }
        }

        [Test]
        public void RotateEditingView()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool RotateEditingView(",
                "internal static bool ToggleEditingProjection(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Rotate\")", body);
        }

        [Test]
        public void ToggleEditingProjection()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool ToggleEditingProjection(",
                "private static bool SetEditingProjection(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Projection\")", body);
        }

        [Test]
        public void RestoreEditingView()
        {
            string body = Slice(
                ReadSource(),
                "internal static bool RestoreEditingView(",
                "private static void NotifyEditingViewReplaced(");
            StringAssert.Contains("NotifyEditingViewReplaced(view, \"Restore\")", body);
        }

        [Test]
        public void NotifyEditingViewReplaced()
        {
            string body = Slice(
                ReadSource(),
                "private static void NotifyEditingViewReplaced(",
                "internal static void UpdateAutomaticNear(");
            {
                // 比較基準だけを破棄する通知を使う（違反の記録は残る）
                StringAssert.Contains("OmniInvariantMonitor.NotifyCameraDiscontinuity(", body);
            }
            {
                // F専用の「Focus frame applied」を記録する通知は流用しない
                StringAssert.DoesNotContain("NotifyFocusFrameApplied", body);
            }
        }

        [Test]
        public void TrySyncViewToWarpCamera()
        {
            string body = Slice(
                ReadControllerSource(),
                "private static bool TrySyncViewToWarpCamera(",
                "private static void CaptureViewBasis(");
            StringAssert.Contains(
                "NotifyEditingViewReplaced(sceneView, \"Align to Source Camera\")",
                body,
                "基準カメラへの一回同期はScene View姿勢の明示置換なので、" +
                "次Repaintの比較基準から外す必要があります。");
        }

        [Test]
        public void FrameSelectionShortcut()
        {
            string body = Slice(
                ReadControllerSource(),
                "private static void FrameSelectionShortcut(",
                "/// 描画中のCameraに対応する仮想論理視点を取得します。");
            {
                //UB-042。標準描画で何もせずreturnする条件を持たないテスト（文脈付きのこのショートカットが全体のFより優先されるため）
                StringAssert.DoesNotContain("!UsesVirtualViewport(sceneView) ||", body);
            }
            {
                //UB-044。標準描画でもUnity標準のフレーミングではなく、正本を先に書く論理Fを使うテスト
                StringAssert.DoesNotContain("sceneView.FrameSelected()", body);
                StringAssert.DoesNotContain("UsesVirtualViewport(sceneView)", body);
                StringAssert.Contains("FocusSelection(sceneView);", body);
            }
        }

        [Test]
        public void OnBeforeSceneGui()
        {
            string body = Slice(
                ReadControllerSource(),
                "ShouldHandleFrameSelectedCommandForTesting(current.type, current.commandName)",
                "OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting");
            {
                //UB-044。HierarchyのF・ダブルクリックのFrameSelectedコマンドは、標準描画でも論理Fへ置き換えるテスト
                StringAssert.Contains("FocusSelection(sceneView)", body);
                StringAssert.DoesNotContain("UsesVirtualViewport(sceneView)", body);
                StringAssert.DoesNotContain("sceneView.FrameSelected()", body);
            }
        }

        [Test]
        public void HierarchyDoubleClick_CommandAndFallbackInvokeFocusExactlyOnce()
        {
            var target = new global::UnityEngine.GameObject("Hierarchy double-click target");
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.TryHandleHierarchyFrameSelectedForTesting(
                        sceneView,
                        target,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True,
                    "Hierarchy double-click由来のFrameSelectedは保留トークンが所有します。");
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.False,
                    "コマンド処理済みなら遅延側は再度フレーミングしません。");
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_MissingCommandInvokesFallbackExactlyOnce()
        {
            var target = new global::UnityEngine.GameObject("Hierarchy fallback target");
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.False);
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_CommandBlockedByInputGuardFallsBackExactlyOnce()
        {
            var target = new global::UnityEngine.GameObject("Hierarchy guarded target");
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.TryHandleHierarchyFrameSelectedForTesting(
                        sceneView,
                        target,
                        invocationAccepted: false,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True);
                Assert.That(focusCount, Is.EqualTo(0));
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.False);
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_CommandOnDifferentSceneViewIsDiscardedWithoutFocus()
        {
            var target = new global::UnityEngine.GameObject("Hierarchy switched view target");
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            var otherSceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.TryHandleHierarchyFrameSelectedForTesting(
                        otherSceneView,
                        target,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True,
                    "別Scene Viewへ漏れた同一コマンドは通常Fとして再解釈せず消費します。");
                Assert.That(focusCount, Is.EqualTo(0));
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.False);
            }
            finally
            {
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(otherSceneView);
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_InvalidatedContextDiscardsFallback()
        {
            var target = new global::UnityEngine.GameObject("Hierarchy invalidation target");
            var other = new global::UnityEngine.GameObject("Hierarchy other selection");
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            var otherSceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                int focusCount = 0;

                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        other, sceneView, _ => { focusCount++; return true; }),
                    Is.False,
                    "選択が変わったジェスチャーは破棄します。");

                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, otherSceneView, _ => { focusCount++; return true; }),
                    Is.False,
                    "別Scene Viewへ切り替わったジェスチャーは破棄します。");

                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.False,
                    "Reload/Disposeで破棄されたジェスチャーは復活させません。");

                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.False,
                    "閉じられたScene Viewへ誤適用しません。");

                Assert.That(focusCount, Is.EqualTo(0));
            }
            finally
            {
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                if (sceneView != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(sceneView);
                }
                global::UnityEngine.Object.DestroyImmediate(otherSceneView);
                global::UnityEngine.Object.DestroyImmediate(other);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_RegisteredNonGameObjectInvokesFocusExactlyOnce()
        {
            var target = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            IDisposable registration = OmniNavigationSelectionTargetRegistry.Register(
                (global::UnityEditor.SceneView _, global::UnityEngine.Object selected,
                    out OmniNavigationTarget navigationTarget) =>
                {
                    navigationTarget = default;
                    if (selected != target)
                    {
                        return OmniNavigationSelectionTargetResolution.NotHandled;
                    }

                    navigationTarget = new OmniNavigationTarget(
                        Position3.Zero,
                        Scalar.One);
                    return OmniNavigationSelectionTargetResolution.Resolved;
                });
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.TryHandleHierarchyFrameSelectedForTesting(
                        sceneView,
                        target,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.False,
                    "Entity Proxy相当の選択もコマンド成功後に二重適用しません。");
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                registration.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_RegisteredNonGameObjectUsesFallbackOnceWhenCommandIsMissing()
        {
            var target = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            IDisposable registration = OmniNavigationSelectionTargetRegistry.Register(
                (global::UnityEditor.SceneView _, global::UnityEngine.Object selected,
                    out OmniNavigationTarget navigationTarget) =>
                {
                    navigationTarget = selected == target
                        ? new OmniNavigationTarget(Position3.Zero, Scalar.One)
                        : default;
                    return selected == target
                        ? OmniNavigationSelectionTargetResolution.Resolved
                        : OmniNavigationSelectionTargetResolution.NotHandled;
                });
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);

                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target, sceneView, _ => { focusCount++; return true; }),
                    Is.False);
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                registration.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void HierarchyDoubleClick_ReplacedProxyCommandFramesSameIdentityExactlyOnce()
        {
            var original = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var replacement = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            original.StableIdentity = replacement.StableIdentity = 42;
            (IDisposable navigation, IDisposable identity) = RegisterHierarchyProxyStubAdapters();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(original, sceneView);
                global::UnityEngine.Object.DestroyImmediate(original);

                Assert.That(
                    SceneViewViewportController.TryHandleHierarchyFrameSelectedForTesting(
                        sceneView, replacement, _ => { focusCount++; return true; }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        replacement, sceneView, _ => { focusCount++; return true; }),
                    Is.False);
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                identity.Dispose();
                navigation.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                if (original != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(original);
                }

                global::UnityEngine.Object.DestroyImmediate(replacement);
            }
        }

        [Test]
        public void HierarchyDoubleClick_ReplacedProxyFallbackFramesSameIdentityExactlyOnce()
        {
            var original = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var replacement = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            original.StableIdentity = replacement.StableIdentity = 42;
            (IDisposable navigation, IDisposable identity) = RegisterHierarchyProxyStubAdapters();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(original, sceneView);
                global::UnityEngine.Object.DestroyImmediate(original);

                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        replacement, sceneView, _ => { focusCount++; return true; }),
                    Is.True);
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        replacement, sceneView, _ => { focusCount++; return true; }),
                    Is.False);
                Assert.That(focusCount, Is.EqualTo(1));
            }
            finally
            {
                identity.Dispose();
                navigation.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                if (original != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(original);
                }

                global::UnityEngine.Object.DestroyImmediate(replacement);
            }
        }

        [TestCase(ReplacedHierarchyProxyCancellation.DifferentIdentity)]
        [TestCase(ReplacedHierarchyProxyCancellation.CurrentProxyDestroyed)]
        [TestCase(ReplacedHierarchyProxyCancellation.TargetUnavailable)]
        [TestCase(ReplacedHierarchyProxyCancellation.IdentityAdapterRemoved)]
        [TestCase(ReplacedHierarchyProxyCancellation.DifferentSceneView)]
        public void HierarchyDoubleClick_ReplacedProxyCancelsWhenContextChanges(
            ReplacedHierarchyProxyCancellation cancellation)
        {
            var original = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var replacement = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            var otherSceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            original.StableIdentity = replacement.StableIdentity = 42;
            (IDisposable navigation, IDisposable identity) = RegisterHierarchyProxyStubAdapters();
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(original, sceneView);
                global::UnityEngine.Object.DestroyImmediate(original);

                switch (cancellation)
                {
                    case ReplacedHierarchyProxyCancellation.DifferentIdentity:
                        replacement.StableIdentity = 43;
                        break;
                    case ReplacedHierarchyProxyCancellation.CurrentProxyDestroyed:
                        global::UnityEngine.Object.DestroyImmediate(replacement);
                        break;
                    case ReplacedHierarchyProxyCancellation.TargetUnavailable:
                        replacement.Available = false;
                        break;
                    case ReplacedHierarchyProxyCancellation.IdentityAdapterRemoved:
                        identity.Dispose();
                        break;
                }

                global::UnityEditor.SceneView activeView =
                    cancellation == ReplacedHierarchyProxyCancellation.DifferentSceneView
                        ? otherSceneView
                        : sceneView;
                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        replacement, activeView, _ => { focusCount++; return true; }),
                    Is.False,
                    $"{cancellation}後に古いダブルクリックを別の対象へ適用しません。");
                Assert.That(focusCount, Is.Zero);
            }
            finally
            {
                identity.Dispose();
                navigation.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(otherSceneView);
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                if (original != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(original);
                }

                if (replacement != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(replacement);
                }
            }
        }

        [Test]
        public void HierarchyDoubleClick_NonGameObjectResolverLossDiscardsFallback()
        {
            var target = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            IDisposable registration = OmniNavigationSelectionTargetRegistry.Register(
                (global::UnityEditor.SceneView _, global::UnityEngine.Object selected,
                    out OmniNavigationTarget navigationTarget) =>
                {
                    navigationTarget = selected == target
                        ? new OmniNavigationTarget(Position3.Zero, Scalar.One)
                        : default;
                    return selected == target
                        ? OmniNavigationSelectionTargetResolution.Resolved
                        : OmniNavigationSelectionTargetResolution.NotHandled;
                });
            try
            {
                int focusCount = 0;
                SceneViewViewportController.BeginHierarchyDoubleClickForTesting(target, sceneView);
                registration.Dispose();

                Assert.That(
                    SceneViewViewportController.RunHierarchyDoubleClickFallbackForTesting(
                        target,
                        sceneView,
                        _ =>
                        {
                            focusCount++;
                            return true;
                        }),
                    Is.False,
                    "World破棄やAdapter解除後の古いProxyへフォーカスしません。");
                Assert.That(focusCount, Is.Zero);
            }
            finally
            {
                registration.Dispose();
                SceneViewViewportController.ResetHierarchyDoubleClickForTesting();
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void FocusSelection_StandardProxyFrameRefreshesPhysicalViewBasis()
        {
            var target = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            global::UnityEngine.Object[] previousSelection = global::UnityEditor.Selection.objects;
            IDisposable registration = OmniNavigationSelectionTargetRegistry.Register(
                (global::UnityEditor.SceneView _, global::UnityEngine.Object selected,
                    out OmniNavigationTarget navigationTarget) =>
                {
                    navigationTarget = default;
                    return selected == target
                        ? OmniNavigationSelectionTargetResolution.DeferToUnity
                        : OmniNavigationSelectionTargetResolution.NotHandled;
                });
            try
            {
                sceneView.pivot = new global::UnityEngine.Vector3(10f, 20f, 30f);
                Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out SceneViewViewportController.ViewportStateSnapshot before), Is.True);
                sceneView.pivot = new global::UnityEngine.Vector3(1200f, 40f, -300f);
                global::UnityEditor.Selection.activeObject = target;
                Assert.That(SceneViewViewportController.UsesVirtualViewport(sceneView), Is.False);

                // Proxy相当の選択は標準Frame Selectedへ委譲されます。Unity側の成否とは別に、
                // 次のLayoutが参照する物理pivotの比較基準は現在のScene Viewと一致する必要があります。
                _ = SceneViewViewportController.FocusSelection(sceneView);

                Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out SceneViewViewportController.ViewportStateSnapshot after), Is.True);
                Assert.That(after.LastUnityPivot, Is.EqualTo(sceneView.pivot));
                Assert.That(after.LastUnityPivot, Is.Not.EqualTo(before.LastUnityPivot));
                Assert.That(global::UnityEditor.Selection.activeObject, Is.SameAs(target));
            }
            finally
            {
                registration.Dispose();
                global::UnityEditor.Selection.objects = previousSelection;
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                global::UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void FocusSelection_ReplacedProxyKeepsFarNearCycleForSameIdentity()
        {
            var original = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var replacement = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var different = global::UnityEngine.ScriptableObject.CreateInstance<HierarchySelectionProxyStub>();
            var sceneView = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            global::UnityEngine.Object[] previousSelection = global::UnityEditor.Selection.objects;
            original.StableIdentity = replacement.StableIdentity = 42;
            different.StableIdentity = 43;
            (IDisposable navigation, IDisposable identity) = RegisterHierarchyProxyStubAdapters();
            try
            {
                sceneView.pivot = new global::UnityEngine.Vector3(0f, 0f, -5f);
                sceneView.size = 5f;
                Assert.That(SceneViewViewportController.ResetFocusFrameCycleForTesting(sceneView), Is.True);

                global::UnityEditor.Selection.activeObject = original;
                Assert.That(SceneViewViewportController.FocusSelection(sceneView), Is.True);
                Assert.That(
                    SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                        sceneView, out global::UnityEngine.Object firstTarget, out bool firstNear),
                    Is.True);
                Assert.That(firstTarget, Is.SameAs(original));
                Assert.That(firstNear, Is.False);

                // Hierarchyによる再選択で旧Proxyが破棄されても、同じEntityの次のFは近距離です。
                global::UnityEditor.Selection.activeObject = replacement;
                global::UnityEngine.Object.DestroyImmediate(original);
                Assert.That(SceneViewViewportController.FocusSelection(sceneView), Is.True);
                Assert.That(
                    SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                        sceneView, out global::UnityEngine.Object secondTarget, out bool secondNear),
                    Is.True);
                Assert.That(secondTarget, Is.SameAs(replacement));
                Assert.That(secondNear, Is.True,
                    "非表示Scene Viewのsize反映時期に依存せず、近距離フレーム適用を確認します。");

                // 同じ座標と範囲でも別Entityなら新しい遠距離フレームから始めます。
                global::UnityEditor.Selection.activeObject = different;
                Assert.That(SceneViewViewportController.FocusSelection(sceneView), Is.True);
                Assert.That(
                    SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                        sceneView, out global::UnityEngine.Object thirdTarget, out bool thirdNear),
                    Is.True);
                Assert.That(thirdTarget, Is.SameAs(different));
                Assert.That(thirdNear, Is.False);
            }
            finally
            {
                identity.Dispose();
                navigation.Dispose();
                global::UnityEditor.Selection.objects = previousSelection;
                SceneViewViewportController.ResetFocusFrameCycleForTesting(sceneView);
                global::UnityEngine.Object.DestroyImmediate(sceneView);
                if (original != null)
                {
                    global::UnityEngine.Object.DestroyImmediate(original);
                }

                global::UnityEngine.Object.DestroyImmediate(replacement);
                global::UnityEngine.Object.DestroyImmediate(different);
            }
        }

        [Test]
        public void HierarchyDoubleClick_GateUsesRowCallbackAsTargetAndRequiresLeftDoubleMouseDown()
        {
            Assert.That(
                SceneViewViewportController.ShouldRecordHierarchyDoubleClickForTesting(
                    global::UnityEngine.EventType.MouseDown, 0, 2),
                Is.True);
            Assert.That(
                SceneViewViewportController.ShouldRecordHierarchyDoubleClickForTesting(
                    global::UnityEngine.EventType.MouseUp, 0, 2),
                Is.False);
            Assert.That(
                SceneViewViewportController.ShouldRecordHierarchyDoubleClickForTesting(
                    global::UnityEngine.EventType.MouseDown, 1, 2),
                Is.False);
            Assert.That(
                SceneViewViewportController.ShouldRecordHierarchyDoubleClickForTesting(
                    global::UnityEngine.EventType.MouseDown, 0, 1),
                Is.False);
        }

        [Test]
        public void IsPositionRepresentable()
        {
            global::UnityEditor.SceneView sceneView =
                global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEditor.SceneView>();
            try
            {
                SceneViewViewportController.ResolveRenderContext(sceneView.camera);
                Assert.That(
                    SceneViewViewportController.UsesVirtualViewport(sceneView),
                    Is.False,
                    "前提: 標準描画（RadialCamera未選択）");
                global::UnityEngine.Quaternion rotation = global::UnityEngine.Quaternion.Euler(0.8f, 125.7f, 1.36f);
                sceneView.size = 1154.37f;
                {
                    //UB-047。標準描画でカメラが実座標圏（視点）の内側なら、pivotまでの距離＋カメラ距離が上限を超えても表現できるとするテスト
                    Assert.That(
                        Position3.TryFromFloat3(new Unity.Mathematics.float3(-4790f, 82.6f, 8450f), out Position3 inside),
                        Is.True);
                    Assert.That(SceneViewViewportController.TryMoveCamera(sceneView, inside, rotation), Is.True);
                    Assert.That(
                        sceneView.cameraDistance,
                        Is.GreaterThan(2000f),
                        "前提: pivotまでの距離にカメラ距離を足すと上限10000mを超える帯");
                    Assert.That(SceneViewViewportController.IsPositionRepresentable(sceneView), Is.True);
                }
                {
                    //標準描画でカメラが実座標圏（視点）の外なら表現できないとするテスト
                    Assert.That(
                        Position3.TryFromFloat3(new Unity.Mathematics.float3(0f, 0f, 20000f), out Position3 outside),
                        Is.True);
                    Assert.That(SceneViewViewportController.TryMoveCamera(sceneView, outside, rotation), Is.True);
                    Assert.That(SceneViewViewportController.IsPositionRepresentable(sceneView), Is.False);
                }
            }
            finally
            {
                global::UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void NativeInput_EyePreservationAcceptsOnlyPureRightLook()
        {
            const int pointer = 1;
            const int flightKey = 2;
            const int verification = 4;
            const int pointerTranslation = 8;

            Assert.That(
                SceneViewViewportController.ShouldPreserveLogicalEyeForNativeInputForTesting(
                    pointer),
                Is.True);
            Assert.That(
                SceneViewViewportController.ShouldPreserveLogicalEyeForNativeInputForTesting(
                    pointer | pointerTranslation),
                Is.False);
            Assert.That(
                SceneViewViewportController.ShouldPreserveLogicalEyeForNativeInputForTesting(
                    pointer | flightKey),
                Is.False);
            Assert.That(
                SceneViewViewportController.ShouldPreserveLogicalEyeForNativeInputForTesting(
                    pointer | verification),
                Is.False);
        }

        private static string ReadControllerSource()
        {
            return OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.ViewportControllerSource,
                "partial class SceneViewViewportController");
        }

        private static string ReadSource()
        {
            return OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.EditingNavigationSource,
                "partial class SceneViewViewportController");
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), startMarker);
            int end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), endMarker);
            return source.Substring(start, end - start);
        }

        private static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int index = source.IndexOf(value, StringComparison.Ordinal);
            while (index >= 0)
            {
                count++;
                index = source.IndexOf(value, index + value.Length, StringComparison.Ordinal);
            }

            return count;
        }
    }
}
