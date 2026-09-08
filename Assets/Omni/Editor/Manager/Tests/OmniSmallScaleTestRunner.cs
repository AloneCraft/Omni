using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal.Filters;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Execution;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>開いているEditorで極小操作の検証要求を実行し、結果XMLをLogsへ保存します。</summary>
    [InitializeOnLoad]
    internal static class OmniSmallScaleTestRunner
    {
        private const string Request = "Temp/OmniSmallScaleTests.request";
        private static bool running;
        static OmniSmallScaleTestRunner() { EditorApplication.update += Poll; }

        private static void Poll()
        {
            if (running || EditorUtility.scriptCompilationFailed || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(Request)) return;
            string[] names;
            try { names = File.ReadAllText(Request).Trim().Split(';'); }
            catch (IOException) { return; } // 外部プロセスが書き終わるまで次updateへ送ります。
            File.Delete(Request);
            if (names.Length == 0 || names.Any(string.IsNullOrWhiteSpace)) return;
            running = true;
            var window = ScriptableObject.CreateInstance<MainThreadTestWindow>();
            window.titleContent = new GUIContent("Omni regression check");
            window.RunRequested = () => Run(names);
            window.ShowUtility(); window.Repaint();
        }

        private static void Run(string[] names)
        {
            Directory.CreateDirectory("Logs/SmallScaleNavigation");
            // TestRunnerApiはEditModeでも未保存シーンの保存・再読込を要求します。
            // この入口は通常の同期[Test]専用とし、現在のシーン構成に触れません。
            running = true;
            Scene previousScene = SceneManager.GetActiveScene();
            Scene scratchScene = default;
            try
            {
                scratchScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(scratchScene);
                var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
                var tree = runner.Load(typeof(OmniSmallScaleNavigationTests).Assembly,
                    new Dictionary<string, object> { { "NumberOfTestWorkers", 0 } });
                var filter = new OrFilter(names.Select(name => new FullNameFilter(name)).ToArray());
                var work = WorkItem.CreateWorkItem(tree, filter);
                work.InitializeContext(new TestExecutionContext
                {
                    Dispatcher = new MainThreadDispatcher(), IsSingleThreaded = true,
                });
                work.Execute();
                var result = work.Result;
                File.WriteAllText("Logs/SmallScaleNavigation/results.xml", result.ToXml(true).OuterXml);
                File.WriteAllText("Logs/SmallScaleNavigation/result.txt",
                    $"{DateTime.UtcNow:O} {result.ResultState} passed={result.PassCount} failed={result.FailCount} skipped={result.SkipCount}");
                var shortcuts = UnityEditor.ShortcutManagement.ShortcutManager.instance;
                File.WriteAllLines("Logs/SmallScaleNavigation/shortcuts.txt",
                    shortcuts.GetAvailableShortcutIds().Where(id => id.StartsWith("Omni/Editing/", StringComparison.Ordinal) ||
                        shortcuts.GetShortcutBinding(id).keyCombinationSequence.Any(key =>
                            key.keyCode >= UnityEngine.KeyCode.Keypad0 && key.keyCode <= UnityEngine.KeyCode.KeypadEquals))
                        .Select(id => id + " = " + string.Join(", ", shortcuts.GetShortcutBinding(id).keyCombinationSequence)));
                File.AppendAllText("Logs/SmallScaleNavigation/shortcuts.txt", "\nProfile: " + shortcuts.activeProfileId);
            }
            catch (Exception exception)
            {
                File.WriteAllText("Logs/SmallScaleNavigation/result.txt", exception.ToString());
                UnityEngine.Debug.LogException(exception);
            }
            finally
            {
                if (previousScene.IsValid()) SceneManager.SetActiveScene(previousScene);
                if (scratchScene.IsValid()) EditorSceneManager.CloseScene(scratchScene, true);
                running = false;
            }
        }

        private sealed class MainThreadDispatcher : IWorkItemDispatcher
        {
            public void Dispatch(WorkItem work) => work.Execute();
            public void CancelRun(bool force) { }
        }

        // Scene GUIを通る既存回帰は、本物のOnGUI内でなければGetControlIDを使えません。
        // 検証のために製品側へGUIガードやイベントの偽装を追加しないよう、実行窓を用意します。
        private sealed class MainThreadTestWindow : EditorWindow
        {
            internal Action RunRequested;
            private void OnGUI()
            {
                if (Event.current.type != EventType.Layout || RunRequested == null) return;
                var run = RunRequested; RunRequested = null;
                try { run(); } finally { Close(); }
            }
        }
    }
}
