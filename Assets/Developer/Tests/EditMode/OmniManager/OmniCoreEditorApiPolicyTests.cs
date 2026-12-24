using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Asset Store は、Unity Editor の非公開 API をリフレクションで使うことを認めません（提出ガイドライン 2.5.g）。
    /// 配布する Core の C# 全部（<c>~</c> で終わるフォルダーの変換器の写しも含む）を調べ、リフレクションの入口が増えたら失敗します。
    /// </summary>
    public sealed class OmniCoreEditorApiPolicyTests
    {
        private static readonly Regex s_Entry = new Regex(
            @"BindingFlags\.NonPublic|\bType\.GetType\(|\.GetType\(""|UnsafeAccessor|IgnoresAccessChecksTo|\bAccessTools\b",
            RegexOptions.CultureInvariant);

        // 値は、許す理由です。使わなくなったファイルは、ここからも消します。
        private static readonly Dictionary<string, string> s_Allowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Converter/RadialVfxImportHook.cs", "未対応: VFX の写しの方式へ替えたら消す" },
            { "Converter/VfxGraphReader.cs", "未対応: VFX の写しの方式へ替えたら消す" },
            { "Editor/Manager/NativeDraw/Grass/GrassCompiledSourceEvidence.cs", "Omni が作った型だけを見る" },
            { "Editor/Manager/NativeDraw/Grass/GrassLoadedReferenceCheck.cs", "Omni が作った型だけを見る" },
            { "Editor/Manager/OmniWaterSurfaceConverter.cs", "他社製の公開の型の有無を見る" },
            { "Editor/OmniRadialObserverMenu.cs", "Cinemachine の公開の型の有無を見る" },
        };

        // 版別の一式と、その元の写しは、一式を作り直すと消えます。
        private static readonly Regex s_StaleCopy = new Regex(
            @"\A(?:VersionedUrp~/Converter/[^/]+|Editor/VersionedConversion/ConverterSources~(?:/[^/]+)?)/Graph/OmniShaderGraphLegacyUpgrader\.cs\z",
            RegexOptions.CultureInvariant);

        [Test]
        public void Core_DoesNotAddReflectionIntoEditorInternals()
        {
            string root = Path.GetFullPath(OmniProductPaths.AbsoluteRoot);
            string[] files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).ToArray();
            Assert.That(files.Length, Is.GreaterThan(100), "前提: Core のソースが読める");

            string[] found = files.Where(file => s_Entry.IsMatch(File.ReadAllText(file)))
                .Select(file => file.Substring(root.Length + 1).Replace('\\', '/'))
                .Where(path => !s_StaleCopy.IsMatch(path))
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();

            Assert.That(found.Except(s_Allowed.Keys), Is.Empty, "リフレクションが増えています。公開 API に替えてください。");
            Assert.That(s_Allowed.Keys.Except(found), Is.Empty, "もう使っていないファイルです。許可の一覧から消してください。");
        }

        [TestCase("typeof(SceneView).GetField(\"m_Position\", BindingFlags.Instance | BindingFlags.NonPublic)", true)]
        [TestCase("assembly.GetType(\"UnityEditor.VFX.VFXGraph\")", true)]
        [TestCase("Type.GetType(name, false)", true)]
        [TestCase("value.GetType().Name", false)]
        public void Entry_RecognizesReflection(string code, bool expected)
        {
            Assert.That(s_Entry.IsMatch(code), Is.EqualTo(expected));
        }
    }
}
