using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>Unity が計算済みの飛行速度・時間を、副作用なしで読み取ります。</summary>
    internal static class OmniNativeFlightStepBridge
    {
        internal readonly struct Sample
        {
            internal readonly object Motion;
            internal readonly long TimerStamp;
            internal readonly float DeltaTime;
            internal readonly Vector3 LocalVelocity;

            internal Sample(object motion, long timerStamp, float deltaTime, Vector3 localVelocity)
            {
                Motion = motion;
                TimerStamp = timerStamp;
                DeltaTime = deltaTime;
                LocalVelocity = localVelocity;
            }
        }

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo MotionField = typeof(SceneView).GetField("m_SceneViewMotion", Instance);
        private static readonly PropertyInfo VelocityProperty = MotionField?.FieldType.GetProperty("cameraSpeed", Instance);
        private static readonly FieldInfo TimerField = typeof(SceneView).Assembly.GetType("UnityEditor.SceneNavigationInput")
            ?.GetField("s_Timer", Static);
        private static readonly FieldInfo TimerStampField = TimerField?.FieldType.GetField("lastTime", Instance);
        private static readonly FieldInfo DeltaTimeField = TimerField?.FieldType.GetField("deltaTime", Instance);
        private static readonly EventInfo GuiEndedEvent = typeof(SceneView).GetEvent("onGUIEnded", Static);
        private static bool s_Available = VelocityProperty?.PropertyType == typeof(Vector3) &&
            TimerStampField?.FieldType == typeof(long) && DeltaTimeField?.FieldType == typeof(float) &&
            GuiEndedEvent?.EventHandlerType == typeof(Action<SceneView>);
        internal static string Diagnostic { get; private set; } = s_Available ? "Available" : "Unavailable: Unity motion members";
        internal static bool Available => s_Available;

        internal static bool TryRead(SceneView view, out Sample sample)
        {
            sample = default;
            if (!s_Available || view == null || view.camera == null) return false;
            try
            {
                object motion = MotionField.GetValue(view);
                object timer = TimerField.GetValue(null);
                if (motion == null || timer == null) return false;
                // SceneNavigationInput.deltaTime の getter は timer.Update() を呼ぶため使用禁止。
                // この値は直前の Unity GetMovementDirection が既に使用した時間です。
                float dt = (float)DeltaTimeField.GetValue(timer);
                Vector3 velocity = (Vector3)VelocityProperty.GetValue(motion);
                if (!float.IsFinite(dt) || !float.IsFinite(velocity.x) ||
                    !float.IsFinite(velocity.y) || !float.IsFinite(velocity.z)) return false;
                sample = new Sample(motion, (long)TimerStampField.GetValue(timer), dt, velocity);
                return true;
            }
            catch (Exception exception)
            {
                Disable(exception);
                return false;
            }
        }

        internal static bool TrySubscribe(Action<SceneView> callback)
        {
            if (!s_Available) return false;
            try
            {
                GuiEndedEvent.GetAddMethod(true).Invoke(null, new object[] { callback });
                return true;
            }
            catch (Exception exception)
            {
                Disable(exception);
                return false;
            }
        }

        internal static void Unsubscribe(Action<SceneView> callback)
        {
            if (GuiEndedEvent == null) return;
            try { GuiEndedEvent.GetRemoveMethod(true).Invoke(null, new object[] { callback }); }
            catch (Exception exception) { Disable(exception); }
        }

        private static void Disable(Exception exception)
        {
            s_Available = false;
            Diagnostic = "Unavailable: " + exception.GetType().Name + ": " + exception.Message;
        }
    }
}
