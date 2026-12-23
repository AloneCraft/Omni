using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Process = System.Diagnostics.Process;

namespace Omni.Editor.Manager.Tests
{
    // Only the disposable worker opens the scene, changes URP settings and exits.
    internal static class LargeWorldStudyJob
    {
        const string Worker = "TestResults/D32Lab/LW";
        const string Jobs = Worker + "/TestResults/LargeWorldJobs/";
        const string Results = "TestResults/LargeWorldProduct/";
        const string Tests = "Assets/Developer/Tests/EditMode/OmniManager/";
        const string Session = "Omni.LargeWorld.Worker.";
        static readonly string[] Labels = { "すき間 E25・05・01", "到達距離 E25", "統計 E25", "統計 E05", "統計 E01" };
        static Process process;
        static string folder, message;
        static int selection;
        static double nextPoll;
        static bool stopping;
        internal static int Revision { get; private set; }

        [InitializeOnLoadMethod]
        static void Reconnect()
        {
            int pid = SessionState.GetInt(Session + "pid",0);
            if (pid == 0 || process != null) return;
            folder = SessionState.GetString(Session + "path","");
            try
            {
                var candidate = Process.GetProcessById(pid);
                if (candidate.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) != SessionState.GetString(Session + "start",""))
                {
                    candidate.Dispose();
                    throw new InvalidOperationException("PID が再利用されました。");
                }
                process = candidate;
                stopping = File.Exists(folder + "/stop");
                message = stopping ? "停止要求済み（終了待ち）" : "測定に再接続しました";
                EditorApplication.update += Poll;
            }
            catch (Exception e)
            {
                SessionState.EraseInt(Session + "pid");
                message = "終了状態を確認できないため未取込  " + folder + "  " + e.Message;
            }
        }

        [Serializable]
        sealed class Resource
        {
            public string id, mode = "X";
            public Resource(string name) => id = name;
        }

        [Serializable]
        sealed class Spec
        {
            public string policyVersion = "1", agent = "omni-largeworld", application = "Unity",
                operation = "test", classification = "A", method = "cli";
            public string executable = EditorApplication.applicationPath, workingDirectory = Path.GetFullPath(Worker);
            public string[] arguments;
            public Resource[] resources;
            public int runTimeoutSeconds = 1200, waitTimeoutSeconds = 60;
            public bool memoryPressureCancel = true, requiresUserInput = false, mayActivateWindow = false;
        }

