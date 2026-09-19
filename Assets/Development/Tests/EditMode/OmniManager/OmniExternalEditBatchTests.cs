using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>外部編集バッチのtoken所有権とロック解放境界を検証します。</summary>
    [TestFixture]
    public sealed class OmniExternalEditBatchTests
    {
        private Type m_BatchType;
        private MethodInfo m_TryBegin;
        private MethodInfo m_TryRelease;
        private MethodInfo m_ReleaseForEditorQuit;
        private MethodInfo m_RecoverAfterEditorLoad;
        private MethodInfo m_IsValidToken;
        private FieldInfo m_StatePath;

        [SetUp]
        public void SetUp()
        {
            m_BatchType=Type.GetType("OmniExternalEditBatch, Assembly-CSharp-Editor",false);
            Assert.That(m_BatchType,Is.Not.Null);
            const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
            m_TryBegin=m_BatchType.GetMethod("TryBegin",flags);
            m_TryRelease=m_BatchType.GetMethod("TryRelease",flags);
            m_ReleaseForEditorQuit=m_BatchType.GetMethod("ReleaseForEditorQuit",flags);
            m_RecoverAfterEditorLoad=m_BatchType.GetMethod("RecoverAfterEditorLoad",flags);
            m_IsValidToken=m_BatchType.GetMethod("IsValidToken",flags);
            m_StatePath=m_BatchType.GetField("StatePath",flags);
            Assert.That(m_TryBegin,Is.Not.Null);
            Assert.That(m_TryRelease,Is.Not.Null);
            Assert.That(m_ReleaseForEditorQuit,Is.Not.Null);
            Assert.That(m_RecoverAfterEditorLoad,Is.Not.Null);
            Assert.That(m_IsValidToken,Is.Not.Null);
            Assert.That(m_StatePath,Is.Not.Null);
            m_ReleaseForEditorQuit.Invoke(null,null);
        }

        [TearDown]
        public void TearDown()
        {
            m_ReleaseForEditorQuit?.Invoke(null,null);
        }

        [TestCase("0123456789abcdef0123456789abcdef",true)]
        [TestCase("0123456789ABCDEF0123456789ABCDEF",false)]
        [TestCase("0123456789abcdef",false)]
        [TestCase("",false)]
        [TestCase(null,false)]
        public void TokenValidation_AcceptsOnlyExactLowercaseGuidN(string token,bool expected)
        {
            bool actual=(bool)m_IsValidToken.Invoke(null,new object[] { token });
            Assert.That(actual,Is.EqualTo(expected));
        }

        [Test]
        public void BeginAndRelease_RefreshesExactlyOnceAndRejectsDuplicateOwner()
        {
            object[] beginArguments={ null,null };
            bool began=(bool)m_TryBegin.Invoke(null,beginArguments);
            Assert.That(began,Is.True,(string)beginArguments[1]);
            string token=(string)beginArguments[0];
            Assert.That(token,Has.Length.EqualTo(32));

            object[] duplicateArguments={ null,null };
            bool duplicate=(bool)m_TryBegin.Invoke(null,duplicateArguments);
            Assert.That(duplicate,Is.False);
            Assert.That((string)duplicateArguments[1],Does.Contain("already active"));

            int refreshCount=0;
            object[] releaseArguments=
            {
                token,
                false,
                (Action)(()=>refreshCount++),
                null,
            };
            bool released=(bool)m_TryRelease.Invoke(null,releaseArguments);
            Assert.That(released,Is.True,(string)releaseArguments[3]);
            Assert.That(refreshCount,Is.EqualTo(1));
        }

        [Test]
        public void RecoverAfterEditorLoad_RemovesDifferentProcessStaleState()
        {
            string statePath=(string)m_StatePath.GetValue(null);
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            File.WriteAllText(
                statePath,
                "{\"token\":\"0123456789abcdef0123456789abcdef\"," +
                "\"processId\":-1,\"processStartUtcTicks\":0," +
                "\"startedUtcTicks\":0,\"autoRefreshHeld\":true}");

            string result=(string)m_RecoverAfterEditorLoad.Invoke(null,null);
            Assert.That(result,Does.Contain("Removed stale external edit batch"));
            Assert.That(File.Exists(statePath),Is.False);

            object[] beginArguments={ null,null };
            Assert.That((bool)m_TryBegin.Invoke(null,beginArguments),Is.True);
            object[] releaseArguments=
            {
                (string)beginArguments[0],
                true,
                (Action)(()=>{}),
                null,
            };
            Assert.That((bool)m_TryRelease.Invoke(null,releaseArguments),Is.True);
        }

        [Test]
        public void WrongToken_DoesNotInvokeRefreshOrReleaseOwner()
        {
            object[] beginArguments={ null,null };
            Assert.That((bool)m_TryBegin.Invoke(null,beginArguments),Is.True);
            string token=(string)beginArguments[0];
            int refreshCount=0;

            object[] wrongArguments=
            {
                "ffffffffffffffffffffffffffffffff",
                false,
                (Action)(()=>refreshCount++),
                null,
            };
            Assert.That((bool)m_TryRelease.Invoke(null,wrongArguments),Is.False);
            Assert.That(refreshCount,Is.Zero);

            object[] ownerArguments={ token,true,(Action)(()=>refreshCount++),null };
            Assert.That((bool)m_TryRelease.Invoke(null,ownerArguments),Is.True);
            Assert.That(refreshCount,Is.EqualTo(1));
        }
    }
}
