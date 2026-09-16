using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// 背景星をカメラ姿勢の基準点として使い、8.4秒帯を60fpsの1フレーム刻みで保存します。
    /// -earthToMoonStarStep 指定時だけ生成され、通常デモと通常ベンチマークには影響しません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonStarStepCapture : MonoBehaviour
    {
        private const double StartTime = 8.4;
        private const double FrameDuration = 1.0 / 60.0;
        private const int FrameCount = 19;

        private EarthToMoonDirector m_Director;
        private string m_Output;
        private double m_Start;
        private int m_Index;
        private bool m_Enabled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AttachForCommandLineCapture()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-earthToMoonStarStep") < 0)
            {
                return;
            }

            EarthToMoonDirector director = UnityEngine.Object.FindAnyObjectByType<EarthToMoonDirector>();
            if (director != null && director.GetComponent<EarthToMoonStarStepCapture>() == null)
            {
                director.gameObject.AddComponent<EarthToMoonStarStepCapture>();
            }
        }

        private void Start()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            m_Enabled = Array.IndexOf(arguments, "-earthToMoonStarStep") >= 0;
            if (!m_Enabled)
            {
                return;
            }

            Application.runInBackground = true;
            m_Director = GetComponent<EarthToMoonDirector>();
            if (m_Director == null)
            {
                throw new InvalidOperationException(
                    "EarthToMoonStarStepCapture requires EarthToMoonDirector.");
            }

            m_Output = Path.Combine(Application.persistentDataPath, "EarthToMoonStarStep");
            int outputIndex = Array.IndexOf(arguments, "-earthToMoonOutput");
            if (outputIndex >= 0 && outputIndex + 1 < arguments.Length)
            {
                m_Output = Path.GetFullPath(arguments[outputIndex + 1]);
            }

            Directory.CreateDirectory(m_Output);
            File.WriteAllText(
                Path.Combine(m_Output, "star-step-poses.csv"),
                "index,requested_time,actual_time,logical_x,logical_y,logical_z,logical_qx,logical_qy,logical_qz,logical_qw,native_px,native_py,native_pz,native_qx,native_qy,native_qz,native_qw\n",
                new UTF8Encoding(false));
            m_Director.Seek(StartTime);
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
                m_Director.Seek(requestedTime);
                double actualTime = m_Director.TimeSeconds;
                File.AppendAllText(
                    Path.Combine(m_Output, "star-step-times.csv"),
                    $"{m_Index},{requestedTime.ToString("F9", CultureInfo.InvariantCulture)}," +
                    $"{actualTime.ToString("F9", CultureInfo.InvariantCulture)}\n");
                AppendPose(requestedTime, actualTime);
                ScreenCapture.CaptureScreenshot(
                    Path.Combine(m_Output, $"star-step-{m_Index:00}.png"));
                m_Index++;
            }

            if (m_Index == FrameCount && elapsed > 2.0 + FrameCount * 0.15 + 1.0)
            {
                m_Enabled = false;
                Application.Quit();
            }
        }
        private void AppendPose(double requestedTime, double actualTime)
        {
            Omni.Logical.Vector3 logicalPosition = m_Director.CameraPose.LocalPosition;
            Quaternion logicalRotation = EarthToMoonMath.UnityRotation(m_Director.CameraPose.LocalRotation);
            Transform nativeTransform = m_Director.RenderCamera.transform;
            Vector3 nativePosition = nativeTransform.position;
            Quaternion nativeRotation = nativeTransform.rotation;
            File.AppendAllText(
                Path.Combine(m_Output, "star-step-poses.csv"),
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R},{11:R},{12:R},{13:R},{14:R},{15:R},{16:R}\n",
                    m_Index,
                    requestedTime,
                    actualTime,
                    EarthToMoonMath.Read(logicalPosition.X),
                    EarthToMoonMath.Read(logicalPosition.Y),
                    EarthToMoonMath.Read(logicalPosition.Z),
                    logicalRotation.x,
                    logicalRotation.y,
                    logicalRotation.z,
                    logicalRotation.w,
                    nativePosition.x,
                    nativePosition.y,
                    nativePosition.z,
                    nativeRotation.x,
                    nativeRotation.y,
                    nativeRotation.z,
                    nativeRotation.w));
        }
    }
}
