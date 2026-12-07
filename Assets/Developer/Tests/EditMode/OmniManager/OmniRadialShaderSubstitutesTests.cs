using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換できないShaderの代わりのShaderを、登録表から1つに決める規則を、実際のShaderで検証します。
    /// </summary>
    public sealed class OmniRadialShaderSubstitutesTests
    {
        private const string TextShaderPath =
            "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Shaders/3DText.shader";
        private const string SubstitutePath =
            "Assets/Developer/Verification/UrpPackageSamples/Samples3DTextRadialSource.shader";
        private const string DebugLinesPath = "Assets/Developer/Verification/Core/Shaders/DebugLines.shader";
        private const string NoPropertiesPath = "Assets/Developer/Verification/Core/Fixtures/Shaders/Tests/UnsupportedUrpForward.shader";

        [Test]
        public void Select()
        {
            Shader text = AssetDatabase.LoadAssetAtPath<Shader>(TextShaderPath);
            Shader substitute = AssetDatabase.LoadAssetAtPath<Shader>(SubstitutePath);
            Shader debugLines = AssetDatabase.LoadAssetAtPath<Shader>(DebugLinesPath);
            Assert.That(text, Is.Not.Null, TextShaderPath);
            Assert.That(substitute, Is.Not.Null, SubstitutePath);
            Assert.That(debugLines, Is.Not.Null, DebugLinesPath);
            Shader noProperties = AssetDatabase.LoadAssetAtPath<Shader>(NoPropertiesPath);
            Assert.That(noProperties, Is.Not.Null, NoPropertiesPath);
            {
                //登録が無ければ使わず、理由も無い
                Assert.That(OmniRadialShaderSubstitutes.Select(text, new List<(Shader, string)>(), out _, out string reason), Is.False);
                Assert.That(reason, Is.Empty);
            }
            {
                //同じPropertyを宣言する代わりのShaderなら、それを使う（2つの表が同じ組を持ってもよい）
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (substitute, "A"), (substitute, "B") }, out Shader selected, out _), Is.True);
                Assert.That(selected, Is.SameAs(substitute));
            }
            {
                //表どうしが別の代わりを指すときは使わない
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (substitute, "A"), (debugLines, "B") }, out _, out string reason), Is.False);
                Assert.That(reason, Does.Contain("disagree"));
            }
            {
                //元のPropertyを宣言しない代わりは使わない
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (noProperties, "A") }, out _, out string reason), Is.False);
                Assert.That(reason, Does.Contain("_MainTex"));
            }
            {
                //Hidden/の代わりは生成されないので使わない（DebugLinesはHidden/）
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (debugLines, "A") }, out _, out string hidden), Is.False);
                Assert.That(hidden, Does.Contain("Hidden/"));
            }
            {
                //代わりが空、または元のShader自身なら使わない
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (null, "A") }, out _, out string missing), Is.False);
                Assert.That(missing, Is.Not.Empty);
                Assert.That(OmniRadialShaderSubstitutes.Select(text,
                    new List<(Shader, string)> { (text, "A") }, out _, out string self), Is.False);
                Assert.That(self, Is.Not.Empty);
            }
        }

        [Test]
        public void TryGetSubstitute()
        {
            //開発環境の登録表から、Samplesの3DTextの代わりが見つかる
            Shader text = AssetDatabase.LoadAssetAtPath<Shader>(TextShaderPath);
            Assert.That(OmniRadialShaderSubstitutes.TryGetSubstitute(text, out Shader substitute, out string reason), Is.True, reason);
            Assert.That(AssetDatabase.GetAssetPath(substitute), Is.EqualTo(SubstitutePath));
        }
    }
}
