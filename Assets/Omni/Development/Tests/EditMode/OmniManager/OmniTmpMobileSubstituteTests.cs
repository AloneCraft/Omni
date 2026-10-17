using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TextMeshPro/Mobile/Distance Field（Built-in 専用の ShaderLab）が、登録した URP 版の代わりの Shader を通して
    /// 対数レンダリングへ変換できることを固定します。元の Shader と Material は変えません。
    /// </summary>
    public sealed class OmniTmpMobileSubstituteTests
    {
        private const string SourcePath = "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader";
        private const string SubstitutePath = "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile-URP.shader";

        [Test]
        public void MobileDistanceField_HasARegisteredSubstituteThatDeclaresEveryProperty()
        {
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourcePath);
            Assert.That(source, Is.Not.Null, SourcePath);

            Assert.That(OmniRadialShaderSubstitutes.TryGetSubstitute(source, out Shader substitute, out string reason),
                Is.True, reason);
            Assert.That(AssetDatabase.GetAssetPath(substitute), Is.EqualTo(SubstitutePath));
            Assert.That(ShaderUtil.ShaderHasError(substitute), Is.False);
            Assert.That(OmniRadialShaderSubstitutes.TryMatchProperties(source, substitute, out string mismatch),
                Is.True, mismatch);
        }

        [Test]
        public void MobileDistanceField_ResolvesToAGeneratedRadialShader()
        {
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourcePath);
            Assert.That(source, Is.Not.Null, SourcePath);

            bool resolved = RadialMaterialPreparationService.TryResolveRadialShader(
                source, true, out Shader radial, out _, out string reason);

            Assert.That(resolved, Is.True, reason);
            Assert.That(radial, Is.Not.Null);
            Assert.That(radial, Is.Not.SameAs(source));
            Assert.That(ShaderUtil.ShaderHasError(radial), Is.False);
        }
    }
}
