using System;
using System.IO;
using System.Text;
using Omni.Editor.Diagnostics;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

/// <summary>
/// 既に開いているUnity Editorへ、プロジェクト内ファイル経由で限定コマンドを渡します。
/// </summary>
[InitializeOnLoad]
public static class OmniOpenEditorAutomation
{
    private static readonly string DirectoryPath;
    private static readonly string RequestPath;
    private static readonly string ResponsePath;
    private static double s_NextPoll;
    private static string s_ActiveTestRequestId;
    private static TestRunnerApi s_TestRunnerApi;
    private static EditModeTestCallbacks s_TestCallbacks;

    static OmniOpenEditorAutomation()
    {
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        DirectoryPath = Path.Combine(projectRoot, "Temp", "OmniOpenEditorAutomation");
        RequestPath = Path.Combine(DirectoryPath, "request.txt");
        ResponsePath = Path.Combine(DirectoryPath, "response.txt");
        Directory.CreateDirectory(DirectoryPath);
        EditorApplication.update += Poll;
    }

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < s_NextPoll)
        {
            return;
        }

        s_NextPoll = EditorApplication.timeSinceStartup + 0.25;
        if (!File.Exists(RequestPath) || EditorApplication.isCompiling ||
            EditorApplication.isUpdating)
        {
            return;
        }

        string request;
        try
        {
            request = File.ReadAllText(RequestPath, Encoding.UTF8).Trim();
            File.Delete(RequestPath);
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
            if (command == "run-editmode-tests")
            {
                StartEditModeTests(id);
                return;
            }

            if (command.StartsWith("verify-sceneview", StringComparison.Ordinal))
            {
                StartSceneViewVerification(id, command);
                return;
            }

            string result = command switch
            {
                "refresh" => Refresh(),
                "migrate-logical-transform" => OmniLogicalTransformMigration.Run(),
                "generate-radial-shaders" => GenerateRadialShaders(),
                "check-generated-shader-errors" => CheckGeneratedShaderErrors(),
                _ => throw new InvalidOperationException($"Unknown command: {command}"),
            };
            WriteResponse(id, true, result);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            WriteResponse(id, false, exception.ToString());
        }
    }

    private static string Refresh()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);
        return "AssetDatabase.Refresh completed.";
    }

    private static string GenerateRadialShaders()
    {
        (int generated, int skipped, System.Collections.Generic.List<string> failed) =
            OmniSrpShaderBatchGenerator.GenerateAll();
        if (failed.Count > 0)
        {
            throw new InvalidOperationException(
                $"Radial shader generation failed={failed.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, failed));
        }

        return $"Radial shaders: generated={generated}, skipped={skipped}, failed=0";
    }

    private static string CheckGeneratedShaderErrors()
    {
        System.Collections.Generic.List<OmniShaderErrorChecker.ShaderError> errors =
            OmniShaderErrorChecker.CollectErrors();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Generated shader compile errors={errors.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return "Generated shader compile errors=0";
    }

    /// <summary>
    /// 生きているScene Viewを駆動して、ナビゲーションの不変条件を検証します。
    /// 書式: verify-sceneview[:シナリオ名]（既定は all）。
    /// </summary>
    private static void StartSceneViewVerification(string requestId, string command)
    {
        string scenario = "all";
        int separator = command.IndexOf(':');
        if (separator >= 0 && separator + 1 < command.Length)
        {
            scenario = command.Substring(separator + 1).Trim();
        }

        OmniSceneViewVerification.Run(
            scenario, (succeeded, body) => WriteResponse(requestId, succeeded, body));
    }

    private static void StartEditModeTests(string requestId)
    {
        if (!string.IsNullOrEmpty(s_ActiveTestRequestId))
        {
            throw new InvalidOperationException(
                $"EditMode tests are already running for {s_ActiveTestRequestId}.");
        }

        s_ActiveTestRequestId = requestId;
        s_TestRunnerApi = ScriptableObject.CreateInstance<TestRunnerApi>();
        s_TestCallbacks = new EditModeTestCallbacks();
        s_TestRunnerApi.RegisterCallbacks(s_TestCallbacks);
        try
        {
            s_TestRunnerApi.Execute(new ExecutionSettings(new Filter
            {
                testMode = TestMode.EditMode,
                assemblyNames = new[] { "Omni.Manager.Tests" },
            }));
        }
        catch
        {
            ReleaseTestRunner();
            throw;
        }
    }

    private static void CompleteEditModeTests(
        ITestResultAdaptor result, string failureDetails)
    {
        string requestId = s_ActiveTestRequestId ?? "unknown";
        bool succeeded = result.FailCount == 0;
        string body =
            $"EditMode tests: passed={result.PassCount}, failed={result.FailCount}, " +
            $"skipped={result.SkipCount}, inconclusive={result.InconclusiveCount}, " +
            $"duration={result.Duration:F3}s";
        if (!string.IsNullOrWhiteSpace(failureDetails))
        {
            body += Environment.NewLine + failureDetails.TrimEnd();
        }

        ReleaseTestRunner();
        WriteResponse(requestId, succeeded, body);
    }

    private static void ReleaseTestRunner()
    {
        if (s_TestRunnerApi != null && s_TestCallbacks != null)
        {
            s_TestRunnerApi.UnregisterCallbacks(s_TestCallbacks);
        }

        if (s_TestRunnerApi != null)
        {
            UnityEngine.Object.DestroyImmediate(s_TestRunnerApi);
        }

        s_TestRunnerApi = null;
        s_TestCallbacks = null;
        s_ActiveTestRequestId = null;
    }

    private sealed class EditModeTestCallbacks : ICallbacks
    {
        private const int MaxReportedFailures = 25;
        private readonly StringBuilder m_Failures = new StringBuilder();
        private int m_ReportedFailures;

        public void RunStarted(ITestAdaptor testsToRun)
        {
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            string failures = m_Failures.ToString();
            EditorApplication.delayCall += () =>
                CompleteEditModeTests(result, failures);
        }

        public void TestStarted(ITestAdaptor test)
        {
        }

        public void TestFinished(ITestResultAdaptor result)
        {
            if (result.HasChildren || result.FailCount == 0 ||
                m_ReportedFailures >= MaxReportedFailures)
            {
                return;
            }

            m_ReportedFailures++;
            m_Failures.AppendLine($"FAIL {result.FullName}: {result.Message}");
            if (!string.IsNullOrWhiteSpace(result.StackTrace))
            {
                m_Failures.AppendLine(result.StackTrace);
            }
        }
    }

    private static void WriteResponse(string id, bool succeeded, string body)
    {
        string status = succeeded ? "OK" : "ERROR";
        File.WriteAllText(
            ResponsePath,
            $"{id}|{status}\n{body}",
            new UTF8Encoding(false));
    }
}
