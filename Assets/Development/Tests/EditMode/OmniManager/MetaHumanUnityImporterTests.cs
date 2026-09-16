using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>MetaHumanの高コストな同期インポートがEditor起動時に自動実行されないことを検証します。</summary>
    [TestFixture]
    public sealed class MetaHumanUnityImporterTests
    {
        /// <summary>
        /// 月側Quality Gate後にEditor自動化から明示実行する契約を固定し、
        /// domain reload直後のFBX同期インポート再発を防ぎます。
        /// </summary>
        [Test]
        public void ImporterType_DoesNotRegisterAutomaticInitialization()
        {
            Type importerType = Type.GetType(
                "MetaHumanUnityImporter, Assembly-CSharp-Editor",
                throwOnError: true);

            bool hasInitializeOnLoad = importerType
                .GetCustomAttributes(typeof(InitializeOnLoadAttribute), inherit: false)
                .Any();

            Assert.That(hasInitializeOnLoad, Is.False);
            Assert.That(importerType.TypeInitializer, Is.Null);
        }
    }
}
