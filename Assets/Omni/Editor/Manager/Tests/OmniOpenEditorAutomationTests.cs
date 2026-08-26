using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// ファイル要求で起動した EditMode テストが、アセンブリ再読み込み後にも
    /// 元の応答要求 ID を失わないことを固定する回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniOpenEditorAutomationTests
    {
        private Type m_AutomationType;
        private MethodInfo m_GetActiveTestRequestId;
        private MethodInfo m_SetActiveTestRequestId;
        private MethodInfo m_ClearActiveTestRequestId;
        private MethodInfo m_TryBuildTestResultResponse;
        private MethodInfo m_GetProfilerCapturePath;
        private MethodInfo m_GetPerformanceBenchmarkSceneName;
        private FieldInfo m_ActiveTestRequestId;
        private string m_OriginalRequestId;

        [SetUp]
        public void SetUp()
        {
            m_AutomationType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("OmniOpenEditorAutomation", false))
                .FirstOrDefault(type => type != null);
            Assert.IsNotNull(m_AutomationType, "OmniOpenEditorAutomation を読み込めません。");

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            m_GetActiveTestRequestId = m_AutomationType.GetMethod(
                "GetActiveTestRequestId", flags);
            m_SetActiveTestRequestId = m_AutomationType.GetMethod(
                "SetActiveTestRequestId", flags);
            m_ClearActiveTestRequestId = m_AutomationType.GetMethod(
                "ClearActiveTestRequestId", flags);
            m_TryBuildTestResultResponse = m_AutomationType.GetMethod(
                "TryBuildTestResultResponse", flags);
            m_GetProfilerCapturePath = m_AutomationType.GetMethod(
                "GetProfilerCapturePath", flags);
            m_GetPerformanceBenchmarkSceneName = m_AutomationType.GetMethod(
                "GetPerformanceBenchmarkSceneName", flags);
            m_ActiveTestRequestId = m_AutomationType.GetField(
                "s_ActiveTestRequestId", flags);

            Assert.IsNotNull(m_GetActiveTestRequestId);
            Assert.IsNotNull(m_SetActiveTestRequestId);
            Assert.IsNotNull(m_ClearActiveTestRequestId);
            Assert.IsNotNull(m_TryBuildTestResultResponse);
            Assert.IsNotNull(m_GetProfilerCapturePath);
            Assert.IsNotNull(m_GetPerformanceBenchmarkSceneName);
            Assert.IsNotNull(m_ActiveTestRequestId);
            m_OriginalRequestId = ReadActiveTestRequestId();
        }

        [TearDown]
        public void TearDown()
        {
            if (string.IsNullOrEmpty(m_OriginalRequestId))
            {
                m_ClearActiveTestRequestId?.Invoke(null, null);
            }
            else
            {
                m_SetActiveTestRequestId?.Invoke(null, new object[] { m_OriginalRequestId });
            }
        }

        /// <summary>
        /// domain reload により静的キャッシュだけが消えても、SessionState の要求 ID を
        /// 応答時に復元するため、PowerShell 側の待機対象と一致し続けます。
        /// </summary>
        [Test]
        public void ActiveTestRequestId_AfterStaticCacheReset_RestoresPersistedRequestId()
        {
            const string requestId = "omni-open-editor-domain-reload-regression";
            m_SetActiveTestRequestId.Invoke(null, new object[] { requestId });

            // Unity の domain reload を、静的フィールドが初期値へ戻った状態として再現します。
            m_ActiveTestRequestId.SetValue(null, null);

            Assert.AreEqual(requestId, ReadActiveTestRequestId());
        }

        /// <summary>
        /// 応答を書いた後に一時IDを消し、後続の自動化要求を過去の実行として拒否しないことを固定します。
        /// </summary>
        [Test]
        public void ClearedActiveTestRequestId_AfterStaticCacheReset_DoesNotRestoreStaleRequestId()
        {
            m_SetActiveTestRequestId.Invoke(
                null, new object[] { "omni-open-editor-cleanup-regression" });
            m_ClearActiveTestRequestId.Invoke(null, null);

            // 完了直後にdomain reloadが起きても、削除済みのIDは戻りません。
            m_ActiveTestRequestId.SetValue(null, null);

            Assert.That(ReadActiveTestRequestId(), Is.Empty);
        }
        /// <summary>
        /// callback が消えた後でも、完全に書かれた NUnit XML の集計値から
        /// PowerShell 応答を再構成できることを固定します。
        /// </summary>
        [Test]
        public void CompletedTestResultsXml_BuildsSuccessfulFallbackResponse()
        {
            const string xml =
                "<test-run result=\"Passed\" passed=\"19\" failed=\"0\" " +
                "skipped=\"0\" inconclusive=\"0\" duration=\"1.25\" />";
            object[] arguments = { xml, false, null };

            bool parsed = (bool)m_TryBuildTestResultResponse.Invoke(null, arguments);

            Assert.That(parsed, Is.True);
            Assert.That((bool)arguments[1], Is.True);
            Assert.That((string)arguments[2], Does.Contain("passed=19, failed=0"));
            Assert.That((string)arguments[2], Does.Contain("duration=1.250s"));
        }

        /// <summary>
        /// Profiler出力コマンドは、引数なしと空パスを.dataの指定漏れとして明確に拒否します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_WithoutPath_ThrowsClearArgumentException()
        {
            {
                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => m_GetProfilerCapturePath.Invoke(null, new object[] { "export-profiler" }));

                Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
                Assert.That(exception.InnerException.Message, Does.Contain("絶対パス"));
            }

            {
                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => m_GetProfilerCapturePath.Invoke(null, new object[] { "export-profiler:" }));

                Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
                Assert.That(exception.InnerException.Message, Does.Contain("絶対パス"));
            }
        }

        /// <summary>
        /// 既存ファイルを読み込む前に、Unity Profiler以外の拡張子を拒否します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_NonDataPath_ThrowsClearArgumentException()
        {
            string capturePath = Path.Combine(
                @"G:\", Guid.NewGuid().ToString("N") + ".txt");
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetProfilerCapturePath.Invoke(
                    null, new object[] { "export-profiler:" + capturePath }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(exception.InnerException.Message, Does.Contain("Unity Profiler"));
        }

        /// <summary>
        /// Windowsドライブ指定の.dataを文字列分割で壊さず、存在しない場合は元の絶対パスを
        /// エラー詳細として返します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_NonexistentAbsolutePath_PreservesWindowsDrivePath()
        {
            string capturePath = Path.Combine(
                @"G:\", Guid.NewGuid().ToString("N") + ".data");
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetProfilerCapturePath.Invoke(
                    null, new object[] { "export-profiler:" + capturePath }));

            Assert.That(exception.InnerException, Is.TypeOf<FileNotFoundException>());
            var missing = (FileNotFoundException)exception.InnerException;
            Assert.That(missing.FileName, Is.EqualTo(capturePath));
        }

        /// <summary>
        /// 性能計測PlayerのIPCは、Build Settingsに依存しない許可済みのシーン名だけをBuilderへ渡します。
        /// </summary>
        [TestCase("build-performance:Galaxy", "Galaxy")]
        [TestCase("build-performance:Scale", "Scale")]
        public void PerformanceBenchmarkCommand_AllowedScene_ReturnsCanonicalSceneName(
            string command,
            string expectedSceneName)
        {
            string sceneName = (string)m_GetPerformanceBenchmarkSceneName.Invoke(
                null, new object[] { command });

            Assert.That(sceneName, Is.EqualTo(expectedSceneName));
        }

        /// <summary>
        /// 引数なし、空、未知名、大小文字違いをビルド開始前に明確に拒否します。
        /// </summary>
        [TestCase("")]
        [TestCase("build-performance")]
        [TestCase("build-performance:")]
        [TestCase("build-performance:Unknown")]
        [TestCase("build-performance:galaxy")]
        public void PerformanceBenchmarkCommand_InvalidScene_ThrowsClearArgumentException(
            string command)
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetPerformanceBenchmarkSceneName.Invoke(null, new object[] { command }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(exception.InnerException.Message, Does.Contain("GalaxyまたはScale"));
        }

        private string ReadActiveTestRequestId()
        {
            return (string)m_GetActiveTestRequestId.Invoke(null, null);
        }
    }
}
