using System;
using UnityEngine;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// Logical / Radial / BRGを使わず、EarthToMoon冒頭0〜14秒のカメラ経路を
    /// 通常のUnity float Transformだけで評価する比較用カメラです。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonStandardComparisonPath : MonoBehaviour
    {
        private const double StartTime = 0.0;
        private const double EndTime = 14.0;
        private static readonly Vector3 EyeStart = new(-2000000f, 1600000f, -3600000f);
        private static readonly Vector3 EyeEnd = new(-220000f, 260000f, -400000f);
        private static readonly Vector3 LookStart = new(0f, -1737400f, 0f);
        private static readonly Vector3 LookEnd = new(180f, 0f, 200f);

        [SerializeField] private Camera m_Camera;
        [SerializeField] private double m_TimeSeconds = 8.4;

        public double TimeSeconds => m_TimeSeconds;

        public void Configure(Camera targetCamera)
        {
            m_Camera = targetCamera;
            Sample(8.4);
        }

        public void Sample(double timeSeconds)
        {
            m_TimeSeconds = Math.Clamp(timeSeconds, StartTime, EndTime);
            if (m_Camera == null)
            {
                return;
            }

            float normalized = (float)((m_TimeSeconds - StartTime) / (EndTime - StartTime));
            float eased = normalized * normalized * normalized *
                (normalized * (normalized * 6f - 15f) + 10f);
            Vector3 eye = Vector3.LerpUnclamped(EyeStart, EyeEnd, eased);
            Vector3 look = Vector3.LerpUnclamped(LookStart, LookEnd, eased);
            m_Camera.transform.SetPositionAndRotation(
                eye,
                Quaternion.LookRotation((look - eye).normalized, Vector3.up));
        }
    }
}