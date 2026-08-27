#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using Omni.Localization;
using UnityEditor;
using UnityEditorInternal;

namespace Omni.Editor.Performance
{
    /// <summary>
    /// 起動中のUnity EditorのProfiler履歴を、指定フレーム数だけ収集して.dataへ保存します。
    /// </summary>
    /// <remarks>
    /// 収集中はEditor profilerを有効化し、既存履歴を消去します。収集完了後は開始前の
    /// profileEditor/profileGPU設定へ戻します。保存後の.data集計は
    /// <see cref="OmniProfilerCaptureExporter"/>へ委譲します。
    /// </remarks>
    [InitializeOnLoad]
    public static class OmniProfilerCaptureSession
    {
        private const int DefaultWarmupFrameCount = 120;
        private const int DefaultSampleFrameCount = 600;
        private const int MaximumHistoryFrameCount = 4096;
        private const double CaptureTimeoutSeconds = 900.0;
        private static readonly MethodInfo SetMaxFrameHistoryLengthMethod;
        private static bool s_Active;
        private static int s_TargetFrameCount;
        private static string s_OutputPath;
        private static Action<bool, string> s_Completion;
        private static bool s_PreviousProfileEditor;
        private static bool s_PreviousProfileGpu;
        private static bool s_PreviousEnabled;
        private static double s_Deadline;

        static OmniProfilerCaptureSession()
        {
            SetMaxFrameHistoryLengthMethod = typeof(ProfilerDriver).GetMethod(
                "SetMaxFrameHistoryLength",
                BindingFlags.Static | BindingFlags.NonPublic);
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForAssemblyReload;
            EditorApplication.quitting += AbortForEditorQuit;
        }

        /// <summary>
        /// 収集を開始します。呼び出し元は完了callbackでIPC応答などを返します。
        /// </summary>
        public static void Begin(
            string outputPath,
            int warmupFrameCount,
            int sampleFrameCount,
            Action<bool, string> completion)
        {
            if (s_Active)
            {
                throw new InvalidOperationException(OmniL10n.Tr("A Profiler capture is already running."));
            }

            string fullOutputPath = ValidateOutputPath(outputPath);
            int warmup = Math.Max(0, warmupFrameCount);
            int sample = Math.Max(1, sampleFrameCount);
            s_TargetFrameCount = checked(warmup + sample);
            s_OutputPath = fullOutputPath;
            s_Completion = completion;
            s_PreviousProfileEditor = ProfilerDriver.profileEditor;
            s_PreviousProfileGpu = ProfilerDriver.profileGPU;
            s_PreviousEnabled = ProfilerDriver.enabled;
            s_Active = true;
            s_Deadline = EditorApplication.timeSinceStartup + CaptureTimeoutSeconds;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath));
                ProfilerDriver.ClearAllFrames();
                SetMaxFrameHistoryLength(MaximumHistoryFrameCount);
                ProfilerDriver.profileGPU = true;
                ProfilerDriver.profileEditor = true;
                ProfilerDriver.enabled = true;
            }
            catch
            {
                RestoreProfilerSettings();
                ClearState();
                throw;
            }
        }

        /// <summary>
        /// 標準のScene View評価条件向けの120 warmup/600 sample収集を開始します。
        /// </summary>
        public static void BeginDefault(string outputPath, Action<bool, string> completion)
        {
            Begin(outputPath, DefaultWarmupFrameCount, DefaultSampleFrameCount, completion);
        }

        private static void Tick()
        {
            if (!s_Active)
            {
                return;
            }

            try
            {
                if (EditorApplication.timeSinceStartup >= s_Deadline)
                {
                    Finish(false, OmniL10n.Tr(
                        "The Profiler capture timed out. first={0}, last={1}, enabled={2}",
                        ProfilerDriver.firstFrameIndex, ProfilerDriver.lastFrameIndex, ProfilerDriver.enabled));
                    return;
                }

                int frameCount = CountAvailableFrames();
                if (frameCount < s_TargetFrameCount)
                {
                    return;
                }

                string outputPath = s_OutputPath;
                if (!ProfilerDriver.SaveProfile(outputPath))
                {
                    Finish(false, OmniL10n.Tr("Failed to save the Profiler capture: {0}", outputPath));
                    return;
                }

                Finish(true, $"Profiler capture saved: {outputPath}; frames={frameCount}");
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static int CountAvailableFrames()
        {
            int first = ProfilerDriver.firstFrameIndex;
            int last = ProfilerDriver.lastFrameIndex;
            if (first < 0 || last < first)
            {
                return 0;
            }

            int count = 1;
            int current = first;
            while (current != last && count < MaximumHistoryFrameCount)
            {
                int next = ProfilerDriver.GetNextFrameIndex(current);
                if (next <= current)
                {
                    break;
                }

                current = next;
                count++;
            }

            return count;
        }

        private static void SetMaxFrameHistoryLength(int frameCount)
        {
            if (SetMaxFrameHistoryLengthMethod == null)
            {
                return;
            }

            SetMaxFrameHistoryLengthMethod.Invoke(null, new object[] { frameCount });
        }

        private static string ValidateOutputPath(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new ArgumentException(
                    OmniL10n.Tr("The Profiler capture output destination is empty."), nameof(outputPath));
            }

            string fullPath = Path.GetFullPath(outputPath.Trim());
            if (!Path.IsPathFullyQualified(fullPath))
            {
                throw new ArgumentException(
                    OmniL10n.Tr(
                        "Specify an absolute path for the Profiler capture output destination."),
                    nameof(outputPath));
            }

            if (!string.Equals(
                    Path.GetExtension(fullPath), ".data", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    OmniL10n.Tr("Specify a .data file for the Profiler capture output destination."),
                    nameof(outputPath));
            }

            return fullPath;
        }

        private static void Finish(bool succeeded, string message)
        {
            Action<bool, string> completion = s_Completion;
            RestoreProfilerSettings();
            ClearState();
            completion?.Invoke(succeeded, message);
        }

        private static void AbortForAssemblyReload()
        {
            if (s_Active)
            {
                RestoreProfilerSettings();
                ClearState();
            }
        }

        private static void AbortForEditorQuit()
        {
            if (s_Active)
            {
                RestoreProfilerSettings();
                ClearState();
            }
        }

        private static void RestoreProfilerSettings()
        {
            ProfilerDriver.profileEditor = s_PreviousProfileEditor;
            ProfilerDriver.profileGPU = s_PreviousProfileGpu;
            ProfilerDriver.enabled = s_PreviousEnabled;
        }

        private static void ClearState()
        {
            s_Active = false;
            s_TargetFrameCount = 0;
            s_OutputPath = null;
            s_Completion = null;
            s_Deadline = 0.0;
        }
    }
}
#endif