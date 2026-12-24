using System.Collections;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Logical;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Quaternion = UnityEngine.Quaternion;
using Vector2 = UnityEngine.Vector2;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// RMBと飛行キーのイベントを、製品と同じ順番（beforeSceneGui → duringSceneGui）で渡したときの所有権の試験です。
    /// </summary>
    /// <remarks>実際のマウスとキーボードを通す試験は、診断用の実入力の試験が受け持ちます。</remarks>
    public sealed class OmniFlightInputTests
    {
        private static readonly Vector2 Point = new(40f, 40f);
        private SceneView m_View;
        private OmniViewState m_State;
        private RenderTexture m_Target;
        private string m_Seen;

        [SetUp]
        public void SetUp()
        {
            Assert.That(GUIUtility.hotControl, Is.Zero, "他の操作が入力を持っていないこと。");
            m_View = ScriptableObject.CreateInstance<SceneView>();
            m_State = OmniViewStateRegistry.GetOrCreate(m_View);
            m_View.in2DMode = false;
            m_View.isRotationLocked = false;
            m_View.orthographic = false;
            m_View.rotation = Quaternion.identity;
            // 画面に出していない窓のCameraは大きさを持たないので、描画領域の中という判定に要る大きさを与える。
            m_Target = new RenderTexture(640, 480, 0);
            m_View.camera.targetTexture = m_Target;
            Assert.That(m_View.camera.pixelWidth, Is.EqualTo(640), "描画領域の大きさ");
            Assert.That(m_View.in2DMode, Is.False, "2D表示ではないこと。");
            Assert.That(m_View.isRotationLocked, Is.False, "回転が止められていないこと。");
        }

        [TearDown]
        public void TearDown()
        {
            Event.current = null;
            if (m_View != null)
            {
                OmniFreeFlightDriver.Cancel(m_View, m_State);
                OmniSpaceLookDriver.Cancel(m_View);
                Object.DestroyImmediate(m_View);
            }
            Object.DestroyImmediate(m_Target);
            GUIUtility.hotControl = 0;
        }

        [Test]
        public void Click_LeavesPressAndReleaseToUnityMenu()
        {
            Assert.That(Send(Mouse(EventType.MouseDown)), Is.False);
            Assert.That(GUIUtility.hotControl, Is.Zero);
            Assert.That(Send(Mouse(EventType.MouseUp)), Is.False, "クリックだけなら、標準のメニューを開けること。");
            Assert.That(Send(new Event { type = EventType.ContextClick, mousePosition = Point }), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Drag_TurnsViewAndOwnsInputUntilRelease(bool overlayHidden)
        {
            SetOverlayHidden(overlayHidden);
            Assert.That(Send(Mouse(EventType.MouseDown)), Is.False);
            Assert.That(Send(Mouse(EventType.MouseDrag, 0f)), Is.True, "動きの無いドラッグも標準へ渡さないこと。" + m_Seen);
            Assert.That(GUIUtility.hotControl, Is.Zero, "動くまでは操作を始めないこと。");
            Assert.That(Send(Mouse(EventType.MouseDrag, 20f)), Is.True);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, Describe());
            Assert.That(Quaternion.Angle(Quaternion.identity, m_View.rotation), Is.GreaterThan(1f));
            Assert.That(Send(Mouse(EventType.MouseUp)), Is.True);
            Assert.That(GUIUtility.hotControl, Is.Zero);
            Assert.That(Send(new Event { type = EventType.ContextClick, mousePosition = Point }), Is.True,
                "視線を動かした後にメニューを開かないこと。");
        }

        [UnityTest]
        public IEnumerator FlightKey_MovesEyeForwardAndStopsAfterKeyUp([Values(true, false)] bool overlayHidden)
        {
            SetOverlayHidden(overlayHidden);
            Send(Mouse(EventType.MouseDown));
            Assert.That(Send(Key(EventType.KeyDown, KeyCode.W)), Is.True);
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out UnityEngine.Vector3 direction), Is.True);
            Assert.That(direction, Is.EqualTo(UnityEngine.Vector3.forward));

            Position3 before = Eye();
            for (int i = 0; i < 20; i++)
            {
                Frame();
                yield return null; // 標準と同じ加速は、Editorの更新が進まないと速くならない。
            }
            Assert.That(Position3.TryDifference(Eye(), before, out Omni.Logical.Vector3 moved), Is.True);
            Assert.That(moved.TryToFloat3(out var display), Is.True);
            Assert.That(display.z, Is.GreaterThan(0f));
            Assert.That(Mathf.Abs(display.x) + Mathf.Abs(display.y), Is.LessThan(display.z * 0.01f));

            Assert.That(Send(Key(EventType.KeyUp, KeyCode.W)), Is.True);
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out _), Is.False);
            Assert.That(OmniFreeFlightDriver.OwnsFlight(m_View), Is.True, "RMBを押している間は視線の操作が続くこと。");
            Send(Mouse(EventType.MouseUp));
            Assert.That(OmniFreeFlightDriver.OwnsFlight(m_View), Is.False);
        }

        [Test]
        public void LostControl_StopsFlightAndSwallowsInputUntilRelease()
        {
            Send(Mouse(EventType.MouseDown));
            Send(Key(EventType.KeyDown, KeyCode.W));
            GUIUtility.hotControl = 0; // 別の窓や操作が入力を取った状態
            Quaternion rotation = m_View.rotation;
            Assert.That(Send(Mouse(EventType.MouseDrag, 20f)), Is.True, "標準の飛行を始めさせないこと。");
            Send(new Event { type = EventType.Layout });
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out _), Is.False, "キーが押されたまま残らないこと。");
            rotation = m_View.rotation;
            Send(Mouse(EventType.MouseDrag, 20f));
            Assert.That(Quaternion.Angle(rotation, m_View.rotation), Is.LessThan(0.001f));
            Send(Mouse(EventType.MouseUp));
            Send(Mouse(EventType.MouseDown));
            Send(Key(EventType.KeyDown, KeyCode.W));
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out _), Is.True, "次の操作はまた始められること。");
        }

        [Test]
        public void Escape_StopsUntilRelease()
        {
            Send(Mouse(EventType.MouseDown));
            Send(Mouse(EventType.MouseDrag, 20f));
            Send(Key(EventType.KeyDown, KeyCode.Escape));
            Quaternion rotation = m_View.rotation;
            Assert.That(Send(Mouse(EventType.MouseDrag, 20f)), Is.True);
            Assert.That(Send(Key(EventType.KeyDown, KeyCode.W)), Is.True);
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out _), Is.False);
            Assert.That(Quaternion.Angle(rotation, m_View.rotation), Is.LessThan(0.001f));
        }

        [Test]
        public void CtrlCombination_IsNotFlight()
        {
            Send(Mouse(EventType.MouseDown));
            Event save = Key(EventType.KeyDown, KeyCode.S);
            save.modifiers = EventModifiers.Control;
            Assert.That(Send(save), Is.False);
            Assert.That(OmniFreeFlightDriver.TryGetHeldDirection(m_View, out _), Is.False);
        }

        [Test]
        public void ArrowKeyWithoutRmb_IsLeftToOtherTools()
        {
            Assert.That(Send(Key(EventType.KeyDown, KeyCode.UpArrow)), Is.False);
            Send(new Event { type = EventType.Layout });
            Assert.That(OmniFreeFlightDriver.OwnsFlight(m_View), Is.False, "標準が飛行を始めていなければ、引き取らないこと。");
            Assert.That(GUIUtility.hotControl, Is.Zero);
        }

        [Test]
        public void ClosedView_ReleasesControl()
        {
            Send(Mouse(EventType.MouseDown));
            Send(Mouse(EventType.MouseDrag, 20f));
            Assert.That(GUIUtility.hotControl, Is.Not.Zero);
            Object.DestroyImmediate(m_View);
            typeof(OmniFreeFlightDriver).GetMethod("ReleaseClosedViews", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);
            Assert.That(GUIUtility.hotControl, Is.Zero, "閉じた窓の後も、他の窓を操作できること。");
        }

        [Test]
        public void HiddenOverlay_OrthographicLookKeepsPivot()
        {
            SetOverlayHidden(true);
            m_View.orthographic = true;
            // 描画済みの窓では、UnityがCameraも正投影へ切り替えている。
            m_View.camera.orthographic = true;
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_View, out var before), Is.True);
            Send(Mouse(EventType.MouseDown));
            bool handled = Send(Mouse(EventType.MouseDrag, 20f));
            Assert.That(handled, Is.True, Describe());
            Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(m_View, out var after), Is.True);
            Assert.That(Position3.TryDifference(after.Pivot, before.Pivot, out Omni.Logical.Vector3 moved), Is.True);
            Assert.That(moved.TryToFloat3(out var display), Is.True);
            Assert.That(Unity.Mathematics.math.length(display), Is.LessThan(m_View.cameraDistance * 1e-4f));
            Assert.That(Quaternion.Angle(Quaternion.identity, m_View.rotation), Is.GreaterThan(1f), Describe());
        }

        /// <summary>視線の操作がどこで止まったかを、失敗の文へ残します。</summary>
        private string Describe()
        {
            bool started = OmniSpaceLookDriver.TryGetLastDiagnostics(m_View, out var look);
            return $"started={started} look={look.Diagnostic} applied={look.AppliedDragEventCount} " +
                $"delta={look.CumulativeDelta} viewTool={Tools.viewTool} hot={GUIUtility.hotControl} " +
                $"eye={SceneViewViewportController.TryGetCameraPosition(m_View, out _)} distance={m_View.cameraDistance}";
        }

        /// <summary>重ね表示を出し入れしたときと同じく、描画側と操作側の両方の状態を変えます。</summary>
        private void SetOverlayHidden(bool hidden)
        {
            m_State.OverlayHidden = hidden;
            OmniSceneNavigationGestureRouter.SetNavigatorGateVisibleWithoutPersisting(m_View, !hidden);
            Assert.That(OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(m_View), Is.EqualTo(!hidden));
        }

        private Position3 Eye()
        {
            Assert.That(SceneViewViewportController.TryGetCameraPosition(m_View, out Position3 eye), Is.True);
            return eye;
        }

        private void Frame()
        {
            Thread.Sleep(20);
            Send(new Event { type = EventType.Layout });
            InsideGui(new Event { type = EventType.Layout }, () => OmniFreeFlightDriver.TryDrive(m_View, m_State));
        }

        private static Event Mouse(EventType type, float deltaX = 0f) => new()
        {
            type = type,
            button = 1,
            mousePosition = Point,
            delta = new Vector2(deltaX, 0f),
        };

        private static Event Key(EventType type, KeyCode key) => new() { type = type, keyCode = key };

        /// <summary>製品のbeforeSceneGuiへイベントを渡し、使い切られたかを返します。</summary>
        private bool Send(Event current)
        {
            InsideGui(current, () =>
                typeof(SceneViewViewportController).GetMethod("OnBeforeSceneGui", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { m_View }));
            return current.type == EventType.Used;
        }

        /// <summary>UnityはGUIの処理中しか<see cref="Event.current"/>を返さないため、GUIの中と同じ状態で呼びます。</summary>
        private void InsideGui(Event current, System.Action action)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            System.Type stateType = typeof(GUIUtility).Assembly.GetType("UnityEngine.ObjectGUIState");
            using var guiState = (System.IDisposable)System.Activator.CreateInstance(stateType, true);
            typeof(GUIUtility).GetMethod("BeginContainer", flags).Invoke(null, new object[] { guiState });
            try
            {
                Event.current = current;
                Assert.That(Event.current, Is.SameAs(current), "イベントが製品から見えること。");
                // 切り抜きが無いと、位置を持つイベントが領域の外として無視される。判定にはEditorが最後に
                // 受け取ったマウスの位置が使われるので、それがどこでも入る広さにする。
                Vector2 delta = current.delta, position = current.mousePosition;
                GUI.BeginClip(new Rect(-1e5f, -1e5f, 2e5f, 2e5f));
                // 切り抜きは、マウスの位置を最後に受け取った値へ変え、移動量を消す。
                current.mousePosition = position;
                current.delta = delta;
                m_Seen = $"{current.type}/{current.rawType} {current.mousePosition} hot={GUIUtility.hotControl} " +
                    $"camera={m_View.camera.pixelWidth}x{m_View.camera.pixelHeight} 2D={m_View.in2DMode} locked={m_View.isRotationLocked}";
                try { action(); }
                finally { GUI.EndClip(); }
            }
            finally
            {
                Event.current = null;
                typeof(GUIUtility).GetMethod("Internal_EndContainer", flags).Invoke(null, null);
            }
        }
    }
}
