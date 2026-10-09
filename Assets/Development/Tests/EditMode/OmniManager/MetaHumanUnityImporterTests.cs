using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Callbacks;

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

            // 型初期化子の有無は見ない。static readonlyのフィールド初期化子があるだけで生成されるが、型が最初に使われるまで
            // 実行されず、Editor起動時の自動実行にはならない（自動実行を起こすのはInitializeOnLoad系の属性）。
            bool hasAutomaticMethod = importerType
                .GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public |
                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(method =>
                    method.IsDefined(typeof(InitializeOnLoadMethodAttribute), false) ||
                    method.IsDefined(typeof(DidReloadScripts), false));

            Assert.That(hasInitializeOnLoad, Is.False);
            Assert.That(hasAutomaticMethod, Is.False);
        }
    }
}
