using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 開いているUnityへ、製品ブリッジとは別のTempファイルで検証コマンドを渡します。
    /// Assets/Developer/Verification/Coreを削除するとブリッジも丸ごと消えます。
    /// </summary>
    [InitializeOnLoad]
    public static class DepthVerificationAutomationBridge
    {
        private static readonly string DirectoryPath;
        private static readonly string RequestPath;
        private static readonly string ResponsePath;
        private static readonly string TestResultsPath;
        private static double s_NextPoll;
        private static string s_TestRequestId;
        private static TestRunnerApi s_TestRunner;
        private static TestCallbacks s_TestCallbacks;

        static DepthVerificationAutomationBridge()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            DirectoryPath = Path.Combine(projectRoot, "Temp", "OmniVerification");
            RequestPath = Path.Combine(DirectoryPath, "request.txt");
            ResponsePath = Path.Combine(DirectoryPath, "response.txt");
            TestResultsPath = Path.Combine(
                projectRoot,
                "TestResults",
                "OmniVerification",
                "TestResults.xml");
            Directory.CreateDirectory(DirectoryPath);
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            if (EditorApplication.timeSinceStartup < s_NextPoll ||
                EditorApplication.isCompiling || EditorApplication.isUpdating ||
                !File.Exists(RequestPath))
            {
                return;
            }
            s_NextPoll = EditorApplication.timeSinceStartup + 0.25d;

            string request;
            try
            {
                request = File.ReadAllText(RequestPath, Encoding.UTF8).Trim();
            }
            catch (IOException)
            {
                return;
            }

            string[] parts = request.Split(new[] { '|' }, 2);
            string id = parts.Length > 0 ? parts[0] : "unknown";
            string command = parts.Length > 1 ? parts[1] : string.Empty;
            try
            {
                File.Delete(RequestPath);
            }
            catch (IOException)
            {
                return;
            }

            try
            {
                switch (command)
                {
                    case "exit-play-mode":
                        bool wasPlaying =
                            Application.isPlaying ||
                            EditorApplication.isPlaying ||
                            EditorApplication.isPlayingOrWillChangePlaymode;
                        if (wasPlaying)
                        {
                            EditorApplication.ExitPlaymode();
                            EditorApplication.isPlaying = false;
                        }
                        WriteResponse(
                            id,
                            true,
                            "wasPlaying=" + wasPlaying +
                            ", applicationPlaying=" + Application.isPlaying +
                            ", editorPlaying=" + EditorApplication.isPlaying +
                            ", changing=" + EditorApplication.isPlayingOrWillChangePlaymode);
                        break;
                    case "build-player":
                        WriteResponse(id, true, DepthVerificationPlayerBuilder.BuildPlayer());
                        break;
                    case "build-all":
                        WriteResponse(id, true, DepthVerificationSceneBuilder.BuildAll());
                        break;
                    case "capture-all":
                        WriteResponse(id, true, DepthVerificationCapture.CaptureAll());
                        break;
                    case "run-tests":
                        StartTests(id);
                        break;
                    default:
                        WriteResponse(id, false, "Unknown verification command: " + command);
                        break;
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                WriteResponse(id, false, exception.ToString());
            }
        }

        private static void StartTests(string id)
        {
            if (!string.IsNullOrEmpty(s_TestRequestId))
            {
                WriteResponse(id, false, "An OmniVerification test run is already active.");
                return;
            }

            string dirtyScenes = GetDirtySceneDescription();
            if (!string.IsNullOrEmpty(dirtyScenes))
            {
                WriteResponse(
                    id,
                    false,
                    "Save or revert the currently modified Scene before running Unity Test Runner. " +
                    "No Scene was changed: " + dirtyScenes);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(TestResultsPath) ?? DirectoryPath);
            if (File.Exists(TestResultsPath))
            {
                File.Delete(TestResultsPath);
            }

            s_TestRequestId = id;
            s_TestRunner = ScriptableObject.CreateInstance<TestRunnerApi>();
            s_TestCallbacks = new TestCallbacks();
            s_TestRunner.RegisterCallbacks(s_TestCallbacks);
            s_TestRunner.Execute(new ExecutionSettings(new Filter
            {
                testMode = TestMode.EditMode,
                assemblyNames = new[] { "OmniVerification.Tests" },
            }));
        }

        private static void ReleaseTests()
        {
            if (s_TestRunner != null && s_TestCallbacks != null)
            {
                s_TestRunner.UnregisterCallbacks(s_TestCallbacks);
            }
            if (s_TestRunner != null)
            {
                UnityEngine.Object.DestroyImmediate(s_TestRunner);
            }
            s_TestRunner = null;
            s_TestCallbacks = null;
            s_TestRequestId = null;
        }

        private static string GetDirtySceneDescription()
        {
            var names = new StringBuilder();
            for (int index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
            {
                UnityEngine.SceneManagement.Scene scene =
                    UnityEngine.SceneManagement.SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded || !scene.isDirty)
                {
                    continue;
                }
                if (names.Length > 0)
                {
                    names.Append(", ");
                }
                names.Append(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
            }
            return names.ToString();
        }
        private static void WriteResponse(string id, bool succeeded, string body)
        {
            string status = succeeded ? "OK" : "ERROR";
            File.WriteAllText(
                ResponsePath,
                id + "|" + status + "\n" + body,
                new UTF8Encoding(false));
        }

        private sealed class TestCallbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun)
            {
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                string id = s_TestRequestId;
                TestRunnerApi.SaveResultToFile(result, TestResultsPath);
                string body = "total=" + (result.PassCount + result.FailCount + result.SkipCount) +
                              ", passed=" + result.PassCount +
                              ", failed=" + result.FailCount +
                              ", skipped=" + result.SkipCount +
                              ", xml=" + TestResultsPath;
                bool success = result.FailCount == 0 && result.PassCount > 0;
                EditorApplication.delayCall += () =>
                {
                    ReleaseTests();
                    WriteResponse(id, success, body);
                };
            }

            public void TestStarted(ITestAdaptor test)
            {
            }

            public void TestFinished(ITestResultAdaptor result)
            {
            }
        }
    }
}
