using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// 同じ星空と同じ8.4秒帯の経路を、通常Unity Rendererで1/60秒ずつ描画して保存します。
    /// Logical、Radial Camera、BRGは比較Sceneに含めません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonStandardComparisonCapture : MonoBehaviour
    {
        private const double StartTime = 8.4;
        private const double FrameDuration = 1.0 / 60.0;
        private const int FrameCount = 19;

        private EarthToMoonStandardComparisonPath m_Path;
        private string m_Output;
        private double m_Start;
        private int m_Index;
        private bool m_Enabled;

        private void Start()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            m_Enabled = Array.IndexOf(arguments, "-earthToMoonStandardStarStep") >= 0;
            if (!m_Enabled)
            {
                return;
            }

            Application.runInBackground = true;
            m_Path = GetComponent<EarthToMoonStandardComparisonPath>();
            if (m_Path == null)
            {
                throw new InvalidOperationException(
                    "EarthToMoonStandardComparisonCapture requires EarthToMoonStandardComparisonPath.");
            }

            m_Output = Path.Combine(Application.persistentDataPath, "EarthToMoonStandardComparison");
            int outputIndex = Array.IndexOf(arguments, "-earthToMoonOutput");
            if (outputIndex >= 0 && outputIndex + 1 < arguments.Length)
            {
                m_Output = Path.GetFullPath(arguments[outputIndex + 1]);
            }

            Directory.CreateDirectory(m_Output);
            File.WriteAllText(
                Path.Combine(m_Output, "standard-star-step-poses.csv"),
                "index,requested_time,actual_time,px,py,pz,qx,qy,qz,qw\n",
                new UTF8Encoding(false));
            m_Path.Sample(StartTime);
            m_Start = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (!m_Enabled)
            {
                return;
            }

            double elapsed = Time.realtimeSinceStartupAsDouble - m_Start;
            if (m_Index < FrameCount && elapsed >= 2.0 + m_Index * 0.15)
            {
                double requestedTime = StartTime + m_Index * FrameDuration;
                m_Path.Sample(requestedTime);
                Transform cameraTransform = m_Path.transform;
                Quaternion rotation = cameraTransform.rotation;
                Vector3 position = cameraTransform.position;
                File.AppendAllText(
                    Path.Combine(m_Output, "standard-star-step-poses.csv"),
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0},{1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R}\n",
                        m_Index,
                        requestedTime,
                        m_Path.TimeSeconds,
                        position.x,
                        position.y,
                        position.z,
                        rotation.x,
                        rotation.y,
                        rotation.z,
                        rotation.w));
                ScreenCapture.CaptureScreenshot(
                    Path.Combine(m_Output, $"standard-star-step-{m_Index:00}.png"));
                m_Index++;
            }

            if (m_Index == FrameCount && elapsed > 2.0 + FrameCount * 0.15 + 1.0)
            {
                m_Enabled = false;
                Application.Quit();
            }
        }
    }
}