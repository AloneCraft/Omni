using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class OmniOpenEditorAutomationPendingRefreshTests
    {
        private Type m_AutomationType;
        private MethodInfo m_IsPendingRefreshDiagnosticCommand;
        private MethodInfo m_HasPendingRefreshTimedOut;

        [SetUp]
        public void SetUp()
        {
            m_AutomationType = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Select(assembly => assembly.GetType("OmniOpenEditorAutomation", false))
                .FirstOrDefault(type => type != null);
            Assert.That(m_AutomationType, Is.Not.Null);

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            m_IsPendingRefreshDiagnosticCommand = m_AutomationType.GetMethod(
                "IsPendingRefreshDiagnosticCommand",
                flags);
            m_HasPendingRefreshTimedOut = m_AutomationType.GetMethod(
                "HasPendingRefreshTimedOut",
                flags);

            Assert.That(m_IsPendingRefreshDiagnosticCommand, Is.Not.Null);
            Assert.That(m_HasPendingRefreshTimedOut, Is.Not.Null);
        }

        [TestCase("editor-state", true)]
        [TestCase("observation-preconditions", true)]
        [TestCase("observation-preconditions:Assets/A.unity|require-foreground", true)]
        [TestCase("observation-preconditionsX", false)]
        [TestCase("refresh", false)]
        [TestCase("capture-lighting-terminal-shadow-isolation", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void PendingRefreshDiagnosticCommand_OnlyAllowsReadOnlyEditorState(
            string command,
            bool expected)
        {
            bool actual = (bool)m_IsPendingRefreshDiagnosticCommand.Invoke(
                null,
                new object[] { command });

            Assert.That(actual, Is.EqualTo(expected));
        }

        [TestCase(0d, false)]
        [TestCase(179.999d, false)]
        [TestCase(180d, true)]
        [TestCase(900d, true)]
        public void PendingRefreshTimeout_ReleasesOnlyAfterDeadline(
            double elapsedSeconds,
            bool expected)
        {
            bool actual = (bool)m_HasPendingRefreshTimedOut.Invoke(
                null,
                new object[] { elapsedSeconds });

            Assert.That(actual, Is.EqualTo(expected));
        }
    }
}