        public static void VerifyWorker()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch only");
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args,"-verifyWorkerResult");
            if (index < 0)
            {
                Debug.Log("Prepared LargeWorld worker " + Prepare(0,true));
                return;
            }
            if (!Guid.TryParseExact(args[index+1],"N",out _)) throw new ArgumentException("Invalid job ID");
            string id = Publish(Path.GetFullPath(Jobs + args[index+1]));
            Debug.Log("Published LargeWorld worker " + id);
            H2PlateWindow.VerifyOverview();
        }

        static string Prepare(int kind, bool brg)
        {
            void Match(string path, string original = null)
            {
                if (!File.ReadAllBytes(original ?? path).SequenceEqual(File.ReadAllBytes(Worker + "/" + path)))
                    throw new InvalidDataException("隔離プロジェクトの更新が必要です  " + path);
            }
            Match("ProjectSettings/ProjectVersion.txt");
            Match("Assets/Developer/H2Probe/LargeWorld.unity");
            Match("Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl");
            Match("Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Build.cs");
            foreach (string name in new[] { "LargeWorldProductStudy", "LargeWorldPhaseStudy", "H2SceneSetup", "H2BrgProbe", "DepthBoundaryProbe" })
                Match(Tests + name + ".cs");
            foreach (string name in new[] { "DepthDistribution", "DepthErrorMetric", "DepthPhaseSummary" })
                Match(Tests + name + ".cs", "Assets/Developer/Verification/Core/Runtime/" + name + ".cs");
            string id = Guid.NewGuid().ToString("N");
            string path = Path.GetFullPath(Jobs + id);
            Directory.CreateDirectory(path);
            var spec = new Spec();
            string worker = spec.workingDirectory;
            spec.resources = new[] { new Resource("workspace:" + worker),
                new Resource("build-dir:" + Path.Combine(worker,"Library")), new Resource("gpu:primary") };
            var args = new List<string> { "-batchmode", "-force-d3d12", "-projectPath", worker,
                "-executeMethod", typeof(LargeWorldProductStudy).FullName + ".Run",
                "-logFile", Path.Combine(path, "worker.log"), "-job-worker-count","1",
                "-productSix", "-productLayers", "-shadercompiler-process-count","1",
                "-disableManagedDebugger", "-gc-job-worker-count","1","-force-gfx-direct",
                "-desired-worker-count","0","-standby-worker-count","0",
                "-idle-worker-shutdown-delay-ms","1000","-disable-audio","-lwJob",id };
            if (brg) args.Add("-productBrg");
            if (kind == 1) args.Add("-productReach");
            if (kind >= 2) args.Add("-productPhase");
            if (kind == 3) args.Add("-productE05");
            if (kind == 4) args.Add("-productE01");
            spec.arguments = args.ToArray();
            File.WriteAllText(path + "/job.json", JsonUtility.ToJson(spec,true));
            return path;
        }

        static string Publish(string path)
        {
            if (File.Exists(path + "/stop") || File.Exists(path + "/cancelled.txt") ||
                !File.Exists(path + "/completed.txt") || !File.Exists(path + "/device.txt") ||
                !File.Exists(path + "/formats.csv") ||
                !new[] { "scan.csv","distance.csv","phase-scan.csv" }.Any(f => File.Exists(path + "/" + f)))
                throw new InvalidDataException("未完了の測定は取り込めません  " + path);
            string id = File.GetLastWriteTimeUtc(path + "/completed.txt").ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture);
            Directory.CreateDirectory(Results);
            File.WriteAllText(path + "/source-project.txt",Worker);
            Directory.Move(path, Path.GetFullPath(Results + id));
            return id;
        }

        static void Start(bool brg)
        {
            string broker = Environment.GetEnvironmentVariable("BGO_EXE");
            if (!File.Exists(broker) || !Path.IsPathRooted(broker) || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BGO_STATE")))
                throw new InvalidOperationException("隔離測定には BGO_EXE（BackgroundOps.exe の絶対パス）と BGO_STATE が必要です。");
            folder = Prepare(selection,brg);
            var info = new System.Diagnostics.ProcessStartInfo(broker, "run --spec \"" + folder + "/job.json\"")
                { UseShellExecute = false, CreateNoWindow = true };
            info.EnvironmentVariables["BEE_BUILD_THREADS"] = "3";
            info.EnvironmentVariables["DOTNET_PROCESSOR_COUNT"] = "2";
            info.EnvironmentVariables["UNITY_MCP_DISABLE_BATCH"] = "1";
            process = Process.Start(info) ?? throw new InvalidOperationException("測定プロセスを開始できません。");
            EditorApplication.update += Poll;
            stopping = false;
            message = "隔離プロジェクトの起動待ち";
            SessionState.SetString(Session + "path",folder);
            SessionState.SetString(Session + "start",process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            SessionState.SetInt(Session + "pid",process.Id);
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            nextPoll = EditorApplication.timeSinceStartup + .5;
            if (!process.HasExited)
            {
                try
                {
                    if (!stopping && File.Exists(folder + "/progress.txt"))
                        message = "測定中  " + File.ReadAllText(folder + "/progress.txt");
                }
                catch (IOException) { /* The worker replaces progress at each mode boundary. */ }
                return;
            }
            EditorApplication.update -= Poll;
            try
            {
                if (process.ExitCode != 0) message = $"測定失敗（終了コード {process.ExitCode}）  {folder}";
                else if (stopping || File.Exists(folder + "/cancelled.txt")) message = "測定停止  " + folder;
                else { message = "測定完了  " + Publish(folder); Revision++; }
            }
            catch (Exception e) { message = "取込失敗  " + e.Message; }
            finally { SessionState.EraseInt(Session + "pid"); process.Dispose(); process = null; }
        }

        internal static void Draw(ref bool brg)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("隔離測定",GUILayout.Width(62));
                using (new EditorGUI.DisabledScope(process != null))
                {
                    selection = EditorGUILayout.Popup(selection,Labels,GUILayout.Width(160));
                    brg = EditorGUILayout.Popup(brg ? 1 : 0,new[] { "Renderer","製品 BRG" },GUILayout.Width(110)) == 1;
                }
                try
                {
                    if (process == null)
                    {
                        if (GUILayout.Button("再測定",GUILayout.Width(80))) Start(brg);
                    }
                    else if (!stopping && GUILayout.Button("測定停止",GUILayout.Width(80)))
                    {
                        File.WriteAllText(folder + "/stop",DateTime.UtcNow.ToString("O"));
                        stopping = true;
                        message = "停止要求済み（終了待ち）";
                    }
                }
                catch (Exception e) { message = e.Message; }
                GUILayout.Label(message ?? "保存済みシーンの6方式を測定",EditorStyles.wordWrappedMiniLabel);
            }
        }
    }
}
