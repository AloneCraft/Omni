using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 標準URP Shaderの対数版は、利用者の環境で対数への切替の準備と同じ生成で用意します（同梱はしません）。
    /// テストが対数版を必要とするとき、この入口で生成して取得します。
    /// </summary>
    internal static class RadialTestShaders
    {
        /// <summary>URP package内の相対パス（例: <c>Shaders/Lit.shader</c>）の対数版を生成して返します。</summary>
        internal static Shader Load(string urpRelativePath)
        {
            Shader shader = OmniStandardUrpSources.EnsureGenerated(urpRelativePath, out string reason);
            Assert.That(shader, Is.Not.Null, "Radial shader generation failed: " + reason);
            return shader;
        }

        /// <summary>対数版を生成して、その資産パスを返します。</summary>
        internal static string Path(string urpRelativePath)
        {
            return AssetDatabase.GetAssetPath(Load(urpRelativePath));
        }

        /// <summary>対数版のpass fileの生成先（HLSL）を、生成してから返します。</summary>
        internal static string HlslPath(string urpRelativePath)
        {
            Load("Shaders/Lit.shader");
            return OmniStandardUrpSources.GetGeneratedHlslPath(urpRelativePath);
        }
    }
}
